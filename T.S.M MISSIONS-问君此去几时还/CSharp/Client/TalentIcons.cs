using System;
using Barotrauma;
using HarmonyLib;

namespace TSM.TalentIcons
{
    // 医疗面板直接按原图像素绘制。仅在肢体绘制时对齐原版 128 像素图标，
    // 保留游戏的界面缩放、图标比例和 +N 标记位置，不改天赋树或共享 Sprite。
    [HarmonyPatch(typeof(CharacterHealth), "DrawLimbAfflictionIcon")]
    internal static class TalentIconPatch
    {
        static void Prefix(Affliction affliction, ref float iconScale)
        {
            var prefab = affliction?.Prefab;
            var icon = prefab?.Icon;
            if (icon == null) return;
            var rect = icon.SourceRect;
            int side = Math.Max(rect.Width, rect.Height);
            if (side <= 128 || prefab.ContentPackage?.Name.StartsWith("T.S.M MISSIONS", StringComparison.Ordinal) != true)
                return;

            string path = icon.FilePath?.Value;
            if (path != null && (path.EndsWith("soldier_icon.png", StringComparison.OrdinalIgnoreCase) ||
                                 path.EndsWith("soldier_icon1.png", StringComparison.OrdinalIgnoreCase)))
                iconScale *= 128f / side;
        }
    }
}
