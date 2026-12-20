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

表中列出固件的请求值。测试时没有逐档等待转速稳定，因此不能用请求值推算 RPM。两路最低非零请求值分别为 40 和 42，最大值均为 81。界面中的风扇进度条显示实测转速。

- 静音通常由原厂调速。TZ02 达到 85°C 时，程序请求双扇最高档。
- 增强的散热需求低于某路可用的最低档时，该路由原厂调速。高负载下，程序持续请求最高档。
- Boost 全程请求最高档。两路最高档均使用档位码 255，程序回读并核对各自的请求值。

## Reading the table

The columns show firmware codes and per-channel request values on the [tested board](EC-Interface.md). This short calibration did not wait for RPM to settle. The lowest nonzero requests are 40 and 42, and both channels reach 81. Read the actual fan speeds in the panel.

Silent normally leaves airflow to firmware and requests maximum cooling at 85°C on TZ02. Enhanced leaves each channel under firmware control below its lowest request and requests full speed under sustained load. Boost always requests the highest level. The app sends code 255 for maximum airflow and verifies both requests independently.
