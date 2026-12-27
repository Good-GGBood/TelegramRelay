using System;
using System.Net;
using System.Net.Sockets;
using System.IO;
using System.Text;
using System.Linq;
using System.Net.Security;
using System.Security.Authentication;
using System.Diagnostics;
using System.Threading;
using System.Text.RegularExpressions;

sealed class Measurement {
    public int FirstByte,Bytes;
    public double Rate;
    public string Result;
}
static partial class Relay {
    sealed class Probe : IDisposable {
        internal readonly int Port;
        internal readonly string Password=Guid.NewGuid().ToString("N");
        Process process;
        internal bool Alive {get{try{return process!=null && !process.HasExited;}catch{return false;}}}
        public Probe(Line x,CancellationToken token) {
            using(var sock=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)) {
                sock.ExclusiveAddressUse=true;
                sock.Bind(new IPEndPoint(IPAddress.Loopback,0));
                Port=((IPEndPoint)sock.LocalEndPoint).Port;
            }
            if(Port==Relay.Port)throw new IOException();
            process=Launch(Config(x,Port,Password));
            try {WaitReady(process,Port,token);}catch{Dispose();throw;}
        }
        public void Dispose() {Kill(process);process=null;}
    }
    static void Send(Stream s,byte[] buf) {s.Write(buf,0,buf.Length);}
    static NetworkStream Login(TcpClient client,int port,string password) {
        PrivateSocket(client.Client);
        client.ReceiveTimeout=9000;client.SendTimeout=5000;client.NoDelay=true;
        client.Connect(IPAddress.Loopback,port);
        NetworkStream raw=client.GetStream();
        byte method=password==null?(byte)0:(byte)2;
        Send(raw,new byte[]{5,1,method});
        if(!Read(raw,2).SequenceEqual(new byte[]{5,method}))throw new IOException();
        if(password!=null) {
            Send(raw,new byte[]{1,4,116,101,115,116,(byte)password.Length}.Concat(Encoding.ASCII.GetBytes(password)).ToArray());
            if(!Read(raw,2).SequenceEqual(new byte[]{1,0}))throw new IOException();
        }
        return raw;
    }
    static SslStream Open(TcpClient client,int port,string password,string host) {
        NetworkStream raw=Login(client,port,password);
        Send(raw,new byte[]{5,1,0,3,(byte)host.Length}.Concat(Encoding.ASCII.GetBytes(host)).Concat(new byte[]{1,187}).ToArray());
        byte[] h=Read(raw,4);
        if(h[0]!=5 || h[1]!=0) throw new IOException();
        Read(raw,2+(h[3]==1?4:h[3]==4?16:Read(raw,1)[0]));
        var tls=new SslStream(raw,false);
        try { tls.AuthenticateAsClient(host,null,SslProtocols.Tls12,false);return tls; }
        catch { tls.Dispose();throw; }
    }
    // Timeout and cancellation also cover a pending TLS handshake.
    static T Request<T>(int port,string password,string host,string request,CancellationToken token,Func<SslStream,T> read) {
        using(var tcp=new TcpClient())
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token))
        using(limit.Token.Register(()=>tcp.Close())) {
            limit.CancelAfter(15500);
            try {
                token.ThrowIfCancellationRequested();
                using(var tls=Open(tcp,port,password,host)) {
                    Send(tls,Encoding.ASCII.GetBytes(request+"Host: "+host+"\r\nAccept-Encoding: identity\r\nConnection: close\r\n\r\n"));
                    return read(tls);
                }
            } catch {token.ThrowIfCancellationRequested(); if(limit.IsCancellationRequested)throw new TimeoutException();throw;}
        }
    }
    static void Verify(int port,string password,CancellationToken token) {
        string head=Request(port,password,"core.telegram.org","HEAD / HTTP/1.1\r\n",token,
            tls=>Encoding.ASCII.GetString(Read(tls,12)));
        if(!Regex.IsMatch(head,@"^HTTP/1\.[01] [23]\d\d"))throw new IOException();
    }
    static string Headers(SslStream tls) {
        var buf=new byte[16384];
        for(int i=0;i<buf.Length;i++) {
            int v=tls.ReadByte();
            if(v<0)throw new EndOfStreamException();
            buf[i]=(byte)v;
            if(i>=3 && v==10 && buf[i-1]==13 && buf[i-2]==10 && buf[i-3]==13)
                return Encoding.ASCII.GetString(buf,0,i+1);
        }
        throw new InvalidDataException();
    }
    const int SampleSize=1048576;
    static string target;
    static string Resolve(Probe p,CancellationToken token) {
        string headers=Request(p.Port,p.Password,"telegram.org","GET /dl/desktop/win64 HTTP/1.1\r\n",token,Headers);
        string loc=Regex.Match(headers,@"(?im)^Location:[ \t]*([^\r\n]+)").Groups[1].Value.Trim();
        Uri u;
        if(!Uri.TryCreate(loc,UriKind.Absolute,out u) || u.Scheme!="https" || u.Host!="td.telegram.org" ||
            u.Port!=443 || u.UserInfo!="" || !Regex.IsMatch(u.AbsolutePath,@"^/[A-Za-z0-9_./-]+\.exe$"))
            throw new InvalidDataException();
        return u.PathAndQuery;
    }
    // Only the first MiB of a Telegram CDN response is timed; nothing is saved or executed.
    internal static Measurement Measure(Line x,CancellationToken token) {
        if(!Allowed(x))return new Measurement{Result="已禁用"};
        var result=new Measurement();
        try {
            token.ThrowIfCancellationRequested();
            using(var p=new Probe(x,token)) {
                if(target==null)target=Resolve(p,token);
                var watch=Stopwatch.StartNew();
                return Request(p.Port,p.Password,"td.telegram.org",
                    "GET "+target+" HTTP/1.1\r\nRange: bytes=0-"+(SampleSize-1)+"\r\n",token,tls=>{
                    string headers=Headers(tls);
                    result.FirstByte=Math.Max(1,(int)watch.ElapsedMilliseconds);
                    if(!headers.StartsWith("HTTP/1.1 206") ||
                       !Regex.IsMatch(headers,@"(?im)^Content-Range:\s*bytes 0-1048575/") ||
                       Regex.IsMatch(headers,@"(?im)^Transfer-Encoding:")) {
                        target=null; throw new InvalidDataException();
                    }
                    byte[] buffer=new byte[32768];
                    tls.ReadTimeout=3500;
                    watch.Restart();
                    while(result.Bytes<SampleSize && watch.ElapsedMilliseconds<8000) {
                        token.ThrowIfCancellationRequested();
                        int n;
                        try {n=tls.Read(buffer,0,Math.Min(buffer.Length,SampleSize-result.Bytes));}
                        catch(IOException) {if(result.Bytes>=65536)break;throw;}
                        if(n<=0)break;
                        result.Bytes+=n;
                    }
                    token.ThrowIfCancellationRequested();
                    if(result.Bytes<65536)throw new TimeoutException();
                    result.Rate=result.Bytes/Math.Max(0.001,watch.Elapsed.TotalSeconds);
                    result.Result=result.Bytes==SampleSize?"完成":"部分采样";
                    return result;
                });
            }
        } catch (OperationCanceledException){throw;}
          catch (InvalidDataException){ result.Result="测速源异常"; }
          catch (TimeoutException){result.Result="超时";}
          catch {result.Result="测试失败";}
        token.ThrowIfCancellationRequested();
        return result;
    }
}
