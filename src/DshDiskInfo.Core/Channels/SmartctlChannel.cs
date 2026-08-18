using System.Diagnostics;

namespace DshDiskInfo.Core.Channels;

/// <summary>smartctl 定位(自定义路径 → 固定安装位置 → PATH)与调用(-A --json 直接 → -d sat → -d nvme)。
/// 退出码是位掩码:坏盘时仍可能输出完整有效数据,按 JSON 是否含属性表判定成败,不以退出码判失败。</summary>
public static class SmartctlChannel
{
    private static readonly string[] FixedPaths =
    {
        @"C:\Program Files\smartmontools\bin\smartctl.exe",
        @"C:\Program Files (x86)\smartmontools\bin\smartctl.exe",
        @"C:\smartmontools\bin\smartctl.exe",
        @"C:\ProgramData\chocolatey\bin\smartctl.exe",
    };

    public static string? Resolve(string? customPath)
    {
        if (!string.IsNullOrEmpty(customPath) && File.Exists(customPath)) return customPath;
        foreach (string p in FixedPaths)
        {
            if (File.Exists(p)) return p;
        }
        string? pathVar = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrEmpty(pathVar))
        {
            foreach (string dir in pathVar.Split(';'))
            {
                if (dir.Length == 0) continue;
                try
                {
                    string candidate = Path.Combine(dir.Trim().Trim('"'), "smartctl.exe");
                    if (File.Exists(candidate))
                    {
                        Console.Error.WriteLine("smartctl 仅在 PATH 上找到:存在搜索顺序劫持风险,建议安装到固定位置");
                        return candidate;
                    }
                }
                catch (ArgumentException) { }
            }
        }
        return null;
    }

    public static SmartctlSmart? Get(int index, string? customPath)
    {
        string? exe = Resolve(customPath);
        if (exe == null) return null;
        string dev = $@"\\.\PhysicalDrive{index}";
        string[][] attempts =
        {
            new[] { "-A", "--json", dev },
            new[] { "-A", "--json", "-d", "sat", dev },
            new[] { "-A", "--json", "-d", "nvme", dev },
        };
        foreach (string[] a in attempts)
        {
            string text = RunCapture(exe, a);
            if (text.Length == 0) continue;
            SmartctlSmart? result = SmartctlJsonParser.Parse(text);
            if (result != null) return result;
        }
        return null;
    }

    private static string RunCapture(string exe, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8,
            };
            foreach (string a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return "";
            string output = p.StandardOutput.ReadToEnd();
            if (!p.WaitForExit(30000)) { try { p.Kill(); } catch { } }
            return output;
        }
        catch
        {
            return "";
        }
    }
}
