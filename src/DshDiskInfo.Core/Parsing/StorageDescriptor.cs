namespace DshDiskInfo.Core.Parsing;

/// <summary>STORAGE_DEVICE_DESCRIPTOR 解析结果(IOCTL_STORAGE_QUERY_PROPERTY / StorageDeviceProperty)。</summary>
/// <param name="Model">型号(VendorId + ProductId 拼接,即 WMI Model 的同源拼法)。</param>
/// <param name="SerialNumber">序列号原始形态(NVMe 为 NGUID 编码,须经 SerialParsing 解析链修正)。</param>
/// <param name="FirmwareRevision">固件版本(ProductRevision)。</param>
/// <param name="BusType">STORAGE_BUS_TYPE 原始值,与 MSFT_PhysicalDisk.BusType 编号同源。</param>
/// <param name="RemovableMedia">可移动介质标记。</param>
public sealed record StorageDescriptorInfo(
    string Model,
    string SerialNumber,
    string FirmwareRevision,
    uint BusType,
    bool RemovableMedia);

/// <summary>
/// STORAGE_DEVICE_DESCRIPTOR / STORAGE_DEVICE_SEEK_PENALTY_DESCRIPTOR 的字节级解析(纯函数,可单测)。
/// 布局见 winioctl.h;字符串区跟在 36 字节头之后,偏移相对描述符起始、0 = 未提供、非 NUL 结尾时以返回长度为界。
/// </summary>
public static class StorageDescriptor
{
    /// <summary>STORAGE_BUS_TYPE → MSFT_PhysicalDisk 显示名(两套编号同源;WMI/IOCTL 通道共用)。</summary>
    public static readonly IReadOnlyDictionary<uint, string> BusTypeNames = new Dictionary<uint, string>
    {
        [0] = "Undefined", [1] = "SCSI", [2] = "ATAPI", [3] = "ATA", [4] = "IEEE 1394",
        [5] = "SSA", [6] = "Fibre Channel", [7] = "USB", [8] = "RAID", [9] = "iSCSI",
        [10] = "SAS", [11] = "SATA", [12] = "SD", [13] = "MMC", [14] = "Virtual",
        [15] = "File Backed Virtual", [16] = "Storage Spaces", [17] = "NVMe",
    };

    public static string BusTypeName(uint busType) =>
        BusTypeNames.TryGetValue(busType, out string? name) ? name : $"Unknown({busType})";

    /// <summary>解析 StorageDeviceProperty 描述符;长度不足 36 字节(头)返回 null。</summary>
    public static StorageDescriptorInfo? Parse(byte[] buffer, int length)
    {
        if (buffer.Length < 36 || length < 36) return null;
        string vendor = ReadString(buffer, length, BitConverter.ToUInt32(buffer, 12));
        string product = ReadString(buffer, length, BitConverter.ToUInt32(buffer, 16));
        string model = (vendor + " " + product).Trim();
        return new StorageDescriptorInfo(
            Model: model,
            SerialNumber: ReadString(buffer, length, BitConverter.ToUInt32(buffer, 24)),
            FirmwareRevision: ReadString(buffer, length, BitConverter.ToUInt32(buffer, 20)),
            BusType: BitConverter.ToUInt32(buffer, 28),
            RemovableMedia: buffer[10] != 0);
    }

    /// <summary>解析 SeekPenalty 描述符:true=有寻道惩罚(HDD)/false=无(SSD)/null=查询不可用。</summary>
    public static bool? ParseSeekPenalty(byte[] buffer, int length) =>
        length >= 9 ? buffer[8] != 0 : null;

    /// <summary>从 DISK_GEOMETRY_EX 提取 DiskSize(偏移 24,紧跟 24 字节 DISK_GEOMETRY 头);
    /// 几何容量按柱面对齐,略大于精确值——仅作 GET_LENGTH_INFO 被拒(非提权)时的兜底。</summary>
    public static long? ParseGeometrySize(byte[] buffer, int length) =>
        length >= 32 ? BitConverter.ToInt64(buffer, 24) : null;

    private static string ReadString(byte[] buffer, int length, uint offset)
    {
        if (offset == 0 || offset >= length) return "";
        int end = (int)offset;
        int limit = Math.Min(length, buffer.Length);
        while (end < limit && buffer[end] != 0) end++;
        char[] chars = new char[end - (int)offset];
        for (int i = 0; i < chars.Length; i++)
        {
            byte b = buffer[(int)offset + i];
            chars[i] = b is >= 0x20 and <= 0x7E ? (char)b : ' ';
        }
        return new string(chars).Trim();
    }
}
