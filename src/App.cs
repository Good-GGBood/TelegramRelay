using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed partial class PanelWindow : Form {
    static readonly Color Ink=Color.FromArgb(28,47,68), Accent=Color.FromArgb(14,94,166),
        Muted=Color.FromArgb(84,105,127), Light=Color.FromArgb(233,242,251),
        Good=Color.FromArgb(1,122,94), Warn=Color.FromArgb(158,66,26), Rule=Color.FromArgb(222,231,239);
    static readonly Size Compact=new Size(444,286);
    readonly Panel home=new Panel(), settings=new Panel();
    readonly Label status,details,address,subnote,badge;
    const string ProjectUrl="https://github.com/Good-GGBood/TelegramRelay";
    readonly Button apply,quick,arrow,settingsButton,stopButton,starButton;
    readonly Label trayHint;
    readonly LinkLabel exitLink;
    readonly NotifyIcon tray;
    readonly ToolStripItem openLink;
    readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=500};
    bool quit,live,autoOpen,first=true,testing,stopRequested;
    CancellationTokenSource work;
    bool Busy {get{return work!=null;}}
    static Font F(float size,bool bold=false) {
        return new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    }
    static Label Caption(Control parent,string text,int x,int y,int w,int h,float size,Color color,bool bold=false) {
        var l=new Label {Text=text,Bounds=new Rectangle(x,y,w,h),ForeColor=color,Font=F(size,bold),
            UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true};
        parent.Controls.Add(l);return l;
    }
    static Button Btn(Control parent,string text,int x,int y,int w,Action act,bool main=false,int h=38) {
        var b=new Button{Text=text,Bounds=new Rectangle(x,y,w,h),Cursor=Cursors.Hand,
            FlatStyle=FlatStyle.Flat,BackColor=main?Accent:Light,ForeColor=main?Color.White:Accent,Font=F(14,main)};
        if(main)b.EnabledChanged+=(s,e)=>b.BackColor=b.Enabled?Accent:Color.FromArgb(232,237,243);
        b.FlatAppearance.BorderSize=0;b.Click+=(s,e)=>act();parent.Controls.Add(b);return b;
    }
    static void Divider(Control p,int x,int y,int w) {
        p.Controls.Add(new Panel{Bounds=new Rectangle(x,y,w,1),BackColor=Rule});
    }
    static void PaintThumb(object sender,PaintEventArgs e) {
        // Draw the icon instead of relying on a system emoji font.
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using(var p=new Pen(Accent,1.65f){LineJoin=LineJoin.Round})
        using(var shape=new GraphicsPath()) {
            shape.StartFigure();
            shape.AddLine(10,12,13,8);
            shape.AddBezier(13,8,14,6,13,4,15,4);
            shape.AddBezier(15,4,18,4,17,9,16,11);
            shape.AddLine(16,11,21,11);
            shape.AddBezier(21,11,23,11,23,12,22.5f,14);
            shape.AddLine(22.5f,14,21,20);
            shape.AddBezier(21,20,20.5f,22,20,22,18,22);
            shape.AddLine(18,22,14,22);
            shape.AddLine(14,22,10,21);
            shape.CloseFigure();
            g.DrawPath(p,shape);
            g.DrawRectangle(p,5,12,4,10);
        }
    }
    internal PanelWindow(bool trayOnly,bool setup,bool showSettings) {
        autoOpen=setup;
        Text="Telegram 本地代理";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedSingle;
        MaximizeBox=false;BackColor=Color.White;Font=F(14);AutoScaleMode=AutoScaleMode.None;
        ClientSize=Compact;home.Dock=settings.Dock=DockStyle.Fill;settings.Visible=false;
        Controls.Add(home);Controls.Add(settings);
        modeHeading=Caption(home,"TELEGRAM   /   本地代理",24,17,285,23,13,Accent,true);
        badge=Caption(home,"检测中",323,15,96,26,13,Muted,true);
        badge.TextAlign=ContentAlignment.MiddleCenter;
        status=Caption(home,"准备连接…",23,49,260,38,22,Ink,true);
        quick=Btn(home,"更换节点",292,51,94,QuickClick,false,34);
        arrow=Btn(home,"▼",387,51,32,PickMenu,false,34);
        arrow.Font=F(11);arrow.AccessibleName="手动选择节点";
        hints.SetToolTip(arrow,"勾选表示正在使用。点击其他节点会自动切换主节点并启用。");
        details=Caption(home,"正在检查订阅及本机端口",25,89,394,23,13,Muted);
        Divider(home,25,120,394);
        address=Caption(home,"SOCKS5    等待分配端口",25,128,393,25,15,Ink,true);
        subnote=Caption(home,"正在查看 Telegram 的连接状态…",25,152,395,21,13,Muted);
        apply=Btn(home,"在 Telegram 中启用",25,180,194,OpenTelegram,true,42);
        stopButton=Btn(home,"■  停止",227,180,92,StopForwarding,false,42);
        stopButton.AccessibleName="停止转发";
        stopButton.ForeColor=Warn;stopButton.Font=F(14,true);
        hints.SetToolTip(stopButton,"停止所有节点的转发，不退出工具。可点击启用或更换节点恢复。");
        settingsButton=Btn(home,"设置",327,180,92,()=>ShowSettings(true),false,42);
        trayHint=Caption(home,"关闭窗口后在系统托盘继续运行",25,238,270,28,13,Muted);
        starButton=Btn(home,"",306,237,28,OpenProject,false,27);
        starButton.BackColor=Color.White;
        starButton.FlatAppearance.MouseOverBackColor=Light;
        starButton.FlatAppearance.MouseDownBackColor=Color.FromArgb(212,231,250);
        starButton.Paint+=PaintThumb;
        starButton.AccessibleName="打开 GitHub 项目页，给项目点 Star";
        hints.SetToolTip(starButton,"去 GitHub 给项目点 Star");
        exitLink=new LinkLabel {Text="停止并退出",TextAlign=ContentAlignment.MiddleRight,LinkColor=Muted,
            LinkBehavior=LinkBehavior.HoverUnderline,Font=F(13),Bounds=new Rectangle(342,237,77,28)};
        exitLink.LinkClicked+=(s,e)=>Quit();home.Controls.Add(exitLink);
        BuildHomeRates();
        var menu=new ContextMenuStrip();
        menu.Items.Add("打开面板",null,(s,e)=>{Reveal();ShowSettings(false);});
        menu.Items.Add("设置",null,(s,e)=>{Reveal();ShowSettings(true);});
        openLink=menu.Items.Add("在 Telegram 中启用",null,(s,e)=>OpenTelegram());
        menu.Items.Add(new ToolStripSeparator());menu.Items.Add("停止并退出",null,(s,e)=>Quit());
        tray=new NotifyIcon {Icon=Icon,Visible=true,Text=Text,ContextMenuStrip=menu};
        tray.DoubleClick+=(s,e)=>Reveal();
        BuildSettings();
        timer.Tick+=(s,e)=>{
            if(Program.StopEvent.WaitOne(0)) {Quit();return;}
            if(Program.ShowEvent.WaitOne(0))Reveal();
            if(Program.SettingsEvent.WaitOne(0)){Reveal();ShowSettings(true);}
            if(Program.SetupEvent.WaitOne(0)){if(!Busy)OpenTelegram();else Reveal();}
            if(live && !Busy && !Relay.Running){
                live=false;Render("转发已停止，请在设置中重新连接。",true);Reveal();
            }
            PollTelegram();
            AccelerationTick();
            RefreshHomeRates();
        };
        Shown+=(s,e)=>{
            if(!first)return;first=false;
            if(trayOnly)Hide();
            if(showSettings)ShowSettings(true);
            timer.Start();Connect(null,null,false);
        };
        FormClosing+=(s,e)=>{
            if(!quit && e.CloseReason==CloseReason.UserClosing) {e.Cancel=true;Hide();}
        };
        FormClosed+=(s,e)=>{
            quit=true;timer.Stop();CancelHealth();if(Busy)work.Cancel();tray.Visible=false;tray.Dispose();Relay.Close();
        };
    }
    void OpenProject() {
        try { Process.Start(new ProcessStartInfo(ProjectUrl){UseShellExecute=true}); }
        catch (System.ComponentModel.Win32Exception) {
            MessageBox.Show(this,"无法打开默认浏览器，请手动访问：\n"+ProjectUrl,
                "GitHub 项目",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
    }
    void ShowSettings(bool show) {
        SuspendLayout();
        if(!show){
            newUrl.Clear();
            if(!Busy && live){details.ForeColor=Muted;details.Text=Summary();}
        }
        home.Visible=!show;settings.Visible=show;
        if(show){settings.BringToFront();Buttons();}
        else RefreshHomeRates();
        ResumeLayout();
    }
    void Reveal(){Show();WindowState=FormWindowState.Normal;Activate();}
    void Quit(){quit=true;Close();}
    void Message(string text,bool error=false) {
        lastNote=note.Text=text;note.ForeColor=error?Warn:Muted;
        hints.SetToolTip(note,text);
        details.Text=text;details.ForeColor=error?Warn:Muted;
    }
    void Render(string text,bool error,bool keepSelection=false) {
        live=Relay.Running;
        if(!live || watchPid!=Relay.ProcessId)ResetWatch();
        Line shown=Relay.DisplayLine;
        UpdateHeading();
        status.ForeColor=shown!=null?Ink:Warn;
        address.Text=live?"SOCKS5     127.0.0.1 : "+Relay.Port:"SOCKS5     转发已停止";
        currentSub.Text=Relay.Host==""?"暂无可用订阅":Relay.Count+" 个节点  ·  "+Relay.SubscriptionFormat+"  ·  "+Relay.Host;
        hints.SetToolTip(currentSub,currentSub.Text);
        currentPort.Text=live?"127.0.0.1:"+Relay.Port:"未监听";
        portHint.Text=live && Relay.PortChanged?"端口已更换，请在 Telegram 中重新启用。":"端口不变时，无需重新配置 Telegram。";
        portHint.ForeColor=live && Relay.PortChanged?Warn:Muted;
        Message(text,error);Rebuild(!keepSelection);if(!keepSelection)LoadRegions();Buttons();
        if(live && !error){
            note.Text=Relay.Selected+"    ·    127.0.0.1:"+Relay.Port+"    ·    "+Relay.Count+" 个节点";
            note.ForeColor=Good;
            hints.SetToolTip(note,text);
        }
        if(!error && Relay.Pending!=null){
            note.Text="已分配 "+Relay.Planned().Length+" 个候选节点   ·   等待手动启用";
            hints.SetToolTip(note,note.Text);
        }
        lastNote=note.Text;
        if(pageIndex==3 && !error && !Busy)RegionHint();
        PaintStatus();
        RefreshHomeRates();
    }
    void CancelWork() {
        if(!Busy)return;
        work.Cancel();cancel.Enabled=false;Message("正在停止…");
    }
    async void Connect(Line selected,string replace,bool reassign,int? mode=null,bool retest=false,Line[][] switchPools=null) {
        if(Busy || quit)return;
        finding=switchPools!=null;
        work=new CancellationTokenSource();
        var my=work;
        var token=my.Token;
        progress.Width=0;Buttons();
        Message(finding?"原转发已停止，正在自动换点…":"正在检查连接…");
        if(!live && selected==null){status.Text=finding?"正在选择最快节点…":"正在连接…";status.ForeColor=Ink;}
        Action<string> report=t=>{
            if(!quit && IsHandleCreated)BeginInvoke((Action)(()=>{
                if(work==my && !token.IsCancellationRequested)Message(t);
            }));
        };
        string err=null;
        try {
            err=await Task.Run(()=>switchPools!=null?Relay.StartFastest(switchPools,report,token):
                mode.HasValue?Relay.SetMode(mode.Value,retest,report,token):
                reassign?Relay.NewPort(report,token):
                selected!=null?Relay.Choose(selected,report,token):Relay.Reload(replace,report,token));
        } catch(OperationCanceledException){err=finding?"换点已取消，转发保持停止。":"已取消操作。";}
          catch {err="操作失败，请检查订阅和网络。";}
        if(quit || IsDisposed)return;
        my.Dispose();work=null;finding=false;
        if(stopRequested){StopForwarding();return;}
        if(mode.HasValue && err!=null)syncedMode=-1;
        string ok=reassign?"端口已更换，请在 Telegram 中重新启用。":
            Relay.Pending!=null?"已分配 "+Relay.Planned().Length+" 个候选节点，等待手动启用。":Summary();
        if(err==null && (reassign || mode.HasValue || Relay.Multi || selected!=null || switchPools!=null)){
            ResetWatch();
            healthAt=DateTime.UtcNow.AddSeconds(10);
        }
        Render(err??ok,err!=null);
        if(mode.HasValue && err==null && live && !Relay.PortChanged) {
            note.Text=Relay.Multi?Summary():"已切回单节点模式。";
            note.ForeColor=Relay.Shortfall?Warn:Good;
            lastNote=note.Text;
        }
        if(pageIndex==4 && err==null)AccelerationHint();
        if(replace!=null && err==null){newUrl.Clear();Tab(0);}
        if(live && Relay.PortChanged && (reassign || firstConnect)) {
            Message("端口已改为 "+Relay.Port+"，请在 Telegram 中重新启用。",true);
            if(settings.Visible)Tab(2);
        }
        if(firstConnect && Relay.Host=="" && !live) {
            Reveal();ShowSettings(true);Tab(1);newUrl.Focus();
        }
        firstConnect=false;
        if((!live || Relay.PortChanged) && !Visible)Reveal();
        if(autoOpen || selected!=null || switchPools!=null) {
            autoOpen=false;
            if(live && err==null && !confirmed)BeginConfirmation();
        }
    }
    bool firstConnect=true;
}

static class Program {
    internal static EventWaitHandle ShowEvent,StopEvent,SetupEvent,SettingsEvent;
    const string Key=@"Local\TGLocalRelay_10808_B4D82E6E";
    [STAThread]
    static int Main(string[] args) {
        bool owner;
        using(var instance=new Mutex(true,Key,out owner))
        using(ShowEvent=new EventWaitHandle(false,EventResetMode.AutoReset,Key+"_show"))
        using(StopEvent=new EventWaitHandle(false,EventResetMode.AutoReset,Key+"_stop"))
        using(SetupEvent=new EventWaitHandle(false,EventResetMode.AutoReset,Key+"_setup"))
        using(SettingsEvent=new EventWaitHandle(false,EventResetMode.AutoReset,Key+"_settings")) {
            if(args.Contains("--stop")){if(!owner)StopEvent.Set();return 0;}
            if(!owner) {
                if(args.Contains("--check"))return 3;
                if(args.Contains("--setup"))SetupEvent.Set();
                else if(args.Contains("--settings"))SettingsEvent.Set();
                else ShowEvent.Set();
                return 0;
            }
            try {
                if(args.Contains("--check")) {
                    string error=Relay.Reload(null,t=>Console.WriteLine(t),CancellationToken.None);
                    Console.WriteLine(error??("OK: "+Relay.Selected+" / "+Relay.Count+" / "+Relay.Source+" : "+Relay.Port));
                    return error==null?0:2;
                }
                Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new PanelWindow(args.Contains("--tray") || args.Contains("--setup"),args.Contains("--setup"),args.Contains("--settings")));
                return 0;
            } finally {Relay.Close();}
        }
    }
}
