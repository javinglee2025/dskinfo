using System.Text.Json.Serialization;

namespace DshDiskInfo.Core.Model;

/// <summary>健康状态。枚举序即合并优先级(取最差值 = 取最大值),与 ps1 Merge-Health 判定表一致。</summary>
public enum HealthStatus
{
    Unknown = 0,
    Good = 1,
    Warning = 2,
    Bad = 3,
}

public static class HealthStatusText
{
    public static string ToContract(HealthStatus s) => s switch
    {
        HealthStatus.Good => "Good",
        HealthStatus.Warning => "Warning",
        HealthStatus.Bad => "Bad",
        _ => "Unknown",
    };
}

/// <summary>S.M.A.R.T. 属性(输出契约的 attributes[] 元素)。</summary>
public sealed record SmartAttribute(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("raw_value")] long RawValue,
    [property: JsonPropertyName("current")] int Current,
    [property: JsonPropertyName("worst")] int Worst,
    [property: JsonPropertyName("threshold")] int Threshold,
    [property: JsonPropertyName("is_critical")] bool IsCritical,
    [property: JsonPropertyName("status")] string Status);

/// <summary>输出契约的 disks[] 元素。字段顺序即 JSON 输出顺序。</summary>
public sealed record DiskInfo(
    [property: JsonPropertyName("device_id")] string DeviceId,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("serial_number")] string SerialNumber,
    [property: JsonPropertyName("firmware_revision")] string FirmwareRevision,
    [property: JsonPropertyName("interface_type")] string InterfaceType,
    [property: JsonPropertyName("bus_type")] string BusType,
    [property: JsonPropertyName("media_type")] string MediaType,
    [property: JsonPropertyName("capacity_bytes")] long CapacityBytes,
    [property: JsonPropertyName("health_status")] string HealthStatus,
    [property: JsonPropertyName("temperature_celsius")] int? TemperatureCelsius,
    [property: JsonPropertyName("power_on_hours")] long? PowerOnHours,
    [property: JsonPropertyName("total_bytes_written")] long? TotalBytesWritten,
    [property: JsonPropertyName("total_bytes_read")] long? TotalBytesRead,
    [property: JsonPropertyName("attributes")] IReadOnlyList<SmartAttribute> Attributes,
    [property: JsonPropertyName("failure_predicted")] bool FailurePredicted,
    [property: JsonPropertyName("is_virtual_disk")] bool IsVirtualDisk,
    [property: JsonPropertyName("data_sources")] IReadOnlyList<string> DataSources,
    [property: JsonPropertyName("error")] string? Error);

/// <summary>stdout JSON 信封(契约 v1)。</summary>
public sealed record DiskInfoEnvelope(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("generated_at")] string GeneratedAt,
    [property: JsonPropertyName("disks")] IReadOnlyList<DiskInfo> Disks);
