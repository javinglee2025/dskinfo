# dskinfo 输出契约 v1

本文档定义 `dskinfo.exe` 的 stdout JSON 契约(`schema/disk-info.v1.json` 为机器可读形式)。
本契约是下游消费的**唯一稳定接口**:实现语言、内部通道、退出行为细节均以本契约为准。

## 信封(Envelope)

```json
{"schema_version": 1, "generated_at": "2026-08-18T08:30:00Z", "disks": [ /* DiskInfo */ ]}
```

| 字段 | 类型 | 说明 |
|------|------|------|
| `schema_version` | integer | 契约版本,当前恒为 `1` |
| `generated_at` | string | RFC 3339 / ISO-8601 UTC 时间戳,秒精度 |
| `disks` | array | 每块物理盘一个对象,按 `index` 升序;无盘时为 `[]` |

## 磁盘对象(DiskInfo)

所有字段**恒存在**;无值字段为 `null`(可空)或 `""`(字符串)、`[]`(数组),不做键删除。

| 字段 | 类型 | 单位 | 说明 |
|------|------|------|------|
| `device_id` | string | — | Windows 设备路径,如 `\\.\PhysicalDrive0` |
| `index` | integer | — | PhysicalDrive 编号 |
| `model` | string | — | 型号(USB 桥接盘为 SAT 直穿后的真实盘体型号,若命中) |
| `serial_number` | string | — | 序列号(见下方解析优先级) |
| `firmware_revision` | string | — | 固件版本 |
| `interface_type` | string | — | Win32_DiskDrive.InterfaceType(`IDE`/`SCSI`/`USB` 等,常不可靠) |
| `bus_type` | string | — | MSFT_PhysicalDisk.BusType(`NVMe`/`SATA`/`USB`/`RAID`/`SAS`/`File Backed Virtual` 等);获取失败为 `""` |
| `media_type` | string | — | 介质类型(`HDD`/`SSD`/`Unspecified` 等) |
| `capacity_bytes` | integer | 字节 | 总容量 |
| `health_status` | enum | — | `Good` \| `Warning` \| `Bad` \| `Unknown`,取多通道最差值 |
| `temperature_celsius` | integer \| null | °C | 温度(15..120 视为有效) |
| `power_on_hours` | integer \| null | 小时 | 通电时间(NVMe 为真实值;ATA 为属性 9 原始值,单位随厂商) |
| `total_bytes_written` | integer \| null | 字节 | 总写入量(属性 241 × 512;NVMe 为数据单位 × 1000 × 512) |
| `total_bytes_read` | integer \| null | 字节 | 总读取量(属性 242 × 512;NVMe 同上) |
| `attributes` | array | — | S.M.A.R.T. 属性表,见下 |
| `failure_predicted` | boolean | — | `health_status == Bad` |
| `is_virtual_disk` | boolean | — | 虚拟盘(VHD/VMware 等) |
| `data_sources` | array | — | 命中的数据通道标识,见下 |
| `error` | string \| null | — | 盘级错误说明;`null` = 正常 |

## 属性对象(SmartAttribute)

| 字段 | 类型 | 说明 |
|------|------|------|
| `id` | integer | 属性 ID(1..255;250+ 为 NVMe/MSFT 合成属性) |
| `name` | string | 通用属性名(中文);170..254 未知名为 `厂商特定` |
| `raw_value` | integer (int64) | 原始值(ATA 为 6 字节小端) |
| `current` | integer | 当前归一化值 |
| `worst` | integer | 最差归一化值 |
| `threshold` | integer | 阈值;`0` = 未知 |
| `is_critical` | boolean | 关键故障预警属性(5/187/196/197/198/177/178/179/231/233) |
| `status` | enum | `Good` \| `Warning` \| `Bad` |

## data_sources 取值

| 标识 | 通道 | 权限 |
|------|------|------|
| `win32_diskdrive` | WMI 基本信息(恒在) | 无需管理员 |
| `scsi_sat_passthrough` | USB 桥 SCSI SAT 直穿身份识别 | 需管理员(失败自动跳过) |
| `wmi_ata_smart` | root\WMI ATA SMART 512 字节原始属性 | 通常需管理员 |
| `nvme_ioctl` | NVMe 原生健康日志 IOCTL 直通 | **无需管理员** |
| `msft_reliability` | MSFT 存储可靠性计数器 | 通常需管理员 |
| `smartctl` | smartctl.exe(`-d sat`/`-d nvme` 回退) | 视通道而定 |

## 序列号解析优先级

`AdapterSerialNumber`(剥离尾部 ` _NNNN` 控制器号)→ `FruId` → `SerialNumber`(NGUID 形态尝试解码)→ Win32_DiskDrive 兜底。

## 退出码

| 码 | 含义 |
|----|------|
| `0` | 正常完成(**含**空盘列表、部分盘 SMART 失败——盘级问题见 `disks[].error`) |
| `1` | 未捕获错误(进程崩溃级) |
| `3` | 环境不可用(非 Windows、WMI 基础查询被拒/不可用) |

## 编码与格式

- stdout:**UTF-8 无 BOM**,单行紧凑 JSON(无缩进);诊断信息一律走 stderr,不污染 stdout。
- 盘级、属性级数值均为整数;不输出浮点。

## 兼容性规则

- **兼容**:新增可选字段、新增 `data_sources` 枚举值、新增属性 ID —— 下游应容忍未知值。
- **破坏**:删除字段、改字段语义/类型 —— 必须 `schema_version` 递增,并保留旧版本 schema 文件。

## 与 dsh-hardware-info(ps1)的关系

兄弟项目 `dsh-hardware-info` 的 PowerShell 脚本输出为**裸数组**(无信封);其盘对象字段与本契约 `disks[]` 元素一致。信封是 `dskinfo` 首创;ps1 是否采纳信封由该仓库自行决定,采纳前其消费者需自行包裹。
