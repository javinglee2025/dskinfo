using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;
using Xunit;

namespace DshDiskInfo.Core.Tests;

public class SmartRulesTests
{
    [Theory]
    [InlineData(100, 36, "Good")]     // 100 > 36+10
    [InlineData(46, 36, "Warning")]   // ≤ 阈值+10 且 > 阈值
    [InlineData(36, 36, "Bad")]       // 阈值>0 且 ≤ 阈值
    [InlineData(10, 0, "Warning")]    // 阈值 0:仅按 +10 判 Warning
    [InlineData(11, 0, "Good")]
    [InlineData(0, 0, "Warning")]
    public void GetAttrStatus_Boundaries(int current, int threshold, string expected)
    {
        Assert.Equal(expected, SmartRules.GetAttrStatus(current, threshold));
    }

    [Fact]
    public void Merge_TakesWorst()
    {
        Assert.Equal(HealthStatus.Bad, SmartRules.Merge(HealthStatus.Bad, HealthStatus.Good));
        Assert.Equal(HealthStatus.Warning, SmartRules.Merge(HealthStatus.Good, HealthStatus.Warning));
        Assert.Equal(HealthStatus.Good, SmartRules.Merge(HealthStatus.Good, HealthStatus.Unknown));
        Assert.Equal(HealthStatus.Good, SmartRules.Merge(HealthStatus.Unknown, HealthStatus.Good));
        Assert.Equal(HealthStatus.Unknown, SmartRules.Merge(HealthStatus.Unknown, HealthStatus.Unknown));
        Assert.Equal(HealthStatus.Bad, SmartRules.Merge(HealthStatus.Warning, HealthStatus.Bad));
    }

    private static SmartAttribute A(int id, long raw, string status, bool critical, int threshold = 0) =>
        new(id, "n", raw, 100, 100, threshold, critical, status);

    [Fact]
    public void AssessHealth_CriticalBad_IsBad()
    {
        var attrs = new List<SmartAttribute> { A(5, 12, "Bad", true), A(194, 30, "Good", false) };
        Assert.Equal(HealthStatus.Bad, SmartRules.AssessHealth(attrs));
    }

    [Fact]
    public void AssessHealth_NonCriticalBad_IsWarningOnly()
    {
        var attrs = new List<SmartAttribute> { A(200, 5, "Bad", false) };
        Assert.Equal(HealthStatus.Warning, SmartRules.AssessHealth(attrs));
    }

    [Theory]
    [InlineData(55, HealthStatus.Warning)]   // ≥55 → Warning
    [InlineData(60, HealthStatus.Bad)]       // ≥ 阈值+5 → Bad
    [InlineData(54, HealthStatus.Good)]
    [InlineData(58, HealthStatus.Warning)]   // 55 ≤ 58 < 60 → Warning
    public void AssessHealth_TemperatureThresholds(int tempC, HealthStatus expected)
    {
        var attrs = new List<SmartAttribute> { A(194, tempC, "Good", false) };
        Assert.Equal(expected, SmartRules.AssessHealth(attrs));
    }

    [Fact]
    public void AssessHealth_TemperatureUsesAttrThreshold_WhenPositive()
    {
        // 属性自带阈值 50(>0 优先于缺省 55):52 ≥ 50 → Warning
        var attrs = new List<SmartAttribute> { A(194, 52, "Good", false, threshold: 50) };
        Assert.Equal(HealthStatus.Warning, SmartRules.AssessHealth(attrs));
    }

    [Fact]
    public void AssessHealth_Empty_IsUnknown_AllGood_IsGood()
    {
        Assert.Equal(HealthStatus.Unknown, SmartRules.AssessHealth([]));
        var attrs = new List<SmartAttribute> { A(194, 30, "Good", false), A(9, 1000, "Good", false) };
        Assert.Equal(HealthStatus.Good, SmartRules.AssessHealth(attrs));
    }

    [Fact]
    public void TempFromAttrs_ValidWindow_AndFallback()
    {
        var attrs = new List<SmartAttribute> { A(194, 200, "Good", false), A(190, 30, "Good", false) };
        Assert.Equal(30, SmartRules.TempFromAttrs(attrs));           // 194 低字节 200 无效 → 取 190
        Assert.Null(SmartRules.TempFromAttrs(new List<SmartAttribute> { A(9, 1, "Good", false) }));
    }

    [Fact]
    public void ValueFromAttrs_FindsId()
    {
        var attrs = new List<SmartAttribute> { A(9, 1234, "Good", false), A(241, 5678, "Good", false) };
        Assert.Equal(5678, SmartRules.ValueFromAttrs(attrs, 241));
        Assert.Null(SmartRules.ValueFromAttrs(attrs, 240));
    }

    [Theory]
    [InlineData(5, "重分配扇区计数")]
    [InlineData(194, "温度")]
    [InlineData(172, "厂商特定")]      // 170..254 未知名
    [InlineData(99, "未知属性(99)")]
    public void GetAttrName_Mapping(int id, string expected)
    {
        Assert.Equal(expected, SmartRules.GetAttrName(id));
    }

    [Fact]
    public void CriticalAttrSet()
    {
        foreach (int id in new[] { 5, 187, 196, 197, 198, 177, 178, 179, 231, 233 })
            Assert.True(SmartRules.IsCriticalAttr(id));
        Assert.False(SmartRules.IsCriticalAttr(200));
        Assert.False(SmartRules.IsCriticalAttr(194));
    }

    [Fact]
    public void VirtualDiskDetection()
    {
        Assert.True(SmartRules.IsVirtualDisk("VMware Virtual disk", "PCI\\XXXX", "SAS"));
        Assert.True(SmartRules.IsVirtualDisk("XX虚拟盘", "", ""));
        Assert.True(SmartRules.IsVirtualDisk("Any", "SWD\\DEVENV", ""));
        Assert.True(SmartRules.IsVirtualDisk("Any", "PCI\\VIRTUAL_DISK", ""));
        Assert.True(SmartRules.IsVirtualDisk("Any", "PCI\\XXXX", "File Backed Virtual"));
        Assert.False(SmartRules.IsVirtualDisk("Samsung SSD 990", "PCI\\VEN_144D", "NVMe"));
    }
}
