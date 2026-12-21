# 安全与恢复

[OpenAI Codex 编写的实验项目](../AI_DISCLOSURE.md)，未获 Dynabook 官方认证。首次使用前请保存工作、记下当前 Windows 电源计划，并保持进出风口通畅。硬件或固件与[实测平台](EC-Interface.md)不符时，请勿绕过检查。避免同时运行其他风扇控制程序。

**点 × 或按 Alt+F4 后，程序仍在托盘运行。要恢复原厂控制，请右键点击托盘图标并选择退出。** 再次启动会使用上次成功启用的档位。如果上次选择了 Boost，下次启动也将请求最高转速。

## 散热与性能

- [静音](../src/SilentTuner.cs)在电源计划的临时副本中关闭插电及电池供电时的睿频，将 CPU 频率上限初设为 1600 MHz。调节范围为 800–1700 MHz，保留原计划中更低的限制。这会降低峰值性能。
- 封装功耗超过 15 W、TZ02 达到 62°C、第一路超过 3700 RPM 或第二路超过 4000 RPM，持续 2 秒后会降低频率上限。持续高负载时不主动回升。只有连续 30 秒低负载、低温且低转速，才将上限提高 100 MHz。
- 静音不限制原厂风扇转速。TZ02 达到 85°C 时，程序会额外请求两路最高档，降到 75°C 或以下并保持 10 秒后解除高温保护请求。TZ02 是系统温区，可能与 CPU 核心最高温度不同。
- [增强](../src/Policy.cs)在 TZ02 达到 75°C 时立即请求最高档。CPU 占用率 ≥85% 或封装功耗 ≥26 W 持续 2 秒也会触发。TZ02 低于 60°C、占用率 ≤60%、功耗 ≤20 W 三项同时持续 30 秒后，恢复按温度调速。Boost 始终请求双扇最高档。
- 程序不改写 CPU 功耗限制，也不关闭过热保护。实际功耗可能持续超过静音的 15 W 阈值，也可能达不到增强的 28 W 散热目标。

## 睡眠、休眠与自动重试

即使只显示托盘图标，程序也会监听 Windows 的挂起和恢复通知。挂起时，程序会暂停采样并尝试撤回控制。唤醒约 1.2 秒后，程序开始重新检查硬件并采样。若漏收通知，检测到轮询中断至少 6 秒也会触发恢复。

