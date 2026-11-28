using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace QibaiDesktop
{
    // Observe local foreground task lifecycles and structured plans.
    sealed partial class CodexActivity : IDisposable
    {
        public sealed class View
        {
            public readonly int ActiveCount;
            public readonly long Sequence;
            public readonly string Kind;
            public readonly bool Available;
            public readonly TaskView Task;
            internal View(int active,long seq,string kind,bool available, TaskView task=null)
            { ActiveCount=active; Sequence=seq; Kind=kind; Available=available; Task=task; }
        }
        public View Snapshot { get {return latest;} }
        volatile View latest=new View(0,0,"",false);

        const int PrefixBytes=768, BootstrapLimit=8*1024*1024, Slice=1024*1024;
        readonly string directory;
        readonly Dictionary<string,Cursor> cursors=new Dictionary<string,Cursor>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> pending=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly AutoResetEvent wake=new AutoResetEvent(false);
        readonly Thread thread;
        readonly DateTime start=DateTime.UtcNow;
        readonly byte[] block=new byte[64*1024];
        FileSystemWatcher watcher;
        long sequence;
        string kind="";
        volatile bool stopping;
        volatile bool rescan, reopenWatcher;

        sealed class Cursor
        {
            public long Position;
            public DateTime Created,Modified;
            public bool Ignored,DropLine,Active,Cold;
            public Guid Turn;
            public int Used;
            public byte[] Prefix=new byte[PrefixBytes];
            public bool Truncated;
            public TaskView Task;
            public DateTime TaskTime;
            public string Title, PlanCall;
            public PlanStep[] PendingPlan;
        }
        public CodexActivity() : this(DefaultDirectory()) {}
        static string DefaultDirectory()
        {
            var home=Environment.GetEnvironmentVariable("CODEX_HOME");
            if(String.IsNullOrWhiteSpace(home))
                home=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex");
            return Path.Combine(home,"sessions");
        }
        public CodexActivity(string sessionsDirectory)
        {
            directory=Path.GetFullPath(sessionsDirectory);
            thread=new Thread(Run){IsBackground=true,Name="Qibai local Codex status"};
            thread.Start();
        }
        public void Dispose()
        {
            lock(pending){
                if(stopping)return;
                stopping=true;wake.Set();
            }
            // The background owner releases both native handles, even if storage stalls.
            thread.Join(350);
        }
        static bool Rollout(string path)
        {
            string n=Path.GetFileName(path);
            return n.StartsWith("rollout-",StringComparison.OrdinalIgnoreCase) && n.EndsWith(".jsonl",StringComparison.OrdinalIgnoreCase);
        }
        void Queue(string path)
        {
            if(stopping || !Rollout(path))return;
            lock(pending){
                if(stopping)return;
                if(pending.Count<1024)pending.Add(path);else rescan=true;
                wake.Set();
            }
        }
        void Watch()
        {
            var w=new FileSystemWatcher(directory,"*.jsonl");
            w.IncludeSubdirectories=true;
            w.NotifyFilter=NotifyFilters.FileName|NotifyFilters.LastWrite|NotifyFilters.Size|NotifyFilters.CreationTime;
            w.Created+=(s,e)=>Queue(e.FullPath);w.Changed+=(s,e)=>Queue(e.FullPath);w.Deleted+=(s,e)=>Queue(e.FullPath);
            w.Renamed+=(s,e)=>{Queue(e.OldFullPath);Queue(e.FullPath);};
            w.Error+=(s,e)=>{if(!stopping){reopenWatcher=true;rescan=true;}};
            try {w.EnableRaisingEvents=true;watcher=w;} catch {w.Dispose();throw;}
        }
        void Discover()
        {
            // Older chats can resume in their original dated folders. The recursive
            // watcher picks up those writes too; startup scans only recent folders.
            var candidates=new List<FileInfo>();
            for(int day=0;day<=2;day++){
                var d=new DirectoryInfo(Path.Combine(directory,DateTime.Now.Date.AddDays(-day).ToString("yyyy/MM/dd",CultureInfo.InvariantCulture)));
                if(d.Exists)candidates.AddRange(d.EnumerateFiles("rollout-*.jsonl"));
            }
            foreach(var f in candidates.OrderByDescending(f=>f.LastWriteTimeUtc).Take(512)){
                Cursor old;
                if(!cursors.TryGetValue(f.FullName,out old) || (!old.Ignored && f.Length!=old.Position))Queue(f.FullName);
            }
            // Windows may keep LastWriteTime at the time a rollout was opened.
            // The app's user-thread index can identify a resumed older file. The
            // The index also carries user-visible chat names. Never fall back
            // to first_user_message, title, or preview, which can be raw prompts.
            indexedNames=RecentRootPaths(directory);
            foreach(string path in indexedNames.Keys){
                Cursor c;
                if(!cursors.TryGetValue(path,out c))Queue(path);
                else if(!c.Ignored){
                    SetTitle(c,indexedNames[path]);
                    if((new FileInfo(path)).Length!=c.Position)Queue(path);
                }
            }
            foreach(var pair in cursors.ToArray()){
                if(pair.Value.Modified<DateTime.UtcNow.AddHours(-12)){
                    pair.Value.Active=false;
                    if(cursors.Count>2048)cursors.Remove(pair.Key);
                    continue;
                }
                if(pair.Value.Active)Queue(pair.Key);
            }
        }
        void Publish(bool available)
        {
            int active=0; Cursor selected=null;
            var cutoff=DateTime.UtcNow.AddHours(-12);
            foreach(var c in cursors.Values){
                if(c.Active)active++;
                if(c.Task==null || (!c.Active && (c.Task.State=="working" || c.TaskTime<cutoff)))continue;
                if(selected==null || (c.Active && !selected.Active) ||
                    (c.Active==selected.Active && c.TaskTime>selected.TaskTime))selected=c;
            }
            var task=selected==null?null:selected.Task;
            var old=latest;
            if(old.ActiveCount!=active || old.Sequence!=sequence || old.Available!=available || old.Task!=task)
                latest=new View(active,sequence,kind,available,task);
        }
        void Run()
        {
            DateTime next=DateTime.MinValue;
            try {
                while(!stopping){
                    try{
                        if(DateTime.UtcNow>=next || rescan){
                            rescan=false;
                            if(reopenWatcher && watcher!=null){reopenWatcher=false;watcher.Dispose();watcher=null;}
                            if(Directory.Exists(directory)){
                                if(watcher==null)Watch();
                                Discover();next=DateTime.UtcNow.AddSeconds(30);
                            }else{
                                if(watcher!=null){watcher.Dispose();watcher=null;}
                                cursors.Clear();next=DateTime.UtcNow.AddSeconds(3);
                            }
                        }
                        string[] paths;
                        lock(pending){paths=pending.ToArray();pending.Clear();}
                        foreach(var path in paths){
                            if(stopping)break;
                            try {Read(path);}
                            catch(IOException){ }
                            catch(UnauthorizedAccessException){ }
                            finally {Array.Clear(block,0,block.Length);}
                        }
                        Publish(watcher!=null);
                    }catch(IOException){next=DateTime.UtcNow.AddSeconds(3);}
                    catch(UnauthorizedAccessException){next=DateTime.UtcNow.AddSeconds(3);}
                    if(!stopping)wake.WaitOne(250);
                }
            }finally{
                if(watcher!=null)watcher.Dispose();
                lock(pending){wake.Dispose();}
            }
        }
        static int Fill(Stream f,byte[] b,int count)
        {
            int read=0,n;
            while(read<count && (n=f.Read(b,read,count-read))>0)read+=n;
            return read;
        }
        void Read(string path)
        {
            var fi=new FileInfo(path);
            if(!fi.Exists){cursors.Remove(path);return;}
            Cursor c;cursors.TryGetValue(path,out c);
            if(c!=null && (fi.Length<c.Position || fi.CreationTimeUtc!=c.Created)){cursors.Remove(path);c=null;}
            if(c!=null && c.Ignored)return;
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,64*1024,FileOptions.SequentialScan)){
                long end=f.Length;
                if(c==null){
                    if(end==0)return;
                    int n=Fill(f,block,(int)Math.Min(4096,end));
                    int lf=Array.IndexOf(block,(byte)10,0,n);
                    int size=lf>=0?lf:n;
                    int root=Header.Member(block,size,0,"payload");
                    string record=Header.Word(block,size,Header.Member(block,size,0,"type"));
                    int src=Header.Member(block,size,root,"source");
                    string source=Header.Word(block,size,src);
                    if(src<0 && lf<0 && end<4096)return; // first record still being written
                    c=new Cursor {Created=fi.CreationTimeUtc,Modified=fi.LastWriteTimeUtc,Cold=true};
                    c.Ignored=record!="session_meta" || String.IsNullOrEmpty(source) ||
                        source.StartsWith("subagent",StringComparison.OrdinalIgnoreCase) ||
                        Header.Word(block,size,Header.Member(block,size,root,"parent_thread_id"))!=null;
                    cursors[path]=c;
                    if(c.Ignored)return;
                    string title;
                    if(indexedNames.TryGetValue(path,out title))SetTitle(c,title);
                    c.Position=Math.Max(0,end-BootstrapLimit);
                    c.DropLine=c.Position>0;
                }
                if(!c.Cold && end>c.Position)c.Modified=DateTime.UtcNow;
                f.Position=c.Position;
                long remaining=Math.Min(end-c.Position,c.Cold?BootstrapLimit:Slice);
                while(!stopping && remaining>0){
                    int n=f.Read(block,0,(int)Math.Min(remaining,block.Length));
                    if(n==0)break;
                    int i=0;
                    while(i<n){
                        int newline=Array.IndexOf(block,(byte)10,i,n-i);
                        int stop=newline<0?n:newline;
                        if(!c.DropLine){
                            AppendRecord(c,block,i,stop-i);
                        }
                        if(newline<0)break;
                        if(!c.DropLine){
                            Record(c);
                            Array.Clear(c.Prefix,0,c.Used);
                            if(c.Prefix.Length>PrefixBytes)c.Prefix=new byte[PrefixBytes];
                        }
                        c.Used=0;c.DropLine=c.Truncated=false;i=newline+1;
                    }
                    c.Position+=n;remaining-=n;
                }
                if(c.Cold && c.Modified<DateTime.UtcNow.AddHours(-12))c.Active=false;
                c.Cold=false;
                if(c.Position<end)Queue(path);
            }
        }
        void Record(Cursor c)
        {
            var b=c.Prefix;int n=c.Used;
            if(c.Cold){
                // A long-open Windows writer has an old filesystem mtime. Use
                // the envelope clock when bootstrapping an already-running turn.
                DateTimeOffset modified;
                if(DateTimeOffset.TryParse(Header.Word(b,n,Header.Member(b,n,0,"timestamp")),CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out modified) &&
                    modified.UtcDateTime>c.Modified && modified.UtcDateTime<=DateTime.UtcNow.AddMinutes(2))
                    c.Modified=modified.UtcDateTime;
            }
            int obj=Header.Member(b,n,0,"payload");
            string envelope=Header.Word(b,n,Header.Member(b,n,0,"type"));
            string ev=Header.Word(b,n,Header.Member(b,n,obj,"type"));
            if(ev!="task_started" && ev!="task_complete" && ev!="turn_aborted"){
                if(c.Active && !c.Truncated && IsPlanRecord(c,envelope,ev,obj))ReadPlan(c,envelope,ev);
                return;
            }
            if(envelope!="event_msg")return;
            Guid id;if(!Guid.TryParse(Header.Word(b,n,Header.Member(b,n,obj,"turn_id")),out id))return;
            DateTimeOffset when;
            if(!DateTimeOffset.TryParse(Header.Word(b,n,Header.Member(b,n,0,"timestamp")),CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out when))return;
            bool notify=when.UtcDateTime>=start;
            if(ev=="task_started"){
                if(c.Turn==id)return;
                c.Turn=id;c.Active=true;
                c.Task=new TaskView(c.Title,"working",EmptySteps);
            }else{
                if(c.Turn==id && !c.Active)return;
                if(c.Active && c.Turn!=id)return;
                var steps=c.Turn==id && c.Task!=null?c.Task.Steps:EmptySteps;
                c.Turn=id;c.Active=false;
                c.Task=new TaskView(c.Title,ev=="task_complete"?"completed":"interrupted",steps);
            }
            c.TaskTime=when.UtcDateTime;
            c.PlanCall=null;c.PendingPlan=null;
            if(notify){sequence++;kind=ev=="task_started"?"start":ev=="task_complete"?"completed":"interrupted";}
        }

        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_open_v2(byte[] path,out IntPtr db,int flags,IntPtr vfs);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int length,out IntPtr statement,IntPtr tail);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_bind_int64(IntPtr statement,int index,long value);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_step(IntPtr statement);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern IntPtr sqlite3_column_text16(IntPtr statement,int col);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_finalize(IntPtr statement);
        [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int sqlite3_close(IntPtr db);
        Dictionary<string,string> indexedNames=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string,string> RecentRootPaths(string sessions)
        {
            var paths=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);IntPtr db=IntPtr.Zero,stmt=IntPtr.Zero;
            string home=Path.GetDirectoryName(sessions);
            if(String.IsNullOrEmpty(home))return paths;
            string index=Path.Combine(home,"state_5.sqlite");
            if(!File.Exists(index))return paths;
            try{
                if(sqlite3_open_v2(Encoding.UTF8.GetBytes(index+"\0"),out db,1,IntPtr.Zero)!=0)return paths;
                const string selection=" FROM threads WHERE thread_source='user' AND archived=0 AND updated_at_ms>=?1 ORDER BY updated_at_ms DESC LIMIT 64";
                if(sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes("SELECT rollout_path,substr(name,1,160)"+selection+"\0"),-1,out stmt,IntPtr.Zero)!=0 &&
                   sqlite3_prepare_v2(db,Encoding.UTF8.GetBytes("SELECT rollout_path,NULL"+selection+"\0"),-1,out stmt,IntPtr.Zero)!=0)return paths;
                var epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
                if(sqlite3_bind_int64(stmt,1,(long)(DateTime.UtcNow.AddHours(-12)-epoch).TotalMilliseconds)!=0)return paths;
                string prefix=sessions.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
                while(sqlite3_step(stmt)==100){
                    string p=Marshal.PtrToStringUni(sqlite3_column_text16(stmt,0));
                    if(String.IsNullOrEmpty(p) || !Path.IsPathRooted(p))continue;
                    if(p.StartsWith(@"\\?\",StringComparison.Ordinal))p=p.Substring(4);
                    p=Path.GetFullPath(p);
                    if(p.StartsWith(prefix,StringComparison.OrdinalIgnoreCase) && Rollout(p) && File.Exists(p))
                        paths[p]=Marshal.PtrToStringUni(sqlite3_column_text16(stmt,1));
                }
            }catch(DllNotFoundException){ }catch(EntryPointNotFoundException){ }catch(ArgumentException){ }
            finally{if(stmt!=IntPtr.Zero)sqlite3_finalize(stmt);if(db!=IntPtr.Zero)sqlite3_close(db);}
            return paths;
        }

        // Structural, bounded JSON navigation. Unknown values are skipped in place;
        // a JSON-looking substring inside chat text can never become a record.
        static class Header
        {
            static int Space(byte[] b,int n,int i){while(i<n && b[i]<=32)i++;return i;}
            static int EndString(byte[] b,int n,int i){
                if(i>=n || b[i]!='"')return n+1;
                for(i++;i<n;i++){if(b[i]=='\\')i++;else if(b[i]=='"')return i+1;}return n+1;
            }
            static int Skip(byte[] b,int n,int i){
                if(i>=n)return n+1;
                if(b[i]=='"')return EndString(b,n,i);
                if(b[i]!='{' && b[i]!='['){while(i<n && b[i]!=',' && b[i]!='}' && b[i]!=']')i++;return i;}
                int depth=0;
                while(i<n){
                    byte t=b[i++];
                    if(t=='"'){i=EndString(b,n,i-1);continue;}
                    if(t=='{' || t=='[')depth++;
                    if((t=='}' || t==']') && --depth==0)return i;
                }
                return n+1;
            }
            public static int Member(byte[] b,int n,int obj,string key){
                if(obj<0 || obj>=n || b[obj]!='{')return -1;
                int i=Space(b,n,obj+1);
                while(i<n && b[i]=='"'){
                    int end=EndString(b,n,i);if(end>n)return -1;
                    bool match=end-i==key.Length+2;
                    for(int j=0;match && j<key.Length;j++)match=b[i+j+1]==key[j];
                    i=Space(b,n,end);if(i>=n || b[i++]!=':')return -1;
                    i=Space(b,n,i);if(match)return i;
                    i=Space(b,n,Skip(b,n,i));if(i>=n || b[i++]!=',')return -1;
                    i=Space(b,n,i);
                }
                return -1;
            }
            public static string Word(byte[] b,int n,int start){
                if(start<0 || start>=n || b[start]!='"')return null;
                int end=EndString(b,n,start);
                if(end>n || end-start>100)return null;
                // Only requested metadata tokens can reach here. Strings with JSON
                // escapes are not identifiers or lifecycle labels.
                for(int i=start+1;i<end-1;i++)if(b[i]<32 || b[i]>126 || b[i]=='\\')return null;
                return System.Text.Encoding.ASCII.GetString(b,start+1,end-start-2);
            }
        }
    }
}
