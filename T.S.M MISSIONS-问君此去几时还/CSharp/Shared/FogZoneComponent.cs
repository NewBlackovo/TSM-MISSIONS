using System;
using System.Collections.Generic;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace TSM.FogVeil
{
    /// <summary>
    /// 重度感染区。物品放在艇内就是区域中心，编辑器里可像 Hull 一样拖拽改大小（resizehorizontal/resizevertical）。
    /// 物品本身 hiddeningame：游戏里不可见；雾的视觉效果由客户端雾贴图单独绘制。
    /// </summary>
    public sealed class FogZoneComponent : ItemComponent
    {
        internal static readonly HashSet<FogZoneComponent> Zones = new();

        public FogZoneComponent(Item item, ContentXElement element) : base(item, element)
        {
            Zones.Add(this);
        }

        internal bool Contains(Vector2 point)
        {
            var area = item.WorldRect;
            // Barotrauma rectangles use the world Y coordinate of their top edge.
            return !item.Removed && point.X >= area.X && point.X <= area.Right &&
                point.Y <= area.Y && point.Y >= area.Y - area.Height;
        }
    }

    [HarmonyPatch(typeof(GameScreen), nameof(GameScreen.Update), new[] { typeof(double) })]
    internal static class FogVeilDamage
    {
        private const string AfflictionId = "tsm_radiation_exposure";
        private static double elapsed;
        private static bool reported;
        internal static void Reset()
        {
            elapsed = 0;
            reported = false;
        }

        private static void Postfix(double deltaTime)
        {
            if (GameMain.NetworkMember?.IsClient == true || deltaTime <= 0)
            {
                return;
            }
            elapsed += Math.Min(deltaTime, .5);
            if (elapsed < .25)
            {
                return;
            }
            float dt = (float)elapsed;
            elapsed = 0;
            try
            {
                var prefab = AfflictionPrefab.Prefabs.Find(p => p.Identifier.Value == AfflictionId);
                if (prefab == null)
                {
                    return;
                }
                FogZoneComponent.Zones.RemoveWhere(zone => zone.Item.Removed);
                foreach (var character in Character.CharacterList)
                {
                    if (character == null || character.Removed || character.IsDead || !character.IsHuman ||
                        character.CharacterHealth == null)
                    {
                        continue;
                    }
                    var existing = character.CharacterHealth.GetAffliction(AfflictionId);
                    bool exposed = false;
                    foreach (var zone in FogZoneComponent.Zones)
                    {
                        if (zone.Contains(character.WorldPosition))
                        {
                            exposed = true;
                            break;
                        }
                    }
                    if (exposed && !character.HasEquippedItem("tsm_helmet_respirator".ToIdentifier(), true, InvSlotType.Head))
                    {
                        if (existing == null)
                        {
                            character.CharacterHealth.ApplyAffliction(null, prefab.Instantiate(6 * dt));
                        }
                        else
                        {
                            existing.Strength = Math.Min(prefab.MaxStrength, existing.Strength + 6 * dt);
                        }
                    }
                    else if (existing != null)
                    {
                        existing.Strength = Math.Max(0, existing.Strength - 12 * dt);
                    }
                }
            }
            catch (Exception e)
            {
                if (!reported)
                {
                    DebugConsole.AddWarning("[FogVeil] 感染结算异常：" + e);
                    reported = true;
                }
            }
        }
    }

    /// <summary>
    /// 双端都要注册：客户端靠这个组件取区域参数，服务端靠它判感染。
    /// 只接管 TSM 自己的感染区：元素名 TSMFogZone，或旧写法 FogZoneComponent 且物品是 tsm_radiation_zone。
    /// 东方潜渊行动组也有一个同名的 FogZoneComponent 并用同样的方式拦截，
    /// 以前两边都按元素名 "FogZoneComponent" 接管所有物品，先挂补丁的一方会抢走另一方的感染区。
    /// </summary>
    [HarmonyPatch(typeof(ItemComponent), nameof(ItemComponent.Load),
        new[] { typeof(ContentXElement), typeof(Item), typeof(bool) })]
    internal static class FogZoneComponentPatch
    {
        private const string ElementName = "TSMFogZone";
        private const string LegacyElementName = "FogZoneComponent";
        private static readonly Identifier ZonePrefab = "tsm_radiation_zone".ToIdentifier();

        private static bool Prefix(ContentXElement element, Item item, ref ItemComponent __result)
        {
            try
            {
                string name = element.Name.ToString();
                bool ours = name.Equals(ElementName, StringComparison.OrdinalIgnoreCase) ||
                    (name.Equals(LegacyElementName, StringComparison.OrdinalIgnoreCase) && item?.Prefab?.Identifier == ZonePrefab);
                if (!ours)
                    return true;
                __result = new FogZoneComponent(item, element);
                return false;
            }
            catch
            {
                // 组件注册失败不能影响原版物品加载。
                return true;
            }
        }
    }

    public sealed class FogVeilPlugin : IAssemblyPlugin
    {
        private Harmony harmony;
        public IPluginManagementService PluginService
        {
            get; set;
        }

        public void PreInitPatching()
        {
            try
            {
                harmony = new Harmony("TSMFogVeil.Shared");
                harmony.PatchAll(typeof(FogZoneComponentPatch));
                harmony.PatchAll(typeof(FogVeilDamage));
            }
            catch (Exception e)
            {
                // 只记警告：任何一个模组的插件初始化异常都不该拖垮整个 LuaCs 加载序列。
                DebugConsole.AddWarning("[FogVeil] 感染区组件注册失败，按无感染处理：" + e.Message);
            }
        }

        public void OnLoadCompleted()
        {
        }
        public void Initialize()
        {
        }

        public void Dispose()
        {
            harmony?.UnpatchSelf();
            harmony = null;
            FogVeilDamage.Reset();
            FogZoneComponent.Zones.Clear();
        }
    }
}