程序通过 [GetSystemTimes](https://learn.microsoft.com/zh-cn/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes) 计算 CPU 占用率，通过 Windows 性能计数器读取 TZ02 和 RAPL 封装功耗。v0.3.4-alpha 按以下方式处理异常。

- TZ02 有效且低于 85°C 时，若功耗为零、负值、超过 250 W 或非有限值，或 CPU 占用率无效，程序会丢弃整组读数并重建 CPU 时间基线。每次至少等 500 毫秒，**最多重采两次**。供电来源暂时不明时最多再查两次，DVALZ 驱动暂忙时最多再读一次。
- 登录、运行或唤醒时，若可恢复的采样异常持续出现，或初始化所需的服务暂未就绪，程序会在确认旧会话已释放后**最多重试三次**，依次等待 2、4、8 秒。期间托盘图标为灰色，小窗显示重试次数。恢复档位前须通过硬件检查，静音档还会核对原电源计划。
- 若 TZ02 数值无效或已达 85°C 但功耗或 CPU 数据不完整，程序会尝试撤回控制并**停止自动重试**。其他程序接管风扇、用户在静音期间另选电源计划、写入失败、控制回读不符、无法确认释放或用尽重试次数也会触发停控。

## 如何确认恢复

可在文件资源管理器中打开 `%LOCALAPPDATA%\DynabookFanControl\diagnostics.log`，按时间查看异常读数、重试、恢复和停控记录。程序只在本机按事件记录，不上传日志。文件达到 128 KiB 后从头写入。若显示“控制已停”，请先检查风扇和电源计划，确认异常排除后再点击档位重试。

正常退出时，程序会尝试撤回风扇请求并核对回读。原厂控制下，风扇仍可能继续排热。退出后可用 `DynabookFan.exe --probe` 检查两路请求和热控模式，正常基线为 `requests 0/0` 和 `thermal mode 0`。

离开静音、暂停、退出或监测失败时，程序会尝试恢复原电源计划。若用户另选了电源计划，程序会保留该选择。若临时计划仍在使用，请在 **控制面板 → 电源选项** 中选回原计划。

程序意外终止或失去响应时，独立看门狗会尝试恢复。系统卡死、驱动失效或断电可能阻止恢复。若温度持续升高而风扇没有响应，或程序报告恢复失败，请停止高负载任务、从托盘退出并核对散热和电源计划。如果仍无法确认散热正常，请保存工作并关机。

## Safety and recovery

The app listens for Windows power notifications even while hidden. On suspend it pauses sampling and attempts to release control. Hardware checks and fresh sampling begin about 1.2 seconds after wake. A polling gap of at least six seconds also triggers recovery.

CPU utilization uses [GetSystemTimes](https://learn.microsoft.com/en-us/windows/win32/api/processthreadsapi/nf-processthreadsapi-getsystemtimes) deltas. TZ02 and RAPL package power use Windows performance counters. Version 0.3.4-alpha handles failures as follows.

- With a valid TZ02 below 85°C, the app discards the whole sample if package power is zero, negative, nonfinite or above 250 W, or if CPU usage is invalid. It resets its CPU time baseline and takes **up to two fresh samples** at least 500 ms apart. It retries an unknown power source twice and a busy DVALZ read once.
- At sign-in, during use or after wake, the app can **retry up to three times** if sampling errors persist or startup services are temporarily unavailable. It verifies release first, then waits 2, 4 and 8 seconds before successive attempts. The tray icon stays gray and the panel shows the retry count. Recovery requires successful hardware checks and, for Silent, a matching original power plan.
- The app attempts to release control and **stops retrying** if TZ02 is invalid or reaches 85°C with incomplete power or CPU data. Other reasons to stop include another controller taking over, a user changing plans during Silent, a failed write, a readback mismatch, unverified release or exhausting the retry limit.

Open `%LOCALAPPDATA%\DynabookFanControl\diagnostics.log` in File Explorer to check abnormal readings, retries, recoveries and stops by timestamp. The app keeps this event log locally, never uploads it and starts over at 128 KiB. If control stops, check the fans and power plan before selecting a profile to retry.

Before first use, note your current Windows power plan and keep the vents clear. Check compatibility and avoid other fan controllers. **× and Alt+F4 leave control active. Right-click the tray icon and choose exit to release the fans.** The last successful profile, even Boost, resumes on the next launch.

Silent disables turbo boost on AC and battery in a temporary plan. It starts at 1600 MHz and adjusts within 800–1700 MHz, respecting lower user limits. Sustained package power above 15 W, TZ02 at or above 62°C or either fan above its 3700 or 4000 RPM threshold can reduce the ceiling. Raising it requires 30 seconds of cool, quiet, light use. Performance may fall. CPU power limits and thermal protection stay intact. Firmware can still raise fan speeds. Silent requests full speed at 85°C on TZ02 and releases that request after 10 seconds at or below 75°C. TZ02 is a system thermal zone, distinct from peak core temperature.

Enhanced requests full speed at 75°C on TZ02 or after 2 seconds at ≥85% CPU usage or ≥26 W. It resumes temperature-based control after 30 seconds below 60°C, at ≤60% usage and ≤20 W. Boost always requests full speed.

After exiting, `DynabookFan.exe --probe` can verify `requests 0/0` and `thermal mode 0`. Leaving Silent triggers an attempt to restore the previous plan, respecting any plan you selected separately. A watchdog attempts recovery if the app stops responding. System or driver failure can prevent recovery. If the temporary plan remains active, reselect the original in **Control Panel → Power Options**. If temperature rises without airflow, stop the workload and exit via the tray. Save your work and shut down if cooling remains uncertain.
