using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace QibaiDesktop
{
    // This client only makes short, outbound queries to the paired Mac. It
    // does not open a Windows listening port or enumerate other LAN devices.
    sealed class ChannelLan : IDisposable
    {
        sealed class Pair { public int schema {get;set;} public string key {get;set;} }
        sealed class Envelope { public int schema {get;set;} public string record {get;set;} public string mac {get;set;} }
        sealed class Endpoint { public string threadId {get;set;} public int port {get;set;} public string[] addresses {get;set;} }
        sealed class Route
        {
            public IPAddress Local;
            public IPEndPoint Peer;
            public bool Same(Route other) { return other!=null && Local.Equals(other.Local) && Peer.Equals(other.Peer); }
        }
        sealed class Config
        {
            public byte[] Key, AesKey;
            public readonly List<Route> Routes=new List<Route>();
        }

        readonly string directory, threadId;
        readonly Action<string> onFeed;
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        readonly JavaScriptSerializer json=new JavaScriptSerializer { MaxJsonLength=12288, RecursionLimit=5 };
        readonly RandomNumberGenerator rng=RandomNumberGenerator.Create();
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        static readonly DateTime Epoch=new DateTime(1970,1,1,0,0,0,DateTimeKind.Utc);
        int disposed;

        public ChannelLan(string sharedDirectory, string threadId, Action<string> receive)
        {
            if(receive==null)throw new ArgumentNullException("receive");
            directory=Path.GetFullPath(sharedDirectory);
            this.threadId=threadId;
            onFeed=receive;
            new Thread(Run) {IsBackground=true,Name="Qibai paired Mac status"}.Start();
        }

        static T Read<T>(string path,JavaScriptSerializer serializer)
        {
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(file.Length<2 || file.Length>12288)throw new FormatException();
                var bytes=new byte[(int)file.Length];int at=0;
                while(at<bytes.Length){int n=file.Read(bytes,at,bytes.Length-at);if(n==0)throw new EndOfStreamException();at+=n;}
                return serializer.Deserialize<T>(Utf8.GetString(bytes).TrimStart('\uFEFF'));
            }
        }
        static byte[] Sign(byte[] key,string text)
        {
            using(var mac=new HMACSHA256(key))return mac.ComputeHash(Encoding.ASCII.GetBytes(text));
        }
        static bool MatchMac(byte[] key,string text,string claim)
        {
            if(claim==null || claim.Length!=44)return false;
            byte[] actual=Convert.FromBase64String(claim),expected=Sign(key,text);
            if(actual.Length!=expected.Length)return false;
            int diff=0;
            for(int i=0;i<actual.Length;i++)diff|=actual[i]^expected[i];
            return diff==0;
        }
        internal static bool PrivateAddress(IPAddress ip)
        {
            byte[] b=ip.GetAddressBytes();
            if(b.Length==4)return b[0]==10 || (b[0]==172 && b[1]>=16 && b[1]<=31) ||
                (b[0]==192 && b[1]==168) || (b[0]==169 && b[1]==254);
            return b.Length==16 && (ip.IsIPv6LinkLocal || (b[0]&0xfe)==0xfc);
        }
        internal static bool SameSubnet(byte[] local,byte[] remote,int prefix)
        {
            if(local.Length!=remote.Length || prefix<=0 || prefix>8*local.Length)return false;
            bool same=true,allZero=true,allOnes=true;
            for(int i=0;i<local.Length;i++){
                int n=Math.Max(0,Math.Min(8,prefix-8*i)),mask=256-(1<<(8-n));
                if((local[i]&mask)!=(remote[i]&mask))return false;
                if(local[i]!=remote[i])same=false;
                int host=255^mask;
                if((remote[i]&host)!=0)allZero=false;
                if((remote[i]&host)!=host)allOnes=false;
            }
            // Neither this Windows adapter nor an IPv4 network/broadcast
            // address is a usable Mac peer. /31 is a point-to-point subnet.
            return !same && (local.Length!=4 || prefix>=31 || (!allZero && !allOnes));
        }
        static void AddRoutes(Config config,Endpoint endpoint)
        {
            foreach(var adapter in NetworkInterface.GetAllNetworkInterfaces()){
                if(adapter.OperationalStatus!=OperationalStatus.Up || adapter.NetworkInterfaceType==NetworkInterfaceType.Loopback)continue;
                foreach(var local in adapter.GetIPProperties().UnicastAddresses){
                    if(!PrivateAddress(local.Address))continue;
                    foreach(string literal in endpoint.addresses){
                        IPAddress peer;
                        if(String.IsNullOrEmpty(literal) || literal.Length>48 || literal.IndexOf('%')>=0 ||
                            !IPAddress.TryParse(literal,out peer) || !PrivateAddress(peer) ||
                            peer.AddressFamily!=local.Address.AddressFamily)continue;
                        if(!SameSubnet(local.Address.GetAddressBytes(),peer.GetAddressBytes(),local.PrefixLength))continue;
                        if(peer.IsIPv6LinkLocal)peer=new IPAddress(peer.GetAddressBytes(),local.Address.ScopeId);
                        var route=new Route {Local=local.Address,Peer=new IPEndPoint(peer,endpoint.port)};
                        if(!config.Routes.Exists(route.Same))config.Routes.Add(route);
                    }
                }
            }
        }
        Config LoadConfig()
        {
            var pair=Read<Pair>(Path.Combine(directory,"fast-pair.json"),json);
            if(pair==null || pair.schema!=1 || pair.key==null || pair.key.Length!=44)return null;
            byte[] key=Convert.FromBase64String(pair.key);
            if(key.Length!=32)return null;
            var wrapper=Read<Envelope>(Path.Combine(directory,"fast-endpoint.json"),json);
            if(wrapper==null || wrapper.schema!=1 || wrapper.record==null || wrapper.record.Length>8192 ||
                !MatchMac(key,"endpoint1\n"+wrapper.record,wrapper.mac))return null;
            var ep=json.Deserialize<Endpoint>(Utf8.GetString(Convert.FromBase64String(wrapper.record)));
            if(ep==null || ep.threadId!=threadId || ep.port<1024 || ep.port>65535 ||
                ep.addresses==null || ep.addresses.Length>16)return null;
            var conf=new Config {Key=key,AesKey=Sign(key,"qibai-fast-aes-v1")};
            AddRoutes(conf,ep);
            return conf;
        }
        string Nonce()
        {
            var b=new byte[12];rng.GetBytes(b);
            return ((uint)(DateTime.UtcNow-Epoch).TotalSeconds).ToString("x8",CultureInfo.InvariantCulture)+
                BitConverter.ToString(b).Replace("-","").ToLowerInvariant();
        }
        internal static string OpenReply(byte[] key,byte[] aesKey,string nonce,string packet)
        {
            string prefix="R1 "+nonce+" ";
            if(packet.Length>16384 || !packet.StartsWith(prefix,StringComparison.Ordinal))return null;
            int signature=packet.IndexOf(' ',prefix.Length);
            if(signature<=prefix.Length || !MatchMac(key,packet.Substring(0,signature),packet.Substring(signature+1)))return null;
            byte[] cipher=Convert.FromBase64String(packet.Substring(prefix.Length,signature-prefix.Length));
            if(cipher.Length<32 || (cipher.Length%16)!=0)return null;
            var iv=new byte[16];Buffer.BlockCopy(cipher,0,iv,0,iv.Length);
            using(var aes=Aes.Create()){
                aes.Mode=CipherMode.CBC; aes.Padding=PaddingMode.PKCS7;
                using(var decrypt=aes.CreateDecryptor(aesKey,iv))
                    return Utf8.GetString(decrypt.TransformFinalBlock(cipher,16,cipher.Length-16));
            }
        }
        string Query(Socket socket,Config conf,byte[] buffer)
        {
            string nonce=Nonce(),line="Q1 "+nonce;
            socket.Send(Encoding.ASCII.GetBytes(line+" "+Convert.ToBase64String(Sign(conf.Key,line))));
            var deadline=Stopwatch.StartNew();
            // A delayed or unauthenticated datagram cannot become the response
            // to this request. The connected socket also enforces the peer.
            for(int i=0;i<6;i++){
                int left=320-(int)deadline.ElapsedMilliseconds;
                if(left<=0 || !socket.Poll(left*1000,SelectMode.SelectRead))break;
                int bytes=socket.Receive(buffer);
                if(bytes==0)continue;
                string result=OpenReply(conf.Key,conf.AesKey,nonce,Encoding.ASCII.GetString(buffer,0,bytes));
                if(result!=null)return result;
            }
            return null;
        }
        static bool Recoverable(Exception error)
        {
            return error is SocketException || error is IOException || error is UnauthorizedAccessException ||
                error is FormatException || error is ArgumentException || error is InvalidOperationException ||
                error is CryptographicException || error is NetworkInformationException ||
                error is System.Security.SecurityException || error is NotSupportedException || error is OverflowException;
        }
        void Run()
        {
            var clock=Stopwatch.StartNew();
            var buffer=new byte[16384];
            Config conf=null;Route selected=null;Socket socket=null;
            int index=0, misses=0;
            long refresh=0;
            try{
                while(!stop.WaitOne(0)){
                    long began=clock.ElapsedMilliseconds;
                    int interval=700;
                    try{
                        if(began>=refresh){
                            refresh=began+6000;
                            conf=null;
                            conf=LoadConfig();
                            int current=conf==null?-1:conf.Routes.FindIndex(r=>r.Same(selected));
                            index=current<0?0:current;
                        }
                        if(conf==null || conf.Routes.Count==0){
                            if(socket!=null){socket.Dispose();socket=null;}selected=null;
                            interval=1500;
                        } else {
                            Route route=conf.Routes[index];
                            if(!route.Same(selected) || socket==null){
                                if(socket!=null)socket.Dispose();
                                socket=new Socket(route.Local.AddressFamily,SocketType.Dgram,ProtocolType.Udp);
                                socket.Bind(new IPEndPoint(route.Local,0));
                                socket.Connect(route.Peer);
                                selected=route;
                            }
                            string raw=Query(socket,conf,buffer);
                            if(raw!=null){misses=0;if(!stop.WaitOne(0))onFeed(raw);}
                            else{index=(index+1)%conf.Routes.Count;misses++;if(misses>=2*conf.Routes.Count)interval=2000;}
                        }
                    } catch(Exception e){
                        if(!Recoverable(e))throw;
                        if(socket!=null){socket.Dispose();socket=null;}selected=null;
                        if(conf!=null && conf.Routes.Count>0)index=(index+1)%conf.Routes.Count;
                        interval=1200;
                    }
                    int wait=(int)Math.Max(0,interval-(clock.ElapsedMilliseconds-began));
                    if(stop.WaitOne(wait))break;
                }
            } finally {
                if(socket!=null)socket.Dispose();
                rng.Dispose();
                stop.Dispose();
            }
        }
        public void Dispose()
        {
            if(Interlocked.Exchange(ref disposed,1)==0)stop.Set();
        }
    }
}
