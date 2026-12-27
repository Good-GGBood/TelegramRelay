using System;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;

sealed partial class PanelWindow {
    bool confirmed,scanning,unknown,finding;
    int watchPid,misses,watchVersion;
    DateTime launchAt,waitUntil,scanAt;
    readonly Dictionary<int,DateTime> seen=new Dictionary<int,DateTime>();
    string lastNote="";
    string Summary() {
        if(Relay.Offline)return "正在检查可用线路，稍后自动重试。";
        if(Relay.Multi && Relay.Pending==null && Relay.Running) {
            if(Relay.Shortfall)return "已连接 "+Relay.ReadyCount+" / "+Relay.Wanted+" 个节点，等待其他可用线路。";
            return Relay.Adaptive?"自动调节 "+Relay.AutoMin+"–"+Relay.AutoMax+" 个节点    /    设置 → 多节点查看网速":
                "按连接分流    /    设置 → 多节点可查看实时网速";
        }
        var enabled=Relay.Nodes.Where(Relay.Allowed).ToArray();
        int regions=enabled.Where(Relay.Priority).Select(x=>x.Region).Distinct().Count();
        return enabled.Length+" 个可选节点    /    "+(regions>0?"优先 "+regions+" 个地区，按实测速率选择":"换点时优先选下载最快的节点");
    }
    void ResetWatch(){
        watchVersion++;watchPid=Relay.ProcessId;misses=0;confirmed=false;unknown=false;
        launchAt=waitUntil=scanAt=DateTime.MinValue;seen.Clear();
    }
    void PaintStatus(){
        if(sendPort==null)return;
        bool loading=Busy && !testing && !finding;
        bool waiting=live && !confirmed && waitUntil>DateTime.UtcNow;
        bool on=confirmed && live && !finding && !Relay.Offline;
        bool off=Relay.Pending!=null;
        bool inspect=unknown && live && !on;
        badge.Text=finding?"●  换点中":on?"●  已启用":waiting?"●  连接中":loading?"●  检查中":inspect?"●  待确认":off?"●  已停止":"●  未启用";
        badge.ForeColor=on?Good:waiting || loading?Accent:Muted;
        badge.BackColor=on?Color.FromArgb(218,246,236):waiting || loading?Light:Color.FromArgb(237,241,245);
        string title=on?"已在 Telegram 中启用":waiting?"等待 Telegram 连接…":
            loading && off?"正在验证节点…":"在 Telegram 中启用";
        apply.Enabled=sendPort.Enabled=(live || off) && !loading && !finding && !waiting && !Relay.Offline;
        apply.Text=sendPort.Text=title;
        apply.BackColor=sendPort.BackColor=on?Good:apply.Enabled?Accent:Color.FromArgb(232,237,243);
        apply.Cursor=sendPort.Cursor=on?Cursors.Default:Cursors.Hand;
        openLink.Text=title;openLink.Enabled=apply.Enabled && !on;
        stopButton.Enabled=!stopRequested && (live || Busy);
        stopButton.Text=stopRequested?"停止中…":"■  停止";
        stopButton.BackColor=stopButton.Enabled?Color.FromArgb(255,233,226):Color.FromArgb(237,241,245);
        subnote.Text=Relay.Offline?"线路暂不可用，正在自动重试。":
            finding?"旧转发已停止。验证成功后将自动启用新节点。":
            on?"已检测到 Telegram 正在使用此代理。":
            waiting?(launchAt==DateTime.MinValue?"请在 Telegram 中确认连接。":"正在等待 Telegram 重新连接…"):
            loading?(off?"验证通过后才会启动新节点。":"正在检查本机代理和订阅…"):
            off?"点击下方按钮恢复，或更换节点并自动启用。":
            inspect?"暂时无法检测 Telegram 连接，请在客户端确认。":
            live && Relay.PortChanged?"端口已更换，请在 Telegram 中重新启用。":
            live?"尚未检测到 Telegram 连接，点击下方按钮启用。":"请先选择一个可用节点。";
        subnote.ForeColor=on?Good:off || inspect?Warn:Muted;
        quick.Text=finding?"取消换点":testing?"停止测速":loading?"取消":"更换节点";
        quick.Enabled=Busy?!work.IsCancellationRequested:Relay.Nodes.Any(x=>Relay.Allowed(x) && x!=Relay.DisplayLine);
        arrow.Enabled=!Busy && Relay.Nodes.Any(Relay.Allowed);
        hints.SetToolTip(quick,Busy?"停止当前操作":"先停旧转发，按偏好选择下载最快的其他节点并自动启用。每个待测节点最多 1 MiB。");
        hints.SetToolTip(apply,on?"已检测到 Telegram 与本机代理的持续连接":"启用所选节点，必要时在 Telegram 内确认连接");
        tray.Text="Telegram 代理 · "+badge.Text.Replace("●  ","")+
            (Relay.DisplayLine==null?"":" · "+new string(Relay.DisplayLine.Name.Take(34).ToArray()));
        if(live && on){portHint.Text="Telegram 已连接到当前端口。";portHint.ForeColor=Good;}
        else if(live){portHint.Text=Relay.PortChanged?"端口已更换，请在 Telegram 中重新启用。":"请在 Telegram 使用上方代理地址。";portHint.ForeColor=Muted;}
    }
    void StopForwarding(){
        if(quit)return;
        autoOpen=false;
        CancelHealth();
        if(Busy){
            stopRequested=true;
            CancelWork();
            PaintStatus();
            return;
        }
        stopRequested=false;
        string err=Relay.Running?Relay.BeginSwitch():null;
        ResetWatch();
        Render(err??"已停止所有节点转发。工具保持打开。",err!=null);
    }
    void OpenTelegram() {
        if((Busy && !testing) || quit || confirmed)return;
        if(Relay.Pending!=null) {
            if(!Busy)Connect(Relay.Pending,null,false);
            return;
        }
        if(!live || !Relay.Running)return;
        LaunchLink();
    }
    void BeginConfirmation(){
        // A saved local proxy typically reconnects on its own; avoid a duplicate Telegram prompt.
        launchAt=DateTime.UtcNow.AddSeconds(6);
        waitUntil=launchAt.AddSeconds(15);
        PaintStatus();
    }
    void LaunchLink(){
        launchAt=DateTime.MinValue;
        if(!live || !Relay.Running || confirmed || Relay.Pending!=null)return;
        try {
            Process.Start(new ProcessStartInfo(Relay.Link){UseShellExecute=true});
            waitUntil=DateTime.UtcNow.AddSeconds(15);
        } catch {
            waitUntil=DateTime.MinValue;
            Reveal();Message("请手动添加 SOCKS5：127.0.0.1:"+Relay.Port+"。",true);
        }
        PaintStatus();
    }
    async void PollTelegram(){
        if(quit || scanning || !live || (Busy && !testing) || Relay.Active==null)return;
        int pid=Relay.ProcessId,port=Relay.Port,up=Relay.Active.Port;
        if(pid<=0 || watchPid!=pid || DateTime.UtcNow<scanAt)return;
        scanAt=DateTime.UtcNow.AddMilliseconds(Visible || waitUntil>DateTime.UtcNow?800:2500);
        int v=watchVersion;
        HashSet<int> sessions;
        scanning=true;
        try {sessions=await Task.Run(()=>TelegramStatus.Read(pid,port,up,Relay.Forwarded()));}
        finally {scanning=false;}
        if(quit || IsDisposed || v!=watchVersion || Relay.ProcessId!=pid || Relay.Port!=port || !live)return;
        var now=DateTime.UtcNow;
        bool was=confirmed,failed=unknown;
        unknown=sessions==null;
        if(unknown || sessions.Count==0) {
            seen.Clear();
            if(++misses>=2)confirmed=false;
        } else {
            misses=0;
            foreach(int k in seen.Keys.Where(k=>!sessions.Contains(k)).ToArray())seen.Remove(k);
            foreach(int k in sessions)if(!seen.ContainsKey(k))seen.Add(k,now);
            // Exclude transient proxy checks and speed probes.
            if(seen.Values.Any(t=>(now-t).TotalSeconds>=1.75)){
                confirmed=true;launchAt=waitUntil=DateTime.MinValue;
            }
        }
        bool expired=waitUntil!=DateTime.MinValue && now>=waitUntil;
        if(expired)waitUntil=launchAt=DateTime.MinValue;
        if(launchAt!=DateTime.MinValue && now>=launchAt && seen.Count==0 && !confirmed)LaunchLink();
        if(was!=confirmed || failed!=unknown || expired) {
            PaintStatus();
            if(Relay.Active!=null)Redraw(Relay.Active);
        }
    }
    void PickMenu(){
        if(Busy)return;
        var menu=new ContextMenuStrip{Font=F(14),ShowImageMargin=false,ShowCheckMargin=true};
        var workers=Relay.Workers;
        if(workers.Length==0 && Relay.Running && Relay.Active!=null)workers=new[]{Relay.Active};
        menu.Closed+=(s,e)=>BeginInvoke((Action)(()=>menu.Dispose()));
        foreach(var group in Relay.Nodes.Where(Relay.Allowed).GroupBy(x=>x.Region).OrderByDescending(g=>Relay.Priority(g.First()))) {
            if(menu.Items.Count>0)menu.Items.Add(new ToolStripSeparator());
            foreach(var item in group) {
                var x=item;
                int index=Array.IndexOf(workers,x);
                string role=index<0?"":index==0?"   · 主节点":index>=Relay.Wanted?"   · 收尾中":"   · 辅 "+index;
                string name=x.Name.Replace("&","&&")+role+(Relay.Fresh(x,DateTime.UtcNow)?"   "+Rate(x.Rate):"");
                var b=new ToolStripMenuItem(name,null,(s,e)=>Choose(x)){Checked=index>=0};
                if(Relay.Priority(x))b.ForeColor=Accent;
                if(index>=0)b.ForeColor=Good;
                menu.Items.Add(b);
            }
        }
        menu.Show(arrow,new Point(arrow.Width,arrow.Height),ToolStripDropDownDirection.BelowLeft);
    }
    void QuickClick() {
        if(Busy){CancelWork();return;}
        SwitchFastest();
    }
    void SwitchFastest() {
        if(Busy || quit)return;
        var pools=Relay.Pools();
        if(pools.Length==0){Message("没有其他可用节点，请检查换点偏好。",true);return;}
        var now=DateTime.UtcNow;
        int total=pools.Sum(g=>g.Count(x=>!Relay.Fresh(x,now)));
        if(total>50 && MessageBox.Show(this,"更换节点将停止当前转发，最多下载 "+total+" MiB 的测试数据。继续吗？",
            "选择最快节点",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        CancelHealth();
        string err=Relay.BeginSwitch();
        if(err!=null){Message(err,true);return;}
        Render("正在比较下载速度…",false);
        Connect(null,null,false,switchPools:pools);
    }
}
