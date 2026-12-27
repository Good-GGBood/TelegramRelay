using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Web;
using System.Web.Script.Serialization;

sealed class Line {
    public string Host, Id, Sni, Key, Sid, Name, Protocol, Network, Flow, Security, Path, WebHost, Fingerprint, Tag;
    public int Port, Rank;
    public int FirstByte=0;
    public double Rate=0;
    public string Result="";
    public string Region;
    public DateTime Measured;
    public int Order;
}
sealed class Profile {
    public string Url {get;set;}
    public string Data {get;set;}
    public string Preferred {get;set;}
    public string PendingTag {get;set;}
    public bool Dual {get;set;}
    public string PartnerTag {get;set;}
    // Missing in 2.2. Zero is adaptive; 1 is direct single-worker forwarding.
    public int? NodeCount {get;set;}
    public string[] WorkerTags {get;set;}
    public int ModeCount {
        get {return NodeCount.HasValue && NodeCount.Value>=0 && NodeCount.Value<=Relay.MaxLanes?
            NodeCount.Value:(Dual?2:1);}
    }
    public string[] SavedWorkers {
        get {return WorkerTags??(String.IsNullOrEmpty(PartnerTag)?new string[0]:new[]{PartnerTag});}
    }
    public void Remember(string[] tags){
        WorkerTags=tags;PartnerTag=tags.FirstOrDefault();Dual=ModeCount!=1;
    }
    public Profile Copy(){return (Profile)MemberwiseClone();}
    public string[] Priority {get;set;}
    public string[] Excluded {get;set;}
    public string[] BlockedTags {get;set;}
    public int LocalPort {get;set;}
    static string FileName {get{return Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime","profile.bin");}}
    static JavaScriptSerializer Json() {return new JavaScriptSerializer{MaxJsonLength=5000000};}
    public string Host { get {Uri u;return Uri.TryCreate(Url,UriKind.Absolute,out u)?u.Host:"";} }
    public static Profile Read() {
        byte[] data=ProtectedData.Unprotect(File.ReadAllBytes(FileName),null,DataProtectionScope.CurrentUser);
        return Json().Deserialize<Profile>(Encoding.UTF8.GetString(data));
    }
    public void Save() {
        var plain=Encoding.UTF8.GetBytes(Json().Serialize(new {Url,Data,Preferred,PendingTag,LocalPort,Priority,Excluded,BlockedTags,Dual,PartnerTag,NodeCount=ModeCount,WorkerTags=SavedWorkers}));
        var data=ProtectedData.Protect(plain,null,DataProtectionScope.CurrentUser);
        string tmp=FileName+".new";
        File.WriteAllBytes(tmp,data);
        if(File.Exists(FileName)) File.Replace(tmp,FileName,null); else File.Move(tmp,FileName);
    }
    public static bool Valid(string s) {
        Uri u;
        return !String.IsNullOrWhiteSpace(s) && s.Length<=8192 && !s.Any(char.IsWhiteSpace) &&
            Uri.TryCreate(s,UriKind.Absolute,out u) && u.Scheme=="https" && u.UserInfo=="" &&
            u.Fragment=="" && !u.IsLoopback && !String.IsNullOrEmpty(u.Host);
    }
    public static Profile Fetch(string url,System.Threading.CancellationToken token) {
        if(!Valid(url)) throw new InvalidDataException();
        Uri current=new Uri(url);
        for(int step=0;step<4;step++) {
            var r=(HttpWebRequest)WebRequest.Create(current);
            r.Proxy=null; r.AllowAutoRedirect=false; r.UserAgent="Mozilla/5.0";
            r.Timeout=8500; r.ReadWriteTimeout=7500;
            r.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
            token.ThrowIfCancellationRequested();
            using(token.Register(()=>r.Abort()))
            using(var resp=(HttpWebResponse)r.GetResponse()) {
                if((int)resp.StatusCode>=300 && (int)resp.StatusCode<400) {
                    Uri next;
                    if(!Uri.TryCreate(current,resp.Headers["Location"],out next) ||
                       !Valid(next.AbsoluteUri) || next.Authority!=current.Authority) throw new WebException();
                    current=next;continue;
                }
                if(resp.StatusCode!=HttpStatusCode.OK) throw new WebException();
                using(Stream input=resp.GetResponseStream()) using(var mem=new MemoryStream()) {
                    byte[] buf=new byte[16384]; int n;
                    while((n=input.Read(buf,0,buf.Length))>0) {
                        if(mem.Length+n>2097152) throw new InvalidDataException();
                        mem.Write(buf,0,n);
                    }
                    return new Profile {Url=url,Data=Convert.ToBase64String(mem.ToArray())};
                }
            }
        }
        throw new WebException();
    }
    static string Clean(string text) {
        text=Regex.Replace(text,@"[\p{C}\p{So}]+"," ");
        text=Regex.Replace(text,@"\s+"," ").Trim(' ','#','|');
        if(text.Length>48 || Regex.IsMatch(text,@"(?i)(?:https?:|[a-z0-9_-]{22,}|@|[?&]|\.\w{2,}\b)")) return "";
        return text;
    }
    static Line ParseUri(string url,int i) {
        Uri u;
        if(!Uri.TryCreate(url.Trim(),UriKind.Absolute,out u) || (u.Scheme!="vless" && u.Scheme!="trojan") ||
            u.Port<=0 || u.IsLoopback || u.Host=="" || u.UserInfo=="") return null;
        var q=HttpUtility.ParseQueryString(u.Query);
        string id=Uri.UnescapeDataString(u.UserInfo), mode=q["security"]??(u.Scheme=="trojan"?"tls":"none");
        string flow=q["flow"]??"",network=q["type"]??"tcp",fp=q["fp"]??"chrome";
        if(network=="raw") network="tcp";
        if(network!="tcp" && network!="ws" && network!="grpc") return null;
        if(!String.IsNullOrEmpty(q["headerType"]) && q["headerType"]!="none") return null;
        if(u.Scheme=="vless") {
            Guid guid;
            if(!Guid.TryParse(id,out guid) || (q["encryption"]??"none")!="none")return null;
            id=guid.ToString();
            if(flow!="" && (flow!="xtls-rprx-vision" || network!="tcp"))return null;
        } else if(flow!="") return null;
        if(mode!="tls" && mode!="reality") return null;
        string host=u.DnsSafeHost,sni=q["sni"]??q["servername"]??q["host"]??host;
        string pbk=q["pbk"]??"",sid=q["sid"]??"";
        if(mode=="reality" && (!Regex.IsMatch(pbk,@"^[A-Za-z0-9_-]{43}$") ||
            !Regex.IsMatch(sid,@"^(?:[a-fA-F0-9]{2}){0,8}$") || Uri.CheckHostName(sni)!=UriHostNameType.Dns))return null;
        if(!Regex.IsMatch(fp,"^(chrome|safari|firefox|edge|ios|android|randomized|random)$"))fp="chrome";
        string path=network=="grpc"?(q["serviceName"]??""):(q["path"]??"/");
        string header=q["host"]??sni;
        if(new[]{sni,id,header,path}.Any(s=>s.Length>2048 || s.Any(char.IsControl)))return null;
        string original=Uri.UnescapeDataString(u.Fragment);
        string title=Clean(original);
        if(Regex.IsMatch(Uri.UnescapeDataString(u.Fragment),"剩余流量|下次重置|套餐到期|官网|过期时间|流量用尽"))return null;
        if(String.IsNullOrEmpty(title))title="节点 "+i.ToString("00");
        string[] region={"JP","HK","SG","TW","US"};
        string country=NodeRegion.Identify(original);
        int rank=Array.IndexOf(region,country);
        string key=String.Join("|",new[]{u.Scheme,host,u.Port.ToString(),network,mode,sni,header,path,pbk,flow,sid,id});
        string tag;
        using(var hash=SHA256.Create())tag=Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(key)));
        return new Line{Host=host,Port=u.Port,Id=id,Sni=sni,Key=pbk,Sid=sid,Name=title,Network=network,
            Protocol=u.Scheme,Flow=flow,Security=mode,Path=path,WebHost=header,Fingerprint=fp,
            Rank=rank<0?region.Length:rank,Tag=tag,Order=i,Region=country};
    }
    public List<Line> Parse() {
        string raw=Encoding.UTF8.GetString(Convert.FromBase64String(Data)).Trim().TrimStart('\uFEFF');
        if(!raw.Contains("://")) {
            string s=Regex.Replace(raw,@"\s+","").Replace('-','+').Replace('_','/');
            raw=Encoding.UTF8.GetString(Convert.FromBase64String(s.PadRight((s.Length+3)/4*4,'='))).TrimStart('\uFEFF');
        }
        var lines=new List<Line>(); var seen=new HashSet<string>(); var names=new HashSet<string>();
        foreach(string item in raw.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)) {
            if(item.Length>16384)continue;
            Line x;
            try { x=ParseUri(item,lines.Count+1); } catch { continue; }
            if(x==null || !seen.Add(x.Tag)) continue;
            string first=x.Name;int n=1;
            while(!names.Add(x.Name))x.Name=first+" ("+(++n)+")";
            lines.Add(x);
            if(lines.Count>=500)break;
        }
        if(lines.Count==0)throw new InvalidDataException();
        return lines.OrderBy(x=>x.Rank).ThenBy(x=>x.Order).ToList();
    }
}
