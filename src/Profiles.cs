using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

sealed class Line {
    public string Host, Id, Sni, Key, Sid, Name, Protocol, Network, Flow, Security, Path, WebHost, Fingerprint, Tag;
    public string Cipher;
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
    internal string Format="";
    public List<Line> Parse() {
        return Subscription.Parse(Data,out Format);
    }
}
