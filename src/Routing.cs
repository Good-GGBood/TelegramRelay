using System;
using System.Linq;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

static class NodeRegion {
    static readonly Dictionary<string,string> names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string,string> codes=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    static readonly string[] aliases;
    static NodeRegion() {
        foreach(var info in CultureInfo.GetCultures(CultureTypes.SpecificCultures)) {
            try {
                var r=new RegionInfo(info.Name);
                string code=r.TwoLetterISORegionName;
                if(code.Length!=2)continue;
                codes[code]=r.DisplayName;
                names[r.EnglishName]=code;
                names[r.DisplayName]=code;
            } catch(ArgumentException){}
        }
        string[] more={
            "JP 日本 日本国 東京 东京 大阪 Japan Tokyo Osaka","HK 香港 HongKong Hong_Kong","SG 新加坡 狮城 Singapore",
            "TW 台湾 台灣 台北 臺灣 臺北 Taiwan Taipei","US 美国 美國 美西 美东 美東 洛杉矶 洛杉磯 西雅图 纽约 USA",
            "GB 英国 英國 伦敦 London UK","KR 韩国 韓國 首尔 首爾 Korea Seoul","CA 加拿大 Toronto",
            "DE 德国 德國 法兰克福 Frankfurt","FR 法国 法國 巴黎 Paris","AU 澳大利亚 澳洲 悉尼 Sydney",
            "RU 俄罗斯 俄羅斯 莫斯科 Moscow","NL 荷兰 荷蘭 Amsterdam","IN 印度 孟买","MY 马来西亚 马来西亞",
            "TH 泰国 泰國","VN 越南","PH 菲律宾 菲律賓","ID 印度尼西亚 印尼","MO 澳门 澳門",
            "CN 中国 中国大陆 大陆 中國","TR 土耳其","AE 阿联酋 迪拜 Dubai","CH 瑞士","BR 巴西","IT 意大利",
            "ES 西班牙","FI 芬兰","SE 瑞典","NO 挪威","PL 波兰","ZA 南非","NZ 新西兰 紐西蘭"
        };
        foreach(var entry in more) {
            string[] parts=entry.Split(' ');
            codes[parts[0]]=parts[1];
            foreach(string s in parts.Skip(1))names[s]=parts[0];
        }
        aliases=names.Keys.Where(s=>s.Length>=2).OrderByDescending(s=>s.Length).ToArray();
    }
    internal static string Display(string code) {
        string s;
        return code=="??"?"未识别":codes.TryGetValue(code,out s)?s:code;
    }
    internal static string Identify(string text) {
        // The provider's flag is normally more reliable than words in the route description.
        for(int i=0;i+3<text.Length;i++) {
            if(!Char.IsSurrogatePair(text,i) || !Char.IsSurrogatePair(text,i+2))continue;
            int a=Char.ConvertToUtf32(text,i)-0x1f1e6,b=Char.ConvertToUtf32(text,i+2)-0x1f1e6;
            if(a>=0 && a<26 && b>=0 && b<26)return new string(new[]{(char)('A'+a),(char)('A'+b)});
        }
        foreach(string alias in aliases) {
            int at=text.IndexOf(alias,StringComparison.OrdinalIgnoreCase);
            if(at<0)continue;
            int end=at+alias.Length;
            if(alias[0]<128 && ((at>0 && Latin(text[at-1])) || (end<text.Length && Latin(text[end]))))continue;
            return names[alias];
        }
        foreach(Match match in Regex.Matches(text,@"(?<![A-Za-z])[A-Z]{2}(?![A-Za-z])"))
            if(codes.ContainsKey(match.Value))return match.Value;
        return "??";
    }
    static bool Latin(char c){return (c>='a' && c<='z') || (c>='A' && c<='Z');}
}

