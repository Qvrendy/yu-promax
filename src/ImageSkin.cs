// 位图皮肤：GPT 画的那套蓝发鲸灵少女。
//
// 重要：素材是三类不同比例，绝不能混用 ——
//   三视图正面   头宽/身高 = 0.40   → 非 Q 版（偏等身）
//   六个互动动作 头宽/身高 = 0.63-0.65 → Q 版
//   九张表情头像 头宽/身高 = 0.76-0.81 → 头像特写
// 早先把两类按同一比例缩放拼在一起，坐下时会像换了个人。现在拆成两个独立形象。

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace DesktopPet
{
    /// <summary>一套姿势：名字 → 图 + 缩放，外加这套姿势"怎么用"的语义。</summary>
    public class PoseSet
    {
        public Dictionary<string, BitmapSource> Images = new Dictionary<string, BitmapSource>();
        public Dictionary<string, double> Scales = new Dictionary<string, double>();
        /// <summary>每张图底部有多少透明边距（原图像素），用来把脚底对齐到地面。</summary>
        public Dictionary<string, double> BottomPadPx = new Dictionary<string, double>();

        public Image Target;
        public string Current = "";
        public double CurrentScale = 1.0;
        public Action Reanchor;

        /// <summary>这套图的基准缩放（按类别单独定，不跨类别套用）。</summary>
        public double BaseScale = 0.42;

        // 语义：动作层只认这几个名字，不关心底下是哪个键
        public string Idle = "sit";
        public string Reaction = "cheer";
        public string Sleepy = "";          // 空 = 这套图没有睡觉动作
        public string[] Fidgets = new string[0];

        // 表情气泡：第三类比例（头身比 0.76-0.81），只能浮在头顶，绝不能当身体
        public Dictionary<string, BitmapSource> Faces = new Dictionary<string, BitmapSource>();
        public double FaceScale = 0.30;
        public double BubbleY = 6;             // 气泡顶端的 y（DIP），由 Reposition 算好
        /// <summary>地面相对画布底边抬高多少（给底部控制条让位）。</summary>
        public double GroundLift = 0;
        /// <summary>文字气泡的底边锚点（DIP，画布坐标）。</summary>
        public double TextAnchorY = 34;

        /// <summary>每张图真实内容的外接框（原图像素 l,t,r,b），用于命中测试。</summary>
        public Dictionary<string, double[]> ContentBox = new Dictionary<string, double[]>();

        /// <summary>当前姿势下，窗口内"可点击区域"（DIP）。之外的点一律穿透给下层窗口。</summary>
        public Rect HitRect = Rect.Empty;

        // --- 眼睛叠层：冬装那套素材把眼睛单独画了一层，所以能做眨眼 ---
        public Image EyeLayer;                  // 盖在身体上的第二张图
        public BitmapSource EyesOpen;
        public BitmapSource EyesClosed;
        public bool HasEyes { get { return EyeLayer != null && EyesOpen != null && EyesClosed != null; } }

        // 点一下依次切换的形态（DeepSeek 鲸那套图标用）
        public string[] MorphForms = new string[0];

        // 走路帧：按顺序循环播放
        public string[] WalkFrames = new string[0];
        public double WalkFps = 9.0;

        /// <summary>整体水平翻转（往左走时用）。</summary>
        public ScaleTransform Flip;

        /// <summary>哪些姿势才该显示眼睛层。背面图没有脸，贴上去就是后脑勺长眼睛。</summary>
        public string[] EyePoses = new string[] { "front" };

        public bool EyesVisibleNow()
        {
            if (!HasEyes) return false;
            if (EyeLayer.Visibility != Visibility.Visible) return false;
            return true;
        }

        public void SetEyesClosed(bool closed)
        {
            if (!HasEyes) return;
            EyeLayer.Source = closed ? EyesClosed : EyesOpen;
        }

        public void Show(string name)
        {
            if (string.IsNullOrEmpty(name) || name == Current) return;
            BitmapSource bmp;
            if (!Images.TryGetValue(name, out bmp)) return;

            double s = BaseScale;
            double extra;
            if (Scales.TryGetValue(name, out extra)) s *= extra;

            Target.Source = bmp;
            Target.Width = bmp.PixelWidth * s;
            Target.Height = bmp.PixelHeight * s;
            Current = name;
            CurrentScale = s;

            // 眼睛叠层和身体同画布尺寸，所以用同一个缩放系数就好
            if (EyeLayer != null && EyesOpen != null && EyesOpen.PixelWidth > 0)
            {
                EyeLayer.Width = EyesOpen.PixelWidth * s;
                EyeLayer.Height = EyesOpen.PixelHeight * s;
                EyeLayer.Source = EyesOpen;
                // 背面/侧面这类没有脸的姿势，眼睛层必须藏起来
                bool hasFace = Array.IndexOf(EyePoses, name) >= 0;
                EyeLayer.Visibility = hasFace ? Visibility.Visible : Visibility.Collapsed;
            }

            if (Reanchor != null) Reanchor();
        }

        /// <summary>当前这张图，脚底离图片底边多远（DIP）。</summary>
        public double BottomPadDip()
        {
            double px;
            if (!BottomPadPx.TryGetValue(Current, out px)) return 0;
            return px * CurrentScale;
        }
    }

    public static class ImageSkin
    {
        public static string ArtDir()
        {
            return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "art");
        }

        /// <summary>Q 版少女：恒坐，点它才站起来欢呼。</summary>
        public static PetRig BuildGirlQ()
        {
            string[,] entries = new string[,]
            {
                { "sit",   "sit.png",   "1.0" },
                { "cheer", "cheer.png", "1.0" },
                { "drink", "drink.png", "1.0" },
                { "hug",   "hug.png",   "1.0" },
                { "read",  "read.png",  "1.0" },
                { "sleep", "sleep.png", "1.0" }
            };

            PetRig rig = Build(200, 240, 0.42, entries, "sit", "cheer", "sleep",
                               new string[] { "drink", "hug", "read" }, null, null);
            rig.Id = "girlq";
            rig.DisplayName = Skins.PetName + " · Q版";

            // 第三类素材：九张表情，只用来在头顶冒气泡
            LoadFaces(rig.Poses, new string[]
            {
                "happy", "laugh", "shy", "calm", "sleepy",
                "think", "surprise", "puzzle", "question"
            });

            return rig;
        }

        /// <summary>非 Q 版少女：只有正面/侧面/背面三个视角，待机会自己转身。</summary>
        public static PetRig BuildGirlTall()
        {
            string[,] entries = new string[,]
            {
                { "stand", "stand.png", "1.0" },
                { "side",  "side.png",  "1.0" },
                { "back",  "back.png",  "1.0" }
            };

            // 这套没有睡觉、也没有欢呼，反应姿势就用正面站着
            PetRig rig = Build(180, 240, 0.30, entries, "stand", "stand", "",
                               new string[] { "side", "back" }, null, null);
            rig.Id = "girltall";
            rig.DisplayName = Skins.PetName + " · 等身";
            return rig;
        }

        /// <summary>
        /// 冬装少女：第三种比例（头宽/身高 0.52-0.55），单独一套基准缩放。
        /// 这套素材把眼睛单独画了一层，所以是唯一能眨眼的一个。
        /// </summary>
        public static PetRig BuildGirlWinter()
        {
            string[,] entries = new string[,]
            {
                { "front", "winter-front.png", "1.0" },
                { "back",  "winter-back.png",  "1.0" },
                // 走路帧是从设定表里切出来的，比正面图小 2.26 倍，这里补回同一身高
                { "walk1", "walk1.png", "2.26" },
                { "walk2", "walk2.png", "2.26" },
                { "walk3", "walk3.png", "2.26" },
                { "walk4", "walk4.png", "2.26" }
            };

            PetRig rig = Build(180, 235, 0.145, entries, "front", "front", "",
                               new string[] { "back" }, "eyes-open.png", "eyes-closed.png");
            rig.Id = "girlwinter";
            rig.DisplayName = Skins.PetName + " · 冬装";
            rig.Poses.WalkFrames = new string[] { "walk1", "walk2", "walk3", "walk4" };
            return rig;
        }

        /// <summary>
        /// DeepSeek 鲸：11 个图标形态，点一下换一个。
        /// 这些是图标不是站立的角色，尺寸差异很大（方形剪影 vs 长条鲸鱼），
        /// 所以每张图单独算缩放：按"实心像素外框的几何均值"统一到 112 DIP，
        /// 这样切形态时视觉体量一致，不会一大一小乱跳。
        /// </summary>
        public static PetRig BuildDeepSeek()
        {
            string[,] entries = new string[,]
            {
                { "f00", "ds/form00.png", "0.13317" },
                { "f01", "ds/form01.png", "0.14749" },
                { "f02", "ds/form02.png", "0.10828" },
                { "f03", "ds/form03.png", "0.12332" },
                { "f04", "ds/form04.png", "0.17107" },
                { "f05", "ds/form05.png", "0.14415" },
                { "f06", "ds/form06.png", "0.15048" },
                { "f07", "ds/form07.png", "0.14016" },
                { "f08", "ds/form08.png", "0.12600" },
                { "f09", "ds/form09.png", "0.13077" },
                { "f10", "ds/form10.png", "0.17168" }
            };

            PetRig rig = Build(170, 215, 1.0, entries, "f00", "f00", "",
                               new string[0], null, null);
            rig.Id = "deepseek";
            rig.DisplayName = "DeepSeek 鲸";

            // 点一下换形态，而不是跳 + 表情
            rig.MorphOnClick = true;
            rig.SizeCapBase = 0.17168;      // 同样：逐形态缩放，上限不能按 1.0 算
            rig.Poses.MorphForms = new string[]
            {
                "f00", "f01", "f02", "f03", "f04", "f05",
                "f06", "f07", "f08", "f09", "f10"
            };
            return rig;
        }

        /// <summary>
        /// 拉普兰德：7 套立绘，点一下换一个，待机久了自动换上睡衣那套。
        /// f00 红酒玫瑰 / f01 银发 / f02 钢琴 / f03 玫瑰遗迹 / f04 办公 / f05 睡衣 / f06 雪狼
        /// </summary>
        public static PetRig BuildLappland()
        {
            string[,] entries = new string[,]
            {
                { "f00", "lp/form00.png", "0.15688" },
                { "f01", "lp/form01.png", "0.15920" },
                { "f02", "lp/form02.png", "0.15155" },
                { "f03", "lp/form03.png", "0.15282" },
                { "f04", "lp/form04.png", "0.15216" },
                { "f05", "lp/form05.png", "0.15402" },
                { "f06", "lp/form06.png", "0.15416" }
            };

            PetRig rig = Build(212, 206, 1.0, entries, "f00", "f00", "",
                               new string[0], null, null);
            rig.Id = "lappland";
            rig.DisplayName = "拉普兰德";

            rig.MorphOnClick = true;
            rig.Poses.MorphForms = new string[]
            {
                "f00", "f01", "f02", "f03", "f04", "f06"    // f05（睡衣）不进循环
            };
            rig.SleepPose = "f05";
            rig.SizeCapBase = 0.15688;      // 上限 ≈ 1/(0.157×2)×0.98 = 3.1，能放大到 3 倍

            // 台词：短、硬、带钩子。长句在 180 宽的窗口里会换行到难看。
            rig.MorphLines = new string[]
            {
                "嗯？终于想起我了。",
                "别紧张，我今天心情不错。",
                "累了？要茶，还是要惊喜？",
                "还在发呆？真可惜。",
                "这份文件我看过三遍了。",
                "过来一点。……只是想确认你在听。",
                "今天允许你摸一下耳朵。",
                "逃跑可以。不过我建议你再想想。",
                "嘘——齿轮开始转了。",
                "要陪我，就别中途逃走。"
            };
            rig.SleepLines = new string[]
            {
                "唔……再五分钟。",
                "把灯关掉。",
                "把灯关掉……别走太远。"
            };
            rig.WakeLines = new string[]
            {
                "……谁准你叫醒我的。",
                "胆子不小。",
                "醒了。但我不保证心情。"
            };
            rig.GreetLine = "你不必理解我。只要别忘了我的名字。";
            return rig;
        }

        // ---------------- 共用装配 ----------------

        static PetRig Build(double w, double h, double baseScale, string[,] entries,
                            string idle, string reaction, string sleepy, string[] fidgets,
                            string eyesOpenFile, string eyesClosedFile)
        {
            const double BAR_SPACE = 24;   // 底部控制条占的高度
            const double HEAD_SPACE = 18;  // 头顶留白，给文字气泡

            PetRig rig = new PetRig();
            rig.StageW = w;
            rig.StageH = h + BAR_SPACE + HEAD_SPACE;

            Canvas root = new Canvas();
            root.Width = w;
            root.Height = h + BAR_SPACE + HEAD_SPACE;
            // 注意：这里必须是 (0,0)。Squash / Tilt / Flip 都各自带了显式中心点，
            // 再叠一个 RenderTransformOrigin 会让镜像后的内容被推出画布（走路时整个人消失）。
            root.RenderTransformOrigin = new Point(0, 0);

            rig.Squash = new ScaleTransform(1, 1, w / 2, h);
            rig.Tilt = new RotateTransform(0, w / 2, h);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(rig.Squash);
            tg.Children.Add(rig.Tilt);
            root.RenderTransform = tg;
            rig.Root = root;

            // 影子：位图自带不了落地感，得我加
            Ellipse shadow = new Ellipse();
            shadow.Width = w * 0.55;
            shadow.Height = 12;
            shadow.Fill = new SolidColorBrush(Color.FromArgb(0x3A, 0, 0, 0));
            Canvas.SetLeft(shadow, (w - w * 0.55) / 2);
            Canvas.SetTop(shadow, h - 2);
            root.Children.Add(shadow);

            Image img = new Image();
            img.Stretch = Stretch.Fill;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            root.Children.Add(img);

            PoseSet poses = new PoseSet();
            poses.Target = img;
            poses.BaseScale = baseScale;
            poses.GroundLift = BAR_SPACE + HEAD_SPACE;
            poses.Idle = idle;
            poses.Reaction = reaction;
            poses.Sleepy = sleepy;
            poses.Fidgets = fidgets;
            rig.Poses = poses;

            // 水平翻转：往左走时用，别让角色倒着走
            poses.Flip = new ScaleTransform(1, 1, w / 2, h);
            TransformGroup rg = new TransformGroup();
            rg.Children.Add(poses.Flip);
            rg.Children.Add(rig.Squash);
            rg.Children.Add(rig.Tilt);
            root.RenderTransform = rg;

            // 眼睛叠层（只有冬装那套有）：压在身体之上，同画布同位置
            if (!string.IsNullOrEmpty(eyesOpenFile) && !string.IsNullOrEmpty(eyesClosedFile))
            {
                BitmapSource eo = LoadBitmap(System.IO.Path.Combine(ArtDir(), eyesOpenFile));
                BitmapSource ec = LoadBitmap(System.IO.Path.Combine(ArtDir(), eyesClosedFile));
                if (eo != null && ec != null)
                {
                    Image eyeLayer = new Image();
                    eyeLayer.Stretch = Stretch.Fill;
                    eyeLayer.IsHitTestVisible = false;
                    RenderOptions.SetBitmapScalingMode(eyeLayer, BitmapScalingMode.HighQuality);
                    root.Children.Add(eyeLayer);

                    poses.EyeLayer = eyeLayer;
                    poses.EyesOpen = eo;
                    poses.EyesClosed = ec;
                }
            }

            for (int i = 0; i < entries.GetLength(0); i++)
            {
                double sc = 1.0;
                double.TryParse(entries[i, 2], out sc);
                Load(poses, entries[i, 0], entries[i, 1], sc);
            }

            poses.Reanchor = delegate { Reposition(img, root, poses); };
            poses.Show(idle);
            Reposition(img, root, poses);

            // 位图皮肤没有可眨眼/可转的眼睛
            rig.EyeL = null;
            rig.EyeR = null;
            rig.Look = null;
            rig.BlinkL = null;
            rig.BlinkR = null;
            rig.Mouth = null;

            return rig;
        }

        static void Reposition(Image img, Canvas root, PoseSet poses)
        {
            if (img.Width <= 0) return;
            Canvas.SetLeft(img, (root.Width - img.Width) / 2);
            // 脚底贴地：图片底边落在 (地面 + 底部透明边距) 的位置
            double ground = root.Height - 8 - poses.GroundLift;   // 留 8 DIP 给影子
            double top = ground + poses.BottomPadDip() - img.Height;
            Canvas.SetTop(img, top);

            // 眼睛叠层跟着身体走，位置完全一致
            if (poses.EyeLayer != null && poses.EyeLayer.Width > 0)
            {
                Canvas.SetLeft(poses.EyeLayer, Canvas.GetLeft(img));
                Canvas.SetTop(poses.EyeLayer, top);
            }

            // 气泡稍微压进人像上沿（那里是透明留白 + 发梢），看着像是从头顶冒出来的
            double faceH = 226 * poses.FaceScale;
            double by = top - faceH + 14;
            poses.BubbleY = by < 2 ? 2 : by;

            poses.TextAnchorY = top - 4;   // 完全在头顶之上，不压脸
            UpdateHitRect(img, poses);
        }

        /// <summary>按当前姿势的真实内容算可点击区域，留 6 DIP 余量。</summary>
        static void UpdateHitRect(Image img, PoseSet poses)
        {
            double[] cb;
            if (!poses.ContentBox.TryGetValue(poses.Current, out cb))
            {
                poses.HitRect = Rect.Empty;
                return;
            }
            double s = poses.CurrentScale;
            double ix = Canvas.GetLeft(img);
            double iy = Canvas.GetTop(img);
            if (double.IsNaN(ix)) ix = 0;
            if (double.IsNaN(iy)) iy = 0;

            const double pad = 6;
            poses.HitRect = new Rect(
                ix + cb[0] * s - pad,
                iy + cb[1] * s - pad,
                (cb[2] - cb[0]) * s + pad * 2,
                (cb[3] - cb[1]) * s + pad * 2);
        }

        static void LoadFaces(PoseSet poses, string[] names)
        {
            foreach (string n in names)
            {
                try
                {
                    string p = System.IO.Path.Combine(ArtDir(), "faces", n + ".png");
                    if (!System.IO.File.Exists(p)) continue;

                    BitmapImage b = new BitmapImage();
                    b.BeginInit();
                    b.UriSource = new Uri(p, UriKind.Absolute);
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.EndInit();
                    b.Freeze();

                    poses.Faces[n] = b;
                }
                catch { }
            }
        }

        /// <summary>只读一张图，不登记进姿势集（用于眼睛叠层）。</summary>
        static BitmapSource LoadBitmap(string path)
        {
            try
            {
                if (!System.IO.File.Exists(path)) return null;
                BitmapImage b = new BitmapImage();
                b.BeginInit();
                b.UriSource = new Uri(path, UriKind.Absolute);
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.EndInit();
                b.Freeze();
                return b;
            }
            catch { return null; }
        }

        static void Load(PoseSet poses, string key, string file, double scale)
        {
            try
            {
                string p = System.IO.Path.Combine(ArtDir(), file);
                if (!System.IO.File.Exists(p)) return;

                BitmapImage b = new BitmapImage();
                b.BeginInit();
                b.UriSource = new Uri(p, UriKind.Absolute);
                b.CacheOption = BitmapCacheOption.OnLoad;   // 立刻读进内存，不锁文件
                b.EndInit();
                b.Freeze();

                poses.Images[key] = b;
                poses.Scales[key] = scale;

                double[] box = MeasureContent(b);
                poses.ContentBox[key] = box;
                poses.BottomPadPx[key] = b.PixelHeight - 1 - box[3];
            }
            catch
            {
                // 单张图坏了不影响其余
            }
        }

        /// <summary>扫 alpha 通道，量出真实内容的外接框 {l, t, r, b}（原图像素）。</summary>
        static double[] MeasureContent(BitmapSource b)
        {
            int w = b.PixelWidth;
            int h = b.PixelHeight;
            try
            {
                FormatConvertedBitmap f = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
                int stride = w * 4;
                byte[] px = new byte[stride * h];
                f.CopyPixels(px, stride, 0);

                int lo = w, hi = -1, top = h, bot = -1;
                for (int y = 0; y < h; y++)
                {
                    int row = y * stride;
                    bool any = false;
                    for (int x = 0; x < w; x++)
                    {
                        if (px[row + x * 4 + 3] > 40)
                        {
                            any = true;
                            if (x < lo) lo = x;
                            if (x > hi) hi = x;
                        }
                    }
                    if (any)
                    {
                        if (y < top) top = y;
                        bot = y;
                    }
                }
                if (hi < 0) return new double[] { 0, 0, w, h };   // 全透明，退回全画布
                return new double[] { lo, top, hi, bot };
            }
            catch { }
            return new double[] { 0, 0, w, h };
        }
    }
}
