using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

internal static class V14Spec
{
    internal const ushort TargetVendorId = 0x1111;
    internal const ushort TargetProductId = 0x0009;
    internal const ushort TargetRevision = 0x0114;
    internal const string TargetSerial = "BSE14";
    internal const ushort ManagementUsagePage = 0xFF21;
    internal const ushort ManagementUsage = 0x0001;
    internal const ushort ReportLength = 64;

    internal const byte RequestId = 0x05;
    internal const byte ResponseId = 0x06;
    internal const int OpInfo = 14;
    internal const int OpEnterDfu = 15;
    internal const int InfoIndex = 0;
    internal const int DfuIndex = 0;

    internal const string FirmwareMagic = "V14E";
    internal const uint TargetTag = 0xD0000000u;
    internal const uint DfuAppEntry = 0x90115300u;
    internal const uint FlagStandardPartitions = 0x01u;
    internal const uint FlagDfuAllowed = 0x02u;
    internal const uint FlagRadioReady = 0x04u;
    internal const uint FlagJedecValid = 0x08u;
    internal const uint KnownFlags = FlagStandardPartitions | FlagDfuAllowed | FlagRadioReady | FlagJedecValid;

    internal const uint StandardAppOffset = 0x00015000u;
    internal const uint StandardAppSize = 0x00088000u;
    internal const uint StandardFotaOffset = 0x0009D000u;
    internal const uint StandardFotaSize = 0x00061000u;
    internal const uint StandardNvOffset = 0x000FE000u;
    internal const uint StandardNvSize = 0x00002000u;
}

internal static class TargetPolicy
{
    internal static bool UsbIdentityMatches(ushort vendorId, ushort productId, ushort revision, string serial)
    {
        return vendorId == V14Spec.TargetVendorId &&
            productId == V14Spec.TargetProductId &&
            revision == V14Spec.TargetRevision &&
            String.Equals(serial, V14Spec.TargetSerial, StringComparison.Ordinal);
    }

    internal static bool ManagementCapsMatch(ushort usagePage, ushort usage, ushort inputLength, ushort outputLength)
    {
        return usagePage == V14Spec.ManagementUsagePage &&
            usage == V14Spec.ManagementUsage &&
            inputLength == V14Spec.ReportLength &&
            outputLength == V14Spec.ReportLength;
    }

    internal static string RequireSinglePath(IList<string> paths, string stage)
    {
        if (paths == null) throw new ArgumentNullException("paths");
        if (paths.Count == 0)
            throw new IOException(stage + "未找到匹配的 BS21E v14E 管理接口");
        if (paths.Count != 1)
            throw new IOException(stage + "检测到 " + paths.Count + " 个匹配的管理接口，必须恰好一个；请只连接一只目标设备");
        if (String.IsNullOrEmpty(paths[0]))
            throw new IOException(stage + "枚举结果包含空设备路径");
        return paths[0];
    }
}

internal sealed class V14Info
{
    internal string Magic { get; set; }
    internal uint TargetTag { get; set; }
    internal uint JedecId { get; set; }
    internal bool JedecValid { get; set; }
    internal uint CompiledFlashSize { get; set; }
    internal uint AppEntry { get; set; }
    internal uint AppOffset { get; set; }
    internal uint AppSize { get; set; }
    internal uint FotaOffset { get; set; }
    internal uint FotaSize { get; set; }
    internal uint NvOffset { get; set; }
    internal uint NvSize { get; set; }
    internal uint Flags { get; set; }
    internal string SdkString { get; set; }
}

internal static class V14Report
{
    private static string Hex(uint value)
    {
        return "0x" + value.ToString("X8", CultureInfo.InvariantCulture);
    }

    private static string YesNo(uint flags, uint mask)
    {
        return (flags & mask) != 0 ? "是" : "否";
    }

    internal static string Format(V14Info info)
    {
        if (info == null) throw new ArgumentNullException("info");
        StringBuilder s = new StringBuilder();
        s.AppendLine("BS21E v14E 信息");
        s.AppendLine("固件标识       : " + info.Magic);
        s.AppendLine("目标标签       : " + Hex(info.TargetTag) + " (BS21E)");
        if (info.JedecValid)
            s.AppendLine("JEDEC ID       : " + Hex(info.JedecId));
        else
            s.AppendLine("JEDEC ID       : 未知（flags.bit3 未置位）");
        s.AppendLine("编译 Flash 大小: " + Hex(info.CompiledFlashSize) + " (" + info.CompiledFlashSize.ToString(CultureInfo.InvariantCulture) + " 字节)");
        s.AppendLine("应用入口       : " + Hex(info.AppEntry));
        s.AppendLine("App 实际偏移   : " + Hex(info.AppOffset));
        s.AppendLine("App 容量       : " + Hex(info.AppSize));
        s.AppendLine("FOTA 偏移      : " + Hex(info.FotaOffset));
        s.AppendLine("FOTA 容量      : " + Hex(info.FotaSize));
        s.AppendLine("NV 偏移        : " + Hex(info.NvOffset));
        s.AppendLine("NV 大小        : " + Hex(info.NvSize));
        s.AppendLine("标志           : " + Hex(info.Flags) +
            " [bit0 标准分区=" + YesNo(info.Flags, V14Spec.FlagStandardPartitions) +
            ", bit1 允许DFU=" + YesNo(info.Flags, V14Spec.FlagDfuAllowed) +
            ", bit2 无线已就绪=" + YesNo(info.Flags, V14Spec.FlagRadioReady) +
            ", bit3 JEDEC有效=" + YesNo(info.Flags, V14Spec.FlagJedecValid) + "]");
        s.AppendLine("SDK 字符串     : " + info.SdkString);
        return s.ToString();
    }
}

internal static class V14Protocol
{
    private static readonly byte[] DfuPayload = Encoding.ASCII.GetBytes("BSE14DFU");

    internal static byte[] BuildQuery14(byte sequence)
    {
        return BuildRequest(sequence, V14Spec.OpInfo, V14Spec.InfoIndex, null);
    }

    internal static byte[] BuildEnterDfu(byte sequence)
    {
        return BuildRequest(sequence, V14Spec.OpEnterDfu, V14Spec.DfuIndex, DfuPayload);
    }

    private static byte[] BuildRequest(byte sequence, int op, int index, byte[] payload)
    {
        if (op < 0 || op > 255) throw new ArgumentOutOfRangeException("op");
        if (index < 0 || index > 255) throw new ArgumentOutOfRangeException("index");
        if (payload != null && payload.Length > 56) throw new ArgumentException("payload too long", "payload");
        byte[] q = new byte[V14Spec.ReportLength];
        q[0] = V14Spec.RequestId;
        q[1] = 0x42;
        q[2] = 0x53;
        q[3] = 0x01;
        q[4] = sequence;
        q[5] = (byte)op;
        q[6] = (byte)index;
        q[7] = 0x00;
        if (payload != null) Array.Copy(payload, 0, q, 8, payload.Length);
        return q;
    }

    internal static void ValidateRequestHeader(byte[] request)
    {
        if (request == null) throw new ArgumentNullException("request");
        if (request.Length != V14Spec.ReportLength)
            throw new ArgumentException("请求长度必须为 64 字节", "request");
        if (request[0] != V14Spec.RequestId || request[1] != 0x42 || request[2] != 0x53 ||
            request[3] != 0x01 || request[7] != 0x00)
            throw new ArgumentException("请求帧头无效", "request");
    }

