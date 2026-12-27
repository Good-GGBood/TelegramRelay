using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using System.Collections.Generic;

sealed partial class PanelWindow {
    readonly Panel prefBox=new Panel();
    readonly Dictionary<string,int> draft=new Dictionary<string,int>();
    readonly Dictionary<string,Button[]> selectors=new Dictionary<string,Button[]>();
    Button resetPref,savePref;
    int pageIndex;
    void BuildRegions() {
        var p=pages[3];
        prefBox.Bounds=new Rectangle(0,0,BodyWidth,150);
        prefBox.AutoScroll=true;
        p.Controls.Add(prefBox);
        resetPref=Btn(p,"全部设为普通",0,157,170,()=>{
            foreach(var code in draft.Keys.ToArray()){draft[code]=0;Mark(code);}
            RegionHint();
        },false,32);
        savePref=Btn(p,"保存换点偏好",176,157,244,SaveRegions,true,32);
        hints.SetToolTip(savePref,"优先地区没有可用测速结果时，才从普通地区选择。禁用地区不会用于转发或测速。");
    }
    void RegionHint() {
        note.ForeColor=Muted;
        note.Text="先选优先地区中最快的节点；禁用地区不连接、不测速。";
        hints.SetToolTip(note,"地区按订阅节点名称和旗帜识别，非出口 IP 定位。保存后生效。");
    }
    void LoadRegions(){
        var groups=Relay.Nodes.GroupBy(x=>x.Region).ToArray();
        prefBox.SuspendLayout();
        try{
            while(prefBox.Controls.Count>0)prefBox.Controls[0].Dispose();
            draft.Clear();selectors.Clear();
            prefBox.AutoScrollPosition=Point.Empty;
            int row=0;int off=groups.Length>5?0:16;
            foreach(var group in groups) {
                string code=group.Key;
                draft[code]=Relay.Mode(code);
                var buttons=selectors[code]=new Button[3];
                int y=30*row++;
                string title=NodeRegion.Display(code);
                var label=Caption(prefBox,title+"  ·  "+group.Count(),2,y,141+off,28,14,Ink,true);
                hints.SetToolTip(label,title+"   "+code+"   /   "+group.Count()+" 个节点");
                for(int j=0;j<3;j++) {
                    int value=j;
                    var b=Btn(prefBox,new[]{"普通","优先","禁用"}[j],145+off+j*87,y+1,83,()=>{
                        if(Busy)return;
                        draft[code]=value;
                        Mark(code);
                        note.Text="点击保存后生效。禁用当前节点所在地区会停止旧转发。";
                        note.ForeColor=Muted;
                    },false,26);
                    b.AccessibleName=title+" · "+b.Text;
                    b.Font=F(13,true);
                    buttons[j]=b;
                }
                Mark(code);
            }
            prefBox.AutoScrollMinSize=new Size(0,row*30);
        }finally{prefBox.ResumeLayout();}
    }
    void Mark(string code) {
        int mode=draft[code];
        var options=selectors[code];
        for(int i=0;i<3;i++){
            var b=options[i];
            b.ForeColor=mode==i?Color.White:Muted;
            b.BackColor=mode!=i?Light:i==0?Muted:i==1?Good:Warn;
            b.Text=(mode==i?"✓  ":"")+new[]{"普通","优先","禁用"}[i];
        }
    }
    void SaveRegions(){
        if(Busy || draft.Count==0)return;
        if(draft.Values.All(v=>v==2)){Message("请至少保留一个允许使用的国家或地区。",true);return;}
        if(live && ((Relay.Active!=null && draft[Relay.Active.Region]==2) || Relay.Workers.Any(n=>draft[n.Region]==2)) &&
           MessageBox.Show(this,"在用节点属于禁用地区。保存后将立即停止转发，需要在主页重新启用。继续吗？",
               "保存换点偏好",MessageBoxButtons.OKCancel,MessageBoxIcon.Information,MessageBoxDefaultButton.Button2)!=DialogResult.OK)return;
        CancelHealth();
        var error=Relay.SavePreferences(draft);
        if(error!=null){Message(error,true);return;}
        int preferred=draft.Values.Count(v=>v==1),blocked=draft.Values.Count(v=>v==2);
        Render(Summary(),false);
        note.Text="偏好已保存   ·   优先 "+preferred+" 个地区   /   禁用 "+blocked+" 个地区";
        note.ForeColor=Good;
        if(Relay.Pending!=null)note.Text+="   ·   请回主页启用";
    }
}
