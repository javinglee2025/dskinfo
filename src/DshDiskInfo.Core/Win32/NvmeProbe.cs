using System.Runtime.InteropServices;

namespace DshDiskInfo.Core.Win32;

/// <summary>
/// NVMe SMART/Health Log Page (02h) 直通查询,移植自 dsh-hardware-info 内嵌 C#(DshNvmeProbe)。
/// IOCTL_STORAGE_QUERY_PROPERTY + StorageDeviceProtocolSpecificProperty;FILE_ANY_ACCESS
/// 查询、零访问权限打开设备即可,未提权环境也可成功(实测)。
/// </summary>
public static class NvmeProbe
{
    private const uint NVME_DATA_TYPE_IDENTIFY = 1;
    private const uint NVME_DATA_TYPE_LOG_PAGE = 2;
    private const uint NVME_LOG_ID_SMART_HEALTH = 0x02;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFileW(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(IntPtr hDevice, uint dwIoControlCode, byte[] lpInBuffer, uint nInBufferSize, byte[] lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>返回 512 字节健康日志页;失败返回 null。缓冲布局遵循 MSDN NVMe 示例:
    /// STORAGE_PROTOCOL_SPECIFIC_DATA 覆盖在 STORAGE_PROPERTY_QUERY.AdditionalParameters(偏移 8)处。</summary>
    public static byte[]? QueryHealthLog(uint driveIndex)
    {
        return QueryProtocolSpecific(driveIndex, NVME_DATA_TYPE_LOG_PAGE, NVME_LOG_ID_SMART_HEALTH, 0, 512);
    }

    /// <summary>返回 4096 字节 Identify Controller 数据(免提权,实测);失败返回 null。
    /// ReqValue 为 NVMe Identify 的 CNS 值:1 = 控制器(实测 6=admin opcode 反而返回全零)。</summary>
    public static byte[]? QueryIdentifyController(uint driveIndex)
    {
        return QueryProtocolSpecific(driveIndex, NVME_DATA_TYPE_IDENTIFY, 1, 0, 4096);
    }

    /// <summary>返回 4096 字节 Identify Namespace 数据(CNS=0,免提权);失败返回 null。
    /// NSZE(命名空间大小)× 当前 LBA 格式 = 精确容量,是几何对齐值之外的非提权精确来源。</summary>
    public static byte[]? QueryIdentifyNamespace(uint driveIndex)
    {
        return QueryProtocolSpecific(driveIndex, NVME_DATA_TYPE_IDENTIFY, 0, 0, 4096);
    }

    private static byte[]? QueryProtocolSpecific(uint driveIndex, uint dataType, uint requestValue, uint subValue, uint dataLength)
    {
        const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x2D1400;
        const uint STORAGE_DEVICE_PROTOCOL_SPECIFIC_PROPERTY = 50;
        const uint PROTOCOL_TYPE_NVME = 3;
        const uint OPEN_EXISTING = 3;
        const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        const uint FILE_SHARE_READ_WRITE = 0x03;
        int spsdSize = 40;
        int total = 8 + spsdSize + 4096;
        byte[] inBuf = new byte[total];
        uint[] fields = new uint[12]
        {
            STORAGE_DEVICE_PROTOCOL_SPECIFIC_PROPERTY, // PropertyId
            0,                                         // QueryType
            PROTOCOL_TYPE_NVME,                        // ProtocolType
            dataType,                                  // DataType
            requestValue,                              // ProtocolDataRequestValue(日志页 Id / Identify CNS)
            subValue,                                  // ProtocolDataRequestSubValue
            (uint)spsdSize,                            // ProtocolDataOffset
            dataLength,                                // ProtocolDataLength
            0, 0, 0, 0                                 // FixedProtocolReturnData, SubValue2, SubValue3, Reserved
        };
        for (int i = 0; i < fields.Length; i++)
        {
            byte[] b = BitConverter.GetBytes(fields[i]);
            Array.Copy(b, 0, inBuf, i * 4, 4);
        }
        string path = @"\\.\PhysicalDrive" + driveIndex.ToString();
        IntPtr h = CreateFileW(path, 0, FILE_SHARE_READ_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
        if (h == IntPtr.Zero || h == new IntPtr(-1)) { return null; }
        byte[] outBuf = new byte[total];
        uint returned = 0;
        bool ok = DeviceIoControl(h, IOCTL_STORAGE_QUERY_PROPERTY, inBuf, (uint)inBuf.Length, outBuf, (uint)outBuf.Length, out returned, IntPtr.Zero);
        CloseHandle(h);
        if (!ok) { return null; }
        // STORAGE_PROTOCOL_DATA_DESCRIPTOR: Version(4) + Size(4) + ProtocolSpecificData(40)
        if (returned < 48) { return null; }
        uint version = BitConverter.ToUInt32(outBuf, 0);
        uint size = BitConverter.ToUInt32(outBuf, 4);
        if (version != 48 || size != 48) { return null; }
        // ProtocolDataOffset/Length 在 STORAGE_PROTOCOL_SPECIFIC_DATA 内;数据相对其起始(偏移 8)放置
        uint protoOffset = BitConverter.ToUInt32(outBuf, 8 + 16);
        uint protoLength = BitConverter.ToUInt32(outBuf, 8 + 20);
        if (protoOffset < (uint)spsdSize || protoLength < dataLength) { return null; }
        if (returned < 8 + protoOffset + dataLength) { return null; }
        byte[] data = new byte[dataLength];
        Array.Copy(outBuf, (int)(8 + protoOffset), data, 0, (int)dataLength);
        return data;
    }
}
