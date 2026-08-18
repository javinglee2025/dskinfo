using DshDiskInfo.Core.Channels;
using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;
using Xunit;

namespace DshDiskInfo.Core.Tests;

public class NvmeLogParserTests
{
    private static byte[] MakeLog(
        int critWarn = 0, ushort tempK = 300, int spare = 100, int spareTh = 10, int used = 5,
        long dur = 1000, long duw = 2000, long cycles = 10, long poh = 5555, long mediaErr = 0)
    {
        var log = new byte[512];
        log[0] = (byte)critWarn;
        BitConverter.GetBytes(tempK).CopyTo(log, 1);
        log[3] = (byte)spare;
        log[4] = (byte)spareTh;
        log[5] = (byte)used;
        BitConverter.GetBytes(dur).CopyTo(log, 32);
        BitConverter.GetBytes(duw).CopyTo(log, 48);
        BitConverter.GetBytes(cycles).CopyTo(log, 112);
        BitConverter.GetBytes(poh).CopyTo(log, 128);
        BitConverter.GetBytes(mediaErr).CopyTo(log, 160);
        return log;
    }

    private static SmartAttribute Get(IReadOnlyList<SmartAttribute> attrs, int id) =>
        attrs.First(a => a.Id == id);

    [Fact]
    public void Parse_HealthyDrive_MapsAllSyntheticAttributes()
    {
        var r = NvmeLogParser.Parse(MakeLog())!;
        Assert.NotNull(r);
        Assert.Equal(27, r.Temp);           // 300K - 273
        Assert.Equal(5555, r.Poh);
        Assert.Equal(HealthStatus.Unknown, r.Health);
        Assert.Equal(9, r.Attrs.Count);

        Assert.Equal("Good", Get(r.Attrs, 250).Status);
        Assert.Equal(100, Get(r.Attrs, 250).Current);
        var spare = Get(r.Attrs, 251);
        Assert.Equal(100, spare.RawValue);
        Assert.Equal(10, spare.Threshold);
        Assert.Equal("Good", spare.Status);
        var used = Get(r.Attrs, 252);
        Assert.Equal(5, used.RawValue);
        Assert.Equal(95, used.Current);     // 100 - 5
        Assert.Equal("Good", used.Status);
        var temp = Get(r.Attrs, 194);
        Assert.Equal(27, temp.RawValue);
        Assert.Equal(100, temp.Current);    // 27 < 50
        Assert.Equal(55, temp.Threshold);
        Assert.Equal(5555, Get(r.Attrs, 9).RawValue);
        Assert.Equal(10, Get(r.Attrs, 12).RawValue);
        // 数据单位 × 1000 = 512 字节 LBA 数
        Assert.Equal(2_000_000, Get(r.Attrs, 241).RawValue);
        Assert.Equal(1_000_000, Get(r.Attrs, 242).RawValue);
        var media = Get(r.Attrs, 255);
        Assert.Equal(0, media.RawValue);
        Assert.Equal("Good", media.Status);
    }

    [Fact]
    public void Parse_CriticalWarningSet_Attr250Bad()
    {
        var r = NvmeLogParser.Parse(MakeLog(critWarn: 0x02))!;
        Assert.Equal("Bad", Get(r.Attrs, 250).Status);
        Assert.Equal(0, Get(r.Attrs, 250).Current);
    }

    [Fact]
    public void Parse_SpareBelowThreshold_Bad()
    {
        var r = NvmeLogParser.Parse(MakeLog(spare: 8, spareTh: 10))!;
        Assert.Equal("Bad", Get(r.Attrs, 251).Status);   // spare ≤ th → Bad
        var r2 = NvmeLogParser.Parse(MakeLog(spare: 9, spareTh: 5))!;
        Assert.Equal("Warning", Get(r2.Attrs, 251).Status); // spare < 10 → Warning
    }

    [Fact]
    public void Parse_UsedAt100_Bad()
    {
        var r = NvmeLogParser.Parse(MakeLog(used: 100))!;
        Assert.Equal("Bad", Get(r.Attrs, 252).Status);
        Assert.Equal(0, Get(r.Attrs, 252).Current);
        var r90 = NvmeLogParser.Parse(MakeLog(used: 90))!;
        Assert.Equal("Warning", Get(r90.Attrs, 252).Status);
    }

    [Fact]
    public void Parse_HotDrive_TemperatureWarningAndCurrentDecay()
    {
        var r = NvmeLogParser.Parse(MakeLog(tempK: 330))!; // 57°C
        Assert.Equal(57, r.Temp);
        var temp = Get(r.Attrs, 194);
        Assert.Equal("Warning", temp.Status); // ≥ 55
        Assert.Equal(93, temp.Current);       // 100 - (57-50)
    }

    [Fact]
    public void Parse_InvalidTemperature_OmitsAttr194()
    {
        var r = NvmeLogParser.Parse(MakeLog(tempK: 200))!; // 200K 无效
        Assert.Null(r.Temp);
        Assert.DoesNotContain(r.Attrs, a => a.Id == 194);
    }

    [Fact]
    public void Parse_MediaErrors_Warning()
    {
        var r = NvmeLogParser.Parse(MakeLog(mediaErr: 3))!;
        var media = Get(r.Attrs, 255);
        Assert.Equal(3, media.RawValue);
        Assert.Equal("Warning", media.Status);
        Assert.Equal(0, media.Current);
    }

    [Fact]
    public void Parse_AllZeroOrShort_ReturnsNull()
    {
        Assert.Null(NvmeLogParser.Parse(new byte[512]));
        Assert.Null(NvmeLogParser.Parse(new byte[100]));
        Assert.Null(NvmeLogParser.Parse(null!));
    }
}