    internal static bool IsValidEnvelope(byte[] response, byte[] request)
    {
        if (request == null || request.Length != V14Spec.ReportLength) return false;
        if (request[0] != V14Spec.RequestId || request[1] != 0x42 || request[2] != 0x53 ||
            request[3] != 0x01 || request[7] != 0x00) return false;
        if (response == null || response.Length != V14Spec.ReportLength) return false;
        return response[0] == V14Spec.ResponseId &&
            response[1] == 0x42 && response[2] == 0x53 && response[3] == 0x01 &&
            response[4] == request[4] && response[5] == request[5] && response[6] == request[6];
    }

    internal static void ValidateEnvelope(byte[] response, byte[] request)
    {
        ValidateRequestHeader(request);
        if (response == null) throw new IOException("op" + request[5].ToString(CultureInfo.InvariantCulture) + " 响应为空");
        if (response.Length != V14Spec.ReportLength)
            throw new IOException("响应长度不是 64 字节");
        if (response[0] != V14Spec.ResponseId || response[1] != 0x42 || response[2] != 0x53 ||
            response[3] != 0x01)
            throw new IOException("响应帧头无效");
        if (response[4] != request[4] || response[5] != request[5] || response[6] != request[6])
            throw new IOException("响应的序号、操作码或索引与请求不匹配");
    }

    private static void RequireQuery14Request(byte[] request)
    {
        ValidateRequestHeader(request);
        if (request[5] != V14Spec.OpInfo || request[6] != V14Spec.InfoIndex)
            throw new ArgumentException("不是 op14 idx0 请求", "request");
        for (int i = 8; i < V14Spec.ReportLength; i++)
        {
            if (request[i] != 0) throw new ArgumentException("op14 请求负载必须全部为 0", "request");
        }
    }

    private static void RequireEnterDfuRequest(byte[] request)
    {
        ValidateRequestHeader(request);
        if (request[5] != V14Spec.OpEnterDfu || request[6] != V14Spec.DfuIndex)
            throw new ArgumentException("不是 op15 idx0 请求", "request");
        for (int i = 0; i < DfuPayload.Length; i++)
        {
            if (request[8 + i] != DfuPayload[i])
                throw new ArgumentException("op15 请求缺少 BSE14DFU 负载", "request");
        }
        for (int i = 16; i < V14Spec.ReportLength; i++)
        {
            if (request[i] != 0) throw new ArgumentException("op15 请求尾部必须全部为 0", "request");
        }
    }

    private static uint ReadUInt32LE(byte[] data, int offset)
    {
        return (uint)data[offset] |
            ((uint)data[offset + 1] << 8) |
            ((uint)data[offset + 2] << 16) |
            ((uint)data[offset + 3] << 24);
    }

    private static string ReadSdkString(byte[] data, int offset)
    {
        int length = -1;
        for (int i = 0; i < 8; i++)
        {
            byte value = data[offset + i];
            if (value == 0)
            {
                length = i;
                break;
            }
            if (value < 0x20 || value > 0x7E)
                throw new IOException("op14 响应无效：SDK 字符串包含非可打印 ASCII 字节");
        }
        if (length < 0) length = 8;
        for (int i = length; i < 8; i++)
        {
            if (data[offset + i] != 0)
                throw new IOException("op14 响应无效：SDK 字符串在终止符后仍有数据");
        }
        if (length == 0)
            throw new IOException("op14 响应无效：SDK 字符串为空");
        return Encoding.ASCII.GetString(data, offset, length);
    }

    internal static V14Info ParseInfo(byte[] response, byte[] request)
    {
        RequireQuery14Request(request);
        ValidateEnvelope(response, request);
        byte rc = response[7];
        if (rc != 0)
            throw new IOException("设备拒绝 op14（rc=0x" + rc.ToString("X2", CultureInfo.InvariantCulture) + "）");
        for (int i = 0; i < 4; i++)
        {
            if (response[8 + i] != (byte)V14Spec.FirmwareMagic[i])
                throw new IOException("op14 响应无效：b8..11 不是 ASCII V14E");
        }

        V14Info info = new V14Info();
        info.Magic = V14Spec.FirmwareMagic;
        info.TargetTag = ReadUInt32LE(response, 12);
        if (info.TargetTag != V14Spec.TargetTag)
            throw new IOException("op14 响应无效：目标标签不是 0xD0000000 (BS21E)");
        info.JedecId = ReadUInt32LE(response, 16);
        info.CompiledFlashSize = ReadUInt32LE(response, 20);
        info.AppEntry = ReadUInt32LE(response, 24);
        info.AppOffset = ReadUInt32LE(response, 28);
        info.AppSize = ReadUInt32LE(response, 32);
        info.FotaOffset = ReadUInt32LE(response, 36);
        info.FotaSize = ReadUInt32LE(response, 40);
        info.NvOffset = ReadUInt32LE(response, 44);
        info.NvSize = ReadUInt32LE(response, 48);
        info.Flags = ReadUInt32LE(response, 52);
        if ((info.Flags & ~V14Spec.KnownFlags) != 0)
            throw new IOException("op14 响应无效：flags 含未定义位");
        info.JedecValid = (info.Flags & V14Spec.FlagJedecValid) != 0;
        info.SdkString = ReadSdkString(response, 56);
        return info;
    }

    internal static byte ParseEnterDfuReceipt(byte[] response, byte[] request)
    {
        RequireEnterDfuRequest(request);
        ValidateEnvelope(response, request);
        return response[7];
    }
}

internal static class DfuPolicy
{
    internal static bool IsConfirmed(string input)
    {
        return String.Equals(input, V14Spec.TargetSerial, StringComparison.Ordinal);
    }

    internal static string CheckFailure(V14Info info)
    {
        if (info == null) return "缺少 op14 信息";
        if (!String.Equals(info.Magic, V14Spec.FirmwareMagic, StringComparison.Ordinal))
            return "固件标识不是 V14E";
        if (info.TargetTag != V14Spec.TargetTag)
            return "目标标签不是 BS21E 0xD0000000";
        if ((info.Flags & ~V14Spec.KnownFlags) != 0)
            return "flags 含未定义位";
        if ((info.Flags & V14Spec.FlagDfuAllowed) == 0)
            return "flags.bit1（允许 DFU）未置位";
        if ((info.Flags & V14Spec.FlagStandardPartitions) == 0 || info.CompiledFlashSize != 0x00100000u)
            return "标准布局标志或编译 Flash 容量不符";
        if (info.AppEntry != V14Spec.DfuAppEntry)
            return "应用入口不是 0x90115300";
        if (info.AppOffset != V14Spec.StandardAppOffset || info.AppSize != V14Spec.StandardAppSize)
            return "App 实际偏移/容量不是 0x15000 + 0x88000";
        if (info.FotaOffset != V14Spec.StandardFotaOffset || info.FotaSize != V14Spec.StandardFotaSize)
            return "FOTA 偏移/容量不是 0x9D000 + 0x61000";
        if (info.NvOffset != V14Spec.StandardNvOffset || info.NvSize != V14Spec.StandardNvSize)
            return "NV 偏移/大小不是 0xFE000 + 0x2000";
        return null;
    }

    internal static void RequireEligible(V14Info info)
    {
        string failure = CheckFailure(info);
        if (failure != null) throw new IOException("不满足进入 DFU 的条件：" + failure);
    }
}

