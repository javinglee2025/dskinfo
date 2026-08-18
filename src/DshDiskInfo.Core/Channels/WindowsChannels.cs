using System.Management;
using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;
using DshDiskInfo.Core.Parsing;
using DshDiskInfo.Core.Win32;

namespace DshDiskInfo.Core.Channels;

/// <summary>Win32_DiskDrive 基础身份(通道 1)。</summary>
public sealed class Win32DiskDrive
{
    public int Index { get; init; }
    public string Model { get; init; } = "";
    public string SerialNumber { get; init; } = "";
    public string FirmwareRevision { get; init; } = "";
    public string InterfaceType { get; init; } = "";
    public string MediaType { get; init; } = "";
    public long Size { get; init; }
    public string Status { get; init; } = "";
    public string PnpDeviceId { get; init; } = "";
}

/// <summary>环境不可用(WMI 基础查询被拒/缺失)→ CLI 退出码 3。</summary>
public sealed class ChannelEnvironmentException : Exception
{
    public ChannelEnvironmentException(string message) : base(message) { }
}

public sealed record MsftCounter(IReadOnlyList<SmartAttribute> Attrs, int? Temp, long? Poh, HealthStatus Health);

/// <summary>数据通道抽象:编排器与主流程仅依赖此接口,测试用假件替换。</summary>
public interface ISystemChannels
{
    IReadOnlyList<Win32DiskDrive> QueryDisks();
    IReadOnlyList<PhysicalDiskInfo> QueryPhysicalDisks();
    IReadOnlyList<SmartAttribute>? QueryAtaSmart(string? serial);
    MsftCounter? QueryReliabilityCounters(PhysicalDiskInfo? pd);
    SatIdentity? QuerySatIdentity(int index);
    NvmeSmart? QueryNvmeNative(int index);
    SmartctlSmart? QuerySmartctl(int index, string? customPath);
}

/// <summary>真实 Windows 通道实现:WMI(System.Management)+ IOCTL 直通 + smartctl。</summary>
public sealed class WindowsChannels : ISystemChannels
{
    private readonly bool _verbose;

    public WindowsChannels(bool verbose = false) { _verbose = verbose; }

    private void V(string msg)
    {
        if (_verbose) Console.Error.WriteLine(msg);
    }

    private static string GetStr(ManagementBaseObject o, string prop)
    {
        try { return o[prop]?.ToString() ?? ""; }
        catch { return ""; }
    }

    private static string? GetStrOrNull(ManagementBaseObject o, string prop)
    {
        try
        {
            var v = o[prop];
            var s = v?.ToString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        catch { return null; }
    }

    // MSFT_PhysicalDisk 的 BusType/MediaType/HealthStatus 在 MOF 里是 ValueMap 字符串:
    // 部分环境返回映射名("NVMe"),部分返回数字("17");统一归一化为 PowerShell 显示名
    private static readonly Dictionary<uint, string> BusTypeNames = new()
    {
        [0] = "Undefined", [1] = "SCSI", [2] = "ATAPI", [3] = "ATA", [4] = "IEEE 1394",
        [5] = "SSA", [6] = "Fibre Channel", [7] = "USB", [8] = "RAID", [9] = "iSCSI",
        [10] = "SAS", [11] = "SATA", [12] = "SD", [13] = "MMC", [14] = "Virtual",
        [15] = "File Backed Virtual", [16] = "Storage Spaces", [17] = "NVMe",
    };

    private static readonly Dictionary<uint, string> MediaTypeNames = new()
    {
        [0] = "Unspecified", [3] = "HDD", [4] = "SSD", [5] = "SCM",
    };

    private static string NormalizeMapped(string? raw, Dictionary<uint, string> names)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        if (uint.TryParse(raw, out uint n) && names.TryGetValue(n, out string? name)) return name;
        return raw;
    }

