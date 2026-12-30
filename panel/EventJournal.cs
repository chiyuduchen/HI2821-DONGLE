using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace BS21 {
// 非图形、纯内存的运行日志。约定只在 UI 线程调用。
internal sealed class EventJournal {
    const int MaxEntries=500;
    readonly List<string> entries=new List<string>(MaxEntries);
    readonly Dictionary<int,SlotState> slots=new Dictionary<int,SlotState>();
    readonly HashSet<string> foundNearby=new HashSet<string>(StringComparer.Ordinal);

    bool linkKnown,linkWasLive;
    object lastSession;
    string offlineMessage;
    bool haveTelemetry;
    bool haveFirmware;
    int lastFirmware;
    uint lastOverrun,lastBad,lastLost;
    bool lastScanning;
    int lastNv;
    uint lastMs;

    sealed class SlotState {
        public string Key,Name,Address,Status;
        public int Role;
        public int? Capabilities;
        public uint Error;
    }

    public event Action Changed;

    public int Count {get{return entries.Count;}}

    public void Add(string category,string text){
        Append(category,text);
    }

    public void Clear(){
        if(entries.Count==0)return;
        entries.Clear();
        Notify();
    }

    public string[] Lines(){
        return entries.ToArray();
    }

    public void Observe(Snapshot s){
        if(s==null)return;
        if(!s.Live){
            ObserveOffline(s);
            return;
        }

        int firmware=s.Firmware;
        bool hasFirmware=firmware>0;
        if(!linkKnown){
            Append("USB","已连接"+FirmwareSuffix(hasFirmware,firmware));
        } else if(!linkWasLive){
            Append("USB",(haveTelemetry?"已重新连接":"已连接")+FirmwareSuffix(hasFirmware,firmware));
        } else if(s.Session!=null && lastSession!=null && !object.Equals(s.Session,lastSession)){
            Append("USB","已重新连接（会话变更）"+FirmwareSuffix(hasFirmware,firmware));
        }
        linkKnown=true;
        linkWasLive=true;
        offlineMessage=null;
        if(s.Session!=null)lastSession=s.Session;

        bool first=!haveTelemetry;
        bool reboot=!first && IsReboot(lastMs,s.Ms);

        if(first){
            if(hasFirmware){lastFirmware=firmware;haveFirmware=true;}
            foundNearby.Clear();
            if(s.Scanning)Append("扫描","已开启");
            lastScanning=s.Scanning;
            lastNv=s.Nv;
            if(s.Nv!=0)Append("NV","状态 "+Num(s.Nv)+"（"+NvText(s.Nv)+"）");
            SyncSlots(s);
            if(s.Scanning)SyncNearby(s);
            lastOverrun=s.Overrun;
            if(s.Overrun!=0)Append("丢包","累计 "+U(s.Overrun)+" 次");
            SyncCounters(s,true);
            lastMs=s.Ms;
            haveTelemetry=true;
            return;
        }

        if(reboot){
            Append("重启","检测到适配器重启，运行时间 "+U(lastMs)+" → "+U(s.Ms)+" ms");
            foundNearby.Clear();
        }

        if(hasFirmware){
            if(!haveFirmware){
                Append("固件","v"+Num(firmware));
                lastFirmware=firmware;
                haveFirmware=true;
            } else if(firmware!=lastFirmware){
                Append("固件","v"+Num(lastFirmware)+" → v"+Num(firmware));
                lastFirmware=firmware;
            }
        }

        if(s.Scanning!=lastScanning){
            Append("扫描",s.Scanning?"已开启":"已关闭");
            foundNearby.Clear();
            lastScanning=s.Scanning;
        }

        if(s.Nv!=lastNv){
            Append("NV","状态 "+Num(lastNv)+" → "+Num(s.Nv)+"（"+NvText(s.Nv)+"）");
            lastNv=s.Nv;
        }

        SyncSlots(s);
        if(s.Scanning)SyncNearby(s);

        if(reboot){
            if(s.Overrun!=lastOverrun)Append("丢包","重启后计数 "+U(lastOverrun)+" → "+U(s.Overrun));
        } else if(s.Overrun!=lastOverrun){
            if(s.Overrun>lastOverrun)Append("丢包","增加 "+U(s.Overrun-lastOverrun)+"，累计 "+U(s.Overrun)+" 次");
            else Append("丢包","计数 "+U(lastOverrun)+" → "+U(s.Overrun)+"（回落）");
        }
        SyncCounters(s,reboot);
        lastOverrun=s.Overrun;
        lastMs=s.Ms;
    }

    void SyncCounters(Snapshot s,bool reset){
        if(s.Firmware>=12){
            if(s.Bad!=0 && (reset || lastBad!=s.Bad))Append("输入","无效输入累计 "+U(s.Bad)+" 次");
            if(s.Lost!=0 && (reset || lastLost!=s.Lost))Append("丢包","事件队列丢失累计 "+U(s.Lost)+" 次");
        }
        lastBad=s.Bad;lastLost=s.Lost;
    }

    void ObserveOffline(Snapshot s){
        string reason=Clean(s.Message);
        if(!linkKnown){
            Append("USB",reason.Length==0?"未连接":"未连接："+reason);
        } else if(linkWasLive){
            Append("USB",reason.Length==0?"已断开":"已断开："+reason);
        } else if(!string.Equals(offlineMessage,reason,StringComparison.Ordinal)){
            Append("USB",reason.Length==0?"仍未连接":"连接失败："+reason);
        }
        linkKnown=true;
        linkWasLive=false;
        offlineMessage=reason;
    }

    void SyncSlots(Snapshot s){
        if(s.Known==null)return;
        var seen=new HashSet<int>();
        foreach(Peer p in s.Known){
            if(p==null)continue;
            int index;
            try{index=p.Index;}catch{continue;}
            if(!seen.Add(index))continue;

            SlotState now=Capture(p);
            SlotState old;
            if(!slots.TryGetValue(index,out old)){
                slots[index]=now;
                Append("槽位","槽位 "+(index+1)+" 新增："+Describe(now,true));
                continue;
            }
            if(!string.Equals(old.Key,now.Key,StringComparison.Ordinal)){
                Append("槽位","槽位 "+(index+1)+" 移除："+Brief(old));
                slots[index]=now;
                Append("槽位","槽位 "+(index+1)+" 新增："+Describe(now,true));
                continue;
            }

            string prefix="槽位 "+(index+1)+" "+now.Name+"：";
            if(old.Name!=now.Name)Append("槽位","槽位 "+(index+1)+"：名称 "+old.Name+" → "+now.Name);
            if(old.Status!=now.Status)Append("槽位",prefix+old.Status+" → "+now.Status);
            if(now.Error!=0 && now.Error!=old.Error)Append("错误",prefix+"0x"+now.Error.ToString("X"));
            if(p.Capabilities!=0 && old.Capabilities!=now.Capabilities){
                Append("识别",prefix+Peer.Kind(p.Capabilities)+(p.Conflict?"（与广播不符）":""));
            }
            if(old.Role!=now.Role){
                Append("槽位",prefix+"角色 "+RoleText(old.Role)+" → "+RoleText(now.Role));
            }
            slots[index]=now;
        }

        var removed=new List<int>();
        foreach(int index in slots.Keys){
            if(!seen.Contains(index))removed.Add(index);
        }
        removed.Sort();
        foreach(int index in removed){
            Append("槽位","槽位 "+(index+1)+" 移除："+Brief(slots[index]));
            slots.Remove(index);
        }
    }

    void SyncNearby(Snapshot s){
        if(s.Nearby==null)return;
        foreach(Peer p in s.Nearby){
            if(p==null)continue;
            SlotState now=Capture(p);
            if(!foundNearby.Add(now.Key))continue;
            Append("发现","发现 "+Describe(now,false)+"  ·  "+p.Suggestion+"  ·  "+p.Status);
        }
    }

    SlotState Capture(Peer p){
        var state=new SlotState();
        state.Key=PeerKey(p);
        state.Name=DisplayName(p);
        state.Address=ShortAddress(p);
        state.Role=p.Firmware==13 && p.Role==3?4:ReadRole(p);
        state.Capabilities=ReadCapabilities(p);
        state.Status=ReadStatus(p);
        if(!p.Nearby)state.Error=BitConverter.ToUInt32(p.Row,56);
        return state;
    }

    static string PeerKey(Peer p){
        try{
            byte[] row=p.Row;
            if(row!=null && row.Length>=18){
                var key=new StringBuilder(20);
                key.Append(row[10].ToString("X2",CultureInfo.InvariantCulture));
                key.Append(row[11].ToString("X2",CultureInfo.InvariantCulture));
                for(int i=12;i<18;i++)key.Append(row[i].ToString("X2",CultureInfo.InvariantCulture));
                return key.ToString();
            }
        }catch{}
        return "P:"+SafeAddress(p)+"|"+SafeRawName(p);
    }

    static string DisplayName(Peer p){
        string name=Clean(SafeRawName(p));
        return name.Length==0?"未命名设备":name;
    }

    static string SafeRawName(Peer p){
        try{return p.Name??"";}catch{return "";}
    }

    static int ReadRole(Peer p){
        try{return p.Role;}catch{return 0;}
    }

    static int? ReadCapabilities(Peer p){
        try{return p.Capabilities;}catch{return null;}
    }

    static string ReadStatus(Peer p){
        string status="";
        try{status=Clean(p.Status);}catch{}
        return status.Length==0?"未知状态":status;
    }

    static string SafeAddress(Peer p){
        try{return Clean(p.Address??"");}catch{return "";}
    }

    static string ShortAddress(Peer p){
        string address=SafeAddress(p);
        if(address.Length==0)return "未知地址";
        int cut=address.LastIndexOf(':');
        if(cut<=0)return address;
        int prev=address.LastIndexOf(':',cut-1);
        return prev<0?address:address.Substring(prev+1);
    }

    static string Describe(SlotState state,bool withStatus){
        var text=new StringBuilder();
        text.Append(state.Name).Append("（地址 ").Append(state.Address);
        string kind=KindText(state.Role,state.Capabilities);
        if(kind!=null)text.Append("，").Append(kind);
        if(withStatus)text.Append("，").Append(state.Status);
        if(state.Error!=0)text.Append("，错误 0x").Append(state.Error.ToString("X"));
        text.Append("）");
        return text.ToString();
    }

    static string Brief(SlotState state){
        return state.Name+"（地址 "+state.Address+"）";
    }

    static string KindText(int role,int? capabilities){
        string roleName=RoleName(role);
        string caps=capabilities.HasValue?CapabilityText(capabilities.Value):"";
        if(roleName!=null && caps.Length>0)return roleName+"，能力 "+caps;
        if(roleName!=null)return roleName;
        return caps.Length>0?"能力 "+caps:null;
    }

    static string RoleText(int role){
        return RoleName(role)??"未知角色";
    }

    static string RoleName(int role){
        if(role==1)return "鼠标";
        if(role==2)return "键盘";
        if(role==3)return "尚未授权";
        if(role==4)return "自动全开";
        return null;
    }

    static string CapabilityText(int capabilities){
        int bits=capabilities & 3;
        if(bits==1)return "鼠标";
        if(bits==2)return "键盘";
        if(bits==3)return "鼠标+键盘";
        return "";
    }

    static string FirmwareSuffix(bool hasFirmware,int firmware){
        return hasFirmware?"，固件 v"+Num(firmware):"";
    }

    static string NvText(int nv){
        if(nv==0)return "正常";
        if(nv==1)return "原有配置无法识别";
        if(nv==2)return "保存失败";
        return "未知状态";
    }

    static bool IsReboot(uint before,uint after){
        if(after>=before)return false;
        return unchecked(before-after)<0x80000000u;
    }

    static string Num(int value){
        return value.ToString(CultureInfo.InvariantCulture);
    }

    static string U(uint value){
        return value.ToString(CultureInfo.InvariantCulture);
    }

    void Append(string category,string text){
        string name=Clean(category);
        if(name.Length==0)name="日志";
        string detail=Clean(text);
        string line=DateTime.Now.ToString("HH:mm:ss.fff",CultureInfo.InvariantCulture)+" ["+name+"]"+(detail.Length>0?" "+detail:"");
        if(entries.Count==MaxEntries)entries.RemoveAt(0);
        entries.Add(line);
        Notify();
    }

    void Notify(){
        Action handler=Changed;
        if(handler!=null)handler();
    }

    // 去掉控制字符、格式字符和 Unicode 行分隔符，保证一条记录只占一行。
    static string Clean(string value){
        if(string.IsNullOrEmpty(value))return "";
        var clean=new StringBuilder(value.Length);
        bool gap=false;
        for(int i=0;i<value.Length;i++){
            char c=value[i];
            bool bad=char.IsControl(c) || c=='\u2028' || c=='\u2029' || char.GetUnicodeCategory(c)==UnicodeCategory.Format;
            if(bad){gap=true;continue;}
            if(gap){
                if(clean.Length>0 && !char.IsWhiteSpace(clean[clean.Length-1]) && !char.IsWhiteSpace(c))clean.Append(' ');
                gap=false;
            }
            clean.Append(c);
        }
        return clean.ToString().Trim();
    }
}
}
