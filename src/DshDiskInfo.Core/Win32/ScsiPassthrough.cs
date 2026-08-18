using System.Runtime.InteropServices;
using DshDiskInfo.Core.Parsing;

namespace DshDiskInfo.Core.Win32;

/// <summary>
/// SCSI PASS THROUGH DIRECT(IOCTL_SCSI_PASS_THROUGH_DIRECT)通用直通层:
/// 打开设备(读写优先、失败退只读——SCSI 直通通常需要读写权限,即管理员)后
/// 以 ATA PASS-THROUGH(16) CDB 收发数据。USB 桥偶发忙/检查条件,重试 3 次。
/// SatProbe(身份)与 AtaSmartProbe(SMART 属性/阈值)共用。
/// </summary>
internal static class ScsiPassthrough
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

    private static readonly IntPtr InvalidHandle = new(-1);

    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_READ_WRITE = 0xC0000000;
    private const uint IOCTL_SCSI_PASS_THROUGH_DIRECT = 0x4D014;

    /// <summary>打开 PhysicalDrive(读写优先,失败退只读);失败返回 -1 句柄。</summary>
    public static IntPtr Open(int index)
    {
        string path = $@"\\.\PhysicalDrive{index}";
        IntPtr h = CreateFileW(path, GENERIC_READ_WRITE, 3, IntPtr.Zero, 3, 128, IntPtr.Zero);
        if (h == InvalidHandle)
            h = CreateFileW(path, GENERIC_READ, 3, IntPtr.Zero, 3, 128, IntPtr.Zero);
        return h;
    }

    public static void Close(IntPtr h)
    {
        if (h != InvalidHandle) CloseHandle(h);
    }

    /// <summary>执行 PIO Data-In 直通,返回 dataLen 字节;重试后仍失败返回 null。诊断走 stderr。
    /// attempts:默认 3(身份/SMART,桥偶发忙);容量探测等轻量用途可传 1 避免无谓的退避等待。</summary>
    public static byte[]? Run(IntPtr h, byte[] cdb, int dataLen, string label, int attempts = 3)
    {
        byte[]? data = null;
        for (int attempt = 1; attempt <= attempts && data == null; attempt++)
        {
            SPTD s = default;
            s.Length = (ushort)Marshal.SizeOf<SPTD>();
            s.CdbLength = 16;
            s.DataIn = 1;
            s.DataTransferLength = (uint)dataLen;
            s.TimeOutValue = 10;
            s.Cdb = cdb;
            IntPtr buf = Marshal.AllocHGlobal(dataLen);
            try
            {
                s.DataBuffer = buf;
                bool ok = DeviceIoControlScsi(h, IOCTL_SCSI_PASS_THROUGH_DIRECT, ref s, s.Length, ref s, s.Length, out uint ret, IntPtr.Zero);
                int werr = Marshal.GetLastWin32Error();
                if (ok && s.ScsiStatus == 0)
                {
                    data = new byte[dataLen];
                    Marshal.Copy(buf, data, 0, dataLen);
                }
                else
                {
                    Console.Error.WriteLine($"{label}: 第 {attempt} 次 IOCTL 未成功(win32={werr} scsiStatus={s.ScsiStatus})");
                    if (attempt < attempts) Thread.Sleep(500);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        return data;
    }
}
