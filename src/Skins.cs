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

        public const int Count = 3;

        public static string NameOf(int index)
        {
            int i = index % Count;
            if (i == 0) return PetName + " · Q版";
            if (i == 1) return PetName + " · 等身";
            return PetName + " · 冬装";
        }

        public static PetRig Build(int index)
        {
            int i = index % Count;
            if (i == 0) return ImageSkin.BuildGirlQ();
            if (i == 1) return ImageSkin.BuildGirlTall();
            return ImageSkin.BuildGirlWinter();
        }
    }
}
