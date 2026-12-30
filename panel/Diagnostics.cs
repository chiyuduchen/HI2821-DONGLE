using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace BS21 {
internal sealed partial class Desk {
    readonly EventJournal journal=new EventJournal();
    InfoWindow details;
    JournalWindow logWindow;
    internal Peer RowAt(Point point){
        int x=(int)(point.X/scale), y=(int)(point.Y/scale)-258;
        if(x<26 || x>=W-26 || y<0 || y%74>=64 || y/74>=Capacity)return null;
        var rows=Rows;int pos=page*Capacity+y/74;
        return pos<rows.Count?rows[pos]:null;
    }
    void RowMenu(Point point){
        Peer p=RowAt(point);if(p==null)return;
        var menu=MenuFor(p);menu.Closed+=delegate{BeginInvoke((Action)menu.Dispose);};menu.Show(this,point);
    }
    internal ContextMenuStrip MenuFor(Peer p){
        var menu=new ContextMenuStrip{ShowImageMargin=false};
        menu.Items.Add("设备详情",null,delegate{OpenDetails(p);});
        if(p.CanManage){
            object session=data.Session;
            menu.Items.Add("管理输入权限",null,delegate{
                if(session==data.Session)Send(12,p,0);
                else {notice="USB 连接已变化，请重新选择设备";until=DateTime.Now.AddSeconds(4);Invalidate();}
            }).Enabled=!waiting;
        }
        menu.Items.Add("复制设备名称",null,delegate{UtilityWindow.CopyText(this,p.Name);});
        menu.Items.Add(p.Row[10]==63?"复制设备地址":"复制地址模式",null,delegate{UtilityWindow.CopyText(this,p.Address);});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("运行日志",null,delegate{OpenJournal();});
        return menu;
    }
    void OpenDetails(Peer p){
        if(details!=null && !details.IsDisposed)details.Close();
        details=new InfoWindow(scale,p,data);details.Show(this);
    }
    void OpenJournal(){
        if(logWindow==null || logWindow.IsDisposed){logWindow=new JournalWindow(scale,journal);logWindow.RefreshStats(data);logWindow.Show(this);}
        else {logWindow.WindowState=FormWindowState.Normal;logWindow.Activate();}
    }
}
internal class UtilityWindow : Form {
    protected static readonly Color Ink=Color.FromArgb(22,39,59),Teal=Color.FromArgb(0,117,104),Gray=Color.FromArgb(82,104,126),Paper=Color.FromArgb(243,246,250);
    readonly float scale;
    protected int U(int px){return (int)Math.Round(scale*px);}
    readonly Font normal,bold,heading;
    protected UtilityWindow(float scale,string title,int w,int h){
        this.scale=scale;Text=title;StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;
        AutoScaleMode=AutoScaleMode.None;MaximizeBox=MinimizeBox=ShowInTaskbar=ShowIcon=false;
        BackColor=Paper;ClientSize=new Size(U(w),U(h));KeyPreview=true;DoubleBuffered=true;
        normal=new Font("Microsoft YaHei UI",U(14),FontStyle.Regular,GraphicsUnit.Pixel);
        heading=new Font(normal.FontFamily,U(20),FontStyle.Bold,GraphicsUnit.Pixel);bold=new Font(normal,FontStyle.Bold);
        Font=normal;KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape)Close();};
    }
    protected T Place<T>(T c,int x,int y,int w,int h) where T:Control {
        c.SetBounds(U(x),U(y),U(w),U(h));Controls.Add(c);return c;
    }
    protected Label LabelAt(string text,int x,int y,int w,int h,int style){
        var label=new Label{Text=text,UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,
            Font=style==2?heading:style==1?bold:normal,ForeColor=style==2?Ink:style==1?Teal:Gray};
        return Place(label,x,y,w,h);
    }
    protected Button ButtonAt(string name,int x,int y,int w,bool strong,Action action){
        var b=new Button{Text=name,Font=bold,Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,UseVisualStyleBackColor=false,
            BackColor=strong?Teal:Color.FromArgb(226,234,242),ForeColor=strong?Color.White:Ink};
        b.FlatAppearance.BorderSize=0;b.Click+=delegate{action();};return Place(b,x,y,w,35);
    }
    internal static void CopyText(Form owner,string value){
        if(String.IsNullOrEmpty(value))return;
        try{Clipboard.SetText(value);}catch(System.Runtime.InteropServices.ExternalException){MessageBox.Show(owner,"剪贴板忙，请稍后重试。","复制");}
    }
    protected override void Dispose(bool disposing){base.Dispose(disposing);if(disposing){normal.Dispose();heading.Dispose();bold.Dispose();}}
