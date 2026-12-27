using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;

sealed partial class PanelWindow {
    Label modeHeading,modeSummary,laneHeader;
    readonly Label[] laneTitle=new Label[Relay.MaxLanes],laneLoad=new Label[Relay.MaxLanes],
        laneDown=new Label[Relay.MaxLanes],laneUp=new Label[Relay.MaxLanes];
    readonly ComboBox lanePicker=new ComboBox();
    readonly Panel laneList=new Panel();
    Button applyCount,optimize;
    int syncedMode=-1,shownRows=-1;
    readonly Font largeName=F(22,true),groupName=F(17,true);
    CancellationTokenSource health;
    DateTime healthAt;
    void UpdateHeading(){
        bool staged=Relay.Pending!=null;
        var nodes=staged?Relay.Planned():Relay.Workers;
        var main=Relay.DisplayLine;
        int n=staged?nodes.Length:Relay.ReadyCount;
        string mode=!Relay.Multi?"本地代理":Relay.Adaptive?"自动分流":"多节点分流";
        if(Relay.Multi)mode+=staged?"   待启用 "+n+" 路":live?"   "+n+(Relay.Shortfall?" / "+Relay.Wanted:"")+" 路":"";
        modeHeading.Text="TELEGRAM   /   "+mode;
        status.Font=n<=1?largeName:groupName;
        status.Text=Relay.Offline?"正在恢复连接…":main==null?"未连接":main.Name+
            (n<2?"":n==2 && nodes.Length>1?"  +  "+nodes[1].Name:"  +  另 "+(n-1)+" 个节点");
        hints.SetToolTip(status,nodes.Length>0?String.Join("\n",nodes.Select(l=>l.Name)):status.Text);
    }
    void BuildAcceleration(){
        Disposed+=(s,e)=>{largeName.Dispose();groupName.Dispose();};
        var p=pages[4];
        lanePicker.DropDownStyle=ComboBoxStyle.DropDownList;
        lanePicker.Font=F(15,true);lanePicker.ForeColor=Ink;
        lanePicker.Bounds=new Rectangle(0,4,174,30);
        lanePicker.AccessibleName="同时使用的节点数量";
        lanePicker.Items.Add("自动  ·  "+Relay.AutoMin+"–"+Relay.AutoMax+" 个节点");
        lanePicker.Items.Add("单节点");
        for(int i=2;i<=Relay.MaxLanes;i++)lanePicker.Items.Add(i+" 个节点");
        lanePicker.MaxDropDownItems=Relay.MaxLanes+1;
        lanePicker.SelectionChangeCommitted+=(s,e)=>BeginInvoke((Action)(()=>ChangeMode(false)));
        p.Controls.Add(lanePicker);
        applyCount=Btn(p,"启用代理",181,1,100,()=>{
            if(Busy || quit)return;
            if(Relay.Pending!=null){ShowSettings(false);OpenTelegram();}
            else if(Relay.Shortfall || !Relay.Running)Connect(null,null,false,Relay.ModeCount,false);
        },true,31);
        optimize=Btn(p,"重新测速优选",288,1,132,()=>ChangeMode(true),false,31);
        hints.SetToolTip(lanePicker,"选好即自动分配。运行时会短暂重连；已暂停时仅更新候选线路。");
        hints.SetToolTip(optimize,"重新测试最多 24 个允许使用的节点。每个样本最多 1 MiB；暂停时不会启动代理。");
        laneHeader=Caption(p,"当前线路",2,36,149,21,12,Muted,true);
        Caption(p,"连接",151,36,43,21,12,Muted,true).TextAlign=ContentAlignment.MiddleCenter;
        Caption(p,"↓ 下载",195,36,102,21,12,Muted,true).TextAlign=ContentAlignment.MiddleRight;
        Caption(p,"↑ 上传",298,36,101,21,12,Muted,true).TextAlign=ContentAlignment.MiddleRight;
        Divider(p,0,57,BodyWidth);
        laneList.Bounds=new Rectangle(0,58,BodyWidth,105);
        laneList.AutoScroll=true;
        p.Controls.Add(laneList);
        for(int i=0;i<Relay.MaxLanes;i++){
            int y=i*21;
            laneTitle[i]=Caption(laneList,"",2,y,149,21,13,Ink,i==0);
            laneLoad[i]=Caption(laneList,"",151,y,43,21,13,Muted);
            laneDown[i]=Caption(laneList,"",195,y,102,21,13,Good,true);
            laneUp[i]=Caption(laneList,"",298,y,101,21,13,Accent);
            laneLoad[i].TextAlign=ContentAlignment.MiddleCenter;
            laneDown[i].TextAlign=laneUp[i].TextAlign=ContentAlignment.MiddleRight;
        }
        Divider(p,0,163,BodyWidth);
        modeSummary=Caption(p,"",2,164,416,26,13,Ink,true);
    }
    void ChangeMode(bool retest) {
        int n=lanePicker.SelectedIndex;
        if(Busy || quit || n<0 || (n==Relay.ModeCount && !retest))return;
        Connect(null,null,false,n,retest);
    }
    static string LiveRate(double rate){return rate<1024?Math.Round(rate)+" B/s":Rate(rate);}
    void AccelerationHint(){
        if(Busy)return;
        int n=lanePicker.SelectedIndex;
        note.ForeColor=Muted;
        if(Relay.Pending!=null){
            note.Text=Relay.Planned().Length<Relay.Wanted?"可选节点不足，启用后将自动补位。":"转发已停止。点击上方“启用代理”验证并连接。";
            note.ForeColor=Warn;
        }else if(Relay.Shortfall){note.Text=Summary();note.ForeColor=Warn;}
        else note.Text=n==0?"自动先分配两路，负载增加时尝试扩展到五路。":
            n==1?"选择数量后自动分配，切换时可能会短暂重连。":
            "按新连接分流，空闲节点显示 0。故障时自动补位。";
        hints.SetToolTip(note,note.Text);
    }
    void RefreshAcceleration(){
        if(applyCount==null)return;
        int mode=Relay.ModeCount;
        if(syncedMode!=mode && !Busy){syncedMode=mode;lanePicker.SelectedIndex=mode;}
        lanePicker.Enabled=!Busy && Relay.Count>0;
        bool staged=Relay.Pending!=null;
        laneHeader.Text=staged?"待启用线路":"当前线路";
        applyCount.Enabled=lanePicker.Enabled && (staged || Relay.Shortfall || !live);
        applyCount.Text=Busy?"处理中…":staged?"启用代理":!live?"重新连接":Relay.Shortfall?"重试分配":"已分配";
        optimize.Enabled=lanePicker.Enabled && mode!=1;
        var plan=staged?Relay.Planned():new Line[0];
        var data=Relay.Sample();
        int rows=Math.Max(1,staged?plan.Length:data.Length);
        if(rows!=shownRows){
            laneList.SuspendLayout();
            laneList.AutoScrollPosition=Point.Empty;
            for(int i=0;i<Relay.MaxLanes;i++){
                laneTitle[i].Visible=laneLoad[i].Visible=laneDown[i].Visible=laneUp[i].Visible=i<rows;
            }
            laneList.AutoScrollMinSize=new Size(0,rows*21);
            shownRows=rows;laneList.ResumeLayout();
        }
        for(int i=0;i<rows;i++){
            var row=!staged && data.Length>i?data[i]:null;
            var node=i<plan.Length?plan[i]:row==null?Relay.DisplayLine:row.Node;
            string title=Relay.Offline?"等待可用节点":node==null?"—":(i==0?"主 · ":i>=Relay.Wanted?"收尾 · ":"辅 "+i+" · ")+node.Name;
            if(laneTitle[i].Text!=title){laneTitle[i].Text=title;hints.SetToolTip(laneTitle[i],title);}
            laneLoad[i].Text=staged?"待验":row==null?"—":row.Connections.ToString();
            laneDown[i].Text=row==null?"—":LiveRate(row.Download);
            laneUp[i].Text=row==null?"—":LiveRate(row.Upload);
        }
        modeSummary.Text=staged?"已分配 "+plan.Length+" / "+Relay.Wanted+" 个候选节点   ·   尚未启用":
            data.Length==0?"正在等待可用节点…":
            (Relay.Adaptive?"自动 ":"")+Relay.ReadyCount+(Relay.Shortfall?" / "+Relay.Wanted:"")+" 路合计   ↓ "+LiveRate(data.Sum(x=>x.Download))+
            "    ↑ "+LiveRate(data.Sum(x=>x.Upload))+"   ·   "+data.Sum(x=>x.Connections)+" 条连接";
    }
    void CancelHealth(){if(health!=null)health.Cancel();}
    async void AccelerationTick(){
        if(quit)return;
        if(pageIndex==4 && settings.Visible)RefreshAcceleration();
        if(!live || (!Relay.Multi && !Relay.WorkerExited && !Relay.Offline) || Busy || health!=null)return;
        if(DateTime.UtcNow<healthAt && !Relay.WorkerExited)return;
        health=new CancellationTokenSource();
        var token=health.Token;
        bool changed=false;
        try{changed=await Task.Run(()=>Relay.Maintain(token));}
        catch(OperationCanceledException){}
        catch{}
        finally{
            health.Dispose();health=null;
            healthAt=DateTime.UtcNow.AddSeconds(10);
        }
        if(quit || IsDisposed || Busy || !live)return;
        if(changed || token.IsCancellationRequested){
            UpdateHeading();
            if(changed)Message(Summary(),Relay.Offline);
            foreach(DataGridViewRow row in grid.Rows)DrawRow(row,(Line)row.Tag);
            Buttons();
            if(pageIndex==4)AccelerationHint();
        }
    }
}
