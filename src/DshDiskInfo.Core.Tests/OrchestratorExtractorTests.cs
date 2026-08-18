using DshDiskInfo.Core;
using DshDiskInfo.Core.Channels;
using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;
using DshDiskInfo.Core.Parsing;
using DshDiskInfo.Core.Win32;
using Xunit;

namespace DshDiskInfo.Core.Tests;

/// <summary>假通道:预置各通道返回值,并记录调用情况以验证回退链顺序。</summary>
sealed class FakeChannels : ISystemChannels
{
    public List<Win32DiskDrive> Disks { get; set; } = [];
    public List<PhysicalDiskInfo> Pds { get; set; } = [];
    public IReadOnlyList<SmartAttribute>? AtaDirectResult { get; set; }
    public IReadOnlyList<SmartAttribute>? AtaResult { get; set; }
    public NvmeSmart? NvmeResult { get; set; }
    public MsftCounter? MsftResult { get; set; }
    public SmartctlSmart? SmartctlResult { get; set; }
    public SatIdentity? SatResult { get; set; }

    public List<string> Calls { get; } = [];

    public IReadOnlyList<Win32DiskDrive> QueryDisks() { Calls.Add("disks"); return Disks; }
    public IReadOnlyList<PhysicalDiskInfo> QueryPhysicalDisks() { Calls.Add("pds"); return Pds; }
    public IReadOnlyList<SmartAttribute>? QueryAtaSmartDirect(int index) { Calls.Add("ataDirect"); return AtaDirectResult; }
    public IReadOnlyList<SmartAttribute>? QueryAtaSmart(string? serial) { Calls.Add("ata"); return AtaResult; }
    public MsftCounter? QueryReliabilityCounters(PhysicalDiskInfo? pd) { Calls.Add("msft"); return MsftResult; }
    public SatIdentity? QuerySatIdentity(int index) { Calls.Add("sat"); return SatResult; }
    public NvmeSmart? QueryNvmeNative(int index) { Calls.Add("nvme"); return NvmeResult; }
    public SmartctlSmart? QuerySmartctl(int index, string? customPath) { Calls.Add("smartctl"); return SmartctlResult; }
}

public class OrchestratorTests
{
    private static readonly Win32DiskDrive NvmeDisk = new()
    {
        Index = 0,
        Model = "Samsung SSD 990 PRO",
        SerialNumber = "S6XPNJ0R123456",
        FirmwareRevision = "1B2QGXA7",
        InterfaceType = "SCSI",
        MediaType = "",
        Size = 2_000_398_934_016,
        Status = "OK",
        PnpDeviceId = @"PCI\VEN_144D&DEV_A808_NVME",
    };

    private static readonly Win32DiskDrive AtaDisk = new()
    {
        Index = 1,
        Model = "WDC WD10EZEX",
        SerialNumber = "WD-WCC12345678",
        FirmwareRevision = "01.01A01",
        InterfaceType = "IDE",
        MediaType = "Fixed hard disk media",
        Size = 1_000_204_886_016,
        Status = "OK",
        PnpDeviceId = @"IDE\DISKWD10EZEX",
    };

    private static List<SmartAttribute> Attrs(params SmartAttribute[] attrs) => [.. attrs];

    private static SmartAttribute Attr(int id, long raw, string status = "Good", bool critical = false, int threshold = 0) =>
        new(id, "n", raw, 100, 100, threshold, critical, status);

    [Fact]
    public void VirtualDisk_ShortCircuitsWithFriendlyError()
    {
        var ch = new FakeChannels();
        var r = SmartOrchestrator.Collect(
            new Win32DiskDrive { Index = 0, Model = "VMware Virtual disk", Status = "OK", PnpDeviceId = @"PCI\VMWARE" },
            0, @"PCI\VMWARE", "SAS", null, noSmartctl: false, null, ch);
        Assert.Equal("虚拟磁盘不支持 S.M.A.R.T. 监控", r.Error);
        Assert.Empty(r.Attrs);
        Assert.Empty(r.Sources);
        Assert.DoesNotContain("ata", ch.Calls);
        Assert.DoesNotContain("nvme", ch.Calls);
    }

    [Fact]
    public void NvmeDisk_SkipsAtaChannel_UsesNvmeIoctl()
    {
        var ch = new FakeChannels
        {
            NvmeResult = new NvmeSmart(
                Attrs(Attr(250, 0), Attr(252, 3), Attr(194, 30), Attr(9, 6000), Attr(241, 1000), Attr(242, 2000)), 30, 6000, HealthStatus.Unknown),
        };
        var r = SmartOrchestrator.Collect(NvmeDisk, 0, NvmeDisk.PnpDeviceId, "NVMe", null, noSmartctl: true, null, ch);
        Assert.DoesNotContain("ata", ch.Calls);
        Assert.Contains("nvme", ch.Calls);
        Assert.Equal(["nvme_ioctl"], r.Sources.ToArray());
        // 指标提取:attr241×512 / attr242×512 / attr9 / 温度
        Assert.Equal(512_000, r.BytesWritten);
        Assert.Equal(1_024_000, r.BytesRead);
        Assert.Equal(6000, r.Poh);
        Assert.Equal(30, r.Temp);
        Assert.Equal(HealthStatus.Good, r.Health); // Status OK + 属性全 Good
    }

