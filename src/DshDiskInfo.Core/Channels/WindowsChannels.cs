using DshDiskInfo.Core.Model;
using DshDiskInfo.Core.Parsing;
using DshDiskInfo.Core.Win32;

namespace DshDiskInfo.Core.Channels;

/// <summary>
/// 基础身份记录(通道 1)。WMI 与 IOCTL 直通两个来源共用:<see cref="Source"/> 标记实际来源
/// (写入 data_sources[0]),<see cref="BusType"/>/<see cref="MediaType"/> 为直通形态的总线/介质回退值
/// (WMI 形态下由 MSFT_PhysicalDisk 交叉信息优先)。
/// </summary>
public sealed record Win32DiskDrive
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
    /// <summary>IOCTL 描述符总线类型(STORAGE_BUS_TYPE 显示名);WMI 形态为 ""。</summary>
    public string BusType { get; init; } = "";
    /// <summary>容量为几何对齐近似值(仅非提权且无精确直通源时;NSZE/IDENTIFY/GET_LENGTH 均为精确)。</summary>
    public bool CapacityIsApproximate { get; init; }
    /// <summary>身份来源标识:storage_query_property(IOCTL 直通)或 win32_diskdrive(WMI)。</summary>
    public string Source { get; init; } = "win32_diskdrive";
}

/// <summary>环境不可用(WMI 基础查询被拒/缺失)→ CLI 退出码 3。</summary>
public sealed class ChannelEnvironmentException : Exception
{
    public ChannelEnvironmentException(string message) : base(message) { }
}

public sealed record MsftCounter(IReadOnlyList<Model.SmartAttribute> Attrs, int? Temp, long? Poh, HealthStatus Health);

/// <summary>数据通道抽象:编排器与主流程仅依赖此接口,测试用假件替换。</summary>
public interface ISystemChannels
{
    IReadOnlyList<Win32DiskDrive> QueryDisks();
    IReadOnlyList<PhysicalDiskInfo> QueryPhysicalDisks();
    IReadOnlyList<SmartAttribute>? QueryAtaSmartDirect(int index);
    IReadOnlyList<SmartAttribute>? QueryAtaSmart(string? serial);
    MsftCounter? QueryReliabilityCounters(PhysicalDiskInfo? pd);
    SatIdentity? QuerySatIdentity(int index);
    NvmeSmart? QueryNvmeNative(int index);
    SmartctlSmart? QuerySmartctl(int index, string? customPath);
}

/// <summary>
/// 真实 Windows 通道实现。身份枚举 IOCTL 直通优先(阶段 3),WMI 作交叉补充与回退
/// (WindowsChannels.Wmi.cs);DSK_NO_WMI(AOT 发布形态)下 WMI 通道整体剔除。
/// </summary>
public sealed partial class WindowsChannels : ISystemChannels
{
    private readonly bool _verbose;

    public WindowsChannels(bool verbose = false) { _verbose = verbose; }

    private void V(string msg)
    {
        if (_verbose) Console.Error.WriteLine(msg);
    }

    public IReadOnlyList<Win32DiskDrive> QueryDisks()
    {
        // 身份直通:IOCTL_STORAGE_QUERY_PROPERTY(免 WMI、免提权,AOT 形态的唯一来源)
        var direct = StorageQueryProbe.EnumerateDisks();
        if (direct.Count > 0)
        {
#if !DSK_NO_WMI
            // WMI 独有字段(InterfaceType/Status/PnpDeviceId)交叉补齐,保持与 WMI 形态的输出质量
            CrossFillFromWmi(direct);
#endif
            return direct;
        }
#if DSK_NO_WMI
        // AOT 形态无 WMI 回退;空盘列表按契约属正常输出(退出码 0)
        return direct;
#else
        V("IOCTL 身份直通未枚举到磁盘,回退 WMI Win32_DiskDrive");
        return QueryDisksWmi();
#endif
    }

    public SatIdentity? QuerySatIdentity(int index) => SatProbe.Query(index);

    /// <summary>ATA SMART 直通(SCSI SAT ATA PASS-THROUGH,需管理员;免 WMI,AOT 形态可用)。</summary>
    public IReadOnlyList<SmartAttribute>? QueryAtaSmartDirect(int index)
    {
        byte[]? data = AtaSmartProbe.QuerySmartData(index);
        if (data == null)
        {
            V($"ATA SMART 直通通道失败: PhysicalDrive{index} 未返回属性扇区(非管理员或非 ATA 通道)");
            return null;
        }
        byte[]? thresholds = AtaSmartProbe.QueryThresholds(index);
        return AtaSmartSector.Parse(data, thresholds);
    }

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

#if DSK_NO_WMI
    // AOT 形态:System.Management 在 NativeAOT 运行时崩溃(类型初始化器异常),
    // WMI 三通道整体剔除;SMART 回退链退化为 NVMe 直通 + smartctl
    public IReadOnlyList<PhysicalDiskInfo> QueryPhysicalDisks() => [];
    public IReadOnlyList<SmartAttribute>? QueryAtaSmart(string? serial) => null;
    public MsftCounter? QueryReliabilityCounters(PhysicalDiskInfo? pd) => null;
#endif
}
