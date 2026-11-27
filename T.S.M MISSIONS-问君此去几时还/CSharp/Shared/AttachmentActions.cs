using System;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;

namespace TSM.WeaponAttachments
{
    internal static class AttachmentActions
    {
        internal const string Braced = "tsm_mounts_grip_buff";
        internal const string RecoilGrip = "tsm_grip_rk1_buff";

        internal static bool HasRule(Item item, Character shooter, string rule)
        {
            if (item?.GetComponent<RangedWeapon>() is not { } weapon)
            {
                return false;
            }
            if (shooter == null && AttachmentData.CurrentWeapon == weapon)
            {
                shooter = AttachmentData.CurrentUser;
            }
            shooter ??= item.GetRootInventoryOwner() as Character;
            return shooter != null && AttachmentData.Get(weapon, shooter)?.Active.ContainsKey(rule) == true;
        }

        internal static Item FindWeapon(ISerializableEntity target)
        {
            var item = target as Item ?? (target as ItemComponent)?.Item;
            while (item != null)
            {
                if (item.GetComponent<RangedWeapon>() != null)
                {
                    return item;
                }
                item = item.ParentInventory?.Owner as Item;
            }
            return null;
        }
    }

    // Only resolve explicit TSM weapon conditions. Ordinary property and affliction
    // comparisons run through the engine unchanged, including other mods' effects.
    [HarmonyPatch(typeof(PropertyConditional), "MatchesDirect")]
    internal static class AttachmentConditionPatch
    {
        private const string PrefixText = "tsmattachment_";

        static bool Prefix(PropertyConditional __instance, ISerializableEntity target, ref bool __result)
        {
            string attribute = __instance.AttributeName.Value;
            if (attribute == "recoilstabilized" && target is Character shooter &&
                AttachmentData.CurrentUser == shooter && __instance.FloatValue is float threshold &&
                AttachmentActions.HasRule(AttachmentData.CurrentWeapon?.Item, shooter, AttachmentActions.Braced))
            {
                __result = PropertyConditional.CompareFloat(1f, threshold, __instance.ComparisonOperator);
                return false;
            }
            if (!attribute.StartsWith(PrefixText, StringComparison.Ordinal))
            {
                return true;
            }
            var weapon = AttachmentActions.FindWeapon(target);
            // A mixed "This,Character" effect also supplies the character. Only the
            // weapon may match, so a second target cannot make the negative branch pass.
            __result = weapon != null && __instance.FloatValue.HasValue &&
                PropertyConditional.CompareFloat(
                    AttachmentActions.HasRule(weapon, null, attribute.Substring(PrefixText.Length)) ? 1 : 0,
                    __instance.FloatValue.Value, __instance.ComparisonOperator);
            return false;
        }
    }

    [HarmonyPatch(typeof(Propulsion), nameof(Propulsion.Use))]
    internal static class AttachmentRecoilPatch
    {
        static void Prefix(Propulsion __instance, Character character, out float? __state)
        {
            __state = null;
            if (__instance.Force >= 0 || character == null)
            {
                return;
            }
            if (!AttachmentActions.HasRule(__instance.Item, character, AttachmentActions.Braced) &&
                (!__instance.Item.HasTag("tsm_rk1_recoil_weapon".ToIdentifier()) ||
                 !AttachmentActions.HasRule(__instance.Item, character, AttachmentActions.RecoilGrip)))
            {
                return;
            }
            __state = __instance.Force;
            __instance.Force = 0;
        }

        static Exception Finalizer(Propulsion __instance, float? __state, Exception __exception)
        {
            if (__state.HasValue)
            {
                __instance.Force = __state.Value;
            }
            return __exception;
        }
    }
}
