using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

sealed partial class PanelWindow {
    sealed class NodeGrid : DataGridView {
        public NodeGrid() { DoubleBuffered=true; }
    }
    readonly Panel[] pages={new Panel(),new Panel(),new Panel(),new Panel(),new Panel()};
    readonly Button[] tabs=new Button[5];
    readonly NodeGrid grid=new NodeGrid();
    readonly TextBox newUrl=new TextBox();
    readonly string[] heads={"节点名称","连接","首包","下载速度","状态"};
    readonly ToolTip hints=new ToolTip{InitialDelay=350,ReshowDelay=100,AutoPopDelay=8000};
    const int Inset=12;
    static int BodyWidth { get {return Compact.Width-2*Inset;} }
    Button useLine,one,all,cancel,refresh,replaceSub,choosePort,sendPort,next,blockNodes;
    Label note,currentSub,currentPort,portHint;
    Panel progress;
    bool filling;
    int sort=-1;
    bool desc;
    void BuildSettings() {
        Disposed+=(s,e)=>hints.Dispose();
        var back=Btn(settings,"← 返回",Inset,6,83,()=>ShowSettings(false),false,36);
        back.AccessibleName="返回主页";
        back.BackColor=Ink;back.ForeColor=Color.White;back.Font=F(16,true);
        back.FlatAppearance.MouseOverBackColor=Accent;
        hints.SetToolTip(back,"返回主页  ·  Esc");
        string[] labels={"节点测速","订阅","端口","换点偏好","多节点"};
        for(int i=0;i<pages.Length;i++) {
            int n=i;
            int left=new[]{103,327,381,248,180}[i];
            int width=new[]{73,50,51,75,64}[i];
            tabs[i]=Btn(settings,labels[i],left,9,width,()=>Tab(n),false,30);
            tabs[i].Font=F(13,true);
            pages[i].Bounds=new Rectangle(Inset,47,BodyWidth,190);
            settings.Controls.Add(pages[i]);
        }
        Divider(settings,Inset,244,BodyWidth);
        progress=new Panel{Bounds=new Rectangle(Inset,242,0,3),BackColor=Accent};
        settings.Controls.Add(progress);progress.BringToFront();
        note=Caption(settings,"正在读取订阅…",Inset,249,BodyWidth,31,13,Muted);
        cancel=Btn(settings,"停止",344,250,88,CancelWork,false,29);
        cancel.Visible=false;
        BuildGrid();BuildSubscription();BuildPorts();BuildRegions();BuildAcceleration();Tab(0);Buttons();
    }
    protected override bool ProcessCmdKey(ref Message msg,Keys keyData) {
        if(keyData==Keys.Escape && settings.Visible && !lanePicker.DroppedDown &&
            (grid.ContextMenuStrip==null || !grid.ContextMenuStrip.Visible)){
            ShowSettings(false);return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }
    void Tab(int index) {
        pageIndex=index;
        for(int i=0;i<pages.Length;i++) {
            pages[i].Visible=i==index;
            tabs[i].BackColor=i==index?Accent:Light;
            tabs[i].ForeColor=i==index?Color.White:Accent;
        }
        if(!Busy) {
            if(index==3)RegionHint();
            else if(!String.IsNullOrEmpty(lastNote)){note.Text=lastNote;note.ForeColor=Muted;hints.SetToolTip(note,note.Text);}
        }
        if(index==4){RefreshAcceleration();if(!Busy)AccelerationHint();}
    }
    void BuildGrid() {
        Panel p=pages[0];
        grid.Bounds=new Rectangle(0,0,BodyWidth,150);
        grid.AutoGenerateColumns=false;grid.AllowUserToAddRows=false;grid.AllowUserToDeleteRows=false;
        grid.AllowUserToResizeRows=false;grid.AllowUserToResizeColumns=false;
        grid.RowHeadersVisible=false;grid.ReadOnly=true;grid.MultiSelect=true;
        grid.EditMode=DataGridViewEditMode.EditProgrammatically;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
        grid.EnableHeadersVisualStyles=false;grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;
        grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;grid.GridColor=Rule;
        grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight=25;grid.RowTemplate.Height=25;
        grid.DefaultCellStyle=new DataGridViewCellStyle{Font=F(13),ForeColor=Ink,BackColor=Color.White,
            SelectionBackColor=Color.FromArgb(214,234,255),SelectionForeColor=Ink,Padding=new Padding(3,0,0,0)};
        grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{Font=F(13,true),ForeColor=Muted,
            BackColor=Color.FromArgb(240,245,250),SelectionForeColor=Muted,SelectionBackColor=Light,
            Alignment=DataGridViewContentAlignment.MiddleLeft,Padding=new Padding(3,0,0,0),WrapMode=DataGridViewTriState.False};
        grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        grid.ScrollBars=ScrollBars.Vertical;
        int[] widths={100,55,76,94,78};
        for(int i=0;i<heads.Length;i++) {
            grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=heads[i],FillWeight=widths[i],
                SortMode=DataGridViewColumnSortMode.NotSortable});
        }
        grid.Columns[0].HeaderCell.ToolTipText="双击选用；Ctrl 或 Shift 多选测速、禁用或解除禁用";
        grid.Columns[3].HeaderCell.ToolTipText="点击按实测下载速度排序";
        grid.Columns[2].HeaderCell.ToolTipText="从连接代理到收到下载响应头的时间，含握手";
        grid.SelectionChanged+=(s,e)=>{if(!filling)Buttons();};
        grid.CellMouseDown+=(s,e)=>{
            if(e.Button==MouseButtons.Right && e.RowIndex>=0 && !grid.Rows[e.RowIndex].Selected){
                grid.ClearSelection();grid.CurrentCell=grid.Rows[e.RowIndex].Cells[0];
                grid.Rows[e.RowIndex].Selected=true;
            }
        };
        var menu=new ContextMenuStrip{ShowImageMargin=false,Font=F(14)};
        var block=menu.Items.Add("禁用所选节点",null,(s,e)=>SetNodeRule(true));
        var unblock=menu.Items.Add("解除所选节点的禁用",null,(s,e)=>SetNodeRule(false));
        block.ForeColor=Warn;unblock.ForeColor=Good;
        menu.Opening+=(s,e)=>{
            var a=Selection();
            e.Cancel=Busy || a.Length==0;
            block.Enabled=a.Any(x=>!Relay.Blocked(x));
            unblock.Enabled=a.Any(Relay.Blocked);
        };
        grid.ContextMenuStrip=menu;
        Disposed+=(s,e)=>menu.Dispose();
        grid.CellDoubleClick+=(s,e)=>{if(!Busy && e.RowIndex>=0)Choose((Line)grid.Rows[e.RowIndex].Tag);};
        grid.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;UseSelected();}};
        grid.ColumnHeaderMouseClick+=(s,e)=>{
            int c=e.ColumnIndex;
            if(c<0 || Busy)return;
            desc=sort==c?!desc:c==3;sort=c;Rebuild(false);
        };
        p.Controls.Add(grid);
        useLine=Btn(p,"选用节点",0,157,76,UseSelected,true,32);
        next=Btn(p,"下一个",80,157,62,Next,false,32);
        blockNodes=Btn(p,"禁用所选",146,157,80,()=>{
            var a=Selection();
            if(a.Length!=0)SetNodeRule(!a.All(Relay.Blocked));
        },false,32);
        one=Btn(p,"单节点测速",230,157,85,()=>StartTests(Selection().Where(Relay.Allowed).ToArray()),false,32);
        all=Btn(p,"全部测速",319,157,101,()=>StartTests(Displayed().Where(Relay.Allowed).ToArray()),false,32);
        foreach(var b in new[]{useLine,next,blockNodes,one,all})b.Font=F(13,b==blockNodes || b==useLine);
        hints.SetToolTip(blockNodes,"可按 Ctrl 或 Shift 多选。单独禁用的节点不会被选用、测速或自动补位。右键也可解除禁用。");
        hints.SetToolTip(useLine,"停止旧转发，验证并自动启用所选节点");
        hints.SetToolTip(one,"按 Ctrl 或 Shift 多选节点，每个节点最多采样 1 MiB");
        hints.SetToolTip(all,"逐个测速，每个节点最多采样 1 MiB，可随时停止");
    }
    void BuildSubscription() {
        Panel p=pages[1];
        currentSub=Caption(p,"尚未读取",3,1,304,32,15,Ink,true);
        refresh=Btn(p,"更新订阅",314,2,106,()=>Connect(null,null,false),false,30);
        Divider(p,0,40,BodyWidth);
        Caption(p,"粘贴新的 HTTPS 订阅链接，验证成功后再替换。",2,47,416,23,13,Ink);
        newUrl.Bounds=new Rectangle(2,75,416,27);newUrl.Font=F(16);
        newUrl.UseSystemPasswordChar=true;newUrl.MaxLength=8192;newUrl.ShortcutsEnabled=true;
        newUrl.AccessibleName="新的 HTTPS 订阅链接";
        newUrl.TextChanged+=(s,e)=>Buttons();
        newUrl.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Replace();}};
        p.Controls.Add(newUrl);
        Caption(p,"自动识别：明文、Base64、Clash YAML、sing-box JSON",2,104,416,22,13,Muted);
        var formats=Caption(p,"支持 VLESS、Trojan、VMess 和 Shadowsocks 常用配置",2,126,416,22,13,Muted);
        hints.SetToolTip(formats,"只导入兼容节点，不加载外部规则。链接和缓存在本机加密保存。");
        replaceSub=Btn(p,"验证并更换订阅",0,157,254,Replace,true,32);
        Btn(p,"清空输入",260,157,160,()=>newUrl.Clear(),false,32);
    }
    void Replace() {
        if(Busy)return;
        var value=newUrl.Text.Trim();
        if(!Profile.Valid(value)){Message("请输入完整的 HTTPS 订阅链接。",true);newUrl.Focus();return;}
        Connect(null,value,false);
    }
    void BuildPorts() {
        Panel p=pages[2];
        Caption(p,"SOCKS5   /   仅本机",2,2,183,23,13,Muted,true);
        Caption(p,"自动选择空闲端口已开启",184,2,234,23,13,Good,true).TextAlign=ContentAlignment.MiddleRight;
        currentPort=Caption(p,"未监听",1,27,416,35,22,Ink,true);
        Caption(p,"优先使用上次的端口，如被占用则自动分配并记住新端口。",2,67,416,23,13,Muted);
        Caption(p,"测速使用独立的临时端口，不切换 Telegram 当前连接。",2,90,416,23,13,Muted);
        Divider(p,0,119,BodyWidth);
        portHint=Caption(p,"",2,124,416,25,13,Muted);
        sendPort=Btn(p,"在 Telegram 中启用",0,157,215,OpenTelegram,true,32);
        choosePort=Btn(p,"重新分配空闲端口",221,157,199,()=>{
            if(!Busy && MessageBox.Show(this,"更换端口后需要在 Telegram 重新确认代理，连接会短暂中断。继续吗？",
                "重新分配端口",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)==DialogResult.OK)
                Connect(null,null,true);
        },false,32);
    }
    Line[] Selection() {
        return grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r=>r.Index).Select(r=>(Line)r.Tag).Where(x=>x!=null).ToArray();
    }
    Line[] Displayed(){return grid.Rows.Cast<DataGridViewRow>().Select(r=>(Line)r.Tag).ToArray();}
    void UseSelected(){var a=Selection();if(a.Length==1)Choose(a[0]);}
    void Choose(Line x) {
        if(Busy || x==null)return;
        if(!Relay.Allowed(x)){Message(Relay.BlockReason(x),true);return;}
        if(x==Relay.Active && Relay.Running && !Relay.Offline) {ShowSettings(false);return;}
        CancelHealth();
        string err=Relay.Stage(x);
        if(err!=null){Message(err,true);return;}
        Render("正在切换至 "+x.Name+"…",false);
        ShowSettings(false);
        Connect(x,null,false);
    }
    void Next(){
        if(Busy || Relay.Count==0)return;
        var a=Relay.Nodes.Where(Relay.Allowed).ToArray();if(a.Length==0)return;
        int i=Array.IndexOf(a,Relay.DisplayLine);Choose(a[(i+1)%a.Length]);
    }
    void SetNodeRule(bool block) {
        if(Busy || quit)return;
        var a=Selection().Where(x=>Relay.Blocked(x)!=block).ToArray();
        if(a.Length==0)return;
        if(block && !Relay.Nodes.Any(x=>Relay.Allowed(x) && !a.Contains(x))){
            Message("请至少保留一个允许使用的节点。",true);return;
        }
        var workers=Relay.Workers;
        if(block && live && (a.Contains(Relay.Active) || workers.Any(a.Contains))){
            string effect=workers.Any(x=>!a.Contains(x))?
                "这些节点上的连接将中断，其他线路会继续转发并尝试补位。":
                "当前转发将暂停，需要在主页手动启用其他节点。";
            if(MessageBox.Show(this,"所选节点正在使用。"+effect+"\n确定禁用 "+a.Length+" 个节点吗？",
                "禁用节点",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        }
        CancelHealth();
        var err=Relay.SetBlocked(a,block);
        if(err!=null){Message(err,true);return;}
        healthAt=DateTime.MinValue;
        Render(Relay.Pending==null?Summary():"已重新分配候选节点，等待手动启用。",false,true);
        string info=block?"已禁用 "+a.Length+" 个节点":"已解除 "+a.Length+" 个节点的单独禁用";
        info+=Relay.Pending!=null?"  ·  待手动启用":!block && a.Any(x=>!Relay.Allowed(x))?"  ·  地区限制仍生效":
              "  ·  可用 "+Relay.Nodes.Count(Relay.Allowed)+" 个节点";
        lastNote=note.Text=info;note.ForeColor=block?Warn:Good;
        hints.SetToolTip(note,info);
    }
    void Buttons() {
        if(useLine==null || replaceSub==null || choosePort==null || filling)return;
        var selected=Selection();
        bool ready=!Busy;
        if(Busy)CancelHealth();
        RefreshAcceleration();
        PaintStatus();
        prefBox.Enabled=ready;
        savePref.Enabled=resetPref.Enabled=ready && Relay.Count>0;
        choosePort.Enabled=ready && live;
        refresh.Enabled=ready && Relay.Host!="";newUrl.Enabled=ready;
        replaceSub.Enabled=ready && newUrl.Text.Trim().Length!=0;
        int permitted=Relay.Nodes.Count(Relay.Allowed),count=selected.Count(Relay.Allowed);
        bool restore=selected.Length>0 && selected.All(Relay.Blocked);
        blockNodes.Text=restore?"解除禁用":"禁用所选";
        blockNodes.BackColor=restore?Color.FromArgb(218,246,236):Color.FromArgb(255,235,227);
        blockNodes.ForeColor=restore?Good:Warn;
        blockNodes.Enabled=ready && selected.Length>0;
        one.Text=selected.Length>1?"测速所选":"单节点测速";
        one.Enabled=ready && count>0;
        all.Text=permitted>0?"全部测速("+permitted+")":"全部测速";
        all.Enabled=ready && permitted>0;
        next.Enabled=ready && permitted>1;
        bool current=selected.Length==1 && selected[0]==Relay.Active && live && !Relay.Offline;
        useLine.Text=current?"当前节点":"选用节点";
        useLine.Enabled=ready && selected.Length==1 && count==1 && !current;
        note.Width=Busy?BodyWidth-cancel.Width-8:BodyWidth;
        cancel.Visible=Busy;cancel.Enabled=Busy && !work.IsCancellationRequested;
        cancel.Text=finding?"取消换点":testing?"停止测速":"取消";
    }
    static string Rate(double b) {
        return b<=0?"—":b>=1048576?(b/1048576).ToString("0.00")+" MiB/s":(b/1024).ToString("0.0")+" KiB/s";
    }
    void DrawRow(DataGridViewRow row,Line x) {
        bool current=live && Relay.Active==x;
        bool ok=Relay.Allowed(x);
        int lane=Array.IndexOf(Relay.Workers,x);
        bool blocked=Relay.Blocked(x);
        row.SetValues(x.Name,!ok?"禁用":current?(Relay.Multi?"主节点":confirmed?"使用中":"就绪"):lane>0?"辅 "+lane:x==Relay.Pending?"待启用":Relay.Priority(x)?"优先":"",
            x.FirstByte>0?x.FirstByte+" ms":"—",Rate(x.Rate),!ok?(blocked?"单独禁用":"地区禁用"):x.Result==""?"待测试":x.Result);
        row.Cells[4].ToolTipText=ok?"":blocked && Relay.Mode(x.Region)==2?"节点和地区均已禁用，需分别解除。":Relay.BlockReason(x);
        row.Cells[0].ToolTipText=x.Name+"   /   "+x.Protocol.ToUpperInvariant()+" · "+x.Network;
        row.Cells[1].Style.ForeColor=row.Cells[1].Style.SelectionForeColor=!ok?Warn:current && confirmed?Good:Accent;
        row.Cells[3].Style.ForeColor=row.Cells[3].Style.SelectionForeColor=x.Rate>0?Accent:Muted;
        row.Cells[4].Style.ForeColor=row.Cells[4].Style.SelectionForeColor=!ok?Warn:x.Result==""?Muted:x.Result=="测速中"?Accent:x.Rate>0?Good:Warn;
    }
    void Rebuild(bool current) {
        var choices=new HashSet<string>(Selection().Select(x=>x.Tag));
        var rows=Relay.Nodes;
        if(sort>=0) Array.Sort(rows,(a,b)=>{
            if(sort==3 && (a.Rate>0)!=(b.Rate>0))return a.Rate>0?-1:1;
            if(sort==2 && (a.FirstByte>0)!=(b.FirstByte>0))return a.FirstByte>0?-1:1;
            int c=sort==0?String.Compare(a.Name,b.Name,StringComparison.CurrentCulture):
                sort==1?(b==Relay.Active).CompareTo(a==Relay.Active):
                sort==2?a.FirstByte.CompareTo(b.FirstByte):sort==3?a.Rate.CompareTo(b.Rate):
                String.Compare(a.Result,b.Result,StringComparison.CurrentCulture);
            return c==0?a.Order.CompareTo(b.Order):desc?-c:c;
        });
        filling=true;grid.SuspendLayout();
        try {
            for(int i=0;i<heads.Length;i++)grid.Columns[i].HeaderText=heads[i]+(sort==i?(desc?" ▼":" ▲"):"");
            grid.Rows.Clear();
            int target=-1;
            foreach(Line x in rows) {
                int i=grid.Rows.Add();
                DataGridViewRow r=grid.Rows[i];r.Tag=x;DrawRow(r,x);
                if((current && x==Relay.DisplayLine) || (!current && choices.Contains(x.Tag) && target<0))target=i;
            }
            if(rows.Length>0) {
                if(target<0)target=0;
                grid.CurrentCell=grid.Rows[target].Cells[0];
                grid.ClearSelection();
                if(!current && choices.Count>0) {
                    foreach(DataGridViewRow r in grid.Rows)r.Selected=choices.Contains(((Line)r.Tag).Tag);
                }
                if(grid.SelectedRows.Count==0)grid.Rows[target].Selected=true;
            }
        } finally {grid.ResumeLayout();filling=false;}
        Buttons();
    }
    void Redraw(Line x) {
        foreach(DataGridViewRow r in grid.Rows)if(r.Tag==x){DrawRow(r,x);break;}
    }
    async void StartTests(Line[] nodes) {
        if(Busy || nodes.Length==0)return;
        if(nodes.Length>50 && MessageBox.Show(this,"本次最多下载 "+nodes.Length+" MiB 的测试数据，继续吗？",
           "批量测速",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
        testing=true;work=new CancellationTokenSource();var token=work.Token;
        int done=0,success=0;double fastest=0;string best="";
        progress.Width=0;Buttons();Message("准备测速…");
        try {
            if(!await Task.Run(()=>Relay.Trusted())){Message("转发组件校验失败。",true);return;}
            foreach(Line x in nodes) {
                token.ThrowIfCancellationRequested();
                string old=x.Result;x.Result="测速中";Redraw(x);
                Message("测速 "+(done+1)+" / "+nodes.Length+"   ·   "+x.Name+"   ·   最多 1 MiB / 节点");
                Measurement measure;
                try {measure=await Task.Run(()=>Relay.Measure(x,token));token.ThrowIfCancellationRequested();}
                catch {x.Result=old;Redraw(x);throw;}
                x.Rate=measure.Rate;x.FirstByte=measure.FirstByte;x.Result=measure.Result;x.Measured=DateTime.UtcNow;
                if(x.Rate>0)success++;
                if(x.Rate>fastest){fastest=x.Rate;best=x.Name;}
                done++;progress.Width=BodyWidth*done/nodes.Length;Redraw(x);
            }
            string msg="测速完成   "+success+" / "+done+" 成功";
            if(success>0)msg+="    ·    "+(nodes.Length>1?"最快  ":"")+best+"   "+Rate(fastest);
            else msg+="    ·    请检查节点或稍后重试";
            Message(msg,success==0);
        } catch(OperationCanceledException) {if(!quit)Message("已停止测速，完成 "+done+" / "+nodes.Length+"，已保留测试结果。");}
          catch {if(!quit)Message("测速中断，请稍后重试。",true);}
        finally {
            if(!quit) {
                work.Dispose();work=null;testing=false;
                progress.Width=0;
                if(stopRequested)StopForwarding();
                else {if(sort>=0)Rebuild(false);Buttons();}
            }
        }
    }
}
