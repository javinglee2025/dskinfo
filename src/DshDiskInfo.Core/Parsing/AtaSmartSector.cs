using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;

namespace DshDiskInfo.Core.Parsing;

/// <summary>
/// root\WMI MSStorageDriver_ATAPISmartData 的 512 字节 ATA SMART 扇区解析。
/// 布局:前 2 字节版本号 + 30 条 × 12 字节记录(id/flags(2)/current/worst/raw(6)/checksum);
/// 阈值缓冲(MSStorageDriver_ATAPISmartThresholds)布局一致,阈值在每条记录偏移 +1,与属性按记录序号对齐。
/// </summary>
public static class AtaSmartSector
{
    public static List<SmartAttribute> Parse(byte[] sector, byte[]? thresholds)
    {
        var attrs = new List<SmartAttribute>();
        for (int i = 0; i < 30; i++)
        {
            int o = 2 + i * 12;
            if (o + 12 > sector.Length) break;
            int id = sector[o];
            if (id == 0) continue;
            int current = sector[o + 3];
            int worst = sector[o + 4];
            // 原始值:6 字节小端
            long raw =
                (long)sector[o + 5] +
                (long)sector[o + 6] * 256 +
                (long)sector[o + 7] * 65536 +
                (long)sector[o + 8] * 16777216 +
                (long)sector[o + 9] * 4294967296L +
                (long)sector[o + 10] * 1099511627776L;
            int threshold = 0;
            int to = 2 + i * 12 + 1;
            if (thresholds != null && to < thresholds.Length) threshold = thresholds[to];
            attrs.Add(new SmartAttribute(
                Id: id,
                Name: SmartRules.GetAttrName(id),
                RawValue: raw,
                Current: current,
                Worst: worst,
                Threshold: threshold,
                IsCritical: SmartRules.IsCriticalAttr(id),
                Status: SmartRules.GetAttrStatus(current, threshold)));
        }
        return attrs;
    }
}
