using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;
using System.Runtime.InteropServices;
namespace BS21 {
internal sealed class ReleaseDialog : Form {
    readonly float scale;
    readonly Font normal,heading,bold;
    int Px(int n){return (int)Math.Round(n*scale);}
    readonly Color ink=Color.FromArgb(22,39,59);
    void Line(string text,int top,int height,Font font,Color color){
        var label=new Label{Text=text,UseMnemonic=false,AutoEllipsis=true,Font=font,ForeColor=color,TextAlign=ContentAlignment.MiddleLeft};
        label.SetBounds(Px(24),Px(top),Px(460),Px(height));Controls.Add(label);
    }
    Button Choice(string text,int x,int width,DialogResult result,int tab){
        var b=new Button{Text=text,Font=bold,FlatStyle=FlatStyle.Flat,DialogResult=result,TabIndex=tab,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderSize=0;b.UseVisualStyleBackColor=false;
        b.BackColor=result==DialogResult.Yes?Color.FromArgb(0,117,104):Color.FromArgb(233,239,245);
        b.ForeColor=result==DialogResult.Yes?Color.White:ink;
        b.SetBounds(Px(x),Px(206),Px(width),Px(38));Controls.Add(b);return b;
    }
    public ReleaseDialog(Peer peer,float dpiScale){
        scale=dpiScale;Text="取消配对";StartPosition=FormStartPosition.CenterParent;
        AutoScaleMode=AutoScaleMode.None;ClientSize=new Size(Px(508),Px(267));BackColor=Color.White;
        FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=MinimizeBox=ShowInTaskbar=ShowIcon=false;
        normal=new Font("Microsoft YaHei UI",Px(14),FontStyle.Regular,GraphicsUnit.Pixel);
        bold=new Font(normal,FontStyle.Bold);heading=new Font(normal.FontFamily,Px(19),FontStyle.Bold,GraphicsUnit.Pixel);
        Line("确认释放槽位 "+(peer.Index+1)+"？",16,32,heading,ink);
        Line(peer.Name,52,24,bold,ink);
        Line(peer.ActiveKind+"    ·    "+peer.Address+"    ·    "+peer.Status,76,23,normal,Color.FromArgb(91,111,131));
        Line(peer.Online?"设备将立即断开。请先准备其他鼠标或独立键盘。":"此设备将不再自动重连。请先准备其他输入设备。",107,25,bold,Color.FromArgb(158,55,37));
        Line("适配器会删除自动重连记录，保留双方的星闪配对密钥。",134,24,normal,ink);
        Line("选“释放并扫描”后，请在 30 秒内让设备进入配对模式。",159,24,normal,ink);
        Choice("释放并扫描",126,136,DialogResult.Yes,0);
        Choice("仅释放",272,108,DialogResult.No,1);
        Button cancel=Choice("取消",390,94,DialogResult.Cancel,2);
        CancelButton=cancel;ActiveControl=cancel;
    }
    protected override void Dispose(bool disposing){
        base.Dispose(disposing);
        if(disposing){normal.Dispose();heading.Dispose();bold.Dispose();}
    }
}
internal sealed partial class Desk : Form {
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    static readonly Color Ink=Color.FromArgb(22,39,59),Gray=Color.FromArgb(91,111,131),Paper=Color.FromArgb(243,246,250),Line=Color.FromArgb(221,229,238),Teal=Color.FromArgb(0,117,104),Mint=Color.FromArgb(195,250,227),Pale=Color.FromArgb(225,246,240);
    readonly List<Button> actions=new List<Button>();
    readonly AutoResetEvent kick=new AutoResetEvent(false);
    readonly bool preview;
    volatile bool exit;
    Snapshot data=new Snapshot {Message="正在检查 USB 接口…"};
    Request next;
    bool waiting;
    int page;
    string notice="";
    DateTime until;
    float scale;
    sealed class Request {public int Op,Role;public Peer Peer;public bool ScanAfter;public object Session;}
    public Desk(bool sample) {
        preview=sample;Text="星闪设备管理  ·  BS21  v1.4.0";StartPosition=FormStartPosition.CenterScreen;
        BackColor=Paper;DoubleBuffered=true;AutoScaleMode=AutoScaleMode.None;KeyPreview=true;
        using(var g=CreateGraphics()) scale=sample?1:Math.Max(1,g.DpiX/96);
        ClientSize=new Size(P(900),P(640));MinimumSize=new Size(P(832),P(551));
        using(var bmp=new Bitmap(48,48)) {
            using(var g=Graphics.FromImage(bmp)){g.SmoothingMode=SmoothingMode.AntiAlias;Box(g,Teal,0,0,48,48,12);Glyph(g,0,24,24,Color.White);}
            var h=bmp.GetHicon();Icon=(Icon)Icon.FromHandle(h).Clone();DestroyIcon(h);
        }
        Resize+=delegate{if(WindowState!=FormWindowState.Minimized)LayoutButtons();};
        Shown+=delegate{if(!preview){var t=new Thread(Work);t.IsBackground=true;t.Start();}};
        FormClosed+=delegate{exit=true;kick.Set();};
        KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.F5)kick.Set();
            if(e.Control && e.KeyCode==Keys.L){OpenJournal();e.SuppressKeyPress=true;}
            if(e.Control && e.KeyCode==Keys.D){var b=ActiveControl as Button;if(b!=null && b.Tag is Peer)OpenDetails((Peer)b.Tag);e.SuppressKeyPress=true;}};
        MouseUp+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Right)RowMenu(e.Location);};
        MouseDoubleClick+=delegate(object sender,MouseEventArgs e){var p=RowAt(e.Location);if(p!=null && e.Button==MouseButtons.Left)OpenDetails(p);};
        MouseWheel+=delegate(object sender,MouseEventArgs e){MovePage(e.Delta<0?1:-1);};
    }
    int P(int x){return (int)Math.Round(scale*x);}
    int W {get{return (int)(ClientSize.Width/scale);}}
    int H {get{return (int)(ClientSize.Height/scale);}}
    int Capacity {get{return Math.Max(2,(H-338)/74);}}
    List<Peer> Rows {get{var list=new List<Peer>();if(data.Scanning)list.AddRange(data.Nearby);list.AddRange(data.Known);return list;}}
    void MovePage(int by){int v=Math.Max(0,Math.Min((Rows.Count-1)/Capacity,page+by));if(page!=v){page=v;LayoutButtons();}}
    internal void Present(Snapshot s,string text){
        if(data.Scanning!=s.Scanning)page=0;
        var pending=s.Known.Find(p=>p.Pending);
        if(pending!=null && !data.Known.Exists(p=>p.Pending && p.Identity==pending.Identity))page=s.Known.IndexOf(pending)/Capacity;
        data=s;journal.Observe(s);
        if(text!=null)journal.Add("结果",text);
        if(details!=null && !details.IsDisposed)details.RefreshInfo(data);
        if(logWindow!=null && !logWindow.IsDisposed)logWindow.RefreshStats(data);
        if(text!=null){waiting=false;notice=text;until=DateTime.Now.AddSeconds(5);}
        page=Math.Min(page,Math.Max(0,(Rows.Count-1)/Capacity));LayoutButtons();
    }
    void Work(){
        HidPort port=null;Wire client=null;
        try {
            while(!exit){
                Snapshot s=null;string status=null;Request req=Interlocked.Exchange(ref next,null);
                try {
                    if(port==null){
                        string reason;port=HidPort.Open(out reason);
                        if(port==null) s=new Snapshot{Message=reason};else client=new Wire(port.Exchange);
                    }
                    if(port!=null){
                        if(req!=null){
                            if(req.Session!=client.Session)status="USB 连接已变化，请重新选择设备";
                            else if(req.Op==9)status=client.ReleaseSlot(req.Peer,req.ScanAfter,()=>exit);
                            else {var response=client.Send(req.Op,req.Peer==null?0:req.Peer.Index,req.Peer,req.Role);status=Wire.Response(req.Op,response[7]);
                                if(req.Op==10 && response[7]==0)status=req.Role==0?"已放弃本次授权":"已选择仅允许"+Peer.Kind(req.Role)+"输入";
                                if(response[7]!=0)status+="  ·  rc="+response[7];}
                        }
                        s=client.Read();
                        if(req!=null && req.Op==12 && status==Wire.Response(12,0)){
                            var verified=s.Known.Find(p=>p.Identity==req.Peer.Identity && p.Online && p.Role==req.Role);
                            status=verified==null?"设备状态已变化，请刷新后核对输入权限":
                                "已设为"+verified.Policy+"，当前启用"+verified.ActiveKind+(s.Nv==0?"":"。保存失败，重启后可能恢复");
                        }
                    } else if(req!=null)status="适配器已断开，请重新操作";
                } catch(Exception ex){
                    if(port!=null){try{port.Dispose();}catch{}port=null;client=null;}
                    s=new Snapshot{Message=ex.Message};status=req==null?null:"请重新检查设备状态，命令不会自动重发";
                }
                if(exit)break;
                try{BeginInvoke((Action)(()=>Present(s,status)));}catch(InvalidOperationException){break;}
                kick.WaitOne(s.Live?(s.Scanning?500:1050):1800);
            }
        } finally {if(port!=null)port.Dispose();}
    }
    void Send(int op,Peer peer,int role){
        if(waiting||!data.Live||preview)return;
        object session=data.Session;
        bool scanAfter=false;
        if(op==7 && peer.Online && MessageBox.Show(this,"断开 "+peer.Name+" 并暂停重连？请先确认还有其他可用的输入设备。重新上电可恢复自动连接。","暂停连接",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        if(op==9){
            using(var dialog=new ReleaseDialog(peer,scale)){
                var choice=dialog.ShowDialog(this);
                if(choice!=DialogResult.Yes && choice!=DialogResult.No)return;
                scanAfter=choice==DialogResult.Yes;
            }
        }
        if(op==12){
            if(!peer.CanManage || !data.Known.Exists(p=>p.CanManage && p.SameSlot(peer) && p.Row[8]==peer.Row[8])){notice="请重新选择设备";until=DateTime.Now.AddSeconds(3);Invalidate();return;}
            using(var dialog=new InputDialog(scale,peer)){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                role=dialog.Choice;
            }
        }
        if(op==6){
            string message=data.Firmware==13?"配对后将自动启用这台设备支持的鼠标和键盘输入。\n请确认设备可信，配对可能替换原来的接收器。":role==3?"将连接并读取 HID 报告描述符。仅支持鼠标时允许鼠标输入。\n键盘、复合设备及类型冲突需要再次确认。\n请核对设备和地址，配对可能替换原来的接收器。":"允许这台设备以"+(role==1?"鼠标":"键盘")+"身份连接并向 Windows 发送"+(role==1?"鼠标输入":"按键")+"？\n请核对设备和地址。配对可能替换原来的接收器。";
            if(MessageBox.Show(this,peer.Name+"\n"+peer.Address+"\n\n"+message,"确认设备",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        }
        if(op==10 && role!=0){
            string summary=(peer.Conflict?"广播标记与实际能力不符。\n":"")+"HID 检测到"+Peer.Kind(peer.Capabilities)+"。\n仅允许这台设备发送"+(role==2?"键盘按键？请确认设备可信。":"鼠标输入？");
            if(MessageBox.Show(this,peer.Name+"\n"+peer.Address+"\n\n"+summary,"确认输入权限",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
        }
        if(!data.Live || session!=data.Session){notice="USB 连接已变化，请重新选择设备";until=DateTime.Now.AddSeconds(6);Invalidate();return;}
        string[] labels={"","","","","开始扫描","停止扫描","配对","断开并暂停","重新连接","释放槽位","输入授权","","管理输入权限"};
        journal.Add("请求",labels[op]+(peer==null?"":"  ·  "+peer.Name)+(op==10 || op==12?"  ·  "+(role==0?"放弃":role==3?"自动全开":"仅"+Peer.Kind(role)):""));
        waiting=true;Interlocked.Exchange(ref next,new Request{Op=op,Peer=peer,Role=role,Session=session,ScanAfter=scanAfter});kick.Set();LayoutButtons();
    }
    void LayoutButtons(){
        if(scale==0 || W<300)return;
        int index=0;var rows=Rows;SuspendLayout();
        Add(ref index,!data.Live?"重新检测 USB":waiting?"正在处理…":data.Scanning?"停止扫描":"扫描新设备",W-177,99,143,44,2,!waiting && !data.Known.Exists(p=>p.Pending),delegate{
            if(!data.Live){notice="正在重新检测 USB 接口…";until=DateTime.Now.AddSeconds(2);kick.Set();Invalidate();return;}
            Send(data.Scanning?5:4,null,0);
        });
        Add(ref index,"适配器详情",W-245,20,108,36,0,true,delegate{OpenDetails(null);});
        Add(ref index,"运行日志",W-127,20,101,36,1,true,OpenJournal);
        if(rows.Count>Capacity){
            Add(ref index,"上一页",W-184,218,70,28,0,page>0,delegate{MovePage(-1);});
            Add(ref index,"下一页",W-106,218,70,28,0,(page+1)*Capacity<rows.Count,delegate{MovePage(1);});
        }
        for(int j=0;j<Capacity && page*Capacity+j<rows.Count;j++) {
            Peer item=rows[page*Capacity+j];int y=274+j*74;
            int first=index;
            if(item.Nearby){
                if(data.Firmware>=12)Add(ref index,"配对",W-220,y,102,32,1,!waiting,delegate{Send(6,item,3);});
                else {
                    Add(ref index,"配为鼠标",W-307,y,93,32,1,!waiting,delegate{Send(6,item,1);});
                    Add(ref index,"配为键盘",W-207,y,89,32,0,!waiting,delegate{Send(6,item,2);});
                }
            }else if(item.Pending){
                if((item.Capabilities&1)!=0)Add(ref index,"仅鼠标",W-316,y,74,32,1,!waiting,delegate{Send(10,item,1);});
                if((item.Capabilities&2)!=0)Add(ref index,"仅键盘",W-236,y,74,32,item.Capabilities==2?1:0,!waiting,delegate{Send(10,item,2);});
                Add(ref index,"放弃",W-156,y,54,32,3,!waiting,delegate{Send(10,item,0);});
            }else if(item.Online || item.Idle){
                bool resume=item.Paused||item.Row[50]==12;
                Add(ref index,item.Online?"断开并暂停":(resume?"重新连接":"暂停重连"),W-316,y,103,32,resume?1:0,!waiting,delegate{Send(resume?8:7,item,0);});
                Add(ref index,"取消配对",W-206,y,92,32,3,!waiting,delegate{Send(9,item,0);});
            }
            Add(ref index,"详情",W-96,y,56,32,0,true,delegate{OpenDetails(item);});
            for(int k=first;k<index;k++)actions[k].Tag=item;
        }
        for(int i=index;i<actions.Count;i++){actions[i].Visible=false;actions[i].Tag=null;actions[i].Text="";}
        ResumeLayout(false);Invalidate();
    }
    sealed class ActionButton:Button {
        public Action Command;
        public ActionButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Cursor=Cursors.Hand;UseVisualStyleBackColor=false;}
        protected override void OnClick(EventArgs e){if(Command!=null)Command();}
        protected override void Dispose(bool disposing){if(disposing && Font!=null)Font.Dispose();base.Dispose(disposing);}
    }
    void Add(ref int i,string text,int x,int y,int w,int h,int style,bool enabled,Action click){
        if(i==actions.Count){var button=new ActionButton();button.Font=new Font("Microsoft YaHei UI",P(13),FontStyle.Bold,GraphicsUnit.Pixel);button.MouseUp+=delegate(object sender,MouseEventArgs e){if(e.Button==MouseButtons.Right && button.Tag is Peer)RowMenu(PointToClient(button.PointToScreen(e.Location)));};Controls.Add(button);actions.Add(button);}
        var b=(ActionButton)actions[i++];b.Command=click;b.Tag=null;b.SetBounds(P(x),P(y),P(w),P(h));b.Text=text;
        b.TabIndex=i-1;
        b.BackColor=style==3?Color.FromArgb(255,239,235):style==2?Mint:style==1?Teal:Color.FromArgb(233,239,245);
        b.ForeColor=style==3?Color.FromArgb(158,55,37):style==2?Color.FromArgb(12,68,61):style==1?Color.White:Ink;
        b.Enabled=enabled;b.Visible=true;
    }
    static void Box(Graphics g,Color c,int x,int y,int w,int h,int r){
        using(var p=new GraphicsPath())using(var b=new SolidBrush(c)){
            int k=r*2;p.AddArc(x,y,k,k,180,90);p.AddArc(x+w-k,y,k,k,270,90);p.AddArc(x+w-k,y+h-k,k,k,0,90);p.AddArc(x,y+h-k,k,k,90,90);p.CloseFigure();g.FillPath(b,p);
        }
    }
    static void Glyph(Graphics g,int code,int x,int y,Color color){
        using(var pen=new Pen(color,2)){pen.StartCap=pen.EndCap=LineCap.Round;
            if(code==0){for(int k=0;k<3;k++){int d=8+k*6;g.DrawArc(pen,x-d,y-d,d*2,d*2,226,88);}using(var b=new SolidBrush(color))g.FillEllipse(b,x-3,y+1,6,6);}
            else if(code==1){g.DrawArc(pen,x-8,y-12,16,16,180,180);g.DrawArc(pen,x-8,y-4,16,16,0,180);g.DrawLine(pen,x-8,y-4,x-8,y+4);g.DrawLine(pen,x+8,y-4,x+8,y+4);g.DrawLine(pen,x,y-7,x,y-3);}
            else if(code==2){g.DrawRectangle(pen,x-13,y-8,26,16);for(int i=-9;i<=9;i+=6)for(int k=-4;k<=0;k+=4)g.DrawLine(pen,x+i-1,y+k,x+i+1,y+k);g.DrawLine(pen,x-5,y+4,x+5,y+4);}
            else if(code==4){
                g.DrawRectangle(pen,x-14,y-7,17,14);g.DrawLine(pen,x-10,y+3,x-1,y+3);
                for(int i=0;i<3;i++)g.DrawLine(pen,x-10+i*4,y-3,x-10+i*4,y-2);
                g.DrawEllipse(pen,x+6,y-9,9,18);g.DrawLine(pen,x+10,y-8,x+10,y-4);
            }
            else {g.DrawEllipse(pen,x-10,y-10,16,16);g.DrawLine(pen,x+4,y+4,x+12,y+12);}
        }
    }
    static void LabelText(Graphics g,string t,int x,int y,int w,int h,int size,Color c,bool bold){
        using(var f=new Font("Microsoft YaHei UI",size,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel))
        using(var b=new SolidBrush(c))using(var sf=new StringFormat()){sf.LineAlignment=StringAlignment.Center;sf.Trimming=StringTrimming.EllipsisCharacter;sf.FormatFlags=StringFormatFlags.NoWrap;g.DrawString(t??"",f,b,new RectangleF(x,y,w,h),sf);}
    }
#if TESTS
    public void CaptureView(string path) {
        using(var bmp=new Bitmap(W,H))using(var g=Graphics.FromImage(bmp)){
            g.Clear(Paper);OnPaint(new PaintEventArgs(g,ClientRectangle));
            foreach(var b in actions){
                if(b.Text.Length==0)continue;
                using(var item=new Bitmap(b.Width,b.Height)){
                    b.CreateControl();b.DrawToBitmap(item,new Rectangle(Point.Empty,b.Size));g.DrawImageUnscaled(item,b.Location);
                }
            }
            bmp.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
#endif
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);var g=e.Graphics;g.SmoothingMode=SmoothingMode.AntiAlias;g.ScaleTransform(scale,scale);
        int w=W,h=H,online=data.Known.FindAll(p=>p.Online).Count;
        Box(g,Teal,28,19,38,38,11);Glyph(g,0,47,43,Color.White);
        LabelText(g,"星闪设备管理",77,16,260,42,23,Ink,true);
        LabelText(g,"USB HID",240,21,98,33,12,Gray,true);
        Box(g,Ink,26,74,w-52,125,16);
        Color muted=Color.FromArgb(178,199,218);
        LabelText(g,"BS21-N1100",46,90,184,38,24,Color.White,true);
        Box(g,data.Live?Mint:Color.FromArgb(70,89,110),218,96,91,26,12);
        LabelText(g,data.Live?"USB 已连接":"等待连接",228,96,86,26,12,data.Live?Teal:Color.White,true);
        LabelText(g,data.Live?"固件 v"+data.Firmware+"    ·    在线 "+online+"    ·    槽位 "+data.Known.Count+" / 4    ·    USB 输入  "+data.Reports.ToString("N0"):data.Message,47,130,w-242,30,14,Color.White,false);
        string hint=data.Scanning?"正在查找附近的星闪设备，剩余 "+data.Seconds+" 秒":data.Radio?"正在等待已保存的设备广播":"已连接设备可在控制面板关闭后继续使用";
        if(data.Known.Exists(p=>p.Pending))hint="请选择允许的输入类型。确认前不会转发这台设备的输入";
        LabelText(g,data.Live?hint:"仅使用 USB 管理接口，不占用调试串口",47,159,w-112,25,13,muted,false);
        var rows=Rows;string title=data.Scanning?"附近设备与连接列表":"我的设备";
        LabelText(g,title+"   "+rows.Count,28,213,238,38,18,Ink,true);
        LabelText(g,data.Scanning?(data.Firmware>=12?"广播仅供参考，连接后核实 HID 类型":"v11 固件需手动选择输入类型"):data.Firmware==13?"右键管理输入权限，双击打开详情":"右键查看选项，双击打开详情",242,215,w-435,34,13,Gray,false);
        if(rows.Count==0){
            Box(g,Color.White,26,258,w-52,h-334,14);int y=(h-334)/2+240;
            Box(g,Pale,w/2-27,y-42,54,54,20);Glyph(g,3,w/2,y-15,Teal);
            string main=data.Live?(data.Scanning?"正在查找附近设备":"还没有添加设备"):"等待适配器连接";
            using(var f=new Font("Microsoft YaHei UI",17,FontStyle.Bold,GraphicsUnit.Pixel))LabelText(g,main,(int)((w-g.MeasureString(main,f).Width)/2),y+22,240,31,17,Ink,true);
            string detail=data.Live?(data.Scanning?"请让键盘或鼠标进入星闪配对模式":"点击上方的扫描新设备，添加鼠标或键盘"):"请检查 USB 数据线及适配器固件版本";
            using(var f=new Font("Microsoft YaHei UI",14,GraphicsUnit.Pixel))LabelText(g,detail,(int)((w-g.MeasureString(detail,f).Width)/2),y+55,380,27,14,Gray,false);
        }
        for(int j=0;j<Capacity && j+page*Capacity<rows.Count;j++) {
            var item=rows[j+page*Capacity];int y=258+74*j;
            Box(g,Color.White,26,y,w-52,64,10);Box(g,item.Online||item.Nearby?Pale:Paper,42,y+11,42,42,12);
            int icon=item.Firmware==13?(item.Online?item.EnabledInputs:item.Role):item.Role;
            if(icon==0)icon=3;else if(item.Firmware==13 && icon==3 && item.Online)icon=4;
            Glyph(g,item.Nearby?(item.Suggestion=="疑似鼠标"?1:item.Suggestion=="疑似键盘"?2:3):icon,63,y+32,item.Online||item.Nearby?Teal:Gray);
            LabelText(g,item.Name,95,y+6,w-545,27,16,Ink,true);
            string category=item.Nearby?item.Suggestion:"槽位 "+(item.Index+1)+"  ·  "+item.ActiveKind;
            LabelText(g,category+"   ·   "+item.Address+(item.Temporary && !item.Pending?"   ·   临时":""),96,y+31,w-532,24,12,Gray,false);
            int sx=w-437;LabelText(g,item.Online && item.Firmware==13 && item.EnabledInputs==0?"已连接 · 禁用":item.Status,sx,y+(item.Online||item.Pending?6:16),112,30,14,item.Pending?Color.SaddleBrown:item.Online?Teal:Gray,true);
            if(item.Pending)LabelText(g,(item.Conflict?"类型冲突  ":"")+(item.Detail==null?"请确认":item.Detail[58]+" 秒"),sx,y+31,115,23,12,Color.SaddleBrown,false);
            if(item.Online)LabelText(g,item.Reports.ToString("N0")+" 份报告",sx,y+31,108,23,12,Gray,false);
            if(item.Row[50]==12 && !item.Nearby)LabelText(g,"0x"+BitConverter.ToUInt32(item.Row,56).ToString("X"),sx,y+38,112,20,11,Gray,false);
        }
        using(var pen=new Pen(Line))g.DrawLine(pen,26,h-57,w-26,h-57);
        string footer=data.Nv!=0?"配置未持久保存，断电后可能恢复原列表":data.Live?"Ctrl + L  查看运行日志     ·     F5  刷新状态":"连接后将自动加载设备列表";
        string text=waiting?"正在发送命令…":DateTime.Now<until?notice:footer;
        LabelText(g,text,27,h-49,w-230,36,13,data.Nv!=0?Color.SaddleBrown:Gray,false);
        string runtime=(data.Ms/3600000).ToString("00")+TimeSpan.FromMilliseconds(data.Ms).ToString(@"\:mm\:ss");
        LabelText(g,data.Live?"运行时间   "+runtime:"自动检测 USB",w-173,h-49,170,36,13,Gray,false);
    }
}
}
