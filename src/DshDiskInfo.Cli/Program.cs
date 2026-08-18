using System.Text.Json;
using DshDiskInfo.Core;
using DshDiskInfo.Core.Channels;
using DshDiskInfo.Core.Model;
using DshDiskInfo.Core.Serialization;

if (args.Contains("--help") || args.Contains("-h"))
{
    PrintHelp();
    return 0;
}
if (args.Contains("--version"))
{
    Console.WriteLine("dskinfo 0.2.0");
    return 0;
}

try
{
    Options opts = ParseArgs(args);
    if (!OperatingSystem.IsWindows())
    {
        Console.Error.WriteLine("dskinfo: 仅支持 Windows(环境不可用,退出码 3)");
        return 3;
    }

    var channels = new WindowsChannels(verbose: opts.Verbose);
    List<DiskInfo> disks;
    try
    {
        disks = new DiskInfoExtractor(channels).Extract(
            new ExtractOptions(opts.Indexes.ToArray(), opts.Basic, opts.NoSmartctl, opts.SmartctlPath));
    }
    catch (ChannelEnvironmentException e)
    {
        Console.Error.WriteLine("dskinfo: " + e.Message);
        return 3;
    }

    var envelope = new DiskInfoEnvelope(
        SchemaVersion: 1,
        GeneratedAt: DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
        Disks: disks);

    // stdout:UTF-8 无 BOM、单行紧凑 JSON;诊断一律走 stderr(契约)
    using (var stdout = Console.OpenStandardOutput())
    {
        JsonSerializer.Serialize(stdout, envelope, DiskInfoJsonContext.Default.DiskInfoEnvelope);
        stdout.Flush();
    }
    return 0;
}
catch (ArgumentException e)
{
    Console.Error.WriteLine("dskinfo: " + e.Message);
    PrintHelp();
    return 1;
}
catch (Exception e)
{
    Console.Error.WriteLine("dskinfo: 未捕获错误 - " + e.Message);
    return 1;
}

static Options ParseArgs(string[] args)
{
    var indexes = new List<int>();
    bool basic = false, noSmartctl = false, verbose = false;
    string? smartctlPath = null;
    for (int i = 0; i < args.Length; i++)
    {
        string a = args[i];
        switch (a)
        {
            case "--basic":
                basic = true;
                break;
            case "--no-smartctl":
                noSmartctl = true;
                break;
            case "--verbose":
            case "-v":
                verbose = true;
                break;
            case "--drive-index":
            case "-i":
                if (i + 1 >= args.Length) throw new ArgumentException($"--drive-index 需要参数(如 --drive-index 0 或 --drive-index 0,1,2)");
                foreach (string part in args[++i].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!int.TryParse(part, out int n)) throw new ArgumentException($"盘号无效: {part}");
                    indexes.Add(n);
                }
                break;
            case "--smartctl-path":
                if (i + 1 >= args.Length) throw new ArgumentException("--smartctl-path 需要参数");
                smartctlPath = args[++i];
                break;
            default:
                throw new ArgumentException($"未知参数: {a}");
        }
    }
    return new Options(indexes, basic, noSmartctl, smartctlPath, verbose);
}

static void PrintHelp()
{
    Console.Error.WriteLine("""
        dskinfo - Windows 物理磁盘硬件信息与 S.M.A.R.T. 健康数据提取(契约 v1,见 docs/CONTRACT.md)

        用法:
          dskinfo [--drive-index <n[,n...]>] [--basic] [--no-smartctl] [--smartctl-path <path>] [-v]

        参数:
          --drive-index, -i   指定 PhysicalDrive 编号(可逗号分隔、可重复);省略查询全部
          --basic             只取基本信息,跳过 SMART(快,无需管理员)
          --no-smartctl       禁用 smartctl 回退通道
          --smartctl-path     自定义 smartctl.exe 路径(优先于内置查找顺序)
          --verbose, -v       诊断信息输出到 stderr
          --help / --version

        stdout 输出 UTF-8 无 BOM 单行 JSON;退出码:0 正常 / 1 未捕获错误 / 3 环境不可用
        """);
}

sealed record Options(List<int> Indexes, bool Basic, bool NoSmartctl, string? SmartctlPath, bool Verbose);
