using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using HarmonyLib;
using Barotrauma;
using Barotrauma.Items.Components;

namespace tsm_js_mg
{
    partial class ManualTurret
    {
        private void UpdateClient(float deltaTime, Camera cam)
        {
            if (currentUser != Character.Controlled) { return; }
            if (GUI.KeyboardDispatcher.Subscriber != null || GUI.InputBlockingMenuOpen) { return; }
            // 换弹键可在 Esc 菜单 → TSM 按键设置 里改（默认 R）
            if (!global::Barotrauma.TSM.TsmKeybinds.IsHit("turret_reload")) { return; }

            if (GameMain.NetworkMember == null)
            {
                TryReload(currentUser, ejectIfNoSpare: true);
            }
            else if (reloadRequestTimer <= 0f)
            {
                reloadRequestTimer = ReloadRequestCooldown;
                item.CreateClientEvent(this);
            }
        }

        public override void DrawHUD(SpriteBatch spriteBatch, Character character)
        {
            if (turret == null || character != currentUser) { return; }
            turret.DrawHUD(spriteBatch, character);
        }

        public override void UpdateHUDComponentSpecific(Character character, float deltaTime, Camera cam)
        {
            if (turret == null || character != currentUser) { return; }
            turret.UpdateHUDComponentSpecific(character, deltaTime, cam);
        }

        internal bool HasUser => currentUser != null;
    }

    /// <summary>
    /// 炮管转到背后（90°~270°）时把机枪本体和炮管水平翻转绘制，避免"倒挂"；
    /// 物品被背在身上（在背包里）时隐藏机枪本体。
    /// 每次绘制用 Harmony 的 __state 暂存贴图（旧版用 static 字段暂存，多台机枪同时绘制会串）。
    /// 由 WeaponAttachmentsPlugin 统一 PatchAll / UnpatchSelf。
    /// </summary>
    [HarmonyPatch(typeof(Turret), nameof(Turret.Draw))]
    internal static class ManualTurretDrawPatch
    {
        private static readonly AccessTools.FieldRef<Turret, Sprite> RailRef = ManualTurret.FieldRef<Sprite>("railSprite");
        private static readonly AccessTools.FieldRef<Turret, Sprite> RailBrokenRef = ManualTurret.FieldRef<Sprite>("railSpriteBroken");
        private static readonly AccessTools.FieldRef<Turret, Sprite> BarrelRef = ManualTurret.FieldRef<Sprite>("barrelSprite");
        private static readonly AccessTools.FieldRef<Turret, Sprite> BarrelBrokenRef = ManualTurret.FieldRef<Sprite>("barrelSpriteBroken");
        private static bool Available => RailRef != null && RailBrokenRef != null && BarrelRef != null && BarrelBrokenRef != null;

        internal struct Saved
        {
            public bool Active;
            public Sprite Rail, RailBroken, Barrel, BarrelBroken;
        }

        private static Saved Hide(Turret turret)
        {
            var saved = new Saved
            {
                Active = true,
                Rail = RailRef(turret), RailBroken = RailBrokenRef(turret),
                Barrel = BarrelRef(turret), BarrelBroken = BarrelBrokenRef(turret)
            };
            RailRef(turret) = null; RailBrokenRef(turret) = null;
            BarrelRef(turret) = null; BarrelBrokenRef(turret) = null;
            return saved;
        }

        static void Prefix(Turret __instance, SpriteBatch spriteBatch, Color? overrideColor, out Saved __state)
        {
            __state = default;
            if (!Available || __instance?.Item == null) { return; }
            var manual = __instance.Item.GetComponent<ManualTurret>();
            if (manual == null) { return; }

            if (__instance.Item.ParentInventory != null)
            {
                __state = Hide(__instance);
                return;
            }
            if (!manual.HasUser) { return; }

            float rotation = __instance.BarrelRotation;
            float degrees = MathHelper.ToDegrees(MathUtils.WrapAngleTwoPi(rotation));
            if (degrees <= 90f || degrees >= 270f) { return; }

            __state = Hide(__instance);
            if (__state.Rail == null && __state.Barrel == null) { return; }

            Item item = __instance.Item;
            if (item.Sprite == null) { return; }
            bool broken = item.Condition <= 0f;
            Sprite rail = broken && __state.RailBroken != null ? __state.RailBroken : __state.Rail;
            Sprite barrel = broken && __state.BarrelBroken != null ? __state.BarrelBroken : __state.Barrel;
            Vector2 drawPos = __instance.GetDrawPos();
            Color color = overrideColor ?? item.SpriteColor;

            rail?.Draw(spriteBatch, drawPos, color, rotation + MathHelper.PiOver2, item.Scale,
                SpriteEffects.FlipHorizontally, item.SpriteDepth + (rail.Depth - item.Sprite.Depth));
            barrel?.Draw(spriteBatch, drawPos - __instance.GetRecoilOffset() * item.Scale, color, rotation + MathHelper.PiOver2, item.Scale,
                SpriteEffects.FlipHorizontally, item.SpriteDepth + (barrel.Depth - item.Sprite.Depth));
        }

        // 用 Finalizer 而不是 Postfix：原版 Draw 抛异常时也一定把贴图还回去
        static Exception Finalizer(Turret __instance, Saved __state, Exception __exception)
        {
            if (__state.Active)
            {
                RailRef(__instance) = __state.Rail; RailBrokenRef(__instance) = __state.RailBroken;
                BarrelRef(__instance) = __state.Barrel; BarrelBrokenRef(__instance) = __state.BarrelBroken;
            }
            return __exception;
        }
    }
}
