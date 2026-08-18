namespace DshDiskInfo.Core.Parsing;

/// <summary>
/// ATA PASS-THROUGH(16) CDB 构造(SCSI SAT,T10 SAT-2 布局,纯函数可单测):
/// [0]=0x85 [1]=protocol&lt;&lt;1(PIO Data-In=4→0x08) [2]=T_DIR|BYT_BLOK|T_LENGTH=2(0x0E)
/// [3]=offline/ck_cond [4]=FEATURES [6]=SECTOR_COUNT [8]=LBA_LOW [10]=LBA_MID [12]=LBA_HIGH
/// [13]=DEVICE [14]=COMMAND [15]=CONTROL。
/// </summary>
public static class AtaCdb
{
    public const byte AtaIdentifyDeviceCmd = 0xEC;
    public const byte SmartCmd = 0xB0;
    public const byte SmartReadDataFeature = 0xD0;
    public const byte SmartReadThresholdsFeature = 0xD7;

    private static byte[] Build(byte feature, byte count, byte lbaLow, byte lbaMid, byte lbaHigh, byte device, byte command)
    {
        byte[] cdb = new byte[16];
        cdb[0] = 0x85;
        cdb[1] = 8;    // PIO Data-In
        cdb[2] = 0x0E; // T_DIR=In | BYT_BLOK=块 | T_LENGTH=按 SECTOR_COUNT
        cdb[4] = feature;
        cdb[6] = count;
        cdb[8] = lbaLow;
        cdb[10] = lbaMid;
        cdb[12] = lbaHigh;
        cdb[13] = device;
        cdb[14] = command;
        return cdb;
    }

    /// <summary>IDENTIFY DEVICE(0xEC):SatProbe 身份直穿与 SMART 命令可用性探测共用。</summary>
    public static byte[] IdentifyDevice() => Build(0, 1, 0, 0, 0, 0xA0, AtaIdentifyDeviceCmd);

    /// <summary>SMART READ DATA(features=0xD0):512 字节属性扇区;LBA Mid=0x4F/High=0xC2 为 SMART 命令签名。</summary>
    public static byte[] SmartReadData() => Build(SmartReadDataFeature, 1, 0, 0x4F, 0xC2, 0xA0, SmartCmd);

    /// <summary>SMART READ ATTRIBUTE THRESHOLDS(features=0xD7):512 字节阈值扇区,与属性扇区记录序对齐。</summary>
    public static byte[] SmartReadThresholds() => Build(SmartReadThresholdsFeature, 1, 0, 0x4F, 0xC2, 0xA0, SmartCmd);
}
