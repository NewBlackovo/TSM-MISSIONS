using System;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace TSM.WeaponAttachments
{
    [HarmonyPatch(typeof(CharacterHealth), "DrawHUD")]
    internal static class AttachmentThermalPatch
    {
        static void Postfix(CharacterHealth __instance, SpriteBatch spriteBatch)
        {
            if (__instance.Character != Character.Controlled)
            {
                return;
            }
            AttachmentData.Held(__instance.Character, out var right, out var left);
            float range = Math.Max(right?.ThermalRange ?? 0, left?.ThermalRange ?? 0);
            if (range <= 0)
            {
                return;
            }
            StatusHUD.DrawThermalOverlay(spriteBatch, __instance.Character, __instance.Character,
                new Color(180, 180, 180, 180), range, (float)Timing.TotalTimeUnpaused, showDeadCharacters: false);
        }
    }
    [HarmonyPatch(typeof(Character), "ControlLocalPlayer")]
    internal static class AttachmentZoomPatch
    {
        static void Postfix(Character __instance)
        {
            if (!PlayerInput.SecondaryMouseButtonHeld() || __instance.SelectedItem != null ||
                GameMain.GameSession == null || GameSession.IsTabMenuOpen || GUI.PauseMenuOpen ||
                GUI.KeyboardDispatcher.Subscriber != null || Screen.Selected?.Cam == null)
            {
                return;
            }
            AttachmentData.Held(__instance, out var right, out var left);
            var state = (left?.ZoomCap ?? 0) > (right?.ZoomCap ?? 0) ? left : right;
            if (state == null || state.ZoomCap <= 0)
            {
                return;
            }
            Screen.Selected.Cam.OffsetAmount = Math.Min(Screen.Selected.Cam.OffsetAmount * (1 + state.ZoomFactor), state.ZoomCap);
        }
    }
    // Keep wheel zoom local to one camera calculation. The finalizer also runs
    // on exceptions, so UI changes, death and unloading cannot leave a stale scale.
    [HarmonyPatch(typeof(Camera), nameof(Camera.MoveCamera))]
    internal static class SightWheelZoomPatch
    {
        static void Prefix(Camera __instance, bool allowZoom, bool allowInput,
            ref float ___globalZoomScale, out float? __state)
        {
            __state = null;
            var user = Character.Controlled;
            if (!allowZoom || !allowInput || user == null || user.Removed || user.IsDead ||
                user.SelectedItem != null || __instance.TargetPos == Vector2.Zero ||
                GameMain.GameSession == null || Screen.Selected != GameMain.GameScreen ||
                Screen.Selected?.Cam != __instance || GameSession.IsTabMenuOpen || GUI.PauseMenuOpen ||
                GUI.KeyboardDispatcher?.Subscriber != null) return;

            AttachmentData.Held(user, out var right, out var left);
            var state = SelectSight(right, left);
            if (state == null) return;
            int scroll = Character.IsMouseOnUI ? 0 : PlayerInput.ScrollWheelSpeed;
            float level = Adjust(state, scroll);
            if (level == 1f) return;
            __state = ___globalZoomScale;
            ___globalZoomScale *= level;
        }

        internal static AttachmentState SelectSight(AttachmentState right, AttachmentState left)
        {
            if (right?.WheelZoomKey == null) return left?.WheelZoomKey == null ? null : left;
            return left?.WheelZoomKey != null && left.ZoomCap > right.ZoomCap ? left : right;
        }

        internal static float Adjust(AttachmentState state, int scroll)
        {
            state.WheelZoomLevel = Math.Clamp(state.WheelZoomLevel + scroll / 1000f,
                state.WheelZoomMin, state.WheelZoomMax);
            return state.WheelZoomLevel;
        }

        static void Finalizer(ref float ___globalZoomScale, float? __state)
        {
            if (__state.HasValue) ___globalZoomScale = __state.Value;
        }
    }
}
