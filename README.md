# dskinfo

Windows 物理磁盘硬件信息提取的**原生核心**(C# / .NET 10,目标形态 NativeAOT 单文件 `dskinfo.exe`),
以**版本化 JSON 契约**对外提供服务——为数据恢复/取证等下游软件提供语言无关的接入点。

`dskinfo --json` 一个子进程、一行 JSON,即得全部磁盘的身份信息与 S.M.A.R.T. 健康数据。

## 与 dsh-hardware-info 的关系

[dsh-hardware-info](../dsh-hardware-info) 是技能 + 插件形态的 PowerShell 实现(零依赖、单文件可审计),
本仓是其**原生核心版**:判定规则与通道设计逐一移植并带单元测试,输出契约见 [docs/CONTRACT.md](docs/CONTRACT.md)。
两者的核心逻辑同源(提取逻辑参考 FileSystemExplorer,经版权方授权以 MIT 发布,见 [docs/AUTHORIZATION.md](docs/AUTHORIZATION.md))。
ps1 保持零依赖回退形态,本仓向下游提供原生性能与稳定接口。

## 数据通道(多级回退,与源实现一致)

```
Win32_DiskDrive(WMI 基本信息,恒可用)
  ├─ 虚拟盘短路(VHD/VMware 等无真实 SMART,提前返回友好提示)
  ├─ USB 桥身份识别:SCSI SAT 直通 → 桥后真实盘体型号/序列号/固件(需管理员)
  ├─ NVMe:原生健康日志 IOCTL 直通(免提权,含真实通电时间/读写量)
  │        → MSFT 存储可靠性计数器 → smartctl(-d nvme)
  └─ ATA:root\WMI ATA SMART 512 字节原始属性 → MSFT 计数器 → smartctl(-d sat)
```

## 快速开始

```powershell
# 全部磁盘(身份 + SMART 健康数据;stdout 输出契约 v1 JSON)
dskinfo.exe

# 只看 0 号盘基本信息(快,无需管理员)
dskinfo.exe --drive-index 0 --basic

# 诊断信息走 stderr
dskinfo.exe -v
```

| 参数 | 说明 |
|------|------|
| `--drive-index, -i <n[,n...]>` | 指定 PhysicalDrive 编号;省略查询全部 |
| `--basic` | 只取基本信息,跳过 SMART |
| `--no-smartctl` | 禁用 smartctl 回退 |
| `--smartctl-path <path>` | 自定义 smartctl.exe 路径 |
| `--verbose, -v` | 诊断到 stderr |

退出码:`0` 正常(含空盘列表/部分盘 SMART 失败)· `1` 未捕获错误 · `3` 环境不可用。
完整字段、单位与兼容性规则见 **[docs/CONTRACT.md](docs/CONTRACT.md)**(机器可读 schema:[schema/disk-info.v1.json](schema/disk-info.v1.json))。

## 构建

本仓自带项目内 SDK(`.dotnet/`,不入库),避免系统级安装:

```powershell
# 首次:安装 SDK 到 .dotnet(或用系统 SDK)
dotnet-install 脚本安装 .NET 10 至 C:\dskinfo\.dotnet

$env:DOTNET_ROOT = "C:\dskinfo\.dotnet"
$env:PATH = "C:\dskinfo\.dotnet;$env:PATH"

dotnet build -c Release
dotnet test -c Release

# NativeAOT 单文件(需要 VS 2022/2026 的 MSVC 工具链)
dotnet publish src/DshDiskInfo.Cli -c Release -r win-x64 -o publish
```

## 目录结构

```
dskinfo/
├── schema/disk-info.v1.json       # 输出 JSON Schema(契约 v1)
├── docs/CONTRACT.md               # 输出契约文档
├── docs/AUTHORIZATION.md          # FileSystemExplorer 授权声明(移植逻辑的来源授权)
├── src/
│   ├── DshDiskInfo.Core/          # 核心:规则/解析/通道/编排(可测试)
│   ├── DshDiskInfo.Cli/           # CLI 入口(AssemblyName: dskinfo)
│   └── DshDiskInfo.Core.Tests/    # xUnit:判定规则、三种解析器、回退链编排
└── .github/workflows/ci.yml       # 构建 + 测试 + AOT 发布 + 冒烟
```

## 当前状态(v0.1.0)

- ✅ 契约 v1(schema + 文档)、判定规则全套移植 + 单元测试
- ✅ NVMe 原生健康日志 IOCTL 直通(免提权)、SAT 直通、smartctl 回退
- ✅ WMI 通道(Win32_DiskDrive / MSFT_PhysicalDisk / root\WMI ATA SMART)
- ⚠️ MSFT 存储可靠性计数器经 WMI 方法调用(`GetStorageReliabilityCounter`),在部分环境可能不可用——失败自动回退,不阻断输出
- ⚠️ NativeAOT × System.Management 兼容性为已知调研项,结论见 CI 与发布产物

## 许可

MIT(见 [LICENSE](LICENSE));提取逻辑源自 FileSystemExplorer(广州智皓计算机技术有限公司)的授权实现,授权声明随仓发布。
