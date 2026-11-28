using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Cache;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace QibaiDesktop
{
    // Receives an encrypted completion signal only. OneDrive provides pairing,
    // detailed activity and recovery after a suspended or disconnected stream.
    sealed class CompletionRelay : IDisposable
    {
        const int MaxLine = 16384, MaxPacket = 8192;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false,true);
        readonly string directory, threadId;
        readonly Action<string> receive;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly object gate = new object();
        HttpWebRequest pending;
        bool disposed;

        public CompletionRelay(string sharedDirectory,string threadId,Action<string> receive)
        {
            if(receive==null)throw new ArgumentNullException("receive");
            directory=Path.GetFullPath(sharedDirectory);
            this.threadId=threadId;
            this.receive=receive;
            new Thread(Run){IsBackground=true,Name="Qibai remote completion stream"}.Start();
        }

        static JavaScriptSerializer Parser()
        {
            return new JavaScriptSerializer{MaxJsonLength=MaxLine,RecursionLimit=8};
        }
        static object Field(Dictionary<string,object> obj,string name)
        {
            object value;
            return obj!=null && obj.TryGetValue(name,out value)?value:null;
        }
        static bool V1(Dictionary<string,object> obj)
        {
            object v=Field(obj,"schema");
            return v is int && (int)v==1;
        }
        static Dictionary<string,object> ReadSmall(string file)
        {
            using(var stream=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)){
                if(stream.Length<2 || stream.Length>1024)return null;
                var bytes=new byte[(int)stream.Length];
                int at=0;
                while(at<bytes.Length){
                    int read=stream.Read(bytes,at,bytes.Length-at);
                    if(read==0)return null;
                    at+=read;
                }
                return Parser().Deserialize<Dictionary<string,object>>(Utf8.GetString(bytes).TrimStart('\uFEFF'));
            }
        }
        internal static byte[] ReadApprovedKey(string folder)
        {
            var approval=ReadSmall(Path.Combine(folder,"relay-approved-v1.json"));
            if(!V1(approval) || !Equals(Field(approval,"enabled"),true) ||
                !Equals(Field(approval,"provider"),"ntfy.sh"))return null;
            var pair=ReadSmall(Path.Combine(folder,"fast-pair.json"));
            string text=Field(pair,"key") as string;
            if(!V1(pair) || text==null || text.Length!=44)return null;
            byte[] key=Convert.FromBase64String(text);
            return key.Length==32?key:null;
        }
        static byte[] Sign(byte[] key,string text)
        {
            using(var hmac=new HMACSHA256(key))return hmac.ComputeHash(Encoding.ASCII.GetBytes(text));
        }
        internal static string Topic(byte[] key)
        {
            byte[] bytes=Sign(key,"qibai-relay-topic-v1");
            return "q-"+BitConverter.ToString(bytes,0,20).Replace("-","").ToLowerInvariant();
        }
        static bool Same(byte[] expected,byte[] actual)
        {
            if(actual==null || actual.Length!=expected.Length)return false;
            int different=0;
            for(int i=0;i<expected.Length;i++)different|=actual[i]^expected[i];
            return different==0;
        }
        internal static string OpenPacket(byte[] master,string packet)
        {
            if(master==null || master.Length!=32 || packet==null || packet.Length>MaxPacket ||
                !packet.StartsWith("E1 ",StringComparison.Ordinal))return null;
            int split=packet.IndexOf(' ',3);
            if(split<=3 || packet.Length-split-1!=44)return null;
            try{
                byte[] tag=Convert.FromBase64String(packet.Substring(split+1));
                byte[] auth=Sign(master,"qibai-relay-auth-v1");
                if(!Same(Sign(auth,packet.Substring(0,split)),tag))return null;
                byte[] encrypted=Convert.FromBase64String(packet.Substring(3,split-3));
                if(encrypted.Length<32 || encrypted.Length%16!=0)return null;
                var iv=new byte[16];
                Buffer.BlockCopy(encrypted,0,iv,0,16);
                using(var aes=Aes.Create()){
                    aes.Mode=CipherMode.CBC;
                    aes.Padding=PaddingMode.PKCS7;
                    using(var cipher=aes.CreateDecryptor(Sign(master,"qibai-relay-aes-v1"),iv))
                        return Utf8.GetString(cipher.TransformFinalBlock(encrypted,16,encrypted.Length-16));
                }
            }catch(FormatException){return null;}
             catch(CryptographicException){return null;}
             catch(DecoderFallbackException){return null;}
        }

        // Copy only the one authenticated completion. History, display text
        // and unrelated fields in an envelope never enter the pet's UI.
        internal static string CompletionFeed(string threadId,string plaintext)
        {
            if(String.IsNullOrEmpty(plaintext) || plaintext.Length>MaxPacket)return null;
            var json=Parser();
            var obj=json.Deserialize<Dictionary<string,object>>(plaintext);
            Guid turn; DateTimeOffset observed,finished;
            var style=DateTimeStyles.AssumeUniversal|DateTimeStyles.AdjustToUniversal;
            if(!V1(obj) || !Equals(Field(obj,"threadId"),threadId) ||
                !Equals(Field(obj,"state"),"completed") || !Guid.TryParse(Field(obj,"turnId") as string,out turn) ||
                !DateTimeOffset.TryParse(Field(obj,"observedAt") as string,CultureInfo.InvariantCulture,style,out observed) ||
                !DateTimeOffset.TryParse(Field(obj,"completedAt") as string,CultureInfo.InvariantCulture,style,out finished) ||
                observed>DateTimeOffset.UtcNow.AddMinutes(2) || finished>observed.AddMinutes(2))return null;
            string id=turn.ToString("D"),at=finished.ToString("o");
            return json.Serialize(new {schema=1,threadId=threadId,turnId=id,
                state="completed",summary="本轮任务已完成",observedAt=observed.ToString("o"),
                completedAt=at,completions=new[]{new{turnId=id,at=at}}});
        }
        internal static string DecodeLine(byte[] key,string topic,string threadId,string line)
        {
            if(line==null || line.Length>MaxLine)return null;
            try{
                var row=Parser().Deserialize<Dictionary<string,object>>(line);
                if(!Equals(Field(row,"event"),"message") || !Equals(Field(row,"topic"),topic))return null;
                return CompletionFeed(threadId,OpenPacket(key,Field(row,"message") as string));
            }catch(ArgumentException){return null;}
             catch(InvalidOperationException){return null;}
             catch(FormatException){return null;}
             catch(OverflowException){return null;}
        }

        void ReadLines(Stream stream,byte[] key,string topic)
        {
            var chunk=new byte[4096];
            var line=new byte[MaxLine];
            int used=0,count;
            bool dropping=false;
            while(!stop.WaitOne(0) && (count=stream.Read(chunk,0,chunk.Length))>0){
                for(int i=0;i<count;i++){
                    byte b=chunk[i];
                    if(b!=10){
                        if(used<line.Length)line[used++]=b;else dropping=true;
                        continue;
                    }
                    if(!dropping && used>0){
                        string plain=null;
                        try{plain=DecodeLine(key,topic,threadId,Utf8.GetString(line,0,used));}
                        catch(DecoderFallbackException){}
                        if(plain!=null && !stop.WaitOne(0))receive(plain);
                    }
                    dropping=false;used=0;
                }
            }
        }
        static bool Recoverable(Exception e)
        {
            return e is IOException || e is WebException || e is UnauthorizedAccessException ||
                e is System.Security.SecurityException || e is ArgumentException || e is FormatException ||
                e is InvalidOperationException || e is CryptographicException || e is OverflowException;
        }
        void Run()
        {
            int delay=600;
            try{
                while(!stop.WaitOne(0)){
                    int wait=2000;
                    try{
                        byte[] key=ReadApprovedKey(directory);
                        if(key!=null){
                            wait=delay;
                            string topic=Topic(key);
                            var request=(HttpWebRequest)WebRequest.Create("https://ntfy.sh/"+topic+"/json");
                            request.Method="GET";request.Accept="application/x-ndjson, application/json";
                            request.AllowAutoRedirect=false;request.Timeout=10000;request.ReadWriteTimeout=100000;
                            request.AutomaticDecompression=DecompressionMethods.None;
                            request.UseDefaultCredentials=false;
                            request.CachePolicy=new RequestCachePolicy(RequestCacheLevel.NoCacheNoStore);
                            request.Headers[HttpRequestHeader.CacheControl]="no-cache, no-store";
                            // Legacy .NET executables can start with TLS 1.0-only client defaults.
                            // Honor system defaults on current runtimes; otherwise opt into TLS 1.2.
                            var tls=ServicePointManager.SecurityProtocol;
                            if(tls!=0 && ((int)tls & (3072|12288))==0)
                                ServicePointManager.SecurityProtocol=(SecurityProtocolType)3072;
                            lock(gate){if(disposed)break;pending=request;}
                            int checking=0;
                            using(var approvalCheck=new Timer(delegate {
                                if(Interlocked.Exchange(ref checking,1)!=0)return;
                                try {
                                    if(!Same(key,ReadApprovedKey(directory)))request.Abort();
                                }catch(Exception e){if(!Recoverable(e))throw;request.Abort();}
                                finally{Interlocked.Exchange(ref checking,0);}
                            },null,4000,4000)){
                                try{
                                    using(var response=(HttpWebResponse)request.GetResponse()){
                                        if(response.StatusCode==HttpStatusCode.OK){
                                            delay=600; wait=delay;
                                            using(var stream=response.GetResponseStream())ReadLines(stream,key,topic);
                                        }
                                    }
                                }finally{lock(gate){if(pending==request)pending=null;}}
                            }
                        }
                    }catch(Exception e){if(!Recoverable(e))throw;}
                    delay=Math.Min(12000,delay*2);
                    if(stop.WaitOne(wait))break;
                }
            }finally{lock(gate){pending=null;}stop.Dispose();}
        }
        public void Dispose()
        {
            lock(gate){
                if(disposed)return;
                disposed=true;stop.Set();
                if(pending!=null)pending.Abort();
            }
        }
    }
}
