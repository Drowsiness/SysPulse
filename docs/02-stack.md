# 02 · 技术栈与选型

> 这一篇回答两个问题：**用了什么**，以及**为什么是它而不是别的**。技术选型没有绝对正确的答案，只有"在给定约束下更划算"的选择。文中会把当时被否掉的候选方案也列出来，理由比结论更值得学。

---

## 1. 一张表看懂技术栈

| 层面 | 选择 | 一句话理由 |
| --- | --- | --- |
| 语言 | C# 13 / .NET 10 | 开发效率高、系统 API 调用方便、库生态齐全 |
| UI 框架 | WPF（[A10](04-glossary.md#a10)） | 矢量渲染、原生透明窗口、XAML 数据绑定 |
| 设置窗口 | WinForms | GDI 绘制，在特殊渲染环境下更可靠 |
| 图形/指标 | PDH（[A1](04-glossary.md#a1)）、DXGI（[A9](04-glossary.md#a9)）、NVML（[A2](04-glossary.md#a2)） | 占用率/显存/频率/温度的系统级数据源 |
| 硬件温度 | LibreHardwareMonitor（[A4](04-glossary.md#a4)）+ 自读 MSR（[A5](04-glossary.md#a5)）+ 磁盘 IOCTL（[A6](04-glossary.md#a6)） | 覆盖 CPU/GPU/硬盘，逐层降级 |
| 任务栏测量 | UI Automation（[A7](04-glossary.md#a7)） | 唯一能拿到 Win11 任务栏按钮真实边界的手段 |
| 网络 | IPHLPAPI（[A8](04-glossary.md#a8)） | 比 WMI 轻，微秒级 |
| 托盘 | `Shell_NotifyIcon`（P/Invoke） | 不依赖 WinForms，启动更轻 |
| 自启 | 启动器 exe + 计划任务 + Run 键（[A13](04-glossary.md#a13)） | 免 UAC 且能被任务管理器管理 |
| 打包 | `dotnet publish`（框架依赖） | 产物小、无需安装器 |

---

## 2. 为什么是 C# + .NET

### 2.1 项目对语言的需求

- 要能**方便地调用 Windows 原生 API**（`DllImport`）；
- 要能**处理 COM 接口**（UI Automation 就是 COM）；
- 要有**成熟的桌面 UI 框架**且支持透明窗口；
- 要能**快速迭代**（需求在开发中反复变化）；
- 要能**长时间稳定运行**（内存管理不能全靠人）。

### 2.2 候选对比

| 语言/平台 | 优点 | 对本项目的致命点 |
| --- | --- | --- |
| **C# / .NET** ✅ | P/Invoke 与 COM 支持完善；WPF 原生透明窗口；GC 省心；NuGet 有硬件库 | 内存底噪约 100 MB；启动有 JIT 开销 |
| C++ / Win32 | 内存小、启动快、性能天花板高 | 开发速度慢数倍；UI 与透明窗口要手写；字符串/内存管理易出错 |
| C++ / Qt | 跨平台、UI 成熟 | 授权（LGPL/商业）；打包体积大；与 Windows 传感器 API 结合仍需 P/Invoke 式写法 |
| Rust | 内存安全、性能好 | 桌面 UI 生态不成熟；COM/系统 API 绑定工作量大 |
| Electron（JS） | 界面开发现代、迭代快 | 常驻内存 200 MB+，对一个监控小工具不可接受 |
| Python | 开发最快 | 打包成 exe 笨重；UI 与透明窗口支持差；GIL 下采样线程不稳 |

> **结论**：这是一个"**界面要精致、系统调用要频繁、但计算量很小**"的工具。C# 恰好落在这个甜点上——系统调用够顺手，UI 够现代，开发速度够快。它牺牲的是内存和启动时间，而这两项在这个场景里可以接受（一台 32 GB 的机器上，100 MB 常驻不算负担）。

### 2.3 具体用了 .NET 的什么

- **P/Invoke**：`[DllImport]` 直接调 `user32.dll` / `kernel32.dll` / `pdh.dll` / `iphlpapi.dll`，这是访问系统指标的必经之路。
- **COM 互操作**：UI Automation（[A7](04-glossary.md#a7)）通过托管封装 `System.Windows.Automation` 使用。
- **GC**：自动内存管理，长时间运行不需要手动释放（[A15](04-glossary.md#a15)）。
- **`dotnet publish`**：一条命令产出可运行目录，无需安装程序。

---

## 3. 为什么是 WPF

### 3.1 核心需求只有一个：透明窗口

任务栏状态条要求**完全透明、无边框、点击穿透、不抢焦点**。在 Windows 上实现这个，主流只有两条路：

1. **分层窗口**（Layered Window，[A11](04-glossary.md#a11)）：用 `UpdateLayeredWindow` 提交带 alpha 的位图。WPF 的 `AllowsTransparency=true` 内部就是它。
2. **DWM 扩展框架**（`DwmExtendFrameIntoClientArea`）：适合"玻璃"效果，不适合"一块完全自定义的透明内容"。

WPF 把第 1 条封装成一行属性，且 XAML 里的任意矢量图形、渐变、文字都能直接享受透明通道——这是 WinForms/GDI 做不到的（GDI 对逐像素 alpha 支持很弱）。

### 3.2 对比表

| 框架 | 透明窗口 | 数据绑定 | 矢量/缩放 | 结论 |
| --- | --- | --- | --- | --- |
| **WPF** ✅ | 原生支持 | 强（[A10](04-glossary.md#a10)） | 强 | 选它 |
| WinForms | 仅色键/区域透明 | 弱（手动赋值） | 弱（按像素） | 只用于设置窗口 |
| WinUI 3 | 支持，但依赖 Windows App SDK 运行时 | 强 | 强 | 依赖链重、透明窗口坑多 |
| Electron | 支持 | 强 | 强 | 内存不可接受 |
| 自绘 Win32 | 完全可控 | 无 | 手写 | 成本过高 |

### 3.3 WPF 的代价（要诚实列出）

1. **内存底噪大**：WPF 图形栈 + .NET 运行时，起步 60~80 MB。
2. **分层窗口强制软件渲染**（[A11](04-glossary.md#a11)）：这台机器上硬件加速会让窗口整块空白，只能 `RenderMode.SoftwareOnly`，因此每次重绘都吃 CPU。
3. **启动有 JIT**：首次运行某些代码路径会有毫秒级延迟（可用 ReadyToRun 缓解，未采用）。

> 这些代价直接导致了 03 篇里的几条优化规则：**不要每秒重建画刷、不要用阴影特效、窗口位置不变就不要移动**。

---

## 4. 为什么设置窗口单独用 WinForms

这是一个反直觉的决定：同一个程序里混用两套 UI 框架，通常被视为"坏味道"。但当时的情况是：

- WPF 设置窗口在 `SoftwareOnly` 渲染模式下出现**控件不绘制、内容被裁切**；
- 换 WinForms 后一次通过（GDI 绘制路径简单、不依赖渲染模式）。

现在的分工是：

- **主界面（悬浮窗、任务栏条、菜单）用 WPF**——需要透明、圆角、渐变、动画；
- **设置窗口用 WinForms**——纯表单控件，稳定优先。

> **经验**：混合技术栈不是罪，前提是**边界清晰**。这里的边界是"两个独立窗口，互不嵌套"。

---

## 5. 传感器的选型：为什么每个指标用不同的接口

这是本项目最"杂"的部分，每个数据源都是被约束逼出来的。

| 指标 | 接口 | 为什么是它 | 备选与否决原因 |
| --- | --- | --- | --- |
| CPU 占用 | `GetSystemTimes`（kernel32） | 一次系统调用，微秒级 | WMI `Win32_Processor` 慢上百倍 |
| 内存 | `GlobalMemoryStatusEx` | 同上 | 性能计数器 PDH 也能给，但没必要多引一套 |
| **显卡占用** | **PDH 计数器**（[A1](04-glossary.md#a1)） | Win10+ 的 `\GPU Engine(*)\Utilization Percentage` 与任务管理器同源，可区分独显/核显 | NVML 只认 NVIDIA；DXGI 不提供占用率 |
| 显卡温度/显存/频率 | NVML（[A2](04-glossary.md#a2)） | NVIDIA 官方库，字段全、开销低 | LHM 的 GPU 轮询会重复走一遍 NVAPI，已关闭 |
| 显卡枚举/LUID | DXGI（[A9](04-glossary.md#a9)） | 拿适配器列表和显存信息 | 无替代 |
| CPU 温度 | 直读 MSR（[A5](04-glossary.md#a5)）→ 不可用时退回 LHM + PawnIO | 单次读取即可，开销最低 | WinRing0 被系统移除后 MSR 路径失效；LHM 0.9.6 需另装 PawnIO 驱动，约 250 ms/次，每 3 个采样周期更新 |
| 硬盘温度 | 直读 IOCTL（[A6](04-glossary.md#a6)）→ 失败退回 LHM | 直读毫秒级 | LHM 每次重枚举磁盘，单次 1~4 秒 |
| 主板温度 | —— | **硬件不支持** | 无公开接口；EC 写入尝试导致过蓝屏，已放弃 |
| 网络速率 | IPHLPAPI（[A8](04-glossary.md#a8)） | 单一 API 拿收发字节数 | WMI 慢；性能计数器可但绕远 |
| 任务栏按钮边界 | UI Automation（[A7](04-glossary.md#a7)） | Win11 任务栏由合成层绘制，唯一可行 | `GetWindowRect`、`EnumChildWindows` 都拿不到 |

> **经验**：**能用最轻的接口，就别引入重的**。同一个指标往往有 WMI、PDH、原生 API 三条路，性能差几十倍。选型时先问"哪个调用开销最小、数据最接近系统真值"。

---

## 6. 依赖与第三方库

| 依赖 | 用途 | 取舍 |
| --- | --- | --- |
| `LibreHardwareMonitorLib` 0.9.6 | 温度兜底、传感器枚举 | 开源、活跃；缺点是内部枚举重、每次 Update 成本高；底层依赖系统安装 [PawnIO](https://pawnio.eu) 驱动 |
| `System.Management` | 少量 WMI 查询（诊断） | .NET 官方包 |
| `nvml.dll` | 显卡指标 | 由显卡驱动自带，找不到就降级 |
| `pdh.dll` / `user32.dll` / `kernel32.dll` / `iphlpapi.dll` | 系统指标与窗口 | 系统自带，零成本 |
| `UIAutomationClient` / `UIAutomationTypes` | 任务栏测量 | 随 .NET 桌面运行时提供 |

> **经验**：第三方库只解决"自己写很麻烦"的部分（硬件传感器枚举），能用系统 API 的地方一律不引库——依赖越少，越不容易在换机器、换系统版本时崩。

---

## 7. 性能预算与实际结果

| 指标 | 预算 | 实测（稳态） |
| --- | --- | --- |
| CPU | < 0.2% | 0.08% ~ 0.16% |
| 私有内存 | < 150 MB | ~105 MB |
| 单次采样耗时 | < 10 ms | 通常 1~3 ms（UIA 那一步除外，约 100 ms / 3 秒） |
| 启动到出数据 | < 3 秒 | 约 1~2 秒 |

> **行业说法**：把非功能需求量化成**性能预算**，并在每次改动后复测（`perf-check.ps1`），这是"性能不会悄悄劣化"的唯一办法。
