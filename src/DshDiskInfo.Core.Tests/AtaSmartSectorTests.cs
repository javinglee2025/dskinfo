using DshDiskInfo.Core.Parsing;
using Xunit;

namespace DshDiskInfo.Core.Tests;

public class AtaSmartSectorTests
{
    private static (byte[] Sector, byte[] Thresholds) Build()
    {
        var sector = new byte[512];
        sector[0] = 0x01; // 版本号(前 2 字节)
        // 记录 0:属性 5,raw = 12345 (0x3039)
        sector[2] = 5;
        sector[2 + 3] = 100;
        sector[2 + 4] = 50;
        sector[2 + 5] = 0x39;
        sector[2 + 6] = 0x30;
        // 记录 1:属性 194,raw 低字节 42
        sector[2 + 12] = 194;
        sector[2 + 12 + 3] = 200;
        sector[2 + 12 + 4] = 200;
        sector[2 + 12 + 5] = 42;
        // 记录 2:属性 9,raw = 77777 (0x12FD1,跨 3 字节)
        sector[2 + 24] = 9;
        sector[2 + 24 + 3] = 90;
        sector[2 + 24 + 4] = 90;
        sector[2 + 24 + 5] = 0xD1;
        sector[2 + 24 + 6] = 0x2F;
        sector[2 + 24 + 7] = 0x01;

        var thresholds = new byte[512];
        thresholds[2 + 0 * 12 + 1] = 36;   // 记录 0(属性 5)阈值
        thresholds[2 + 1 * 12 + 1] = 0;    // 记录 1(属性 194)阈值 0
        thresholds[2 + 2 * 12 + 1] = 10;   // 记录 2(属性 9)阈值
        return (sector, thresholds);
    }

    [Fact]
    public void Parse_ExtractsIdCurrentWorstRawAndAlignedThresholds()
    {
        var (sector, thresholds) = Build();
        var attrs = AtaSmartSector.Parse(sector, thresholds);

        Assert.Equal(3, attrs.Count);
        var a5 = attrs[0];
        Assert.Equal(5, a5.Id);
        Assert.Equal("重分配扇区计数", a5.Name);
        Assert.Equal(12345, a5.RawValue);
        Assert.Equal(100, a5.Current);
        Assert.Equal(50, a5.Worst);
        Assert.Equal(36, a5.Threshold);
        Assert.True(a5.IsCritical);
        Assert.Equal("Good", a5.Status); // 100 > 36+10

        var a194 = attrs[1];
        Assert.Equal(194, a194.Id);
        Assert.Equal(42, a194.RawValue);
        Assert.Equal(0, a194.Threshold);
        Assert.Equal("Good", a194.Status); // 200 > 10

        var a9 = attrs[2];
        Assert.Equal(77777, a9.RawValue);
        Assert.Equal(10, a9.Threshold);
        Assert.Equal("Good", a9.Status); // 90 > 10+10
    }

    [Fact]
    public void Parse_SkipsZeroIdRecords()
    {
        var (sector, _) = Build();
        sector[2] = 0; // 记录 0 id 置 0
        var attrs = AtaSmartSector.Parse(sector, null);
        Assert.Equal(2, attrs.Count);
        Assert.All(attrs, a => Assert.NotEqual(5, a.Id));
    }

    [Fact]
    public void Parse_NullThresholds_YieldsZeroThresholds()
    {
        var (sector, _) = Build();
        var attrs = AtaSmartSector.Parse(sector, null);
        Assert.All(attrs, a => Assert.Equal(0, a.Threshold));
    }

    [Fact]
    public void Parse_AllZeroSector_Empty()
    {
        var attrs = AtaSmartSector.Parse(new byte[512], new byte[512]);
        Assert.Empty(attrs);
    }

    [Fact]
    public void Parse_ShortSector_StopsAtBoundary()
    {
        var sector = new byte[100]; // 只容纳 7 条记录边界
        sector[2] = 5;
        var attrs = AtaSmartSector.Parse(sector, null);
        Assert.Single(attrs);
        Assert.Equal(5, attrs[0].Id);
    }
}
