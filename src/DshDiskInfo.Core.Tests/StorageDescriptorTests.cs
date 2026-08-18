using DshDiskInfo.Core.Parsing;
using Xunit;

namespace DshDiskInfo.Core.Tests;

public class StorageDescriptorTests
{
    private static byte[] BuildDescriptor(uint vendorOff, string vendor, uint productOff, string product,
        uint revOff, string rev, uint serialOff, string serial, uint bus, bool removable = false)
    {
        byte[] buf = new byte[512];
        Array.Copy(BitConverter.GetBytes(0u), 0, buf, 0, 4);   // Version
        Array.Copy(BitConverter.GetBytes((uint)512), 0, buf, 4, 4); // Size
        buf[10] = (byte)(removable ? 1 : 0);
        Array.Copy(BitConverter.GetBytes(vendorOff), 0, buf, 12, 4);
        Array.Copy(BitConverter.GetBytes(productOff), 0, buf, 16, 4);
        Array.Copy(BitConverter.GetBytes(revOff), 0, buf, 20, 4);
        Array.Copy(BitConverter.GetBytes(serialOff), 0, buf, 24, 4);
        Array.Copy(BitConverter.GetBytes(bus), 0, buf, 28, 4);
        void Put(uint off, string s)
        {
            if (off == 0) return;
            byte[] b = System.Text.Encoding.ASCII.GetBytes(s.PadRight(s.Length + 1, '\0'));
            Array.Copy(b, 0, buf, (int)off, b.Length);
        }
        Put(vendorOff, vendor);
        Put(productOff, product);
        Put(revOff, rev);
        Put(serialOff, serial);
        return buf;
    }

    [Fact]
    public void Parse_FullDescriptor_VendorProductConcat()
    {
        var buf = BuildDescriptor(100, "ATA     ", 110, "ZHITAI TiPro9000 4TB", 160, "ZTA31001", 170, "0A1B_2C3D", 17);
        var d = StorageDescriptor.Parse(buf, 512)!;
        Assert.Equal("ATA ZHITAI TiPro9000 4TB", d.Model);
        Assert.Equal("0A1B_2C3D", d.SerialNumber);
        Assert.Equal("ZTA31001", d.FirmwareRevision);
        Assert.Equal(17u, d.BusType);
        Assert.False(d.RemovableMedia);
    }

    [Fact]
    public void Parse_ZeroOffsets_EmptyStrings()
    {
        var buf = BuildDescriptor(0, "", 0, "", 0, "", 0, "", 7);
        var d = StorageDescriptor.Parse(buf, 512)!;
        Assert.Equal("", d.Model);
        Assert.Equal("", d.SerialNumber);
        Assert.Equal("", d.FirmwareRevision);
        Assert.Equal(7u, d.BusType); // USB
    }

    [Fact]
    public void Parse_ShortBuffer_ReturnsNull()
    {
        Assert.Null(StorageDescriptor.Parse(new byte[35], 35));
        Assert.Null(StorageDescriptor.Parse(new byte[64], 16)); // 返回长度不足头
    }

    [Fact]
    public void Parse_SpacePaddedNonNulTerminated_TrimsTail()
    {
        // 部分驱动以空格填充、无 NUL 终止,字符串读到返回长度末尾后应 Trim
        var buf = BuildDescriptor(0, "", 40, "USB3.0 storage", 0, "", 0, "", 7);
        Array.Copy(System.Text.Encoding.ASCII.GetBytes("USB3.0 storage".PadRight(200, ' ')), 0, buf, 40, 200);
        var d = StorageDescriptor.Parse(buf, 240)!;
        Assert.Equal("USB3.0 storage", d.Model);
    }

    [Fact]
    public void Parse_OffsetBeyondReturnedLength_Ignored()
    {
        var buf = BuildDescriptor(0, "", 40, "Model", 0, "", 300, "SN123", 11);
        var d = StorageDescriptor.Parse(buf, 100)!; // 300 超出有效长度
        Assert.Equal("Model", d.Model);
        Assert.Equal("", d.SerialNumber);
    }

