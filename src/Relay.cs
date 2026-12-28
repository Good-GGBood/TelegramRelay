using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("TelegramRelay")]
[assembly: AssemblyDescription("本机 Telegram SOCKS5 转发器")]
[assembly: AssemblyVersion("2.7.1.0")]
[assembly: AssemblyProduct("TelegramRelay")]
[assembly: AssemblyCompany("Good-GGBood")]

static partial class Relay {
    internal const int DefaultPort = 10808;
    internal static int Port=DefaultPort;
    internal static bool PortChanged;
    internal static string Link {get{return "tg://socks?server=127.0.0.1&port="+Port;}}
    const string Digest = "1ca7a2cf61ba2c5d20b21a80d405b57933939751081cb289f07bd8ddf7cc3185";
    static readonly string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime");
    static readonly string Core = Path.Combine(Dir,"xray.exe");
    static readonly string[] Networks = "91.108.56.0/22 91.108.4.0/22 91.108.8.0/22 91.108.16.0/22 91.108.12.0/22 149.154.160.0/20 91.105.192.0/23 91.108.20.0/22 185.76.151.0/24 2001:b28:f23d::/48 2001:b28:f23f::/48 2001:67c:4e8::/48 2001:b28:f23c::/48 2a0a:f280::/32".Split(' ');
    static readonly object Gate = new object();
    static Process child;
    static volatile bool closing;
    static IntPtr job;
    static List<Line> lines = new List<Line>();

