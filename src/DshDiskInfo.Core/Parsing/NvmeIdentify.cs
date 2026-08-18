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
}
