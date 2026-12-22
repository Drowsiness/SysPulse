# 03 · 代码结构与实现

> 这一篇对着源码讲：每个文件负责什么、数据怎么流动、几个关键功能如何实现，以及踩过的坑。读完后你应该能独立加一个指标、改一档布局。

---

## 1. 目录与文件职责

```
SysPulse/
├─ App.xaml(.cs)              应用入口：单实例、生命周期、托盘、模式切换、自启、全局异常
├─ MainWindow.xaml(.cs)       悬浮窗界面（含拖拽、悬停效果、全屏自动隐藏）
├─ app.manifest               发布版清单：requireAdministrator（需要管理员）
├─ app.dev.manifest           开发版清单：asInvoker（不需要管理员，便于调试）
├─ SysPulse.csproj            工程文件：目标框架、依赖、图标、清单选择
├─ Models/
│  └─ AppSettings.cs          设置模型 + JSON 读写（含默认值与枚举字符串化）
├─ Sensors/
│  ├─ SensorHub.cs            传感器总调度：每秒一轮，产出 SensorSnapshot
│  ├─ NativeMetrics.cs        CPU 占用/频率、内存（kernel32 + powrprof）
│  ├─ NetworkSensor.cs        网卡收发字节 → 速率（IPHLPAPI，列表缓存 30 秒）
│  ├─ GpuSensor.cs            显卡占用率（PDH），按适配器聚合
│  ├─ Nvml.cs                 NVIDIA NVML 的 P/Invoke 封装（温度/显存/时钟）
│  ├─ DxgiAdapters.cs         DXGI 枚举适配器（名称、LUID、显存）
│  ├─ HardwareMonitor.cs      LibreHardwareMonitor 封装（温度兜底，分级轮询）
│  ├─ CpuTemperatureMsr.cs    直读 MSR 0x1A2 取 CPU 温度
│  ├─ DiskTemperatureSensor.cs 直读物理磁盘 IOCTL 取温度（失败自动退回 LHM）
│  ├─ PerfProbe.cs            性能探针：把 >阈值的操作写进 perf.log（48 小时滚动）
│  └─ SensorDiagnostics.cs    诊断模式：把可用传感器全量 dump 成文本
├─ Support/
│  ├─ TrayIcon.cs             Shell_NotifyIcon 托盘实现（左键切换、右键菜单）
│  ├─ StartupTask.cs          开机自启（Run 键 + 计划任务 + StartupApproved 状态）
│  └─ NativeWindow.cs         窗口样式辅助（置顶、点击穿透、不抢焦点）
├─ Ui/
│  ├─ MainViewModel.cs        视图模型：快照 → 文本/颜色/可见性
│  ├─ TaskbarBarWindow.cs     任务栏内嵌条：四档降级、UIA 测量、右对齐
│  ├─ MenuWindow.cs           WPF 右键菜单（深色、测量后夹紧在屏幕内）
│  ├─ SettingsForm.cs         WinForms 设置窗口（分组、滑杆、保存/恢复默认）
│  └─ Theme.xaml              颜色/样式资源
└─ Controls/
   └─ MeterBar.cs             自绘进度条（CPU/内存/显卡三条）
```

> **行业说法**：按"职责"而不是"文件类型"分目录（不搞 `AllWindows/`、`AllUtils/`），这叫**按特性/领域分包**（package by feature），比按技术分层更利于长期维护。

---

## 2. 一条数据的旅程

以"CPU 占用率"为例，从系统到屏幕要经过这些环节：

```
① kernel32.dll  GetSystemTimes()                （Sensors/NativeMetrics.cs）
        ↓ 两次采样的差值算出忙碌比例
② SensorSnapshot.CpuPercent = 31.2              （Sensors/SensorHub.cs）
        ↓ 整个快照是不可变对象（[A14](04-glossary.md#a14)）
③ Dispatcher.BeginInvoke → UI 线程              （App.xaml.cs）
        ↓
④ MainViewModel.Apply(snapshot)                 （Ui/MainViewModel.cs）
        ↓ 只对"变了的属性"触发 PropertyChanged
⑤ XAML 数据绑定自动刷新 TextBlock.Text           （MainWindow.xaml）
```

### 2.1 为什么每秒只采一次

- 采样是有成本的（系统调用、跨进程查询），频率越高对系统影响越大；
- 1 Hz 对"人眼观察系统状态"已经足够；
- 设置里提供 1/2/5 秒三档，让用户按机器性能取舍。

### 2.2 为什么要在 UI 线程改属性

WPF 的 `INotifyPropertyChanged` → 绑定更新 → 布局渲染，全部要求在 UI 线程。后台线程直接改会抛跨线程异常（`InvalidOperationException`）。

