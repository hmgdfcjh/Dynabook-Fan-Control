# 安全与恢复

[OpenAI Codex 编写的实验项目](../AI_DISCLOSURE.md)，未获 Dynabook 官方认证。首次使用前请保存工作、记下当前 Windows 电源计划，并保持进出风口通畅。硬件或固件与[实测平台](EC-Interface.md)不符时，请勿绕过检查。避免同时运行其他风扇控制程序。

**点 × 或按 Alt+F4 后，程序仍在托盘运行。要恢复原厂控制，请右键点击托盘图标并选择退出。** 再次启动会使用上次成功启用的档位。如果上次选择了 Boost，下次启动也将请求最高转速。

## 散热与性能

- [静音](../src/SilentTuner.cs)在电源计划的临时副本中关闭插电及电池供电时的睿频，将 CPU 频率上限初设为 1600 MHz。调节范围为 800–1700 MHz，保留原计划中更低的限制。这会降低峰值性能。
- 封装功耗超过 15 W、TZ02 达到 62°C、第一路超过 3700 RPM 或第二路超过 4000 RPM，持续 2 秒后会降低频率上限。持续高负载时不主动回升。只有连续 30 秒低负载、低温且低转速，才将上限提高 100 MHz。
- 静音不限制原厂风扇转速。TZ02 达到 85°C 时，程序会额外请求两路最高档，降到 75°C 或以下并保持 10 秒后解除高温保护请求。TZ02 是系统温区，可能与 CPU 核心最高温度不同。
- [增强](../src/Policy.cs)在 TZ02 达到 75°C 时立即请求最高档。CPU 占用率 ≥85% 或封装功耗 ≥26 W 持续 2 秒也会触发。TZ02 低于 60°C、占用率 ≤60%、功耗 ≤20 W 三项同时持续 30 秒后，恢复按温度调速。Boost 始终请求双扇最高档。
- 程序不改写 CPU 功耗限制，也不关闭过热保护。实际功耗可能持续超过静音的 15 W 阈值，也可能达不到增强的 28 W 散热目标。

## 睡眠与休眠

即使只显示托盘图标，程序也会监听 Windows 的挂起和恢复通知。挂起时，程序会暂停采样并尝试撤回控制。唤醒后，程序会重建控制会话。若漏收通知，检测到轮询中断至少 6 秒也会触发恢复。整个恢复期间托盘图标为灰色。

唤醒约 1.2 秒后，程序开始尝试重新检查硬件并采样。若设备或传感器暂时不可用，最多再试三次，每次分别等待 2、4、8 秒。恢复前须确认旧会话已安全释放、硬件检查通过，静音档还需核对原电源计划。若检测到其他程序接管风扇、静音期间用户另选了电源计划，或无法确认释放成功，程序会停止自动恢复。图标保持灰色，检查下列项目后可点击档位重试。

## 如何确认恢复

程序通过 [GetSystemTimes](https://learn.microsoft.com/zh-cn/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes) 的内核、用户和空闲时间差计算 CPU 占用率。TZ02 和封装功耗仍从 Windows 性能计数器读取。遇到短暂计数异常时，丢弃该组读数，重建 CPU 时间基线，间隔至少 500 毫秒再采样，最多额外采两次。不会重复使用上次的有效读数。持续失败、温度数值越界或控制回读不符时，程序会尝试撤回控制。等读数恢复后，点击档位即可重新检查并启用。

正常退出时，程序会尝试撤回风扇请求并核对回读。原厂控制下，风扇仍可能继续排热。退出后可用 `DynabookFan.exe --probe` 检查两路请求和热控模式，正常基线为 `requests 0/0` 和 `thermal mode 0`。

离开静音、暂停、退出或监测失败时，程序会尝试恢复原电源计划。若用户另选了电源计划，程序会保留该选择。若临时计划仍在使用，请在 **控制面板 → 电源选项** 中选回原计划。

程序意外终止或失去响应时，独立看门狗会尝试恢复。系统卡死、驱动失效或断电可能阻止恢复。若温度持续升高而风扇没有响应，或程序报告恢复失败，请停止高负载任务、从托盘退出并核对散热和电源计划。如果仍无法确认散热正常，请保存工作并关机。

## Safety and recovery

The app listens for Windows suspend and resume notifications even when hidden in the tray. On suspend it pauses sampling and attempts to release control. It rebuilds the session on wake or if polling stops for at least six seconds. The icon stays gray until the profile is confirmed.

Hardware checks and fresh sampling can begin about 1.2 seconds after wake. If a device or sensor is temporarily unavailable, the app can retry three times, waiting 2, 4 and 8 seconds in turn. Recovery requires verified release of the previous session, successful hardware checks and, for Silent, a matching original power plan. If another controller takes over, the user changes plans during Silent or release cannot be verified, automatic recovery stops. Check the fans and power plan before selecting a profile to retry.

CPU utilization uses [GetSystemTimes](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes) deltas. Temperature and package power still use PDH. Transient sample errors discard the entire reading and allow up to two fresh samples at least 500 ms apart. Persistent failure, out-of-range temperature or a control readback mismatch triggers an attempt to release control. Select a profile to retry after recovery.

Before first use, note your current Windows power plan and keep the vents clear. Check compatibility and avoid other fan controllers. **× and Alt+F4 leave control active. Right-click the tray icon and choose exit to release the fans.** The last successful profile, even Boost, resumes on the next launch.

Silent disables turbo boost on AC and battery in a temporary plan. It starts at 1600 MHz and adjusts within 800–1700 MHz, respecting lower user limits. Sustained package power above 15 W, TZ02 at or above 62°C or either fan above its 3700 or 4000 RPM threshold can reduce the ceiling. Raising it requires 30 seconds of cool, quiet, light use. Performance may fall. CPU power limits and thermal protection stay intact. Firmware can still raise fan speeds. Silent requests full speed at 85°C on TZ02 and releases that request after 10 seconds at or below 75°C. TZ02 is a system thermal zone, distinct from peak core temperature.

Enhanced requests full speed at 75°C on TZ02 or after 2 seconds at ≥85% CPU usage or ≥26 W. It resumes temperature-based control after 30 seconds below 60°C, at ≤60% usage and ≤20 W. Boost always requests full speed.

After exiting, `DynabookFan.exe --probe` can verify `requests 0/0` and `thermal mode 0`. Leaving Silent triggers an attempt to restore the previous plan, respecting any plan you selected separately. A watchdog attempts recovery if the app stops responding. System or driver failure can prevent recovery. If the temporary plan remains active, reselect the original in **Control Panel → Power Options**. If temperature rises without airflow, stop the workload and exit via the tray. Save your work and shut down if cooling remains uncertain.