internal interface IV14Link
{
    void VerifyStillUnique();
    byte[] ExchangeOnce(byte[] request);
}

internal sealed class V14Wire
{
    private readonly IV14Link link;
    private byte sequence;

    internal V14Wire(IV14Link link)
    {
        if (link == null) throw new ArgumentNullException("link");
        this.link = link;
    }

    private byte NextSequence()
    {
        sequence = unchecked((byte)(sequence + 1));
        return sequence;
    }

    internal V14Info QueryInfo()
    {
        byte[] request = V14Protocol.BuildQuery14(NextSequence());
        byte[] response = link.ExchangeOnce(request);
        return V14Protocol.ParseInfo(response, request);
    }

    internal void SendEnterDfuOnce()
    {
        byte[] request = V14Protocol.BuildEnterDfu(NextSequence());
        byte[] response = link.ExchangeOnce(request);
        byte rc = V14Protocol.ParseEnterDfuReceipt(response, request);
        if (rc != 0)
            throw new IOException("设备拒绝 op15（rc=0x" + rc.ToString("X2", CultureInfo.InvariantCulture) + "）");
    }
}

internal static class V14Workflow
{
    internal static int RunQuery(IV14Link link, TextWriter output)
    {
        if (link == null) throw new ArgumentNullException("link");
        if (output == null) throw new ArgumentNullException("output");
        V14Wire wire = new V14Wire(link);
        link.VerifyStillUnique();
        V14Info info = wire.QueryInfo();
        output.Write(V14Report.Format(info));
        output.Flush();
        return 0;
    }

