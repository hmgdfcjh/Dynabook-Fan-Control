# 双通道档位标定

在[已验证的机器](EC-Interface.md)上，先后向两路发送下列固件档位码，每步回读各自的请求字段。共约 7 秒。测试前 CPU 占用约 11%，系统温区约 62°C。操作前、撤回后及独立复读时，两路请求和热控模式均为 0。

| 档位码（十进制） | FAN0 请求值 | FAN1 请求值 |
| ---: | ---: | ---: |
| 16 | 40 | 42 |
| 32 | 40 | 42 |
| 48 | 45 | 47 |
| 64 | 50 | 53 |
| 80 | 55 | 59 |
| 96 | 55 | 59 |
| 128 | 60 | 64 |
| 144 | 65 | 70 |
| 160 | 70 | 75 |
| 176 | 75 | 81 |
| 192 | 75 | 81 |
| 255 | 81 | 81 |

这是请求字段的标定，未等待每个档位的实际转速稳定。百分比按各路最大请求值 81 归一化，不能据此计算实际 RPM。转速以实时测速为准。

- 手动模式的 0% 撤回该路请求，任何正数取最近的非零档位。最小非零请求分别为 40/81 和 42/81，约 49% 和 52%。
- 从 v0.2.0-alpha 起，静音模式平时不向两路风扇追加请求。它通过调节 CPU 最高频率减少发热，原厂温控可以自行加速，风扇没有 50% 的硬上限。TZ02 达到 85°C 时请求最高档。
- 增强模式在低于最低可用档位时保持自动，达到高负载条件后两路持续请求最高档。
- 两路 100% 均使用已实测的档位码 255。控制器检查回读结果与表中数值是否一致。

## Reading the table

The table maps firmware codes to requests on one board. Each percentage uses the channel's maximum request of 81 as its denominator. The first nonzero levels are roughly 49% and 52%. Read actual RPM separately. Manual 0% releases the request for that fan.

In v0.2.0-alpha, Silent normally leaves both fans under firmware control and adjusts CPU frequency instead. Firmware may exceed 50% fan speed. At 85°C on TZ02 the app requests both fans at full speed. This calibration does not establish a 15 W power ceiling.
