using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using Map=System.Collections.Generic.Dictionary<string,object>;

static partial class Subscription {
    // Read scalars, lists and mappings only. Never expand YAML aliases, load
    // custom types, resolve provider URLs or import routing/DNS commands.
    sealed class YamlReader {
        readonly IParser parser;
        int remaining=150000;
        internal YamlReader(string raw) {parser=new Parser(new StringReader(raw));}
        void Advance() {
            if(--remaining<0 || !parser.MoveNext())throw new InvalidDataException();
        }
        internal object Read() {
            Advance();
            if(!(parser.Current is StreamStart))throw new InvalidDataException();
            Advance();
            if(!(parser.Current is DocumentStart))throw new InvalidDataException();
            Advance();
            object root=ReadValue(0);
            if(!(parser.Current is DocumentEnd))throw new InvalidDataException();
            Advance();
            if(!(parser.Current is StreamEnd))throw new InvalidDataException();
            return root;
        }
        object ReadValue(int depth) {
            if(depth>32)throw new InvalidDataException();
            var ev=parser.Current;
            Advance();
            var text=ev as Scalar;
            if(text!=null)return text.Value;
            if(ev is AnchorAlias)return null;
            if(ev is SequenceStart) {
                var list=new List<object>();
                while(!(parser.Current is SequenceEnd))list.Add(ReadValue(depth+1));
                Advance();
                return list;
            }
            if(ev is MappingStart) {
                var map=new Map(StringComparer.OrdinalIgnoreCase);
                while(!(parser.Current is MappingEnd)) {
                    var key=ReadValue(depth+1) as string;
                    if(key==null || key.Length>1024 || map.ContainsKey(key))throw new InvalidDataException();
                    map.Add(key,ReadValue(depth+1));
                }
                Advance();
                return map;
            }
            throw new InvalidDataException();
        }
    }
    static object Value(Map obj,string key) {
        object value;
        return obj!=null && obj.TryGetValue(key,out value)?value:null;
    }
    static Map Child(Map obj,string key) {return Value(obj,key) as Map;}
    static string Get(Map obj,string key) {
        object value=Value(obj,key);
        if(value==null || value is Map || value is IList<object>)return "";
        return Convert.ToString(value,CultureInfo.InvariantCulture);
    }
    static string Header(Map transport) {
        var headers=Child(transport,"headers");
        return First(Get(headers,"Host"),Get(headers,"host"),Get(transport,"host"));
    }
    static string ImportDocument(string raw,Action<Line> add,Func<bool> full) {
        object root;
        try {
            root=raw.StartsWith("{") || raw.StartsWith("[")?Json(raw):new YamlReader(raw).Read();
        } catch(YamlException) {throw new InvalidDataException();}
          catch(ArgumentException) {throw new InvalidDataException();}
          catch(InvalidOperationException) {throw new InvalidDataException();}
        var doc=root as Map;
        bool sing=Value(doc,"outbounds") is IList<object>;
        var entries=(doc==null?root:Value(doc,sing?"outbounds":"proxies")) as IList<object>;
        if(entries==null)throw new InvalidDataException();
        foreach(object item in entries) {
            if(full())break;
            var node=item as Map;
            if(node==null)continue;
            bool isSing=doc==null?Value(node,"server_port")!=null:sing;
            add(FromDocument(node,isSing));
            if(doc==null && isSing)sing=true;
        }
        return sing?"sing-box":"Clash";
    }
    static Line FromDocument(Map node,bool sing) {
        string kind=Lower(Get(node,"type"));
        if(kind=="ss")kind="shadowsocks";
        if(kind!="vless" && kind!="trojan" && kind!="vmess" && kind!="shadowsocks")return null;
        if(Get(node,"plugin")!="" || Get(node,"detour")!="" || Get(node,"dialer-proxy")!="" ||
            Value(node,"<<")!=null || On(Get(node,"global-padding")) || On(Get(node,"global_padding")) ||
            On(Get(node,"authenticated_length")))return null;
        if(kind=="vmess" && First(Get(node,"alterId"),Get(node,"alter_id"),"0")!="0")return null;
        if(kind=="vless" && Lower(First(Get(node,"encryption"),"none"))!="none")return null;
        Map tls=Child(node,"tls");
        Map reality=sing?Child(tls,"reality"):Child(node,"reality-opts");
        bool useReality=reality!=null && (!sing || On(Get(reality,"enabled")));
        bool useTls=sing?On(Get(tls,"enabled")):On(Get(node,"tls")) ||
            (kind=="trojan" && Value(node,"tls")==null);
        if(sing && useReality && !useTls)return null;
        if(On(Get(Child(tls,"ech"),"enabled")) || On(Get(Child(node,"ech-opts"),"enable")))return null;
        Map transport=Child(node,"transport");
        string net=Lower(sing?Get(transport,"type"):Get(node,"network"));
        if(!sing)transport=Child(node,net+"-opts");
        if(net=="ws" && On(Get(transport,"v2ray-http-upgrade")))net="httpupgrade";
        string host=Header(transport);
        string path=net=="grpc"?First(Get(transport,"service_name"),Get(transport,"grpc-service-name")):
            First(Get(transport,"path"),Get(node,"ws-path"));
        string cipher="";
        if(kind=="shadowsocks")cipher=First(Get(node,"method"),Get(node,"cipher"));
        if(kind=="vmess")cipher=Get(node,sing?"security":"cipher");
        return new Line{
            Protocol=kind,Name=Get(node,sing?"tag":"name"),Host=Get(node,"server"),
            Port=Port(Get(node,sing?"server_port":"port")),Cipher=cipher,
            Id=Get(node,kind=="vless" || kind=="vmess"?"uuid":"password"),
            Flow=Get(node,"flow"),Network=net,Security=useReality?"reality":useTls?"tls":"none",
            Sni=sing?Get(tls,"server_name"):First(Get(node,"servername"),Get(node,"sni")),
            Fingerprint=sing?Get(Child(tls,"utls"),"fingerprint"):Get(node,"client-fingerprint"),
            WebHost=host,Path=path,Key=Get(reality,sing?"public_key":"public-key"),
            Sid=Get(reality,sing?"short_id":"short-id")
        };
    }
}
