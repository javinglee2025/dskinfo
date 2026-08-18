using DshDiskInfo.Core.Parsing;
using Xunit;

namespace DshDiskInfo.Core.Tests;

public class SerialParsingTests
{
    [Fact]
    public void LooksLikeNguidEui_Cases()
    {
        Assert.True(SerialParsing.LooksLikeNguidEui("0123456789ABCDEF0123456789ABCDEF")); // 32 hex
        Assert.True(SerialParsing.LooksLikeNguidEui("ABCDEF1234567890"));                  // 16 hex
        Assert.True(SerialParsing.LooksLikeNguidEui("ABCDEF1234567890ABCD"));              // ≥20 hex
        Assert.True(SerialParsing.LooksLikeNguidEui("0025_38B371B0C8A1"));                 // 含 _
        Assert.False(SerialParsing.LooksLikeNguidEui("WD-WCC123456789"));                  // hex 占比 0.73 < 0.8
        Assert.False(SerialParsing.LooksLikeNguidEui(""));
        Assert.False(SerialParsing.LooksLikeNguidEui("   "));
        Assert.False(SerialParsing.LooksLikeNguidEui(null));
    }

    [Fact]
    public void AsciiFromBytes_WhitelistAndLength()
    {
        Assert.Equal("S5H9NX0R12345678", SerialParsing.AsciiFromBytes("S5H9NX0R12345678"u8.ToArray()));
        // 控制字节被过滤,其余仍构成合法序列号
        byte[] withCtrl = "S5H9"u8.ToArray().Concat(new byte[] { 0x01 }).Concat("NX0R12345678"u8.ToArray()).ToArray();
        Assert.Equal("S5H9NX0R12345678", SerialParsing.AsciiFromBytes(withCtrl));
        Assert.Null(SerialParsing.AsciiFromBytes("S5H9"u8.ToArray()));                 // < 8
        Assert.Null(SerialParsing.AsciiFromBytes("S5H9?X0R123456"u8.ToArray()));       // 白名单外
        Assert.Null(SerialParsing.AsciiFromBytes("S5H9 X0R123456"u8.ToArray()));       // Trim 后空格断裂
    }

    private static string ToHex(byte[] bytes) =>
        string.Concat(bytes.Select(b => b.ToString("x2")));

    private const string Target = "S5H9NX0R123456"; // 14 字符,白名单内

    [Fact]
    public void ConvertFromHexSerial_DirectDecode_AndPadding()
    {
        byte[] direct = Target.Select(c => (byte)c).ToArray();
        Assert.Equal(Target, SerialParsing.ConvertFromHexSerial(ToHex(direct)));

        // 前导/尾部填充零字节(NGUID 常见形态):过滤后仍解出合法序列号
        byte[] padded = new byte[] { 0x00, 0x00 }.Concat(direct).Concat(new byte[] { 0x00 }).ToArray();
        Assert.Equal(Target, SerialParsing.ConvertFromHexSerial(ToHex(padded)));

        // 反序/字节交换分支为忠实保留的防御代码(ps1 同构):白名单校验与字节序无关
        // (字符多重集相同,任一序通过则正序必通过),故不再单独构造分支用例
    }

    [Fact]
    public void ConvertFromHexSerial_Invalid_ReturnsNull()
    {
        Assert.Null(SerialParsing.ConvertFromHexSerial(""));
        Assert.Null(SerialParsing.ConvertFromHexSerial(null));
        Assert.Null(SerialParsing.ConvertFromHexSerial("zz"));
    }

    private static readonly PhysicalDiskInfo Pd = new()
    {
        DeviceNumber = "0",
        SerialNumber = "PLAIN123456789",
        AdapterSerialNumber = "REALSER123 _0",
        FruId = "FRUID12345",
        BusType = "NVMe",
    };

    [Fact]
    public void ResolveDiskSerial_PriorityOrder()
    {
        // 1) AdapterSerialNumber,剥离尾部「 _NNNN」
        Assert.Equal("REALSER123", SerialParsing.ResolveDiskSerial("W32Win32", Pd));
        // 2) FruId
        var pdFru = new PhysicalDiskInfo { FruId = "FRUID12345" };
        Assert.Equal("FRUID12345", SerialParsing.ResolveDiskSerial("W32Win32", pdFru));
        // 3) NGUID 解码
        var pdNguid = new PhysicalDiskInfo { SerialNumber = ToHex("S5H9NX0R123456"u8.ToArray()) };
        Assert.Equal("S5H9NX0R123456", SerialParsing.ResolveDiskSerial("W32Win32", pdNguid));
        // 3b) 非编码形态:原样
        var pdPlain = new PhysicalDiskInfo { SerialNumber = "PLAIN123456789" };
        Assert.Equal("PLAIN123456789", SerialParsing.ResolveDiskSerial("W32Win32", pdPlain));
        // 4) Win32 兜底
        Assert.Equal("W32Win32", SerialParsing.ResolveDiskSerial("W32Win32", null));
    }

    [Fact]
    public void ResolveDiskSerial_AdapterWithoutSuffix()
    {
        var pd = new PhysicalDiskInfo { AdapterSerialNumber = "ADAPTER1" };
        Assert.Equal("ADAPTER1", SerialParsing.ResolveDiskSerial("W32", pd));
    }

    [Fact]
    public void FindPhysicalDiskFor_ThreeLevelMatch()
    {
        var pds = new List<PhysicalDiskInfo>
        {
            new() { DeviceNumber = "", SerialNumber = "SN-A.", FriendlyName = "Model A" },
            new() { DeviceNumber = "3", SerialNumber = "SN-B", FriendlyName = "Model B" },
        };
        // 盘号(DeviceNumber 为空的跳过)
        Assert.Equal("Model B", SerialParsing.FindPhysicalDiskFor(3, null, null, pds)!.FriendlyName);
        // 序列号(两侧 TrimEnd('.')、忽略大小写)
        Assert.Equal("Model A", SerialParsing.FindPhysicalDiskFor(9, "sn-a...", null, pds)!.FriendlyName);
        // 型号
        Assert.Equal("Model B", SerialParsing.FindPhysicalDiskFor(9, "no-match", "Model B", pds)!.FriendlyName);
        // 无匹配
        Assert.Null(SerialParsing.FindPhysicalDiskFor(9, "no-match", "no-model", pds));
    }
}
