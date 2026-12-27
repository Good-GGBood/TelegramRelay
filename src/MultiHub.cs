using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

static partial class Relay {
    static readonly int SelfPid=Process.GetCurrentProcess().Id;
    internal const int MaxLanes=8, AutoMin=2, AutoMax=5;
    internal static int InitialCount(int mode){return mode==0?AutoMin:mode;}
    static volatile MultiHub hub;
    internal static int ModeCount {get{return profile==null?1:profile.ModeCount;}}
    internal static bool Multi {get{return ModeCount!=1;}}
    internal static bool Adaptive {get{return ModeCount==0;}}
    internal static int Wanted {get{var h=hub;return h==null?InitialCount(ModeCount):h.Target;}}
    internal static int ReadyCount {get{var h=hub;return h==null?0:Math.Min(h.Lanes.Length,h.Target);}}
    internal static bool Shortfall {get{return Multi && ReadyCount<Wanted;}}
    internal static Line[] Workers {
        get {var h=hub;return h==null?new Line[0]:h.Lanes.Select(l=>l.Node).ToArray();}
    }
    static string[] CurrentTags(){return Workers.Skip(1).Select(n=>n.Tag).ToArray();}
    static bool SameEndpoint(Line a,Line b) {
        return a.Tag==b.Tag || (a.Port==b.Port && String.Equals(a.Host,b.Host,StringComparison.OrdinalIgnoreCase));
    }
    internal static bool WorkerExited {get{var h=hub;return h!=null && h.Lanes.Any(l=>!l.Worker.Alive);}}
    internal static bool Offline {get{var h=hub;return h!=null && h.Lanes.Length==0;}}
    internal static HashSet<int> Forwarded() {
        var current=hub;return current==null?null:current.Forwarded();
    }
    internal sealed class Traffic {
        internal Line Node;
        internal long Down,Up;
        internal int Connections;
        internal double Download,Upload;
    }
    internal static Traffic[] Sample() {
        var current=hub;
        return current==null?new Traffic[0]:current.Lanes.Select(l=>l.Sample()).ToArray();
    }
    sealed class Lane : IDisposable {
        internal readonly Line Node;
        internal readonly Probe Worker;
        internal int Connections,Failures;
        internal long AvoidUntil;
        internal long Down,Up;
        long lastDown,lastUp;
        readonly Stopwatch clock=Stopwatch.StartNew();
        double downRate,upRate;
        internal readonly double Weight;
        internal double Load(){
            var t=Sample();
            // An idle Telegram control socket should cost less than a busy file stream.
            double capacity=Weight>0?Weight:1048576;
            return t.Connections+1+Math.Min(1.5,(t.Download+t.Upload)/capacity);
        }
        internal Lane(Line x,CancellationToken token) {
            Node=x;
            Weight=Quality(x);
            Worker=new Probe(x,token);
            try {
                try {Check(token);}
                catch(OperationCanceledException){throw;}
                catch {token.ThrowIfCancellationRequested();Check(token);}
            }catch {Dispose();throw;}
        }
        internal void Check(CancellationToken token) {
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(6500);
                try {Verify(Worker.Port,Worker.Password,limit.Token);}
                catch(OperationCanceledException){token.ThrowIfCancellationRequested();throw new TimeoutException();}
            }
        }
        internal Traffic Sample(){
            long d=Interlocked.Read(ref Down),u=Interlocked.Read(ref Up);
            lock(clock) {
                double seconds=clock.Elapsed.TotalSeconds;
                if(seconds>=0.85){
                    downRate=(d-lastDown)/seconds;upRate=(u-lastUp)/seconds;
                    lastDown=d;lastUp=u;clock.Restart();
                }
                return new Traffic{Node=Node,Down=d,Up=u,Download=downRate,Upload=upRate,Connections=Connections};
            }
        }
        public void Dispose(){Worker.Dispose();}
    }

    // Only the local SOCKS5 greeting is terminated here. Each entire CONNECT stream is pinned
    // to one authenticated worker; Xray still enforces the Telegram-only routing rules.
    sealed class MultiHub : IDisposable {
        internal volatile Lane[] Lanes;
        internal volatile int Target;
        internal readonly AutoSizer Sizer;
        internal DateTime NextCheck=DateTime.UtcNow.AddSeconds(45);
        internal DateTime NextFill=DateTime.MinValue;
        readonly Stopwatch interval=Stopwatch.StartNew();
        long lastBytes;
        readonly object sync=new object();
        readonly HashSet<Flow> clients=new HashSet<Flow>();
        readonly Dictionary<string,DateTime> retry=new Dictionary<string,DateTime>();
        internal readonly CancellationTokenSource Lifetime=new CancellationTokenSource();
        TcpListener listening;
        bool closed;
        internal MultiHub(Lane first,int mode){
            Target=InitialCount(mode);
            if(mode==0)Sizer=new AutoSizer();
            Lanes=new[]{first};
        }
        internal void Adapt(){
            if(Sizer==null)return;
            lock(sync){
                if(closed || Lanes.Length==0)return;
                long total=Lanes.Sum(l=>Interlocked.Read(ref l.Down)+Interlocked.Read(ref l.Up));
                double seconds=interval.Elapsed.TotalSeconds;
                if(seconds>=8) {
                    double rate=Math.Max(0,total-lastBytes)/seconds;
                    interval.Restart();lastBytes=total;
                    int before=Target;
                    Target=Sizer.Next(Target,Lanes.Length,rate,Lanes.Sum(l=>l.Connections));
                    if(Target>before)NextFill=DateTime.MinValue;
                }
                // A downshift only affects future connections. Retire extra workers once idle.
                var idle=Lanes.Skip(Target).Where(l=>l.Connections==0).ToArray();
                if(idle.Length!=0){
                    Lanes=Lanes.Except(idle).ToArray();
                    foreach(var l in idle)l.Dispose();
                    lastBytes=Lanes.Sum(l=>Interlocked.Read(ref l.Down)+Interlocked.Read(ref l.Up));
                    interval.Restart();
                }
            }
        }
        internal HashSet<int> Forwarded(){
            lock(sync)return new HashSet<int>(clients.Where(f=>Interlocked.Read(ref f.Replies)>32).Select(f=>f.ClientPort));
        }
        internal bool Cooling(Line x) {
            DateTime until;
            lock(sync)return retry.TryGetValue(x.Tag,out until) && until>DateTime.UtcNow;
        }
        internal void Failed(Line x){lock(sync)retry[x.Tag]=DateTime.UtcNow.AddMinutes(2);}
        internal void Add(Lane extra) {
            lock(sync) {
                if(closed || Lanes.Length>=Target || Lanes.Any(l=>SameEndpoint(l.Node,extra.Node))){extra.Dispose();return;}
                Lanes=Lanes.Concat(new[]{extra}).ToArray();
            }
        }
        internal void Remove(Lane old,bool failure=true) {
            lock(sync) {
                if(!Lanes.Contains(old))return;
                if(failure)Failed(old.Node);
                Lanes=Lanes.Where(l=>l!=old).ToArray();
                old.Dispose();
            }
        }
        internal TcpListener Start(int port) {
            var socket=new TcpListener(IPAddress.Loopback,port);
            socket.ExclusiveAddressUse=true;
            try {PrivateSocket(socket.Server);socket.Start(128);AcceptLoop(socket);return socket;}
            catch{socket.Stop();throw;}
        }
        internal void Bind(int port){listening=Start(port);}
        internal void Swap(TcpListener fresh){
            lock(sync) {
                listening.Stop();listening=fresh;
                foreach(var f in clients.ToArray())f.Abort();
            }
        }
        async void AcceptLoop(TcpListener source) {
            while(true){
                TcpClient client=null;
                try {
                    client=await source.AcceptTcpClientAsync().ConfigureAwait(false);
                    var flow=new Flow(client);
                    lock(sync) {
                        if(closed || clients.Count>=256){flow.Close();continue;}
                        clients.Add(flow);
                    }
                    Serve(flow);
                } catch(ObjectDisposedException){if(client!=null)client.Close();return;}
                  catch {if(client!=null)client.Close();else return;}
            }
        }
        sealed class Flow {
            internal readonly TcpClient Client,Remote=new TcpClient();
            internal readonly int ClientPort;
            internal long Replies,Sent;
            internal Flow(TcpClient c) {
                PrivateSocket(c.Client);PrivateSocket(Remote.Client);
                Client=c;c.NoDelay=true;
                ClientPort=((IPEndPoint)c.Client.RemoteEndPoint).Port;
            }
            internal void Close(){try{Client.Close();}catch{}try{Remote.Close();}catch{}}
            internal void Abort(){
                try{Client.LingerState=new LingerOption(true,0);}catch{}
                Close();
            }
            internal async Task Pipe(Stream from,Stream to,Lane lane,bool download) {
                var buf=new byte[32768];
                for(;;){
                    int n=await from.ReadAsync(buf,0,buf.Length).ConfigureAwait(false);
                    if(n<=0)return;
                    await to.WriteAsync(buf,0,n).ConfigureAwait(false);
                    if(download){Interlocked.Add(ref lane.Down,n);Interlocked.Add(ref Replies,n);}
                    else {Interlocked.Add(ref lane.Up,n);Interlocked.Add(ref Sent,n);}
                }
            }
        }
        static async Task<byte[]> Receive(Stream s,int size){
            var data=new byte[size];
            for(int pos=0;pos<size;){
                int n=await s.ReadAsync(data,pos,size-pos).ConfigureAwait(false);
                if(n==0)throw new EndOfStreamException();
                pos+=n;
            }
            return data;
        }
        Lane Acquire() {
            lock(sync) {
                // Prefer the measured faster worker, but send the next concurrent stream to
                // an idle peer. Bound the weight ratio so neither worker is starved.
                var a=Lanes.Where(l=>Allowed(l.Node) && l.Worker.Alive).Take(Target).ToArray();
                if(closed || a.Length==0)throw new IOException();
                double top=a.Max(l=>l.Weight);
                long now=DateTime.UtcNow.Ticks;
                var best=a.OrderBy(l=>Interlocked.Read(ref l.AvoidUntil)>now)
                    .ThenBy(l=>l.Failures)
                    .ThenBy(l=>l.Connections==0?0:1)
                    .ThenBy(l=>l.Load()*(top<=0?1:l.Weight<=0?1.5:Math.Min(2,Math.Sqrt(top/l.Weight))))
                    .First();
                Interlocked.Increment(ref best.Connections);
                return best;
            }
        }
        async void Serve(Flow flow) {
            Lane lane=null;
            try {
                var local=flow.Client.GetStream();
                NetworkStream remote;
                using(var limit=new CancellationTokenSource(8000))
                using(limit.Token.Register(flow.Close)) {
                    var greeting=await Receive(local,2).ConfigureAwait(false);
                    if(greeting[0]!=5 || greeting[1]==0)return;
                    var methods=await Receive(local,greeting[1]).ConfigureAwait(false);
                    if(!methods.Contains((byte)0)){Send(local,new byte[]{5,255});return;}
                    lane=Acquire();
                    remote=Login(flow.Remote,lane.Worker.Port,lane.Worker.Password);
                    Send(local,new byte[]{5,0});
                }
                var upload=flow.Pipe(local,remote,lane,false);
                var download=flow.Pipe(remote,local,lane,true);
                await Task.WhenAny(upload,download).ConfigureAwait(false);
                flow.Close();
                await Task.WhenAll(upload,download).ConfigureAwait(false);
            } catch { /* A disconnected client only ends its own stream. */ }
            finally {
                flow.Close();
                if(lane!=null){
                    // The worker can accept SOCKS even when its remote dial fails. Steer
                    // subsequent attempts elsewhere without replaying any client data.
                    if(Interlocked.Read(ref flow.Sent)>=64 && Interlocked.Read(ref flow.Replies)<=10)
                        Interlocked.Exchange(ref lane.AvoidUntil,DateTime.UtcNow.AddSeconds(20).Ticks);
                    Interlocked.Decrement(ref lane.Connections);
                }
                lock(sync)clients.Remove(flow);
            }
        }
        public void Dispose(){
            lock(sync) {
                if(closed)return;
                closed=true;Lifetime.Cancel();
                if(listening!=null)listening.Stop();
                foreach(var f in clients.ToArray())f.Abort();
                foreach(var l in Lanes)l.Dispose();
                Lanes=new Lane[0];
            }
        }
    }
}
