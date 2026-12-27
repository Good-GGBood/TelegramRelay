using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

// Synthetic fixtures only. Xray runs in config test mode; no subscription is fetched.
static class SubscriptionTests {
    const string Id="00000000-0000-4000-8000-000000000001";
    const string Host="node.example.invalid";
    static int checks,configs;
    static string B64(string s){return Convert.ToBase64String(Encoding.UTF8.GetBytes(s));}
    static string Url64(string s){return B64(s).TrimEnd('=').Replace('+','-').Replace('/','_');}
    static void Check(bool ok,string name){
        if(!ok)throw new Exception("FAILED: "+name);
        checks++;
    }
    static List<Line> Read(string content,string format=null) {
        var p=new Profile{Data=B64(content)};
        var nodes=p.Parse();
        if(format!=null)Check(p.Format==format,"format "+format);
        return nodes;
    }
    static void Reject(string content,string name) {
        try {Read(content);}
        catch(InvalidDataException){checks++;return;}
        catch(FormatException){checks++;return;}
        throw new Exception("Unexpectedly accepted "+name);
    }
    static void VerifyConfig(Line x) {
        byte[] data=Relay.Config(x,40001,null);
        string json=Encoding.UTF8.GetString(data);
        Check(json.Contains("\"listen\":\"127.0.0.1\"") && json.Contains("\"outboundTag\":\"deny\"") &&
              !json.Contains("provider.invalid") && !json.Contains("0.0.0.0"),"local routing");
        var info=new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"runtime","xray.exe"),
            "run -test -format json -c stdin:"){UseShellExecute=false,CreateNoWindow=true,
            RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true};
        using(var p=Process.Start(info)){
            using(var stdin=p.StandardInput.BaseStream)stdin.Write(data,0,data.Length);
            string log=p.StandardOutput.ReadToEnd()+p.StandardError.ReadToEnd();
            p.WaitForExit();
            Check(p.ExitCode==0,x.Protocol+" / "+x.Network+" "+log);
            configs++;
        }
    }
    public static int Main() {
        try {Run();Console.WriteLine("Passed {0} checks, {1} Xray config validations",checks,configs);return 0;}
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    static void Run(){
        string vless="vless://"+Id+"@"+Host+":443?security=tls&type=ws&host=edge.example.invalid&path=%2Fchat#JP%20Tokyo";
        string trojan="trojan://sample%40pass@"+Host+":8443?type=grpc&serviceName=echo#HK";
        string ss="ss://"+Url64("aes-256-gcm:sample:pass@word")+"@"+Host+":9443#SG";
        string legacy="ss://"+B64("aes-256-gcm:sample:pass@word@"+Host+":9443")+"#legacy";
        string vmJson=new JavaScriptSerializer().Serialize(new {v="2",ps="TW",add=Host,port="443",id=Id,
            aid=0,net="ws",type="none",host="edge.example.invalid",path="/chat",tls="tls",scy="auto"});
        string vm="vmess://"+Url64(vmJson);
        string mixed="\uFEFF"+vless+"\r\n"+trojan+"\n"+vm+"\r"+ss+"\n"+legacy+"\n"+vless+
            "\nvmess://broken\nss://malformed\nvless://not-a-node\nnot supported";
        var links=Read(mixed,"明文");
        Check(links.Count==4,"all protocols, mixed lines and duplicate removal");
        Check(links.First().Region=="JP" && links.First().Name=="JP Tokyo","region + name");
        Check(links.Single(n=>n.Protocol=="trojan").Id=="sample@pass","percent escaping");
        Check(links.Single(n=>n.Protocol=="shadowsocks").Id=="sample:pass@word","SS escaping");
        Check(links.Single(n=>n.Protocol=="vmess").Cipher=="auto","VMess json");
        var encoded=Read(Url64(mixed).Insert(12,"\r\n"),"Base64");
        Check(encoded.Select(n=>n.Tag).SequenceEqual(links.Select(n=>n.Tag)),"wrapped base64url");
        foreach(var x in links)VerifyConfig(x);

        string yaml=@"mixed-port: 7890
dns: {enable: true}
proxy-providers:
  ignored: {type: http, url: 'https://provider.invalid/not-fetched'}
proxies:
  - name: 'JP: Tokyo #1'
    type: vless
    server: node.example.invalid
    port: 443
    uuid: "+Id+@"
    tls: true
    network: ws
    ws-opts:
      path: /chat
      headers: {Host: edge.example.invalid}
  - {name: HK, type: trojan, server: node.example.invalid, port: 8443, password: 'sample@pass', network: grpc, grpc-opts: {grpc-service-name: echo}}
  - {name: SG, type: ss, server: node.example.invalid, port: 9443, cipher: aes-256-gcm, password: 'sample:pass@word'}
  - {name: TW, type: vmess, server: node.example.invalid, port: 443, uuid: "+Id+@", alterId: 0, cipher: auto, tls: true, network: ws, ws-opts: {path: /chat, headers: {Host: edge.example.invalid}}}
  - {type: direct, name: ignored}
  - {type: ss, port: bad, password: invalid}
rules: [MATCH,DIRECT]";
        var clash=Read(yaml,"Clash");
        Check(clash.Count==4 && clash.Select(n=>n.Tag).SequenceEqual(links.Select(n=>n.Tag)),"Clash field mapping and stable IDs");
        Check(Read(B64(yaml),"Clash").Count==4,"wrapped YAML");
        VerifyConfig(clash[0]);
        string sing=new JavaScriptSerializer().Serialize(new {outbounds=new object[]{
            new {type="vless",tag="JP",server=Host,server_port=443,uuid=Id,tls=new {enabled=true},
                transport=new {type="ws",path="/chat",headers=new {Host="edge.example.invalid"}}},
            new {type="trojan",tag="HK",server=Host,server_port=8443,password="sample@pass",
                transport=new {type="grpc",service_name="echo"},tls=new {enabled=true}},
            new {type="shadowsocks",tag="SG",server=Host,server_port=9443,method="aes-256-gcm",password="sample:pass@word"},
            new {type="vmess",tag="TW",server=Host,server_port=443,uuid=Id,security="auto",tls=new {enabled=true},
                transport=new {type="ws",path="/chat",headers=new {Host="edge.example.invalid"}}},
            new {type="selector",tag="ignored"},new {type="direct"}
        }});
        var box=Read(sing,"sing-box");
        Check(box.Select(n=>n.Tag).SequenceEqual(links.Select(n=>n.Tag)),"sing-box field mapping");
        Check(Read(B64(sing),"sing-box").Count==4,"wrapped JSON");
        VerifyConfig(box[1]);
        var upgrade=Read(vless.Replace("type=ws","type=httpupgrade")).Single();
        Check(upgrade.Network=="httpupgrade","HTTPUpgrade");VerifyConfig(upgrade);
        var ipv6=Read("ss://chacha20-ietf-poly1305:pass%3Aword@[2001:db8::1]:8388#ipv6").Single();
        Check(ipv6.Id=="pass:word" && System.Net.IPAddress.Parse(ipv6.Host).Equals(System.Net.IPAddress.Parse("2001:db8::1")),"SS IPv6");VerifyConfig(ipv6);
        foreach(var cipher in new[]{"xchacha20-ietf-poly1305","aes-128-gcm"})VerifyConfig(Read("ss://"+cipher+":demo@"+Host+":8888").Single());
        VerifyConfig(Read("vmess://"+B64(vmJson.Replace("\"tls\":\"tls\"","\"tls\":\"\""))).Single());
        string reality="vless://"+Id+"@"+Host+":443?type=tcp&security=reality&flow=xtls-rprx-vision&fp=chrome&sni=edge.example.invalid&sid=0123&pbk="+new string('A',43);
        var real=Read(reality).Single();
        Check(real.Sid=="0123" && real.Key.Length==43 && real.Flow=="xtls-rprx-vision","REALITY");
        VerifyConfig(real);
        Check(Read("proxies: [{type: vless, server: "+Host+", port: 443, uuid: "+Id+", flow: xtls-rprx-vision, tls: true, servername: edge.example.invalid, reality-opts: {public-key: "+real.Key+", short-id: '0123'}}]").Single().Tag==real.Tag,"Clash REALITY");
        Check(Read(vless+"\n"+vless.Replace(":443?",":444?"))[1].Name.EndsWith("(2)"),"duplicate display names");
        Reject("proxies: [broken","broken YAML");
        Reject("proxies: &a [*a]","recursive alias");
        Reject("proxies: "+new string('[',45)+new string(']',45),"depth bound");
        Reject("{\"outbounds\":[{\"type\":\"direct\"}]}","no proxy");
        Reject("proxy-providers: {p: {url: https://provider.invalid}}","no provider fetch");
        Reject(vless.Replace("security=tls","security=none"),"unencrypted VLESS");
        Reject("vmess://"+B64(vmJson.Replace("\"aid\":0","\"aid\":5")),"legacy VMess");
        Reject("ss://aes-256-gcm:demo@localhost:80","loopback");
        Reject("ss://none:demo@"+Host+":80","SS plain");
        Reject("ss://aes-256-gcm:demo@"+Host+":80/?plugin=unsupported","plugin");
        Reject("trojan://demo@127.0.0.1:443","loopback link");
        Reject("<html>Sign in</html>","login page");
        Check(Read(String.Join("\n",Enumerable.Range(1,505).Select(i=>"trojan://demo@"+Host+":"+i+"#JP"))).Count==500,"500 node limit");
    }
}