### 2.3 为什么"只改变化了的属性"

`Set` 辅助方法先比较再赋值：

```csharp
private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
{
    if (EqualityComparer<T>.Default.Equals(field, value)) return;
    field = value;
    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
```

如果每次都无条件赋值，WPF 会认为"变了"→ 重新布局 → 重新渲染，即使数值没变。这就是 01 篇里"每秒新建画刷导致整窗重绘"的根因。

---

## 3. 任务栏内嵌条：四级降级

这是全项目最复杂的一块（`Ui/TaskbarBarWindow.cs`，约 500 行）。

### 3.1 要解决的问题

任务栏右侧是系统托盘，左侧是应用按钮。中间剩余空间随打开的窗口数量变化，而状态条必须**永远贴着托盘、不压住按钮**。

### 3.2 四级档位

| 档 | 触发条件（可用宽度） | 内容 | 尺寸 |
| --- | --- | --- | --- |
| 3 列 | ≥ 195 px | CPU / 内存 / 显卡 + ↑ / ↓ / CPU 频率 | 189×42 |
| 2 列 | ≥ 132 px | CPU / 内存 + ↑ / ↓ | ~130×42 |
| 1 列 | ≥ 70 px | 只有 ↑ / ↓（上下两行） | 69×42 |
| 隐藏 | < 70 px | 不显示，自动切回悬浮窗 | —— |

### 3.3 怎么知道"可用宽度"

```
托盘左边界（FindWindow("TrayNotifyWnd") + GetWindowRect）   ← 硬边界
窗口按钮最右边界（UI Automation，[A7](04-glossary.md#a7)）                        ← 软边界
可用宽度 = 硬边界 - 软边界 - 间距
```

**为什么必须用 UIA**：Win11 的任务栏按钮是合成层绘制的，`EnumChildWindows` 拿不到它们，`GetWindowRect` 对它们返回的是整条任务栏。只有 UIA 能读到每个按钮的 `BoundingRectangle`。

**代价**：单次查询约 80~110 ms（跨进程 COM）。因此：

- 间隔设为 3 秒，而不是每帧；
- 悬浮窗形态下默认完全不查（设置项"避让检测只在任务栏模式启用"）；
- 放在后台线程执行，且用 `_uiaRunning` 防重入。

### 3.4 为什么宽度要"预留"

数值会变长变短：`9%` → `100%`、`999K/s` → `1.02M/s`。如果按当前文本算宽度，窗口会每秒左右抖动。

解决：按**可能出现的最大文本**预先计算每个单元格的最小宽度：

```csharp
// 用最大可能文本测量宽度，之后无论数值怎么变，宽度不变
double w1 = Measure("100%");
double w2 = Measure("99.9M/s");
double w3 = Measure("100°C");
cell.MinWidth = Math.Max(w1, Math.Max(w2, w3));
```

> **行业说法**：这是在处理**布局稳定性**问题，类似 Web 里的"防止 CLS（累积布局偏移）"。

### 3.5 位置计算

```csharp
// 右对齐：窗口右边界固定贴在托盘左侧 8px 处
Left = (trayLeft - 8 - Width) / dpiScale;
Top  = (taskbarTop + (taskbarHeight - Height) / 2) / dpiScale;

// 位置没变就不要重复移动（每次移动都会触发 DWM 合成，白费 CPU）
if (Math.Abs(Left - left) > 0.5 || Math.Abs(Top - top) > 0.5) { ... }
```

---

## 4. 托盘与自启

### 4.1 托盘：为什么不用现成控件

原实现用 `System.Windows.Forms.NotifyIcon`，会把整个 WinForms 程序集拉进进程。改成 P/Invoke `Shell_NotifyIcon`（`Support/TrayIcon.cs`）后：

- 启动路径不再加载 WinForms；
- 托盘逻辑只有 160 行，没有隐藏的消息泵；
- 图标、左键、右键菜单行为完全一致。

关键点：

```csharp
// 用一个 0×0 的隐藏窗口接收托盘回调消息
_window = new HwndSource(new HwndSourceParameters("SysPulseTrayWindow") { Width = 0, Height = 0 });

// Shell_NotifyIcon 的回调统一走 WM_APP+1，lParam 低 16 位是鼠标事件
private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
{
    if (msg != WM_TRAYICON) return IntPtr.Zero;
    switch (lParam.ToInt32() & 0xFFFF)
    {
        case WM_LBUTTONUP: /* 切换形态（带 400ms 去抖，防双击连切） */ break;
        case WM_RBUTTONUP: /* GetCursorPos 取位置后弹菜单 */ break;
    }
    return IntPtr.Zero;
}
```

### 4.2 自启：一条"绕路"但正确的链路

