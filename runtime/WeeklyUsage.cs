using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace QibaiDesktop
{
    sealed class WeeklyUsage : IDisposable
    {
        public sealed class View
        {
            public readonly string State;
            public readonly int RemainingPercent;
            public readonly DateTimeOffset? ResetsAtUtc, FetchedAtUtc;
            public readonly int FiveHourRemainingPercent;
            public readonly DateTimeOffset? FiveHourResetsAtUtc;
            internal View(string state, int remaining, DateTimeOffset? reset, DateTimeOffset? fetched,
                          int fiveHourRemaining=-1, DateTimeOffset? fiveHourReset=null)
            {
                State=state;RemainingPercent=remaining;ResetsAtUtc=reset;FetchedAtUtc=fetched;
                FiveHourRemainingPercent=fiveHourRemaining;FiveHourResetsAtUtc=fiveHourReset;
            }
        }

        static readonly View Loading = new View("loading", -1, null, null);
        static readonly View Unavailable = new View("unavailable", -1, null, null);
        static readonly DateTimeOffset Epoch = new DateTimeOffset(1970, 1, 1, 0, 0, 0, TimeSpan.Zero);
        const int DeadlineMs = 12000;
        readonly object gate = new object();
        readonly string fixture;
        volatile View latest = Loading;
        DateTimeOffset refreshAfter;
        bool busy, disposed;
        Process activeProcess;

        public WeeklyUsage() { }
        public WeeklyUsage(string fixtureDirectory)
        { fixture = Path.Combine(Path.GetFullPath(fixtureDirectory), "weekly-rate-limits.json"); }
        public View Snapshot
        {
            get {
                var v = latest;
                var now=DateTimeOffset.UtcNow;
                bool weekExpired=v.ResetsAtUtc.HasValue && v.ResetsAtUtc.Value<=now;
                bool fiveExpired=v.FiveHourResetsAtUtc.HasValue && v.FiveHourResetsAtUtc.Value<=now;
                if (weekExpired || fiveExpired) {
                    lock(gate){
                        if(latest==v){
                            latest=new View(weekExpired?"loading":v.State,weekExpired?-1:v.RemainingPercent,
                                weekExpired?null:v.ResetsAtUtc,v.FetchedAtUtc,
                                fiveExpired?-1:v.FiveHourRemainingPercent,fiveExpired?null:v.FiveHourResetsAtUtc);
                            refreshAfter=now;
                            Refresh();
                        }
                    }
                    return latest;
                }
                return v;
            }
        }

        // The menu calls this on demand. There is no startup request, persisted
        // account data, model turn, or long-lived app-server connection.
        public void Refresh()
        {
            lock (gate) {
                if (disposed || busy || DateTimeOffset.UtcNow < refreshAfter) return;
                busy = true;
                if(latest.FetchedAtUtc==null)latest=Loading;
                ThreadPool.QueueUserWorkItem(delegate { Fetch(); });
            }
        }

        void Fetch()
        {
            View value = Unavailable;
            try {
                var json = new JavaScriptSerializer { MaxJsonLength = 2 * 1024 * 1024 };
                Dictionary<string, object> result;
                if (fixture != null) {
                    var info = new FileInfo(fixture);
                    if (!info.Exists || info.Length > 2 * 1024 * 1024) throw new InvalidDataException();
                    var reply = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(fixture));
                    result = ObjectAt(reply, "result");
                } else result = QueryAccount(json);
                value = Parse(result, DateTimeOffset.UtcNow);
            } catch (Exception ex) {
                if (ex is OutOfMemoryException || ex is ThreadAbortException) throw;
                // Only the availability state reaches the menu; service output
                // can describe an account and is never logged or persisted.
            } finally {
                lock (gate) {
                    if (!disposed) {
                        latest = value;
                        int ms = fixture != null ? 200 : value.FetchedAtUtc.HasValue ? 60000 : 45000;
                        refreshAfter = DateTimeOffset.UtcNow.AddMilliseconds(ms);
                        if (value.ResetsAtUtc.HasValue && value.ResetsAtUtc.Value < refreshAfter)
                            refreshAfter = value.ResetsAtUtc.Value;
                        if (value.FiveHourResetsAtUtc.HasValue && value.FiveHourResetsAtUtc.Value < refreshAfter)
                            refreshAfter = value.FiveHourResetsAtUtc.Value;
                    }
                    busy = false;
                }
            }
        }
        static object ValueAt(Dictionary<string, object> obj, string name)
        {
            object value;
            return obj != null && obj.TryGetValue(name, out value) ? value : null;
        }
        static Dictionary<string, object> ObjectAt(Dictionary<string, object> obj, string name)
        { return ValueAt(obj, name) as Dictionary<string, object>; }
        static bool Integer(object value, out long n)
        {
            n = 0;
            if (value is int) { n = (int)value; return true; }
            if (value is long) { n = (long)value; return true; }
            return false;
        }
        internal static View Parse(Dictionary<string, object> result, DateTimeOffset now)
        {
            var map = ObjectAt(result, "rateLimitsByLimitId");
            var bucket = ObjectAt(map, "codex");
            if (bucket == null) {
                bucket = ObjectAt(result, "rateLimits");
                string id = ValueAt(bucket, "limitId") as string;
                if (id != "codex" && (!(String.IsNullOrEmpty(id)) || (map != null && map.Count != 0))) return Unavailable;
            }
            string bucketId = ValueAt(bucket, "limitId") as string;
            if (bucketId != null && bucketId != "codex") return Unavailable;
            int week=-1, five=-1;
            DateTimeOffset? weekReset=null, fiveReset=null;
            foreach (string key in new[] { "primary", "secondary" }) {
                var window = ObjectAt(bucket, key);
                long minutes, used;
                if (!Integer(ValueAt(window, "windowDurationMins"), out minutes) || (minutes != 7*24*60 && minutes != 300)) continue;
                if (!Integer(ValueAt(window, "usedPercent"), out used) || used < 0 || used > 100) continue;
                DateTimeOffset? reset = null;
                object resetRaw = ValueAt(window, "resetsAt");
                if (resetRaw != null) {
                    long seconds;
                    if (!Integer(resetRaw, out seconds) || seconds < 0 || seconds > 253402300799L) continue;
                    reset = Epoch.AddSeconds(seconds);
                    if (reset.Value <= now) continue;
                }
                if(minutes==300){five=100-(int)used;fiveReset=reset;}
                else {week=100-(int)used;weekReset=reset;}
            }
            return week<0 && five<0 ? Unavailable : new View(week<0?"unavailable":"ready",week,weekReset,now,five,fiveReset);
        }

        Dictionary<string,object> QueryAccount(JavaScriptSerializer json)
        {
            string exe = FindCodex();
            if (exe == null) throw new FileNotFoundException();
            var info = new ProcessStartInfo(exe, "app-server --listen stdio://") {
                WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardInput = true,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
            using (var p = new Process { StartInfo = info }) {
                lock (gate) {
                    if (disposed) throw new ObjectDisposedException("WeeklyUsage");
                    p.Start();
                    activeProcess = p;
                }
                try {
                    p.BeginErrorReadLine();
                    using (var timer = new Timer(delegate { Stop(p); }, null, DeadlineMs, Timeout.Infinite)) {
                        p.StandardInput.AutoFlush = true;
                        p.StandardInput.WriteLine("{\"method\":\"initialize\",\"id\":1,\"params\":{\"clientInfo\":{\"name\":\"qibai_pet_usage\",\"title\":\"Qibai pet usage\",\"version\":\"1.0\"}}}");
                        ReadResponse(p, json, 1);
                        p.StandardInput.WriteLine("{\"method\":\"initialized\",\"params\":{}}");
                        p.StandardInput.WriteLine("{\"method\":\"account/rateLimits/read\",\"id\":2,\"params\":{}}");
                        return ReadResponse(p, json, 2);
                    }
                } finally {
                    try { p.StandardInput.Close(); } catch (IOException) { }
                    if (!p.WaitForExit(900)) { Stop(p); p.WaitForExit(900); }
                    lock (gate) { activeProcess = null; }
                }
            }
        }
        static Dictionary<string,object> ReadResponse(Process p, JavaScriptSerializer json, int id)
        {
            for (int i=0;i<128;i++) {
                string line=p.StandardOutput.ReadLine();
                if (line == null || line.Length > 2*1024*1024) break;
                var msg=json.Deserialize<Dictionary<string,object>>(line);
                long messageId;
                if (msg==null || msg.ContainsKey("method") || !Integer(ValueAt(msg,"id"),out messageId) || messageId != id) continue;
                var result=ObjectAt(msg,"result");
                if (result==null) break;
                return result;
            }
            throw new InvalidDataException();
        }
        static void Stop(Process p)
        {
            if (p==null) return;
            try { if (!p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { } catch (Win32Exception) { }
        }
        public void Dispose()
        {
            lock (gate) {
                if (disposed) return;
                disposed=true; Stop(activeProcess);
            }
        }

        // Explorer does not necessarily inherit the shell profile containing
        // codex.exe. Resolve the installed desktop package before trying PATH.
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackagesByPackageFamily(string family,ref uint count,IntPtr names,ref uint chars,IntPtr buffer);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
        static extern int GetPackagePathByFullName(string name,ref uint chars,StringBuilder buffer);
        static string FindCodex()
        {
            const string family="OpenAI.Codex_2p2nqsd0c76g0";
            try {
                uint count=0,len=0;
                if (GetPackagesByPackageFamily(family,ref count,IntPtr.Zero,ref len,IntPtr.Zero)==122 &&
                    count>0 && count<=256 && len>0 && len<1048576) {
                    IntPtr names=Marshal.AllocHGlobal((int)count*IntPtr.Size);
                    IntPtr buffer=Marshal.AllocHGlobal((int)len*2);
                    try {
                        if (GetPackagesByPackageFamily(family,ref count,names,ref len,buffer)==0) {
                            for (int i=0;i<count;i++) {
                                string name=Marshal.PtrToStringUni(Marshal.ReadIntPtr(names,i*IntPtr.Size));
                                uint length=0;
                                if (GetPackagePathByFullName(name,ref length,null)!=122 || length<2 || length>32768) continue;
                                var path=new StringBuilder((int)length);
                                if (GetPackagePathByFullName(name,ref length,path)!=0) continue;
                                string file=Path.Combine(path.ToString(),"app","resources","codex.exe");
                                if (File.Exists(file)) return file;
                            }
                        }
                    } finally { Marshal.FreeHGlobal(buffer); Marshal.FreeHGlobal(names); }
                }
            } catch (EntryPointNotFoundException) { }
            string env=Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string part in env.Split(Path.PathSeparator)) {
                string folder=part.Trim().Trim('"');
                if (folder.Length<3 || !Path.IsPathRooted(folder) || folder[1]!=':' || (folder[2]!='\\' && folder[2]!='/')) continue;
                string file=Path.Combine(folder,"codex.exe");
                if (File.Exists(file)) return file;
            }
            return null;
        }
    }
}