#if TESTS
    internal void CapturePreview(string path){
        using(var bmp=new Bitmap(ClientSize.Width,ClientSize.Height))using(var g=Graphics.FromImage(bmp)){
            g.Clear(BackColor);foreach(Control c in Controls){
                if(!ClientRectangle.Contains(c.Bounds))throw new InvalidDataException(c.Name+" outside window");
                using(var cell=new Bitmap(c.Width,c.Height)){
                    c.CreateControl();c.DrawToBitmap(cell,new Rectangle(Point.Empty,c.Size));g.DrawImageUnscaled(cell,c.Location);
                }
            }bmp.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
#endif
}
internal sealed class InputDialog : UtilityWindow {
    readonly RadioButton[] choices=new RadioButton[4];
    internal int Choice {get{return choices[1].Checked?1:choices[2].Checked?2:3;}}
    internal InputDialog(float scale,Peer p):base(scale,"管理输入权限",514,372){
        LabelAt(p.Name,24,14,466,34,2);
        LabelAt("槽位 "+(p.Index+1)+"    ·    已订阅  "+Peer.Kind(p.Subscribed)+"    ·    当前  "+p.ActiveKind,24,50,466,28,1);
        int y=93;
        foreach(int n in new int[]{3,1,2}){
            var r=new RadioButton{Text=n==3?"自动全开    ·    启用所有已订阅的键鼠输入":"仅"+Peer.Kind(n),
                UseVisualStyleBackColor=false,BackColor=Color.White,ForeColor=Ink,Padding=new Padding(U(12),0,0,0),
                AutoSize=false,Enabled=(n&p.Subscribed)!=0,Checked=p.Role==n,Cursor=Cursors.Hand};
            choices[n]=Place(r,24,y,466,44);y+=49;
        }
        LabelAt("更改立即生效并保存到适配器，无需重新配对。",24,248,466,23,0);
        LabelAt("关闭正在使用的输入前，请准备备用鼠标或键盘。",24,272,466,24,0).ForeColor=Color.SaddleBrown;
        CancelButton=ButtonAt("取消",270,315,102,false,delegate{DialogResult=DialogResult.Cancel;});
        AcceptButton=ButtonAt("应用",384,315,106,true,delegate{DialogResult=DialogResult.OK;});
        foreach(var r in choices)if(r!=null)r.CheckedChanged+=delegate{((Button)AcceptButton).Enabled=choices[Choice].Enabled;};
        ((Button)AcceptButton).Enabled=choices[Choice].Enabled;
    }
}
internal sealed class InfoWindow : UtilityWindow {
    readonly string identity;
    readonly object session;
    readonly Label title,subtitle;
    readonly List<Label> names=new List<Label>(),values=new List<Label>();
    readonly StringBuilder report=new StringBuilder();
    int row;
    internal InfoWindow(float scale,Peer p,Snapshot s):base(scale,p==null?"适配器详情":"设备详情",570,539){
        session=s.Session;identity=p==null?null:p.Identity;
        title=LabelAt("",21,12,527,35,2);subtitle=LabelAt("",22,48,528,27,1);
        for(int i=0;i<15;i++){
            var label=LabelAt("",22,85+i*26,131,26,0);var field=LabelAt("",153,85+i*26,395,26,0);
            label.Padding=new Padding(U(8),0,0,0);field.ForeColor=Ink;
            names.Add(label);values.Add(field);
        }
        ButtonAt("复制详情",22,487,110,false,delegate{CopyText(this,report.ToString());});
        ButtonAt("关闭",458,487,90,true,Close);RefreshInfo(s);
    }
    void Item(string name,string value){
        report.AppendLine(name+"    "+value);if(row==names.Count)return;
        names[row].BackColor=values[row].BackColor=row%2==0?Color.White:Color.FromArgb(235,241,247);
        names[row].Text=name;values[row++].Text=value;
    }
    static string Hex(int n){return "0x"+n.ToString("X4");}
    static int Word(byte[] b,int at){return BitConverter.ToUInt16(b,at);}
    internal string Summary {get{return report.ToString();}}
    internal void RefreshInfo(Snapshot s){
        var peer=s.Known.Find(p=>p.Identity==identity)??s.Nearby.Find(p=>p.Identity==identity);
        if(identity!=null && (peer==null || s.Session!=session)){
            subtitle.Text="记录已变化，当前为最后一次快照。请关闭后重新选择";subtitle.ForeColor=Color.SaddleBrown;return;
        }
        row=0;report.Clear();subtitle.ForeColor=Teal;
        title.Text=peer==null?"BS21-N1100   /   512 KiB":peer.Name;
        subtitle.Text=peer==null?(s.Live?"USB 已连接    ·    固件 v"+s.Firmware:"等待连接"):peer.Nearby?"附近设备    ·    "+peer.Suggestion+"    ·    "+peer.Status:
            "槽位 "+(peer.Index+1)+"    ·    "+peer.Status+(peer.Conflict?"    ·    广播与 HID 类型不符":"");
        if(peer!=null && peer.Conflict)subtitle.ForeColor=Color.SaddleBrown;
        report.AppendLine(title.Text).AppendLine(subtitle.Text);
        if(peer==null)Adapter(s);else Device(peer,s);
        for(int i=row;i<names.Count;i++){names[i].Text=values[i].Text="";names[i].BackColor=values[i].BackColor=Paper;}
    }
    void Adapter(Snapshot s){
        Item("控制面板","v1.4.0    ·    USB HID");Item("VID / PID","1111 / 0009");Item("管理接口","FF21:01    ·    OUT 5 / IN 6    ·    64 字节");
        if(!s.Live){Item("连接提示",s.Message);return;}
        Item("已用槽位",s.Known.Count+" / 4    ·    在线 "+s.Known.FindAll(p=>p.Online).Count);
        Item("无线状态",s.Scanning?"手动扫描    ·    剩余 "+s.Seconds+" 秒":s.Radio?"等待已保存设备广播":"未扫描");
        Item("配置存储",s.Nv==0?"正常   NV 0":s.Nv==1?"读取失败或无法识别   NV 1":"写入失败   NV 2");
        Item("广播数",s.Ads.ToString("N0"));Item("USB 输入报告",s.Reports.ToString("N0"));Item("输入队列溢出",s.Overrun.ToString("N0"));
        if(s.Firmware>=12){Item("无线通知",s.Notifications.ToString("N0"));Item("USB 忙次数",s.Busy.ToString("N0"));Item("无效输入",s.Bad.ToString("N0"));Item("事件队列丢失",s.Lost.ToString("N0"));}
        Item("运行时间",(s.Ms/86400000)+" 天 "+TimeSpan.FromMilliseconds(s.Ms).ToString(@"hh\:mm\:ss"));
    }
    void Device(Peer p,Snapshot s){
        Item(p.Row[10]==63?"设备地址":"地址模式",p.Address+"    ·    类型 "+p.Row[11]);
        if(p.Nearby){
            Item("扫描批次",p.Row[8].ToString());Item("信号强度",p.Status);
            Item("外观标记",s.Firmware<12?"v11 未上报":p.Appearance==0?"未提供":"0x"+p.Appearance.ToString("X6"));
            Item("类型推测",p.Suggestion);Item("输入权限","未授权");
            Item("识别方式",s.Firmware==13?"配对后自动启用支持的键鼠输入":s.Firmware==12?"连接后读取 HID 报告描述符":"v11 需手动选择角色");return;
        }
        Item(s.Firmware==13?"输入权限":"已选输入",s.Firmware==13?p.Policy:p.Role==3?"未授权":Peer.Kind(p.Role));
        if(s.Firmware==13 && p.Online)Item("当前启用",p.ActiveKind);
        Item("HID 能力",p.Capabilities==0?(s.Firmware<12?"v11 未上报":"尚未读取"):Peer.Kind(p.Capabilities));
        Item("广播提示",s.Firmware<12?"v11 未上报":p.Hint==0?"暂无记录":Peer.Kind(p.Hint));
        Item("重连记录",p.Temporary?"临时，尚未保存":p.Paused?"已暂停":s.Nv==0?"自动重连":"当前有效，持久保存异常");
        if(s.Firmware==13 && p.Detail!=null)Item("本次连接报告","鼠标  "+p.MouseReports.ToString("N0")+"    ·    键盘  "+p.KeyboardReports.ToString("N0"));
        else Item("本次连接报告",p.Reports.ToString("N0"));
        uint err=BitConverter.ToUInt32(p.Row,56);Item("最近错误",err==0?"无":"0x"+err.ToString("X")+(err==0xe101?"   未找到可用输入报告":err==0xe102?"   服务或属性不完整":err==0xe100?"   超时":err==0xe104?"   部分输入订阅失败":""));
        byte[] d=p.Detail;if(d==null)return;
        Item("当前连接地址",BitConverter.ToString(d,20,6).Replace('-',':'));
        Item("连接 / 服务",Word(d,8)+"    ·    HID  "+Hex(Word(d,10))+" – "+Hex(Word(d,12)));
        Item("报告描述符",Hex(Word(d,14))+"    ·    "+Word(d,16)+" 字节");
        for(int j=0;j<d[18];j++){
            int a=26+j*8;string enabled=d[a+4]==0?"未订阅":Peer.Kind(d[a+4])+"  "+Word(d,a+5)+" bit";
            if(s.Firmware==13 && d[a+4]!=0)enabled+=(p.EnabledInputs&d[a+4])==0?" · 已禁用":" · 启用";
            Item("输入 "+(j+1),Hex(Word(d,a))+"   ID "+d[a+2]+"   "+(d[a+3]==0?"通知":"指示")+"    ·    "+enabled);
        }
        if(p.Pending)Item("等待确认",d[58]+" 秒后放弃本次授权");
    }
}
internal sealed class JournalWindow : UtilityWindow {
    readonly EventJournal journal;
    readonly Label stats,count;
    readonly TextBox filter,view;
    readonly Button freeze;
    bool paused;
    internal JournalWindow(float scale,EventJournal source):base(scale,"运行日志",766,495){
        journal=source;LabelAt("运行日志",20,12,175,38,2);stats=LabelAt("",185,17,556,30,1);
        LabelAt("筛选",20,62,47,29,0);filter=Place(new TextBox{BorderStyle=BorderStyle.FixedSingle,AccessibleName="按名称、操作或状态筛选"},69,64,330,28);
        count=LabelAt("",410,60,208,32,0);freeze=ButtonAt("暂停显示",629,58,115,false,Toggle);
        view=Place(new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false,BackColor=Color.White,ForeColor=Ink,BorderStyle=BorderStyle.FixedSingle,AccessibleName="日志内容"},22,106,722,313);
        ButtonAt("清空",22,439,72,false,delegate{journal.Clear();Render();});
        LabelAt("仅保留本次会话的最近 500 条",107,438,283,36,0);
        ButtonAt("复制所示",511,439,111,false,delegate{CopyText(this,view.Text);});ButtonAt("导出所示",632,439,112,true,Export);
        filter.TextChanged+=delegate{Render();};journal.Changed+=OnEntry;Render();
    }
    void OnEntry(){if(!paused)Render();}
    internal void RefreshStats(Snapshot s){stats.Text=s.Live?"v"+s.Firmware+"    ·    在线 "+s.Known.FindAll(p=>p.Online).Count+"    ·    USB 输入 "+s.Reports.ToString("N0")+"    ·    队列溢出 "+s.Overrun:"USB 未连接";}
    void Toggle(){paused=!paused;freeze.Text=paused?"继续显示":"暂停显示";if(!paused)Render();}
    void Render(){
        string key=filter.Text.Trim();var lines=Array.FindAll(journal.Lines(),s=>s.IndexOf(key,StringComparison.OrdinalIgnoreCase)>=0);
        view.Lines=lines;view.SelectionStart=view.TextLength;view.ScrollToCaret();count.Text="显示 "+lines.Length+" / "+journal.Count+" 条";
    }
    void Export(){
        string output=view.Text;
        using(var picker=new SaveFileDialog{FileName="BS21-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".txt",Filter="文本日志 (*.txt)|*.txt",RestoreDirectory=true}){
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            try{File.WriteAllText(picker.FileName,output,Encoding.UTF8);}catch(Exception ex){MessageBox.Show(this,ex.Message,"导出失败");}
        }
    }
    protected override void Dispose(bool disposing){if(disposing && journal!=null)journal.Changed-=OnEntry;base.Dispose(disposing);}
}
}
