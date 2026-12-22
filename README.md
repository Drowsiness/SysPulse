# SysPulse · Windows 系统状态监视器

[![build](https://github.com/Drowsiness/SysPulse/actions/workflows/build.yml/badge.svg)](https://github.com/Drowsiness/SysPulse/actions/workflows/build.yml)

一个常驻托盘的 Windows 11 桌面小工具：实时显示 CPU / 内存 / 显卡占用率、网络上下行速度、CPU / 显卡 / 硬盘温度、CPU 频率、显存与显卡时钟。支持**桌面悬浮窗**与**嵌入任务栏的窄条**两种形态。

做这个工具的起因：机器上原有的 TrafficMonitor 在 Win11 下显卡占用率恒为 0%、主板温度显示 `--`。与其等上游修复，不如自己掌控数据源。

> 完整的设计、选型、迭代与术语说明见 [`docs/`](docs/README.md)。

---

## 界面

| 悬浮窗（可拖动、悬停高亮） | 任务栏内嵌条（贴托盘、自动降级） |
| :---: | :---: |
| ![悬浮窗](docs/images/floating.png) | ![任务栏条](docs/images/taskbar.png) |

## 功能

- CPU / 内存 / 显卡占用率（显卡占用与任务管理器同源）
- 网络上行 / 下行速率（自适应单位：B/s → K/s → M/s）
- CPU 温度（直读 MSR，失败退回 LHM + PawnIO）、显卡温度（NVML）、硬盘温度（直读 IOCTL，失败退回 LHM）
- CPU 频率、显存占用、显卡时钟
- 悬浮窗形态：圆角半透明面板，可拖动、悬停高亮、全屏时自动隐藏
- 任务栏形态：贴在托盘左侧，按可用宽度自动降级为 3 列 / 2 列 / 1 列 / 隐藏（隐藏时回退悬浮窗）
- 任务栏自动避让（UI Automation 测量窗口按钮边界，可关闭）
- 托盘左键切换形态、右键菜单、设置窗口（深色，可逐项开关指标）
- 开机自启：出现在「任务管理器 → 启动应用」，免 UAC，可随时关闭

## 环境要求

| 项目 | 要求 |
| --- | --- |
| 系统 | Windows 11（x64），主要针对 19041+ |
| 运行时 | .NET 10 桌面运行时（框架依赖发布，不内置运行时） |
| 权限 | 管理员（读温度传感器需要；开发构建可关闭） |
| 显卡 | NVIDIA 可选（NVML 缺失时自动降级） |

## 构建

```powershell
# 开发构建：不需要管理员权限，便于调试
dotnet build SysPulse.csproj -c Debug -p:UseAdminManifest=false

# 正式构建：清单声明 requireAdministrator
dotnet publish SysPulse.csproj -c Release -r win-x64 --self-contained false `
  -p:UseAdminManifest=true -o "E:\software\SysPulse"

# 开机启动器（独立工程，发布后需与主程序放在同一目录）
dotnet publish SysPulse.Launcher\SysPulseLauncher.csproj -c Release -r win-x64 --self-contained false -o out
Copy-Item out\SysPulseLauncher.* "E:\software\SysPulse\" -Force
```

解决方案文件 `SysPulse.slnx` 包含两个工程，也可以用 `dotnet build SysPulse.slnx -c Debug -p:UseAdminManifest=false` 一起构建。

## 目录结构

```
SysPulse/
├─ App.xaml(.cs)        应用入口：单实例、托盘、模式切换、全局异常
├─ MainWindow.xaml      悬浮窗界面
├─ Sensors/             各类传感器：CPU/内存/显卡/网络/温度/磁盘/性能探针
├─ Ui/                  视图模型、任务栏条、菜单、设置窗口
├─ Support/             托盘、开机自启、窗口样式
├─ Models/              设置模型与 JSON 读写
├─ Controls/            自绘进度条
├─ SysPulse.Launcher/   开机启动用的无窗口启动器（独立工程）
├─ docs/                工程文档
└─ Assets/              图标
```

## 已知限制

- **CPU 温度**：优先通过 WinRing0 驱动（TrafficMonitor 自带）直读 MSR，服务没运行时会自动尝试启动（需要管理员权限）；设备不可用时退回 LibreHardwareMonitor 的 CPU 温度传感器，这需要系统安装 [PawnIO](https://pawnio.eu) 驱动（LHM 0.9.6 的底层驱动，官方签名、兼容 HVCI）。Windows 更新后 Defender 会把 WinRing0 判为易受攻击驱动（`VulnerableDriver:WinNT/Winring0`）并删除；此时如果 CPU 温度显示 `--`，装一下 PawnIO 即可恢复。
- **主板温度**：这台机器的硬件/固件不提供可读传感器（LibreHardwareMonitor、Lenovo WMI 均返回 0），因此固定显示 `--`。曾尝试 EC 直读，触发过蓝屏，已彻底放弃。
- **硬盘温度刷新频率**：直读 IOCTL 在本机被 Intel VMD/RST 拦截（`ERROR_INVALID_FUNCTION`），实际走 LibreHardwareMonitor 兜底，因此启动 30 秒后才出现、之后每 15 分钟刷新一次。
- **内存占用**：受 .NET + WPF 运行时限制，私有内存约 105 MB；CPU 稳态约 0.08%~0.16%（20 线程机器，任务管理器口径）。
- 仅支持 x64。

## 文档

| 文档 | 内容 |
| --- | --- |
| [docs/README.md](docs/README.md) | 文档地图与一页纸说明 |
| [docs/01-engineering.md](docs/01-engineering.md) | 工程与流程：需求、架构、迭代、验证、交付 |
| [docs/02-stack.md](docs/02-stack.md) | 技术栈与选型：为什么是 C#/.NET/WPF，各传感器接口的取舍 |
| [docs/03-code.md](docs/03-code.md) | 代码结构与实现：数据流、任务栏四档、托盘与自启、踩坑表 |
| [docs/04-glossary.md](docs/04-glossary.md) | 术语表：PDH、NVML、UIA、LHM、MSR、IOCTL 等 |

## 许可

本项目采用 [MIT 许可证](LICENSE)，可自由使用、修改、分发，保留版权声明即可。

## 感谢

- [TrafficMonitor](https://github.com/zhongyang219/TrafficMonitor)：提供 CPU / 显卡占用率、网络速率、温度等数据源
- [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)：提供 CPU / 显卡 / 硬盘温度、CPU 频率、显存占用、显卡时钟等数据源
- [NVML](https://developer.nvidia.com/nvidia-management-library-nvml)：提供显卡占用率、显存占用、显卡时钟等数据源

