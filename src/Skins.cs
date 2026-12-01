// 皮肤层：只剩两个位图形象。
// （圆团子已按用户要求删除——它是几何绘制的，会眨眼和眼神跟随；
//   现在两个位图形象眨眼做不了，因为素材是整只画的，眼睛拆不开。）

using System;
using System.Windows;

namespace DesktopPet
{
    /// <summary>
    /// 一只桌宠的"骨架"。动作层通过它施加变换，不知道底下画的是什么。
    /// </summary>
    public class PetRig
    {
        public string Id = "girlq";
        public string DisplayName = "鲸灵少女（Q版）";

        public System.Windows.Controls.Canvas Root;      // 整个角色，脚底原点，做挤压/旋转
        public System.Windows.Media.ScaleTransform Squash;
        public System.Windows.Media.RotateTransform Tilt;

        // 几何皮肤留下的部位字段。位图皮肤用不到，保留是为了动作层不用大改。
        public System.Windows.Controls.Canvas EyeHolder;
        public System.Windows.Media.TranslateTransform Look;
        public System.Windows.Shapes.Ellipse EyeL;
        public System.Windows.Shapes.Ellipse EyeR;
        public System.Windows.Media.ScaleTransform BlinkL;
        public System.Windows.Media.ScaleTransform BlinkR;
        public FrameworkElement Mouth;

        // 点一下就换形态（DeepSeek 鲸、拉普兰德用）
        public bool MorphOnClick;

        // 算"清晰度上限"时用的基准缩放。0 = 用 Poses.BaseScale
        // 逐形态缩放的形象（DeepSeek 鲸、拉普兰德）必须填，否则上限会算成 0.49，只能缩小
        public double SizeCapBase;

        // 待机久了自动切到这套姿势（拉普兰德的睡衣）；空 = 不切换
        public string SleepPose;

        // 换形态时说话（不填就用通用台词）
        public string[] MorphLines;
        public string[] SleepLines;
        public string[] WakeLines;
        public string GreetLine;

        // 位图皮肤：整套姿势图 + 表情气泡
        public PoseSet Poses;

        // 这个皮肤需要的窗口尺寸（DIP，sizeScale = 1 时）
        public double StageW = 200;
        public double StageH = 240;

        // 可点击区域（画布 DIP，sizeScale = 1 时）
        public Rect Outline = Rect.Empty;
    }

    public static class Skins
    {
        /// <summary>桌宠的名字。想改称呼只改这一行。</summary>
        public const string PetName = "阿鲸";

        // 形象按"素材在不在"自动出现：
        //   art/ds/ 在 → DeepSeek 鲸；art/lp/ 在 → 拉普兰德。
        // 这样公开仓库（不含这两套素材）和本地完整版用的是同一份代码。
        static int[] _map;

        static string[] NameById = new string[]
        {
            PetName + " · Q版",
            PetName + " · 等身",
            PetName + " · 冬装",
            "DeepSeek 鲸",
            "拉普兰德"
        };

        static bool ArtExists(string relative)
        {
            try
            {
                string p = System.IO.Path.Combine(
                    AppDomain.CurrentDomain.BaseDirectory,
                    System.IO.Path.Combine("art", relative));
                return System.IO.File.Exists(p);
            }
            catch { return false; }
        }

        static int[] Available()
        {
            if (_map != null) return _map;

            System.Collections.Generic.List<int> ids = new System.Collections.Generic.List<int>();
            ids.Add(0);                                     // Q版
            ids.Add(1);                                     // 等身
            ids.Add(2);                                     // 冬装
            if (ArtExists("ds/form00.png")) ids.Add(3);     // DeepSeek 鲸（第三方图标衍生）
            if (ArtExists("lp/form00.png")) ids.Add(4);     // 拉普兰德（同人立绘）
            _map = ids.ToArray();
            return _map;
        }

        /// <summary>可用形象的个数（不含被素材缺失挡掉的）。</summary>
        public static int Count { get { return Available().Length; } }

        /// <summary>显示序号 → 内部 id。</summary>
        public static int IdOf(int index)
        {
            int[] m = Available();
            if (m.Length == 0) return 0;
            int i = index % m.Length;
            if (i < 0) i += m.Length;
            return m[i];
        }

        /// <summary>内部 id → 显示序号；找不到返回 -1。</summary>
        public static int IndexOfId(int id)
        {
            int[] m = Available();
            for (int i = 0; i < m.Length; i++) if (m[i] == id) return i;
            return -1;
        }

        public static string NameOf(int index) { return NameById[IdOf(index)]; }

        public static PetRig Build(int index)
        {
            switch (IdOf(index))
            {
                case 0: return ImageSkin.BuildGirlQ();
                case 1: return ImageSkin.BuildGirlTall();
                case 2: return ImageSkin.BuildGirlWinter();
                case 3: return ImageSkin.BuildDeepSeek();
                default: return ImageSkin.BuildLappland();
            }
        }
    }
}
