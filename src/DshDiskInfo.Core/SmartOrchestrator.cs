using DshDiskInfo.Core.Channels;
using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;
using DshDiskInfo.Core.Parsing;

namespace DshDiskInfo.Core;

public sealed record SmartResult(
    IReadOnlyList<SmartAttribute> Attrs,
    int? Temp,
    long? Poh,
    long? BytesWritten,
    long? BytesRead,
    HealthStatus Health,
    IReadOnlyList<string> Sources,
    string? Error);

/// <summary>
/// 单盘 SMART 编排(通道回退链),移植自 dsh-hardware-info Get-DiskSmart:
/// 虚拟盘短路 → (ATA:root\WMI 原始属性) → (NVMe:原生 IOCTL 直通) → MSFT 计数器 → smartctl。
/// </summary>
public static class SmartOrchestrator
{
    public static SmartResult Collect(
        Win32DiskDrive disk,
        int index,
        string pnp,
        string bus,
        PhysicalDiskInfo? pd,
        bool noSmartctl,
        string? smartctlPath,
        ISystemChannels channels)
    {
        // 虚拟磁盘短路(虚拟盘无真实 SMART,多通道只会全部报错,提前返回友好提示)
        if (SmartRules.IsVirtualDisk(disk.Model, pnp, bus))
        {
            return new SmartResult([], null, null, null, null, HealthStatus.Unknown, [], "虚拟磁盘不支持 S.M.A.R.T. 监控");
        }

        // NVMe 判定(InterfaceType 常报 SCSI,须结合 PNPDeviceID 判断真实总线)
        bool isNvme = bus == "NVMe" || pnp.ToUpperInvariant().Contains("NVME");

        var attrs = new List<SmartAttribute>();
        var sources = new List<string>();
        var msftHealth = HealthStatus.Unknown;

        // ATA/SATA:IOCTL 直通(SCSI SAT ATA PASS-THROUGH,免 WMI、按盘寻址无序列号匹配歧义)
        // → root\WMI 原始属性(直通失败回退)
        if (!isNvme)
        {
            var directAttrs = channels.QueryAtaSmartDirect(index);
            if (directAttrs != null && directAttrs.Count > 0)
            {
                attrs.AddRange(directAttrs);
                sources.Add("ata_pass_through");
            }
            else
            {
                var wmiAttrs = channels.QueryAtaSmart(disk.SerialNumber);
                if (wmiAttrs != null && wmiAttrs.Count > 0)
                {
                    attrs.AddRange(wmiAttrs);
                    sources.Add("wmi_ata_smart");
                }
            }
        }

        // NVMe:优先原生健康日志 IOCTL 直通(含真实通电时间/读写量,免 smartctl)
        if (isNvme && attrs.Count == 0)
        {
            var nvme = channels.QueryNvmeNative(index);
            if (nvme != null && nvme.Attrs.Count > 0)
            {
                attrs.AddRange(nvme.Attrs);
                sources.Add("nvme_ioctl");
            }
        }

        // MSFT 存储可靠性计数器(上述通道失败后的回退)
        if (attrs.Count == 0)
        {
            var msft = channels.QueryReliabilityCounters(pd);
            if (msft != null && msft.Attrs.Count > 0)
            {
                attrs.AddRange(msft.Attrs);
                msftHealth = msft.Health;
                sources.Add("msft_reliability");
            }
        }

        // smartctl 最后回退
        if (attrs.Count == 0 && !noSmartctl)
        {
            var sc = channels.QuerySmartctl(index, smartctlPath);
            if (sc != null && sc.Attrs.Count > 0)
            {
                attrs.AddRange(sc.Attrs);
                sources.Add("smartctl");
            }
        }

        // 指标提取(温度 194/190、上电时间 9、写入 241×512、读取 242×512)
        int? temp = SmartRules.TempFromAttrs(attrs);
        long? poh = SmartRules.ValueFromAttrs(attrs, 9);
        long? bwRaw = SmartRules.ValueFromAttrs(attrs, 241);
        long? brRaw = SmartRules.ValueFromAttrs(attrs, 242);
        long? bw = bwRaw * 512;
        long? br = brRaw * 512;

        // 基础健康(WMI Status OK → Good)
        var baseHealth = HealthStatus.Unknown;
        string status = disk.Status;
        if (status.Equals("OK", StringComparison.OrdinalIgnoreCase)) baseHealth = HealthStatus.Good;
        else if (status.Length > 0) baseHealth = HealthStatus.Warning;

        string? error = null;
        HealthStatus health;
        if (attrs.Count == 0)
        {
            health = baseHealth;
            error = "无法获取 S.M.A.R.T. 数据(直通/WMI/MSFT/smartctl 通道均失败,磁盘可能不支持或需要管理员权限)";
        }
        else
        {
            health = SmartRules.Merge(baseHealth, SmartRules.AssessHealth(attrs));
            health = SmartRules.Merge(health, msftHealth);
        }
        return new SmartResult(attrs, temp, poh, bw, br, health, sources, error);
    }
}
