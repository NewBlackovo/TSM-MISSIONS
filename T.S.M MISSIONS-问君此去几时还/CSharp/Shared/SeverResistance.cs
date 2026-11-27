using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Barotrauma;
using HarmonyLib;

namespace TSM.WeaponAttachments
{
    /// <summary>
    /// 护甲断肢抗性。在护甲的 Wearable / TsmScalingWearable 元素里写：
    ///   &lt;TSMSeverResistance value="0.8" /&gt;                                  全身断肢概率 ×0.2
    ///   &lt;TSMSeverResistance value="0.5" limbs="LeftForearm,RightForearm" /&gt;   只保护小臂
    /// value：0~1，1 = 完全免疫被伤害打断。limbs 不写 = 全身；写法同原版 LimbType。
    /// 多件护甲按乘法叠加：0.5 和 0.5 合计 0.75，永远不会超过 1。只有穿在装备栏里才生效，放在背包里不算。
    ///
    /// 只影响"活人被伤害打断"：截肢手术、脚本/状态效果断肢、尸体都不受影响。
    /// 断肢判定本来就只在服务端（或单机）进行，结果由原版同步给客户端，所以这里不需要额外的网络同步。
    /// 由 WeaponAttachmentsPlugin 统一 PatchAll / UnpatchSelf。
    /// </summary>
    internal static class SeverResistance
    {
        private const string ElementName = "TSMSeverResistance";

        private sealed class Entry
        {
            public float Value;
            public HashSet<LimbType> Limbs; // null = 全身
        }

        // 以 ItemPrefab 为键：每种物品只解析一次 XML；内容重载后旧 prefab 被回收，缓存跟着失效。
        private static readonly ConditionalWeakTable<ItemPrefab, Entry[]> cache = new();
        private static readonly Entry[] None = Array.Empty<Entry>();

        private static Entry[] Parse(ItemPrefab prefab)
        {
            if (prefab?.ConfigElement == null)
            {
                return None;
            }
            List<Entry> list = null;
            foreach (var element in prefab.ConfigElement.Descendants())
            {
                if (!element.Name.LocalName.Equals(ElementName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                float value = Math.Clamp(element.GetAttributeFloat("value", 0f), 0f, 1f);
                if (value <= 0f)
                {
                    continue;
                }
                HashSet<LimbType> limbs = null;
                string text = element.GetAttributeString("limbs", "");
                if (!string.IsNullOrWhiteSpace(text))
                {
                    limbs = new HashSet<LimbType>();
                    foreach (string part in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (Enum.TryParse(part, true, out LimbType limb))
                        {
                            limbs.Add(limb);
                        }
                        else
                        {
                            DebugConsole.AddWarning($"[TSM断肢抗性] {prefab.Identifier}: 未知的肢体类型 \"{part}\"");
                        }
                    }
                    if (limbs.Count == 0)
                    {
                        continue;
                    }
                }
                (list ??= new List<Entry>()).Add(new Entry { Value = value, Limbs = limbs });
            }
            return list?.ToArray() ?? None;
        }

        /// <summary>角色身上穿着的装备对这个肢体的合计断肢抗性（0~1）。</summary>
        public static float Get(Character character, LimbType limb)
        {
            if (character?.Inventory == null)
            {
                return 0f;
            }
            float keep = 1f;
            foreach (Item item in character.Inventory.AllItems)
            {
                if (item == null || item.Removed)
                {
                    continue;
                }
                Entry[] entries = cache.GetValue(item.Prefab, Parse);
                if (entries.Length == 0 || !character.HasEquippedItem(item))
                {
                    continue;
                }
                foreach (Entry entry in entries)
                {
                    if (entry.Limbs == null || entry.Limbs.Contains(limb))
                    {
                        keep *= 1f - entry.Value;
                    }
                }
            }
            return 1f - keep;
        }
    }

    /// <summary>新版所有"被伤害打断"的断肢（子弹、近战、爆炸）都会经过 Character.TrySeverLimbJoints。</summary>
    [HarmonyPatch(typeof(Character), nameof(Character.TrySeverLimbJoints))]
    internal static class SeverResistancePatch
    {
        private static void Prefix(Character __instance, Limb targetLimb, ref float severLimbsProbability, bool causedByDamage)
        {
            if (!causedByDamage || severLimbsProbability <= 0f || targetLimb == null)
            {
                return;
            }
            if (__instance == null || __instance.IsDead)
            {
                return;
            }
            // 客户端上引擎会直接返回，不必计算
            if (GameMain.NetworkMember?.IsClient == true)
            {
                return;
            }
            float resist = SeverResistance.Get(__instance, targetLimb.type);
            if (resist > 0f)
            {
                severLimbsProbability *= 1f - resist;
            }
        }
    }
}
