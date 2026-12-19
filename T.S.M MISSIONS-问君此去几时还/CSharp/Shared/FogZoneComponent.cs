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
    /// 感染区。物品放在艇内就是区域中心，编辑器里可像 Hull 一样拖拽改大小（resizehorizontal/resizevertical）。
    /// 物品本身 hiddeningame：游戏里完全不可见，没有任何视觉特效。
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

    public sealed class FogVeilPlugin : global::TSM.Runtime.IRuntimeModule
    {
        private Harmony harmony;

        public void PreInitPatching()
        {
            harmony = new Harmony("TSMFogVeil.Shared");
            harmony.PatchAll(typeof(FogVeilDamage));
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

