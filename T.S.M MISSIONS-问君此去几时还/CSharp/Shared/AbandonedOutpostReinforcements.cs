using System;
using System.Collections.Generic;
using Barotrauma.LuaCs;
using HarmonyLib;

namespace Barotrauma.TSM
{
    // SpawnAction tags belong to one event instance. Only collect hostiles from
    // the registered events of this mission, never all neutral humans in a level.
    public sealed class AbandonedOutpostReinforcementsPlugin : global::TSM.Runtime.IRuntimeModule
    {
        private Harmony harmony;

        private sealed class ReinforcementEvents
        {
            public readonly string Root;
            public readonly HashSet<string> Spawners;

            public ReinforcementEvents(string root, params string[] children)
            {
                Root = root;
                Spawners = new HashSet<string>(children, StringComparer.OrdinalIgnoreCase) { root };
            }
        }

        // 只列会生成角色的事件。不等待音乐、增益等可能长期循环的辅助事件。
        // 后续 XML 若增加新的生成子事件，也应在这里登记。
        private static readonly Dictionary<string, ReinforcementEvents> Reinforcements =
            new Dictionary<string, ReinforcementEvents>(StringComparer.OrdinalIgnoreCase)
            {
                ["tsm_combat_beowulf"] = new ReinforcementEvents("tsm_beowulf",
                    "tsm_beowulf_spawn_enemy_1", "tsm_beowulf_spawn_enemy_14",
                    "tsm_beowulf_spawn_enemy_23", "tsm_beowulf_spawn_enemy_30", "tsm_beowulf_qrf_spawn"),
                ["tsm_combat_occupation"] = new ReinforcementEvents("tsm_occupation", "tsm_occupation_qjbd_spawn"),
                ["tsm_combat_yehuo"] = new ReinforcementEvents("tsm_yehuo", "tsm_yehuo_warhammer_spawn"),
                ["tsm_combat_Anonymous"] = new ReinforcementEvents("tsm_Anonymous"),
                ["tsm_combat_coalition"] = new ReinforcementEvents("tsm_zfz"),
                ["tsm_combat_separatists"] = new ReinforcementEvents("tsm_slqz"),
                ["tsm_combat_crosstalk"] = new ReinforcementEvents("tsm_crosstalk"),
                ["tsm_combat_aria"] = new ReinforcementEvents("tsm_aria"),
                ["tsm_combat_advisers"] = new ReinforcementEvents("tsm_advisers", "tsm_advisers_spawn"),
                ["tsm_combat_adventists"] = new ReinforcementEvents("tsm_dyqd"),
                ["abandonedoutpostrescue2"] = new ReinforcementEvents("tsm_hiredgun_1"),
                ["abandonedoutpostrescue3"] = new ReinforcementEvents("tsm_hiredgun_2")
            };

        private static readonly AccessTools.FieldRef<AbandonedOutpostMission, HashSet<Character>> RequireKill =
            AccessTools.FieldRefAccess<AbandonedOutpostMission, HashSet<Character>>("requireKill");
        private static readonly Identifier ReinforcementTag = "tsm_mission_reinforcement".ToIdentifier();

        public void Initialize() { }

        public void PreInitPatching()
        {
            harmony = new Harmony("tsm.abandonedoutpost.reinforcements");
            // A network client only receives the original mission roster. Its local
            // update must not predict completion. Leave ClientRead/ClientReadInitial alone.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AbandonedOutpostMission), "UpdateMissionSpecific"),
                prefix: new HarmonyMethod(typeof(AbandonedOutpostReinforcementsPlugin), nameof(UpdatePrefix)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AbandonedOutpostMission), "EndMissionSpecific"),
                postfix: new HarmonyMethod(typeof(AbandonedOutpostReinforcementsPlugin), nameof(EndPostfix)));
            // 在状态真正改变前拦截，避免先弹完成/接管提示再撤回状态。
            // 不跳过整段任务更新，因此人质死亡等失败判定仍能正常执行。
            harmony.Patch(AccessTools.DeclaredPropertySetter(typeof(Mission), nameof(Mission.State)),
                prefix: new HarmonyMethod(typeof(AbandonedOutpostReinforcementsPlugin), nameof(StatePrefix)));
        }

        public void OnLoadCompleted() { }

        public void Dispose()
        {
            harmony?.UnpatchSelf();
        }

        private static bool IsTsmMission(Mission mission) =>
            mission.Prefab?.ContentPackage?.Name is string name && name.Contains("T.S.M");

        private static bool IsNetworkClient =>
            GameMain.NetworkMember != null && GameMain.NetworkMember.IsClient;

        private static bool IsTracked(AbandonedOutpostMission mission) =>
            IsTsmMission(mission) && Reinforcements.ContainsKey(mission.Prefab.Identifier.ToString()) &&
            GameMain.GameSession?.GameMode is CampaignMode;

        public static bool UpdatePrefix(AbandonedOutpostMission __instance) =>
            !IsNetworkClient || !IsTracked(__instance);

        public static void EndPostfix(AbandonedOutpostMission __instance, bool __0)
        {
            if (IsNetworkClient || !IsTracked(__instance)) { return; }
            Console.WriteLine($"[TSM Outpost] {__instance.Prefab.Identifier} state={__instance.State} " +
                $"completed={__0} forcedFailure={__instance.ForceFailure}");
        }

        // Only native mission targets and explicitly tagged spawns are mandatory.
        // Never use current team, position, unconsciousness or handcuffs as proof of death.
        private static bool CanComplete(AbandonedOutpostMission mission, ReinforcementEvents events)
        {
            var manager = GameMain.GameSession?.EventManager;
            if (manager == null || mission.ForceFailure) { return false; }
            foreach (var target in RequireKill(mission))
            {
                if (!target.IsDead) { return false; }
            }

            bool rootFinished = false;
            bool Ready(Event ev)
            {
                if (ev.Prefab?.ContentPackage != mission.Prefab.ContentPackage) { return true; }
                string id = ev.Prefab.Identifier.ToString();
                if (!events.Spawners.Contains(id)) { return true; }
                if (!ev.IsFinished || !(ev is ScriptedEvent script)) { return false; }
                if (string.Equals(id, events.Root, StringComparison.OrdinalIgnoreCase)) { rootFinished = true; }
                if (script.Targets.TryGetValue(ReinforcementTag, out var targets))
                {
                    foreach (var entity in targets)
                    {
                        if (entity is Character c && !c.IsDead) { return false; }
                    }
                }
                return true;
            }

            // Repeated waves share a prefab but own separate target lists.
            foreach (var ev in manager.ActiveEvents) { if (!Ready(ev)) { return false; } }
            foreach (var ev in manager.FinishedEvents) { if (!Ready(ev)) { return false; } }
            foreach (var ev in manager.QueuedEvents)
            {
                if (ev.Prefab?.ContentPackage == mission.Prefab.ContentPackage &&
                    events.Spawners.Contains(ev.Prefab.Identifier.ToString())) { return false; }
            }
            return rootFinished;
        }

        public static bool StatePrefix(Mission __instance, int value)
        {
            if (value != 1 || !(__instance is AbandonedOutpostMission mission) ||
                mission.State != 0 || IsNetworkClient || !IsTsmMission(mission) ||
                !(GameMain.GameSession?.GameMode is CampaignMode)) { return true; }

            return !Reinforcements.TryGetValue(mission.Prefab.Identifier.ToString(), out var events)
                || CanComplete(mission, events);
        }
    }
}
