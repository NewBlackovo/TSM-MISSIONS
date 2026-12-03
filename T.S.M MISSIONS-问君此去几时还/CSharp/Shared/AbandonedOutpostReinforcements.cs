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
    /// 包括事件刷出的增援）补进 requireKill。之后完成判定仍由原版逻辑负责：
    /// 在场的敌人全部被击杀（或被铐住带回我方潜艇）任务才完成，接管提示也随之推迟。
    /// 只作用于 TSM 包里的任务，原版和其他 mod 的任务不受影响。
    /// </summary>
    public sealed class AbandonedOutpostReinforcementsPlugin : IAssemblyPlugin
    {
        private Harmony harmony;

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
        }

        public void OnLoadCompleted() { }

        public void Dispose()
        {
            harmony?.UnpatchSelf();
        }

        private static bool IsTsmMission(Mission mission) =>
            mission.Prefab?.ContentPackage?.Name is string name && name.Contains("T.S.M");

        public static void UpdatePrefix(AbandonedOutpostMission __instance)
        {
            try
            {
                if (__instance.State != 0 || !IsTsmMission(__instance)) { return; }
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
