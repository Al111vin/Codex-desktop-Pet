using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;


namespace QibaiDesktop
{
    // All three read-only transports converge on the same state and notice ledger.
    sealed class RemoteChannel : IDisposable
    {
        readonly string threadId;
        readonly string directory;
        public sealed class Completion { public string turnId {get;set;} public string at {get;set;} }
        public sealed class Feed {
            public int schema {get;set;} public string threadId {get;set;}
            public string turnId {get;set;} public string state {get;set;} public string summary {get;set;}
            public string observedAt {get;set;} public string completedAt {get;set;}
            public Completion[] completions {get;set;}
        }
        public sealed class NoticeStore {
            public string after {get;set;}
            public string[] ids {get;set;}
            public bool initialized {get;set;}
            public Completion[] recent {get;set;}
            public Delivery lastNotice {get;set;}
            public Delivery lastRelay {get;set;}
        }
        public sealed class Delivery {
            public string turnId {get;set;} public string completedAt {get;set;}
            public string receivedAt {get;set;} public string source {get;set;}
        }
        public sealed class View {
            public string State = "unknown", Summary = "", Transport = "", TurnId;
            public DateTimeOffset? Observed;
            public bool Online;
        }
        readonly string marker;
        readonly bool qa;
        readonly Action<View,int> changed;
        readonly Timer timer;
        readonly ChannelLan lan;
        readonly CompletionRelay relay;
        readonly object gate=new object();
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 8 };
        readonly List<string> seen = new List<string>();
        readonly Dictionary<string,DateTimeOffset> stamps=new Dictionary<string,DateTimeOffset>();
        Delivery lastNotice,lastRelay;
        DateTimeOffset since;
        bool baseline;
        View latest = new View();
        int running;
        volatile bool disposed;