static partial class Relay {
    internal static bool Blocked(Line x) {
        var p=profile;
        return x!=null && p!=null && p.BlockedTags!=null && p.BlockedTags.Contains(x.Tag);
    }
    internal static string BlockReason(Line x) {
        return Blocked(x)?"此节点已单独禁用，请在“节点测速”中解除。":"此地区已禁用，请先调整换点偏好。";
    }
    internal static bool Allowed(Line x) {
        return x!=null && !Blocked(x) && Mode(x.Region)!=2;
    }
    internal static bool Priority(Line x) {
        return x!=null && profile!=null && profile.Priority!=null && profile.Priority.Contains(x.Region);
    }
    internal static int Mode(string code) {
        if(profile==null)return 0;
        if(profile.Excluded!=null && profile.Excluded.Contains(code))return 2;
        return profile.Priority!=null && profile.Priority.Contains(code)?1:0;
    }
    internal static Line[][] Pools() {
        var available=lines.Where(x=>Allowed(x) && x!=DisplayLine).ToArray();
        return new[]{available.Where(Priority).ToArray(),available.Where(x=>!Priority(x)).ToArray()}
            .Where(group=>group.Length>0).ToArray();
    }
    internal static bool Fresh(Line x,DateTime now) {
        return x.Measured<=now && now-x.Measured<TimeSpan.FromMinutes(15) && x.Rate>0;
    }
    internal static Line Fastest(IEnumerable<Line> pool,DateTime cutoff) {
        return pool.Where(x=>Allowed(x) && x.Rate>0 && x.Measured>=cutoff)
            .OrderByDescending(x=>x.Rate).ThenBy(x=>x.FirstByte).ThenBy(x=>x.Order).FirstOrDefault();
    }
    // Pause immediately, keeping the former selection as a manual recovery option if the search is cancelled.
    internal static string BeginSwitch(){
        lock(Gate) {
            var last=DisplayLine??lines.FirstOrDefault(Allowed);
            if(last==null || profile==null)return "没有可用的节点。";
            if(!Running && pending!=null)return null;
            return PauseAt(profile,lines,last,Source);
        }
    }
    // Persist the rule before stopping any workers. Blocking by tag is independent
    // of both the provider's display name and the region preference.
    internal static string SetBlocked(Line[] selection,bool block) {
        lock(Gate) {
            if(closing || profile==null || selection==null || selection.Length==0 ||
                selection.Any(x=>x==null || !lines.Contains(x)))return "请重新选择节点。";
            var deny=new HashSet<string>(profile.BlockedTags??new string[0]);
            foreach(var x in selection) {
                if(block)deny.Add(x.Tag);else deny.Remove(x.Tag);
            }
            var eligible=lines.Where(x=>Mode(x.Region)!=2 && !deny.Contains(x.Tag)).ToArray();
            if(block && eligible.Length==0)return "请至少保留一个允许使用的节点。";
            var next=profile.Copy();
            next.BlockedTags=deny.ToArray();
            next.Remember(next.SavedWorkers.Where(t=>!deny.Contains(t)).ToArray());
            var lost=hub==null?new Lane[0]:hub.Lanes.Where(l=>deny.Contains(l.Node.Tag)).ToArray();
            var keep=hub==null?new Lane[0]:hub.Lanes.Except(lost).ToArray();
            bool blockedMain=DisplayLine!=null && deny.Contains(DisplayLine.Tag);
            if(blockedMain && keep.Length==0) {
                var pick=eligible.OrderByDescending(Priority).ThenByDescending(Quality).FirstOrDefault();
                if(pick==null)return "请至少保留一个允许使用的节点。";
                return PauseAt(next,lines,pick,Source);
            }
            if(lost.Length>0 && keep.Length>0){
                next.Preferred=keep[0].Node.Tag;
                next.Remember(keep.Skip(1).Select(l=>l.Node.Tag).ToArray());
            }
            try {next.Save();}
            catch {return "无法保存节点禁用设置，原连接未变。";}
            profile=next;
            if(hub!=null) {
                foreach(var l in lost)hub.Remove(l,false);
                if(keep.Length>0)active=keep[0].Node;
                hub.NextFill=DateTime.MinValue;
            }
            return null;
        }
    }
    internal static string SavePreferences(IDictionary<string,int> modes) {
        if(profile==null || lines.Count==0)return "请先加载订阅。";
        var prefer=modes.Where(k=>k.Value==1).Select(k=>k.Key).ToArray();
        var exclude=modes.Where(k=>k.Value==2).Select(k=>k.Key).ToArray();
        if(lines.All(x=>exclude.Contains(x.Region) || Blocked(x)))return "节点和地区限制叠加后无可用节点，请至少保留一个。";
        string[] wasP=profile.Priority,wasE=profile.Excluded;
        profile.Priority=prefer.Concat((wasP??new string[0]).Where(c=>!modes.ContainsKey(c))).Distinct().ToArray();
        profile.Excluded=exclude.Concat((wasE??new string[0]).Where(c=>!modes.ContainsKey(c))).Distinct().ToArray();
        string error=null;
        if((DisplayLine!=null && !Allowed(DisplayLine)) || Workers.Any(n=>!Allowed(n))) {
            var replacement=Allowed(DisplayLine)?DisplayLine:lines.Where(Allowed).OrderByDescending(Priority).ThenByDescending(x=>x.Rate).First();
            error=PauseAt(profile,lines,replacement,Source);
        } else {
            try {profile.Save();}catch {error="无法写入偏好设置。";}
        }
        if(error!=null){profile.Priority=wasP;profile.Excluded=wasE;}
        return error;
    }
}
