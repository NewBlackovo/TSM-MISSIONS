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
}
