using System;
using System.Reflection;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using HarmonyLib;

using Barotrauma;
using Barotrauma.Items.Components;

namespace tsm_js_mg
{
    partial class ManualTurret : ItemComponent
    {
        private static Harmony harmony;
        private static FieldInfo railSpriteField;
        private static FieldInfo railSpriteBrokenField;
        private static FieldInfo barrelSpriteField;
        private static FieldInfo barrelSpriteBrokenField;
        private static PropertyInfo rotationProperty;
        private static MethodInfo getDrawPosMethod;
        private static MethodInfo getRecoilOffsetMethod;

        private static Sprite savedRailSprite;
        private static Sprite savedRailSpriteBroken;
        private static Sprite savedBarrelSprite;
        private static Sprite savedBarrelSpriteBroken;

        partial void UpdateProjSpecific(float deltaTime, Camera cam)
        {
            if (harmony == null)
            {
                harmony = new Harmony("set.manualturret.railflip");
                try
                {
                    var turretType = typeof(Turret);
                    railSpriteField = turretType.GetField("railSprite", BindingFlags.NonPublic | BindingFlags.Instance);
                    railSpriteBrokenField = turretType.GetField("railSpriteBroken", BindingFlags.NonPublic | BindingFlags.Instance);
                    barrelSpriteField = turretType.GetField("barrelSprite", BindingFlags.NonPublic | BindingFlags.Instance);
                    barrelSpriteBrokenField = turretType.GetField("barrelSpriteBroken", BindingFlags.NonPublic | BindingFlags.Instance);
                    rotationProperty = turretType.GetProperty("Rotation", BindingFlags.Public | BindingFlags.Instance);
                    getDrawPosMethod = turretType.GetMethod("GetDrawPos", BindingFlags.Public | BindingFlags.Instance);
                    getRecoilOffsetMethod = turretType.GetMethod("GetRecoilOffset", BindingFlags.NonPublic | BindingFlags.Instance);

                    var originalMethod = AccessTools.Method(typeof(Turret), "Draw");
                    var prefix = AccessTools.Method(typeof(ManualTurret), nameof(DrawPrefix));
                    var postfix = AccessTools.Method(typeof(ManualTurret), nameof(DrawPostfix));
                    harmony.Patch(originalMethod, prefix: new HarmonyMethod(prefix), postfix: new HarmonyMethod(postfix));

                    LuaCsLogger.Log("[ManualTurret] Harmony patch成功");
                }
                catch (Exception e)
                {
                    LuaCsLogger.LogError($"[ManualTurret] Harmony失败: {e.Message}");
                }
            }
        }

        private static void DrawPrefix(Turret __instance, SpriteBatch spriteBatch, bool editing, float itemDepth, Color? overrideColor)
        {
            try
            {
                var manualTurret = __instance?.Item?.GetComponent<ManualTurret>();
                if (manualTurret == null) return;

                if (__instance.Item.ParentInventory != null)
                {
                    savedRailSprite = railSpriteField.GetValue(__instance) as Sprite;
                    savedRailSpriteBroken = railSpriteBrokenField?.GetValue(__instance) as Sprite;
                    savedBarrelSprite = barrelSpriteField.GetValue(__instance) as Sprite;
                    savedBarrelSpriteBroken = barrelSpriteBrokenField?.GetValue(__instance) as Sprite;

                    railSpriteField.SetValue(__instance, null);
                    railSpriteBrokenField?.SetValue(__instance, null);
                    barrelSpriteField.SetValue(__instance, null);
                    barrelSpriteBrokenField?.SetValue(__instance, null);
                    return;
                }

                if (manualTurret.currentUser == null) return;

                if (rotationProperty == null || railSpriteField == null || barrelSpriteField == null || getDrawPosMethod == null) return;

                float rotation = (float)rotationProperty.GetValue(__instance);
                float degrees = MathHelper.ToDegrees(rotation);
                while (degrees < 0) degrees += 360;
                while (degrees >= 360) degrees -= 360;

                bool shouldFlip = degrees > 90 && degrees < 270;
                if (!shouldFlip) return;

                savedRailSprite = railSpriteField.GetValue(__instance) as Sprite;
                savedRailSpriteBroken = railSpriteBrokenField?.GetValue(__instance) as Sprite;
                savedBarrelSprite = barrelSpriteField.GetValue(__instance) as Sprite;
                savedBarrelSpriteBroken = barrelSpriteBrokenField?.GetValue(__instance) as Sprite;

                if (savedRailSprite == null && savedBarrelSprite == null) return;

                railSpriteField.SetValue(__instance, null);
                railSpriteBrokenField?.SetValue(__instance, null);
                barrelSpriteField.SetValue(__instance, null);
                barrelSpriteBrokenField?.SetValue(__instance, null);

                if (__instance.Item.Condition > 0.0f)
                {
                    Vector2 drawPos = (Vector2)getDrawPosMethod.Invoke(__instance, null);
                    Vector2 recoilOffset = Vector2.Zero;
                    if (getRecoilOffsetMethod != null)
                    {
                        recoilOffset = (Vector2)getRecoilOffsetMethod.Invoke(__instance, null);
                    }

                    var currentRailSprite = __instance.Item.Condition <= 0.0f && savedRailSpriteBroken != null ? savedRailSpriteBroken : savedRailSprite;
                    var currentBarrelSprite = __instance.Item.Condition <= 0.0f && savedBarrelSpriteBroken != null ? savedBarrelSpriteBroken : savedBarrelSprite;

                    if (currentRailSprite != null && __instance.Item?.Sprite != null)
                    {
                        currentRailSprite.Draw(spriteBatch,
                            drawPos,
                            overrideColor ?? __instance.Item.SpriteColor,
                            rotation + MathHelper.PiOver2,
                            __instance.Item.Scale,
                            SpriteEffects.FlipHorizontally,
                            __instance.Item.SpriteDepth + (currentRailSprite.Depth - __instance.Item.Sprite.Depth));
                    }

                    if (currentBarrelSprite != null && __instance.Item?.Sprite != null)
                    {
                        currentBarrelSprite.Draw(spriteBatch,
                            drawPos - recoilOffset * __instance.Item.Scale,
                            overrideColor ?? __instance.Item.SpriteColor,
                            rotation + MathHelper.PiOver2,
                            __instance.Item.Scale,
                            SpriteEffects.FlipHorizontally,
                            __instance.Item.SpriteDepth + (currentBarrelSprite.Depth - __instance.Item.Sprite.Depth));
                    }
                }
            }
            catch (Exception e)
            {
                LuaCsLogger.LogError($"[ManualTurret] DrawPrefix错误: {e.Message}\n{e.StackTrace}");
            }
        }

        private static void DrawPostfix(Turret __instance)
        {
            if (savedRailSprite != null)
            {
                railSpriteField.SetValue(__instance, savedRailSprite);
                savedRailSprite = null;
            }
            if (savedRailSpriteBroken != null)
            {
                railSpriteBrokenField.SetValue(__instance, savedRailSpriteBroken);
                savedRailSpriteBroken = null;
            }
            if (savedBarrelSprite != null)
            {
                barrelSpriteField.SetValue(__instance, savedBarrelSprite);
                savedBarrelSprite = null;
            }
            if (savedBarrelSpriteBroken != null)
            {
                barrelSpriteBrokenField.SetValue(__instance, savedBarrelSpriteBroken);
                savedBarrelSpriteBroken = null;
            }
        }
    }
}
