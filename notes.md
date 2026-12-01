# 开发笔记

这个桌宠从零写到现在踩过的坑都在这里。如果你要改它、或者想用同样的方式做别的桌面挂件，
这份笔记能帮你少走几个小时的弯路。

---

## 1. 环境

| 项 | 值 |
|---|---|
| 系统 | Windows 11 25H2（build 26200） |
| 屏幕 | **2880 × 1920 物理像素，200% 缩放（192 ppi）** |
| 逻辑分辨率 | 1440 × 960 DIP，工作区 1440 × 912 |
| .NET | **只有运行时（8 / 9），没有 SDK** |
| 编译器 | `C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe`（4.8，**只能写 C# 5**） |
| GPU | Intel Arc 核显，无独显 |

C# 5 意味着：没有字符串插值 `$""`、没有元组、没有 `?.`、没有 `nameof`、没有表达式体成员。
写起来啰嗦，但完全够用。

---

## 2. 零依赖编译

整个项目不装任何东西就能编译，靠的是系统自带的 csc 和 WPF 程序集。

```powershell
$csc   = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe'
$wpf   = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319\WPF'
$sxaml = 'C:\Windows\Microsoft.NET\assembly\GAC_MSIL\System.Xaml\v4.0_4.0.0.0__b77a5c561934e089\System.Xaml.dll'

& $csc /nologo /target:winexe /platform:x86 /optimize+ /debug- `
  "/out:鱼ProMax.exe" `
  "/win32icon:鱼ProMax.ico" `
  "/r:$wpf\PresentationFramework.dll" `
  "/r:$wpf\PresentationCore.dll" `
  "/r:$wpf\WindowsBase.dll" `
  "/r:$sxaml" `
  src\Skins.cs src\ImageSkin.cs src\Pet.cs src\Program.cs
```

### 三个必须知道的细节

1. **`System.Xaml.dll` 不在 `WPF\` 目录里**，得去 `GAC_MSIL` 拿。少了它 `csc` 会报 CS0006。
2. **`Path` 有歧义**：同时 `using System.IO` 和 `using System.Windows.Shapes` 时，
   `Path` 指的是哪个不确定，必须写 `System.IO.Path`。
3. **`/platform:x86`** 是因为直接引用了 `Framework`（32 位）下的 WPF 程序集。

---

## 3. 透明窗口

```csharp
WindowStyle = WindowStyle.None;
AllowsTransparency = true;
Background = Brushes.Transparent;
Topmost = true;
ShowInTaskbar = false;
```

三者缺一不可，少一个就是黑底。

### 坑：`RenderTransformOrigin` 不能和变换自带中心点同时用

我给根节点设了 `RenderTransformOrigin = (0.5, 1)`，同时每个变换（挤压、旋转、翻转）又各自带了
`CenterX / CenterY`。两个原点叠加后，**水平翻转的内容会被推出画布**——表现是"走路时整个人消失"。

日志里一切正常（姿势、位置、图片尺寸都对），屏幕上却什么都没有。找这个问题花了好几轮。

**结论：根节点用 `(0, 0)`，所有中心点交给各个变换自己带。**

---

## 4. 渲染与帧率

| 方案 | 实测帧率 |
|---|---|
| `DispatcherTimer`，16 ms | **36 fps** |
| `CompositionTarget.Rendering` | **60 fps**（跟垂直同步） |

用 `CompositionTarget.Rendering`，它的参数里没有 dt，得自己用 `Stopwatch` 算，并做上限保护：

```csharp
double dt = now - _lastT;
if (dt <= 0) dt = 0.0001;
if (dt > 0.1) dt = 0.1;      // 卡顿时别让物理跳太远
```

FPS 平滑也要防抖——第一帧的 dt 极小，`1/dt` 会飙到几百，把平滑值带飞：

```csharp
if (dt > 0.004) _fps = _fps * 0.92 + (1.0 / dt) * 0.08;
```

---

## 5. 交互（最难的部分）

### 坑一：`ShowActivated = false` 会吞掉所有点击

第一版为了"点它不抢焦点"，把窗口设成不激活。结果 **WPF 把每一次点击都当成"激活窗口的尝试"并吞掉**，
事件根本传不到代码里。

表现是"点她完全没反应"。我先后误判成：被别的窗口挡住 → 命中区域算错 → 走路移动太快点不中。
全是错的。

改 `ShowActivated = true` 之后一切通畅——但代价是抢焦点，而且**第一下点击要用来激活，感觉慢半拍**。

### 最终方案：原始消息 + 不激活

```csharp
// 不抢焦点
ShowActivated = false;