    internal static int RunEnterDfu(IV14Link link, TextReader input, TextWriter output)
    {
        if (link == null) throw new ArgumentNullException("link");
        if (input == null) throw new ArgumentNullException("input");
        if (output == null) throw new ArgumentNullException("output");

        V14Wire wire = new V14Wire(link);
        link.VerifyStillUnique();
        V14Info info = wire.QueryInfo();
        output.Write(V14Report.Format(info));
        output.Flush();
        DfuPolicy.RequireEligible(info);

        output.WriteLine("DFU 前核对通过：目标与 op14 结果有效，flags.bit1 已允许，入口及三组标准分区均匹配。");
        output.WriteLine("本操作只会发送一次 op15 idx0，不重试，不读取或写入任何固件文件。");
        output.Write("请人工输入 BSE14 以确认进入 DFU（其他输入取消）: ");
        output.Flush();
        string answer = input.ReadLine();
        if (!DfuPolicy.IsConfirmed(answer))
        {
            output.WriteLine("已取消，未发送 op15。");
            output.Flush();
            return 1;
        }

        link.VerifyStillUnique();
        V14Info recheck = wire.QueryInfo();
        DfuPolicy.RequireEligible(recheck);

        try
        {
            wire.SendEnterDfuOnce();
        }
        catch (IOException ex)
        {
            throw new IOException("op15 只发送一次且未重试；未确认进入 DFU：" + ex.Message, ex);
        }
        output.WriteLine("已收到 op15 成功回执。工具将退出，未执行任何刷写，也不会重试。");
        output.Flush();
        return 0;
    }
}
internal sealed class StrictHidLink : IV14Link, IDisposable
{
    private const uint GenericRead = 0x80000000u;
    private const uint GenericWrite = 0x40000000u;
    private const uint FileShareRead = 0x00000001u;
    private const uint FileShareWrite = 0x00000002u;
    private const uint OpenExisting = 3u;
    private const uint FileFlagOverlapped = 0x40000000u;
    private const uint DigcfPresent = 0x00000002u;
    private const uint DigcfDeviceInterface = 0x00000010u;
    private const int ErrorInsufficientBuffer = 122;
    private const int ErrorNoMoreItems = 259;
    private const int HidPStatusSuccess = 0x00110000;
    private const int IoTimeoutMilliseconds = 1100;
    private const int MaxReadAttempts = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct SpDeviceInterfaceData
    {
        internal int Size;
        internal Guid InterfaceClassGuid;
        internal int Flags;
        internal IntPtr Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HidAttributes
    {
        internal int Size;
        internal ushort VendorId;
        internal ushort ProductId;
        internal ushort VersionNumber;
    }

    [StructLayout(LayoutKind.Sequential, Size = 64)]
    private struct HidPCaps
    {
        internal ushort Usage;
        internal ushort UsagePage;
        internal ushort InputReportByteLength;
        internal ushort OutputReportByteLength;
        internal ushort FeatureReportByteLength;
    }

    [DllImport("hid.dll")]
    private static extern void HidD_GetHidGuid(out Guid hidGuid);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetAttributes(SafeFileHandle handle, ref HidAttributes attributes);

    [DllImport("hid.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetSerialNumberString(SafeFileHandle handle, [Out] char[] buffer, int bufferLength);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_GetPreparsedData(SafeFileHandle handle, out IntPtr preparsedData);

    [DllImport("hid.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool HidD_FreePreparsedData(IntPtr preparsedData);

    [DllImport("hid.dll")]
    private static extern int HidP_GetCaps(IntPtr preparsedData, out HidPCaps capabilities);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr parent, uint flags);

    [DllImport("setupapi.dll", SetLastError = true)]
    private static extern bool SetupDiEnumDeviceInterfaces(
        IntPtr deviceInfoSet, IntPtr deviceInfoData, ref Guid interfaceClassGuid,
        uint memberIndex, ref SpDeviceInterfaceData deviceInterfaceData);

    [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SetupDiGetDeviceInterfaceDetail(
        IntPtr deviceInfoSet, ref SpDeviceInterfaceData deviceInterfaceData,
        IntPtr deviceInterfaceDetailData, int deviceInterfaceDetailDataSize,
        out int requiredSize, IntPtr deviceInfoData);

    [DllImport("setupapi.dll")]
    private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CancelIoEx(SafeFileHandle handle, IntPtr overlapped);

    private readonly SafeFileHandle handle;
    private readonly FileStream stream;
    private readonly string interfacePath;
    private bool disposed;

    private StrictHidLink(SafeFileHandle handle, FileStream stream, string interfacePath)
    {
        this.handle = handle;
        this.stream = stream;
        this.interfacePath = interfacePath;
    }

    private static HidAttributes ReadAttributes(SafeFileHandle handle)
    {
        HidAttributes attributes = new HidAttributes();
        attributes.Size = Marshal.SizeOf(typeof(HidAttributes));
        if (!HidD_GetAttributes(handle, ref attributes))
            throw new IOException("无法读取 HID 属性（Win32 错误 " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + "）");
        return attributes;
    }

    private static string ReadSerial(SafeFileHandle handle)
    {
        char[] buffer = new char[64];
        if (!HidD_GetSerialNumberString(handle, buffer, buffer.Length * sizeof(char)))
            throw new IOException("无法读取 HID 序列号（Win32 错误 " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + "）");
        int length = 0;
        while (length < buffer.Length && buffer[length] != '\0') length++;
        return new string(buffer, 0, length);
    }

    private static HidPCaps ReadCaps(SafeFileHandle handle)
    {
        IntPtr preparsedData;
        if (!HidD_GetPreparsedData(handle, out preparsedData))
            throw new IOException("无法读取 HID 预解析数据（Win32 错误 " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + "）");
        try
        {
            HidPCaps caps;
            int status = HidP_GetCaps(preparsedData, out caps);
            if (status != HidPStatusSuccess)
                throw new IOException("无法读取 HID 能力（状态 0x" + status.ToString("X8", CultureInfo.InvariantCulture) + "）");
            return caps;
        }
        finally
        {
            HidD_FreePreparsedData(preparsedData);
        }
    }

    private static bool IsStrictMetadataMatch(SafeFileHandle handle)
    {
        HidAttributes attributes = ReadAttributes(handle);
        if (attributes.VendorId != V14Spec.TargetVendorId ||
            attributes.ProductId != V14Spec.TargetProductId ||
            attributes.VersionNumber != V14Spec.TargetRevision)
            return false;

        string serial = ReadSerial(handle);
        if (!TargetPolicy.UsbIdentityMatches(
            attributes.VendorId, attributes.ProductId, attributes.VersionNumber, serial))
            return false;

        HidPCaps caps = ReadCaps(handle);
        return TargetPolicy.ManagementCapsMatch(
            caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength);
    }

    private static void RequireOpenedTarget(SafeFileHandle handle)
    {
        HidAttributes attributes = ReadAttributes(handle);
        string serial = ReadSerial(handle);
        HidPCaps caps = ReadCaps(handle);
        if (!TargetPolicy.UsbIdentityMatches(
            attributes.VendorId, attributes.ProductId, attributes.VersionNumber, serial))
            throw new IOException("已打开句柄不是 VID 1111 / PID 0009 / REV 0114 / 序列号 BSE14");
        if (!TargetPolicy.ManagementCapsMatch(
            caps.UsagePage, caps.Usage, caps.InputReportByteLength, caps.OutputReportByteLength))
            throw new IOException("已打开句柄不是 FF21:01 且输入输出均为 64 字节的管理集合");
    }

    private static string GetInterfacePath(IntPtr deviceInfoSet, ref SpDeviceInterfaceData row)
    {
        int required = 0;
        if (SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref row, IntPtr.Zero, 0, out required, IntPtr.Zero))
            throw new IOException("读取 HID 接口路径时出现意外结果");
        int error = Marshal.GetLastWin32Error();
        if (error != ErrorInsufficientBuffer || required < 6 || required > 65536)
            throw new IOException("无法确定 HID 接口路径长度（Win32 错误 " + error.ToString(CultureInfo.InvariantCulture) + "，长度 " + required.ToString(CultureInfo.InvariantCulture) + "）");

        IntPtr buffer = Marshal.AllocHGlobal(required);
        try
        {
            Marshal.WriteInt32(buffer, IntPtr.Size == 8 ? 8 : 6);
            if (!SetupDiGetDeviceInterfaceDetail(deviceInfoSet, ref row, buffer, required, out required, IntPtr.Zero))
                throw new IOException("无法读取 HID 接口路径（Win32 错误 " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + "）");
            string path = Marshal.PtrToStringUni(IntPtr.Add(buffer, 4));
            if (String.IsNullOrEmpty(path)) throw new IOException("HID 接口路径为空");
            return path;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static List<string> EnumerateStrictMatches()
    {
        Guid hidGuid;
        HidD_GetHidGuid(out hidGuid);
        IntPtr deviceInfoSet = SetupDiGetClassDevs(
            ref hidGuid, null, IntPtr.Zero, DigcfPresent | DigcfDeviceInterface);
        if (deviceInfoSet == new IntPtr(-1))
            throw new IOException("无法枚举 USB HID 设备（Win32 错误 " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture) + "）");

        List<string> matches = new List<string>();
        try
        {
            for (uint index = 0; ; index++)
            {
                SpDeviceInterfaceData row = new SpDeviceInterfaceData();
                row.Size = Marshal.SizeOf(typeof(SpDeviceInterfaceData));
                if (!SetupDiEnumDeviceInterfaces(deviceInfoSet, IntPtr.Zero, ref hidGuid, index, ref row))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error == ErrorNoMoreItems) break;
                    throw new IOException("枚举 USB HID 接口失败（Win32 错误 " + error.ToString(CultureInfo.InvariantCulture) + "）");
                }

                string path = GetInterfacePath(deviceInfoSet, ref row);
                if (path.IndexOf("vid_1111&pid_0009", StringComparison.OrdinalIgnoreCase) < 0) continue;

                SafeFileHandle metadata = CreateFile(path, 0, FileShareRead | FileShareWrite,
                    IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
                if (metadata.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    metadata.Dispose();
                    throw new IOException("无法以零权限核实候选 HID 接口（Win32 错误 " + error.ToString(CultureInfo.InvariantCulture) + "），已停止以避免误选");
                }
                using (metadata)
                {
                    if (IsStrictMetadataMatch(metadata)) matches.Add(path);
                }
            }
        }
        finally
        {
            SetupDiDestroyDeviceInfoList(deviceInfoSet);
        }
        return matches;
    }

    internal static StrictHidLink Open()
    {
        string beforePath = TargetPolicy.RequireSinglePath(EnumerateStrictMatches(), "打开前：");
        SafeFileHandle handle = CreateFile(beforePath, GenericRead | GenericWrite,
            FileShareRead | FileShareWrite, IntPtr.Zero, OpenExisting, FileFlagOverlapped, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            int error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new IOException("无法读写打开唯一匹配的管理接口（Win32 错误 " + error.ToString(CultureInfo.InvariantCulture) + "）");
        }

        try
        {
            RequireOpenedTarget(handle);
            string afterPath = TargetPolicy.RequireSinglePath(EnumerateStrictMatches(), "打开后：");
            if (!String.Equals(beforePath, afterPath, StringComparison.OrdinalIgnoreCase))
                throw new IOException("打开后重新枚举到的唯一管理接口与打开前不同");

            FileStream stream = new FileStream(handle, FileAccess.ReadWrite, 64, true);
            return new StrictHidLink(handle, stream, beforePath);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public void VerifyStillUnique()
    {
        if (disposed) throw new ObjectDisposedException("StrictHidLink");
        RequireOpenedTarget(handle);
        string currentPath = TargetPolicy.RequireSinglePath(EnumerateStrictMatches(), "操作前复核：");
        if (!String.Equals(interfacePath, currentPath, StringComparison.OrdinalIgnoreCase))
            throw new IOException("操作前复核发现唯一管理接口已变化");
    }

    // Keep the async result's wait handle alive through EndWrite/EndRead, including timeout cancellation.
    private int Finish(IAsyncResult operation, bool write)
    {
        using (WaitHandle completed = operation.AsyncWaitHandle)
        {
            bool timeout = !completed.WaitOne(IoTimeoutMilliseconds);
            if (timeout) CancelIoEx(handle, IntPtr.Zero);
            int count = 0;
            try
            {
                if (write) stream.EndWrite(operation);
                else count = stream.EndRead(operation);
            }
            catch (IOException)
            {
                if (!timeout) throw;
            }
            catch (OperationCanceledException)
            {
                if (!timeout) throw;
            }
            if (timeout) throw new IOException("HID 异步 I/O 超时，已取消本次操作");
            return count;
        }
    }

    public byte[] ExchangeOnce(byte[] request)
    {
        if (disposed) throw new ObjectDisposedException("StrictHidLink");
        V14Protocol.ValidateRequestHeader(request);

        // Exactly one 64-byte write. Invalid/stale reads are filtered, but the command is never replayed.
        Finish(stream.BeginWrite(request, 0, V14Spec.ReportLength, null, null), true);
        for (int attempt = 0; attempt < MaxReadAttempts; attempt++)
        {
            byte[] response = new byte[V14Spec.ReportLength];
            int count = Finish(stream.BeginRead(response, 0, V14Spec.ReportLength, null, null), false);
            if (count == V14Spec.ReportLength && V14Protocol.IsValidEnvelope(response, request))
                return response;
        }
        throw new IOException("管理接口未返回匹配的 64 字节响应");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CancelIoEx(handle, IntPtr.Zero);
        try
        {
            stream.Dispose();
        }
        finally
        {
            handle.Dispose();
        }
    }
}
internal static class SelfTest
{
    private static int checks;
    private static int failures;

    private sealed class ScriptedLink : IV14Link
    {
        private readonly Queue<Func<byte[], byte[]>> script = new Queue<Func<byte[], byte[]>>();
        internal readonly List<byte[]> Requests = new List<byte[]>();
        internal int VerifyCount;

        internal void Respond(Func<byte[], byte[]> handler)
        {
            script.Enqueue(handler);
        }

        public void VerifyStillUnique()
        {
            VerifyCount++;
        }

        public byte[] ExchangeOnce(byte[] request)
        {
            Requests.Add((byte[])request.Clone());
            if (script.Count == 0) throw new IOException("模拟脚本没有后续响应");
            return script.Dequeue()(request);
        }
    }

    private static void Check(bool condition, string name)
    {
        checks++;
        if (!condition)
        {
            failures++;
            Console.WriteLine("[失败] " + name);
        }
    }

    private static string ExpectIOException(Action action, string name)
    {
        checks++;
        try
        {
            action();
            failures++;
            Console.WriteLine("[失败] " + name + "（未抛出 IOException）");
            return null;
        }
        catch (IOException ex)
        {
            return ex.Message;
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine("[失败] " + name + "（异常类型 " + ex.GetType().Name + "）");
            return null;
        }
    }

    private static void ExpectIOExceptionVoid(Action action, string name)
    {
        ExpectIOException(action, name);
    }

    private static void ExpectArgumentExceptionVoid(Action action, string name)
    {
        checks++;
        try
        {
            action();
            failures++;
            Console.WriteLine("[失败] " + name + "（未抛出 ArgumentException）");
        }
        catch (ArgumentException)
        {
        }
        catch (Exception ex)
        {
            failures++;
            Console.WriteLine("[失败] " + name + "（异常类型 " + ex.GetType().Name + "）");
        }
    }

    private static bool BytesEqual(byte[] data, int offset, byte[] expected)
    {
        if (data == null || expected == null || offset < 0 || offset + expected.Length > data.Length) return false;
        for (int i = 0; i < expected.Length; i++)
        {
            if (data[offset + i] != expected[i]) return false;
        }
        return true;
    }

    private static bool AllZero(byte[] data, int start, int endExclusive)
    {
        for (int i = start; i < endExclusive; i++)
        {
            if (data[i] != 0) return false;
        }
        return true;
    }

    private static void WriteUInt32LE(byte[] data, int offset, uint value)
    {
        data[offset] = (byte)value;
        data[offset + 1] = (byte)(value >> 8);
        data[offset + 2] = (byte)(value >> 16);
        data[offset + 3] = (byte)(value >> 24);
    }

    private static V14Info CanonicalInfo()
    {
        V14Info info = new V14Info();
        info.Magic = "V14E";
        info.TargetTag = 0xD0000000u;
        info.JedecId = 0x00EF4014u;
        info.JedecValid = true;
        info.CompiledFlashSize = 0x00100000u;
        info.AppEntry = 0x90115300u;
        info.AppOffset = 0x00015000u;
        info.AppSize = 0x00088000u;
        info.FotaOffset = 0x0009D000u;
        info.FotaSize = 0x00061000u;
        info.NvOffset = 0x000FE000u;
        info.NvSize = 0x00002000u;
        info.Flags = 0x0000000Fu;
        info.SdkString = "HW64V140";
        return info;
    }

    private static byte[] MakeInfoResponse(byte[] request, V14Info info, byte rc)
    {
        byte[] response = new byte[V14Spec.ReportLength];
        response[0] = V14Spec.ResponseId;
        response[1] = 0x42;
        response[2] = 0x53;
        response[3] = 0x01;
        response[4] = request[4];
        response[5] = request[5];
        response[6] = request[6];
        response[7] = rc;
        Array.Copy(Encoding.ASCII.GetBytes(info.Magic), 0, response, 8, 4);
        WriteUInt32LE(response, 12, info.TargetTag);
        WriteUInt32LE(response, 16, info.JedecId);
        WriteUInt32LE(response, 20, info.CompiledFlashSize);
        WriteUInt32LE(response, 24, info.AppEntry);
        WriteUInt32LE(response, 28, info.AppOffset);
        WriteUInt32LE(response, 32, info.AppSize);
        WriteUInt32LE(response, 36, info.FotaOffset);
        WriteUInt32LE(response, 40, info.FotaSize);
        WriteUInt32LE(response, 44, info.NvOffset);
        WriteUInt32LE(response, 48, info.NvSize);
        WriteUInt32LE(response, 52, info.Flags);
        byte[] sdk = Encoding.ASCII.GetBytes(info.SdkString);
        if (sdk.Length > 8) throw new InvalidOperationException("test SDK string longer than 8 bytes");
        Array.Copy(sdk, 0, response, 56, sdk.Length);
        return response;
    }

    private static byte[] MakeDfuResponse(byte[] request, byte rc)
    {
        byte[] response = new byte[V14Spec.ReportLength];
        response[0] = V14Spec.ResponseId;
        response[1] = 0x42;
        response[2] = 0x53;
        response[3] = 0x01;
        response[4] = request[4];
        response[5] = request[5];
        response[6] = request[6];
        response[7] = rc;
        return response;
    }

    private static void AddValidInfo(ScriptedLink link)
    {
        V14Info info = CanonicalInfo();
        link.Respond(delegate(byte[] request) { return MakeInfoResponse(request, info, 0); });
    }

    private static int CountOp15(ScriptedLink link)
    {
        int count = 0;
        foreach (byte[] request in link.Requests)
        {
            if (request[5] == V14Spec.OpEnterDfu) count++;
        }
        return count;
    }

    private static void TestFrames()
    {
        byte[] query = V14Protocol.BuildQuery14(0x2A);
        byte[] queryHeader = new byte[] { 0x05, 0x42, 0x53, 0x01, 0x2A, 0x0E, 0x00, 0x00 };
        Check(query.Length == 64, "op14 请求长度为 64");
        Check(BytesEqual(query, 0, queryHeader), "op14 请求头为 05 42 53 01 seq 0E 00 00");
        Check(AllZero(query, 8, 64), "op14 请求 b8..63 全部为零");

        byte[] dfu = V14Protocol.BuildEnterDfu(0x7B);
        byte[] dfuHeader = new byte[] { 0x05, 0x42, 0x53, 0x01, 0x7B, 0x0F, 0x00, 0x00 };
        Check(dfu.Length == 64, "op15 请求长度为 64");
        Check(BytesEqual(dfu, 0, dfuHeader), "op15 请求头为 05 42 53 01 seq 0F 00 00");
        Check(BytesEqual(dfu, 8, Encoding.ASCII.GetBytes("BSE14DFU")), "op15 b8..15 为 ASCII BSE14DFU");
        Check(AllZero(dfu, 16, 64), "op15 请求 b16..63 全部为零");
    }

    private static void TestParsingAndFormatting()
    {
        byte[] request = V14Protocol.BuildQuery14(9);
        V14Info expected = CanonicalInfo();
        byte[] response = MakeInfoResponse(request, expected, 0);
        V14Info info = V14Protocol.ParseInfo(response, request);
        Check(info.Magic == "V14E", "解析 V14E 标识");
        Check(info.TargetTag == 0xD0000000u, "解析 BS21E 目标标签 0xD0000000");
        Check(info.JedecId == 0x00EF4014u && info.JedecValid, "解析 JEDEC ID 与有效位");
        Check(info.CompiledFlashSize == 0x00100000u, "解析编译 Flash 大小");
        Check(info.AppEntry == 0x90115300u, "解析应用入口");
        Check(info.AppOffset == 0x00015000u && info.AppSize == 0x00088000u, "解析 App 实际偏移与容量");
        Check(info.FotaOffset == 0x0009D000u && info.FotaSize == 0x00061000u, "解析 FOTA 偏移与容量");
        Check(info.NvOffset == 0x000FE000u && info.NvSize == 0x00002000u, "解析 NV 偏移与大小");
        Check(info.Flags == 0x0000000Fu, "解析 flags");
        Check(info.SdkString == "HW64V140", "解析 8 字节 SDK 字符串");
        Check(DfuPolicy.CheckFailure(info) == null, "标准信息通过 DFU 条件核对");

        string report = V14Report.Format(info);
        Check(report.Contains("V14E") && report.Contains("0xD0000000") && report.Contains("0x90115300"), "报告包含固件、目标和入口");
        Check(report.Contains("JEDEC ID       : 0x00EF4014"), "JEDEC 有效时输出十六进制 ID");
        Check(report.Contains("HW64V140"), "报告包含 SDK 字符串");

        V14Info padded = CanonicalInfo();
        padded.SdkString = "SDK14";
        byte[] paddedResponse = MakeInfoResponse(request, padded, 0);
        Check(paddedResponse[61] == 0 && paddedResponse[62] == 0 && paddedResponse[63] == 0, "测试响应中的 SDK 使用 NUL 填充");
        Check(V14Protocol.ParseInfo(paddedResponse, request).SdkString == "SDK14", "接受 NUL 填充的 SDK 字符串");

        V14Info unknownJedec = CanonicalInfo();
        unknownJedec.JedecId = 0xDEADBEEFu;
        unknownJedec.Flags = 0x00000007u;
        byte[] unknownResponse = MakeInfoResponse(request, unknownJedec, 0);
        V14Info parsedUnknown = V14Protocol.ParseInfo(unknownResponse, request);
        string unknownReport = V14Report.Format(parsedUnknown);
        Check(!parsedUnknown.JedecValid && parsedUnknown.JedecId == 0xDEADBEEFu, "flags.bit3=0 时保留原始 JEDEC 数值并标记不可用");
        Check(unknownReport.Contains("JEDEC ID       : 未知"), "JEDEC 不可用时报告输出未知");
        Check(DfuPolicy.CheckFailure(parsedUnknown) == null, "JEDEC 不可用本身不阻止满足其他条件的 DFU");

        V14Info endian = CanonicalInfo();
        endian.CompiledFlashSize = 0x11223344u;
        byte[] endianResponse = MakeInfoResponse(request, endian, 0);
        Check(endianResponse[20] == 0x44 && endianResponse[21] == 0x33 &&
            endianResponse[22] == 0x22 && endianResponse[23] == 0x11,
            "模拟响应按小端写入 0x11223344");
        Check(V14Protocol.ParseInfo(endianResponse, request).CompiledFlashSize == 0x11223344u,
            "数值字段按小端解析");
    }

    private static void TestProtocolRejections()
    {
        byte[] request = V14Protocol.BuildQuery14(7);
        byte[] good = MakeInfoResponse(request, CanonicalInfo(), 0);

        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(null, request); }, "拒绝空响应");
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(new byte[63], request); }, "拒绝 63 字节响应");
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(new byte[65], request); }, "拒绝 65 字节响应");

        int[] positions = new int[] { 0, 1, 2, 3, 4, 5, 6 };
        string[] names = new string[] { "响应 ID", "响应字节 1", "响应字节 2", "版本字节", "序号", "操作码", "索引" };
        for (int i = 0; i < positions.Length; i++)
        {
            int position = positions[i];
            byte[] bad = (byte[])good.Clone();
            bad[position] = (byte)(bad[position] ^ 0x01);
            ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(bad, request); }, "拒绝错误的" + names[i]);
        }

        byte[] rc = (byte[])good.Clone();
        rc[7] = 1;
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(rc, request); }, "拒绝非零 op14 rc");

        byte[] magic = (byte[])good.Clone();
        magic[8] = (byte)'X';
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(magic, request); }, "拒绝非 V14E 固件标识");
        ExpectArgumentExceptionVoid(delegate { V14Protocol.ParseInfo(good, V14Protocol.BuildEnterDfu(7)); }, "拒绝用 op15 请求解析 op14 响应");

        byte[] tag = (byte[])good.Clone();
        tag[12] = (byte)(tag[12] ^ 0x01);
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(tag, request); }, "拒绝错误目标标签");

        byte[] reservedFlag = (byte[])good.Clone();
        reservedFlag[55] = 0x80;
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(reservedFlag, request); }, "拒绝 flags 未定义位");

        byte[] sdkControl = (byte[])good.Clone();
        sdkControl[56] = 0x1F;
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(sdkControl, request); }, "拒绝 SDK 控制字符");

        byte[] sdkHigh = (byte[])good.Clone();
        sdkHigh[56] = 0x80;
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(sdkHigh, request); }, "拒绝 SDK 非 ASCII 字节");

        byte[] sdkAfterNul = (byte[])good.Clone();
        sdkAfterNul[58] = 0;
        sdkAfterNul[59] = (byte)'A';
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(sdkAfterNul, request); }, "拒绝 SDK 终止符后的非零数据");

        byte[] sdkEmpty = (byte[])good.Clone();
        Array.Clear(sdkEmpty, 56, 8);
        ExpectIOExceptionVoid(delegate { V14Protocol.ParseInfo(sdkEmpty, request); }, "拒绝空 SDK 字符串");

        byte[] badDfuRequest = V14Protocol.BuildEnterDfu(2);
        badDfuRequest[8] = (byte)'X';
        ExpectArgumentExceptionVoid(delegate { V14Protocol.ParseEnterDfuReceipt(MakeDfuResponse(V14Protocol.BuildEnterDfu(2), 0), badDfuRequest); }, "op15 回执校验拒绝错误 BSE14DFU 请求");
    }

    private static void TestTargetPolicy()
    {
        Check(TargetPolicy.UsbIdentityMatches(0x1111, 0x0009, 0x0114, "BSE14"), "严格 USB 身份匹配");
        Check(!TargetPolicy.UsbIdentityMatches(0x046D, 0x0009, 0x0114, "BSE14"), "拒绝错误 VID");
        Check(!TargetPolicy.UsbIdentityMatches(0x1111, 0x0008, 0x0114, "BSE14"), "拒绝错误 PID");
        Check(!TargetPolicy.UsbIdentityMatches(0x1111, 0x0009, 0x0800, "BSE14"), "拒绝 HH6666 的 REV 0800");
        Check(!TargetPolicy.UsbIdentityMatches(0x1111, 0x0009, 0x0113, "BSE14"), "拒绝旧板 REV 0113");
        string[] badSerials = new string[] { null, "", "BS11", "bse14", "BSE14 ", "BSE140" };
        for (int i = 0; i < badSerials.Length; i++)
        {
            string serial = badSerials[i];
            Check(!TargetPolicy.UsbIdentityMatches(0x1111, 0x0009, 0x0114, serial), "拒绝非精确序列号 #" + i);
        }

        Check(TargetPolicy.ManagementCapsMatch(0xFF21, 0x0001, 64, 64), "严格 FF21:01 与 64/64 报告匹配");
        Check(!TargetPolicy.ManagementCapsMatch(0xFF22, 0x0001, 64, 64), "拒绝错误 Usage Page");
        Check(!TargetPolicy.ManagementCapsMatch(0xFF21, 0x0002, 64, 64), "拒绝错误 Usage");
        Check(!TargetPolicy.ManagementCapsMatch(0xFF21, 0x0001, 63, 64), "拒绝输入长度非 64");
        Check(!TargetPolicy.ManagementCapsMatch(0xFF21, 0x0001, 64, 65), "拒绝输出长度非 64");

        ExpectIOExceptionVoid(delegate { TargetPolicy.RequireSinglePath(new string[0], "测试："); }, "拒绝零个匹配接口");
        ExpectIOExceptionVoid(delegate { TargetPolicy.RequireSinglePath(new string[] { "a", "b" }, "测试："); }, "拒绝多个匹配接口");
        ExpectIOExceptionVoid(delegate { TargetPolicy.RequireSinglePath(new string[] { "a", "a" }, "测试："); }, "严格拒绝重复路径造成的非唯一结果");
        Check(TargetPolicy.RequireSinglePath(new string[] { "only" }, "测试：") == "only", "恰好一个匹配接口可选中");
    }

    private static void TestDfuPolicy()
    {
        Check(DfuPolicy.CheckFailure(CanonicalInfo()) == null, "标准目标允许进入 DFU");
        Check(DfuPolicy.IsConfirmed("BSE14"), "人工确认精确接受 BSE14");
        Check(!DfuPolicy.IsConfirmed(null), "人工确认拒绝空输入");
        Check(!DfuPolicy.IsConfirmed(""), "人工确认拒绝空字符串");
        Check(!DfuPolicy.IsConfirmed("bse14"), "人工确认区分大小写");
        Check(!DfuPolicy.IsConfirmed(" BSE14 "), "人工确认不忽略额外空白");

        V14Info why = CanonicalInfo();
        why.Flags &= ~V14Spec.FlagDfuAllowed;
        string failure = DfuPolicy.CheckFailure(why);
        Check(failure != null && failure.Contains("bit1"), "bit1 未置位时拒绝 DFU");

        why = CanonicalInfo();
        why.Flags &= ~V14Spec.FlagStandardPartitions;
        Check(DfuPolicy.CheckFailure(why) != null, "标准分区标记缺失时拒绝 DFU");
        why = CanonicalInfo();
        why.CompiledFlashSize = 0x80000u;
        Check(DfuPolicy.CheckFailure(why) != null, "512 KiB 目标拒绝 DFU");
        why = CanonicalInfo();
        why.AppEntry = 0x9011B300u;
        Check(DfuPolicy.CheckFailure(why) != null, "应用入口不是 0x90115300 时拒绝 DFU");

        why = CanonicalInfo();
        why.AppOffset = 0x16000u;
        Check(DfuPolicy.CheckFailure(why) != null, "App 实际偏移不标准时拒绝 DFU");

        why = CanonicalInfo();
        why.AppSize = 0x87000u;
        Check(DfuPolicy.CheckFailure(why) != null, "App 容量不标准时拒绝 DFU");

        why = CanonicalInfo();
        why.FotaOffset = 0xA5000u;
        Check(DfuPolicy.CheckFailure(why) != null, "FOTA 偏移不标准时拒绝 DFU");

        why = CanonicalInfo();
        why.FotaSize = 0x60000u;
        Check(DfuPolicy.CheckFailure(why) != null, "FOTA 容量不标准时拒绝 DFU");

        why = CanonicalInfo();
        why.NvOffset = 0xFC000u;
        Check(DfuPolicy.CheckFailure(why) != null, "NV 偏移不标准时拒绝 DFU");

        why = CanonicalInfo();
        why.NvSize = 0x4000u;
        Check(DfuPolicy.CheckFailure(why) != null, "NV 大小不标准时拒绝 DFU");
    }

    private static void TestWorkflowSimulation()
    {
        ScriptedLink queryLink = new ScriptedLink();
        AddValidInfo(queryLink);
        StringWriter queryOutput = new StringWriter();
        int queryCode = V14Workflow.RunQuery(queryLink, queryOutput);
        Check(queryCode == 0 && queryLink.Requests.Count == 1 && queryLink.VerifyCount == 1, "默认查询流程只发一次 op14 并调用身份复核");
        Check(queryLink.Requests.Count == 1 && BytesEqual(queryLink.Requests[0], 0, V14Protocol.BuildQuery14(1)), "默认查询首帧序号为 1 且布局精确");
        Check(queryOutput.ToString().Contains("V14E") && queryOutput.ToString().Contains("HW64V140"), "默认查询输出模拟报告");

        ScriptedLink wireLink = new ScriptedLink();
        AddValidInfo(wireLink);
        AddValidInfo(wireLink);
        wireLink.Respond(delegate(byte[] request) { return MakeDfuResponse(request, 0); });
        V14Wire wire = new V14Wire(wireLink);
        wire.QueryInfo();
        wire.QueryInfo();
        wire.SendEnterDfuOnce();
        Check(wireLink.Requests.Count == 3, "V14Wire 模拟三次事务");
        Check(wireLink.Requests[0][4] == 1 && wireLink.Requests[1][4] == 2 && wireLink.Requests[2][4] == 3, "序号依次递增 1、2、3");
        Check(BytesEqual(wireLink.Requests[2], 0, V14Protocol.BuildEnterDfu(3)), "第三次事务与 seq=3 的 op15 帧完全一致");

        ScriptedLink successLink = new ScriptedLink();
        AddValidInfo(successLink);
        AddValidInfo(successLink);
        successLink.Respond(delegate(byte[] request) { return MakeDfuResponse(request, 0); });
        StringWriter successOutput = new StringWriter();
        int successCode = V14Workflow.RunEnterDfu(successLink, new StringReader("BSE14\n"), successOutput);
        Check(successCode == 0, "模拟 --enter-dfu 成功退出码为 0");
        Check(successLink.Requests.Count == 3 && CountOp15(successLink) == 1, "模拟 --enter-dfu 仅发送一次 op15");
        Check(successLink.Requests[0][5] == 14 && successLink.Requests[1][5] == 14 && successLink.Requests[2][5] == 15, "确认前后各查一次 op14 后发送 op15");
        Check(successLink.VerifyCount == 2, "模拟流程在初始查询前与确认后各复核一次唯一目标");
        Check(successOutput.ToString().Contains("已收到 op15 成功回执"), "模拟成功时报告收到 op15 回执");

        ScriptedLink cancelLower = new ScriptedLink();
        AddValidInfo(cancelLower);
        StringWriter cancelLowerOutput = new StringWriter();
        int cancelLowerCode = V14Workflow.RunEnterDfu(cancelLower, new StringReader("bse14\n"), cancelLowerOutput);
        Check(cancelLowerCode != 0 && cancelLower.Requests.Count == 1 && CountOp15(cancelLower) == 0, "小写确认取消且不发送 op15");
        Check(cancelLowerOutput.ToString().Contains("已取消"), "取消时输出说明");

        ScriptedLink cancelSpace = new ScriptedLink();
        AddValidInfo(cancelSpace);
        int cancelSpaceCode = V14Workflow.RunEnterDfu(cancelSpace, new StringReader(" BSE14 \n"), new StringWriter());
        Check(cancelSpaceCode != 0 && cancelSpace.Requests.Count == 1 && CountOp15(cancelSpace) == 0, "带空白确认取消且不发送 op15");

        ScriptedLink bit1Link = new ScriptedLink();
        V14Info bit1Info = CanonicalInfo();
        bit1Info.Flags &= ~V14Spec.FlagDfuAllowed;
        bit1Link.Respond(delegate(byte[] request) { return MakeInfoResponse(request, bit1Info, 0); });
        StringWriter bit1Output = new StringWriter();
        ExpectIOExceptionVoid(delegate { V14Workflow.RunEnterDfu(bit1Link, new StringReader("BSE14\n"), bit1Output); }, "bit1 未置位时流程在确认前失败");
        Check(bit1Link.Requests.Count == 1 && CountOp15(bit1Link) == 0 && !bit1Output.ToString().Contains("请人工输入"), "门槛失败时不提示确认也不发送 op15");

        ScriptedLink partitionLink = new ScriptedLink();
        V14Info partitionInfo = CanonicalInfo();
        partitionInfo.FotaOffset = 0xA5000u;
        partitionLink.Respond(delegate(byte[] request) { return MakeInfoResponse(request, partitionInfo, 0); });
        StringWriter partitionOutput = new StringWriter();
        ExpectIOExceptionVoid(delegate { V14Workflow.RunEnterDfu(partitionLink, new StringReader("BSE14\n"), partitionOutput); }, "分区不标准时流程在确认前失败");
        Check(partitionLink.Requests.Count == 1 && CountOp15(partitionLink) == 0 && !partitionOutput.ToString().Contains("请人工输入"), "分区失败时不提示确认也不发送 op15");

        ScriptedLink recheckLink = new ScriptedLink();
        AddValidInfo(recheckLink);
        V14Info wrongMagic = CanonicalInfo();
        wrongMagic.Magic = "V13E";
        recheckLink.Respond(delegate(byte[] request) { return MakeInfoResponse(request, wrongMagic, 0); });
        ExpectIOExceptionVoid(delegate { V14Workflow.RunEnterDfu(recheckLink, new StringReader("BSE14\n"), new StringWriter()); }, "人工确认后复核异常则中止");
        Check(recheckLink.Requests.Count == 2 && CountOp15(recheckLink) == 0, "确认后复核失败时不发送 op15");

        ScriptedLink rejectLink = new ScriptedLink();
        AddValidInfo(rejectLink);
        AddValidInfo(rejectLink);
        rejectLink.Respond(delegate(byte[] request) { return MakeDfuResponse(request, 3); });
        string rejectMessage = ExpectIOException(delegate { V14Workflow.RunEnterDfu(rejectLink, new StringReader("BSE14\n"), new StringWriter()); }, "op15 rc 非零时报错");
        Check(rejectLink.Requests.Count == 3 && CountOp15(rejectLink) == 1, "op15 rc 非零时命令仍只发送一次");
        Check(rejectMessage != null && rejectMessage.Contains("未重试"), "op15 拒绝消息明确未重试");

        ScriptedLink timeoutLink = new ScriptedLink();
        AddValidInfo(timeoutLink);
        AddValidInfo(timeoutLink);
        timeoutLink.Respond(delegate(byte[] request) { throw new IOException("模拟超时"); });
        string timeoutMessage = ExpectIOException(delegate { V14Workflow.RunEnterDfu(timeoutLink, new StringReader("BSE14\n"), new StringWriter()); }, "op15 模拟超时时报错");
        Check(timeoutLink.Requests.Count == 3 && CountOp15(timeoutLink) == 1, "op15 模拟超时后绝不重试");
        Check(timeoutMessage != null && timeoutMessage.Contains("模拟超时") && timeoutMessage.Contains("未重试"), "op15 超时消息保留原因并说明未重试");

        ScriptedLink wrongSeqLink = new ScriptedLink();
        AddValidInfo(wrongSeqLink);
        AddValidInfo(wrongSeqLink);
        wrongSeqLink.Respond(delegate(byte[] request)
        {
            byte[] bad = MakeDfuResponse(request, 0);
            bad[4] = (byte)(bad[4] + 1);
            return bad;
        });
        ExpectIOExceptionVoid(delegate { V14Workflow.RunEnterDfu(wrongSeqLink, new StringReader("BSE14\n"), new StringWriter()); }, "op15 回执序号错误时失败");
        Check(wrongSeqLink.Requests.Count == 3 && CountOp15(wrongSeqLink) == 1, "op15 回执序号错误时也绝不重发");
    }

    internal static int Run()
    {
        checks = 0;
        failures = 0;
        Console.WriteLine("V14Info 静态模拟自检（不访问 USB、串口或任何硬件）");
        TestFrames();
        TestParsingAndFormatting();
        TestProtocolRejections();
        TestTargetPolicy();
        TestDfuPolicy();
        TestWorkflowSimulation();
        if (failures == 0)
        {
            Console.WriteLine("通过：静态模拟自检全部成功，共 " + checks.ToString(CultureInfo.InvariantCulture) + " 项。");
            return 0;
        }
        Console.WriteLine("失败：静态模拟自检共 " + failures.ToString(CultureInfo.InvariantCulture) + " 项失败（总计 " + checks.ToString(CultureInfo.InvariantCulture) + " 项）。");
        return 1;
    }
}

