using System.Text.RegularExpressions;

namespace DshDiskInfo.Core.Parsing;

public sealed partial class PhysicalDiskInfo
{
    public string DeviceNumber { get; init; } = "";
    public string SerialNumber { get; init; } = "";
    public string? AdapterSerialNumber { get; init; }
    public string? FruId { get; init; }
    public string BusType { get; init; } = "";
    public string MediaType { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    /// <summary>原始 HealthStatus(字符串形态:"Healthy"/"Warning"/"Unhealthy" 或数字)。</summary>
    public string HealthStatusRaw { get; init; } = "";
    /// <summary>MSFT_PhysicalDisk 的 WMI 对象,仅 Windows 通道内部用于方法调用(如 GetStorageReliabilityCounter)。</summary>
    public object? Raw { get; init; }
}

/// <summary>
/// 序列号解析(策略移植自 FileSystemExplorer 经 dsh-hardware-info 授权发布):
/// Win32_DiskDrive.SerialNumber 对 NVMe 盘为 NGUID 编码形态,真实序列号在
/// MSFT_PhysicalDisk.AdapterSerialNumber(尾部「 _NNNN」为控制器号)或 FruId。
/// </summary>
public static partial class SerialParsing
{
    [GeneratedRegex("^[A-Za-z0-9._-]+$")]
    private static partial Regex SerialWhitelist();

    private static bool IsHexChar(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F';

    /// <summary>NGUID/EUI 形态判定:十六进制字符占比 ≥ 0.8,长度 16/32/≥20,或含下划线。</summary>
    public static bool LooksLikeNguidEui(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return false;
        int hex = 0;
        int total = 0;
        foreach (char c in serial)
        {
            if (char.IsWhiteSpace(c)) continue;
            total++;
            if (IsHexChar(c)) hex++;
        }
        if (total == 0) return false;
        if ((double)hex / total < 0.8) return false;
        if (hex == 32 || hex == 16) return true;
        if (hex >= 20) return true;
        if (serial.Contains('_')) return true;
        return false;
    }

    /// <summary>字节数组解出可打印 ASCII 并做白名单校验(防 NGUID 字节序巧合解出乱码「序列号」)。</summary>
    public static string? AsciiFromBytes(byte[] bytes)
    {
        char[] chars = bytes.Where(b => b is >= 0x20 and <= 0x7E).Select(b => (char)b).ToArray();
        string s = new string(chars).Trim();
        if (s.Length >= 8 && SerialWhitelist().IsMatch(s)) return s;
        return null;
    }

    /// <summary>NGUID 十六进制串 → 序列号:正序、全反序、相邻字节交换三种字节序依次尝试。</summary>
    public static string? ConvertFromHexSerial(string? serial)
    {
        if (string.IsNullOrWhiteSpace(serial)) return null;
        string hex = new string(serial.Where(IsHexChar).ToArray());
        if (hex.Length < 2) return null;
        int n = hex.Length / 2;
        var bytes = new byte[n];
        for (int i = 0; i < n; i++)
        {
            bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
        }

        string? direct = AsciiFromBytes(bytes);
        if (direct != null) return direct;

        var rev = new byte[n];
        for (int i = 0; i < n; i++) rev[i] = bytes[n - 1 - i];
        string? reversed = AsciiFromBytes(rev);
        if (reversed != null) return reversed;

        var swapped = new byte[n];
        for (int i = 0; i < n; i += 2)
        {
            if (i + 1 < n) { swapped[i] = bytes[i + 1]; swapped[i + 1] = bytes[i]; }
            else swapped[i] = bytes[i];
        }
        return AsciiFromBytes(swapped);
    }

    /// <summary>序列号解析优先级:AdapterSerialNumber(剥尾部控制器号)→ FruId → PhysicalDisk.SerialNumber(NGUID 解码)→ Win32 兜底。</summary>
    public static string ResolveDiskSerial(string? win32Serial, PhysicalDiskInfo? pd)
    {
        // 1) AdapterSerialNumber:NVMe 真实序列号,尾部「 _NNNN」为控制器号需剥离
        if (!string.IsNullOrEmpty(pd?.AdapterSerialNumber))
        {
            string adapter = pd.AdapterSerialNumber.Trim();
            if (adapter.Length > 0)
            {
                int lastSpace = adapter.LastIndexOf(' ');
                if (lastSpace > 0)
                {
                    string part = adapter.Substring(0, lastSpace).Trim();
                    if (part.Length > 0) return part;
                }
                else
                {
                    return adapter;
                }
            }
        }
        // 2) FruId:存储管理 API 的真实序列号字段
        if (!string.IsNullOrEmpty(pd?.FruId))
        {
            string fru = pd.FruId.Trim();
            if (fru.Length > 0) return fru;
        }
        // 3) Storage SerialNumber:NGUID 编码形态时尝试转 ASCII
        if (!string.IsNullOrEmpty(pd?.SerialNumber))
        {
            string snum = pd.SerialNumber.Trim();
            if (snum.Length > 0)
            {
                if (LooksLikeNguidEui(snum))
                {
                    string? ascii = ConvertFromHexSerial(snum);
                    if (ascii != null) return ascii;
                }
                return snum;
            }
        }
        // 4) Win32_DiskDrive 兜底
        return win32Serial ?? "";
    }

    /// <summary>按盘号/序列号/型号三级回退匹配 MSFT_PhysicalDisk(DeviceNumber 部分环境为空,仅按盘号会错配)。</summary>
    public static PhysicalDiskInfo? FindPhysicalDiskFor(int diskIndex, string? serial, string? model, IReadOnlyList<PhysicalDiskInfo> pdList)
    {
        foreach (var p in pdList)
        {
            string dn = p.DeviceNumber?.Trim() ?? "";
            if (dn.Length > 0 && int.TryParse(dn, out int dnInt) && dnInt == diskIndex) return p;
        }
        if (!string.IsNullOrEmpty(serial))
        {
            string ser = serial.TrimEnd('.');
            foreach (var p in pdList)
            {
                string ps = p.SerialNumber?.TrimEnd('.') ?? "";
                if (ser.Length > 0 && ps.Length > 0 &&
                    string.Equals(ps, ser, StringComparison.OrdinalIgnoreCase)) return p;
            }
        }
        if (!string.IsNullOrEmpty(model))
        {
            foreach (var p in pdList)
            {
                if (p.FriendlyName == model) return p;
            }
        }
        return null;
    }
}
