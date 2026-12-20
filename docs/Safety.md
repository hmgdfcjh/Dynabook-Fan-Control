# 风扇控制安全说明

本项目由 [OpenAI Codex 编写](../AI_DISCLOSURE.md)，未获 Dynabook 官方认证。错误的风扇请求可能导致散热不足、风扇长时间高速运行或意外关机。首次使用请保存工作、接通电源、保持通风，并在低负载下观察两路转速。

## 控制边界

- 仅针对[实测硬件与固件](EC-Interface.md)。写入前应核对机型、主板、BIOS、DSDT 指纹、原厂驱动、热控状态和两路风扇请求。任一检查失败、传感器异常或原始请求非零时，应拒绝接管。更新 BIOS 后请重新验证兼容性。
- 避免与其他风扇控制程序同时运行。程序不会进入固件热测试模式，不写 CPU 功耗限制，也不关闭处理器的过热保护。
- 静音模式平时不额外请求风量，原厂温控可自行加速。静音和手动模式在 TZ02 达到 85°C 时会请求双扇最高档。请勿堵塞进出风口。
- 增强档以约 28 W 为散热目标，能维持的功耗由处理器、固件、负载和环境决定。
- 手动百分比受硬件档位及原厂散热需求限制。Boost 请求固件最高档，升速需要时间。监测使用的 TZ02 是系统温区，其读数不能代替 CPU 核心最高温度。

## 静音模式与 Windows 电源计划

进入静音前，请记下当前电源计划的名称。程序复制该计划，在临时副本中关闭插电和电池供电时的睿频，并根据 CPU 封装功耗、占用率、TZ02 和双风扇转速调节最高频率。这样会降低峰值性能。约 15 W 是降频阈值，短时峰值和持续功耗都可能高于它。静音模式不会把风扇锁在 50%。

离开静音、暂停、正常退出或监测失败时，程序会尝试切回原计划。你也可以在 Windows 中主动选择其他计划，程序会保留你的选择。如果系统异常后临时计划仍在使用，请在 **控制面板 → 电源选项** 中手动选择原计划。

## 恢复设计与验证

设计要求是在切回原厂、正常退出或进入睡眠前撤回本程序的请求，回读两路独立请求和热控模式。唤醒后应先重新检查硬件。主程序意外退出或失去响应时，由独立看门狗尝试恢复。操作系统卡死、驱动失效或断电时，软件无法保证完成恢复。

开发阶段已在一台机器上观察到最高档请求撤回后风扇停转，并随温度上升自行启动。该结果只验证短时控制和正常恢复，不代表崩溃、睡眠或长期高负载情形均已通过测试。

如果温度持续升高而风扇没有响应，或程序提示恢复失败，请立即停止高负载任务，切回原厂模式并核对两路转速。若仍无法确认散热正常，请保存工作并关机，待设备冷却后再检查。不要通过关闭温度保护或直接改写未知 EC 寄存器来排障。

## Safety and recovery

Check both fan readings at low load before use. Avoid other fan controllers. Only Silent uses a temporary Windows power plan. It disables turbo boost on AC and battery and adjusts the maximum frequency, which can reduce peak performance. Package power may exceed 15 W even under steady load. Firmware can increase either fan's speed. At 85°C on TZ02, Silent and Manual request full speed.

Note your original plan before entering Silent. The app attempts to restore it on mode change, pause, exit or monitoring failure, respecting any plan you select manually. A separate watchdog attempts recovery if the controller stops responding. An OS crash or driver failure can prevent recovery. If the temporary plan is still active, open **Control Panel → Power Options** and reselect your original plan.

If the temperature rises without airflow, stop heavy workloads, switch to Original and verify both RPM readings. Save your work and shut down if you cannot confirm cooling. Leave thermal protection enabled.
