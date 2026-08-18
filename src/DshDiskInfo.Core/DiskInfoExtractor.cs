using DshDiskInfo.Core.Channels;
using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;
using DshDiskInfo.Core.Parsing;
using DshDiskInfo.Core.Win32;

namespace DshDiskInfo.Core;

public sealed record ExtractOptions(int[] DriveIndexes, bool Basic, bool NoSmartctl, string? SmartctlPath);

/// <summary>主流程,移植自 dsh-hardware-info 主流程段:枚举 → 交叉匹配 → 序列号修正 → USB SAT → SMART 编排 → 组装。</summary>
public sealed class DiskInfoExtractor(ISystemChannels channels)
{
    public List<DiskInfo> Extract(ExtractOptions options)
    {
        var disks = channels.QueryDisks();
        IEnumerable<Win32DiskDrive> filtered = disks;
        if (options.DriveIndexes.Length > 0)
        {
            filtered = disks.Where(d => options.DriveIndexes.Contains(d.Index));
        }
        var wmiDisks = filtered.ToList();
        if (wmiDisks.Count == 0) return [];

        // MSFT_PhysicalDisk 交叉信息(总线/介质类型;按盘号/序列号/型号回退匹配)
        var pdList = channels.QueryPhysicalDisks();

        var result = new List<DiskInfo>();
        foreach (var d in wmiDisks)
        {
            int index = d.Index;
            string model = d.Model;
            string serialRaw = d.SerialNumber;
            var pd = SerialParsing.FindPhysicalDiskFor(index, serialRaw, model, pdList);
            string serial = SerialParsing.ResolveDiskSerial(serialRaw, pd);
            // 总线/介质:MSFT_PhysicalDisk 交叉信息优先,直通形态回退 IOCTL 描述符值
            string bus = pd?.BusType is { Length: > 0 } pb ? pb : d.BusType;
            string media = pd?.MediaType is { Length: > 0 } pm ? pm : d.MediaType;

            // USB 桥接盘:WMI 只报桥芯片信息,完整模式下尝试 SAT 直通取桥后真实盘体身份
            // (--basic 契约「无需管理员」故跳过;非管理员时通道自动返回 null)
            SatIdentity? sat = null;
            if (!options.Basic && (d.InterfaceType == "USB" || bus == "USB"))
            {
                sat = channels.QuerySatIdentity(index);
                if (sat != null)
                {
                    Console.Error.WriteLine($"IDENTITY: PhysicalDrive{index} USB 桥 SAT 直通命中真实盘体 model={sat.Model} serial={sat.Serial} fw={sat.Fw}");
                    model = sat.Model;
                    serial = sat.Serial;
                }
            }

            SmartResult smart;
            if (!options.Basic)
            {
                smart = SmartOrchestrator.Collect(d, index, d.PnpDeviceId, bus, pd, options.NoSmartctl, options.SmartctlPath, channels);
            }
            else
            {
                var health = HealthStatus.Unknown;
                if (d.Status.Equals("OK", StringComparison.OrdinalIgnoreCase)) health = HealthStatus.Good;
                else if (d.Status.Length > 0) health = HealthStatus.Warning;
                smart = new SmartResult([], null, null, null, null, health, [], null);
            }

            var sources = new List<string> { d.Source };
            sources.AddRange(smart.Sources);
            if (sat != null) sources.Add("scsi_sat_passthrough");

            result.Add(new DiskInfo(
                DeviceId: $@"\\.\PhysicalDrive{index}",
                Index: index,
                Model: model,
                SerialNumber: serial,
                FirmwareRevision: sat?.Fw is { Length: > 0 } fw ? fw : d.FirmwareRevision,
                InterfaceType: d.InterfaceType,
                BusType: bus,
                MediaType: media,
                CapacityBytes: d.Size,
                HealthStatus: HealthStatusText.ToContract(smart.Health),
                TemperatureCelsius: smart.Temp,
                PowerOnHours: smart.Poh,
                TotalBytesWritten: smart.BytesWritten,
                TotalBytesRead: smart.BytesRead,
                Attributes: smart.Attrs,
                FailurePredicted: smart.Health == HealthStatus.Bad,
                IsVirtualDisk: SmartRules.IsVirtualDisk(model, d.PnpDeviceId, bus),
                DataSources: sources,
                Error: smart.Error));
        }
        return result.OrderBy(x => x.Index).ToList();
    }
}
