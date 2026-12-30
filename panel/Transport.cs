using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace BS21 {
// Use SetupAPI to locate the one vendor TLC. No handles with read or write
// access are opened on Windows' keyboard or mouse collections.
internal sealed class HidPort : IDisposable {
    [StructLayout(LayoutKind.Sequential)] struct Interface { public int Size;public Guid Class;public int Flags;public IntPtr Reserved; }
    [StructLayout(LayoutKind.Sequential)] struct Attr { public int Size;public ushort Vid,Pid,Version; }
    [StructLayout(LayoutKind.Sequential,Size=64)] struct Caps { public ushort Usage,Page,Input,Output,Feature; }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid id);
    [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h,ref Attr a);
    [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h,out IntPtr ptr);
    [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr ptr);
    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr ptr,out Caps caps);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g,string id,IntPtr owner,uint flags);
    [DllImport("setupapi.dll")] static extern bool SetupDiEnumDeviceInterfaces(IntPtr set,IntPtr dev,ref Guid g,uint n,ref Interface row);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set,ref Interface row,IntPtr detail,int cap,out int size,IntPtr info);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)] static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr sec,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h,IntPtr op);
    readonly FileStream stream;
    readonly SafeFileHandle handle;
    HidPort(SafeFileHandle h) {handle=h;stream=new FileStream(h,FileAccess.ReadWrite,64,true);}
    public void Dispose(){CancelIoEx(handle,IntPtr.Zero);stream.Dispose();}
    public static HidPort Open(out string message) {
        message="请用 USB 数据线连接 BS21 适配器";
        Guid g;HidD_GetHidGuid(out g);
        IntPtr set=SetupDiGetClassDevs(ref g,null,IntPtr.Zero,18);
        if(set==new IntPtr(-1)) throw new IOException("无法枚举 USB HID 设备");
        var selected=new List<string>(); bool seen=false;
        try {
            Interface row=new Interface();row.Size=Marshal.SizeOf(typeof(Interface));
            for(uint i=0;SetupDiEnumDeviceInterfaces(set,IntPtr.Zero,ref g,i,ref row);i++) {
                int n;SetupDiGetDeviceInterfaceDetail(set,ref row,IntPtr.Zero,0,out n,IntPtr.Zero);
                if(n<6||n>65536) continue;
                IntPtr buf=Marshal.AllocHGlobal(n);
                try {
                    Marshal.WriteInt32(buf,IntPtr.Size==8?8:6);
                    if(!SetupDiGetDeviceInterfaceDetail(set,ref row,buf,n,out n,IntPtr.Zero)) continue;
                    string path=Marshal.PtrToStringUni(IntPtr.Add(buf,4));
                    if(path.IndexOf("vid_1111&pid_0009",StringComparison.OrdinalIgnoreCase)<0) continue;
                    using(var h=CreateFile(path,0,3,IntPtr.Zero,3,0,IntPtr.Zero)) {
                        var a=new Attr();a.Size=Marshal.SizeOf(typeof(Attr));
                        if(h.IsInvalid||!HidD_GetAttributes(h,ref a)||a.Vid!=0x1111||a.Pid!=9) continue;
                        seen=true;IntPtr pp;
                        if(!HidD_GetPreparsedData(h,out pp)) continue;
                        try {Caps c;if(HidP_GetCaps(pp,out c)==0x110000 && c.Page==0xff21 && c.Usage==1 && c.Input==64 && c.Output==64) selected.Add(path);}
                        finally {HidD_FreePreparsedData(pp);}
                    }
                } finally {Marshal.FreeHGlobal(buf);}
            }
        } finally {SetupDiDestroyDeviceInfoList(set);}
        if(selected.Count==0) {if(seen) message="已识别 USB 接收器，缺少管理接口。需要 v11 至 v13 固件";return null;}
        if(selected.Count!=1) {message="检测到多个管理接口，请只连接一只 BS21";return null;}
        var handle=CreateFile(selected[0],0xc0000000,3,IntPtr.Zero,3,0x40000000,IntPtr.Zero);
        if(handle.IsInvalid){handle.Dispose();throw new IOException("管理接口无法打开，请关闭其他控制面板");}
        message="找到 BS21 管理接口";try{return new HidPort(handle);}catch{handle.Dispose();throw;}
    }
    // Framework FileStream.EndWrite/EndRead waits again on its own event.
    // Keep that event alive through End*, including on the cancellation path.
    int Finish(IAsyncResult op,bool write) {
        using(WaitHandle done=op.AsyncWaitHandle) {
            bool timeout=!done.WaitOne(1100);
            if(timeout) CancelIoEx(handle,IntPtr.Zero);
            int n=0;
            try {
                if(write)stream.EndWrite(op);else n=stream.EndRead(op);
            } catch(IOException) {if(!timeout)throw;}
              catch(OperationCanceledException) {if(!timeout)throw;}
            if(timeout)throw new IOException("适配器响应超时，正在重连");
            return n;
        }
    }
    public byte[] Exchange(byte[] q) {
        Finish(stream.BeginWrite(q,0,64,null,null),true);
        for(int tries=0;tries<4;tries++) {
            byte[] b=new byte[64];
            if(Finish(stream.BeginRead(b,0,64,null,null),false)==64 && Wire.Valid(b,q)) return b;
        }
        throw new IOException("管理接口返回了其他版本的数据");
    }
}
internal sealed class Peer {
    public byte[] Row,Detail;
    public int Firmware;
    public bool Pending {get{return Firmware==12 && !Nearby && Row[50]==13 && Role==3;}}
    public int Subscribed {get{return Online && Firmware==13 ? Row[62]&3:0;}}
    public int EnabledInputs {get{return Online && Firmware==13 ? Row[63]&3:0;}}
    public bool CanManage {get{return Firmware==13 && Online && Subscribed!=0;}}
    public string Policy {get{return Role==3?(Firmware==13?"自动全开":"尚未授权"):"仅"+Kind(Role);}}
    public string ActiveKind {get{
        if(Firmware==13)return Online?(EnabledInputs==0?"未启用输入":Kind(EnabledInputs)):Policy;
        return Role==3?(Pending?Kind(Capabilities):"识别中"):Kind(Role);
    }}
    public int Capabilities {get{return Nearby?0:(Row[60]&3);}}
    public int Appearance {get{return Nearby?Row[51]|(Row[52]<<8)|(Row[53]<<16):0;}}
    public int Hint {get{return Nearby?(Appearance==0x502?1:Appearance==0x501?2:0):Row[61];}}
    public bool Conflict {get{return !Nearby && Hint!=0 && Capabilities!=0 && (Hint&Capabilities)==0;}}
    public static string Kind(int kind){return kind==1?"鼠标":kind==2?"键盘":kind==3?"鼠标 + 键盘":"未知";}
    public string Suggestion {get{
        string name=Name.ToLowerInvariant();
        bool m=name.Contains("mouse") || name.Contains("鼠标");
        bool k=name.Contains("keyboard") || name.Contains("键盘");
        if((m && (k || Hint==2)) || (k && Hint==1))return "类型待核实";
        if(Hint!=0)return "疑似"+Kind(Hint);
        return m?"疑似鼠标":k?"疑似键盘":"类型未知";
    }}
    public string Identity {get{return (Nearby?"n"+Row[8]:"s")+"/"+Index+"/"+(Firmware==13 && !Nearby?BitConverter.ToString(Row,10,40):BitConverter.ToString(Row,9,41));}}
    public int Index {get{return Row[6];}}
    public bool Nearby {get{return Row[5]==3;}}
    public string Name {get{int n=0;while(n<31 && Row[18+n]!=0)n++;return Encoding.UTF8.GetString(Row,18,n).Replace('\r',' ').Replace('\n',' ');}}
    public string Address {get{var a=new string[6];for(int j=0;j<6;j++)a[j]=(Row[10] & (1<<j))!=0 ? Row[12+j].ToString("X2"):"••";return String.Join(":",a);}}
    public int Role {get{return Row[9];}}
    public bool Paused {get{return !Nearby && (Row[51]&1)!=0;}}
    public bool Temporary {get{return !Nearby && (Row[51]&2)!=0;}}
    public bool Online {get{return !Nearby && Row[50]==10;}}
    public bool Idle {get{return !Nearby && (Row[50]==0||Row[50]==12);}}
    public bool SameSlot(Peer other){
        if(other==null || Nearby || other.Nearby || Index!=other.Index)return false;
        // v11 checks all 41 bytes of target_t, including the address mask and type.
        for(int i=9;i<50;i++)if(Row[i]!=other.Row[i])return false;
        return true;
    }
    public uint Reports {get{
        uint total=BitConverter.ToUInt32(Row,52);
        // op11 follows op2 immediately on the same connection. Advance the
        // total to the instant of the detail snapshot, including low-word wrap.
        if(Firmware==13 && Detail!=null)total=unchecked(total+(ushort)(BitConverter.ToUInt16(Detail,62)-total));
        return total;
    }}
    public uint KeyboardReports {get{return Firmware==13 && Detail!=null?BitConverter.ToUInt32(Detail,58):0;}}
    public uint MouseReports {get{return unchecked(Reports-KeyboardReports);}}
    public string Status {get{
        if(Nearby) return Row[50]==127?"信号未知":unchecked((sbyte)Row[50])+" dBm";
        if(Paused && Idle)return "已暂停";
        string[] phase={"等待重连","准备连接","连接中","正在配对","协商中","发现服务","读取属性","读取布局","读取报告","订阅中","已连接","断开中","连接失败","待确认"};
        return Row[50]<phase.Length?phase[Row[50]]:"未知状态";
    }}
}
internal sealed class Snapshot {
    public object Session;
    public bool Live,Scanning,Radio;
    public int Seconds,Nv,Firmware;
    public uint Ads,Reports,Ms,Overrun,Busy,Bad,Notifications,Lost;
    public string Message;
    public List<Peer> Known=new List<Peer>(),Nearby=new List<Peer>();
}
internal sealed class Wire {
    readonly Func<byte[],byte[]> exchange;
    public readonly object Session=new object();
    byte seq;
    public Wire(Func<byte[],byte[]> io){exchange=io;}
    public static bool Valid(byte[] b,byte[] q){return b!=null && b.Length==64 && b[0]==6 && b[1]==66 && b[2]==83 && b[3]==1 && b[4]==q[4] && b[5]==q[5] && (q[5]==6 || b[6]==q[6]);}
    public byte[] Send(int op,int index,Peer peer,int role){
        byte[] q=new byte[64];q[0]=5;q[1]=66;q[2]=83;q[3]=1;q[4]=++seq;q[5]=(byte)op;q[6]=(byte)index;
        if(peer!=null) Array.Copy(peer.Row,8,q,8,42);
        if(op==6) q[9]=(byte)role;
        if(op==12){
            if(peer==null || !peer.CanManage || role<1 || role>3 || (role&peer.Subscribed)==0)
                throw new InvalidOperationException("当前设备不支持所选输入");
            q[50]=(byte)role;
        }
        if(op==10) {
            if(peer==null || !peer.Pending || role<0 || role>2 || (role!=0 && (peer.Capabilities&role)==0))throw new InvalidOperationException("无效授权");
            q[50]=(byte)role;
        }
        var b=exchange(q);if(!Valid(b,q)) throw new IOException("适配器响应无效");return b;
    }
    Peer ReadSlot(int i){
        var row=Send(2,i,null,0);
        if(row[7]!=0)throw new IOException("设备列表读取失败");
        return row[9]==0?null:new Peer{Row=row};
    }
    public Snapshot Read() {
        var b=Send(1,0,null,0);
        if(b[7]!=0 || b[13]!=4 || (b[14]!=11 && b[14]!=12 && b[14]!=13) || b[10]>8) throw new IOException("固件版本或设备数量不兼容");
        var s=new Snapshot {Session=Session,Live=true,Firmware=b[14],Overrun=BitConverter.ToUInt32(b,28),
            Busy=BitConverter.ToUInt32(b,32),Bad=BitConverter.ToUInt32(b,36),Notifications=BitConverter.ToUInt32(b,40),Lost=BitConverter.ToUInt32(b,44),Scanning=b[9]!=0,Radio=b[11]!=0,Nv=b[12],Seconds=b[15],Ads=BitConverter.ToUInt32(b,16),Reports=BitConverter.ToUInt32(b,20),Ms=BitConverter.ToUInt32(b,24)};
        for(int i=0;i<4;i++) {
            var item=ReadSlot(i);if(item==null)continue;
            item.Firmware=s.Firmware;
            if(s.Firmware==13 && item.Online && (item.Role>3 || item.Row[62]>3 || item.Row[63]!=(item.Role&item.Row[62])))
                throw new IOException("设备输入状态无效");
            if(s.Firmware>=12 && (item.Online || item.Pending)){
                var detail=Send(11,i,item,0);
                if(detail[7]==0 && detail[18]<=4 && detail[19]==item.Row[50])item.Detail=detail;
            }
            s.Known.Add(item);
        }
        for(int i=0;s.Scanning && i<b[10];i++) {
            var row=Send(3,i,null,0);if(row[7]==0 && row[8]==b[8])s.Nearby.Add(new Peer{Row=row,Firmware=s.Firmware});
        }
        return s;
    }
    // One explicit confirmation covers one slot on this USB connection only.
    // Never replay a mutating command after an ambiguous USB response.
    public string ReleaseSlot(Peer selected,bool scanAfter,Func<bool> closing){
        if(selected==null || selected.Nearby || selected.Index>=4 || selected.Role==0)return Response(9,3);
        int i=selected.Index;
        Peer current=ReadSlot(i);
        if(!selected.SameSlot(current))return Response(9,3);
        if(closing())return "操作已取消";
        if(current.Online){
            if(!selected.Online)return "设备已经重新连接，请重新确认取消配对";
            byte paused=Send(7,i,selected,0)[7];
            if(paused!=0)return "未能断开，"+Response(7,paused);
            var timer=Stopwatch.StartNew();
            for(;;){
                if(closing())return "断开请求已发出，保留槽位";
                current=ReadSlot(i);
                if(!selected.SameSlot(current))return Response(9,3);
                if(!current.Paused)return "未确认暂停重连，已保留槽位";
                if(current.Idle){
                    if(BitConverter.ToUInt32(current.Row,56)==0xe100)return "断开超时，已保留槽位，请检查后再试";
                    break;
                }
                if(timer.ElapsedMilliseconds>=5000)return "仍在等待断开，已保留槽位，请稍后再试";
                Thread.Sleep(80);
            }
        }
        if(!current.Idle)return Response(9,2);
        if(closing())return "已保留槽位";
        byte removed=Send(9,i,selected,0)[7];
        if(removed!=0)return "未释放槽位，"+Response(9,removed);
        var check=Read();
        if(check.Known.Exists(p=>p.Index==i))return "槽位仍被占用，请核对设备列表";
        string done=check.Nv==0?"已释放槽位 "+(i+1):"已临时释放，保存失败，重启后可能恢复";
        if(scanAfter && !closing()){
            byte scan=Send(4,0,null,0)[7];
            if(scan!=0)return done+"。扫描未启动，请稍后手动扫描";
            return done+"。请让外设进入星闪配对模式";
        }
        return done+"。可以重新扫描添加";
    }
    public static string Response(int op,byte rc){
        string[] error={"","命令无效","设备正在连接或切换扫描，请稍后重试","设备列表有变，请重新选择","四个槽位已满，请先对一台设备取消配对","已有设备的角色不同，请核对选择","无线连接操作失败"};
        if(op==12 && rc==5)return "未订阅所选输入，请查看设备详情";
        if(rc!=0)return rc<error.Length?error[rc]:"设备返回错误 "+rc;
        switch(op){case 4:return "请让外设进入星闪配对模式";case 5:return "已停止查找新设备";case 6:return "已发送连接请求，请观察设备状态";case 7:return "已暂停自动重连";case 8:return "正在等待设备广播";case 10:return "已提交输入权限选择";case 12:return "已提交输入权限修改";default:return "";}
    }
}
}