    [Theory]
    [InlineData(7u, "USB")]
    [InlineData(17u, "NVMe")]
    [InlineData(15u, "File Backed Virtual")]
    [InlineData(11u, "SATA")]
    [InlineData(99u, "Unknown(99)")]
    public void BusTypeName_MapsKnownValues(uint bus, string expected)
    {
        Assert.Equal(expected, StorageDescriptor.BusTypeName(bus));
    }

    [Fact]
    public void ParseSeekPenalty_FlagsAndLengthGuard()
    {
        byte[] buf = new byte[16];
        Assert.Null(StorageDescriptor.ParseSeekPenalty(buf, 8)); // 长度不足 9
        Assert.False(StorageDescriptor.ParseSeekPenalty(buf, 9)); // IncursSeekPenalty=0 → SSD
        buf[8] = 1;
        Assert.True(StorageDescriptor.ParseSeekPenalty(buf, 12)); // → HDD
    }

    [Fact]
    public void ParseGeometrySize_ReadsOffset24()
    {
        byte[] buf = new byte[64];
        Array.Copy(BitConverter.GetBytes(4096408248320L), 0, buf, 24, 8);
        Assert.Equal(4096408248320L, StorageDescriptor.ParseGeometrySize(buf, 64));
        Assert.Null(StorageDescriptor.ParseGeometrySize(buf, 31)); // 长度不足 32
    }
}

public class NvmeIdentifyTests
{
    private static byte[] BuildIdentify(string vid, string sn, string mn, string fr)
    {
        byte[] data = new byte[4096];
        byte[] b(string s, int len) => System.Text.Encoding.ASCII.GetBytes(s.PadRight(len));
        Array.Copy(b(vid, 4), 0, data, 0, 4);
        Array.Copy(b(sn, 20), 0, data, 4, 20);
        Array.Copy(b(mn, 40), 0, data, 24, 40);
        Array.Copy(b(fr, 8), 0, data, 64, 8);
        return data;
    }

    [Fact]
    public void Parse_ControllerLayout_RealWorldSample()
    {
        // 实测 ZHITAI TiPro9000:SN@4..23, MN@24..63, FR@64..71,空格填充无 NUL
        var id = NvmeIdentify.Parse(BuildIdentify("8086", "X7K9M2P4Q6R8T0W2", "ZHITAI TiPro9000 4TB", "ZTA31001"))!;
        Assert.Equal("ZHITAI TiPro9000 4TB", id.Model);
        Assert.Equal("X7K9M2P4Q6R8T0W2", id.Serial);
        Assert.Equal("ZTA31001", id.Firmware);
    }

    [Fact]
    public void Parse_AllZero_ReturnsNull()
    {
        // 全零 = 驱动未返回识别数据(如错误的 ReqValue 形态),不应解读出空身份
        Assert.Null(NvmeIdentify.Parse(new byte[4096]));
    }

    [Fact]
    public void Parse_ShortBuffer_ReturnsNull()
    {
        Assert.Null(NvmeIdentify.Parse(new byte[71]));
    }

    private static byte[] BuildNamespace(ulong nsze, byte flbas, params (int index, byte lbads)[] formats)
    {
        byte[] data = new byte[4096];
        Array.Copy(BitConverter.GetBytes(nsze), 0, data, 0, 8);
        data[26] = flbas;
        foreach (var (index, lbads) in formats)
            data[128 + index * 4 + 2] = lbads; // LBAF 项:元数据2 + LBADS1 + RP1
        return data;
    }

    [Fact]
    public void ParseNamespaceSize_512ByteFormat()
    {
        // 4096403297280 / 512 = 8000787690 扇区,FLBAS 格式 0 → LBAF[0].LBADS=9
        var data = BuildNamespace(8_000_787_690UL, 0x00, (0, 9));
        Assert.Equal(4_096_403_297_280L, NvmeIdentify.ParseNamespaceSize(data));
    }

