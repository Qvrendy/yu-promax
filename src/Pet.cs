// 动作层：呼吸、眨眼、眼神、拖拽、重力、落地、摸头。
// 永远只通过 PetRig 暴露的部位和变换来操作，不直接画任何形状。
// 所以换皮肤时这个文件不需要改。

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace DesktopPet
{
    public enum PetState { Idle, Dragging, Falling }

    public class PetWindow : Window
    {
        // 画布 200×200，脚底正好在 y = 200，所以窗口底边 = 地面
        const double StageW = 200;
        const double StageH = 200;
        const double Gravity = 2600;     // DIP / s²
        const double HopSpeed = 640;     // 起跳初速
        const double LONG_PRESS = 0.65;  // 长按多久算换装
        const double SLEEP_AFTER = 55;   // 多久没人理就换睡衣（秒）
        const double BlinkDur = 0.15;

        Canvas _stage;
        Canvas _scene;
        ScaleTransform _sceneScale;
        double _sizeScale = 1.0;    // 用户可调的大小倍率
        bool _locked;               // 锁定：不能调大小、不能拖
        bool _ready;                // 窗口显示、DPI 可用之后才做钳制和摆位
        bool _skinForced;           // 命令行指定了形象，就别被 settings.txt 覆盖
        bool _forceClosedEyes;      // 调试用：强制闭眼，方便截图核对叠层
        bool _movedByUser;          // 用户手动拖过之后，别再自动摆位
        Canvas _overlay;
        Canvas _bubbleLayer;
        TextBlock _debug;
        Image _bubble;
        ScaleTransform _bubbleScale;
        double _bubbleT = -1;      // <0 表示气泡不显示
        string _lastFace = "";
        PetRig _rig;
        int _skinIndex;
        int _outfit;                 // 站姿的装束：0 等身 / 1 冬装（长按切换）

        PetState _state = PetState.Idle;
        double _top;
        double _vy;
        double _squash;      // 0..1，落地时的挤压量
        double _t;
        double _lastT;
        Stopwatch _clock = Stopwatch.StartNew();
        Rect _work;
        double _groundTop;

        bool _blinking;
        double _blinkStart;
        double _nextBlink;

        // 位图皮肤的眼睛叠层（只有冬装那套有）
        bool _eyeBlinking;
        double _eyeBlinkStart;
        double _nextEyeBlink;

        double _lookX, _lookY;      // -1..1，眼神偏移
        double _hoverAmt;           // 0..1，悬停靠近的程度
        bool _hover;

        bool _mouseDown;
        bool _dragging;
        Point _dragOffset;
        Point _downScreen;

        Random _rng = new Random();
        double _fps = 60;
        bool _showDebug;
        bool _selfTest;         // 自检：不需要鼠标也会自己跳、自己摔
        bool _passthrough = true;   // 透明区域穿透（--no-passthrough 可关）
        bool _didHop;
        bool _didDrop;

        // 走路
        bool _walking;
        double _walkTargetX;
        double _walkFrameT;
        int _walkFrameIdx;
        double _nextWalkAt = 15;
        bool _rawDown;              // 原始消息里按下了左键
        bool _rawDragging;          // 原始消息里正在拖
        double _pressT;             // 按下的时刻（判断长按）
        bool _longPressed;          // 这一次按下已经算长按，抬手别再当点击
        double _rawX, _rawY;        // 上一帧的窗口坐标（DIP）
        bool _walkEnabled = true;   // settings.txt 里 walk=0 可整体关掉走路
        Border _bar;
        Canvas _sayLayer;
        Border _sayBox;
        TextBlock _sayText;
        ScaleTransform _sayScale;
        double _sayT = -1;
        double _sayNextAt = 22;
        double _morphT = -1;        // 形态切换动画的进度（<0 表示没在切换）
        bool _morphSwapped;
        string _morphTarget;       // 这次要换到哪张图
        bool _morphQueued;          // 蓄力期间又点了一下，等这次换完立刻接上
        int _morphIndex;
        double _nextFidgetAt = 9;   // 下一次自发小动作的时间（做完会回到正面待一阵）
        string _forcedPose = null;   // 调试：钉住某个姿势不动
        bool _forceBar;              // 调试：强制显示控制条，便于截图
        bool _walkTest;              // 调试：立刻往左走一小段，便于定点观察

        // 姿势状态机
        double _poseHoldUntil;  // 当前短动作播到什么时候
        string _heldPose = "stand";
        double _lastInteract;   // 最后一次被打扰的时间，用来判断"没人理它多久了"
        int _clicks;            // 收到几次按下（诊断用）
        int _ups;               // 收到几次抬起
        int _wmHitTest;         // WM_NCHITTEST 次数
        int _wmMove;            // WM_MOUSEMOVE 次数
        int _wmDown;            // WM_LBUTTONDOWN 次数
        int _lastMsg;           // 最后收到的消息 id

        public PetWindow(int skin, bool debug, double exitAfter, bool selfTest, bool passthrough, bool forceClosedEyes, string forcedPose)
        {
            _forceClosedEyes = forceClosedEyes;
            _forcedPose = string.IsNullOrEmpty(forcedPose) ? null : forcedPose;
            _forceBar = (forcedPose == "__bar__");
            _skinForced = (skin >= 0);
            _skinIndex = skin >= 0 ? skin : 0;
            _showDebug = debug;
            _selfTest = selfTest;
            _passthrough = passthrough;

            // --- 窗口：透明、无边框、置顶、不抢焦点、不进任务栏 ---
            this.WindowStyle = WindowStyle.None;
            this.AllowsTransparency = true;
            this.Background = Brushes.Transparent;
            this.Topmost = true;
            this.ShowInTaskbar = false;
            this.ShowActivated = false;      // 不抢焦点；点击由 Win32 消息自己处理，不依赖 WPF 输入层
            this.ResizeMode = ResizeMode.NoResize;
            this.Width = StageW;
            this.Height = StageH;
            this.Title = "鱼ProMax";

            _work = SystemParameters.WorkArea;
            _groundTop = _work.Bottom - StageH;

            Grid root = new Grid();
            root.Background = Brushes.Transparent;   // 必须给背景才能收到鼠标事件

            // scene 是"舞台"：固定逻辑尺寸，靠缩放变换整体放大缩小，窗口跟着变大。
            // 这样素材不会被重新解码，清晰度也由 sizeScale 的上限保证。
            _scene = new Canvas();
            _scene.Width = StageW;
            _scene.Height = StageH;
            _scene.HorizontalAlignment = HorizontalAlignment.Center;
            _scene.VerticalAlignment = VerticalAlignment.Bottom;
            _scene.RenderTransformOrigin = new Point(0.5, 1.0);
            _sceneScale = new ScaleTransform(1, 1);
            _scene.RenderTransform = _sceneScale;
            root.Children.Add(_scene);

            _stage = new Canvas();
            _stage.Width = StageW;
            _stage.Height = StageH;
            _scene.Children.Add(_stage);

            // 表情气泡单独一层：不跟随身体的挤压变形，也不吃鼠标
            _bubbleLayer = new Canvas();
            _bubbleLayer.Width = StageW;
            _bubbleLayer.Height = StageH;
            _bubbleLayer.IsHitTestVisible = false;

            _bubble = new Image();
            _bubble.Visibility = Visibility.Collapsed;
            _bubble.IsHitTestVisible = false;
            _bubbleScale = new ScaleTransform(1, 1);
            _bubble.RenderTransform = _bubbleScale;
            _bubbleLayer.Children.Add(_bubble);
            _scene.Children.Add(_bubbleLayer);

            _bar = BuildControlBar();
            root.Children.Add(_bar);

            BuildPicker(root);

            BuildSayLayer(_scene, StageW, StageH);

            _overlay = BuildDebugLayer();
            root.Children.Add(_overlay);

            this.Content = root;

            // 初始位置：右下角，脚踩在任务栏上沿
            this.Left = _work.Right - StageW - 40;
            _top = _groundTop;
            this.Top = _top;

            LoadSettings();          // 上次的大小 / 锁定状态 / 形象
            MountSkin(_skinIndex);
            if (_rig != null && !string.IsNullOrEmpty(_rig.GreetLine)) Say(_rig.GreetLine);

            // 调试：--pose __say__ 立刻冒一句，便于截图核对气泡
            if (_forcedPose == "__say__") { _forcedPose = null; Say("今天也要加油"); }
            if (_forcedPose == "__dragtest__")
            {
                _forcedPose = null;
                System.Windows.Threading.DispatcherTimer dt2 = new System.Windows.Threading.DispatcherTimer();
                dt2.Interval = TimeSpan.FromMilliseconds(220);
                int step = 0;
                double startLeft = 0;
                dt2.Tick += delegate
                {
                    double kk = Scale(); if (kk <= 0) kk = 1.0;
                    IntPtr h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    int cy2 = (int)(this.Height * kk / 2);
                    step++;
                    if (step == 1) { startLeft = this.Left; LogPress("左=" + this.Left.ToString("0.0")); }
                    if (step == 1) { int cx = 90; LogPress("投递 按下 cx=" + cx); PostMessage(h, 0x0201, new IntPtr(1), new IntPtr((cy2 << 16) | cx)); }
                    else if (step == 2) { int cx = 20; LogPress("投递 移动 cx=" + cx + " 之后左=" + this.Left.ToString("0.0")); PostMessage(h, 0x0200, new IntPtr(1), new IntPtr((cy2 << 16) | cx)); }
                    else if (step == 3) { int cx = 20 - 140; LogPress("投递 再移动 cx=" + cx + "（窗口已右移30px，光标其实没动）"); PostMessage(h, 0x0200, new IntPtr(1), new IntPtr((cy2 << 16) | cx)); }
                    else if (step == 4) { LogPress("拖拽后 左=" + this.Left.ToString("0.0")); PostMessage(h, 0x0202, IntPtr.Zero, new IntPtr((cy2 << 16) | 180)); }
                    else if (step == 5) { LogPress("换装前 左=" + this.Left.ToString("0.0")); SwapOutfit(); LogPress("换装后 左=" + this.Left.ToString("0.0") + " outfit=" + _outfit); dt2.Stop(); }
                };
                dt2.Start();
            }
            if (_forcedPose == "__fakepress__")
            {
                _forcedPose = null;
                double kk = Scale(); if (kk <= 0) kk = 1.0;
                int cx = (int)(this.Width * kk / 2);
                int cy = (int)(this.Height * kk / 2);
                IntPtr lp = new IntPtr((cy << 16) | (cx & 0xFFFF));
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    IntPtr h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    LogPress("投递假按下 " + cx + "," + cy + " hwnd=" + h);
                    PostMessage(h, 0x0201, new IntPtr(1), lp);
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                System.Windows.Threading.DispatcherTimer ft = new System.Windows.Threading.DispatcherTimer();
                ft.Interval = TimeSpan.FromSeconds(1.3);
                ft.Tick += delegate
                {
                    ft.Stop();
                    IntPtr h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    LogPress("投递假抬起");
                    PostMessage(h, 0x0202, IntPtr.Zero, lp);
                };
                ft.Start();
            }
            if (_forcedPose == "__swap__")
            {
                _forcedPose = null;
                System.Windows.Threading.DispatcherTimer sw = new System.Windows.Threading.DispatcherTimer();
                sw.Interval = TimeSpan.FromSeconds(0.6);
                sw.Tick += delegate { sw.Stop(); SwapOutfit(); };
                sw.Start();
            }
            if (_forcedPose == "__morph__")
            {
                _forcedPose = null;
                System.Windows.Threading.DispatcherTimer dm = new System.Windows.Threading.DispatcherTimer();
                dm.Interval = TimeSpan.FromSeconds(1.1);
                dm.Tick += delegate { StartMorph(); };
                dm.Start();
            }
            if (_forcedPose == "__pick__") { _forcedPose = null; _forceBar = true; ShowPicker(); }

            // --- 事件 ---
            this.MouseLeftButtonDown += OnDown;
            this.MouseMove += OnMove;
            this.MouseLeftButtonUp += OnUp;
            this.MouseEnter += delegate { _hover = true; _lastInteract = _t; };
            this.MouseLeave += delegate { _hover = false; };
            this.MouseRightButtonUp += OnRightUp;
            this.MouseWheel += OnWheel;
            this.KeyDown += OnKey;

            CompositionTarget.Rendering += OnFrame;

            _nextBlink = 1.5 + _rng.NextDouble() * 2.0;
            _lastT = 0;

            if (exitAfter > 0)
            {
                DispatcherTimer q = new DispatcherTimer();
                q.Interval = TimeSpan.FromSeconds(exitAfter);
                q.Tick += delegate { q.Stop(); Application.Current.Shutdown(); };
                q.Start();
            }
        }

        // ---------------- 消息钩子（诊断：看 Windows 到底有没有把鼠标消息送进来） ----------------

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            HwndSource src = PresentationSource.FromVisual(this) as HwndSource;
            if (src != null) src.AddHook(WndProc);

            // 窗口显示后 DPI 才拿得到，这里必须按真实 DPI 重算一次大小上限
            _ready = true;
            ApplySize();
        }

        [DllImport("user32.dll")]
        static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        static extern IntPtr SetCapture(IntPtr hWnd);

        [DllImport("user32.dll")]
        static extern bool ReleaseCapture();

        const int WM_MOUSEACTIVATE = 0x0021;
        const int MA_NOACTIVATE = 3;

        /// <summary>
        /// 鼠标消息（WM_LBUTTONDOWN/UP、WM_MOUSEMOVE）的 lParam 是**客户区坐标**，
        /// 除以 DPI 缩放就是窗口内 DIP，不能再减窗口位置。
        /// （WM_NCHITTEST 的 lParam 才是屏幕坐标，那边单独算。）
        /// </summary>
        void ToWindowDip(IntPtr lParam, out double wx, out double wy)
        {
            int v = (int)lParam;
            int cx = (short)(v & 0xFFFF);
            int cy = (short)((v >> 16) & 0xFFFF);
            double k = Scale();
            if (k <= 0) k = 1.0;
            wx = cx / k;
            wy = cy / k;
        }

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            _lastMsg = msg;
            if (msg == 0x0084)                   // WM_NCHITTEST
            {
                _wmHitTest++;
                // 透明区域穿透：别让 200×240 的方块吃掉角色旁边的点击
                if (_passthrough && _state != PetState.Dragging)
                {
                    int v = (int)lParam;
                    int sx = (short)(v & 0xFFFF);
                    int sy = (short)((v >> 16) & 0xFFFF);
                    double k = Scale();
                    if (k <= 0) k = 1.0;

                    double wx = sx / k - this.Left;
                    double wy = sy / k - this.Top;

                    if (!IsOverPet(wx, wy))
                    {
                        handled = true;
                        return new IntPtr(-1);   // HTTRANSPARENT：交给下面的窗口
                    }
                }
            }
            else if (msg == WM_MOUSEACTIVATE)
            {
                // 点我别激活我：否则第一下点击会被"激活"吃掉，看起来反应慢半拍，还会抢走你的焦点
                handled = true;
                return new IntPtr(MA_NOACTIVATE);
            }
            else if (msg == 0x0200)
            {
                _wmMove++;
                StopWalkNow();          // 鼠标一进来就停，不等 WPF 的 MouseEnter

                if (_rawDown)
                {
                    double wx, wy;
                    ToWindowDip(lParam, out wx, out wy);

                    // 光标的屏幕位置 = 当前窗口位置 + 客户区坐标。
                    // 必须用屏幕坐标做增量：窗口一移动，同一光标的客户区坐标就变了，
                    // 拿客户区坐标相减会算出"前进又后退"，表现出来就是拖拽时抽搐。
                    double csx = this.Left + wx;
                    double csy = this.Top + wy;

                    if (!_rawDragging && (Math.Abs(csx - _rawX) > 12 || Math.Abs(csy - _rawY) > 12))
                    {
                        _rawDragging = true;
                        _movedByUser = true;   // 拖过之后别再自动摆回右下角
                        LogPress("判定为拖动，长按取消");
                        _state = PetState.Dragging;
                        _vy = 0;
                        _squash = 0;
                    }
                    if (_rawDragging)
                    {
                        this.Left += csx - _rawX;
                        this.Top += csy - _rawY;
                        _top = this.Top;
                        _rawX = csx;      // 光标没动，是窗口动了
                        _rawY = csy;
                    }
                    handled = true;
                }
            }
            else if (msg == 0x0201)
            {
                _wmDown++;
                StopWalkNow();

                double wx, wy;
                ToWindowDip(lParam, out wx, out wy);
                if (!InElement(_bar, wx, wy) && !InElement(_picker, wx, wy) && IsOverPet(wx, wy))
                {
                    _rawDown = true;
                    _rawDragging = false;
                    _pressT = _t;
                    _longPressed = false;
                    LogPress("按下 x=" + wx.ToString("0") + " y=" + wy.ToString("0") + " outfitCount=" + Skins.OutfitCount(_skinIndex) + " skin=" + _skinIndex);
                    // 记屏幕坐标：窗口移动后客户区坐标会变，只有屏幕坐标是稳定的
                    _rawX = this.Left + wx;
                    _rawY = this.Top + wy;
                    _clicks++;
                    _lastInteract = _t;
                    try { SetCapture(hwnd); } catch { }
                    handled = true;
                }
            }
            else if (msg == 0x0202)
            {
                if (_rawDown)
                {
                    _rawDown = false;
                    try { ReleaseCapture(); } catch { }

                    if (_longPressed)
                    {
                        _longPressed = false;
                        handled = true;
                        return IntPtr.Zero;      // 长按已经换过装束，别再当点击
                    }

                    if (_rawDragging)
                    {
                        _rawDragging = false;
                        _state = PetState.Falling;
                        _vy = 80;
                    }
                    else
                    {
                        _ups++;
                        _lastInteract = _t;
                        if (_rig.MorphOnClick)
                        {
                            OnMorphClick();    // 这套是形态集，点一下变形 + 说话
                        }
                        else
                        {
                            HoldReaction(1.0);
                            if (_rig.Poses != null && _rig.Poses.Faces.Count > 0) ShowBubble();
                            else Say(ClickLines[_rng.Next(ClickLines.Length)]);
                            Hop();
                        }
                    }
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        /// <summary>换下一个形态（DeepSeek 鲸专用）。允许连点：换过图就能立刻再换一次。</summary>
        void StartMorph()
        {
            if (_rig == null || _rig.Poses == null) return;
            if (_rig.Poses.MorphForms == null || _rig.Poses.MorphForms.Length == 0) return;

            // 还在蓄力阶段（图还没换）就排队，等这一下换完立刻接下一次
            if (_morphT >= 0 && !_morphSwapped)
            {
                _morphQueued = true;
                return;
            }

            // 已经换过图了，直接开下一次，不等余震走完
            _morphT = 0;
            _morphSwapped = false;
            _morphIndex = (_morphIndex + 1) % _rig.Poses.MorphForms.Length;
            _morphTarget = _rig.Poses.MorphForms[_morphIndex];
        }

        /// <summary>换到指定姿势（待机变睡衣、睡醒回正常形态用）。</summary>
        void StartMorphTo(string poseName)
        {
            if (_rig == null || _rig.Poses == null || string.IsNullOrEmpty(poseName)) return;
            if (_rig.Poses.Current == poseName) return;
            _morphT = 0;
            _morphSwapped = false;
            _morphTarget = poseName;
        }

        void LogPress(string msg)
        {
            if (!_showDebug) return;      // 平时不写盘，排查时加 --debug
            try
            {
                string p = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "press.log");
                System.IO.File.AppendAllText(p, DateTime.Now.ToString("HH:mm:ss.fff") + "  " + msg + "\r\n");
            }
            catch { }
        }

        /// <summary>按住够久就换装一次（只在没拖动时算）。</summary>
        void StepLongPress()
        {
            if (!_rawDown || _rawDragging || _longPressed) return;
            if (Skins.OutfitCount(_skinIndex) < 2) return;
            if (_t - _pressT < LONG_PRESS) return;

            _longPressed = true;
            LogPress("长按触发，换装");
            SwapOutfit();
        }

        /// <summary>长按 0.65 秒：站姿在「等身 / 冬装」之间换装。</summary>
        void SwapOutfit()
        {
            if (Skins.OutfitCount(_skinIndex) < 2) return;

            _outfit = (_outfit + 1) % Skins.OutfitCount(_skinIndex);
            LogPress("换到 outfit=" + _outfit);
            SaveSettings();
            MountSkin(_skinIndex);

            // 换完弹一下，手感上像"抖了抖身上的衣服"
            _morphT = 0;
            _morphSwapped = true;
        }

        /// <summary>按住时的蓄力反馈：越接近 0.65 秒压得越低。</summary>
        void StepHoldFeedback()
        {
            if (!_rawDown || _rawDragging || _rig == null || _rig.Squash == null) return;

            double hold = _t - _pressT;
            if (hold <= 0.05 || hold > LONG_PRESS) return;

            double k = hold / LONG_PRESS;
            _rig.Squash.ScaleY *= 1.0 - 0.10 * k;
            _rig.Squash.ScaleX *= 1.0 + 0.06 * k;
        }

        /// <summary>点一下：睡着就先醒，否则换下一个形态并说一句。</summary>
        void OnMorphClick()
        {
            if (_rig == null || _rig.Poses == null) return;

            bool sleeping = !string.IsNullOrEmpty(_rig.SleepPose) && _rig.Poses.Current == _rig.SleepPose;
            if (sleeping)
            {
                StartMorphTo(_rig.Poses.MorphForms[0]);
                SayOne(_rig.WakeLines);
                return;
            }

            StartMorph();
            SayOne(_rig.MorphLines);
        }

        /// <summary>从角色自己的台词表里挑一句；没有就退回通用台词。</summary>
        void SayOne(string[] lines)
        {
            if (lines != null && lines.Length > 0) Say(lines[_rng.Next(lines.Length)]);
            else Say(ClickLines[_rng.Next(ClickLines.Length)]);
        }

        /// <summary>立刻停下走路（鼠标进来时用）。</summary>
        void StopWalkNow()
        {
            if (!_walking || _rig == null || _rig.Poses == null) return;
            _walking = false;
            _rig.Poses.Flip.ScaleX = 1;
            _poseHoldUntil = 0;
            _nextWalkAt = _t + 10 + _rng.NextDouble() * 12;
        }

        /// <summary>窗口坐标（DIP）这一点是否落在角色身上。要先把窗口坐标换算回舞台坐标。</summary>
        bool IsOverPet(double wx, double wy)
        {
            if (_rig == null) return true;

            // 走路时整块都可点。否则鼠标进不来 → 既点不中、也触发不了"靠近就停"。
            if (_walking) return true;

            // 控制条显示时，它自己的区域也算可点
            if (InElement(_bar, wx, wy)) return true;
            if (InElement(_picker, wx, wy)) return true;

            // 舞台是底边居中、按 _sizeScale 缩放的，反算回去
            double stageW = _rig.StageW;
            double stageH = _rig.StageH;
            double offX = (this.Width - stageW * _sizeScale) / 2;
            double offY = this.Height - stageH * _sizeScale;

            double x = (wx - offX) / _sizeScale;
            double y = (wy - offY) / _sizeScale;

            // 整体翻转过的话，命中区域也要镜像
            if (_rig.Poses != null && _rig.Poses.Flip != null && _rig.Poses.Flip.ScaleX < 0)
                x = _rig.StageW - x;

            if (_rig.Poses != null)
            {
                Rect r = _rig.Poses.HitRect;
                if (!r.IsEmpty) return r.Contains(x, y) || InBubble(x, y);
                return true;   // 还没量出内容框，宁可全拦
            }

            Rect o = _rig.Outline;
            if (!o.IsEmpty) return o.Contains(x, y) || InBubble(x, y);
            return true;
        }

        /// <summary>气泡显示时，气泡本身也要能拦住点击（不然会穿到下面的窗口）。</summary>
        bool InBubble(double x, double y)
        {
            if (_bubbleT < 0) return false;
            double bw = _bubble.Width;
            double bh = _bubble.Height;
            if (bw <= 0) return false;
            double bx = Canvas.GetLeft(_bubble);
            double by = Canvas.GetTop(_bubble);
            return x >= bx && x <= bx + bw && y >= by && y <= by + bh;
        }

        // ---------------- 皮肤挂载 ----------------
        void MountSkin(int index)
        {
            _stage.Children.Clear();
            _rig = Skins.Build(index, _outfit);
            _stage.Children.Add(_rig.Root);

            // 每个皮肤需要的窗口大小可能不同（位图皮肤更高），挂载时一并调整
            _scene.Width = _rig.StageW;
            _scene.Height = _rig.StageH;
            _stage.Width = _rig.StageW;
            _stage.Height = _rig.StageH;

            if (_overlay != null)
            {
                Canvas.SetTop(_overlay, 0);
                Canvas.SetLeft(_overlay, 0);
            }
            if (_bubbleLayer != null)
            {
                _bubbleLayer.Width = _rig.StageW;
                _bubbleLayer.Height = _rig.StageH;
                _bubble.Visibility = Visibility.Collapsed;
                _bubbleT = -1;
            }

            ApplySize();   // 窗口尺寸、缩放、贴地都在这里面统一算

            _poseHoldUntil = 0;
            _pose(_rig.Poses != null ? _rig.Poses.Idle : "stand");
        }

        // ---------------- 大小调节 ----------------

        /// <summary>
        /// 清晰度上限：超过这个倍率，素材就要被放大插值，会糊。
        /// 推导：显示出来的物理像素 = 内容像素 × 基准缩放 × 倍率 × DPI，
        /// 要求它不超过原始内容像素 → 倍率 ≤ 1 / (基准缩放 × DPI)。
        /// </summary>
        double MaxSizeScale()
        {
            double baseScale = (_rig.Poses != null) ? _rig.Poses.BaseScale : 0.42;
            if (_rig.SizeCapBase > 0) baseScale = _rig.SizeCapBase;   // 逐形态缩放的形象
            double dpi = Scale();
            if (dpi <= 0) dpi = 1.0;
            double max = 1.0 / (baseScale * dpi);
            max *= 0.98;              // 留 2% 余量，别卡在临界点
            if (max > 3.0) max = 3.0;
            return max;
        }

        const double MinSizeScale = 0.6;

        void ApplySize()
        {
            if (_rig == null) return;

            // DPI 还没拿到时上限是错的（会算大一倍），这时候不要钳制，
            // 否则窗口会先被撑大、再被往左挤，最后回不到位。
            if (_ready)
            {
                double max = MaxSizeScale();
                if (max < MinSizeScale + 0.05) max = MinSizeScale + 0.05;
                if (_sizeScale > max) _sizeScale = max;
            }
            if (_sizeScale < MinSizeScale) _sizeScale = MinSizeScale;

            _sceneScale.ScaleX = _sizeScale;
            _sceneScale.ScaleY = _sizeScale;

            this.Width = _rig.StageW * _sizeScale;
            this.Height = _rig.StageH * _sizeScale;
            _groundTop = _work.Bottom - this.Height;

            if (_ready && !_movedByUser)
            {
                // 默认贴在右下角，缩放后仍然贴右下角
                this.Left = _work.Right - this.Width - 40;
            }

            // 放大后别顶出屏幕：左右夹回工作区
            if (this.Left + this.Width > _work.Right - 4)
                this.Left = _work.Right - this.Width - 4;
            if (this.Left < _work.Left + 4)
                this.Left = _work.Left + 4;

            if (_state != PetState.Dragging)
            {
                _top = _groundTop;
                this.Top = _top;
            }
        }

        void StepSize(double delta)
        {
            if (_locked) return;      // 锁定模式下不调
            _sizeScale += delta;
            ApplySize();
            _squash = Math.Max(_squash, 0.25);
            SaveSettings();
        }

        // ---------------- 设置存取 ----------------

        static string SettingsPath()
        {
            return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
        }

        void LoadSettings()
        {
            try
            {
                string p = SettingsPath();
                if (!System.IO.File.Exists(p)) return;
                foreach (string line in System.IO.File.ReadAllLines(p))
                {
                    string[] kv = line.Split('=');
                    if (kv.Length != 2) continue;
                    string k = kv[0].Trim();
                    string v = kv[1].Trim();
                    if (k == "size")
                    {
                        double d;
                        if (double.TryParse(v, out d) && d > 0) _sizeScale = d;
                    }
                    else if (k == "lock")
                    {
                        _locked = (v == "1");
                    }
                    else if (k == "walk")
                    {
                        _walkEnabled = (v != "0");
                    }
                    else if (k == "skin")
                    {
                        int n;
                        if (!_skinForced && int.TryParse(v, out n)) _skinIndex = n % Skins.Count;
                    }
                    else if (k == "outfit")
                    {
                        int o;
                        if (int.TryParse(v, out o)) _outfit = o;
                    }
                }
            }
            catch { }
        }

        void SaveSettings()
        {
            try
            {
                string[] lines = new string[]
                {
                    "size=" + _sizeScale.ToString("0.###"),
                    "lock=" + (_locked ? "1" : "0"),
                    "skin=" + _skinIndex,
                    "outfit=" + _outfit,
                    "walk=" + (_walkEnabled ? "1" : "0")
                };
                System.IO.File.WriteAllLines(SettingsPath(), lines);
            }
            catch { }
        }

        public bool IsLocked { get { return _locked; } }

        void CycleSkin()
        {
            _skinIndex = (_skinIndex + 1) % Skins.Count;
            MountSkin(_skinIndex);
            _squash = 0.5;   // 换装时抖一下，让变化看得见
            SaveSettings();
        }

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            if (_locked)
            {
                e.Handled = true;
                return;
            }
            StepSize(e.Delta > 0 ? 0.05 : -0.05);
            e.Handled = true;
        }

        // ---------------- 底部控制条 ----------------

        /// <summary>
        /// 贴在脚下的一条细栏，平时不显形，鼠标靠近才浮出来。
        /// 换掉系统托盘：托盘在沙箱 / Win11 策略下不可靠，这条栏一定看得见。
        /// </summary>
        Border BuildControlBar()
        {
            Border bar = new Border();
            bar.Height = 20;
            bar.CornerRadius = new CornerRadius(10);
            bar.Background = new SolidColorBrush(Color.FromArgb(0xC0, 24, 26, 34));
            bar.HorizontalAlignment = HorizontalAlignment.Center;
            bar.VerticalAlignment = VerticalAlignment.Bottom;
            bar.Margin = new Thickness(0, 0, 0, 3);
            bar.Opacity = 0;
            bar.Visibility = Visibility.Collapsed;

            StackPanel sp = new StackPanel();
            sp.Orientation = Orientation.Horizontal;
            sp.HorizontalAlignment = HorizontalAlignment.Center;
            sp.VerticalAlignment = VerticalAlignment.Center;

            sp.Children.Add(BarButton("形象", delegate { TogglePicker(); }));
            sp.Children.Add(BarButton("锁定", delegate { _locked = !_locked; SaveSettings(); }));
            sp.Children.Add(BarButton("退出", delegate { Application.Current.Shutdown(); }));

            bar.Child = sp;
            return bar;
        }


        FrameworkElement BarButton(string text, Action act)
        {
            TextBlock b = new TextBlock();
            b.Text = text;
            b.FontSize = 10;
            b.FontFamily = new FontFamily("Microsoft YaHei UI");
            b.Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xEC, 0xF4));
            b.Margin = new Thickness(7, 0, 7, 0);
            b.VerticalAlignment = VerticalAlignment.Center;
            b.Cursor = Cursors.Hand;
            // 按下就吞掉：不然窗口会当成"被点了一下"（跳起来）并捕获鼠标
            b.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
            b.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                act();
                _hoverAmt = 0;
                if (_bar != null) _bar.Visibility = Visibility.Collapsed;
            };
            return b;
        }

        void UpdateBar()
        {
            if (_bar == null) return;
            if (_forceBar)
            {
                _bar.Visibility = Visibility.Visible;
                _bar.Opacity = 1;
                return;
            }
            if (_hoverAmt < 0.02)
            {
                _bar.Visibility = Visibility.Collapsed;
                _bar.Opacity = 0;
                return;
            }
            _bar.Visibility = Visibility.Visible;
            _bar.Opacity = 0.15 + 0.85 * _hoverAmt;
        }

        // ---------------- 文字气泡 ----------------

        /// <summary>头顶冒一句话，2.4 秒后淡出。台词都很短，因为窗口只有 180 DIP 宽。</summary>
        void BuildSayLayer(Canvas scene, double w, double h)
        {
            _sayLayer = new Canvas();
            _sayLayer.Width = w;
            _sayLayer.Height = h;
            _sayLayer.IsHitTestVisible = false;

            _sayBox = new Border();
            _sayBox.CornerRadius = new CornerRadius(9);
            _sayBox.Background = new SolidColorBrush(Color.FromArgb(0xF0, 0xF7, 0xF9, 0xFF));
            _sayBox.BorderBrush = new SolidColorBrush(Color.FromArgb(0x60, 0x3A, 0x4A, 0x6A));
            _sayBox.BorderThickness = new Thickness(1);
            _sayBox.Padding = new Thickness(8, 4, 8, 4);
            _sayBox.Visibility = Visibility.Collapsed;
            _sayBox.RenderTransformOrigin = new Point(0.5, 1.0);
            _sayScale = new ScaleTransform(1, 1);
            _sayBox.RenderTransform = _sayScale;

            _sayText = new TextBlock();
            _sayText.FontSize = 11;
            _sayText.FontFamily = new FontFamily("Microsoft YaHei UI");
            _sayText.Foreground = new SolidColorBrush(Color.FromRgb(0x24, 0x2C, 0x3C));
            _sayText.TextWrapping = TextWrapping.Wrap;
            _sayText.MaxWidth = 150;
            _sayBox.Child = _sayText;

            _sayLayer.Children.Add(_sayBox);
            scene.Children.Add(_sayLayer);
        }

        void Say(string line)
        {
            if (_sayBox == null || string.IsNullOrEmpty(line)) return;

            _sayText.Text = line;
            _sayText.Measure(new Size(150, 400));
            Size d = _sayText.DesiredSize;

            double w = Math.Min(168, d.Width + 18);
            double h = d.Height + 10;
            _sayBox.Width = w;
            _sayBox.Height = h;
            _sayScale.CenterX = w / 2;
            _sayScale.CenterY = h;

            double cx = _rig != null ? _rig.StageW / 2 : 90;
            Canvas.SetLeft(_sayBox, cx - w / 2);

            // 气泡底边贴在头顶上方；太高就往下压
            double anchor = (_rig != null && _rig.Poses != null) ? _rig.Poses.TextAnchorY : 34;
            double top = anchor - h;
            if (top < 2) top = 2;
            Canvas.SetTop(_sayBox, top);

            _sayBox.Visibility = Visibility.Visible;
            _sayBox.Opacity = 0;
            _sayT = 0;
        }

        void StepSay(double dt)
        {
            if (_sayT < 0 || _sayBox == null) return;
            _sayT += dt;

            const double dur = 2.4;
            if (_sayT >= dur)
            {
                _sayBox.Visibility = Visibility.Collapsed;
                _sayT = -1;
                return;
            }

            // 前 0.15 秒淡入并轻微弹出，最后 0.35 秒淡出
            double o = 1.0;
            if (_sayT < 0.15) o = _sayT / 0.15;
            else if (_sayT > dur - 0.35) o = (dur - _sayT) / 0.35;
            _sayBox.Opacity = Math.Max(0, Math.Min(1, o));

            double s = _sayT < 0.15 ? 0.82 + 1.2 * _sayT : 1.0;
            _sayScale.ScaleX = s;
            _sayScale.ScaleY = s;
        }

        // 没有表情素材的形象，被点时说的话
        static readonly string[] ClickLines = new string[]
        {
            "嘿！", "别戳我", "在的在的", "摸头？！", "痒", "干嘛呀"
        };

        static readonly string[] IdleLines = new string[]
        {
            "发呆中…", "我在呢", "要不要歇会儿", "今天也加油",
            "有点无聊", "偷偷看你", "摸鱼时间", "喝口水吧"
        };

        // ---------------- 形象选择面板 ----------------

        Border _picker;

        void BuildPicker(Grid root)
        {
            _picker = new Border();
            _picker.Width = 156;
            _picker.CornerRadius = new CornerRadius(10);
            _picker.Background = new SolidColorBrush(Color.FromArgb(0xF2, 0x16, 0x18, 0x20));
            _picker.BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0x8A, 0x9A, 0xBE));
            _picker.BorderThickness = new Thickness(1);
            _picker.HorizontalAlignment = HorizontalAlignment.Center;
            _picker.VerticalAlignment = VerticalAlignment.Bottom;
            _picker.Margin = new Thickness(0, 0, 0, 30);
            _picker.Visibility = Visibility.Collapsed;

            StackPanel sp = new StackPanel();
            sp.Margin = new Thickness(4);

            for (int i = 0; i < Skins.Count; i++)
            {
                int idx = i;
                Border row = new Border();
                row.CornerRadius = new CornerRadius(6);
                row.Margin = new Thickness(0, 1, 0, 1);
                row.Background = Brushes.Transparent;
                row.Tag = idx;
                row.Cursor = Cursors.Hand;

                TextBlock lb = new TextBlock();
                lb.Text = Skins.LabelOf(i, _outfit);
                lb.FontSize = 11;
                lb.FontFamily = new FontFamily("Microsoft YaHei UI");
                lb.Foreground = new SolidColorBrush(Color.FromRgb(0xE8, 0xEC, 0xF4));
                lb.Padding = new Thickness(8, 5, 8, 5);
                row.Child = lb;

                row.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; };
                row.MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    Border b = s as Border;
                    if (b != null && b.Tag is int)
                    {
                        _skinIndex = (int)b.Tag;
                        MountSkin(_skinIndex);
                        SaveSettings();
                        _squash = 0.5;
                    }
                    HidePicker();
                };

                sp.Children.Add(row);
            }

            _picker.Child = sp;
            root.Children.Add(_picker);
        }

        void ShowPicker()
        {
            if (_picker == null) return;
            _picker.Visibility = Visibility.Visible;

            StackPanel sp = _picker.Child as StackPanel;
            if (sp == null) return;
            for (int i = 0; i < sp.Children.Count; i++)
            {
                Border row = sp.Children[i] as Border;
                if (row == null || !(row.Tag is int)) continue;

                // 换装后名字要跟着变（"阿鲸 · 站姿（冬装）"）
                TextBlock lb = row.Child as TextBlock;
                if (lb != null) lb.Text = Skins.LabelOf((int)row.Tag, _outfit);

                bool on = ((int)row.Tag) == (_skinIndex % Skins.Count);
                row.Background = on
                    ? new SolidColorBrush(Color.FromArgb(0x55, 0x7A, 0x9C, 0xE0))
                    : Brushes.Transparent;
            }
        }

        void HidePicker()
        {
            if (_picker != null) _picker.Visibility = Visibility.Collapsed;
        }

        void TogglePicker()
        {
            if (_picker == null) return;
            if (_picker.Visibility == Visibility.Visible) HidePicker();
            else ShowPicker();
        }

        /// <summary>某个控件在不在鼠标下面，用来决定要不要拦住点击（控制条、选择面板）。</summary>
        bool InElement(FrameworkElement el, double wx, double wy)
        {
            if (el == null || el.Visibility != Visibility.Visible) return false;
            try
            {
                Point o = el.TranslatePoint(new Point(0, 0), this);
                return wx >= o.X && wx <= o.X + el.ActualWidth
                    && wy >= o.Y && wy <= o.Y + el.ActualHeight;
            }
            catch { return false; }
        }

        // ---------------- 调试面板 ----------------

        Canvas BuildDebugLayer()
        {
             Canvas layer = new Canvas();
            layer.Width = 192;
            layer.Height = 136;
            layer.Background = new SolidColorBrush(Color.FromArgb(0xAA, 0x10, 0x12, 0x18));
            layer.Visibility = _showDebug ? Visibility.Visible : Visibility.Collapsed;

            _debug = new TextBlock();
            _debug.Foreground = new SolidColorBrush(Color.FromRgb(0x9C, 0xD8, 0x7A));
            _debug.FontFamily = new FontFamily("Consolas");
            _debug.FontSize = 11;
            _debug.Margin = new Thickness(6);
            layer.Children.Add(_debug);
            return layer;
        }

        // ---------------- 每帧 ----------------

        void OnFrame(object sender, EventArgs e)
        {
            double now = _clock.Elapsed.TotalSeconds;
            double dt = now - _lastT;
            _lastT = now;
            if (dt <= 0) dt = 0.0001;
            if (dt > 0.1) dt = 0.1;      // 卡顿时别让物理跳太远
            _t = now;
            // dt 极小时 1/dt 会飙到几百，把平滑值带飞（启动瞬间 FPS 显示 100+ 就是这个）
            if (dt > 0.004) _fps = _fps * 0.92 + (1.0 / dt) * 0.08;

            StepPhysics(dt);
            StepWalk(dt);
            StepAnimation(dt);
            UpdateBar();
            StepSay(dt);
            StepBubble(dt);
            UpdateDebug();

            // 自检：模拟"被点一下"和"从高处落下"，不需要真实鼠标输入
            if (_selfTest)
            {
                if (!_didHop && _t > 2.0)
                {
                    _didHop = true;
                    ShowBubble();
                    Hop();
                    // 闭眼保持 3 秒，方便截图核对眼睛叠层有没有对齐
                    if (_rig.Poses != null && _rig.Poses.HasEyes) _rig.Poses.SetEyesClosed(true);
                }
                if (!_didDrop && _t > 5.0)
                {
                    _didDrop = true;
                    _top -= 300;
                    this.Top = _top;
                    _state = PetState.Falling;
                    _vy = 0;
                }
            }
        }

        /// <summary>沿任务栏来回走：隔一阵挑个新位置，走过去就停，往左走时整体翻转。</summary>
        void StepWalk(double dt)
        {            if (!_walkEnabled) { _walking = false; return; }
            if (_rig == null || _rig.Poses == null) return;
            if (_rig.Poses.WalkFrames == null || _rig.Poses.WalkFrames.Length == 0) return;

            if (_forcedPose != null) { _walking = false; return; }
            if (_state != PetState.Idle || _locked || _dragging)
            {
                _walking = false;
                return;
            }

            // 鼠标一靠近就停下，不然她一直在动、根本点不中
            if (_walking && _hover)
            {
                _walking = false;
                _rig.Poses.Flip.ScaleX = 1;
                _nextWalkAt = _t + 8 + _rng.NextDouble() * 10;
                _poseHoldUntil = 0;
                return;
            }

            if (!_walking)
            {
                if (_t < _nextWalkAt) return;
                if (_t - _lastInteract < 10) { _nextWalkAt = _t + 4; return; }

                double lo = _work.Left + 20;
                double hi = _work.Right - this.Width - 20;
                if (hi <= lo + 40) { _nextWalkAt = _t + 20; return; }

                _walkTargetX = lo + _rng.NextDouble() * (hi - lo);
                if (Math.Abs(_walkTargetX - this.Left) < 60) { _nextWalkAt = _t + 8; return; }

                _walking = true;
                if (_rng.NextDouble() < 0.5) Say("出去溜达");
                _walkFrameIdx = 0;
                _walkFrameT = 0;
                // 往左走就水平翻转，否则看着像在倒滑
                // 走路帧本身朝左：往左走不翻转，往右走才镜像
                _rig.Poses.Flip.ScaleX = (_walkTargetX > this.Left) ? -1 : 1;
                return;
            }

            double dx = _walkTargetX - this.Left;
            if (Math.Abs(dx) < 3)
            {
                _walking = false;
                _rig.Poses.Flip.ScaleX = 1;
                _nextWalkAt = _t + 16 + _rng.NextDouble() * 24;
                _poseHoldUntil = 0;
                return;
            }

            const double speed = 46;      // DIP / 秒
            this.Left += Math.Sign(dx) * Math.Min(Math.Abs(dx), speed * dt);

            _walkFrameT += dt;
            double per = 1.0 / _rig.Poses.WalkFps;
            if (_walkFrameT >= per)
            {
                _walkFrameT -= per;
                _walkFrameIdx = (_walkFrameIdx + 1) % _rig.Poses.WalkFrames.Length;
            }

            // 诊断日志：只在 --debug 时写，平时不落盘
            if (_showDebug && (int)_t != _lastWalkLogAt)
            {
                _lastWalkLogAt = (int)_t;
                LogWalk();
            }
        }

        int _lastWalkLogAt = -1;

        void LogWalk()
        {
            try
            {
                string p = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "walk.log");
                double ix = 0, iy = 0, iw = 0, ih = 0;
                if (_rig != null && _rig.Poses != null && _rig.Poses.Target != null)
                {
                    ix = Canvas.GetLeft(_rig.Poses.Target);
                    iy = Canvas.GetTop(_rig.Poses.Target);
                    iw = _rig.Poses.Target.Width;
                    ih = _rig.Poses.Target.Height;
                }
                string line = string.Format(
                    "[pid {13}] {0:HH:mm:ss} t={1:0.0} Left={2:0.0} Top={3:0.0} 窗口={4:0}x{5:0} 姿势={6} 翻转={7:0} 图=({8:0},{9:0}) {10:0}x{11:0} 缩放={12:0.000}",
                    DateTime.Now, _t, this.Left, this.Top, this.ActualWidth, this.ActualHeight,
                    _rig.Poses.Current, _rig.Poses.Flip != null ? _rig.Poses.Flip.ScaleX : 1,
                    ix, iy, iw, ih, _rig.Poses.CurrentScale, System.Diagnostics.Process.GetCurrentProcess().Id);
                System.IO.File.AppendAllText(p, line + "\r\n");
            }
            catch { }
        }

        void StepPhysics(double dt)
        {
            if (_state == PetState.Dragging) return;

            if (_state == PetState.Falling)
            {
                _vy += Gravity * dt;
                _top += _vy * dt;
                if (_top >= _groundTop)
                {
                    Land();
                }
                this.Top = _top;
            }
            else
            {
                // 待机时贴着地面（工作区分辨率变了也能跟上）
                if (Math.Abs(_top - _groundTop) > 0.5)
                {
                    _top = _groundTop;
                    this.Top = _top;
                }
            }
        }

        void Land()
        {
            _top = _groundTop;
            this.Top = _top;
            double impact = Math.Abs(_vy);
            _squash = Math.Min(1.0, impact / 900.0);
            if (impact > 300)
            {
                _vy = -_vy * 0.22;     // 轻轻弹一下
            }
            else
            {
                _vy = 0;
                _state = PetState.Idle;
                HoldIdle(0.9);         // 落地先坐一下再站起来
            }
        }

        void StepAnimation(double dt)
        {
            // 挤压量自然衰减
            _squash -= _squash * dt * 11.0;
            if (_squash < 0.001) _squash = 0;

            // 悬停平滑
            double target = _hover ? 1.0 : 0.0;
            _hoverAmt += (target - _hoverAmt) * Math.Min(1.0, dt * 10.0);

            // 呼吸（2.8 秒一次）
            double breathe = 1.0 + 0.016 * Math.Sin(_t * 2 * Math.PI / 2.8);

            double shrink = 1.0 - 0.035 * _hoverAmt;
            double sy = (1.0 - 0.26 * _squash) * breathe * shrink;
            double sx = (1.0 + 0.22 * _squash) * (1.0 + 0.008 * Math.Sin(_t * 2 * Math.PI / 2.8 + 1.1)) * shrink;

            _rig.Squash.ScaleX = sx;
            _rig.Squash.ScaleY = sy;

            // 眼神跟随鼠标：越靠近越明显，只移动几个像素就够
            Point m = Mouse.GetPosition(this);
            double nx = Clamp((m.X - _rig.StageW / 2) / 260.0, -1, 1);
            double ny = Clamp((m.Y - _rig.StageH / 2) / 260.0, -1, 1);
            _lookX += (nx - _lookX) * Math.Min(1.0, dt * 8.0);
            _lookY += (ny - _lookY) * Math.Min(1.0, dt * 8.0);

            // 几何皮肤才有眼睛可转、可眨；位图皮肤这几项是 null，必须挡一下
            bool hasEyes = _rig.Look != null && _rig.BlinkL != null && _rig.BlinkR != null;

            if (hasEyes)
            {
                _rig.Look.X = _lookX * 4.5;
                _rig.Look.Y = _lookY * 3.0;
            }

            // 歪头：只有鼠标凑近时才歪，像在看你
            _rig.Tilt.Angle = _lookX * 5.0 * _hoverAmt;

            // 眨眼
            double open = 1.0;
            if (!_blinking && _t > _nextBlink)
            {
                _blinking = true;
                _blinkStart = _t;
            }
            if (_blinking)
            {
                double p = (_t - _blinkStart) / BlinkDur;
                if (p >= 1.0)
                {
                    _blinking = false;
                    _nextBlink = _t + 2.2 + _rng.NextDouble() * 4.5;
                    open = 1.0;
                }
                else
                {
                    open = Math.Abs(1.0 - 2.0 * p);
                }
            }
            if (open < 0.06) open = 0.06;
            if (hasEyes)
            {
                _rig.BlinkL.ScaleY = open;
                _rig.BlinkR.ScaleY = open;
            }

            StepLongPress();
            StepMorph(dt);
            StepHoldFeedback();

            StepEyeBlink();

            StepPose();
        }

        /// <summary>位图皮肤：靠"闭眼叠层"实现眨眼。没有眼睛层的皮肤直接跳过。</summary>
        void StepEyeBlink()
        {
            if (_rig.Poses == null || !_rig.Poses.HasEyes) return;
            if (!_rig.Poses.EyesVisibleNow()) return;   // 背面没有脸，不眨

            if (_forceClosedEyes)
            {
                _rig.Poses.SetEyesClosed(true);
                return;
            }

            if (!_eyeBlinking && _t > _nextEyeBlink)
            {
                _eyeBlinking = true;
                _eyeBlinkStart = _t;
                _rig.Poses.SetEyesClosed(true);
            }
            else if (_eyeBlinking && _t - _eyeBlinkStart >= 0.13)
            {
                _eyeBlinking = false;
                _nextEyeBlink = _t + 2.4 + _rng.NextDouble() * 4.0;
                _rig.Poses.SetEyesClosed(false);
            }
        }

        /// <summary>
        /// 形态切换动画：先压扁蓄力 → 换图 → 弹性回弹 + 轻微摆动。
        /// 全程 0.58 秒，靠指数衰减的正弦做"Q 弹"。
        /// </summary>
        void StepMorph(double dt)
        {
            if (_morphT < 0 || _rig == null) return;

            _morphT += dt;
            const double SWAP = 0.075;     // 在这一刻换图（蓄力最深时）
            double t = _morphT;

            if (!_morphSwapped && t >= SWAP)
            {
                _morphSwapped = true;
                _pose(_morphTarget);

                // 换图的同时轻轻跳一下，落地会有一次压扁，Q 弹感主要来自这里
                if (_state == PetState.Idle)
                {
                    _state = PetState.Falling;
                    _vy = -340;
                }

                // 连点时：这一下刚换完，立刻接下一次
                if (_morphQueued)
                {
                    _morphQueued = false;
                    _morphIndex = (_morphIndex + 1) % _rig.Poses.MorphForms.Length;
                    _morphTarget = _rig.Poses.MorphForms[_morphIndex];
                    _morphT = 0;
                    _morphSwapped = false;
                    return;
                }
            }

            double sx = 1.0, sy = 1.0, ang = 0.0;

            if (t < SWAP)
            {
                double k = t / SWAP;
                sx = 1.0 + 0.22 * k;       // 蹲下去：变宽变矮
                sy = 1.0 - 0.26 * k;
            }
            else
            {
                double u = t - SWAP;
                double env = Math.Exp(-u * 6.0);
                double osc = Math.Cos(u * 18.0);
                sx = 1.0 + 0.26 * env * osc;   // 过冲更狠，回弹更久
                sy = 1.0 - 0.30 * env * osc;
                ang = 6.5 * env * Math.Sin(u * 22.0);

                if (u > 0.62)
                {
                    _morphT = -1;
                    sx = 1.0; sy = 1.0; ang = 0.0;
                }
            }

            _rig.Squash.ScaleX *= sx;
            _rig.Squash.ScaleY *= sy;
            _rig.Tilt.Angle += ang;
        }

        // ---------------- 姿势状态机（只对位图皮肤有效） ----------------

        /// <summary>切换姿势；几何皮肤没有姿势集，直接忽略。</summary>
        void _pose(string name)
        {
            if (_rig.Poses == null) return;
            _rig.Poses.Show(name);
        }

        void StepPose()
        {
            if (_rig.Poses == null) return;
            PoseSet ps = _rig.Poses;

            // 闲下来偶尔冒一句话（走路、被拖动时不冒）
            if (_forcedPose == null && !_walking && _state == PetState.Idle && _bubbleT < 0
                && _t > _sayNextAt && _t - _lastInteract > 12)
            {
                Say(IdleLines[_rng.Next(IdleLines.Length)]);
                _sayNextAt = _t + 18 + _rng.NextDouble() * 22;
            }

            // 走路优先：按帧循环，其它姿势逻辑让路
            if (_forcedPose != null) { _pose(_forcedPose); return; }

            // 图标形态的形象：姿势由点击切换，不要让状态机每帧拨回 Idle
            if (_rig != null && _rig.MorphOnClick)
            {
                _walking = false;

                // 待机够久就换上睡衣那套，并说一句
                if (!string.IsNullOrEmpty(_rig.SleepPose) && _morphT < 0
                    && _rig.Poses.Current != _rig.SleepPose
                    && _t - _lastInteract > SLEEP_AFTER)
                {
                    StartMorphTo(_rig.SleepPose);
                    SayOne(_rig.SleepLines);
                }
                return;
            }

            if (_walking && ps.WalkFrames != null && ps.WalkFrames.Length > 0)
            {
                _pose(ps.WalkFrames[_walkFrameIdx]);
                return;
            }

            string want;

            if (_state == PetState.Dragging || _state == PetState.Falling) want = ps.Reaction;
            else if (_t < _poseHoldUntil) want = _heldPose;
            else
            {
                double idle = _t - _lastInteract;
                if (!string.IsNullOrEmpty(ps.Sleepy) && idle > 45) want = ps.Sleepy;
                else if (ps.Fidgets != null && ps.Fidgets.Length > 0
                         && idle > 7 && _t > _nextFidgetAt)
                {
                    // 没人理它，自己找点事做：转个身 / 翻本书
                    want = ps.Fidgets[_rng.Next(ps.Fidgets.Length)];
                    _heldPose = want;
                    double hold = 3.0 + _rng.NextDouble() * 2.5;
                    _poseHoldUntil = _t + hold;
                    // 关键：做完这段要回到正面待一阵，不能一直循环小动作
                    _nextFidgetAt = _t + hold + 9.0 + _rng.NextDouble() * 9.0;
                }
                else want = ps.Idle;
            }

            _pose(want);
        }

        void HoldReaction(double seconds)
        {
            if (_rig.Poses == null) return;
            Hold(_rig.Poses.Reaction, seconds);
        }

        // ---------------- 表情气泡（第三类素材的正当用法） ----------------

        void ShowBubble()
        {
            if (_rig.Poses == null || _rig.Poses.Faces.Count == 0) return;

            List<string> keys = new List<string>(_rig.Poses.Faces.Keys);
            string k = keys[_rng.Next(keys.Count)];
            // 别连续两次冒同一张脸，那样很假
            int guard = 0;
            while (k == _lastFace && keys.Count > 1 && guard++ < 6)
                k = keys[_rng.Next(keys.Count)];
            _lastFace = k;

            System.Windows.Media.Imaging.BitmapSource b = _rig.Poses.Faces[k];
            double s = _rig.Poses.FaceScale;

            _bubble.Source = b;
            _bubble.Width = b.PixelWidth * s;
            _bubble.Height = b.PixelHeight * s;
            _bubbleScale.CenterX = _bubble.Width / 2;
            _bubbleScale.CenterY = _bubble.Height;

            Canvas.SetLeft(_bubble, (_rig.StageW - _bubble.Width) / 2);
            Canvas.SetTop(_bubble, _rig.Poses.BubbleY);

            _bubble.Visibility = Visibility.Visible;
            _bubbleT = 0;
        }

        void StepBubble(double dt)
        {
            if (_bubbleT < 0) return;
            _bubbleT += dt;

            const double dur = 1.5;
            if (_bubbleT >= dur)
            {
                _bubble.Visibility = Visibility.Collapsed;
                _bubbleT = -1;
                return;
            }

            // 弹出：0.18 秒冲到 1.06，再回落；尾巴 0.3 秒淡出
            double p = _bubbleT;
            double s;
            if (p < 0.18) s = 0.6 + (p / 0.18) * 0.46;
            else if (p < 0.32) s = 1.06 - ((p - 0.18) / 0.14) * 0.06;
            else s = 1.0;

            _bubbleScale.ScaleX = s;
            _bubbleScale.ScaleY = s;
            _bubble.Opacity = p > dur - 0.3 ? (dur - p) / 0.3 : 1.0;
        }

        void HoldIdle(double seconds)
        {
            if (_rig.Poses == null) return;
            Hold(_rig.Poses.Idle, seconds);
        }

        void Hold(string pose, double seconds)
        {
            _heldPose = pose;
            _poseHoldUntil = _t + seconds;
        }

        void UpdateDebug()
        {
            if (!_showDebug || _debug == null) return;
            _debug.Text = string.Format(
                "FPS   {0,5:0.0}\n状态  {1}\n形象  {2}\n姿势  {23}\nY     {3:0.0} / {4:0.0}\n速度  {5,6:0.0}\n挤压  {6:0.00}\n点击  {7} / {8}\n窗口  {9:0},{10:0}  {11:0}×{12:0}\n大小  {17:0.00}/{18:0.00}  锁 {19}\n走路  {20}  目标 {21:0}  间隔 {22:0.0}",
                _fps, _state, _rig.DisplayName, _top, _groundTop, _vy, _squash,
                _clicks, _ups, this.Left, this.Top, this.ActualWidth, this.ActualHeight,
                _lastMsg, _wmHitTest, _wmMove, _wmDown,
                _sizeScale, MaxSizeScale(), _locked ? "开" : "关",
                _walking ? "是" : "否", _walkTargetX, _nextWalkAt - _t,
                _rig.Poses != null ? _rig.Poses.Current : "-");
        }

        // ---------------- 输入 ----------------

        double Scale()
        {
            PresentationSource src = PresentationSource.FromVisual(this);
            if (src == null || src.CompositionTarget == null) return 1.0;
            return src.CompositionTarget.TransformToDevice.M11;
        }

        Point ScreenDip()
        {
            Point p = Mouse.GetPosition(this);
            Point s = PointToScreen(p);
            double k = Scale();
            if (k <= 0) k = 1.0;
            return new Point(s.X / k, s.Y / k);
        }

        void OnDown(object sender, MouseButtonEventArgs e)
        {
            _clicks++;
            _lastInteract = _t;
            _mouseDown = true;
            _dragging = false;
            _dragOffset = Mouse.GetPosition(this);
            _downScreen = ScreenDip();
            CaptureMouse();
            e.Handled = true;
        }

        void OnMove(object sender, MouseEventArgs e)
        {
            if (_mouseDown && !_dragging && !_locked)   // 锁定模式下不能拖
            {
                Point c = ScreenDip();
                if (Math.Abs(c.X - _downScreen.X) > 5 || Math.Abs(c.Y - _downScreen.Y) > 5)
                {
                    _dragging = true;
                    _movedByUser = true;
                    _state = PetState.Dragging;
                    _vy = 0;
                    _squash = 0;
                }
            }
            if (_dragging)
            {
                Point c = ScreenDip();
                this.Left = c.X - _dragOffset.X;
                _top = c.Y - _dragOffset.Y;
                this.Top = _top;
            }
        }

        void OnUp(object sender, MouseButtonEventArgs e)
        {
            _ups++;
            _lastInteract = _t;
            ReleaseMouseCapture();
            bool wasDrag = _dragging;
            _mouseDown = false;
            _dragging = false;

            if (wasDrag)
            {
                _state = PetState.Falling;
                _vy = 80;                 // 松手先给一点向下的初速，掉得更自然
            }
            else
            {
                if (_rig.MorphOnClick)
                {
                    OnMorphClick();
                }
                else
                {
                    HoldReaction(1.0);        // 被摸了，高兴一下
                    // 有表情素材的形象出表情气泡；没有的就说话
                    if (_rig.Poses != null && _rig.Poses.Faces.Count > 0)
                        ShowBubble();
                    else
                        Say(ClickLines[_rng.Next(ClickLines.Length)]);
                    Hop();
                }
            }
            e.Handled = true;
        }

        void Hop()
        {
            if (_state == PetState.Falling) return;
            _state = PetState.Falling;
            _vy = -HopSpeed;
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
        }

        void OnRightUp(object sender, MouseButtonEventArgs e)
        {
            ContextMenu menu = new ContextMenu();

            MenuItem miBig = new MenuItem();
            miBig.Header = "放大";
            miBig.IsEnabled = !_locked;
            miBig.Click += delegate { StepSize(0.05); };
            menu.Items.Add(miBig);

            MenuItem miSmall = new MenuItem();
            miSmall.Header = "缩小";
            miSmall.IsEnabled = !_locked;
            miSmall.Click += delegate { StepSize(-0.05); };
            menu.Items.Add(miSmall);

            MenuItem miReset = new MenuItem();
            miReset.Header = "恢复原大小";
            miReset.IsEnabled = !_locked;
            miReset.Click += delegate { _sizeScale = 1.0; ApplySize(); SaveSettings(); };
            menu.Items.Add(miReset);

            menu.Items.Add(new Separator());

            MenuItem miLock = new MenuItem();
            miLock.Header = _locked ? "解除锁定" : "锁定（位置和大小都固定）";
            miLock.IsCheckable = true;
            miLock.IsChecked = _locked;
            miLock.Click += delegate { _locked = !_locked; SaveSettings(); };
            menu.Items.Add(miLock);

            MenuItem mi1 = new MenuItem();
            mi1.Header = "换形象";
            mi1.Click += delegate { CycleSkin(); };
            menu.Items.Add(mi1);

            MenuItem mi2 = new MenuItem();
            mi2.Header = "调试面板";
            mi2.Click += delegate { ToggleDebug(); };
            menu.Items.Add(mi2);

            menu.Items.Add(new Separator());

            MenuItem mi3 = new MenuItem();
            mi3.Header = "退出";
            mi3.Click += delegate { Application.Current.Shutdown(); };
            menu.Items.Add(mi3);

            menu.PlacementTarget = this;
            menu.IsOpen = true;
            e.Handled = true;
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F2) { CycleSkin(); e.Handled = true; }
            else if (e.Key == Key.D) { ToggleDebug(); e.Handled = true; }
            else if (e.Key == Key.Escape) { Application.Current.Shutdown(); }
        }

        void ToggleDebug()
        {
            _showDebug = !_showDebug;
            _overlay.Visibility = _showDebug ? Visibility.Visible : Visibility.Collapsed;
        }

        static double Clamp(double v, double lo, double hi)
        {
            if (v < lo) return lo;
            if (v > hi) return hi;
            return v;
        }
    }
}