    public IReadOnlyList<Win32DiskDrive> QueryDisks()
    {
        var list = new List<Win32DiskDrive>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"SELECT * FROM Win32_DiskDrive");
            foreach (ManagementObject mo in searcher.Get())
            using (mo)
            {
                list.Add(new Win32DiskDrive
                {
                    Index = (int)ToUInt64(mo["Index"]),
                    Model = GetStr(mo, "Model"),
                    SerialNumber = GetStr(mo, "SerialNumber"),
                    FirmwareRevision = GetStr(mo, "FirmwareRevision"),
                    InterfaceType = GetStr(mo, "InterfaceType"),
                    MediaType = GetStr(mo, "MediaType"),
                    Size = (long)ToUInt64(mo["Size"]),
                    Status = GetStr(mo, "Status"),
                    PnpDeviceId = GetStr(mo, "PNPDeviceID"),
                });
            }
        }
        catch (Exception ex) when (ex is ManagementException or System.Runtime.InteropServices.COMException)
        {
            throw new ChannelEnvironmentException("WMI Win32_DiskDrive 查询不可用(被沙箱拦截或 WMI 服务缺失): " + ex.Message);
        }
        return list;
    }

    private static ulong ToUInt64(object? v)
    {
        if (v == null) return 0;
        return ulong.TryParse(v.ToString(), out ulong n) ? n : 0;
    }

    public IReadOnlyList<PhysicalDiskInfo> QueryPhysicalDisks()
    {
        var list = new List<PhysicalDiskInfo>();
        try
        {
            var scope = new ManagementScope(@"root\Microsoft\Windows\Storage");
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk"));
            foreach (ManagementObject mo in searcher.Get())
            // 注意:mo 不逐个释放(Raw 保留给 GetStorageReliabilityCounter 调用;每盘一条,量极小,交由 GC)
            {
                list.Add(new PhysicalDiskInfo
                {
                    DeviceNumber = GetStr(mo, "DeviceNumber"),
                    SerialNumber = GetStr(mo, "SerialNumber"),
                    AdapterSerialNumber = GetStrOrNull(mo, "AdapterSerialNumber"),
                    FruId = GetStrOrNull(mo, "FruId"),
                    BusType = NormalizeMapped(GetStr(mo, "BusType"), BusTypeNames),
                    MediaType = NormalizeMapped(GetStr(mo, "MediaType"), MediaTypeNames),
                    FriendlyName = GetStr(mo, "FriendlyName"),
                    HealthStatusRaw = GetStr(mo, "HealthStatus"),
                    Raw = mo,
                });
            }
        }
        catch (Exception ex)
        {
            V("MSFT_PhysicalDisk 不可用(可能需要管理员权限或存储类缺失): " + ex.Message);
        }
        return list;
    }

    public IReadOnlyList<SmartAttribute>? QueryAtaSmart(string? serial)
    {
        try
        {
            var scope = new ManagementScope(@"root\wmi");
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSStorageDriver_ATAPISmartData"));
            var entries = searcher.Get();
            byte[]? chosen = null;
            string chosenInst = "";
            foreach (ManagementObject e in entries)
            using (e)
            {
                if (e["VendorSpecific"] is not byte[] bytes || bytes.Length < 512) continue;
                if (chosen == null)
                {
                    chosen = bytes;
                    chosenInst = GetStr(e, "InstanceName");
                }
                if (!string.IsNullOrEmpty(serial))
                {
                    string inst = GetStr(e, "InstanceName");
                    if (inst.Length > 0 && inst.ToUpperInvariant().Contains(serial.ToUpperInvariant()))
                    {
                        chosen = bytes;
                        chosenInst = inst;
                        break;
                    }
                }
            }
            if (chosen == null) return null;

            // 阈值表:与 VendorSpecific 布局一致,按 InstanceName 对齐,仅一条时直接采用
            byte[]? thBytes = null;
            using var tSearcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSStorageDriver_ATAPISmartThresholds"));
            var tArr = tSearcher.Get();
            foreach (ManagementObject t in tArr)
            using (t)
            {
                string tInst = GetStr(t, "InstanceName");
                bool match = tArr.Count == 1 || tInst == chosenInst;
                if (match)
                {
                    thBytes = t["Thresholds"] as byte[];
                    break;
                }
            }
            return AtaSmartSector.Parse(chosen, thBytes);
        }
        catch (Exception ex)
        {
            V("root\\WMI ATA SMART 通道失败: " + ex.Message);
            return null;
        }
    }

    public MsftCounter? QueryReliabilityCounters(PhysicalDiskInfo? pd)
    {
        if (pd?.Raw is not ManagementObject mo) return null;
        try
        {
            using var outParams = mo.InvokeMethod("GetStorageReliabilityCounter", null, options: null);
            object? raw = outParams?["ReliabilityCounter"];
            ManagementBaseObject? counter = raw switch
            {
                ManagementBaseObject o => o,
                ManagementBaseObject[] arr when arr.Length > 0 => arr[0],
                _ => null,
            };
            if (counter == null) return null;

            // 字段缺失(null)时跳过对应属性,避免 null 强转为 0 造成「新盘/零磨损」假象
            var attrs = new List<SmartAttribute>();
            int? temp = null;
            long? poh = null;

            ulong? t = GetUlong(counter, "Temperature");
            if (t != null)
            {
                long tv = (long)t.Value;
                if (tv >= 250 && tv <= 400) tv -= 273; // 部分驱动按 Kelvin 上报
                if (tv >= 1 && tv <= 120)
                {
                    temp = (int)tv;
                    attrs.Add(new SmartAttribute(194, "温度", tv, 100, 100, 0, false, "Good"));
                }
            }
            ulong? powerOn = GetUlong(counter, "PowerOnHours");
            if (powerOn != null && powerOn >= 0)
            {
                poh = (long)powerOn.Value;
                attrs.Add(new SmartAttribute(9, "上电累计时间", poh.Value, 100, 100, 0, false, "Good"));
            }
            ulong? wearU = GetUlong(counter, "Wear");
            if (wearU != null)
            {
                long wear = (long)wearU.Value;
                int wearCur = wear > 100 ? 0 : (int)(100 - wear);
                string wearStatus = wear >= 100 ? "Bad" : wear >= 90 ? "Warning" : "Good";
                attrs.Add(new SmartAttribute(252, "已用寿命百分比", wear, wearCur, wearCur, 90, true, wearStatus));
            }
            ulong? readErr = GetUlong(counter, "ReadErrorsTotal");
            ulong? writeErr = GetUlong(counter, "WriteErrorsTotal");
            if (readErr != null || writeErr != null)
            {
                long totalErr = (long)((readErr ?? 0) + (writeErr ?? 0));
                int errCurrent = totalErr == 0 ? 100 : 0;
                string errStatus = totalErr > 0 ? "Warning" : "Good";
                attrs.Add(new SmartAttribute(255, "读写错误总计", totalErr, errCurrent, errCurrent, 1, true, errStatus));
            }

            // MSFT_PhysicalDisk.HealthStatus:0=Healthy 1=Warning 2=Unhealthy;字符串与数字两种形态都兼容
            var health = HealthStatus.Unknown;
            string hs = pd.HealthStatusRaw;
            if (hs == "Healthy") health = HealthStatus.Good;
            else if (hs == "Warning") health = HealthStatus.Warning;
            else if (hs == "Unhealthy") health = HealthStatus.Bad;
            else if (long.TryParse(hs, out long hn))
            {
                if (hn == 0) health = HealthStatus.Good;
                else if (hn == 1) health = HealthStatus.Warning;
                else if (hn == 2) health = HealthStatus.Bad;
            }
            return new MsftCounter(attrs, temp, poh, health);
        }
        catch (Exception ex)
        {
            V("MSFT 存储可靠性计数器通道失败(通常需要管理员): " + ex.Message);
            return null;
        }
    }

    private static ulong? GetUlong(ManagementBaseObject o, string prop)
    {
        try
        {
            var v = o[prop];
            if (v == null) return null;
            return ulong.TryParse(v.ToString(), out ulong n) ? n : null;
        }
        catch { return null; }
    }

    public SatIdentity? QuerySatIdentity(int index) => SatProbe.Query(index);

    public NvmeSmart? QueryNvmeNative(int index)
    {
        byte[]? log = NvmeProbe.QueryHealthLog((uint)index);
        if (log == null)
        {
            V($"NVMe 原生健康日志通道失败: PhysicalDrive{index} IOCTL 未返回数据");
            return null;
        }
        return NvmeLogParser.Parse(log);
    }

    public SmartctlSmart? QuerySmartctl(int index, string? customPath) => SmartctlChannel.Get(index, customPath);
}