// 点我别激活我
if (msg == WM_MOUSEACTIVATE) { handled = true; return new IntPtr(MA_NOACTIVATE); }

// 点击和拖拽自己处理，不经过 WPF 输入层
if (msg == WM_LBUTTONDOWN)  { SetCapture(hwnd); ... }
if (msg == WM_MOUSEMOVE)    { 拖动窗口 ... }
if (msg == WM_LBUTTONUP)    { ReleaseCapture(); 跳 or 掉落 ... }
```

这样既没有"第一下被吞"，也不会激活窗口。

> 遗留：WPF 自己的输入管理仍会在点击时激活窗口（控制条、形象面板是 WPF 控件），
> 所以焦点还是会跑过来一点。要彻底去掉得把控件也自绘，暂时接受。

### 坑二：透明区域穿透

窗口是个 200×277 的方块，角色只占中间一块。不做处理的话，**角色旁边的空白也会吃掉点击**。

在 `WM_NCHITTEST` 里判断：命中区域之外返回 `HTTRANSPARENT`，把点击交给下层窗口。

命中区域来自素材的 **alpha 内容外框**，不是画布尺寸。

### 坑三：客户区坐标 ≠ 屏幕坐标（最阴的一个）

`WM_NCHITTEST` 的 `lParam` 是**屏幕坐标**，而 `WM_LBUTTONDOWN` / `WM_LBUTTONUP` / `WM_MOUSEMOVE`
的 `lParam` 是**客户区坐标**。

我图省事，让它们共用一个换算函数，那个函数按屏幕坐标写（`sx / k - Left`）。
于是点击路径算出来的点**永远在窗口外**，`IsOverPet` 恒为 `false`，原始消息那条分支从来没执行过。

可怕的地方是它**不报错**：`return false` 之后就安静地退回去让 WPF 处理。
表现分别是：

- 点击"正常"，但焦点还是被抢（WPF 在处理，而 WPF 会激活窗口）
- 第一下点击慢半拍（激活把它吃掉了）
- 长按换装完全没反应（原始消息分支压根没跑）
- 日志一条都不写

排查时先加了日志，发现**连"按下"都没有**，才意识到不是长按的判断错了，而是整个分支没进。
后来改成：

```csharp
// 鼠标消息：客户区坐标，只除以 DPI 缩放
wx = cx / k;
wy = cy / k;
```

**验证技巧**：原始消息不依赖真实光标，所以可以直接往自己的窗口投递消息来测：

```csharp
PostMessage(hwnd, 0x0201, new IntPtr(1), lParam);   // 假装按下
PostMessage(hwnd, 0x0202, IntPtr.Zero, lParam);     // 假装抬起
```

（`lParam` 用 `(y << 16) | x` 拼。）这样不用真人点鼠标也能把长按、拖拽跑一遍。

> 顺带把拖拽阈值从 5 DIP 放到 12 DIP——5 个 DIP 在 200% 屏上只有 10 个物理像素，
> 手一抖就被判成拖动，长按直接取消。

---

## 6. 素材

### 比例必须分类处理

素材是四批，头宽/身高完全不同，**混用会让换姿势时像换了个人**：

| 素材 | 头宽/身高 | 用途 |
|---|---|---|
| 旧三视图 | 0.40 | 等身形象 |
| 六个互动动作 | 0.63–0.65 | Q 版形象 |
| 冬装三视图 | 0.52–0.55 | 冬装形象 |
| 九张表情头像 | 0.76–0.81 | **只能当气泡** |

早先把前两类按同一比例缩放混用，坐下时头会突然胀大 1.5 倍。现在每个形象各自定基准缩放，不跨类套用。

### 脚底对齐按 alpha 内容算

每张图底部都有 13–30px 透明留白。按画布底边对齐会让角色悬空几十 DIP，
必须扫 alpha 通道找到真实脚底。

### 尺寸上限

```
显示物理像素 = 内容像素 × 基准缩放 × 倍率 × DPI
要不糊，它不能超过原始内容像素
→ 倍率上限 = 1 / (基准缩放 × DPI) × 0.98
```

200% 屏上：Q 版 1.17、等身 1.63、冬装 3.00（冬装原图分辨率最高）。

### 眨眼只能靠独立眼睛层

冬装素材把眼睛单独画了一层（同画布、同坐标的透明 PNG），才能做眨眼。
另外两个形象的眼睛画死在身体里，拆不开。

试过两条歪路，都不行：

- **相减**：有脸图 − 无脸图。但 AI 的"无脸版"是**重画**的，不是擦除，逐像素差 20% 以上，满身细边缘线。
- **硬贴**：把闭眼图的脸裁下来贴到有脸图上。位置能对上，但整片颜色偏白、出现方块边。

> 结论：要眨眼就得让画师出**透明眼睛层**，不要指望"擦除"或"移植"。

---

## 7. 走路

4 帧循环，9 帧/秒，46 DIP/秒沿任务栏移动。

三个细节：

1. **切出来的帧比正面图小 2.26 倍**（内容高 580 vs 1311），要按比例补回同一身高。
2. **帧本身朝左**，所以往左走不翻转、往右走才镜像。一开始搞反了，变成倒着走。
3. **鼠标一进来就停**——走路时窗口整块不穿透（否则鼠标消息进不来），
   收到 `WM_MOUSEMOVE` 立刻停止，不等 WPF 的悬停事件。

---

## 8. 编码（坑得很隐蔽）

| 文件类型 | 规则 |
|---|---|
| `.cs` 源文件 | UTF-8 无 BOM，csc 能正确读中文 |
| `.ps1` 脚本 | **必须有 BOM**，否则 PowerShell 5.1 按 GBK 读，中文把引号吃掉 → 语法错误 |
| `.bat` / `.cmd` | **只能写纯 ASCII**。中文会被编码搞坏，cmd 把乱码当命令执行 |
| `.bat` 里必须有中文 | 用 GBK（936）保存，不要 `chcp 65001` |

`build.ps1` 一开始没 BOM，输出文件名里的中文被读成乱码，生成了一个乱码名的 exe。

在 `.bat` 里避免中文路径的办法：用通配符找文件，别硬编码名字。

```bat
for %%F in ("*.exe") do start "" "%%~fF"
```

---

## 9. 发布到 GitHub

这台机器上推送有几个坑，`gh` 都正常，卡的是 `git`：

| 坑 | 现象 | 解决 |
|---|---|---|
| 代理没开 | 连不上 `127.0.0.1:7890` | 打开 VPN |
| schannel TLS | `SEC_E_NO_CREDENTIALS`——沙箱拿不到 Windows 证书存储 | `-c http.sslBackend=openssl` |
| CA 路径 | `error adding trust anchors` | `-c http.sslCAInfo=D:\Git\ucrt64\etc\ssl\certs\ca-bundle.crt` |
| 凭证助手 | `couldn't create signal pipe` | 助手是 shell 脚本，沙箱不让建管道；改用 `gh auth token` 推到显式 URL |

