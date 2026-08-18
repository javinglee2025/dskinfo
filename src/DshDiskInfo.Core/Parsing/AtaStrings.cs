using System.Text;

namespace DshDiskInfo.Core.Parsing;

public static class AtaStrings
{
    /// <summary>ATA 字交换字符串解析(IDENTIFY DEVICE 字段为字交换存储):逐字交换高低字节,仅滤控制字符保留空格。</summary>
    public static string FromAtaString(byte[] data, int offset, int length)
    {
        var sb = new StringBuilder();
        for (int i = offset; i < offset + length; i += 2)
        {
            char c1 = (char)data[i + 1];
            char c2 = (char)data[i];
            // 保留空格(0x20):品牌分隔空格应保留,首尾填充由 Trim 处理;仅滤控制字符
            if (c1 >= 32) sb.Append(c1);
            if (c2 >= 32) sb.Append(c2);
        }
        return sb.ToString().Trim();
    }
}