    [Fact]
    public void AtaDisk_DirectPassthroughFirst_WmiNotCalled()
    {
        var ch = new FakeChannels { AtaDirectResult = Attrs(Attr(5, 0), Attr(194, 36)) };
        var r = SmartOrchestrator.Collect(AtaDisk, 1, AtaDisk.PnpDeviceId, "SATA", null, noSmartctl: true, null, ch);
        Assert.Equal(["ata_pass_through"], r.Sources.ToArray());
        Assert.Contains("ataDirect", ch.Calls);
        Assert.DoesNotContain("ata", ch.Calls); // 直通命中后不再走 WMI
        Assert.Equal(36, r.Temp);
    }

    [Fact]
    public void AtaDisk_DirectFails_FallsBackToWmi()
    {
        var ch = new FakeChannels { AtaDirectResult = null, AtaResult = Attrs(Attr(194, 35)) };
        var r = SmartOrchestrator.Collect(AtaDisk, 1, AtaDisk.PnpDeviceId, "SATA", null, noSmartctl: true, null, ch);
        Assert.Contains("ataDirect", ch.Calls);
        Assert.Contains("ata", ch.Calls);
        Assert.Equal(["wmi_ata_smart"], r.Sources.ToArray());
    }

    [Fact]
    public void AtaDisk_UsesWmiAtaChannel()
    {
        var ch = new FakeChannels { AtaResult = Attrs(Attr(5, 0), Attr(194, 35)) };
        var r = SmartOrchestrator.Collect(AtaDisk, 1, AtaDisk.PnpDeviceId, "SATA", null, noSmartctl: true, null, ch);
        Assert.Contains("ata", ch.Calls);
        Assert.DoesNotContain("nvme", ch.Calls);
        Assert.Equal(["wmi_ata_smart"], r.Sources.ToArray());
        Assert.Equal(35, r.Temp);
    }

    [Fact]
    public void FallbackChain_AtaFails_GoesMsft_ThenSmartctl()
    {
        var ch = new FakeChannels
        {
            AtaResult = [],
            MsftResult = new MsftCounter(Attrs(Attr(9, 100)), 40, 100, HealthStatus.Warning),
        };
        var r = SmartOrchestrator.Collect(AtaDisk, 1, AtaDisk.PnpDeviceId, "SATA", null, noSmartctl: false, null, ch);
        Assert.Equal(["msft_reliability"], r.Sources.ToArray());
        // MSFT 健康参与合并:OK(Good) + 属性 Good + MSFT Warning → Warning
        Assert.Equal(HealthStatus.Warning, r.Health);

        // MSFT 也失败 → smartctl;no-smartctl 时 → 错误提示
        ch.MsftResult = null;
        ch.SmartctlResult = new SmartctlSmart(Attrs(Attr(9, 500)), null, 500);
        var r2 = SmartOrchestrator.Collect(AtaDisk, 1, AtaDisk.PnpDeviceId, "SATA", null, noSmartctl: false, null, ch);
        Assert.Equal(["smartctl"], r2.Sources.ToArray());

        var r3 = SmartOrchestrator.Collect(AtaDisk, 1, AtaDisk.PnpDeviceId, "SATA", null, noSmartctl: true, null, ch);
        Assert.Null(r3.Sources.FirstOrDefault());
        Assert.Empty(r3.Sources);
        Assert.Equal("无法获取 S.M.A.R.T. 数据(直通/WMI/MSFT/smartctl 通道均失败,磁盘可能不支持或需要管理员权限)", r3.Error);
        Assert.Equal(HealthStatus.Good, r3.Health); // Status OK → Good
        Assert.Contains("smartctl", ch.Calls);      // 上一次调用记录仍在
    }

    [Fact]
    public void CriticalAttrBad_MarksDiskBad()
    {
        var ch = new FakeChannels
        {
            NvmeResult = new NvmeSmart(Attrs(Attr(5, 100, "Bad", critical: true, threshold: 36)), null, null, HealthStatus.Unknown),
        };
        var r = SmartOrchestrator.Collect(NvmeDisk, 0, NvmeDisk.PnpDeviceId, "NVMe", null, true, null, ch);
        Assert.Equal(HealthStatus.Bad, r.Health);
    }
}