能用的推送命令：

```powershell
$tok = (& gh auth token).Trim()
git -c http.sslBackend=openssl -c "http.sslCAInfo=<CA路径>" -c credential.helper= `
    push "https://x-access-token:$tok@github.com/Qvrendy/yu-promax.git" main:main
```

token 只在命令行里出现，不会被写进 `.git/config`。

---

## 10. 公开版与完整版

仓库拆成两个：**公开的只有三个原创形象，完整的那个放本地/私有仓**。

| 仓库 | 地址 | 内容 |
|---|---|---|
| 公开 | `Qvrendy/yu-promax` | 3 个形象（阿鲸 Q版/等身/冬装），26 张素材 |
| 私有 | `Qvrendy/yu-promax-private` | 5 个形象，多出 DeepSeek 鲸与拉普兰德的素材 |

拆开的原因：后两套素材有版权顾虑——DeepSeek 鲸是官方 logo 的 AI 衍生图，
拉普兰德是《明日方舟》角色的同人立绘。自己玩没事，公开发布就是另一回事。

### 同一份代码，靠素材自动区分

形象不再写死数量，而是**看 `art/` 下有没有对应素材**：

```csharp
// src/Skins.cs
if (ArtExists("ds/form00.png")) ids.Add(3);   // DeepSeek 鲸
if (ArtExists("lp/form00.png")) ids.Add(4);   // 拉普兰德
```

好处是两个仓库共用一份代码，不用维护分支。删掉 `art/ds`、`art/lp`，
形象面板自动只剩三个；放回去，五个都回来。

### 本地只往私有仓推

```powershell
git remote        # origin = yu-promax-private
```

**默认远程指向私有仓**，避免顺手 `git push` 把受限素材推出去。

### 更新公开版

```powershell
# 双击 工具\发布公开版.ps1，或
powershell -ExecutionPolicy Bypass -File .\工具\发布公开版.ps1
```

脚本会：复制工作区（不含 `.git`）→ 删 `art/ds`、`art/lp` 和两张截图 →
把 `README.md` 换成 `README.public.md` → `git init` 建一条干净提交 →
校验文件清单里没有受限路径 → 强推。校验不过就直接中止。

**注意：不能只删文件再提交。** 旧提交里还留着图片，任何人 checkout 旧版本都能拿到。
必须重建历史（脚本用的是"全新 `git init` + 单条提交 + force push"），
覆盖之后正常浏览就翻不到了。

> `git filter-branch` 在这台机器上用不了：内部要跑 `sh.exe`，而沙箱不让建管道
> （`couldn't create signal pipe`）。所以选了更简单也更彻底的"重建历史"。

