# 04 · 附录：术语表

> 正文里的 [A1](04-glossary.md#a1)、[A7](04-glossary.md#a7) 之类的编号，都会跳到这里对应的词条。每条包含三部分：**它是什么 → 本项目为什么用它 → 进一步检索用的关键词**。
> 阅读顺序无所谓，按需查即可。

**索引**：[A1 PDH](#a1) · [A2 NVML](#a2) · [A3 NVAPI](#a3) · [A4 LHM](#a4) · [A5 MSR](#a5) · [A6 IOCTL](#a6) · [A7 UIA](#a7) · [A8 网卡/IPHLPAPI](#a8) · [A9 DXGI/LUID](#a9) · [A10 WPF/XAML](#a10) · [A11 分层窗口](#a11) · [A12 清单/UAC/HVCI](#a12) · [A13 自启三件套](#a13) · [A14 快照](#a14) · [A15 GC/JIT](#a15) · [A16 日志命名](#a16) · [A17 单实例](#a17) · [A18 SMART](#a18) · [A19 DPI](#a19) · [A20 性能术语](#a20) · [A21 优雅降级](#a21) · [A22 便携式应用](#a22)

---

<a id="a1"></a>
## A1 · PDH（性能计数器）

**是什么**：Performance Data Helper，Windows 自带的性能计数器接口。系统里几乎所有"可观测数值"都会被注册成计数器，通过 `pdh.dll` 或其托管封装读取。

**本项目**：显卡占用率来自 `\GPU Engine(*)\Utilization Percentage`。Win10 之后任务管理器的显卡占用率就来自这套计数器，因此和系统显示一致；而且它能按"引擎"（3D、Copy、VideoDecode…）分开统计，汇总后就是"显卡占用率"。

**为什么不用别的**：NVML 只有 NVIDIA 有；DXGI 不提供占用率。PDH 是唯一同时支持独显/核显、且与任务管理器同源的选择。

**延伸关键词**：`PdhOpenQuery`、`GPU Engine`、`typeperf`、Windows Performance Counter。

---

<a id="a2"></a>
## A2 · NVML（NVIDIA Management Library）

**是什么**：英伟达官方提供的监控/管理库，`nvml.dll`，随驱动安装。能读显卡温度、显存占用、核心/显存频率、功耗、风扇转速等。

**本项目**：显卡温度、显存、GPU 时钟全部来自它；启动时先探测 DLL 是否可用，不可用就自动降级（不显示这些项）。

**注意**：只有 NVIDIA 显卡有；AMD/Intel 需要别的方案（本项目未覆盖，属于已知限制）。

**延伸关键词**：`nvmlDeviceGetTemperature`、`nvidia-smi`、NVAPI。

---

<a id="a3"></a>
## A3 · NVAPI

**是什么**：NVML 的"老大哥"，功能更全（含驱动设置），接口更重量级。

**本项目**：**没有直接使用**。LibreHardwareMonitor 内部用它读取 NVIDIA 传感器；后来发现我们在用 NVML 之后还让它再走一遍 NVAPI，属于重复工作，于是在"有 NVML 时"关闭了 LHM 的 GPU 轮询。

**延伸关键词**：`NvAPI_Initialize`、NVAPI 头文件。

---

<a id="a4"></a>
## A4 · LHM（LibreHardwareMonitor）

**是什么**：一个开源硬件监控库（LibreHardwareMonitorLib，[GitHub](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)），能读取主板、CPU、内存、硬盘、风扇等大量传感器，跨厂商。

**本项目**：作为**温度类传感器的兜底**。CPU 温度优先直读 MSR，GPU 温度优先 NVML，硬盘温度优先直读 IOCTL；只有在这些路径不可用时才用它。

**为什么限制使用频率**：它的 `Update()` 会遍历所有启用的硬件，其中"枚举磁盘 + 读 SMART"在这台机器上单次要 1~4 秒，且是 CPU 密集的。所以把它降级为"启动 30 秒后查一次，之后每 15 分钟一次"。

**延伸关键词**：`Computer.Open()`、`IHardware`、SuperIO、SMART。

---

<a id="a5"></a>
## A5 · MSR（Model-Specific Register）

**是什么**：x86 CPU 的"专用寄存器"，用 `rdmsr` 指令读取，不同型号含义不同。Intel 的 CPU 温度就在 `IA32_PACKAGE_THERM_STATUS`（0x1A2）等寄存器里。

**本项目**：`Sensors/CpuTemperatureMsr.cs` 通过 WinRing0 驱动（由 TrafficMonitor 安装并加载）读取 0x1A2，用 **bit11** 判断读数是否有效，再按 `(raw >> 16) & 0x7F` 计算相对温度，结合 `TjMax` 得到摄氏温度。Windows 更新后 Defender 会把 WinRing0 判为易受攻击驱动（`VulnerableDriver:WinNT/Winring0`）并删除，MSR 路径随之失效；此时自动退回 LHM 0.9.6 的 CPU 温度传感器，它通过 PawnIO 驱动读 MSR（需从 [pawnio.eu](https://pawnio.eu) 安装；2.2.0 实测可用，约 250 ms/次，每 3 个采样周期更新）。

**为什么值得**：单次读取只要几微秒；比让 LHM 遍历全部核心快一个数量级。

**风险**：需要管理员权限；错误的 IOCTL 可能触发系统级异常（见 [01 · 第 8 节](../01-engineering.md) 的蓝屏复盘）。

**延伸关键词**：`rdmsr`、`IA32_THERM_STATUS`、WinRing0、Ring0。

---

<a id="a6"></a>
## A6 · IOCTL（设备控制）

**是什么**：Device I/O Control，应用程序向驱动程序发命令的标准机制，通过 `DeviceIoControl()` 调用。每个 IOCTL 有一个 32 位控制码，由"设备类型 + 功能号 + 传输方式 + 访问权限"编码而成。

**本项目**：读硬盘温度用 `IOCTL_STORAGE_QUERY_PROPERTY`（控制码 `0x002D1400`）：

- `StorageDeviceTemperatureProperty`（属性 22）直接查温度——多数 SATA 盘可用；
- 失败（返回 `ERROR_INVALID_FUNCTION`）时改走 NVMe 协议查询，读 SMART/Health 日志页（Log Page 0x02），温度在两字节里，单位开尔文。

**有趣的事实**：这台机器的三块盘都返回 `ERROR_INVALID_FUNCTION`，因为它们挂在 Intel VMD/RST 虚拟化层后面，那层驱动不实现这个 IOCTL。最终靠 LHM 兜底。

**延伸关键词**：`CTL_CODE`、`DeviceIoControl`、`STORAGE_PROPERTY_QUERY`、NVMe SMART。

---

<a id="a7"></a>
## A7 · UIA（UI Automation）

**是什么**：Windows 的无障碍/自动化接口，程序可以通过它"看见"其它程序的界面元素（按钮、列表、文本框），并读取属性、执行操作。屏幕阅读器、自动化测试都基于它。

**本项目**：Win11 任务栏的按钮由合成层绘制，`EnumChildWindows` 根本拿不到。只有 UIA 能枚举出"每个按钮的边界矩形"，从而算出"状态条能占多宽"。

**代价**：跨进程 COM 调用，单次 80~110 ms，且目标进程忙时会阻塞——所以放在后台线程、3 秒一次、可关闭。

**延伸关键词**：`AutomationElement`、`FindAll(TreeScope.Descendants)`、`BoundingRectangle`、`Inspect.exe`。

---

<a id="a8"></a>
## A8 · 网卡与 IPHLPAPI

**是什么**：IP Helper API（`iphlpapi.dll`），Windows 网络状态的底层接口；托管侧对应 `System.Net.NetworkInformation`。

**本项目**：每秒读一次所有"已启用、非回环、非虚拟"网卡的收发字节总数，两次采样相减即得速率。网卡列表缓存 30 秒，避免每秒枚举设备。

**为什么不用别的**：WMI 查询网卡慢一个数量级；性能计数器也能做，但没必要绕远。

**延伸关键词**：`GetIfTable2`、`NetworkInterface.GetIPStatistics`、速率单位换算（B/s → K/M）。

---

<a id="a9"></a>
## A9 · DXGI / LUID

**是什么**：DirectX Graphics Infrastructure，负责枚举显卡适配器、输出、显存信息。**LUID** 是系统内唯一标识一个适配器的 64 位 ID。

**本项目**：用来枚举"这台机器有几块显卡、哪块是独显、显存多少"，并把 PDH 里的 GPU 计数器（按 LUID 命名）对应回具体显卡。

**延伸关键词**：`IDXGIFactory::EnumAdapters`、`DXGI_ADAPTER_DESC`、`LUID`。

---

<a id="a10"></a>
## A10 · WPF / XAML / 数据绑定

**是什么**：.NET 的桌面 UI 框架。XAML 是声明式界面语言；**数据绑定**让"界面属性"和"数据对象属性"自动同步；**依赖属性**是 WPF 属性的基础设施，支持样式、动画、绑定。

**本项目**：悬浮窗和任务栏条都用它。UI 更新就是改视图模型的属性，XAML 里 `{Binding CpuText}` 自动刷新。

**关键概念**：`INotifyPropertyChanged`（告诉界面"我变了"）、`PropertyChanged`、`ObservableCollection`。

**延伸关键词**：MVVM、DependencyProperty、DataTemplate、Style。

---

<a id="a11"></a>
## A11 · 分层窗口 / 扩展窗口样式

**是什么**：

- **分层窗口（Layered Window）**：支持逐像素 alpha 的窗口，用 `UpdateLayeredWindow` 提交整块位图，因此能做到"任意形状、半透明、无边框"；
- **扩展窗口样式（WS_EX_*）**：`WS_EX_TOOLWINDOW`（不在 Alt+Tab 显示）、`WS_EX_NOACTIVATE`（点击不抢焦点）、`WS_EX_TRANSPARENT`（鼠标穿透）、`WS_EX_TOPMOST`（置顶）。

**本项目**：任务栏条同时用了这四个样式，才能"透明、不抢焦点、点击穿透、永远在最上层"。

**坑**：分层窗口与部分显卡驱动/远程桌面组合下会渲染空白；本项目的解法是强制 `RenderMode.SoftwareOnly`（软件渲染）。

**延伸关键词**：`AllowsTransparency`、`UpdateLayeredWindow`、`SetWindowLongPtr`、DWM。

---

<a id="a12"></a>
## A12 · 清单 / UAC / HVCI

**是什么**：

- **应用程序清单（manifest）**：exe 旁的一个 XML，声明"我需要管理员权限"（`requireAdministrator`）等要求；
- **UAC**：用户账户控制，需要提权时弹窗确认；
- **HVCI/VBS**：基于虚拟化的安全，内核会拒绝加载未签名驱动。

**本项目**：程序需要管理员权限读 MSR/磁盘 SMART，所以发布版清单声明 `requireAdministrator`；开发版用 `asInvoker` 便于调试。HVCI 开启意味着"自己写驱动读传感器"这条路不可行。

**延伸关键词**：`requestedExecutionLevel`、`runas`、内核签名强制。

---

<a id="a13"></a>
## A13 · 自启三件套：计划任务 / Run 键 / StartupApproved

**是什么**：

- **计划任务（Task Scheduler）**：可按触发器（登录、定时）运行程序，并可指定"以最高权限运行"，从而**免 UAC**；
- **Run 键**：`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，最经典的开机启动方式，**任务管理器的"启动应用"只认它和启动文件夹**；
- **StartupApproved**：任务管理器禁用某个启动项时，不是删除 Run 键，而是在 `HKCU\...\Explorer\StartupApproved\Run` 里写 12 字节标记（奇数 = 已禁用）。

**本项目**：Run 键指向启动器 → 启动器调计划任务 → 主程序以管理员身份启动。这样既出现在任务管理器里，又不弹 UAC；同时程序会读 StartupApproved，保证设置里的勾选状态与任务管理器一致。

**延伸关键词**：`schtasks /Create /RL HIGHEST`、`StartupApproved`、`Task Scheduler COM API`。

---

<a id="a14"></a>
## A14 · 快照（Snapshot）/ 不可变数据

**是什么**：某一时刻所有指标的一份"照相"，创建后不再修改。

**本项目**：`SensorSnapshot` 每秒产生一个，包含 CPU/内存/显卡/网络/各项温度等。后台线程创建它，UI 线程读取它。因为是只读的，不需要加锁。

**好处**：① 避免"半个 CPU 数据 + 半个内存数据"的错位；② 跨线程传递安全；③ 便于对比"前后两秒"的差异。

**延伸关键词**：immutable object、值对象、数据传输对象（DTO）。

---

<a id="a15"></a>
## A15 · GC / JIT

**是什么**：

- **GC（垃圾回收）**：.NET 自动管理内存，不再被引用的对象会被回收；
- **JIT（即时编译）**：C# 代码在运行时被编译成机器码，因此首次执行某段代码会有额外开销。

**本项目**：每秒创建快照、字符串、少量集合，属于"短命对象"，会被快速回收；但**频繁分配大对象**会触发完整回收，造成毫秒级停顿——所以做了画刷缓存、缓冲区复用、ToolTip 延迟构造。

**延伸关键词**：gen0/gen1/gen2、`GC.TryStartNoGCRegion`、Tiered JIT、ReadyToRun。

---

<a id="a16"></a>
## A16 · 日志命名：为什么叫 `perf.log`

**`perf` 是 performance 的行业缩写**。性能相关的东西普遍用这个前缀：`perfmon`（Windows 性能监视器）、Linux 的 `perf` 工具、`sysbench` 的 perf 模式。`perf.log` 一眼就能看出"这是性能日志"。

本项目两级日志的分工：

| 文件 | 内容 | 何时看 |
| --- | --- | --- |
| `error.log` | 异常、传感器读取失败、启动配置失败 | 程序行为异常时 |
| `perf.log` | 耗时超过阈值的操作（UIA >100ms、LHM 单项 >20ms…） | 觉得卡、CPU 高时 |

行业里常见的日志命名习惯：

- `<用途>.log`：`app.log`、`error.log`、`access.log`（Web 服务器）、`perf.log`；
- 带日期/大小滚动：`app-2026-12-02.log`、`app.log.1`；
- 分级：`debug/info/warn/error`，对应文件 `debug.log` / `error.log`。

本项目的 `perf.log` 采用"**48 小时滚动 + 只记异常**"策略：正常情况几乎为空，出问题时才有内容。

**延伸关键词**：log rotation、log level、structured logging。

---

<a id="a17"></a>
## A17 · 单实例（互斥量）

**是什么**：用系统级 **Mutex**（互斥量）判断"是否已经有同名程序在运行"。

**本项目**：`new Mutex(true, @"Local\SysPulse.SingleInstance", out bool isFirst)`——`Local\` 前缀表示"当前登录会话内"，多用户同时登录互不影响。第二个实例检测到已存在就直接退出。

**为什么重要**：自启链路（启动器 + 计划任务）可能导致重复启动，靠它保证只有一个窗口。

**延伸关键词**：named mutex、`Mutex` 类、进程间同步。

---

<a id="a18"></a>
## A18 · SMART（硬盘自监测）

**是什么**：Self-Monitoring, Analysis and Reporting Technology，硬盘/SSD 内置的自检数据，包括温度、通电时间、坏块计数等。

**本项目**：用于读硬盘温度。理想路径是直接 IOCTL，但这台机器被 VMD 拦截（[A6](04-glossary.md#a6)），于是回退到 LHM 的 SMART 读取——而它的读取方式会重新枚举磁盘，单次 1~4 秒，成为最大的性能坑。

**延伸关键词**：`nvme smart-log`、`CrystalDiskInfo`、ATA SMART attributes。

---

<a id="a19"></a>
## A19 · DPI / 缩放

**是什么**：显示器缩放比例。Windows 里坐标有"物理像素"和"逻辑像素（DIP，1/96 英寸）"两套；UI 框架用逻辑像素，系统 API 返回物理像素。

**本项目**：UIA 返回的按钮位置、`GetWindowRect` 返回的窗口矩形都是物理像素；WPF 的 `Left/Top/Width` 是逻辑像素。所以每一处换算都要除以 `DpiScale`（本机 100% 时为 1.0，150% 时为 1.5）。

**坑**：忘记换算会导致 150% 缩放下窗口位置偏一半。

**延伸关键词**：`GetDpiForWindow`、per-monitor DPI awareness、`VisualTreeHelper.GetDpi`。

---

<a id="a20"></a>
## A20 · 性能指标术语

测量 CPU 占用时只报"平均"会骗人（一次 4 秒的阻塞能把 60 秒的平均拉高）。本项目用四个指标：

| 术语 | 含义 | 本项目的用法 |
| --- | --- | --- |
| **中位数**（median） | 排序后中间那个值 | 代表"稳态"，不受偶发尖峰影响 |
| **均值**（mean） | 算术平均 | 代表"总成本"，包含尖峰 |
| **p90** | 90% 的样本小于它 | 看"尾部有多长" |
| **峰值**（max） | 最大值 | 定位最坏情况 |

> 如果中位数 16 ms、均值 122 ms，说明**大部分时间很轻，但偶尔有持续几百毫秒的重活**——这正是当时能锁定"周期性阻塞"的关键线索。

**延伸关键词**：percentile、tail latency、p50/p95/p99。

---

<a id="a21"></a>
## A21 · 优雅降级（Graceful Degradation）

**是什么**：某个功能不可用时，程序不是崩溃或报错，而是"少显示一项、继续工作"。

**本项目**：NVML 不可用 → 显卡温度显示 `--`；磁盘 IOCTL 失败 → 换 LHM；MSR 读不到 → 换 LHM；LHM 也失败 → 显示 `--`。每一层都有兜底，任何一层失败都不会影响其它指标。

**延伸关键词**：fallback、fault tolerance、fail-safe。

---

<a id="a22"></a>
## A22 · 便携式应用（Portable App）

**是什么**：不需要安装、解压即用、配置与程序同目录、删除目录即完全卸载的软件形态。相对的"安装式"会写注册表、装服务、放开始菜单。

**本项目**：单文件夹部署，配置在 `settings.json`（exe 同目录）。唯一"越界"的地方是开机自启（Run 键 + 计划任务），属于必要写入，且设置在设置窗口里可关闭。

**延伸关键词**：绿色软件、portable executable、注册表污染。

---

## 相关链接

- [01 · 工程与流程](01-engineering.md)
- [02 · 技术栈与选型](02-stack.md)
- [03 · 代码结构与实现](03-code.md)
