using System.Runtime.InteropServices;
using DshDiskInfo.Core.Parsing;

namespace DshDiskInfo.Core.Win32;

public sealed record SatIdentity(string Model, string Serial, string? Fw);

/// <summary>
/// USB 桥 SCSI SAT 直通身份识别(移植自 dsh-hardware-info Get-UsbSatIdentity)。
/// Win32/WMI 对 USB 桥接盘只返回桥芯片信息,真实盘体身份须经 SCSI PASS THROUGH DIRECT
/// 发 ATA PASS-THROUGH(16)(CDB 0x85)内嵌 IDENTIFY DEVICE(0xEC)穿透桥接(与 smartmontools -d sat 同一机制)。
/// 需管理员;失败返回 null(保留桥上报信息)。重试 3 次(USB 桥偶发忙/检查条件)。
/// </summary>
public static class SatProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SPTD
    {
        public ushort Length;
        public byte ScsiStatus, PathId, TargetId, Lun, CdbLength, SenseInfoLength, DataIn;
        public uint DataTransferLength, TimeOutValue;
        public IntPtr DataBuffer;
        public uint SenseInfoOffset;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] Cdb;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);

    [DllImport("kernel32.dll", SetLastError = true, EntryPoint = "DeviceIoControl")]
    private static extern bool DeviceIoControlScsi(IntPtr h, uint code, ref SPTD i, uint isz, ref SPTD o, uint osz, out uint ret, IntPtr ov);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr h);

    private static void Log(string msg) => Console.Error.WriteLine(msg);

    public static SatIdentity? Query(int index)
    {
        // 打开设备:先读写(SCSI 直通通常需要),失败退回只读
        string path = $@"\\.\PhysicalDrive{index}";
        IntPtr h = CreateFileW(path, 0xC0000000, 3, IntPtr.Zero, 3, 128, IntPtr.Zero);
        if (h == IntPtr.Zero)
        {
            h = CreateFileW(path, 0x80000000, 3, IntPtr.Zero, 3, 128, IntPtr.Zero);
        }
        if (h == IntPtr.Zero)
        {
            Log($"SAT 直通: 打开 {path} 失败(可能非管理员),跳过通道");
            return null;
        }

        // ATA PASS-THROUGH(16) CDB:0x85 | PIO Data-In | T_DIR/BYT_BLOK/512 | COUNT=1 | DEV=0xA0 | CMD=0xEC
        byte[] cdb = new byte[16];
        cdb[0] = 0x85; cdb[1] = 8; cdb[2] = 0x0E; cdb[6] = 1; cdb[13] = 0xA0; cdb[14] = 0xEC;

        byte[]? data = null;
        for (int attempt = 1; attempt <= 3 && data == null; attempt++)
        {
            SPTD s = default;
            s.Length = (ushort)Marshal.SizeOf<SPTD>();
            s.CdbLength = 16;
            s.DataIn = 1;
            s.DataTransferLength = 512;
            s.TimeOutValue = 10;
            s.Cdb = cdb;
            IntPtr buf = Marshal.AllocHGlobal(512);
            try
            {
                s.DataBuffer = buf;
                bool ok = DeviceIoControlScsi(h, 0x4D014, ref s, s.Length, ref s, s.Length, out uint ret, IntPtr.Zero);
                int werr = Marshal.GetLastWin32Error();
                if (ok && s.ScsiStatus == 0)
                {
                    data = new byte[512];
                    Marshal.Copy(buf, data, 0, 512);
                }
                else
                {
                    Log($"SAT 直通: PhysicalDrive{index} 第 {attempt} 次 IOCTL 未成功(win32={werr} scsiStatus={s.ScsiStatus})");
                    if (attempt < 3) Thread.Sleep(500);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        CloseHandle(h);
        if (data == null)
        {
            Log($"SAT 直通: PhysicalDrive{index} 重试后仍失败(非 SATA 桥或权限不足),跳过通道");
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
        Log($"SAT 直通: PhysicalDrive{index} 返回数据校验失败(桥假序列号或空模型),保留桥上报信息");
        return null;
    }
}