        public RemoteChannel(string dataFolder, ChannelSettings channel, bool test, Action<View,int> callback)
        {
            threadId = channel.threadId;
            directory = channel.SharedDirectory;
            qa = test;
            changed = callback;
            marker = Path.Combine(dataFolder, "reminders-" + threadId + ".json");
            // A fresh installation starts with new completions. On subsequent
            // launches the watermark also covers turns that finished in between.
            since=DateTimeOffset.UtcNow;
            try {
                if(File.Exists(marker)){
                    var saved=json.Deserialize<NoticeStore>(ReadSmall(marker));
                    DateTimeOffset time;
                    if(saved!=null && Utc(saved.after,out time)){
                        since=time;
                        baseline=saved.initialized || (saved.ids!=null && saved.ids.Length>0);
                        if(saved.ids!=null)foreach(string id in saved.ids)
                            if(ValidId(id) && !seen.Contains(id) && seen.Count<128){seen.Add(id);stamps[id]=time;}
                        if(saved.recent!=null)foreach(var v in saved.recent){
                            DateTimeOffset at;
                            if(v!=null && v.turnId!=null && stamps.ContainsKey(v.turnId) && Utc(v.at,out at))stamps[v.turnId]=at;
                        }
                        lastNotice=saved.lastNotice;lastRelay=saved.lastRelay;
                    }
                } else Save();
            } catch(IOException){} catch(InvalidDataException){} catch(UnauthorizedAccessException){}
              catch(ArgumentException){} catch(InvalidOperationException){} catch(FormatException){} catch(OverflowException){}
            if (!qa) {
                lan = new ChannelLan(directory, threadId, delegate(string s) { Receive(s, "lan"); });
                relay = new CompletionRelay(directory, threadId, delegate(string s) { Receive(s, "relay"); });
            }
            timer=new Timer(Poll,null,350,qa?700:3000);
        }
        static bool ValidId(string id){Guid g;return Guid.TryParse(id,out g);}
        static bool Utc(string raw,out DateTimeOffset value)
        {
            return DateTimeOffset.TryParse(raw,CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal,out value);
        }
        static string ReadSmall(string path)
        {
            using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                long size=f.Length;
                if(size<2 || size>65536)throw new InvalidDataException("Status size");
                var buf=new byte[(int)size];int read=0;
                while(read<buf.Length){int n=f.Read(buf,read,buf.Length-read);if(n==0)throw new EndOfStreamException();read+=n;}
                return Encoding.UTF8.GetString(buf).TrimStart('\uFEFF');
            }
        }
        static string Short(string s)
        {
            if(String.IsNullOrWhiteSpace(s))return "";
            s=s.Replace('\n',' ').Replace('\r',' ').Trim();
            return s.Length<=320?s:s.Substring(0,319)+"…";
        }
        void Save()
        {
            var recent=seen.ConvertAll(id=>new Completion{turnId=id,at=stamps[id].ToString("o")}).ToArray();
            Program.WriteAtomic(marker,json.Serialize(new NoticeStore{after=since.ToString("o"),ids=seen.ToArray(),
                recent=recent,initialized=baseline,lastNotice=lastNotice,lastRelay=lastRelay}));
        }
        int Notices(Feed feed,DateTimeOffset observed,DateTimeOffset now,string source)
        {
            var items=new List<Completion>();
            if(feed.completions!=null)items.AddRange(feed.completions);
            if(feed.state=="completed")items.Add(new Completion{turnId=feed.turnId,at=feed.completedAt});
            int count=0;bool save=!baseline;
            Delivery newest=null;
            foreach(var entry in items){
                DateTimeOffset at;
                if(entry==null || !ValidId(entry.turnId) || !Utc(entry.at,out at) ||
                    at<since || at>observed.AddMinutes(2) || seen.Contains(entry.turnId))continue;
                seen.Add(entry.turnId);stamps[entry.turnId]=at;count++;
                newest=new Delivery{turnId=entry.turnId,completedAt=at.ToString("o"),receivedAt=now.ToString("o"),source=source};
            }
            // First contact may deliver a whole ledger accumulated before the
            // Mac link existed. Establish its baseline silently once.
            int alerts=baseline || source=="relay"?count:0;
            if(alerts>0)lastNotice=newest;
            // Record the first authenticated arrival on the internet path even
            // if a LAN packet won the race and already produced the visible alert.
            if(source=="relay" && (lastRelay==null || lastRelay.turnId!=feed.turnId)){
                lastRelay=new Delivery{turnId=feed.turnId,completedAt=feed.completedAt,receivedAt=now.ToString("o"),source=source};
                save=true;
            }
            if(count>0 || save){
                baseline=true;
                if(seen.Count>128){
                    seen.Sort((a,b)=>stamps[a].CompareTo(stamps[b]));
                    while(seen.Count>128){string id=seen[0];since=stamps[id];stamps.Remove(id);seen.RemoveAt(0);}
                }
                Save();
            }
            return alerts;
        }
        static bool ValidState(string status)
        {
            return status=="working" || status=="completed" || status=="idle" || status=="interrupted" || status=="failed" || status=="unknown";
        }
        void Receive(string raw,string source)
        {
            lock(gate){
                if(disposed)return;
                Feed feed;
                try {feed=json.Deserialize<Feed>(raw);}
                catch(ArgumentException){return;} catch(InvalidOperationException){return;}
                catch(FormatException){return;} catch(OverflowException){return;}
                var now=DateTimeOffset.UtcNow;DateTimeOffset observed;
                if(feed==null || feed.schema!=1 || feed.threadId!=threadId || !ValidState(feed.state) ||
                    !Utc(feed.observedAt,out observed) || observed>now.AddMinutes(2))return;
                bool fresh=now-observed<TimeSpan.FromMinutes(3);
                int notices=(fresh || baseline)?Notices(feed,observed,now,source):0;
                DateTimeOffset order=observed;
                if(source=="relay") {
                    DateTimeOffset completed;
                    if(!Utc(feed.completedAt,out completed))return;
                    order=completed;
                }
                bool same=!String.IsNullOrEmpty(feed.turnId) && feed.turnId==latest.TurnId;
                bool terminal=latest.State=="completed" || latest.State=="failed" || latest.State=="interrupted";
                bool accept=!latest.Observed.HasValue || order>=latest.Observed.Value ||
                    (same && !terminal && source=="relay");
                if(same && terminal && feed.state=="working")accept=false;
                var next=latest;
                if(accept){
                    string transport=source;
                    if(source=="cloud" && latest.Observed==observed && latest.Transport!="")transport=latest.Transport;
                    string summary=Short(feed.summary);
                    if(latest.State!=feed.state || latest.Summary!=summary || latest.Observed!=observed ||
                        latest.Online!=fresh || latest.Transport!=transport || latest.TurnId!=feed.turnId)
                        next=new View{State=feed.state,Summary=summary,TurnId=feed.turnId,Observed=observed,Online=fresh,Transport=transport};
                }
                if(next!=latest || notices>0){latest=next;changed(next,notices);}
            }
        }
        void Poll(object unused)
        {
            if(disposed || Interlocked.Exchange(ref running,1)!=0)return;
            try {
                try {
                    string path=Path.Combine(directory,"status.json");
                    if(File.Exists(path))Receive(ReadSmall(path),"cloud");
                } catch(IOException){} catch(InvalidDataException){} catch(UnauthorizedAccessException){}
                  catch(ArgumentException){} catch(InvalidOperationException){} catch(FormatException){} catch(OverflowException){}
                  catch(System.Security.SecurityException){}
                lock(gate){
                    if(!disposed && latest.Online && latest.Observed.HasValue && DateTimeOffset.UtcNow-latest.Observed.Value>=TimeSpan.FromMinutes(3)){
                        latest=new View{State=latest.State,Summary=latest.Summary,TurnId=latest.TurnId,Transport=latest.Transport,Observed=latest.Observed,Online=false};
                        changed(latest,0);
                    }
                }
            } finally {Interlocked.Exchange(ref running,0);}
        }
        public void Dispose(){disposed=true;timer.Dispose();if(lan!=null)lan.Dispose();if(relay!=null)relay.Dispose();}
    }
}
