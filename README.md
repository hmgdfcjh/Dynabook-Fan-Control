# Dynabook Fan Control

**由 AI（OpenAI Codex）编写 · Written by AI (OpenAI Codex)**

适用于 Dynabook PORTEGE X30W-J 的 Windows 双风扇控制工具。第三方实验项目，未获 Dynabook 官方认证。

[English](#english) · [AI 编写声明](AI_DISCLOSURE.md) · [安全说明](docs/Safety.md) · [接口与实测记录](docs/EC-Interface.md) · [MIT 许可证](LICENSE)

![双风扇手动控制界面，预览使用模拟数据](docs/preview.png)

## 为什么做这个工具

持续高负载时，处理器功耗可能在约 30 W 和 20 W 之间反复变化，风扇随之忽快忽慢。增强模式在负载升高时提前加速，并在功耗短暂回落时保持风量。只有当温度和负载都持续下降后，才解除高速请求。

> **开发中，尚未发布二进制安装包。** 目前的实机证据来自一台机器的短时接口测试。两路风扇分别达到 8033 和 8091 RPM。撤回请求后，风扇先停转，再随温度回升自行启动。这个结果不代表所有模式、异常恢复和长期散热表现均已通过验证。

## 适用范围

| 项目 | 当前目标 |
| --- | --- |
| 系统与应用 | Windows 11 x64、.NET Framework 4.8、WPF 便携程序 |
| 实测平台 | PORTEGE X30W-J（PDA11U），主板 A010C/0000 |
| 固件与驱动 | BIOS 7.50、EC 6.30、原厂 DVALZ 4.3.6.0 |

程序还会检查 ACPI 主表（DSDT）指纹与初始风扇请求。即使型号一致，固件版本或表内容不同也可能无法启用控制。请勿绕过检查或同时运行其他风扇控制软件。

## 从源码开始

在 Windows 上打开仓库根目录的 PowerShell，先编译并运行离线测试。测试使用模拟输入，不访问风扇硬件。

```powershell
.\build.ps1 -Test
```

默认使用 Windows 自带的 .NET Framework 编译器。已装 .NET SDK 时也可运行 `.\build.ps1 -Test -Sdk` 使用 Roslyn。两种方式都生成相同目标平台的程序，无需下载 NuGet 包。

生成的便携程序位于 `bin\DynabookFan.exe`。各启动方式单独使用。

| 命令 | 用途 |
| --- | --- |
| `.\bin\DynabookFan.exe --demo` | 使用模拟数据预览界面，不接管硬件 |
| `.\bin\DynabookFan.exe --probe` | 只读检查实际硬件与传感器 |
| `.\bin\DynabookFan.exe` | 启动桌面程序，首次运行请保持原厂模式并核对读数 |

最小化会将程序留在系统托盘，关闭窗口会退出并尝试恢复原厂控制。实时曲线和 CSV 导出可用于比较两路转速、CPU 占用率、封装功耗与系统温区。**TZ02 是系统温区读数，不能代替 CPU 核心最高温度。**

## 五种模式

已完成[双通道请求档位标定](docs/Calibration.md)。手动非零目标会取最近的可用档位，两路最低分别约为 49% 和 52%。静音常规上限为 50%，因此第二路保持自动。百分比基于请求字段，实际转速请看 RPM。

| 模式 | 行为 |
| --- | --- |
| 原厂 Original | 撤回本程序的风扇请求，由原厂控制器自动调节。风扇可以继续转动。 |
| 静音 Silent | 常规策略最多请求 50%。原厂温控和高温保护仍可提高转速，无法保证实际转速始终低于 50%。 |
| 增强 Enhanced | 为约 28 W 的持续负载提前散热。CPU 降功耗时保持高速，避免风扇随短暂的功耗变化反复降档。 |
| Boost | 持续请求双风扇最高档。实测从常规转速升至约 8000 RPM 需要约 27 秒。 |
| 手动 Manual | 联动或分别调整两个百分比，然后点击“应用”。0% 表示撤回请求，实际 RPM 取决于硬件档位和原厂温控。 |

增强模式在 TZ02 达到 75°C 时立即请求并保持最高档。即使温度较低，只要高负载状态（CPU 占用率 ≥85% 或封装功耗 ≥26 W）持续 2 秒，也会触发同一策略。解除条件为 TZ02 <60°C、占用率 ≤60%、功耗 ≤20 W 三项同时持续 30 秒。静音和手动模式在 TZ02 ≥85°C 时也会请求最高档。具体逻辑见 [Policy.cs](src/Policy.cs)。

**28 W 是散热设计目标。** 程序不改 CPU 功耗限制、睿频设置或固件温度保护，实际持续功耗由平台决定。若温度持续升高而风扇无响应，请停止高负载任务并按[安全说明](docs/Safety.md)处理。

## 后续验证

- 标定中间档位的实测转速，确认各通道可达到的调速范围。
- 对比原厂与增强模式的连续负载记录，评估功耗与风量波动。
- 复核异常退出、看门狗恢复、睡眠与唤醒行为，再发布可执行文件。

欢迎在 [Issues](https://github.com/hmgdfcjh/Dynabook-Fan-Control/issues) 提供机型、固件版本、复现步骤与脱敏后的读数。请勿上传完整固件、序列号或含有个人信息的日志。

---

## English

**Written by AI (OpenAI Codex).** This is an experimental, unofficial two-fan controller for the Dynabook PORTEGE X30W-J. It is under development, with no binary release yet. Read the [AI disclosure](AI_DISCLOSURE.md), [safety notes](docs/Safety.md) and [interface test notes](docs/EC-Interface.md) before using real hardware. These documents are in Chinese.

### Compatibility and quick start

The portable WPF app targets Windows 11 x64 with .NET Framework 4.8. The tested machine was a PDA11U with board A010C/0000, BIOS 7.50, EC 6.30 and the original DVALZ 4.3.6.0 driver. The app also checks the DSDT fingerprint and initial fan requests. Do not bypass these checks or run another fan controller alongside this one.

From the repository root in PowerShell, run `.\build.ps1 -Test` for offline tests without hardware access. Run `.\build.ps1` to build `bin\DynabookFan.exe`. Start the executable with `--demo` for simulated readings or `--probe` for a read-only hardware check. Launch without arguments for the desktop app.

Start in Original mode and verify both RPM readings. Minimize to keep the app running in the system tray. Closing the window exits and attempts to restore factory control. Use the live chart and CSV export to compare fan speeds, CPU utilization, package power and TZ02 temperature. TZ02 is a system thermal zone and may differ from peak CPU core temperature.

### Profiles

The [calibration table](docs/Calibration.md) maps requests to discrete firmware levels. Positive manual settings round to the nearest nonzero request, starting at roughly 49% and 52% respectively. Silent leaves the second channel on automatic under normal conditions. Percentages are relative to the maximum request. Read the tachometers for actual RPM.

| Mode | Behavior |
| --- | --- |
| Original | Releases the app's requests. Firmware can still run either fan. |
| Silent | Normally requests up to 50%. Firmware demand and thermal protection can exceed that target. |
| Enhanced | Anticipates sustained workloads around 28 W and holds airflow through short power drops. It does not set a CPU power limit or guarantee sustained wattage. |
| Boost | Requests the highest firmware level on both fans until the mode changes or control ends. |
| Manual | Link both channels or adjust each separately, then select Apply. At 0% the app releases the request. Actual RPM depends on firmware levels and cooling demand. |

Short interface trials on one machine reached individual peaks of 8033 and 8091 RPM. Both fans stopped after cooldown and restarted automatically. Further testing is planned for intermediate fan levels, sustained workloads, watchdog recovery and suspend/resume. If temperature keeps rising without airflow, stop heavy workloads and return to Original. Shut down if you cannot confirm normal cooling.

Report issues with device and firmware versions and redacted readings only. Distributed under the [MIT License](LICENSE).
