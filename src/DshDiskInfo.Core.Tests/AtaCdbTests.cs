using DshDiskInfo.Core.Parsing;
using Xunit;

namespace DshDiskInfo.Core.Tests;

public class AtaCdbTests
{
    // SatProbe 实测可用的 IDENTIFY CDB(0x85/0x08/0x0E/计数@6/设备@13/命令@14)作为基准布局
    [Fact]
    public void IdentifyDevice_MatchesKnownWorkingLayout()
    {
        byte[] cdb = AtaCdb.IdentifyDevice();
        Assert.Equal(16, cdb.Length);
        Assert.Equal(0x85, cdb[0]);  // ATA PASS-THROUGH(16)
        Assert.Equal(0x08, cdb[1]);  // PIO Data-In
        Assert.Equal(0x0E, cdb[2]);  // T_DIR=In | BYT_BLOK | T_LENGTH=SECTOR_COUNT
        Assert.Equal(1, cdb[6]);     // SECTOR_COUNT = 1
        Assert.Equal(0, cdb[4]);     // FEATURES = 0
        Assert.Equal(0xA0, cdb[13]); // DEVICE(0xA0)
        Assert.Equal(0xEC, cdb[14]); // COMMAND = IDENTIFY DEVICE
        Assert.Equal(0, cdb[15]);    // CONTROL
    }

    [Fact]
    public void SmartReadData_SetsSignatureAndSubcommand()
    {
        byte[] cdb = AtaCdb.SmartReadData();
        Assert.Equal(0xD0, cdb[4]);  // FEATURES = SMART READ DATA
        Assert.Equal(0x4F, cdb[10]); // LBA_MID = SMART 签名低
        Assert.Equal(0xC2, cdb[12]); // LBA_HIGH = SMART 签名高
        Assert.Equal(1, cdb[6]);     // SECTOR_COUNT = 1
        Assert.Equal(0xA0, cdb[13]);
        Assert.Equal(0xB0, cdb[14]); // COMMAND = SMART
    }

    [Fact]
    public void SmartReadThresholds_OnlyFeatureDiffers()
    {
        byte[] data = AtaCdb.SmartReadData();
        byte[] th = AtaCdb.SmartReadThresholds();
        Assert.Equal(0xD7, th[4]);   // FEATURES = READ ATTRIBUTE THRESHOLDS
        for (int i = 0; i < 16; i++)
            if (i != 4) Assert.Equal(data[i], th[i]); // 其余字节与 READ DATA 完全一致
    }
}
