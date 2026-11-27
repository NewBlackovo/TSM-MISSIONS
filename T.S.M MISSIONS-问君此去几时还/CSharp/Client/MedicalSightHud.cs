using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;

namespace TSM.WeaponAttachments
{
    // 原 XML 只把 ShowTexts 打开，不会在 RequiredItem 不再满足时自动恢复。
    // 用当前直接容器内容决定显示状态，首次查询也能清理旧实例上的残留 true。
    internal static class MedicalSightHud
    {
        private static readonly Identifier Hamr = "tsm_sight_hamr".ToIdentifier();
        private static ConditionalWeakTable<StatusHUD, State> states = new();
        private static readonly Dictionary<ItemPrefab, bool> managedPrefabs = new();

        private sealed class State
        {
            public bool Managed, Dirty = true, HasMedicalSight;
        }

        public static void Reset()
        {
            states = new();
            managedPrefabs.Clear();
        }

        private static State Create(StatusHUD hud)
        {
            return new State { Managed = IsManaged(hud.Item?.Prefab) };
        }

        private static bool IsManaged(ItemPrefab prefab)
        {
            if (prefab == null)
            {
                return false;
            }
            if (managedPrefabs.TryGetValue(prefab, out bool managed))
            {
                return managed;
            }
            var root = prefab.ConfigElement;
            if (root == null)
            {
                return managedPrefabs[prefab] = false;
            }
            bool ranged = false, compatible = false;
            bool defaultShowTexts = true;
            int hudCount = 0;
            foreach (var child in root.Elements())
            {
                ranged |= child.Name.LocalName.Equals("RangedWeapon", StringComparison.OrdinalIgnoreCase);
            }
            foreach (var node in root.Descendants())
            {
                if (node.Name.LocalName.Equals("StatusHUD", StringComparison.OrdinalIgnoreCase))
                {
                    hudCount++;
                    // 读 prefab 默认值，不能把已经污染的实例值误当成原值。
                    defaultShowTexts = node.GetAttributeBool("showtexts", true);
                }
                else if (node.Name.LocalName.Equals("Containable", StringComparison.OrdinalIgnoreCase))
                {
                    foreach (string id in node.GetAttributeString("items", "").Split(','))
                    {
                        if (id.Trim().Equals(Hamr.Value, StringComparison.OrdinalIgnoreCase))
                        {
                            compatible = true;
                        }
                    }
                }
            }
            // 只管理支持 HAMR、默认没有医疗文本的枪，不影响医疗仪/头盔或内置显示仪。
            return managedPrefabs[prefab] = ranged && compatible && hudCount == 1 && !defaultShowTexts;
        }

        public static void Reconcile(StatusHUD hud)
        {
            if (hud?.Item == null || hud.Item.Removed)
            {
                return;
            }
            State state = states.GetValue(hud, Create);
            if (!state.Managed)
            {
                return;
            }
            if (state.Dirty)
            {
                state.HasMedicalSight = false;
                foreach (ItemContainer container in hud.Item.GetComponents<ItemContainer>())
                {
                    foreach (Item child in container.Inventory.AllItems)
                    {
                        if (!child.Removed && child.Prefab.Identifier == Hamr)
                        {
                            state.HasMedicalSight = true;
                            break;
                        }
                    }
                    if (state.HasMedicalSight)
                    {
                        break;
                    }
                }
                state.Dirty = false;
            }
            // 每次使用前赋确定值，防止旧状态写入/其他更新顺序重新留下 true。
            hud.ShowTexts = state.HasMedicalSight;
        }

        public static void ContentsChanged(Item weapon)
        {
            if (weapon == null || weapon.Removed)
            {
                return;
            }
            foreach (StatusHUD hud in weapon.GetComponents<StatusHUD>())
            {
                State state = states.GetValue(hud, Create);
                state.Dirty = true;
                Reconcile(hud);
            }
        }
    }

    [HarmonyPatch(typeof(StatusHUD), "Update")]
    internal static class MedicalSightUpdatePatch
    {
        static void Prefix(StatusHUD __instance)
        {
            MedicalSightHud.Reconcile(__instance);
        }
    }

    [HarmonyPatch(typeof(StatusHUD), "DrawHUD")]
    internal static class MedicalSightDrawPatch
    {
        static void Prefix(StatusHUD __instance)
        {
            MedicalSightHud.Reconcile(__instance);
        }
    }
}
