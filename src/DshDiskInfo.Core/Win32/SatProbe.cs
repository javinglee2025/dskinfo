using DshDiskInfo.Core.Parsing;

namespace DshDiskInfo.Core.Win32;

public sealed record SatIdentity(string Model, string Serial, string? Fw);

/// <summary>
/// USB 桥 SCSI SAT 直通身份识别(移植自 dsh-hardware-info Get-UsbSatIdentity)。
/// Win32/WMI 对 USB 桥接盘只返回桥芯片信息,真实盘体身份须经 SCSI PASS THROUGH DIRECT
/// 发 ATA PASS-THROUGH(16) 内嵌 IDENTIFY DEVICE(0xEC)穿透桥接(与 smartmontools -d sat 同一机制)。
/// 需管理员;失败返回 null(保留桥上报信息)。
/// </summary>
public static class SatProbe
{
    public static SatIdentity? Query(int index)
    {
        IntPtr h = ScsiPassthrough.Open(index);
        if (h == new IntPtr(-1))
        {
            Console.Error.WriteLine($"SAT 直通: 打开 PhysicalDrive{index} 失败(可能非管理员),跳过通道");
            return null;
        }
        try
        {
            byte[]? data = ScsiPassthrough.Run(h, AtaCdb.IdentifyDevice(), 512, $"SAT 直通: PhysicalDrive{index}");
            if (data == null)
            {
                Console.Error.WriteLine($"SAT 直通: PhysicalDrive{index} 重试后仍失败(非 SATA 桥或权限不足),跳过通道");
                return null;
            }

            // IDENTIFY DEVICE:model 字节 54..93(40)、serial 20..39(20)、fw 46..53(8),字交换
            string model = AtaStrings.FromAtaString(data, 54, 40);
            string serial = AtaStrings.FromAtaString(data, 20, 20);
            string fw = AtaStrings.FromAtaString(data, 46, 8);

            // 过滤桥芯片生成的假序列号(含 00000000、5C 前缀、过短)与空模型
            if (model.Length > 0 && serial.Length > 6 && !serial.Contains("00000000") && !serial.StartsWith("5C"))
            {
                return new SatIdentity(model, serial, fw);
            }
            Console.Error.WriteLine($"SAT 直通: PhysicalDrive{index} 返回数据校验失败(桥假序列号或空模型),保留桥上报信息");
            return null;
        }
        finally
        {
            ScsiPassthrough.Close(h);
        }
    }
}
