namespace DshDiskInfo.Core.Parsing;

public sealed record NvmeIdentity(string Model, string Serial, string Firmware);

/// <summary>NVMe Identify Controller 结构的身份字段解析(纯函数,可单测)。
/// 布局(NVMe 2.0 spec):VID(2) SSVID(2) SN(20) MN(40) FR(8)——纯 ASCII、空格填充,无 ATA 字交换。</summary>
public static class NvmeIdentify
{
    public static NvmeIdentity? Parse(byte[] data)
    {
        if (data.Length < 72) return null;
        string serial = Ascii(data, 4, 20);
        string model = Ascii(data, 24, 40);
        string firmware = Ascii(data, 64, 8);
        if (model.Length == 0 && serial.Length == 0 && firmware.Length == 0) return null;
        return new NvmeIdentity(model, serial, firmware);
    }

    private static string Ascii(byte[] data, int offset, int length)
    {
        char[] chars = new char[length];
        for (int i = 0; i < length; i++)
        {
            byte b = data[offset + i];
            chars[i] = b is >= 0x20 and <= 0x7E ? (char)b : ' ';
        }
        return new string(chars).Trim();
    }

    /// <summary>Identify Namespace 的精确容量:NSZE(偏移 0,8 字节)× 当前 LBA 格式大小。
    /// FLBAS(偏移 26)低 4 位选格式,LBAF 表在偏移 128 起、每项 4 字节(元数据2 + LBADS1 + RP1),
    /// LBADS = log2(LBA 数据大小)。布局非法返回 null。</summary>
    public static long? ParseNamespaceSize(byte[] data)
    {
        if (data.Length < 132) return null;
        ulong nsze = BitConverter.ToUInt64(data, 0);
        if (nsze == 0) return null;
        int formatIndex = data[26] & 0x0F;
        int lbafOffset = 128 + formatIndex * 4;
        if (lbafOffset + 3 >= data.Length) return null;
        int lbads = data[lbafOffset + 2] & 0x3F; // ds 字节低 6 位(实际 ≤5)
        if (lbads is < 9 or > 16) return null;   // 512B .. 64KB
        if (nsze > (ulong)(long.MaxValue >> lbads)) return null;
        long size = (long)(nsze << lbads);
        return size > 0 ? size : null;
    }
}
