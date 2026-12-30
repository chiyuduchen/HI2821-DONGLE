using System;
using System.Drawing;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Threading;
[assembly:System.Reflection.AssemblyVersion("1.4.0.0")]
[assembly:System.Reflection.AssemblyProduct("BS21 星闪设备管理")]
namespace BS21 {
static class Program {
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    [STAThread] static int Main(string[] args){
        SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
#if TESTS
        if(args.Length>0 && args[0]=="--probe") {
            string why;using(var h=HidPort.Open(out why)){Console.WriteLine(why);if(h!=null)Console.WriteLine("Vendor HID FF21:01, 64/64");}return 0;
        }
        if(args.Length>0 && args[0]=="--status") {
            try {
                string reason;using(var h=HidPort.Open(out reason)) {
                    if(h==null){Console.WriteLine(reason);return 2;}
                    var wire=new Wire(h.Exchange);uint last=0;
                    for(int i=0;i<4;i++){
                        Snapshot s=wire.Read();
                        Console.WriteLine("INFO ms={0} devices={1} usb={2} scan={3} nv={4} fw={5}",s.Ms,s.Known.Count,s.Reports,s.Scanning,s.Nv,s.Firmware);
                        foreach(var p in s.Known)Console.WriteLine("slot={0} {1} {2} reports={3} caps={4} subscribed={5} enabled={6}",p.Index,p.Name,p.Status,p.Reports,p.Capabilities,p.Subscribed,p.EnabledInputs);
                        if(s.Ms==last)return 3;last=s.Ms;Thread.Sleep(250);
                    }
                }return 0;
            }catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
        }
        try {Tests.Run();return 0;}
        catch(Exception ex){Console.Error.WriteLine(ex.GetType().Name+" "+ex.Message);Console.Error.WriteLine(ex.StackTrace);return 1;}
#else
        bool created;using(var lockFile=new Mutex(true,@"Local\BS21-HID-Panel-v11",out created)){
            if(!created){MessageBox.Show("控制面板已在运行。请切换到已有窗口。","BS21");return 0;}
            Application.Run(new Desk(false));
        }
        return 0;
#endif
    }
}
#if TESTS
static class Tests {
    static void Check(bool ok,[System.Runtime.CompilerServices.CallerLineNumber] int line=0){if(!ok)throw new InvalidDataException("Protocol test failed at line "+line);}
    static void Capture(Snapshot s,string path){
        using(var form=new Desk(true)) {
            form.Present(s,null);form.CreateControl();
            if(s.Known.Count>0 && s.Known[0].Online){
                var button=Array.Find(ToControls(form),x=>x.Text=="取消配对");
                Check(button is Button && button.Enabled);
            }
            form.CaptureView(path);
        }
    }
    static Control[] ToControls(Form f){var c=new Control[f.Controls.Count];f.Controls.CopyTo(c,0);return c;}
    static void CheckDialog(Peer peer){
        using(var dialog=new ReleaseDialog(peer,1)){
            Check(dialog.ActiveControl==dialog.CancelButton && dialog.AcceptButton==null);
            var buttons=Array.FindAll(ToControls(dialog),c=>c is Button);
            Check(buttons.Length==3 && buttons[0].Text=="释放并扫描" && buttons[1].Text=="仅释放" && buttons[2].Text=="取消");
            Check(((Button)buttons[0]).DialogResult==DialogResult.Yes && ((Button)buttons[1]).DialogResult==DialogResult.No);
            // A hidden Form does not paint its children when sent WM_PRINT.
            using(var bmp=new Bitmap(dialog.ClientSize.Width,dialog.ClientSize.Height))
            using(var g=Graphics.FromImage(bmp)){
                g.Clear(dialog.BackColor);
                foreach(Control c in dialog.Controls){
                    Check(dialog.ClientRectangle.Contains(c.Bounds));
                    using(var layer=new Bitmap(c.Width,c.Height)){
                        c.CreateControl();c.DrawToBitmap(layer,new Rectangle(Point.Empty,c.Size));g.DrawImageUnscaled(layer,c.Location);
                    }
                }
                bmp.Save("preview-release.png",System.Drawing.Imaging.ImageFormat.Png);
            }
        }
    }
    // Delayed disconnect and failures that the synchronous C radio mock cannot produce.
    static void CheckReleaseGuards(Peer peer){
        for(int scenario=0;scenario<8;scenario++){
            string ops="";int polls=0;bool paused=false,removed=false;
            var scripted=new Wire(delegate(byte[] q){
                int op=q[5];ops+=op;
                var b=new byte[64];Array.Copy(q,b,7);b[0]=6;
                if(op==1){b[13]=4;b[14]=11;if(scenario==5)b[12]=2;}
                else if(op==2 && q[6]==peer.Index && (!removed || scenario==6)){
                    Array.Copy(peer.Row,9,b,9,51);
                    if(paused){
                        if(scenario==0)b[12]^=1;
                        b[51]=(byte)(scenario==1?0:1);b[50]=(byte)(polls++==0?11:0);
                        if(scenario==2){b[56]=0;b[57]=0xe1;}
                    }
                }else if(op==7){if(scenario==3)b[7]=6;else paused=true;}
                else if(op==9){if(scenario==4)b[7]=2;else removed=true;}
                else if(op==4 && scenario==7)b[7]=2;
                return b;
            });
            string result=scripted.ReleaseSlot(peer,true,()=>false);
            string[] expected={"272","272","2722","27","27229","27229122224","2722912222","27229122224"};
            Check(ops==expected[scenario]);
            if(scenario==5)Check(result.Contains("保存失败"));
            if(scenario==6)Check(result.Contains("仍被占用"));
            if(scenario==7)Check(result.Contains("扫描未启动"));
        }
    }
    public static void Run(){
        var start=new ProcessStartInfo(@"test_bridge.exe","--panel-stdio"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};
        using(var proc=Process.Start(start)){
            var protocol=new Wire(delegate(byte[] q){
                proc.StandardInput.WriteLine(BitConverter.ToString(q).Replace("-",""));
                string line;
                do{line=proc.StandardOutput.ReadLine();if(line==null)throw new EndOfStreamException();}while(!line.StartsWith("WIRE "));
                byte[] b=new byte[64];for(int i=0;i<64;i++)b[i]=Convert.ToByte(line.Substring(5+2*i,2),16);
                Check(Wire.Valid(b,q));b[4]++;Check(!Wire.Valid(b,q));b[4]--;return b;
            });
            var journal=new EventJournal();var empty=protocol.Read();journal.Observe(empty);
            Check(empty.Firmware==13 && empty.Known.Count==0);Check(protocol.Send(4,0,null,0)[7]==0);
            Snapshot s=protocol.Read();Check(s.Scanning && s.Nearby.Count==1 && s.Nearby[0].Name=="VXE V3 NK3");
            var demo=s.Nearby[0];Check(demo.Address=="02:00:00:00:00:11" && demo.Status=="-39 dBm");
            Check(demo.Hint==1 && demo.Appearance==0x502 && !demo.Paused && !demo.Temporary);journal.Observe(s);
            Capture(s,"preview-scan.png");
            Check(protocol.Send(5,0,null,0)[7]==0);Check(protocol.Send(6,0,demo,3)[7]==3);
            Check(protocol.Send(4,0,null,0)[7]==0);s=protocol.Read();demo=s.Nearby[0];
            Check(protocol.Send(6,demo.Index,demo,3)[7]==0);
            s=protocol.Read();Check(s.Known.Count==1 && s.Known[0].Online && s.Known[0].Role==3 && !s.Known[0].Temporary);
            Check(s.Known[0].Detail!=null && s.Known[0].Capabilities==3 && s.Known[0].Detail[18]==3 && s.Known[0].EnabledInputs==3 && !s.Known[0].Pending);
            var rollover=new Peer{Firmware=13,Row=new byte[64],Detail=new byte[64]};
            Array.Copy(BitConverter.GetBytes(65535u),0,rollover.Row,52,4);
            rollover.Detail[58]=2;rollover.Detail[62]=1;
            Check(rollover.Reports==65537 && rollover.MouseReports==65535 && rollover.KeyboardReports==2);
            journal.Observe(s);int count=journal.Count;journal.Observe(s);Check(journal.Count==count);
            using(var f=new Desk(true)){
                f.Present(s,null);var row=f.RowAt(new Point(120,290));Check(row!=null && f.RowAt(new Point(20,290))==null);
                using(var menu=f.MenuFor(row))Check(menu.Items[0].Text=="设备详情" && menu.Items[1].Text=="管理输入权限");
                using(var dialog=new InputDialog(1,row)){
                    Check(dialog.Choice==3);dialog.CapturePreview("preview-permissions.png");
                    var radios=Array.FindAll(ToControls(dialog),c=>c is RadioButton);
                    Check(radios.Length==3);((RadioButton)radios[1]).Checked=true;Check(dialog.Choice==1);
                    ((RadioButton)radios[2]).Checked=true;Check(dialog.Choice==2);
                }
            }
            Capture(s,"preview-online.png");
            demo=s.Known[0];CheckDialog(demo);CheckReleaseGuards(demo);
            using(var info=new InfoWindow(1,demo,s)){
                Check(info.Summary.Contains("鼠标 + 键盘") && info.Summary.Contains("40 bit") && info.Summary.Contains("56 bit"));
                info.CapturePreview("preview-device.png");
                Check(protocol.Send(12,0,demo,1)[7]==0);s=protocol.Read();journal.Observe(s);info.RefreshInfo(s);
                Check(s.Known[0].EnabledInputs==1 && s.Known[0].Subscribed==3 && s.Nv==0 && info.Summary.Contains("已禁用"));
                Check(protocol.Send(12,0,demo,2)[7]==3);
                Check(protocol.Send(12,0,s.Known[0],2)[7]==0);s=protocol.Read();journal.Observe(s);Check(s.Known[0].EnabledInputs==2);
                Check(protocol.Send(12,0,s.Known[0],3)[7]==0);s=protocol.Read();journal.Observe(s);Check(s.Known[0].EnabledInputs==3);
                Check(protocol.Send(12,0,demo,1)[7]==3);
            }
            Check(protocol.ReleaseSlot(demo,true,()=>false).Contains("已释放槽位"));
            s=protocol.Read();Check(s.Known.Count==0 && s.Nv==0 && s.Scanning && s.Nearby.Count==1);
            Check(s.Nearby[0].Name==demo.Name && protocol.Send(6,s.Nearby[0].Index,s.Nearby[0],3)[7]==0);
            s=protocol.Read();Check(s.Known.Count==1 && s.Known[0].SameSlot(demo) && s.Known[0].Online && !s.Known[0].Temporary && s.Nv==0);
            Check(protocol.Send(4,0,null,0)[7]==0);s=protocol.Read();
            Check(s.Known[0].Online && s.Known[0].MouseReports>0 && s.Known[0].KeyboardReports==0 && s.Nearby.Count==1);
            Check(s.Nearby[0].Hint==1);journal.Observe(s);
            Check(protocol.Send(6,0,s.Nearby[0],3)[7]==0);s=protocol.Read();journal.Observe(s);
            var automatic=s.Known[1];
            Check(automatic.Online && !automatic.Pending && automatic.Conflict && automatic.Capabilities==2 && !automatic.Temporary && automatic.Detail[58]==0 && automatic.EnabledInputs==2);
            bool refused=false;try{protocol.Send(12,automatic.Index,automatic,1);}catch(InvalidOperationException){refused=true;}Check(refused);
            using(var info=new InfoWindow(1,automatic,s)){Check(info.Summary.Contains("键盘") && info.Summary.Contains("通知"));info.CapturePreview("preview-conflict.png");info.RefreshInfo(empty);}
            using(var info=new InfoWindow(1,null,s)){
                Check(info.Summary.Contains("USB 输入"));info.CapturePreview("preview-adapter.png");
                info.RefreshInfo(new Snapshot{Message="USB 未连接"});
                info.RefreshInfo(new Snapshot{Live=true,Firmware=11,Ms=90061000});
                Check(info.Summary.Contains("1 天 01:01:01") && !info.Summary.Contains("无线通知"));
                info.RefreshInfo(new Snapshot{Live=true,Firmware=12,Ms=UInt32.MaxValue});
                Check(info.Summary.Contains("49 天 17:02:47") && info.Summary.Contains("无线通知"));
            }
            Check(Array.Exists(journal.Lines(),line=>line.Contains("自动全开")));
            using(var logs=new JournalWindow(1,journal)){logs.RefreshStats(s);logs.CapturePreview("preview-log.png");}
            var diag=new Snapshot{Live=true,Firmware=12,Ms=s.Ms,Bad=6,Lost=2};
            journal.Observe(diag);count=journal.Count;journal.Observe(diag);Check(journal.Count==count);
            Check(Array.Exists(journal.Lines(),line=>line.Contains("无效输入累计 6")) && Array.Exists(journal.Lines(),line=>line.Contains("事件队列丢失累计 2")));
            for(int i=0;i<502;i++)journal.Add("测试",i+"\r\n行");Check(journal.Count==500 && !journal.Lines()[0].Contains("\n"));journal.Clear();Check(journal.Count==0);
            Check(s.Known.Count==2 && s.Known[0].Online && s.Known[1].Role==3 && s.Known[1].Online);
            Capture(s,"preview-two.png");var kb=s.Known[1];
            Check(protocol.ReleaseSlot(kb,false,()=>false).Contains("已释放槽位"));
            s=protocol.Read();Check(!s.Scanning && s.Known.Count==1 && s.Known[0].Online && s.Known[0].SameSlot(demo));
            demo=s.Known[0];Check(protocol.Send(7,demo.Index,demo,0)[7]==0);
            s=protocol.Read();Check(s.Known[0].Paused && !s.Known[0].Online);
            Check(protocol.Send(8,demo.Index,demo,0)[7]==0);Check(!protocol.Read().Known[0].Paused);
            s=protocol.Read();Check(protocol.ReleaseSlot(s.Known[0],false,()=>false).Contains("已释放槽位"));
            s=protocol.Read();Check(s.Known.Count==0 && !s.Scanning && s.Nv==0);
            proc.StandardInput.Close();Check(proc.WaitForExit(2000) && proc.ExitCode==0);
            Capture(new Snapshot{Message="已识别 USB 接收器，缺少管理接口。需要 v11 至 v13 固件"},"preview-legacy.png");
            var legacy=new Wire(delegate(byte[] q){
                var b=new byte[64];Array.Copy(q,b,7);b[0]=6;
                if(q[5]==1){b[13]=4;b[14]=12;}
                if(q[5]==2 && q[6]==0){b[9]=3;b[50]=13;b[60]=3;}
                if(q[5]==11){b[19]=13;b[58]=60;}
                return b;
            });
            var old=legacy.Read().Known[0];Check(old.Pending && !old.CanManage && old.Detail[58]==60);
            Check(legacy.Send(10,0,old,1)[7]==0);
            Console.WriteLine("PASS Windows C# <-> firmware C: USB IDs, stale selection, scan/stop, pair, Demo release/rescan/re-add, keyboard + mouse, pause/resume, offline release, disconnect delay, failure guards, v13 auto dual HID, conflict, live input permissions, split counters, stale permission masks, right-click menu, details, 500-event limit and previews");
        }
    }
}
#endif
}
