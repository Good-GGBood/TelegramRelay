using System;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

sealed partial class PanelWindow {
    readonly Panel ratesBox=new Panel{BackColor=Color.White,Visible=false};
    readonly Label[,] ratesCells=new Label[Relay.MaxLanes,3];
    readonly Font bodyRate=F(14),boldRate=F(14,true);
    int rateRows;
    void BuildHomeRates(){
        home.Controls.Add(ratesBox);
        ratesBox.BringToFront();
        for(int i=0;i<Relay.MaxLanes;i++){
            for(int col=0;col<3;col++){
                var cell=Caption(ratesBox,"",0,0,1,1,14,col==0?Ink:col==1?Good:Accent);
                cell.TextAlign=col==0?ContentAlignment.MiddleLeft:ContentAlignment.MiddleRight;
                ratesCells[i,col]=cell;
            }
        }
        Disposed+=(s,e)=>{bodyRate.Dispose();boldRate.Dispose();};
        hints.SetToolTip(address,"本机代理地址。关闭窗口后工具在系统托盘继续运行。");
    }
    void LayoutHomeRates(int count){
        if(rateRows==count)return;
        rateRows=count;
        home.SuspendLayout();ratesBox.SuspendLayout();
        try {
            bool show=count>0;
            details.Visible=status.Visible=trayHint.Visible=!show;
            if(!show){
                ratesBox.Visible=false;
                starButton.Top=17;
                modeHeading.Bounds=new Rectangle(45,17,267,23);
                badge.Bounds=new Rectangle(323,15,96,26);
                quick.Top=arrow.Top=51;
                address.Bounds=new Rectangle(25,128,393,25);
                subnote.Visible=true;
                apply.Top=stopButton.Top=settingsButton.Top=180;
                exitLink.Top=237;
                UpdateHeading();
                return;
            }
            starButton.Top=13;
            modeHeading.Bounds=new Rectangle(45,11,137,27);
            badge.Bounds=new Rectangle(184,11,96,27);
            quick.Top=arrow.Top=8;
            // Keep full-width names and rates, no scrolling, no nesting or font scaling.
            int total=count<Relay.MaxLanes?1:0;
            int rows=count+total;
            int height=count<=3?26:count==4?25:count>=7?20:21;
            int bottom=46+rows*height;
            int actionY=Math.Max(180,bottom+6);
            int footerY=Math.Max(237,actionY+43);
            subnote.Visible=count<=3;
            apply.Top=stopButton.Top=settingsButton.Top=actionY;
            address.Bounds=new Rectangle(25,footerY,270,27);
            exitLink.Top=footerY;
            ratesBox.Bounds=new Rectangle(25,46,394,rows*height);
            for(int i=0;i<Relay.MaxLanes;i++){
                bool summary=i==0 && total!=0;
                for(int col=0;col<3;col++){
                    var cell=ratesCells[i,col];
                    cell.Visible=i<rows;
                    cell.Bounds=new Rectangle(col==0?0:col==1?150:272,i*height,col==0?150:122,height);
                    cell.Font=summary?boldRate:bodyRate;
                    cell.BackColor=summary?Light:((i-total)%2==0?Color.White:Color.FromArgb(246,249,252));
                }
            }
            ratesBox.Visible=true;
        }finally{ratesBox.ResumeLayout();home.ResumeLayout();}
    }
    void RefreshHomeRates(){
        if(quit || !home.Visible)return;
        var data=live && !Busy && Relay.Pending==null && details.ForeColor!=Warn?Relay.Sample():null;
        LayoutHomeRates(data==null?0:data.Length);
        if(rateRows==0)return;
        int n=Relay.ReadyCount;
        string mode=Relay.Adaptive?"自动分流":Relay.Multi?"多节点分流":"单节点";
        modeHeading.Text=mode+"  ·  "+(Relay.Shortfall?n+"/"+Relay.Wanted:n.ToString())+" 路";
        string tip="实时下载 ↓  "+LiveRate(data.Sum(t=>t.Download))+"    上传 ↑  "+LiveRate(data.Sum(t=>t.Upload));
        if(hints.GetToolTip(modeHeading)!=tip)hints.SetToolTip(modeHeading,tip);
        int offset=rateRows<Relay.MaxLanes?1:0;
        for(int i=0;i<rateRows+offset;i++){
            var t=i<offset?null:data[i-offset];
            string name=t==null?"实时合计":t.Node.Name;
            string info=t==null?"↓ 下载速度     ↑ 上传速度":name+"   ·   "+(i==offset?"主节点":i-offset>=Relay.Wanted?"收尾中":"辅助节点")+"   ·   "+t.Connections+" 条连接";
            if(hints.GetToolTip(ratesCells[i,0])!=info)hints.SetToolTip(ratesCells[i,0],info);
            ratesCells[i,0].Text=name;
            ratesCells[i,1].Text="↓ "+LiveRate(t==null?data.Sum(r=>r.Download):t.Download);
            ratesCells[i,2].Text="↑ "+LiveRate(t==null?data.Sum(r=>r.Upload):t.Upload);
        }
    }
}
