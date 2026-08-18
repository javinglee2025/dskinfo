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
}
