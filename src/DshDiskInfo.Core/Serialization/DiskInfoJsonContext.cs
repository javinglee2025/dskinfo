using System.Text.Json.Serialization;
using DshDiskInfo.Core.Model;

namespace DshDiskInfo.Core.Serialization;

/// <summary>契约 v1 的源生成序列化上下文(NativeAOT 兼容,禁用反射回退)。</summary>
[JsonSourceGenerationOptions(WriteIndented = false)]
[JsonSerializable(typeof(DiskInfoEnvelope))]
public sealed partial class DiskInfoJsonContext : JsonSerializerContext;
