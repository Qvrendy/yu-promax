# 桌宠项目 · 环境验证笔记

2026-11-29 实测。这台机器能不能做桌面挂件、怎么做才稳，结论都在这里。

## 结论：能做

透明无边框置顶窗口在 WPF 里工作正常，**稳定 60 fps**，逐像素透明（不是抠色键），并且能从会话里截图看到它。

## 这台机器的事实

| 项 | 值 |
|---|---|
| 物理分辨率 | **2880 × 1920**（3:2） |
| 缩放 | **200%**（`GetDpiForWindow` 返回 192 ppi） |
| 逻辑分辨率（DIP） | 1440 × 960，工作区 1440 × 912 |
| 显示器数量 | 1 |
| 进程 | x86 可跑；session 1，`UserInteractive = True` |
| 编译 | 无 .NET SDK，用系统自带 `csc 4.8`（**只能写 C# 5**） |

## 编译方法（零安装）

```powershell
$csc   = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
$wpf   = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\WPF'
$sxaml = 'C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Xaml\v4.0_4.0.0.0__b77a5c561934e089\System.Xaml.dll'

& $csc /nologo /target:winexe /platform:x86 /optimize+ /debug- /out:Pet.exe `
  /r:"$wpf\PresentationFramework.dll" `
  /r:"$wpf\PresentationCore.dll" `
  /r:"$wpf\WindowsBase.dll" `
  /r:"$sxaml" `
  Program.cs
```

坑：
- `System.Xaml.dll` **不在** `WPF\` 目录里，要去 GAC 拿。
- `using System.IO` 和 `using System.Windows.Shapes` 同时存在时，`Path` 有歧义，必须写 `System.IO.Path`。
- C# 5：没有 `$"..."`、没有元组、没有 `nameof`、没有 `?.`。

## 启动方法（重要）

| 方式 | 结果 |
|---|---|
| `& $exe` 直接调用 | **不可靠**，进程不出现、不留日志 |
| `cmd /c start "" "exe"` | 能起，但会**阻塞** PowerShell 直到程序退出 |
| `cmd /c "exe"` | **可靠**，同步阻塞直到退出（用它放进后台任务最稳） |

结论：用 `cmd /c "exe"` 放进后台任务启动。

## 截图方法（关键）

必须**先声明 Per-Monitor DPI 感知**，否则 `CopyFromScreen` 只拿到左上角 1440×960（屏幕的 1/4），看起来就像"窗口没显示"。

```powershell
Add-Type @"
using System.Runtime.InteropServices;
public class Dpi2 {
  [DllImport("shcore.dll")] public static extern int SetProcessDpiAwareness(int value);
  [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
}
"@
[void][Dpi2]::SetProcessDpiAwareness(2)   # 2 = PER_MONITOR_DPI_AWARE
$w = [Dpi2]::GetSystemMetrics(0)   # 2880
$h = [Dpi2]::GetSystemMetrics(1)   # 1920
```

然后 `CopyFromScreen(0,0,0,0,(2880,1920))`，一次约 2 秒、2 MB。

## 渲染性能

| 方案 | 帧率 |
|---|---|
| `DispatcherTimer` 16 ms | **36 fps**（不准，别用） |
| `CompositionTarget.Rendering` | **60.1 fps**（跟垂直同步，用它） |

透明分层窗口是软件渲染，但 400×400 窗口画三五个图形完全无压力，还有余量。

## 已踩的坑

1. **WPF 的 `PrimaryScreenWidth` 返回 DIP 不是物理像素**（1440 而非 2880）。位置计算一律用 DIP，截图一律用物理像素。
2. **`AllowsTransparency = true` 必须配合 `WindowStyle = None` 和 `Background = Transparent`**，三者缺一就会出黑底。
3. 窗口坐标在 DIP 里写，Win32 `GetWindowRect` 拿到的是物理像素，两者差 2 倍，调试时容易看晕。
4. `SetWindowPos` 传的是**物理像素**，和 WPF 的 `Left/Top`（DIP）不是一套单位。

## 文件

- `test/TestWindow.cs` — 第一版：验证窗口能否显示、渲染循环。
- `test/TestWindow2.cs` — 第二版：加 Win32 真实坐标、DPI 查询、强制置顶。
- `test/desktop4.png` — 全屏实测截图（2880×1920）。
- `test/window-crop.png` — 窗口区域裁切，看得清透明叠加效果。
- `test/run.log`、`test/run2.log` — 程序自己写的运行日志。
