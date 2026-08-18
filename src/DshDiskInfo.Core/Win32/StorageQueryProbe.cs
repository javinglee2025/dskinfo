using System.Runtime.InteropServices;
using DshDiskInfo.Core.Channels;
using DshDiskInfo.Core.Parsing;

namespace DshDiskInfo.Core.Win32;

/// <summary>
/// 身份通道直通(阶段 3):IOCTL_STORAGE_QUERY_PROPERTY(StorageDeviceProperty 描述符)
/// + IOCTL_DISK_GET_LENGTH_INFO(容量)+ SeekPenalty(介质推断),移植 NvmeProbe 的
/// 零访问权限打开方式(DesiredAccess=0,未提权可用)。枚举按 \\.\PhysicalDriveN
/// 顺序探测,编号连续、首个打开失败即止——是 WMI Win32_DiskDrive 的原生替代,
/// 也是 NativeAOT 形态下的唯一身份来源(System.Management 与 AOT 运行时不兼容)。
/// </summary>
public static class StorageQueryProbe
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, byte[] lpInBuffer, uint nInBufferSize, byte[] lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static readonly IntPtr InvalidHandle = new(-1);

    /// <summary>枚举全部物理盘身份;IOCTL 不可用(句柄被拒等)时返回空列表,由上层回退 WMI。</summary>
    public static List<Win32DiskDrive> EnumerateDisks()
    {
        var list = new List<Win32DiskDrive>();
        for (uint i = 0; i < 64; i++)
        {
            IntPtr h = OpenDevice(i);
            if (h == InvalidHandle) break;
            try
            {
                var desc = QueryDescriptor(h);
                string bus = StorageDescriptor.BusTypeName(desc?.BusType ?? 0);
                string model = desc?.Model ?? "";
                string serial = desc?.SerialNumber ?? "";
                string fw = desc?.FirmwareRevision ?? "";
                // NVMe:Identify Controller 直通(免提权)给真实型号/序列号/固件,
                // 优于描述符(其序列号为 NGUID 编码形态);失败保留描述符值
                if (desc?.BusType == 17)
                {
                    byte[]? identify = NvmeProbe.QueryIdentifyController(i);
                    var id = identify == null ? null : NvmeIdentify.Parse(identify);
                    if (id != null)
                    {
                        model = id.Model.Length > 0 ? id.Model : model;
                        serial = id.Serial.Length > 0 ? id.Serial : serial;
                        fw = id.Firmware.Length > 0 ? id.Firmware : fw;
                    }
                }
                list.Add(new Win32DiskDrive
                {
                    Index = (int)i,
                    Model = model,
                    SerialNumber = serial,
                    FirmwareRevision = fw,
                    InterfaceType = "",   // WMI 独有字段,直通形态留空(总线类型见 BusType)
                    MediaType = InferMediaType(h, desc?.BusType),
                    Size = QueryLength(h),
                    Status = "",          // WMI 独有字段
                    PnpDeviceId = "",     // WMI 独有字段(NVMe 判定/虚拟盘识别改由总线承担)
                    BusType = bus,
                    Source = "storage_query_property",
                });
            }
            finally
            {
                CloseHandle(h);
            }
        }
        return list;
    }

    private static IntPtr OpenDevice(uint index)
    {
        const uint OPEN_EXISTING = 3;
        const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        const uint FILE_SHARE_READ_WRITE = 0x03;
        IntPtr h = CreateFileW(@"\\.\PhysicalDrive" + index.ToString(), 0, FILE_SHARE_READ_WRITE,
            IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
        return h == InvalidHandle ? InvalidHandle : h;
    }

    /// <summary>两步查询:先取 8 字节 STORAGE_DESCRIPTOR_HEADER 获知 Size,再取完整描述符。
    /// 输入缓冲须为 sizeof(STORAGE_PROPERTY_QUERY)=12(PropertyId+QueryType+AdditionalParameters[1] 对齐),
    /// 少于此驱动报 ERROR_BAD_LENGTH(24)。</summary>
    private static StorageDescriptorInfo? QueryDescriptor(IntPtr h)
    {
        const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
        const uint STORAGE_DEVICE_PROPERTY = 0;      // PropertyId
        const uint PROPERTY_STANDARD_QUERY = 0;      // QueryType
        byte[] query = new byte[12];
        Array.Copy(BitConverter.GetBytes(STORAGE_DEVICE_PROPERTY), 0, query, 0, 4);
        Array.Copy(BitConverter.GetBytes(PROPERTY_STANDARD_QUERY), 0, query, 4, 4);

        byte[] header = new byte[8];
        if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, query, 12, header, 8, out uint hr, IntPtr.Zero) || hr < 8)
            return null;
        uint size = BitConverter.ToUInt32(header, 4);
        if (size < 36 || size > 65536) return null;

        byte[] buf = new byte[size];
        if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, query, 12, buf, size, out uint returned, IntPtr.Zero))
            return null;
        return StorageDescriptor.Parse(buf, (int)Math.Min(returned, size));
    }

    /// <summary>容量:GET_LENGTH_INFO(精确,需读权限,非提权被拒 err5)→
    /// GET_DRIVE_GEOMETRY_EX(几何对齐,免提权恒可用)兜底。</summary>
    private static long QueryLength(IntPtr h)
    {
        const uint IOCTL_DISK_GET_LENGTH_INFO = 0x7405C;
        byte[] buf = new byte[8];
        if (DeviceIoControl(h, IOCTL_DISK_GET_LENGTH_INFO, Array.Empty<byte>(), 0, buf, 8, out uint returned, IntPtr.Zero) && returned >= 8)
            return BitConverter.ToInt64(buf, 0);

        const uint IOCTL_DISK_GET_DRIVE_GEOMETRY_EX = 0x700A0;
        byte[] geo = new byte[4096];
        if (DeviceIoControl(h, IOCTL_DISK_GET_DRIVE_GEOMETRY_EX, Array.Empty<byte>(), 0, geo, 4096, out returned, IntPtr.Zero))
            return StorageDescriptor.ParseGeometrySize(geo, (int)returned) ?? 0;
        return 0;
    }

    /// <summary>介质推断:NVMe → SSD;其余按寻道惩罚(有=HDD/无=SSD);查询失败 Unspecified。</summary>
    private static string InferMediaType(IntPtr h, uint? busType)
    {
        if (busType == 17) return "SSD"; // BusTypeNvme
        const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
        const uint STORAGE_DEVICE_SEEK_PENALTY_PROPERTY = 7;
        byte[] query = new byte[12];
        Array.Copy(BitConverter.GetBytes(STORAGE_DEVICE_SEEK_PENALTY_PROPERTY), 0, query, 0, 4);
        Array.Copy(BitConverter.GetBytes(0u), 0, query, 4, 4);
        byte[] buf = new byte[16];
        if (!DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, query, 12, buf, 16, out uint returned, IntPtr.Zero))
            return "Unspecified";
        return StorageDescriptor.ParseSeekPenalty(buf, (int)returned) switch
        {
            true => "HDD",
            false => "SSD",
            null => "Unspecified",
        };
    }
}
