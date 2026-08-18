using DshDiskInfo.Core.Health;
using DshDiskInfo.Core.Model;

namespace DshDiskInfo.Core.Channels;

public sealed record NvmeSmart(IReadOnlyList<SmartAttribute> Attrs, int? Temp, long? Poh, HealthStatus Health);

/// <summary>NVMe SMART/Health Log (02h) 512 字节布局解析。128-bit 字段取低 64 位(消费级足够);全零页 = 桥/驱动未返回真实数据。</summary>
public static class NvmeLogParser
{
    private static SmartAttribute Attr(int id, string name, long raw, int current, int worst, int threshold, bool critical, string status) =>
        new(id, name, raw, current, worst, threshold, critical, status);

    public static NvmeSmart? Parse(byte[] log)
    {
        if (log == null || log.Length < 512) return null;
        if (log.Sum(b => (long)b) == 0) return null;

        int critWarn = log[0];
        ushort tempK = BitConverter.ToUInt16(log, 1);
        int spare = log[3];
        int spareTh = log[4];
        int used = log[5];
        long dataUnitsRead = BitConverter.ToInt64(log, 32);
        long dataUnitsWritten = BitConverter.ToInt64(log, 48);
        long powerCycles = BitConverter.ToInt64(log, 112);
        long powerOnHours = BitConverter.ToInt64(log, 128);
        long mediaErrors = BitConverter.ToInt64(log, 160);

        int? tempC = tempK >= 273 && tempK <= 400 ? tempK - 273 : null;

        var attrs = new List<SmartAttribute>();
        int critCur = critWarn == 0 ? 100 : 0;
        string critStatus = critWarn != 0 ? "Bad" : "Good";
        attrs.Add(Attr(250, "严重警告标志", critWarn, critCur, critCur, 1, true, critStatus));
        string spareStatus = spare <= spareTh ? "Bad" : spare < 10 ? "Warning" : "Good";
        attrs.Add(Attr(251, "可用备用空间", spare, spare, spare, spareTh, true, spareStatus));
        int usedCur = used > 100 ? 0 : 100 - used;
        string usedStatus = used >= 100 ? "Bad" : used >= 90 ? "Warning" : "Good";
        attrs.Add(Attr(252, "已用寿命百分比", used, usedCur, usedCur, 90, true, usedStatus));
        if (tempC != null)
        {
            int tempCurrent = tempC < 50 ? 100 : 100 - (tempC.Value - 50);
            if (tempCurrent < 0) tempCurrent = 0;
            string tempStatus = tempC >= 55 ? "Warning" : "Good";
            attrs.Add(Attr(194, "温度", tempC.Value, tempCurrent, tempCurrent, 55, false, tempStatus));
        }
        attrs.Add(Attr(9, "上电累计时间", powerOnHours, 100, 100, 0, false, "Good"));
        attrs.Add(Attr(12, "电源周期计数", powerCycles, 100, 100, 0, false, "Good"));
        // NVMe 数据单位 = 1000 × 512 字节(NVMe 规范),换算为 512 字节 LBA 数
        attrs.Add(Attr(241, "LBA 写入总计", dataUnitsWritten * 1000, 100, 100, 0, false, "Good"));
        attrs.Add(Attr(242, "LBA 读取总计", dataUnitsRead * 1000, 100, 100, 0, false, "Good"));
        int mediaCur = mediaErrors == 0 ? 100 : 0;
        string mediaStatus = mediaErrors > 0 ? "Warning" : "Good";
        attrs.Add(Attr(255, "介质错误计数", mediaErrors, mediaCur, mediaCur, 1, true, mediaStatus));

        return new NvmeSmart(attrs, tempC, powerOnHours, HealthStatus.Unknown);
    }
}