### 发布 Checklist

1. 改完代码，`build.ps1` 编译，跑一下确认没崩
2. `git push` 到私有仓
3. 要发版：`gh release create v1.x <zip>`，zip 里只放 `exe + art + 使用说明`，
   **先确认 art 里没有 `ds/` 和 `lp/`**
4. 要更新公开源码：跑 `工具\发布公开版.ps1`

---

## 11. 速查表

| 症状 | 大概率原因 |
|---|---|
| 点她没反应 | `ShowActivated = false` 吞了点击 |
| 点击能响应但日志不写、长按无效 | 原始鼠标消息的坐标当成屏幕坐标算了（应是客户区） |
| 走路时整个人消失 | 根节点 `RenderTransformOrigin` 和变换中心点叠加 |
| 换姿势时头变大 | 素材比例分类混用 |
| 角色悬空 | 按画布底边对齐，而不是 alpha 内容 |
| 动画一顿一顿 | 用了 `DispatcherTimer` |
| 调试面板 FPS 跳到 100+ | 首帧 dt 太小，`1/dt` 爆炸 |
| 窗口旁边点不动桌面 | 没做 `WM_NCHITTEST` 穿透 |
| `.bat` 一跑一堆乱码命令 | 文件里有中文且不是 GBK |
| `.ps1` 报"字符串缺少终止符" | 没有 BOM |
| 截图只有屏幕左上角 | 截图前没声明 Per-Monitor DPI 感知 |
| 托盘图标不显示 | 这台机器上 `NotifyIcon` 静默失败，改用控制条 |

---

## 附：源码规模

| 文件 | 行数 | 职责 |
|---|---:|---|
| `src/Pet.cs` | 1433 | 窗口、物理、姿势状态机、交互、控制条、气泡 |
| `src/ImageSkin.cs` | 432 | 素材加载、比例归一化、脚底对齐、眼睛层 |
| `src/Program.cs` | 113 | 入口、参数、崩溃日志 |
| `src/Skins.cs` | 62 | 形象登记 |
