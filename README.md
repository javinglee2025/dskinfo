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
$env:DOTNET_ROOT = "C:\dskinfo\.dotnet"
$env:PATH = "C:\dskinfo\.dotnet;$env:PATH"

dotnet build -c Release
dotnet test -c Release
```

### 发布产物矩阵(v0.1 实测)

| 形态 | 命令 | 体积 | 冷启动 | 状态 |
|------|------|------|--------|------|
| 框架依赖 | `dotnet build` | ~0.2MB | ~250ms | ✅ 需已装 .NET 10 |
| **自包含单文件(分发用)** | `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true` | ~74MB | ~1s | ✅ 零依赖 |
| NativeAOT | `dotnet publish -r win-x64 -p:PublishAot=true` | 3.2MB | ~40ms | ⚠️ 见下 |

### NativeAOT 调研结论(2026-08,.NET 10.0.11 / SDK 10.0.400)

`System.Management`(WMI)与 NativeAOT **编译通过但运行时崩溃**:静态类型初始化器在 AOT
二进制中抛异常(`A type initializer threw an exception`),Win32_DiskDrive 基础查询即失败;
ILC 在构建期即给出 IL2104/IL3053 裁剪警告。启动 39ms / 3.2MB 的收益诱人,但 WMI 是身份
通道的根基,**当前不可用**。解锁路径(阶段 3):身份查询改走 `IOCTL_STORAGE_QUERY_PROPERTY`
(复用 NvmeProbe 的直通代码枚举设备接口),彻底去 WMI 后即可全量 AOT——届时本仓核心
全部走原生直通,WMI 仅留作非 AOT 形态的兼容通道。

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

- ✅ 契约 v1(schema + 文档)、判定规则全套移植 + 54 项单元测试全通过
- ✅ NVMe 原生健康日志 IOCTL 直通(免提权)、SAT 直通、smartctl 回退
- ✅ WMI 通道(Win32_DiskDrive / MSFT_PhysicalDisk / root\WMI ATA SMART)
- ✅ 本机实测:与 dsh-hardware-info ps1 同机逐字段对比,3 盘(NVMe×2 + USB 桥)全部一致
- ⚠️ MSFT 存储可靠性计数器经 WMI 方法调用(`GetStorageReliabilityCounter`),部分环境可能不可用——失败自动回退,不阻断输出
- ⚠️ NativeAOT 被 System.Management 运行时兼容性阻断,结论与解锁路径见「构建」节

## 许可

MIT(见 [LICENSE](LICENSE));提取逻辑源自 FileSystemExplorer(广州智皓计算机技术有限公司)的授权实现,授权声明随仓发布。