    [Fact]
    public void ParseNamespaceSize_4kFormatWithIndex()
    {
        // FLBAS 低 4 位选格式索引;格式 2 为 4K(LBADS=12)
        var data = BuildNamespace(488_378_608UL, 0x02, (0, 9), (1, 9), (2, 12));
        Assert.Equal(488_378_608UL * 4096, (ulong)NvmeIdentify.ParseNamespaceSize(data)!);
    }

    [Fact]
    public void ParseNamespaceSize_InvalidInputs_ReturnNull()
    {
        Assert.Null(NvmeIdentify.ParseNamespaceSize(new byte[131]));      // 长度不足
        Assert.Null(NvmeIdentify.ParseNamespaceSize(BuildNamespace(0, 0, (0, 9)))); // NSZE=0
        Assert.Null(NvmeIdentify.ParseNamespaceSize(BuildNamespace(1000, 0, (0, 4)))); // LBADS<9
        Assert.Null(NvmeIdentify.ParseNamespaceSize(BuildNamespace(1000, 0, (0, 20)))); // LBADS>16
        Assert.Null(NvmeIdentify.ParseNamespaceSize(BuildNamespace(1000, 0x0F)));      // 格式 15 无 LBADS 条目区
    }
}

public class AtaIdentifyTests
{
    private static byte[] BuildIdentify(ulong sectors48, uint sectors28, uint logicalSectorSize)
    {
        byte[] data = new byte[512];
        Array.Copy(BitConverter.GetBytes(sectors48), 0, data, 200, 8);   // words 100-103
        Array.Copy(BitConverter.GetBytes(sectors28), 0, data, 120, 4);   // words 60-61
        Array.Copy(BitConverter.GetBytes(logicalSectorSize), 0, data, 234, 4); // words 117-118
        return data;
    }

    [Fact]
    public void ParseCapacity_48BitSectors_512Logical()
    {
        // 1,000,202,273,280 / 512 = 1,953,520,065 扇区
        var data = BuildIdentify(1_953_520_065UL, 268_435_455, 0);
        Assert.Equal(1_000_202_273_280L, AtaIdentify.ParseCapacity(data));
    }

    [Fact]
    public void ParseCapacity_4kLogicalSector()
    {
        var data = BuildIdentify(1_000_000_000UL, 0, 4096);
        Assert.Equal(4_096_000_000_000L, AtaIdentify.ParseCapacity(data));
    }

    [Fact]
    public void ParseCapacity_28BitFallback_When48BitAbsent()
    {
        // 旧盘:words 100-103 为 0,words 60-61 为 28 位上限内值
        var data = BuildIdentify(0, 625_142_447, 0);
        Assert.Equal(625_142_447UL * 512, (ulong)AtaIdentify.ParseCapacity(data)!);
    }

    [Fact]
    public void ParseCapacity_TakesLargerOfTwoSectorCounts()
    {
        // 48 位值应优先于 28 位(28 位对大盘饱和为 0x0FFFFFFF)
        var data = BuildIdentify(3_907_029_168UL, 268_435_455, 0);
        Assert.Equal(3_907_029_168UL * 512, (ulong)AtaIdentify.ParseCapacity(data)!);
    }

    [Fact]
    public void ParseCapacity_InvalidLogicalSize_FallsBackTo512()
    {
        var data = BuildIdentify(1000, 0, 1000); // 非二次幂 → 视为缺席
        Assert.Equal(512_000L, AtaIdentify.ParseCapacity(data));
        Assert.Null(AtaIdentify.ParseCapacity(new byte[207]));  // 长度不足
        Assert.Null(AtaIdentify.ParseCapacity(BuildIdentify(0, 0, 0))); // 无扇区数据
    }
}
