using System.Text.Json;
using System.Text.RegularExpressions;
using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;

namespace DshDiskInfo.Core.Channels;

public sealed record SmartctlSmart(IReadOnlyList<SmartAttribute> Attrs, int? Temp, long? Poh);

/// <summary>smartctl -A --json 输出解析(ATA 属性表 / NVMe 健康日志映射),移植自 dsh-hardware-info Get-SmartctlSmart 的解析段。</summary>
public static partial class SmartctlJsonParser
{
    [GeneratedRegex("^[0-9A-Fa-f]+$")]
    private static partial Regex HexOnly();

    public static SmartctlSmart? Parse(string jsonText)
    {
        using var doc = TryParse(jsonText);
        if (doc == null) return null;
        var root = doc.RootElement;

        // ATA 属性表(ata_smart_attributes.table)
        if (root.TryGetProperty("ata_smart_attributes", out var section) &&
            section.TryGetProperty("table", out var table) &&
            table.ValueKind == JsonValueKind.Array)
        {
            var attrs = new List<SmartAttribute>();
            foreach (var entry in table.EnumerateArray())
            {
                if (!entry.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) continue;
                int id = idEl.GetInt32();
                string name = entry.TryGetProperty("name", out var nameEl) ? nameEl.GetString() ?? "" : "";
                long raw = 0;
                if (entry.TryGetProperty("raw", out var rawEl))
                {
                    if (rawEl.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.Number)
                    {
                        raw = v.GetInt64();
                    }
                    else if (rawEl.TryGetProperty("string", out var s))
                    {
                        string? str = s.GetString();
                        if (!string.IsNullOrEmpty(str))
                        {
                            string hexStr = str.TrimStart('0', 'x');
                            if (HexOnly().IsMatch(hexStr))
                            {
                                try { raw = Convert.ToInt64(hexStr, 16); } catch (OverflowException) { }
                            }
                        }
                    }
                }
                int current = GetIntOr(entry, "value", 100);
                int worst = GetIntOr(entry, "worst", 100);
                int threshold = GetIntOr(entry, "thresh", 0);
                attrs.Add(new SmartAttribute(
                    Id: id,
                    Name: name,
                    RawValue: raw,
                    Current: current,
                    Worst: worst,
                    Threshold: threshold,
                    IsCritical: SmartRules.IsCriticalAttr(id),
                    Status: SmartRules.GetAttrStatus(current, threshold)));
            }
            if (attrs.Count > 0) return new SmartctlSmart(attrs, Temp: null, Poh: null);
        }

        // NVMe 健康日志映射(nvme_smart_health_information_log)
        if (root.TryGetProperty("nvme_smart_health_information_log", out var n))
        {
            int tempC = GetIntOr(n, "temperature", 0);
            int used = GetIntOr(n, "percentage_used", 0);
            int spare = GetIntOr(n, "available_spare", 100);
            int spareTh = GetIntOr(n, "available_spare_threshold", 10);
            long readUnits = GetLongOr(n, "data_units_read", 0);
            long writeUnits = GetLongOr(n, "data_units_written", 0);
            long mediaErr = GetLongOr(n, "media_errors", 0);
            long nvmePoh = GetLongOr(n, "power_on_hours", 0);
            long cycles = GetLongOr(n, "power_cycles", 0);
            int critWarn = GetIntOr(n, "critical_warning", 0);

            var attrs = new List<SmartAttribute>();
            int tempCurrent = tempC < 50 ? 100 : 100 - (tempC - 50);
            if (tempCurrent < 0) tempCurrent = 0;
            string tempStatus = tempC >= 55 ? "Warning" : "Good";
            attrs.Add(new SmartAttribute(194, "温度", tempC, tempCurrent, tempCurrent, 55, false, tempStatus));
            attrs.Add(new SmartAttribute(9, "上电累计时间", nvmePoh, 100, 100, 0, false, "Good"));
            int critCur = critWarn == 0 ? 100 : 0;
            string critStatus = critWarn != 0 ? "Bad" : "Good";
            attrs.Add(new SmartAttribute(250, "严重警告标志", critWarn, critCur, critCur, 1, true, critStatus));
            string spareStatus = spare <= spareTh ? "Bad" : spare < 10 ? "Warning" : "Good";
            attrs.Add(new SmartAttribute(251, "可用备用空间", spare, spare, spare, spareTh, true, spareStatus));
            int usedCur = used > 100 ? 0 : 100 - used;
            string usedStatus = used >= 100 ? "Bad" : used >= 90 ? "Warning" : "Good";
            attrs.Add(new SmartAttribute(252, "已用寿命百分比", used, usedCur, usedCur, 90, true, usedStatus));
            // NVMe 数据单位 = 1000 × 512 字节(NVMe 规范),此处换算为 512 字节 LBA 数
            attrs.Add(new SmartAttribute(241, "LBA 写入总计", writeUnits * 1000, 100, 100, 0, false, "Good"));
            attrs.Add(new SmartAttribute(242, "LBA 读取总计", readUnits * 1000, 100, 100, 0, false, "Good"));
            attrs.Add(new SmartAttribute(12, "电源周期计数", cycles, 100, 100, 0, false, "Good"));
            int mediaCur = mediaErr == 0 ? 100 : 0;
            string mediaStatus = mediaErr > 0 ? "Warning" : "Good";
            attrs.Add(new SmartAttribute(255, "介质错误计数", mediaErr, mediaCur, mediaCur, 1, true, mediaStatus));

            int? headTemp = tempC >= 1 && tempC <= 120 ? tempC : null;
            return new SmartctlSmart(attrs, headTemp, nvmePoh);
        }

        return null;
    }

    private static JsonDocument? TryParse(string text)
    {
        try { return JsonDocument.Parse(text); }
        catch (JsonException) { return null; }
    }

    private static int GetIntOr(JsonElement o, string prop, int fallback)
    {
        if (o.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetInt32(out int v)) return v;
        }
        return fallback;
    }

    private static long GetLongOr(JsonElement o, string prop, long fallback)
    {
        if (o.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number)
        {
            if (el.TryGetInt64(out long v)) return v;
        }
        return fallback;
    }
}