public class ExtractorTests
{
    [Fact]
    public void BasicMode_HealthFromWmiStatus_NoSmartChannels()
    {
        var ch = new FakeChannels
        {
            Disks = [new Win32DiskDrive { Index = 0, Model = "M", SerialNumber = "S", FirmwareRevision = "F", InterfaceType = "SCSI", MediaType = "Fixed", Size = 123, Status = "OK", PnpDeviceId = @"PCI\X" }],
        };
        var disks = new DiskInfoExtractor(ch).Extract(new ExtractOptions([], Basic: true, NoSmartctl: false, null));
        var d = Assert.Single(disks);
        Assert.Equal("Good", d.HealthStatus);
        Assert.Empty(d.Attributes);
        Assert.Equal(["win32_diskdrive"], d.DataSources.ToArray());
        Assert.Null(d.Error);
        Assert.False(d.FailurePredicted);
        Assert.DoesNotContain("ata", ch.Calls);
        Assert.DoesNotContain("nvme", ch.Calls);
        Assert.DoesNotContain("sat", ch.Calls);
    }

    [Fact]
    public void UsbDisk_FullMode_SatIdentityOverridesModelSerial()
    {
        var ch = new FakeChannels
        {
            Disks = [new Win32DiskDrive { Index = 2, Model = "USB3.0 storage USB Device", SerialNumber = "BRIDGE123", FirmwareRevision = "1.00", InterfaceType = "USB", MediaType = "External", Size = 999, Status = "OK", PnpDeviceId = @"USBSTOR\X" }],
            SatResult = new SatIdentity("WDC WD10EZEX", "WD-WCC12345678", "01.01A01"),
        };
        var disks = new DiskInfoExtractor(ch).Extract(new ExtractOptions([], Basic: false, NoSmartctl: true, null));
        var d = Assert.Single(disks);
        Assert.Equal("WDC WD10EZEX", d.Model);
        Assert.Equal("WD-WCC12345678", d.SerialNumber);
        Assert.Equal("01.01A01", d.FirmwareRevision);
        Assert.Equal("scsi_sat_passthrough", d.DataSources.Last());
        Assert.Contains("win32_diskdrive", d.DataSources);
    }

    [Fact]
    public void FilterByDriveIndex_AndSortedByIndex()
    {
        var ch = new FakeChannels
        {
            Disks =
            [
                new Win32DiskDrive { Index = 3, Model = "C", SerialNumber = "s3", FirmwareRevision = "f", InterfaceType = "SCSI", MediaType = "m", Size = 3, Status = "OK", PnpDeviceId = @"PCI\3" },
                new Win32DiskDrive { Index = 1, Model = "A", SerialNumber = "s1", FirmwareRevision = "f", InterfaceType = "SCSI", MediaType = "m", Size = 1, Status = "OK", PnpDeviceId = @"PCI\1" },
            ],
        };
        var disks = new DiskInfoExtractor(ch).Extract(new ExtractOptions([3], Basic: true, NoSmartctl: false, null));
        var d = Assert.Single(disks);
        Assert.Equal(3, d.Index);
        Assert.Equal(@"\\.\PhysicalDrive3", d.DeviceId);

        var all = new DiskInfoExtractor(ch).Extract(new ExtractOptions([], Basic: true, NoSmartctl: false, null));
        Assert.Equal([1, 3], all.Select(x => x.Index).ToArray());
    }

    [Fact]
    public void SerialResolution_UsesPhysicalDiskCrossInfo()
    {
        var ch = new FakeChannels
        {
            Disks = [new Win32DiskDrive { Index = 0, Model = "Samsung SSD 990", SerialNumber = "NGUIDDEADBEEF", FirmwareRevision = "F", InterfaceType = "SCSI", MediaType = "m", Size = 1, Status = "OK", PnpDeviceId = @"PCI\NVME" }],
            Pds = [new PhysicalDiskInfo { DeviceNumber = "0", SerialNumber = "S5H9NX0R123456", BusType = "NVMe", MediaType = "SSD" }],
        };
        var disks = new DiskInfoExtractor(ch).Extract(new ExtractOptions([], Basic: true, NoSmartctl: false, null));
        var d = Assert.Single(disks);
        Assert.Equal("S5H9NX0R123456", d.SerialNumber);
        Assert.Equal("NVMe", d.BusType);
        Assert.Equal("SSD", d.MediaType);
    }

    [Fact]
    public void MediaFallback_ToWin32MediaType()
    {
        var ch = new FakeChannels
        {
            Disks = [new Win32DiskDrive { Index = 0, Model = "M", SerialNumber = "S", FirmwareRevision = "F", InterfaceType = "IDE", MediaType = "Fixed hard disk media", Size = 1, Status = "OK", PnpDeviceId = @"IDE\X" }],
        };
        var disks = new DiskInfoExtractor(ch).Extract(new ExtractOptions([], Basic: true, NoSmartctl: false, null));
        Assert.Equal("Fixed hard disk media", Assert.Single(disks).MediaType);
    }

    [Fact]
    public void NoMatchingDisks_ReturnsEmptyList()
    {
        var ch = new FakeChannels { Disks = [] };
        Assert.Empty(new DiskInfoExtractor(ch).Extract(new ExtractOptions([], true, false, null)));
    }
}
