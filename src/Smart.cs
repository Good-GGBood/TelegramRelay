using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

static partial class Relay {
    internal const int ScanLimit=24;
    // One sample per ~10 s. Compare real traffic before and after a trial, not
    // synthetic speed-test traffic. Don't repeatedly probe the same bottleneck.
    sealed class AutoSizer {
        int busy,quiet,trial,cooldown;
        double baseline,trialSum;
        internal int Next(int target,int available,double bytesPerSecond,int streams) {
            if(cooldown>0)cooldown--;
            if(trial>0){
                trialSum+=bytesPerSecond;
                if(++trial<3)return target;
                trial=0;
                if(available<target || trialSum/2<baseline*1.08){
                    cooldown=6;return Math.Max(AutoMin,target-1);
                }
            }
            if(bytesPerSecond<32768 || streams<target){
                busy=0;
                if(++quiet>=3){quiet=0;return Math.Max(AutoMin,target-1);}
                return target;
            }
            quiet=0;
            if(cooldown>0 || streams<=target || bytesPerSecond<131072 || target>=AutoMax || available<target){
                busy=0;return target;
            }
            if(busy++==0){baseline=bytesPerSecond;return target;}
            baseline=(baseline+bytesPerSecond)/2;
            busy=0;trial=1;trialSum=0;
            return target+1;
        }
    }
    // Effective transfer speed of a short 2 MiB burst including time to first byte.
    static double Quality(Line x) {
        if(!Fresh(x,DateTime.UtcNow))return 0;
        return 2097152.0/(2097152.0/x.Rate+x.FirstByte/1000.0)*(x.Result=="部分采样"?.65:1);
    }
    static IEnumerable<Line> Ranked(IEnumerable<Line> nodes,Line primary,string[] saved) {
        return nodes.Where(n=>Allowed(n) && (primary==null || !SameEndpoint(n,primary)))
            .OrderByDescending(Priority)
            .ThenByDescending(n=>Quality(n)>0)
            .ThenByDescending(n=>Quality(n)*(primary!=null && n.Region==primary.Region && n.Region!="??"?1.2:1))
            .ThenBy(n=>saved==null || !saved.Contains(n.Tag)?Int32.MaxValue:Array.IndexOf(saved,n.Tag))
            .ThenByDescending(n=>primary!=null && n.Region==primary.Region && n.Region!="??")
            .ThenBy(n=>n.Order);
    }
    static IEnumerable<Line> Alternatives(IEnumerable<Line> nodes,Line first,string[] saved) {
        return Ranked(nodes,first,saved)
            .GroupBy(n=>n.Host.ToLowerInvariant()+":"+n.Port).Select(g=>g.First());
    }
    // Preview the same order used by Fill without starting workers or opening a port.
    internal static Line[] Planned() {
        var first=pending;
        var plan=profile;
        if(first==null || plan==null || !Allowed(first))return new Line[0];
        return new[]{first}.Concat(Alternatives(lines,first,plan.SavedWorkers)
            .Take(InitialCount(plan.ModeCount)-1)).ToArray();
    }
    static void Fill(MultiHub h,List<Line> nodes,string[] saved,Action<string> status,CancellationToken token) {
        int need=h.Target-h.Lanes.Length;
        if(need<=0)return;
        var first=h.Lanes.FirstOrDefault();
        var group=Alternatives(nodes.Where(n=>!h.Cooling(n) && !h.Lanes.Any(l=>SameEndpoint(n,l.Node))),
            first==null?null:first.Node,saved).Take(need+4).ToArray();
        for(int start=0;start<group.Length && h.Lanes.Length<h.Target;){
            token.ThrowIfCancellationRequested();
            int count=Math.Min(3,Math.Min(group.Length-start,h.Target-h.Lanes.Length));
            var batch=new Lane[count];
            status("正在验证节点  "+h.Lanes.Length+" / "+h.Target+"   ·   "+group[start].Name);
            try {
                // Validate concurrently; commit in rank order, not completion order.
                Parallel.For(0,count,new ParallelOptions{CancellationToken=token,MaxDegreeOfParallelism=3},i=>{
                    var node=group[start+i];
                    if(!Allowed(node))return;
                    try {batch[i]=new Lane(node,token);}
                    catch(OperationCanceledException){throw;}
                    catch {h.Failed(node);}
                });
                lock(Gate){
                    token.ThrowIfCancellationRequested();
                    if(closing)throw new OperationCanceledException();
                    for(int i=0;i<count;i++){
                        if(batch[i]==null || !Allowed(batch[i].Node))continue;
                        h.Add(batch[i]);batch[i]=null;
                    }
                }
            } finally {foreach(var candidate in batch)if(candidate!=null)candidate.Dispose();}
            start+=count;
        }
        h.NextFill=DateTime.UtcNow.AddSeconds(20);
    }
    static MultiHub Prepare(Line x,List<Line> nodes,Profile plan,Action<string> status,CancellationToken token){
        var h=new MultiHub(new Lane(x,token),plan.ModeCount);
        try {Fill(h,nodes,plan.SavedWorkers,status,token);return h;}
        catch {h.Dispose();throw;}
    }
    static void Restore(Line previous) {
        if(previous==null || closing || Running)return;
        try {
            var prepared=Prepare(previous,lines,profile,s=>{},CancellationToken.None);
            if(Activate(previous,prepared))return;
            prepared.Dispose();
        } catch{}
        if(!closing)Activate(previous);
    }
    static string ChangeHubPort(CancellationToken token) {
        var current=hub;
        TcpListener fresh=null;
        try {
            fresh=current.Start(0);
            int newPort=((IPEndPoint)fresh.LocalEndpoint).Port;
            Verify(newPort,null,token);
            lock(Gate) {
                token.ThrowIfCancellationRequested();
                if(closing || current!=hub)throw new OperationCanceledException();
                var next=profile.Copy();next.LocalPort=newPort;next.Save();
                current.Swap(fresh);fresh=null;
                profile=next;Port=newPort;PortChanged=true;
            }
            return null;
        } catch(OperationCanceledException){throw;}
          catch{
              return "无法验证或保存新端口，仍在使用原端口。";
          }
        finally{if(fresh!=null)fresh.Stop();}
    }
    internal static string SetMode(int mode,bool retest,Action<string> status,CancellationToken token) {
        if(mode<0 || mode>MaxLanes)return "请选择有效的节点数量。";
        if(profile==null || lines.Count==0)return "请先加载订阅。";
        if(!Trusted())return "转发组件校验失败。";
        var next=profile.Copy();
        next.NodeCount=mode;next.Remember(new string[0]);
        if(pending!=null && (!retest || mode==1)){
            token.ThrowIfCancellationRequested();
            next.Remember(Alternatives(lines,pending,profile.SavedWorkers)
                .Take(InitialCount(mode)-1).Select(x=>x.Tag).ToArray());
            try{next.Save();profile=next;return null;}
            catch{return "保存模式失败，请检查文件夹的写入权限。";}
        }
        var pool=lines.Where(Allowed).ToArray();
        if(pool.Length==0)return "没有允许使用的节点。";
        if(mode==1 || !retest) {
            // Changing the count is not a request for up to 24 MiB of speed tests.
            // Keep the current primary and use the latest scores for new lanes.
            if(mode!=1)next.Remember(profile.SavedWorkers);
            return Apply(next,lines,Candidates(lines,active==null?next.Preferred:active.Tag),Source,false,status,token);
        }
        // Round-robin across regions within each preference tier for very large subscriptions.
        var candidates=pool.GroupBy(x=>x.Region)
            .SelectMany(g=>g.OrderByDescending(x=>x==active).ThenByDescending(Quality).Select((n,i)=>new{n,i}))
            .OrderByDescending(t=>Priority(t.n)).ThenBy(t=>t.i).Take(ScanLimit).Select(t=>t.n).ToArray();
        MeasureBatch(candidates,"正在优选节点",status,token);
        var ranked=Ranked(pool,null,null).Where(n=>Quality(n)>0).ToArray();
        if(ranked.Length==0)return "未取得有效测速结果，已保留原设置。";
        if(pending!=null){
            next.Remember(Alternatives(lines,pending,null).Take(InitialCount(mode)-1).Select(x=>x.Tag).ToArray());
            token.ThrowIfCancellationRequested();
            try{next.Save();profile=next;return null;}
            catch{return "保存候选节点失败，请检查文件夹的写入权限。";}
        }
        return Apply(next,lines,ranked,Source,false,status,token);
    }
    static void MeasureBatch(Line[] sample,string title,Action<string> status,CancellationToken token){
        int done=0;
        object report=new object();
        if(sample.Length>0)status(title+" · 0 / "+sample.Length);
        Parallel.ForEach(sample,new ParallelOptions{MaxDegreeOfParallelism=3,CancellationToken=token},x=>{
            Measurement m;
            using(var limit=CancellationTokenSource.CreateLinkedTokenSource(token)) {
                limit.CancelAfter(16000);
                try{m=Measure(x,limit.Token);}
                catch(OperationCanceledException){token.ThrowIfCancellationRequested();m=new Measurement{Result="超时"};}
            }
            token.ThrowIfCancellationRequested();
            lock(report) {
                x.Measured=DateTime.UtcNow;x.FirstByte=m.FirstByte;x.Rate=m.Rate;x.Result=m.Result;
                status(title+" · "+(++done)+" / "+sample.Length+"   "+x.Name);
            }
        });
        token.ThrowIfCancellationRequested();
    }
    // BeginSwitch has already closed the listener and persisted a safe paused state.
    // Check candidates in speed order; never re-open the previous primary on a failure.
    internal static string StartFastest(Line[][] pools,Action<string> status,CancellationToken token){
        if(Running || pending==null)return "请先停止原转发。";
        if(!Trusted())return "转发组件校验失败。";
        var previous=pending;
        var now=DateTime.UtcNow;
        var cutoff=now.AddMinutes(-15);
        var eligible=pools.Select(g=>g.Where(x=>Allowed(x) && lines.Contains(x) && x!=previous).ToArray())
            .Where(g=>g.Length>0).ToArray();
        try{
            foreach(var group in eligible){
                token.ThrowIfCancellationRequested();
                MeasureBatch(group.Where(x=>!Fresh(x,now)).ToArray(),Priority(group[0])?"优先地区测速":"换点测速",status,token);
                var ranked=group.Where(x=>x.Rate>0 && x.Measured>=cutoff)
                    .OrderByDescending(x=>x.Rate).ThenBy(x=>x.FirstByte).ThenBy(x=>x.Order).ToArray();
                if(ranked.Length==0)continue;
                var err=Apply(profile,lines,ranked,Source,false,status,token);
                if(err==null || Running)return err;
            }
            token.ThrowIfCancellationRequested();
            return "未能启用新节点，转发已停止。请重试或点 ▼ 手选。";
        } finally {if(!Running && pending!=null)HoldPort();}
    }

