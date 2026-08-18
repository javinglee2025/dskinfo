# dskinfo

Windows 物理磁盘硬件信息提取的**原生核心**(C# / .NET 10,NativeAOT 单文件 `dskinfo.exe`),
以**版本化 JSON 契约**对外提供服务——为数据恢复/取证等下游软件提供语言无关的接入点。

`dskinfo --json` 一个子进程、一行 JSON,即得全部磁盘的身份信息与 S.M.A.R.T. 健康数据。

## 与 dsh-hardware-info 的关系

[dsh-hardware-info](../dsh-hardware-info) 是技能 + 插件形态的 PowerShell 实现(零依赖、单文件可审计),
本仓是其**原生核心版**:判定规则与通道设计逐一移植并带单元测试,输出契约见 [docs/CONTRACT.md](docs/CONTRACT.md)。
两者的核心逻辑同源(提取逻辑参考 FileSystemExplorer,经版权方授权以 MIT 发布,见 [docs/AUTHORIZATION.md](docs/AUTHORIZATION.md))。
ps1 保持零依赖回退形态,本仓向下游提供原生性能与稳定接口。

## 数据通道(多级回退,直通优先)

```
身份:IOCTL_STORAGE_QUERY_PROPERTY 直通(免提权,0.2.0 起默认)
  ├─ \\.\PhysicalDriveN 枚举 + StorageDeviceProperty 描述符(型号/序列号/固件/总线)
  ├─ NVMe:Identify Controller 协议直通(真实型号/序列号/固件,非 NGUID 形态)
  ├─ 容量:GET_LENGTH_INFO(设备真值,需读权限)→ NVMe Identify Namespace NSZE×LBA
  │        (免提权,与几何值同源;实测 WMI 的 Size 反而略小 ~1e-6)→ ATA IDENTIFY
  │        扇区数(需管理员)→ 几何对齐兜底(近似);WMI 仅补近似位,不覆盖直通精确值
  ├─ 介质:NVMe→SSD;其余按寻道惩罚(SeekPenalty)推断 HDD/SSD
  └─ WMI Win32_DiskDrive 交叉补充(InterfaceType/Status/PNPDeviceID/精确容量)+ 回退
  ├─ 虚拟盘短路(VHD/VMware 等无真实 SMART,提前返回友好提示)
  ├─ USB 桥身份识别:SCSI SAT 直通 → 桥后真实盘体型号/序列号/固件(需管理员)
  ├─ NVMe:原生健康日志 IOCTL 直通(免提权,含真实通电时间/读写量)
  │        → MSFT 存储可靠性计数器 → smartctl(-d nvme)
  └─ ATA:ATA PASS-THROUGH(16) 直通读 SMART 属性/阈值扇区(需管理员,0.3.0 起)
           → root\WMI ATA SMART 原始属性 → MSFT 计数器 → smartctl(-d sat)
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

### 发布产物矩阵(v0.2 实测)

| 形态 | 命令 | 体积 | 冷启动 | 状态 |
|------|------|------|--------|------|
| 框架依赖 | `dotnet build` | ~0.2MB | ~250ms | ✅ 开发用,需已装 .NET 10 |
| **NativeAOT 单文件(分发用)** | `dotnet publish -r win-x64 -p:PublishAot=true -p:DskNoWmi=true` | 2.8MB | ~40ms | ✅ 0.2.0 解锁,纯直通链 |
| 自包含单文件(WMI 完整回退) | `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true` | ~74MB | ~1s | ✅ 兼容备选,含全部 WMI 通道 |

### NativeAOT:0.2.0 已解锁

v0.1 的阻断点是 `System.Management`(WMI)与 NativeAOT 运行时不兼容(静态类型初始化器崩溃,
ILC 报 IL2104/IL3053)。0.2.0 的阶段 3 完成「身份查询改走 IOCTL 直通」后解绑:

- 身份枚举/描述符/NVMe Identify Controller/几何容量全部走设备 IOCTL(免提权);
- `-p:DskNoWmi=true` 构建开关剔除 `System.Management` 包与 WMI 通道实现
  (`WindowsChannels.Wmi.cs` 整文件不参与编译),ILC 零裁剪告警;
- AOT 形态的通道取舍:身份/USB SAT/NVMe 健康日志/ATA SMART 直通/smartctl 不变
  (0.3.0 起 ATA SMART 亦走 `ata_pass_through` 直通,不再依赖 smartctl 兜底);
  `wmi_ata_smart`、`msft_reliability` 与 MSFT 序列号修正链不可用,基础健康少一路 WMI Status 输入;
- 非 AOT 形态(默认构建)保持 WMI 交叉补充与回退,输出质量与 0.1 一致(本机逐字段实测)。

## 目录结构

```
dskinfo/
├── schema/disk-info.v1.json       # 输出 JSON Schema(契约 v1)
├── docs/CONTRACT.md               # 输出契约文档
├── docs/AUTHORIZATION.md          # FileSystemExplorer 授权声明(移植逻辑的来源授权)
├── src/
│   ├── DshDiskInfo.Core/          # 核心:规则/解析/通道/编排(可测试)
│   │   ├── Win32/                 #   IOCTL 探针:StorageQueryProbe(身份)/ NvmeProbe / SatProbe
│   │   ├── Parsing/               #   纯函数解析器:描述符/NVMe Identify/ATA SMART/序列号
│   │   └── Channels/              #   WindowsChannels(直通优先编排)+ WindowsChannels.Wmi(WMI 兼容通道)
│   ├── DshDiskInfo.Cli/           # CLI 入口(AssemblyName: dskinfo)
│   └── DshDiskInfo.Core.Tests/    # xUnit:判定规则、四种解析器、回退链编排
└── .github/workflows/ci.yml       # 构建 + 测试 + AOT/自包含发布 + 冒烟
```

## 当前状态(v0.3.0)

- ✅ 契约 v1(schema + 文档)、判定规则全套移植 + 74 项单元测试全通过
- ✅ 身份通道 IOCTL 直通(0.2.0):描述符 + NVMe Identify Controller + 几何容量,免提权;WMI 交叉补充/回退
- ✅ ATA SMART 直通(0.3.0,阶段 4):SCSI SAT ATA PASS-THROUGH(16) 读属性/阈值扇区,
      直通优先于 root\WMI;AOT 形态下 ATA 盘 SMART 免 smartctl
- ✅ NativeAOT 单文件解锁(2.8MB,`-p:DskNoWmi=true` 纯直通链),分发产物定型
- ✅ NVMe 原生健康日志 IOCTL 直通(免提权)、SAT 直通、smartctl 回退
- ✅ 管理员实测(0.3.0):两形态逐盘一致;USB 桥盘 SAT 穿桥真实盘体 + ATA SMART 17 属性;
      VHD 虚拟盘判定 `is_virtual_disk=true`
- ✅ 容量四级链(0.3.1):GET_LENGTH → NVMe NSZE → ATA IDENTIFY → 几何兜底,全为设备
      上报值;实测 WMI 的 Size 比真值略小 ~1e-6,直通精确值不与 WMI 互相覆盖
- ⚠️ AOT 形态通道取舍:msft_reliability 回退与 MSFT 序列号修正链不可用——前者仅在两条
  SMART 直通都失败的盘(RAID 控制器等)上仍有意义,后者的作用(NVMe 真实序列号)已由
  Identify Controller 直通等价覆盖;容量仅「非提权且 WMI 缺席的 ATA/USB」为几何近似(偏差 ~1e-6)

## 许可

MIT(见 [LICENSE](LICENSE));提取逻辑源自 FileSystemExplorer(广州智皓计算机技术有限公司)的授权实现,授权声明随仓发布。
