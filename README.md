# Dynabook Fan Control

**v0.3.4-alpha · 由 AI（OpenAI Codex）编写 · Written by AI (OpenAI Codex)**

适用于 Dynabook PORTEGE X30W-J 的 Windows 双风扇控制工具。第三方实验项目，未获 Dynabook 官方认证。

[English](#english) · [AI 编写声明](AI_DISCLOSURE.md) · [安全与恢复](docs/Safety.md) · [接口实测](docs/EC-Interface.md) · [档位标定](docs/Calibration.md) · [MIT 许可证](LICENSE)

![右下角小窗显示两路风扇转速、系统温区和三个档位。预览使用模拟数据。](docs/preview.png)

## 使用方法

双击 `DynabookFan.exe` 或左键点击托盘图标，中文小窗会在屏幕右下角打开，并保持在普通窗口上方。通过 `--tray` 登录启动时只显示托盘图标。三条进度条分别显示两路风扇的实测转速和系统温区 TZ02。**TZ02 不能代替 CPU 核心最高温度。**

首次启动默认静音。点击下方按钮即可切换，程序把上次成功启用的档位记在 `HKCU\Software\DynabookFanControl\Profile`。下次启动会自动应用该档位，包括 Boost。

**托盘图标变灰**表示档位尚未确认生效、控制暂停、正在恢复或控制已停。遇到短暂的功耗读数异常时，程序会重新采样。登录、运行或唤醒时若需要重建控制会话，点击灰色图标可查看重试进度。确认档位生效后图标恢复彩色。若显示“控制已停”，请先[查看本机日志并检查风扇和电源计划](docs/Safety.md#如何确认恢复)，再点击档位重试。

| 档位 | 效果 |
| --- | --- |
| 静音 | 关闭睿频，自动降低 CPU 频率以减少发热。平时由原厂调速，过热时仍会加速。15 W 是降频阈值，实际功耗可能超过它。 |
| 增强 | 负载升高时提前加速，功耗短暂回落时保持风量。以约 28 W 的负载为散热目标，实际持续功耗由平台决定。 |
| Boost | 持续请求双扇最高档，转速需要一段时间才能升到最高。 |

- 点击 **×** 或按 **Alt+F4** 将窗口隐藏到系统托盘，当前档位继续生效。左键点击托盘图标可重新显示窗口。
- **要恢复原厂控制，请右键点击托盘图标并选择退出。** 程序会撤回风扇请求，离开静音时还会尝试恢复原电源计划。
- 程序不会自行注册启动项。将单文件移到最终位置后，可将该路径配上 `--tray` 参数，设为当前用户登录时启动。登录前由原厂控制，登录后程序直接进入托盘。

## 兼容性与构建

本程序面向 Windows 11 x64 和 .NET Framework 4.8。实测机型为 PORTEGE X30W-J（PDA11U），主板 A010C/0000，BIOS 7.50，EC 6.30，原厂 DVALZ 4.3.6.0 驱动。启动时还会验证 ACPI 表指纹和两路请求。请勿绕过检查或同时运行其他风扇控制程序。

在仓库根目录打开 PowerShell，运行 `.\build.ps1 -Test` 即可编译并执行离线测试。安装 .NET SDK 后也可用 `.\build.ps1 -Test -Sdk`。部署时只需复制 `bin\DynabookFan.exe`。

| 命令 | 用途 |
| --- | --- |
| `.\bin\DynabookFan.exe --demo` | 使用模拟数据预览界面 |
| `.\bin\DynabookFan.exe --probe` | 只读检查硬件与传感器 |
| `.\bin\DynabookFan.exe` | 启用控制并显示窗口 |
| `.\bin\DynabookFan.exe --tray` | 启用控制并直接进入托盘 |

## English

**Written by AI (OpenAI Codex).** This experimental controller for the PORTEGE X30W-J is unaffiliated with Dynabook. Read the [safety notes](docs/Safety.md) before use.

Launch the app manually or click the tray icon to show the panel in the lower-right corner. It stays above ordinary windows until hidden. Starting with `--tray` keeps the panel hidden. The three bars show both fan speeds and the TZ02 system thermal zone. TZ02 can differ from peak CPU core temperature. Click a button to switch profiles.

**A gray tray icon** means the profile is pending confirmation, paused, recovering or stopped. The app resamples brief power reading errors. If it needs to rebuild the session at sign-in, during use or after wake, click the gray icon to see the retry count. The icon returns to color once the profile is confirmed. If control has stopped, [review the local log and check the fans and power plan](docs/Safety.md#safety-and-recovery) before clicking a profile to retry.

- **静音 · Silent** starts by default on first use. It disables turbo boost and adjusts CPU frequency to reduce heat. Package power can exceed the 15 W threshold. Firmware can still raise fan speeds.
- **增强 · Enhanced** anticipates loads around 28 W and maintains airflow through brief power dips. Sustained wattage depends on the platform.
- **Boost** continuously requests maximum airflow from both fans.

The app remembers the last successfully applied profile, including Boost. **×** and **Alt+F4** keep that profile running in the system tray. Left-click the icon to show the panel. **Right-click and choose the exit option to return control to firmware.** Leaving Silent also triggers an attempt to restore the previous power plan.

Run `.\build.ps1 -Test` in PowerShell for an offline build and tests. Deploy only `bin\DynabookFan.exe`. Use `--demo` for simulated readings or `--probe` for a read-only check. The app does not register itself for startup. To start in the tray at sign-in, register its final path with `--tray` for the current user. Firmware controls cooling before sign-in.

The app targets Windows 11 x64 and .NET Framework 4.8. It checks for board A010C/0000, BIOS 7.50, EC 6.30, the matching ACPI table and DVALZ 4.3.6.0. Do not bypass compatibility checks or run another fan controller concurrently.
