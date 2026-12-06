using System;
using System.Collections.Generic;
using Barotrauma.LuaCs;
using HarmonyLib;

namespace Barotrauma.TSM
{
    /// <summary>
    /// 废弃站点任务（AbandonedOutpostMission / OutpostDestroyMission）只把任务 XML 里标了
    /// requirekill 的敌人算作目标，TSM 事件后来刷出来的增援不在名单里。于是第一波敌人一死，
    /// 任务就进入「目标完成」状态；Home &amp; Harbor DLC 会在这一刻弹出接管站点的提示，
    /// 一接管，站点里还活着的增援就全部变成友军。
    ///
    /// 这里在 TSM 自己的废弃站点任务尚未完成时，把当前活着的敌对人类（TeamID None，
    /// 包括事件刷出的增援）补进 requireKill。对于配置了增援的任务，还要等待主事件和
    /// 所有生成子事件结束（包括仍在队列里的事件），才能从状态 0 进入状态 1。
    /// “全部生成”的标记直接来自本回合事件实例，不使用会跨回合残留的战役数据。
    /// 敌人被击杀或被铐回主潜艇、反应堆被摧毁等条件仍由原版判断。
    /// 只作用于 TSM 包里的任务，原版和其他 mod 的任务不受影响。
    /// </summary>
    public sealed class AbandonedOutpostReinforcementsPlugin : IAssemblyPlugin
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
        private static readonly AccessTools.FieldRef<AbandonedOutpostMission, HashSet<Character>> RequireRescue =
            AccessTools.FieldRefAccess<AbandonedOutpostMission, HashSet<Character>>("requireRescue");

        public void Initialize() { }

        public void PreInitPatching()
        {
            harmony = new Harmony("tsm.abandonedoutpost.reinforcements");
            harmony.Patch(AccessTools.Method(typeof(AbandonedOutpostMission), "UpdateMissionSpecific"),
                prefix: new HarmonyMethod(typeof(AbandonedOutpostReinforcementsPlugin), nameof(UpdatePrefix)));
            // 在状态真正改变前拦截，避免先弹完成/接管提示再撤回状态。
            // 不跳过整段任务更新，因此人质死亡等失败判定仍能正常执行。
            harmony.Patch(AccessTools.PropertySetter(typeof(AbandonedOutpostMission), nameof(Mission.State)),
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

        private static bool HaveReinforcementsFinishedSpawning(Mission mission, ReinforcementEvents events)
        {
            var manager = GameMain.GameSession?.EventManager;
            if (manager == null) { return false; }

            bool rootFinished = false;
            foreach (var ev in manager.ActiveEvents)
            {
                if (ev.Prefab?.ContentPackage != mission.Prefab.ContentPackage) { continue; }
                string id = ev.Prefab.Identifier.ToString();
                if (!events.Spawners.Contains(id)) { continue; }
                if (!ev.IsFinished) { return false; }
                if (string.Equals(id, events.Root, StringComparison.OrdinalIgnoreCase)) { rootFinished = true; }
            }

            // 兼容已完成事件被移出活动列表的情况。
            foreach (var ev in manager.FinishedEvents)
            {
                if (ev.IsFinished && ev.Prefab?.ContentPackage == mission.Prefab.ContentPackage &&
                    string.Equals(ev.Prefab.Identifier.ToString(), events.Root, StringComparison.OrdinalIgnoreCase))
                {
                    rootFinished = true;
                }
            }

            // 主事件可能已经结束，但最后一波的子事件还没从队列进入活动列表。
            foreach (var ev in manager.QueuedEvents)
            {
                if (ev.Prefab?.ContentPackage == mission.Prefab.ContentPackage &&
                    events.Spawners.Contains(ev.Prefab.Identifier.ToString())) { return false; }
            }

            // 主事件尚未启动也返回 false，覆盖任务起始的 5 秒延迟。
            return rootFinished;
        }

        public static bool StatePrefix(Mission __instance, int value)
        {
            if (IsNetworkClient || !(__instance is AbandonedOutpostMission) ||
                __instance.State != 0 || value != 1 || !IsTsmMission(__instance) ||
                !(GameMain.GameSession?.GameMode is CampaignMode)) { return true; }

            if (!Reinforcements.TryGetValue(__instance.Prefab.Identifier.ToString(), out var events)) { return true; }
            return HaveReinforcementsFinishedSpawning(__instance, events);
        }

        public static void UpdatePrefix(AbandonedOutpostMission __instance)
        {
            try
            {
                if (IsNetworkClient || __instance.State != 0 || !IsTsmMission(__instance)) { return; }
                var requireKill = RequireKill(__instance);
                var requireRescue = RequireRescue(__instance);
                if (requireKill == null) { return; }

                foreach (Character c in Character.CharacterList)
                {
                    if (c == null || c.Removed || c.IsDead || !c.IsHuman) { continue; }
                    if (c.TeamID != CharacterTeamType.None) { continue; }
                    if (requireRescue != null && requireRescue.Contains(c)) { continue; }
                    // 已被铐住并带回我方潜艇的，原版也视为解决
                    if (c.LockHands && c.Submarine == Submarine.MainSub) { continue; }
                    // 只算站点、我方潜艇或开阔水域里的人；别的潜艇（例如路过的海盗船）不算
                    if (c.Submarine != null && c.Submarine != Level.Loaded?.StartOutpost && c.Submarine.Info?.Type != SubmarineType.Player) { continue; }
                    requireKill.Add(c);
                }
            }
            catch (Exception e)
            {
                DebugConsole.AddWarning("[TSM] 废弃站点增援计入任务目标时出错：" + e.Message);
            }
        }
    }
}
