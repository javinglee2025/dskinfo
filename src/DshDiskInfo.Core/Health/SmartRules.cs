using DshDiskInfo.Core.Model;

namespace DshDiskInfo.Core.Health;

/// <summary>
/// ATA SMART 判定规则(阈值、温度警戒、最差值合并)与属性名称表。
/// 移植自 dsh-hardware-info scripts/Get-DiskHardwareInfo.ps1 的规则层,
/// 判定语义以 docs/DESIGN.md(源仓)与 docs/CONTRACT.md(本仓)为准。
/// </summary>
public static class SmartRules
{
    private static readonly IReadOnlyDictionary<int, string> AttrNames = new Dictionary<int, string>
    {
        [1] = "读取错误率",
        [2] = "吞吐性能",
        [3] = "起旋时间",
        [4] = "起停次数",
        [5] = "重分配扇区计数",
        [7] = "寻道错误率",
        [8] = "寻道时间性能",
        [9] = "上电累计时间",
        [10] = "起旋重试次数",
        [12] = "电源周期计数",
        [175] = "坏块计数",
        [176] = "擦除计数",
        [177] = "磨损均衡计数",
        [178] = "预期寿命",
        [179] = "已用保留块",
        [180] = "编程失败计数",
        [181] = "编程失败计数(总计)",
        [182] = "擦除失败计数",
        [187] = "报告不可纠正错误",
        [188] = "命令超时",
        [189] = "高飞写入",
        [190] = "气流温度",
        [191] = "G-Sense 错误率",
        [192] = "断电缩回计数",
        [193] = "加载/卸载周期",
        [194] = "温度",
        [195] = "硬件 ECC 恢复",
        [196] = "重分配事件计数",
        [197] = "当前待映射扇区",
        [198] = "离线不可纠正扇区",
        [199] = "UltraDMA CRC 错误",
        [200] = "写入错误率",
        [201] = "软读取错误率",
        [202] = "数据地址标记错误",
        [203] = "耗尽取消计数",
        [204] = "软 ECC 纠正率",
        [205] = "热膨胀率",
        [206] = "飞高",
        [207] = "旋转高电流",
        [208] = "旋转脉冲",
        [209] = "离线寻道性能",
        [210] = "振动",
        [211] = "振动导致的写入错误",
        [212] = "振动导致的读取错误",
        [220] = "磁盘偏移",
        [221] = "G-Sense/振动",
        [222] = "已加载小时数",
        [223] = "加载/卸载重试计数",
        [224] = "负载摩擦",
        [225] = "加载/卸载周期计数",
        [226] = "加载时间",
        [227] = "扭矩放大计数",
        [228] = "断电缩回周期",
        [230] = "GMR 磁头振幅",
        [231] = "寿命剩余",
        [232] = "耐久性剩余",
        [233] = "介质磨损指示器",
        [234] = "平均擦除计数",
        [235] = "良好块计数",
        [240] = "磁头飞行小时数",
        [241] = "LBA 写入总计",
        [242] = "LBA 读取总计",
        [250] = "读取错误重试率",
    };

    /// <summary>关键故障预警属性集(业界通用)。</summary>
    private static readonly HashSet<int> CriticalIds = new() { 5, 187, 196, 197, 198, 177, 178, 179, 231, 233 };

    public static string GetAttrName(int id) =>
        AttrNames.TryGetValue(id, out var name) ? name
        : id >= 170 && id <= 254 ? "厂商特定"
        : $"未知属性({id})";

    public static bool IsCriticalAttr(int id) => CriticalIds.Contains(id);

    /// <summary>单属性状态:阈值 &gt; 0 且当前值 ≤ 阈值 → Bad;当前值 ≤ 阈值+10 → Warning;否则 Good。</summary>
    public static string GetAttrStatus(int current, int threshold)
    {
        if (threshold > 0 && current <= threshold) return "Bad";
        if (current <= threshold + 10) return "Warning";
        return "Good";
    }

    /// <summary>健康合并(取最差值)。枚举序 Unknown&lt;Good&lt;Warning&lt;Bad 即 ps1 判定表。</summary>
    public static HealthStatus Merge(HealthStatus a, HealthStatus b) =>
        (HealthStatus)Math.Max((int)a, (int)b);

    /// <summary>基于属性表评估健康;温度用属性 194/190 原始值低字节,阈值缺省 55°C(≥55 Warning,≥60 Bad)。</summary>
    public static HealthStatus AssessHealth(IReadOnlyList<SmartAttribute> attributes)
    {
        bool hasWarning = false;
        bool hasBad = false;
        foreach (var a in attributes)
        {
            if (a.Status == "Bad")
            {
                if (a.IsCritical) hasBad = true; else hasWarning = true;
            }
            else if (a.Status == "Warning")
            {
                hasWarning = true;
            }
            if (a.Id is 194 or 190)
            {
                int temp = (int)(a.RawValue & 0xFF);
                int th = a.Threshold > 0 ? a.Threshold : 55;
                if (temp >= th)
                {
                    if (temp >= th + 5) hasBad = true; else hasWarning = true;
                }
            }
        }
        if (hasBad) return HealthStatus.Bad;
        if (hasWarning) return HealthStatus.Warning;
        if (attributes.Count == 0) return HealthStatus.Unknown;
        return HealthStatus.Good;
    }

    /// <summary>温度提取(属性 194/190,原始值低字节,15..120°C 视为有效)。</summary>
    public static int? TempFromAttrs(IReadOnlyList<SmartAttribute> attributes)
    {
        foreach (var a in attributes)
        {
            if (a.Id is 194 or 190)
            {
                int t = (int)(a.RawValue & 0xFF);
                if (t >= 15 && t <= 120) return t;
            }
        }
        return null;
    }

    /// <summary>按属性 ID 取原始值。</summary>
    public static long? ValueFromAttrs(IReadOnlyList<SmartAttribute> attributes, int id)
    {
        foreach (var a in attributes)
        {
            if (a.Id == id) return a.RawValue;
        }
        return null;
    }

    /// <summary>虚拟盘识别:型号含 virtual/虚拟、PNP 含 VIRTUAL 或 SWD\ 前缀、总线为 File Backed Virtual。</summary>
    public static bool IsVirtualDisk(string model, string pnp, string bus)
    {
        if (model.ToLowerInvariant().Contains("virtual")) return true;
        if (model.Contains("虚拟")) return true;
        string pnpUpper = pnp.ToUpperInvariant();
        if (pnpUpper.Contains("VIRTUAL")) return true;
        if (pnpUpper.StartsWith("SWD\\", StringComparison.Ordinal)) return true;
        if (bus == "File Backed Virtual") return true;
        return false;
    }
}
