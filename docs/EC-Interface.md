# X30W-J 双风扇接口

本页记录一台 PORTEGE X30W-J（PDA11U）的实测结果。主板为 A010C/0000，BIOS 7.50，EC 6.30，系统为 Windows 11 x64，原厂 DVALZ 驱动版本为 4.3.6.0。其他固件可能改变指令语义。

## 从原厂驱动到风扇

Windows 中的 TVALZ 与 DVALZ 指向同一个设备。该机的 ACPI 设备标识为 `TOS6208`。固件通过 `GHCI` 接收请求，经 `HCIS` 检查支持情况，再由 `GCH0` 分派到 `RHCI`。

| HCI 功能号 | 本机用途 | 解释 |
| --- | --- | --- |
| `0xA2` | 双路测速 | 第三个字段选择通道，第六个字段选择测速操作。返回实际 RPM 和高速参考值。 |
| `0x9A` | PWM 读数 | 保留原始值。读到 77 不能解释成 77% 转速。 |
| `0x04` | 请求风扇档位 | 固件按 `FLCT` 查档，再通过 `CNFN` 使用两个通道各自的 `FLVL`、`FLV2` 表。档位码与转速百分比没有固定换算关系。 |
| `0x4D` | 核对控制状态 | 通过本机的 `RMAP` 映射读取两个独立请求值和热控模式。 |

通过 `0x04` 读出的综合档位可能受多个散热来源影响。一次实测中，转速还在上升，综合档位已经从 `0x40` 降到 0。因此需要分别核对独立请求值和两路实测 RPM。仅凭命令返回成功无法判断效果。

## 短时实机验证

开发阶段先测试约 8 秒，确认能够撤回请求，再测试约 29 秒。第二轮约第 27 秒，两把风扇同时超过 8000 RPM。

| 读数 | FAN0 | FAN1 |
| --- | ---: | ---: |
| 固件高速参考值 | 7500 RPM | 8100 RPM |
| 第二轮测试前 | 3509 RPM | 3828 RPM |
| 同一时刻的高速读数 | 8033 RPM | 8062 RPM |
| 各自峰值 | 8033 RPM | 8091 RPM |
| 恢复后低温停转 | 0 RPM | 0 RPM |
| 自动重新启动后 | 3480 RPM | 3799 RPM |

原厂自动控制下，两路独立请求在停转和运转时均为 0。最高档期间两路请求均为 81，撤回后都恢复为 0，热控模式读数始终为 0。随后施加短时轻负载，观察到两把风扇自行启动。这为本机的恢复方法提供了实测依据。**不要将数值 0 当作其他机型通用的自动控制指令。**

## 公开资料与适用范围

- [BlackSharp.Hardware 的 TVALZ 读取实现](https://github.com/Blacktempel/BlackSharp.Hardware/blob/4a7aac9d7d29cc1e43bb81d228fe0f5f5ab59609/BlackSharp.Hardware.EmbeddedController/Access/WindowsToshibaTvalzFanAccess.cs)提供了 Windows 通信接口的线索。本机的通道选择字段依据本机 ACPI 表和回读结果确定。
- [同型号主板的 Linux 启动记录](https://github.com/linuxhw/Dmesg/blob/3fcac0f464edd779cf25bb1664ebdb8f36592226/Convertible/Dynabook/PORTEGE/PORTEGE%20X30W-J/9328D9232D1E/UBUNTU-21.04/5.11.0-31-GENERIC/X86_64/32D0A89CC6#L1053)来自 BIOS 2.40。[当时的内核驱动](https://github.com/torvalds/linux/blob/v5.11/drivers/platform/x86/toshiba_acpi.c#L3156-L3165)通过读取状态识别风扇功能，未验证 Windows 上的调速能力。
- 本机固件表使用 [ACPICA iASL](https://github.com/open-acpica/acpica/releases/tag/20260408) 离线解析。复核不同固件时，请先比较厂商方法、运行时档位表和自动控制基线。
