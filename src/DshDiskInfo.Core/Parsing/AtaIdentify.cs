namespace DshDiskInfo.Core.Parsing;

/// <summary>
/// IDENTIFY DEVICE(0xEC)512 字节缓冲的容量提取(纯函数,可单测;字节序为小端,word N 位于偏移 2N):
/// 48 位地址扇区数 words 100-103 &gt; 28 位 words 60-61 兜底;逻辑扇区大小 words 117-118(4Kn/512e,0 视为 512)。
/// 精确容量 = 扇区数 × 逻辑扇区大小——是几何对齐值之外、经 SAT 直通(需管理员)的精确来源。
/// </summary>
public static class AtaIdentify
{
    public static long? ParseCapacity(byte[] identify)
    {
        if (identify.Length < 208) return null;
        ulong sectors48 = BitConverter.ToUInt64(identify, 200); // words 100-103
        ulong sectors28 = BitConverter.ToUInt32(identify, 120); // words 60-61
        ulong sectors = Math.Max(sectors48, sectors28);
        if (sectors == 0) return null;

        uint logicalSectorSize = BitConverter.ToUInt32(identify, 234); // words 117-118
        if (logicalSectorSize is < 512 or > 65536 || (logicalSectorSize & (logicalSectorSize - 1)) != 0)
            logicalSectorSize = 512; // 非法或缺席(512e 旧盘常为 0)按 512

        if (sectors > (ulong)(long.MaxValue / logicalSectorSize)) return null;
        long size = (long)(sectors * logicalSectorSize);
        return size > 0 ? size : null;
    }
}