    // Run from an idle timer. A failed worker is replaced independently: established
    // streams on the healthy worker do not migrate and never need to be re-authenticated.
    internal static bool Maintain(CancellationToken cancel) {
        var h=hub;
        if(h==null || closing)return false;
        var original=h.Lanes;
        int oldTarget=h.Target;
        using(var limit=CancellationTokenSource.CreateLinkedTokenSource(cancel,h.Lifetime.Token)){
            CancellationToken token=limit.Token;
            bool check=DateTime.UtcNow>=h.NextCheck;
            if(check){
                Parallel.ForEach(original,new ParallelOptions{MaxDegreeOfParallelism=3,CancellationToken=token},l=>{
                    if(!l.Worker.Alive)return;
                    try {l.Check(token);l.Failures=0;}
                    catch(OperationCanceledException){throw;}
                    catch{l.Failures++;}
                });
                h.NextCheck=DateTime.UtcNow.AddSeconds(45);
            }
            foreach(var l in original.Where(l=>!l.Worker.Alive || l.Failures>=2)) {
                lock(Gate) {
                    token.ThrowIfCancellationRequested();
                    if(h!=hub)return false;
                    h.Remove(l);
                    h.NextFill=DateTime.MinValue;
                    if(h.Lanes.Length>0)active=h.Lanes[0].Node;
                }
            }
            token.ThrowIfCancellationRequested();
            h.Adapt();
            if(h.Lanes.Length<h.Target && DateTime.UtcNow>=h.NextFill && Trusted())
                Fill(h,lines,null,s=>{},token);
            lock(Gate) {
                token.ThrowIfCancellationRequested();
                if(h!=hub || closing)return false;
                if(original==h.Lanes)return oldTarget!=h.Target;
                if(h.Lanes.Length!=0) {
                    active=h.Lanes[0].Node;
                    var next=profile.Copy();next.Preferred=active.Tag;
                    next.Remember(CurrentTags());
                    try{next.Save();profile=next;}catch{}
                }
                return true;
            }
        }
    }
}
