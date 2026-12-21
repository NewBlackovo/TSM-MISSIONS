using System;
using Barotrauma;
using HarmonyLib;

namespace TSM.WreckAmmo
{
    // 丘脑按装弹器兼容性随机选弹，不读 PreferredContainer。
    // 只补充沉船生成时的筛选，保留原版和其他模组传入的禁用条件。
    [HarmonyPatch(typeof(SubmarineTurretAI), "LoadTurret")]
    internal static class WreckAmmoPatch
    {
        private static readonly Identifier DongFeng = "tsm_df42g".ToIdentifier();

        static void Prefix(SubmarineTurretAI __instance, ref Func<ItemPrefab, bool> ammoFilter)
        {
            if (__instance is not WreckAI && __instance.Submarine?.Info?.Type != SubmarineType.Wreck)
                return;

            var previous = ammoFilter;
            ammoFilter = ammo => ammo.Identifier != DongFeng && (previous == null || previous(ammo));
        }
    }
}