约束：**必须在任务管理器→启动应用里可见**（只认 Run 键和启动文件夹），**又不能弹 UAC**（程序需要管理员权限）。

方案：

```
HKCU\...\Run\SysPulse
   → SysPulseLauncher.exe（无窗口、不需要管理员）
      → schtasks /run /tn SysPulse
         → SysPulse.exe（以"最高权限"运行计划任务里保存的令牌，无 UAC）
```

细节：

- 计划任务用 `/SC ONCE /SD 2076/12/02`（50 年后），等于"没有触发器"，只按需调用；
- 启动器单独一个 exe，是为了让任务管理器里显示正常的名字和图标，而不是 `schtasks.exe`；
- 读 `StartupApproved\Run` 的禁用标记，使用户在任务管理器里关掉后，程序设置里的勾选状态能同步。

---

## 5. 踩过的坑（现象 → 根因 → 方案）

| 现象 | 根因 | 方案 |
| --- | --- | --- |
| 悬浮窗整块空白 | 分层窗口（[A11](04-glossary.md#a11)）+ 硬件加速不兼容 | `RenderMode.SoftwareOnly` |
| 设置窗口不绘制/被裁切 | WPF 在软件渲染下的绘制异常 | 设置窗口改用 WinForms |
| 任务栏条左右抖动 ±18px | 单元格宽度随文本变化 | 按最大文本预留 `MinWidth` |
| 任务栏条压住窗口按钮 | 无法获取按钮边界 | UIA 测量 + 四级降级 |
| 右键菜单跑出屏幕 | 未做边界约束 | 测量后按工作区夹紧/翻转 |
| CPU 温度 `--` | MSR 有效位判断错（bit31 → bit11） | 查手册修正 |
| CPU 温度 `--`（Win11 更新后） | Defender 把 `TrafficMonitor.sys` 判为易受攻击驱动并删除，WinRing0 服务/设备随之消失（服务错误码 1060） | 安装 PawnIO 驱动，LHM 0.9.6 的 CPU 温度兜底自动接管 |
| 每 60 秒 4 秒满核 | LHM 磁盘枚举 + SMART 慢 | 直读 IOCTL，失败则低频兜底 |
| 新建画刷导致每秒重绘 | 引用比较永远不等 | 画刷按颜色缓存 |
| 托盘图标点两次才响应 | 双击触发两次 UP | 400 ms 去抖 |
| 窗口移动白耗 CPU | 每秒 `SetWindowPos` | 位置未变则跳过 |

---

## 6. 想改代码？从这里下手

### 6.1 加一个指标（以"电池电量"为例）

1. `Sensors/` 加一个读取类，返回 `double?`（拿不到就返回 `null`）；
2. `SensorSnapshot` 加字段；
3. `SensorHub.ReadOnce()` 里调用它；
4. `AppSettings` 加一个 `ShowBattery` 开关（记得给默认值）；
5. `MainViewModel` 加文本属性 + 可见性属性；
6. `MainWindow.xaml` 里加一行绑定；
7. `SettingsForm` 的"显示项目"里加复选框。

### 6.2 改档位阈值

`Ui/TaskbarBarWindow.cs` 里的 `ComputeWidths()` / `ApplyAvoidance()`：阈值由三个档位的实际宽度决定，改内容后阈值会自动跟着变。

### 6.3 改配色

`Ui/Theme.xaml` 是主色；每个指标的颜色在 `AppSettings` 里（默认值），可在设置窗口改。

---

## 7. 构建与发布

```powershell
# 开发构建（不需要管理员，方便调试）
dotnet build SysPulse.csproj -c Debug -p:UseAdminManifest=false

# 发布（生成需要管理员的正式版）
dotnet publish SysPulse.csproj -c Release -r win-x64 --self-contained false `
  -p:UseAdminManifest=true -o "E:\software\SysPulse"

# 启动器（独立工程，发布后把 SysPulseLauncher.* 拷进主程序目录）
dotnet publish SysPulse.Launcher\SysPulseLauncher.csproj -c Release -r win-x64 --self-contained false -o out
Copy-Item out\SysPulseLauncher.* "E:\software\SysPulse\" -Force
```

> **一个容易踩的坑**：启动器工程放在主工程目录下，主工程的默认源码通配（`**/*.cs`）会把它一起编译，导致"多个入口点"报错。`SysPulse.csproj` 里用 `<Compile Remove="SysPulse.Launcher\**" />` 显式排除了这个子目录——凡是"项目套项目"的目录结构，都要做这一步。

> **提示**：`UseAdminManifest` 是一个自定义属性，根据它的值在 `app.manifest` 与 `app.dev.manifest` 之间切换——这是"同一份代码、两种运行姿态"的常见做法，避免开发时每次都要 UAC。


