using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;
using System.Web.Script.Serialization;
using Map=System.Collections.Generic.Dictionary<string,object>;

// Only extract individual server fields. Never run a downloaded configuration.
static partial class Subscription {
    const int MaxBytes=2097152, MaxNodes=500;
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);
    static readonly string[] Regions={"JP","HK","SG","TW","US"};

    static string Decode(string value) {
        string s=value.Replace('-','+').Replace('_','/');
        if(s.Any(char.IsWhiteSpace))s=String.Concat(s.Where(c=>!char.IsWhiteSpace(c)));
        return Utf8.GetString(Convert.FromBase64String(s.PadRight((s.Length+3)/4*4,'=')));
    }
    static string Trim(string s) {return s.Trim().TrimStart('\uFEFF').TrimStart();}
    static bool Base64Text(string s) {
        return s.Length>0 && s.All(c=>c>='a' && c<='z' || c>='A' && c<='Z' ||
            c>='0' && c<='9' || "+/-_=".IndexOf(c)>=0 || char.IsWhiteSpace(c));
    }
    static string Clean(string text) {
        text=Regex.Replace(text,@"[\p{C}\p{So}]+"," ");
        text=Regex.Replace(text,@"\s+"," ").Trim(' ','#','|');
        if(text.Length>48 || Regex.IsMatch(text,@"(?i)(?:https?:|[a-z0-9_-]{22,}|@|[?&]|\.\w{2,}\b)"))return "";
        return text;
    }
    static object Json(string s) {
        return new JavaScriptSerializer{MaxJsonLength=MaxBytes,RecursionLimit=32}.DeserializeObject(s);
    }
    static string First(params string[] values) {
        return values.FirstOrDefault(v=>!String.IsNullOrWhiteSpace(v))??"";
    }
    static string Lower(string s) {return (s??"").Trim().ToLowerInvariant();}
    static bool On(string s) {return s=="1" || Lower(s)=="true" || Lower(s)=="yes" || Lower(s)=="tls";}
    static int Port(string s) {
        int port;
        return int.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out port)?port:0;
    }
    static Line Validate(Line x,int index) {
        if(x==null || x.Port<=0 || x.Port>65535 || String.IsNullOrEmpty(x.Id))return null;
        x.Host=(x.Host??"").Trim();
        if(x.Host.StartsWith("[") && x.Host.EndsWith("]"))x.Host=x.Host.Substring(1,x.Host.Length-2);
        IPAddress ip;
        if(x.Host.Length>253 || Uri.CheckHostName(x.Host)==UriHostNameType.Unknown ||
            x.Host.TrimEnd('.').Equals("localhost",StringComparison.OrdinalIgnoreCase) ||
            (IPAddress.TryParse(x.Host,out ip) && (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) ||
                ip.Equals(IPAddress.IPv6Any) || ip.IsIPv4MappedToIPv6 && IPAddress.IsLoopback(ip.MapToIPv4()))))return null;
        x.Network=Lower(First(x.Network,"tcp"));
        if(x.Network=="raw")x.Network="tcp";
        if(x.Network=="websocket")x.Network="ws";
        if(x.Network!="tcp" && x.Network!="ws" && x.Network!="grpc" && x.Network!="httpupgrade")return null;
        x.Security=Lower(x.Security);
        x.Flow=x.Flow??"";
        x.Key=x.Key??"";x.Sid=x.Sid??"";
        x.Sni=First(x.Sni,x.WebHost,x.Host);
        x.WebHost=First(x.WebHost,x.Sni);
        x.Path=First(x.Path,x.Network=="grpc"?"":"/");
        x.Fingerprint=Lower(x.Fingerprint);
        if(!Regex.IsMatch(x.Fingerprint,"^(chrome|safari|firefox|edge|ios|android|randomized|random)$"))x.Fingerprint="chrome";
        if(new[]{x.Id,x.Sni,x.WebHost,x.Path,x.Key,x.Sid}.Any(s=>s.Length>2048 || s.Any(char.IsControl)))return null;
        if(x.Security=="reality" && (!Regex.IsMatch(x.Key,@"^[A-Za-z0-9_-]{43}$") ||
           !Regex.IsMatch(x.Sid,@"^(?:[a-fA-F0-9]{2}){0,8}$") || Uri.CheckHostName(x.Sni)!=UriHostNameType.Dns))return null;
        if(x.Flow!="" && (x.Protocol!="vless" || x.Flow!="xtls-rprx-vision" || x.Network!="tcp"))return null;
        if(x.Protocol=="vless" || x.Protocol=="vmess") {
            Guid guid;
            if(!Guid.TryParse(x.Id,out guid))return null;
            x.Id=guid.ToString();
        }
        x.Cipher=Lower(x.Cipher);
        switch(x.Protocol) {
            case "trojan":
            case "vless":
                if(x.Security!="tls" && x.Security!="reality")return null;
                break;
            case "vmess":
                if(x.Security!="tls" && x.Security!="none")return null;
                x.Cipher=First(x.Cipher,"auto");
                if(x.Cipher!="auto" && x.Cipher!="aes-128-gcm" && x.Cipher!="chacha20-poly1305")return null;
                break;
            case "shadowsocks":
                if(x.Security!="none" || x.Network!="tcp")return null;
                if(x.Cipher=="chacha20-ietf-poly1305")x.Cipher="chacha20-poly1305";
                if(x.Cipher=="xchacha20-ietf-poly1305")x.Cipher="xchacha20-poly1305";
                if(x.Cipher!="aes-128-gcm" && x.Cipher!="aes-256-gcm" &&
                   x.Cipher!="chacha20-poly1305" && x.Cipher!="xchacha20-poly1305")return null;
                break;
            default: return null;
        }
        string original=x.Name??"";
        if(original.Length>1024 || Regex.IsMatch(original,"剩余流量|下次重置|套餐到期|官网|过期时间|流量用尽"))return null;
        x.Name=First(Clean(original),"节点 "+index.ToString("00"));
        x.Region=NodeRegion.Identify(original);
        x.Rank=Array.IndexOf(Regions,x.Region);
        if(x.Rank<0)x.Rank=Regions.Length;
        x.Order=index;
        // Keep v2.6 identifiers stable for existing preferences and block lists.
        string key=String.Join("|",new[]{x.Protocol,x.Host,x.Port.ToString(),x.Network,x.Security,
            x.Sni,x.WebHost,x.Path,x.Key,x.Flow,x.Sid,x.Id});
        if(x.Cipher!="")key+="|"+x.Cipher;
        using(var hash=SHA256.Create())x.Tag=Convert.ToBase64String(hash.ComputeHash(Utf8.GetBytes(key)));
        return x;
    }
    static Line ParseLink(string url) {
        if(url.StartsWith("ss://",StringComparison.OrdinalIgnoreCase))return ParseSS(url.Substring(5));
        if(url.StartsWith("vmess://",StringComparison.OrdinalIgnoreCase)) {
            string[] parts=url.Substring(8).Split(new[]{'#'},2);
            var obj=Json(Trim(Decode(Uri.UnescapeDataString(parts[0])))) as Map;
            if(obj==null || First(Get(obj,"aid"),"0")!="0" || Lower(First(Get(obj,"type"),"none"))!="none")return null;
            string net=Lower(Get(obj,"net")), tls=Lower(Get(obj,"tls"));
            if(tls!="" && tls!="none" && tls!="false" && !On(tls))return null;
            return new Line{Protocol="vmess",Id=Get(obj,"id"),Host=Get(obj,"add"),Port=Port(Get(obj,"port")),
                Name=First(Get(obj,"ps"),parts.Length==2?Uri.UnescapeDataString(parts[1]):""),
                Network=net,Security=On(tls)?"tls":"none",Sni=Get(obj,"sni"),WebHost=Get(obj,"host"),
                Path=net=="grpc"?First(Get(obj,"serviceName"),Get(obj,"path")):Get(obj,"path"),
                Fingerprint=Get(obj,"fp"),Cipher=Get(obj,"scy")};
        }
        Uri u;
        if(!Uri.TryCreate(url,UriKind.Absolute,out u) || (u.Scheme!="vless" && u.Scheme!="trojan") ||
            u.IsLoopback || u.Host=="" || u.UserInfo=="")return null;
        var q=HttpUtility.ParseQueryString(u.Query);
        if(Lower(First(q["headerType"],"none"))!="none" ||
            (u.Scheme=="vless" && Lower(First(q["encryption"],"none"))!="none"))return null;
        string netType=Lower(q["type"]);
        return new Line{Protocol=u.Scheme,Host=u.DnsSafeHost,Port=u.Port,Id=Uri.UnescapeDataString(u.UserInfo),
            Name=Uri.UnescapeDataString(u.Fragment),Security=First(q["security"],u.Scheme=="trojan"?"tls":"none"),
            Network=netType,Flow=q["flow"],Sni=First(q["sni"],q["servername"]),WebHost=q["host"],
            Path=netType=="grpc"?First(q["serviceName"],q["service_name"]):q["path"],
            Fingerprint=q["fp"],Key=q["pbk"],Sid=q["sid"]};
    }
    static Line ParseSS(string body) {
        string[] parts=body.Split(new[]{'#'},2);
        string[] spec=parts[0].Split(new[]{'?'},2);
        if(spec.Length==2 && !String.IsNullOrEmpty(HttpUtility.ParseQueryString(spec[1])["plugin"]))return null;
        bool legacy=!spec[0].Contains("@");
        string server=legacy?Decode(Uri.UnescapeDataString(spec[0])):spec[0];
        int at=server.LastIndexOf('@');
        if(at<=0)return null;
        string user=server.Substring(0,at);
        if(!legacy) {
            user=Uri.UnescapeDataString(user);
            if(!user.Contains(":"))user=Decode(user);
        }
        int split=user.IndexOf(':');
        Uri address;
        if(split<=0 || !Uri.TryCreate("ss://"+server.Substring(at+1),UriKind.Absolute,out address) ||
            address.IsLoopback || address.UserInfo!="" || address.Query!="" ||
            (address.AbsolutePath!="" && address.AbsolutePath!="/"))return null;
        return new Line{Protocol="shadowsocks",Host=address.DnsSafeHost,Port=address.Port,
            Cipher=user.Substring(0,split),Id=user.Substring(split+1),Security="none",
            Name=parts.Length==2?Uri.UnescapeDataString(parts[1]):""};
    }

    internal static List<Line> Parse(string data,out string format) {
        format="";
        string raw=Trim(Utf8.GetString(Convert.FromBase64String(data)));
        if(raw.Length==0 || raw.Length>MaxBytes)throw new InvalidDataException();
        bool wrapped=Base64Text(raw);
        if(wrapped)raw=Trim(Decode(raw));
        var lines=new List<Line>();
        var seen=new HashSet<string>();
        var names=new HashSet<string>();
        Action<Line> add=candidate=>{
            Line x=Validate(candidate,lines.Count+1);
            if(x==null || !seen.Add(x.Tag))return;
            string first=x.Name;int n=1;
            while(!names.Add(x.Name))x.Name=first+" ("+(++n)+")";
            lines.Add(x);
        };
        if(raw.StartsWith("{") || raw.StartsWith("[") ||
            Regex.IsMatch(raw,@"(?im)^[ \t]*(?:['""]?proxies['""]?[ \t]*:|-[ \t]+(?:\{|name:|type:|server:))")) {
            format=ImportDocument(raw,add,()=>lines.Count>=MaxNodes);
        } else {
            format=wrapped?"Base64":"明文";
            using(var reader=new StringReader(raw)) {
                string item;
                while(lines.Count<MaxNodes && (item=reader.ReadLine())!=null) {
                    if(item.Length>16384 || !item.Contains("://"))continue;
                    try {add(ParseLink(item.Trim()));}
                    catch(FormatException) {}
                    catch(ArgumentException) {}
                    catch(InvalidOperationException) {}
                }
            }
        }
        if(lines.Count==0)throw new InvalidDataException();
        return lines.OrderBy(x=>x.Rank).ThenBy(x=>x.Order).ToList();
    }
}
