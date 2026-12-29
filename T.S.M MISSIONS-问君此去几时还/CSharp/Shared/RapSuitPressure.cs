using System.Collections.Generic;
using Barotrauma;
using HarmonyLib;

namespace Tsm.rap
{
    /// <summary>
    /// 暴乱挺进者（tsm_rap_suit）水压免疫。
    ///
    /// 默认：穿着该护甲时，任何地方都免疫水压伤害（水下、hull 内都算）。
    /// 如果要恢复成“只有 hull 内才免疫”，把下面的 RequireHull 改成 true 即可。
    ///
    /// 安装：本文件放在 CSharp/shared/，重启游戏。
    /// 调试：游戏里按 F3，输入 rapsuit，会打印识别状态。
    /// </summary>
    internal static class RapSuitPressure
    {
        // true  = 只在 hull 内免疫
        // false = 任何地方都免疫（默认，避免“下水测试又掉血”）
        private const bool RequireHull = true;

        private static readonly Identifier SuitId = "tsm_rap_suit".ToIdentifier();
        private static readonly HashSet<Character> logged = new HashSet<Character>();
        private static bool commandRegistered;

        // 本功能自己声明要挂的补丁，由 WeaponAttachmentsPlugin 的显式清单引用。
        internal static readonly System.Type[] PatchTypes =
        {
            typeof(HullPressurePatch),
            typeof(RegisterCommandPatch)
        };

        private static bool IsWearingSuit(Character character)
        {
            if (character?.Inventory == null)
                return false;

            // 优先直接查“外衣”栏位
            Item worn = character.Inventory.GetItemInLimbSlot(InvSlotType.OuterClothes);
            if (worn?.Prefab != null && worn.Prefab.Identifier == SuitId)
                return true;

            // 兜底：遍历背包/装备里同 identifier 的已装备物品
            foreach (Item item in character.Inventory.AllItems)
            {
                if (item?.Prefab == null)
                    continue;
                if (item.Prefab.Identifier != SuitId)
                    continue;
                if (character.HasEquippedItem(item))
                    return true;
            }
            return false;
        }

        [HarmonyPatch(typeof(Character), nameof(Character.IsProtectedFromPressure), MethodType.Getter)]
        private static class HullPressurePatch
        {
            private static void Postfix(Character __instance, ref bool __result)
            {
                if (__result || __instance == null)
                    return;
                if (RequireHull && __instance.AnimController?.CurrentHull == null)
                    return;
                if (!IsWearingSuit(__instance))
                    return;

                __result = true;
                if (logged.Add(__instance))
                {
                    DebugConsole.AddWarning("[RapSuit] 暴乱挺进者水压免疫已生效");
                }
            }
        }

        /// <summary>
        /// 注册调试命令 rapsuit。
        /// 挂在 DebugConsole.ExecuteCommand 前缀上：执行任何控制台命令前都会先确保它已注册，
        /// 不依赖角色/回合是否已经生成（之前挂在 Character.Update 上，进游戏前输入会找不到）。
        /// </summary>
        [HarmonyPatch(typeof(DebugConsole), nameof(DebugConsole.ExecuteCommand), new[] { typeof(string) })]
        private static class RegisterCommandPatch
        {
            private static void Prefix() => EnsureCommand();
        }

        private static void EnsureCommand()
        {
            if (commandRegistered)
                return;
            commandRegistered = true;
            try
            {
                DebugConsole.Commands.Add(new DebugConsole.Command(
                    "rapsuit",
                    "查看暴乱挺进者水压免疫状态",
                    args =>
                    {
                        Character c = Character.Controlled;
                        if (c == null)
                        {
                            DebugConsole.AddWarning("[RapSuit] 当前没有受控角色");
                            return;
                        }
                        bool wears = IsWearingSuit(c);
                        bool inHull = c.AnimController?.CurrentHull != null;
                        DebugConsole.AddWarning(
                            $"[RapSuit] 穿着护甲={wears} hull内={inHull} 压力防护={c.PressureProtection:0.#} 受水压保护={c.IsProtectedFromPressure}");
                    }));
                DebugConsole.AddWarning("[RapSuit] 调试命令 rapsuit 已注册");
            }
            catch (System.Exception e)
            {
                DebugConsole.AddWarning($"[RapSuit] 注册调试命令失败: {e.Message}");
            }
        }
    }
}