    static Profile profile;
    static Line active;
    static Line pending;
    static Socket reserved;
    internal static Line Pending {get{return pending;}}
    internal static Line DisplayLine {get{return pending??active;}}
    internal static int ProcessId {
        get {lock(Gate)return hub!=null?SelfPid:child==null || child.HasExited?0:child.Id;}
    }
    public static string Source="";
    public static string Host { get { return profile==null?"":profile.Host; } }
    public static string SubscriptionFormat {get{return profile==null?"":profile.Format;}}
    public static string Selected { get { return active==null?"":active.Name; } }
    public static Line Active { get { return active; } }
    public static Line[] Nodes { get { return lines.ToArray(); } }
    public static int Count { get {return lines.Count;} }
    public static bool Running { get { lock(Gate) return hub!=null || (child!=null && !child.HasExited); } }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr attr,string name);
    [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr h,IntPtr p);
    [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr h,int type,IntPtr info,uint length);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetHandleInformation(IntPtr handle,uint mask,uint flags);
    // Process.Start redirects stdin, which enables handle inheritance on .NET Framework.
    // Never let a later worker inherit a listener or an address held for manual activation.
    static void PrivateSocket(Socket socket) {
        if(!SetHandleInformation(socket.Handle,1,0))throw new SocketException(Marshal.GetLastWin32Error());
    }
    static void CreateJob() {
        if(job!=IntPtr.Zero) return;
        IntPtr h=CreateJobObject(IntPtr.Zero,null);
        if(h==IntPtr.Zero) return;
        // 64-bit JOBOBJECT_EXTENDED_LIMIT_INFORMATION, KILL_ON_JOB_CLOSE.
        byte[] data = new byte[144];
        BitConverter.GetBytes((uint)0x2000).CopyTo(data,16);
        IntPtr ptr=Marshal.AllocHGlobal(data.Length);
        try {
            Marshal.Copy(data,0,ptr,data.Length);
            if(SetInformationJobObject(h,9,ptr,(uint)data.Length)) job=h; else CloseHandle(h);
        } finally { Marshal.FreeHGlobal(ptr); }
    }

    internal static byte[] Config(Line x,int port,string password) {
        // Only the node dialer and the lookup of its hostname use the physical interface.
        // This avoids passing the provider's REALITY handshake through an existing virtual adapter.
        var adapters=NetworkInterface.GetAllNetworkInterfaces().Where(n=>
            n.OperationalStatus==OperationalStatus.Up &&
            (n.NetworkInterfaceType==NetworkInterfaceType.Ethernet || n.NetworkInterfaceType==NetworkInterfaceType.Wireless80211) &&
            n.GetIPProperties().GatewayAddresses.Any(a=>a.Address.AddressFamily==AddressFamily.InterNetwork) &&
            n.GetIPProperties().DnsAddresses.Any(ip=>ip.AddressFamily==AddressFamily.InterNetwork));
        var nic=adapters.OrderByDescending(n=>n.NetworkInterfaceType==NetworkInterfaceType.Ethernet).FirstOrDefault();
        var opts=new Dictionary<string,object>();
        var dial=new Dictionary<string,object>();
        object dns=null;
        if(nic!=null) {
            var resolvers=nic.GetIPProperties().DnsAddresses.Where(ip=>ip.AddressFamily==AddressFamily.InterNetwork)
                .Select(ip=>ip.ToString()).Distinct().Take(2).ToArray();
            opts["interface"]=nic.Name; opts["domainStrategy"]="ForceIPv4"; dial["interface"]=nic.Name;
            dns=new { servers=resolvers,queryStrategy="UseIPv4",tag="node-dns" };
        }

        var stream=new Dictionary<string,object> {
            {"network",x.Network},{"security",x.Security},{"sockopt",opts}
        };
        if(x.Security=="reality") stream["realitySettings"]=new {serverName=x.Sni,fingerprint=x.Fingerprint,
            password=x.Key,shortId=x.Sid,spiderX="/"};
        else if(x.Security=="tls")stream["tlsSettings"]=new {serverName=x.Sni,fingerprint=x.Fingerprint};
        if(x.Network=="ws")stream["wsSettings"]=new {path=x.Path,host=x.WebHost};
        if(x.Network=="grpc")stream["grpcSettings"]=new {serviceName=x.Path};
        if(x.Network=="httpupgrade")stream["httpupgradeSettings"]=new {path=x.Path,host=x.WebHost};
        object remote;
        switch(x.Protocol) {
            case "trojan": remote=new {servers=new[]{new {address=x.Host,port=x.Port,password=x.Id}}};break;
            case "vless": remote=new {address=x.Host,port=x.Port,id=x.Id,encryption="none",flow=x.Flow};break;
            case "vmess": remote=new {address=x.Host,port=x.Port,id=x.Id,security=x.Cipher};break;
            case "shadowsocks": remote=new {address=x.Host,port=x.Port,method=x.Cipher,password=x.Id};break;
            default: throw new InvalidDataException();
        }
        object auth=password==null ? (object)new {auth="noauth",udp=false} :
            new {auth="password",accounts=new[]{new {user="test",pass=password}},udp=false};
        var config=new {
            log=new {loglevel="none"}, dns=dns,
            inbounds=new[]{new {tag="app",listen="127.0.0.1",port=port,protocol="socks",settings=auth}},
            outbounds=new object[]{
                new {protocol="blackhole",tag="deny"},
                new {protocol=x.Protocol,tag="relay",settings=remote,streamSettings=stream},
                new {protocol="freedom",tag="lookup",streamSettings=new {sockopt=dial}}
            },
            routing=new {domainStrategy="AsIs",rules=new object[]{
                new {type="field",inboundTag=new[]{"node-dns"},outboundTag="lookup"},
                new {type="field",inboundTag=new[]{"app"},domain=new[]{"domain:telegram.org","domain:t.me","domain:telegram.me","domain:telegram-cdn.org","domain:telesco.pe"},outboundTag="relay"},
                new {type="field",inboundTag=new[]{"app"},ip=Networks,outboundTag="relay"},
                new {type="field",inboundTag=new[]{"app"},outboundTag="deny"}
            }}
        };
        return Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(config));
    }

    static void Kill(Process p) {
        if(p==null) return;
        try { if(!p.HasExited) { p.Kill(); p.WaitForExit(2000); } } catch {}
        p.Dispose();
    }
    static void Stop() {
        lock(Gate) {
            if(hub!=null){hub.Dispose();hub=null;}
            Kill(child);child=null;active=null;
            if(reserved!=null){reserved.Dispose();reserved=null;}
        }
    }
    // A bound, non-listening socket holds the old address without accepting any Telegram traffic.
    static void HoldPort() {
        lock(Gate) {
            if(closing || reserved!=null || child!=null || hub!=null)return;
            var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp);
            try {
                PrivateSocket(s);
                s.ExclusiveAddressUse=true;
                s.Bind(new IPEndPoint(IPAddress.Loopback,Port));
                reserved=s;
            } catch(SocketException){s.Dispose();}
        }
    }
    static string PauseAt(Profile next,List<Line> nodes,Line choice,string source) {
        var saved=next.PendingTag;
        int before=next.LocalPort;
        next.PendingTag=choice.Tag;next.LocalPort=Port;
        try {next.Save();}
        catch {
            next.PendingTag=saved;next.LocalPort=before;
            return "无法保存待启用节点，未改变原连接。";
        }
        Stop();
        pending=choice;profile=next;lines=nodes;Source=source;
        HoldPort();
        return null;
    }
    internal static string Stage(Line choice) {
        if(choice==null || profile==null || !lines.Contains(choice))return "请重新选择节点。";
        if(!Allowed(choice))return BlockReason(choice);
        if(choice==DisplayLine && (Running || pending!=null))return null;
        return PauseAt(profile,lines,choice,Source);
    }
    internal static void Close() {
        closing=true; Stop();
        lock(Gate) { if(job!=IntPtr.Zero) {CloseHandle(job);job=IntPtr.Zero;} }
    }

    static Process Launch(byte[] conf) {
        lock(Gate) {
            if(closing)throw new OperationCanceledException();
            CreateJob();
            var start=new ProcessStartInfo(Core,"run -format json -c stdin:") {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Dir,
                RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true
            };
            Process p=Process.Start(start);
            try {
                if(job!=IntPtr.Zero) AssignProcessToJobObject(job,p.Handle);
                p.BeginErrorReadLine();p.BeginOutputReadLine();
                using(Stream input=p.StandardInput.BaseStream)input.Write(conf,0,conf.Length);
                return p;
            } catch { Kill(p);throw; }
        }
    }
    static byte[] Read(Stream s,int n) {
        byte[] b=new byte[n]; int i=0;
        while(i<n) { int k=s.Read(b,i,n-i); if(k==0) throw new EndOfStreamException(); i+=k; }
        return b;
    }

    static void WaitReady(Process p,int port,CancellationToken token) {
        for(int i=0;i<65 && !closing && !p.HasExited;i++) {
            token.ThrowIfCancellationRequested();
            if(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(
                ep=>ep.Port==port && ep.Address.Equals(IPAddress.Loopback)))return;
            Thread.Sleep(50);
        }
        throw new IOException();
    }
    static int FreePort(int preferred) {
        using(var s=new Socket(AddressFamily.InterNetwork,SocketType.Stream,ProtocolType.Tcp)) {
            try {
                s.ExclusiveAddressUse=true;
                s.Bind(new IPEndPoint(IPAddress.Loopback,preferred));
                return ((IPEndPoint)s.LocalEndPoint).Port;
            } catch(SocketException) { return 0; }
        }
    }
    internal static bool Trusted() {
        try {
            using(var hash=SHA256.Create()) using(var f=File.OpenRead(Core))
                return BitConverter.ToString(hash.ComputeHash(f)).Replace("-","").ToLowerInvariant()==Digest;
        } catch {return false;}
    }
    static bool Activate(Line x,MultiHub prepared=null) {
        int previous=Port;
        Stop();
        for(int attempt=0;attempt<6 && !closing;attempt++) {
            int port=FreePort(attempt==0?previous:attempt==1 && previous!=DefaultPort?DefaultPort:0);
            if(port==0)continue;
            try {
                if(prepared!=null) {
                    lock(Gate) {
                        if(closing)break;
                        prepared.Bind(port);hub=prepared;
                    }
                } else {
                    byte[] config=Config(x,port,null);
                    lock(Gate)child=Launch(config);
                    WaitReady(child,port,CancellationToken.None);
                    // A second program may have won the race after the bind check.
                    if(child.WaitForExit(180)) { Stop();continue; }
                }
                Port=port;
                if(Port!=previous)PortChanged=true;
                active=x;
                return true;
            } catch {Stop();}
        }
        return false;
    }
    internal static string NewPort(Action<string> status,CancellationToken token) {
        if(!Running || active==null || !Trusted())return "请先连接一个可用节点。";
        status("正在验证新的本机端口…");
        if(hub!=null)return ChangeHubPort(token);
        int old=Port;
        for(int i=0;i<4;i++) {
            token.ThrowIfCancellationRequested();
            int port=FreePort(0);
            if(port==0 || port==old)continue;
            Process replacement=null;
            try {
                replacement=Launch(Config(active,port,null));
                WaitReady(replacement,port,token);
                if(replacement.WaitForExit(170))continue;
                Verify(port,null,token);
                token.ThrowIfCancellationRequested();
                lock(Gate) {
                    if(closing || replacement.HasExited)throw new OperationCanceledException();
                    profile.LocalPort=port;
                    try {profile.Save();}catch {
                        profile.LocalPort=old;
                        return "未能保存端口，仍在使用原端口。";
                    }
                    Process last=child;
                    child=replacement; replacement=null; Port=port;PortChanged=true;
                    Kill(last);
                }
                return null;
            } catch(OperationCanceledException){throw;}
              catch {return "新端口验证失败，仍在使用原端口。";}
            finally {Kill(replacement);}
        }
        return "未分配到空闲端口，仍在使用原端口。";
    }
    static IEnumerable<Line> Candidates(List<Line> source,string preferred) {
        var best=source.FirstOrDefault(x=>x.Tag==preferred);
        if(Allowed(best))yield return best;
        // Interleave regions for fallback. List order is kept stable for the picker.
        var order=source.GroupBy(x=>x.Rank).SelectMany(g=>g.Select((l,i)=>new {l,i})).OrderBy(x=>x.i);
        foreach(var item in order.OrderByDescending(t=>Priority(t.l)))
            if(item.l!=best && Allowed(item.l))yield return item.l;
    }
    static string Apply(Profile proposed,List<Line> nodes,IEnumerable<Line> choices,string source,
                        bool replacing,Action<string> status,CancellationToken token) {
        Line previous=Running?active:null;
        foreach(Line x in choices) {
            if(!Allowed(x))continue;
            token.ThrowIfCancellationRequested();
            if(closing)throw new OperationCanceledException();
            status("验证节点 · "+x.Name);
            MultiHub prepared=null;
            try {
                // The same metered loopback path also provides real single-node speeds.
                prepared=Prepare(x,nodes,proposed,status,token);
            } catch(OperationCanceledException){throw;}
              catch {continue;}
            if(token.IsCancellationRequested || closing) {
                if(prepared!=null)prepared.Dispose();
                throw new OperationCanceledException();
            }
            if(!Activate(x,prepared)) {
                if(prepared!=null)prepared.Dispose();
                Restore(previous);
                return "无法启动转发，请检查本机端口和运行组件。";
            }
            proposed=proposed.Copy();
            proposed.Remember(CurrentTags());
            proposed.Preferred=x.Tag; proposed.LocalPort=Port;proposed.PendingTag=null;
            try {proposed.Save();}
            catch {
                Stop();Restore(previous);
                return "无法保存配置，请检查 runtime 文件夹的写入权限。";
            }
            active=x;pending=null;profile=proposed;lines=nodes;Source=source;
            return null;
        }
        token.ThrowIfCancellationRequested();
        if(replacing)return "新订阅未找到可用节点，未替换原订阅。";
        return Running?"所选节点暂不可用，仍在使用原节点。":"连接失败，请选择其他节点或更换订阅。";
    }
    internal static string Choose(Line target,Action<string> status,CancellationToken token) {
        if(!Trusted())return "转发组件校验失败。";
        if(target==null || !lines.Contains(target))return "请重新选择节点。";
        if(!Allowed(target))return BlockReason(target);
        try {return Apply(profile,lines,new[]{target},Source,false,status,token);}
        finally {if(pending!=null && !Running)HoldPort();}
    }
    internal static string Reload(string replacement,Action<string> status,CancellationToken token) {
        if(!Trusted())return "转发组件校验失败，请检查 runtime 文件夹。";
        if(profile==null) {
            try {
                profile=Profile.Read();
                if(profile.LocalPort>=1024 && profile.LocalPort<=65535)Port=profile.LocalPort;
            }catch {}
        }
        bool changing=replacement!=null;
        if(!changing && profile==null)return "请在设置中添加 HTTPS 订阅链接。";
        string url=changing?replacement:profile.Url;
        if(!Profile.Valid(url))return "请输入完整的 HTTPS 订阅链接。";
        status(changing?"正在检查新订阅…":"正在读取订阅…");
        Profile next;
        List<Line> nodes;
        string source=changing?"订阅已更换":"订阅已更新";
        try {
            next=Profile.Fetch(url,token);
            nodes=next.Parse();
        } catch(Exception ex) {
            token.ThrowIfCancellationRequested();
            if(changing || Running) {
                if(ex is InvalidDataException || ex is FormatException)
                    return "未识别到兼容节点，请检查订阅格式、协议或有效期。";
                return "订阅下载失败，请检查地址和网络。";
            }
            try { next=profile;nodes=profile.Parse();source="正在使用缓存"; }
            catch { return "订阅和缓存均不可用，请更换订阅。"; }
        }
        token.ThrowIfCancellationRequested();
        string preferred=profile==null?null:profile.Preferred;
        if(profile!=null) {
            next.Priority=profile.Priority;
            next.Excluded=profile.Excluded;
            next.BlockedTags=profile.BlockedTags;
            next.NodeCount=profile.ModeCount;
            next.Remember(changing?new string[0]:profile.SavedWorkers);
        }
        if(!nodes.Any(Allowed)) {
            if(!changing && !Running) {lines=nodes;profile=next;Source=source;}
            return "没有允许使用的节点，请解除节点或地区禁用。";
        }
        if(!changing && lines.Count!=0) {
            var byTag=lines.ToDictionary(x=>x.Tag);
            foreach(var n in nodes) {
                Line old;
                if(!byTag.TryGetValue(n.Tag,out old))continue;
                n.Rate=old.Rate;n.FirstByte=old.FirstByte;n.Result=old.Result;n.Measured=old.Measured;
            }
        }
        // Never turn a staged choice into a live relay on a timer, a restart, or a subscription refresh.
        if(profile!=null && !String.IsNullOrEmpty(profile.PendingTag)) {
            var pick=nodes.FirstOrDefault(n=>n.Tag==profile.PendingTag && Allowed(n))??
                nodes.Where(Allowed).OrderByDescending(Priority).First();
            if(changing) {
                pick=null;
                foreach(var candidate in Candidates(nodes,profile.PendingTag)) {
                    token.ThrowIfCancellationRequested();
                    status("验证节点 · "+candidate.Name);
                    try {
                        using(var probe=new Probe(candidate,token))Verify(probe.Port,probe.Password,token);
                        pick=candidate;break;
                    } catch(OperationCanceledException){throw;} catch {}
                }
                if(pick==null)return "新订阅未找到可用节点，未替换原订阅。";
            }
            token.ThrowIfCancellationRequested();
            return PauseAt(next,nodes,pick,source);
        }
        if(!changing && !Running) { lines=nodes;profile=next;Source=source; }
        return Apply(next,nodes,Candidates(nodes,preferred),source,changing,status,token);
    }
}