internal static class Program
{
    private static void TryUseUtf8()
    {
        try { Console.OutputEncoding = new UTF8Encoding(false); }
        catch (Exception) { }
    }

    private static void PrintUsage(TextWriter output)
    {
        output.WriteLine("用法：");
        output.WriteLine("  V14Info.exe                 仅查询自制 BS21E v14E 信息");
        output.WriteLine("  V14Info.exe --enter-dfu     严格核对后人工确认，仅发送一次 op15");
        output.WriteLine("  V14Info.exe --self-test     仅运行静态模拟测试，不访问 USB 或串口");
        output.WriteLine("严格限定：VID 1111、PID 0009、USB REV 0114、序列号 BSE14、FF21:01、输入输出各 64 字节，且匹配必须唯一。");
        output.WriteLine("本工具不包含固件文件读取、写入或刷写功能。");
    }

    private static int Main(string[] args)
    {
        TryUseUtf8();
        if (args.Length == 1 && args[0] == "--self-test")
            return SelfTest.Run();

        try
        {
            if (args.Length == 0)
            {
                using (StrictHidLink link = StrictHidLink.Open())
                {
                    return V14Workflow.RunQuery(link, Console.Out);
                }
            }
            if (args.Length == 1 && args[0] == "--enter-dfu")
            {
                using (StrictHidLink link = StrictHidLink.Open())
                {
                    return V14Workflow.RunEnterDfu(link, Console.In, Console.Out);
                }
            }
            PrintUsage(Console.Error);
            return 2;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("失败：" + ex.Message);
            return 1;
        }
    }
}
