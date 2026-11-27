using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace TSM.WeaponAttachments
{
    // 瞄具准星：Rule 上声明 crosshair/crosshairpointer/crosshairtexture，
    // 插拔瞄具走 AttachmentData.Invalidate 自动重算，DrawHUD 前缀里即时替换 sprite。
    internal static class SightCrosshair
    {
        // 缓存仅持有模板，不直接挂到武器上；武器移除时会 Remove 自己的 Sprite。
        private static readonly Dictionary<string, Sprite> sprites = new(StringComparer.Ordinal);
        private static readonly Dictionary<string, string> pathCache = new(StringComparer.Ordinal);
        private static ConditionalWeakTable<RangedWeapon, Defaults> defaults = new();

        private sealed class Defaults
        {
            public Sprite Crosshair, Pointer;
            public Sprite AppliedCrosshair, AppliedPointer;
            public AttachmentRule AppliedRule;
            public string AppliedKey = ""; // 上次实际写入的 sprite 组合，变化时同帧刷新一次 HUD 缩放
        }

        private static readonly System.Reflection.FieldInfo crosshairField = AccessTools.Field(typeof(RangedWeapon), "crosshairSprite");
        private static readonly System.Reflection.FieldInfo crosshairPointerField = AccessTools.Field(typeof(RangedWeapon), "crosshairPointerSprite");

        public static void Reset()
        {
            foreach (var entry in defaults)
            {
                Restore(entry.Key, refreshHud: true);
            }
            foreach (Sprite sprite in sprites.Values)
            {
                sprite?.Remove();
            }
            sprites.Clear();
            pathCache.Clear();
            defaults = new();
        }

        public static void Apply(RangedWeapon weapon, Character character)
        {
            if (weapon?.Item == null || weapon.Item.Removed || crosshairField == null || crosshairPointerField == null)
            {
                return;
            }
            character ??= Character.Controlled;
            var rule = AttachmentData.Get(weapon, character)?.CrosshairRule;
            // 语义：crosshair 属性=分划（写 crosshairSprite，跟随枪口指向）；
            // crosshairpointer 属性=镜框/镜身（写 crosshairPointerSprite，跟随鼠标）。
            // 单层贴图瞄具只写 crosshairpointer，crosshair 留空（不渲染分划）。
            if (rule == null)
            {
                Restore(weapon, refreshHud: true);
                return;
            }
            Sprite reticle = GetSprite(rule.CrosshairTexture, rule.CrosshairRect, rule.CrosshairAnchor);
            Sprite frame = GetSprite(rule.CrosshairTexture, rule.CrosshairPointerRect, rule.CrosshairPointerAnchor);
            // 明确省略一层是单层瞄具；配置了该层却加载失败，则完整退回默认准星。
            if ((!string.IsNullOrEmpty(rule.CrosshairRect) && reticle == null)
                || (!string.IsNullOrEmpty(rule.CrosshairPointerRect) && frame == null)
                || (reticle == null && frame == null))
            {
                Restore(weapon, refreshHud: true);
                return;
            }
            string key = rule.CrosshairTexture + "|" + rule.CrosshairRect + "|" + rule.CrosshairAnchor
                + ">" + rule.CrosshairPointerRect + "|" + rule.CrosshairPointerAnchor;
            if (defaults.TryGetValue(weapon, out var d) && key == d.AppliedKey && IsApplied(weapon, rule))
            {
                return;
            }

            Sprite newReticle = null, newFrame = null;
            try
            {
                // 拷贝构造器不复制 origin；每把武器独享实例，同时保留像素锚点。
                if (reticle != null)
                {
                    newReticle = new Sprite(reticle) { RelativeOrigin = reticle.RelativeOrigin };
                }
                if (frame != null)
                {
                    newFrame = new Sprite(frame) { RelativeOrigin = frame.RelativeOrigin };
                }
            }
            catch
            {
                newReticle?.Remove();
                newFrame?.Remove();
                throw;
            }
            if (d == null)
            {
                d = new Defaults
                {
                    Crosshair = crosshairField.GetValue(weapon) as Sprite,
                    Pointer = crosshairPointerField.GetValue(weapon) as Sprite
                };
                defaults.Add(weapon, d);
            }
            crosshairField.SetValue(weapon, newReticle);
            crosshairPointerField.SetValue(weapon, newFrame);
            d.AppliedCrosshair?.Remove();
            d.AppliedPointer?.Remove();
            d.AppliedCrosshair = newReticle;
            d.AppliedPointer = newFrame;
            d.AppliedKey = key;
            d.AppliedRule = rule;
            // 换图后同帧重算缩放，防止第一帧沿用旧图尺寸
            RefreshHud(weapon, character);
        }

        private static bool IsUsable(Sprite sprite) => sprite != null && sprite.Loaded
            && sprite.Texture != null && !sprite.Texture.IsDisposed;

        internal static bool IsApplied(RangedWeapon weapon, AttachmentRule rule)
        {
            return weapon != null && defaults.TryGetValue(weapon, out var d)
                && ReferenceEquals(d.AppliedRule, rule)
                && (d.AppliedCrosshair == null || IsUsable(d.AppliedCrosshair))
                && (d.AppliedPointer == null || IsUsable(d.AppliedPointer))
                && ReferenceEquals(crosshairField.GetValue(weapon), d.AppliedCrosshair)
                && ReferenceEquals(crosshairPointerField.GetValue(weapon), d.AppliedPointer);
        }

        // 存活武器归还默认实例；Item.Remove 会先标记 Removed，届时清理保留原图和独立副本。
        internal static void Restore(RangedWeapon weapon, bool refreshHud = false)
        {
            if (weapon == null || !defaults.TryGetValue(weapon, out var d))
            {
                return;
            }
            defaults.Remove(weapon);
            if (weapon.Item.Removed)
            {
                d.Crosshair?.Remove();
                d.Pointer?.Remove();
            }
            else
            {
                var currentReticle = crosshairField.GetValue(weapon) as Sprite;
                var currentFrame = crosshairPointerField.GetValue(weapon) as Sprite;
                if (ReferenceEquals(currentReticle, d.AppliedCrosshair))
                {
                    crosshairField.SetValue(weapon, d.Crosshair);
                }
                else if (!ReferenceEquals(currentReticle, d.Crosshair))
                {
                    d.Crosshair?.Remove();
                }
                if (ReferenceEquals(currentFrame, d.AppliedPointer))
                {
                    crosshairPointerField.SetValue(weapon, d.Pointer);
                }
                else if (!ReferenceEquals(currentFrame, d.Pointer))
                {
                    d.Pointer?.Remove();
                }
            }
            d.AppliedCrosshair?.Remove();
            d.AppliedPointer?.Remove();
            if (refreshHud)
            {
                RefreshHud(weapon, Character.Controlled);
            }
        }

        private static void RefreshHud(RangedWeapon weapon, Character character)
        {
            try
            {
                var cam = Screen.Selected?.Cam;
                if (weapon.Item.Removed || character == null || cam == null)
                {
                    return;
                }
                bool held = false;
                foreach (Item heldItem in character.HeldItems)
                {
                    if (heldItem == weapon.Item)
                    {
                        held = true;
                        break;
                    }
                }
                if (held)
                {
                    weapon.UpdateHUDComponentSpecific(character, 0f, cam);
                }
            }
            catch (Exception ex)
            {
                LuaCsLogger.LogMessage($"[TSM瞄具准星] 刷新HUD失败: {ex.Message}");
            }
        }

        private static Sprite GetSprite(string texturePath, string rect, string anchor)
        {
            if (string.IsNullOrEmpty(texturePath) || string.IsNullOrEmpty(rect))
            {
                return null;
            }
            string key = texturePath + "|" + rect + "|" + (anchor ?? "");
            if (sprites.TryGetValue(key, out var cached))
            {
                if (cached == null || IsUsable(cached))
                {
                    return cached;
                }
                cached.Remove();
                sprites.Remove(key);
            }
            string resolved = ResolvePath(texturePath);
            if (resolved == null)
            {
                LuaCsLogger.LogMessage($"[TSM瞄具准星] 找不到纹理: {texturePath}");
                sprites[key] = null;
                return null;
            }
            var element = new XElement("Crosshair",
                new XAttribute("texture", resolved),
                new XAttribute("sourcerect", rect));
            var sprite = new Sprite(new ContentXElement(FindPackage(resolved), element), "");
            if (!IsUsable(sprite))
            {
                sprite.Remove();
                sprites[key] = null;
                return null;
            }
            // 非居中素材：锚点为矩形内像素坐标，换算成相对 origin；无锚点保持矩形中心
            if (TryParseAnchor(anchor, out Vector2 aimPoint))
            {
                int w = sprite.SourceRect.Width, h = sprite.SourceRect.Height;
                if (w > 0 && h > 0)
                {
                    sprite.RelativeOrigin = new Vector2(aimPoint.X / w, aimPoint.Y / h);
                }
            }
            sprites[key] = sprite;
            return sprite;
        }

        private static bool TryParseAnchor(string anchor, out Vector2 aimPoint)
        {
            aimPoint = default;
            if (string.IsNullOrWhiteSpace(anchor))
            {
                return false;
            }
            string[] parts = anchor.Split(',');
            if (parts.Length != 2)
            {
                return false;
            }
            if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x))
            {
                return false;
            }
            if (!float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
            {
                return false;
            }
            aimPoint = new Vector2(x, y);
            return true;
        }

        // %ModDir% 占位符解析：在已启用包中定位包含该文件的目录（创意工坊/本地路径都适用）
        private static string ResolvePath(string texturePath)
        {
            if (pathCache.TryGetValue(texturePath, out var cached))
            {
                return cached;
            }
            string result = null;
            string relative = texturePath.Replace("%ModDir%", "").TrimStart('/', '\\');
            foreach (var pkg in ContentPackageManager.EnabledPackages.All)
            {
                if (string.IsNullOrEmpty(pkg.Dir))
                {
                    continue;
                }
                string full = Path.Combine(pkg.Dir, relative);
                if (File.Exists(full))
                {
                    result = full;
                    break;
                }
            }
            pathCache[texturePath] = result; // 负缓存也保存，避免每帧扫盘
            return result;
        }

        private static ContentPackage FindPackage(string absolutePath)
        {
            foreach (var pkg in ContentPackageManager.EnabledPackages.All)
            {
                if (!string.IsNullOrEmpty(pkg.Dir) && absolutePath.StartsWith(pkg.Dir, StringComparison.OrdinalIgnoreCase))
                {
                    return pkg;
                }
            }
            return null;
        }
    }

    [HarmonyPatch(typeof(RangedWeapon), "RemoveComponentSpecific")]
    internal static class SightCrosshairRemovePatch
    {
        static void Prefix(RangedWeapon __instance)
        {
            SightCrosshair.Restore(__instance);
        }
    }

    [HarmonyPatch(typeof(RangedWeapon), nameof(RangedWeapon.DrawHUD))]
    internal static class SightCrosshairHudPatch
    {
        static void Prefix(RangedWeapon __instance, Character character)
        {
            SightCrosshair.Apply(__instance, character);
        }
    }

    // 缩放修正：原版 currentCrossHairPointerScale = 散布/分划尺寸，只适合小圆点；
    // 我们的镜框贴图挂在 pointer 层会按 散布/13~43px 爆炸放大（clamp 到 10 倍）。
    // 覆盖策略：分划层 = 武器自带缩放 × 分划系数 × 散布联动；镜框层 = 相机zoom × 镜框系数 × 散布联动。
    // 单层瞄具只有一张图，整张图吃散布联动。散布联动复刻原版公式：sin(散布角) × 准星距离 ÷ 参照尺寸。
    [HarmonyPatch(typeof(RangedWeapon), nameof(RangedWeapon.UpdateHUDComponentSpecific))]
    internal static class SightCrosshairScalePatch
    {
        private static readonly System.Reflection.FieldInfo scaleField =
            AccessTools.Field(typeof(RangedWeapon), "currentCrossHairScale");
        private static readonly System.Reflection.FieldInfo pointerScaleField =
            AccessTools.Field(typeof(RangedWeapon), "currentCrossHairPointerScale");
        private static readonly System.Reflection.MethodInfo getSpreadMethod =
            AccessTools.Method(typeof(RangedWeapon), "GetSpread");
        private static readonly System.Reflection.PropertyInfo projectileSpreadProp =
            AccessTools.Property(typeof(Projectile), "Spread");

        static void Postfix(RangedWeapon __instance, Character character, Camera cam)
        {
            if (scaleField == null || pointerScaleField == null)
            {
                return;
            }
            var rule = AttachmentData.Get(__instance, character ?? Character.Controlled)?.CrosshairRule;
            if (rule == null || !SightCrosshair.IsApplied(__instance, rule))
            {
                return;
            }
            float zoom = cam?.Zoom ?? 1f;
            float s = rule.CrosshairScale > 0f ? rule.CrosshairScale : 1f;
            float ps = rule.CrosshairPointerScale > 0f ? rule.CrosshairPointerScale : s;
            float bloom = 1f;
            if (getSpreadMethod != null && character != null)
            {
                try
                {
                    float spread = (float)getSpreadMethod.Invoke(__instance, new object[] { character });
                    var projectile = __instance.FindProjectile();
                    if (projectile != null && projectileSpreadProp?.GetValue(projectile) is float projSpread)
                    {
                        spread += MathHelper.ToRadians(projSpread);
                    }
                    float dist = Vector2.Distance(__instance.BarrelScreenPos, PlayerInput.MousePosition);
                    // 参照尺寸取镜框矩形的短边（≈原版拿大准星当参照），单层时取自身矩形
                    float refSize = MinRectDim(rule.CrosshairPointerRect ?? rule.CrosshairRect);
                    if (refSize > 0f)
                    {
                        // 围绕 1 倍伸缩：射击扩散布时放大，停射回缩到基准，不缩到比基准还小。
                        // BLOOM_GAIN 控制灵敏度，越大分划随散布胀缩越猛。
                        const float BLOOM_GAIN = 3f;
                        float ratio = MathF.Sin(spread) * dist / refSize;
                        bloom = MathHelper.Clamp(1f + ratio * BLOOM_GAIN, 1f, 8f);
                    }
                }
                catch { }
            }
            // 两层都吃散布联动：连续射击时整张瞄具画面随扩散放大，停射回缩
            scaleField.SetValue(__instance, (float)scaleField.GetValue(__instance) * s * bloom);
            pointerScaleField.SetValue(__instance, zoom * ps * bloom);
        }

        private static float MinRectDim(string rect)
        {
            if (string.IsNullOrEmpty(rect))
            {
                return 0f;
            }
            string[] p = rect.Split(',');
            if (p.Length != 4)
            {
                return 0f;
            }
            if (!float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float w))
            {
                return 0f;
            }
            if (!float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float h))
            {
                return 0f;
            }
            return Math.Min(w, h);
        }
    }
}
