using DshDiskInfo.Core.Parsing;

namespace DshDiskInfo.Core.Win32;

/// <summary>
/// ATA SMART 直通读(阶段 4):经 SCSI SAT 发 ATA PASS-THROUGH(16) 的
/// SMART READ DATA(features=0xD0)/READ ATTRIBUTE THRESHOLDS(features=0xD7),
/// 各返回 512 字节扇区——与 root\WMI MSStorageDriver_ATAPISmartData 的
/// VendorSpecific/Thresholds 同源同布局,由 AtaSmartSector.Parse 解析。
/// 这是 AOT 形态(DSK_NO_WMI)下 ATA/SATA 盘 SMART 的原生通道,免 smartctl。
/// 需管理员(同 SAT 身份直通);非管理员返回 null,由编排链回退。
/// </summary>
public static class AtaSmartProbe
{
    /// <summary>SMART READ DATA 属性扇区(512 字节);失败返回 null。</summary>
    public static byte[]? QuerySmartData(int index)
    {
        return Query(index, AtaCdb.SmartReadData(), "ATA SMART 直通(属性)");
    }

    /// <summary>SMART READ ATTRIBUTE THRESHOLDS 阈值扇区(512 字节);失败返回 null(阈值缺席仍可解析属性)。</summary>
    public static byte[]? QueryThresholds(int index)
    {
        return Query(index, AtaCdb.SmartReadThresholds(), "ATA SMART 直通(阈值)");
    }

    private static byte[]? Query(int index, byte[] cdb, string label)
    {
        IntPtr h = ScsiPassthrough.Open(index);
        if (h == new IntPtr(-1))
        {
            Console.Error.WriteLine($"{label}: 打开 PhysicalDrive{index} 失败(可能非管理员),跳过");
            return null;
        }
        try
        {
            byte[]? data = ScsiPassthrough.Run(h, cdb, 512, $"{label}: PhysicalDrive{index}");
            // 全零扇区 = 桥/驱动未实际执行命令,视同失败(防解析出「空属性表成功」假象)
            if (data != null && data.All(b => b == 0)) return null;
            return data;
        }
        finally
        {
            ScsiPassthrough.Close(h);
        }
    }
}
