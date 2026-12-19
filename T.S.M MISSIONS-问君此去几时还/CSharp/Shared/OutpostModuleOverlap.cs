using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma.LuaCs;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace Barotrauma.TSM
{
    /// <summary>
    /// 1.15 起，站点生成器连「直接对接的两个模块」也用整个模块的外框矩形判重叠。
    /// TSM 军事站主模块左下角的舱室比对接口低，外框会罩住停靠模块，于是每次都判定重叠、
    /// 退回预制站点（"Failed to generate an outpost with a valid layout..."）。
    /// 这里只对两个都是 TSM 的、直接对接的模块，改成逐个舱室 / 墙体判重叠：
    /// 真正穿模的照样判重叠，只是外框误判不再算。
    /// 站点在服务端和客户端都会按同一种子各自生成，所以放在 Shared。
    /// </summary>
    public sealed class OutpostModuleOverlapPlugin : global::TSM.Runtime.IRuntimeModule
    {
        private Harmony harmony;

        public void Initialize() { }

        public void PreInitPatching()
        {
            harmony = new Harmony("tsm.outpost.module-overlap");
            harmony.Patch(AccessTools.Method(typeof(OutpostGenerator), nameof(OutpostGenerator.ModulesOverlap)),
                prefix: new HarmonyMethod(typeof(OutpostModuleOverlapPlugin), nameof(ModulesOverlapPrefix)));
        }

        public void OnLoadCompleted() { }

        public void Dispose()
        {
            harmony?.UnpatchSelf();
            tsmModuleFiles = null;
        }

        private static HashSet<string> tsmModuleFiles;

        private static bool IsTsmModule(SubmarineInfo info)
        {
            if (info?.FilePath == null) { return false; }
            if (tsmModuleFiles == null)
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var package in ContentPackageManager.EnabledPackages.All)
                {
                    if (!package.Name.Contains("T.S.M")) { continue; }
                    foreach (var file in package.GetFiles<OutpostModuleFile>())
                    {
                        set.Add(System.IO.Path.GetFullPath(file.Path.Value));
                    }
                }
                tsmModuleFiles = set;
            }
            return tsmModuleFiles.Contains(System.IO.Path.GetFullPath(info.FilePath));
        }

        private static Rectangle ToRect(MapEntity e, Vector2 offset)
        {
            Rectangle r = e.WorldRect;
            return new Rectangle((int)(r.X + offset.X), (int)(r.Y - r.Height + offset.Y), r.Width, r.Height);
        }

        public static bool ModulesOverlapPrefix(PlacedModule module1, PlacedModule module2, bool modulesAlreadyInPlace, ref bool __result)
        {
            try
            {
                bool attached = module1.PreviousModule == module2 || module2.PreviousModule == module1;
                if (!attached || !IsTsmModule(module1.Info) || !IsTsmModule(module2.Info)) { return true; }
                if (module1.Entities.Count == 0 || module2.Entities.Count == 0) { return true; }

                Vector2 Pos(PlacedModule m) => (modulesAlreadyInPlace ? m.PositionRelativeToSub : m.Offset) + m.TemporaryMoveOffset;
                Vector2 off1 = Pos(module1), off2 = Pos(module2);

                // 与原版相同的容差：舱室各缩 32，墙体各缩 16（相邻模块）
                List<Rectangle> Hulls(PlacedModule m, Vector2 off) =>
                    m.Entities.OfType<Hull>().Select(h => { var r = ToRect(h, off); r.Inflate(-32, -32); return r; }).ToList();
                List<Rectangle> Walls(PlacedModule m, Vector2 off) =>
                    m.Entities.OfType<Structure>().Where(s => s.HasBody).Select(s => { var r = ToRect(s, off); r.Inflate(-16, -16); return r; }).ToList();

                var hulls1 = Hulls(module1, off1);
                var hulls2 = Hulls(module2, off2);
                var walls1 = Walls(module1, off1);
                var walls2 = Walls(module2, off2);

                __result =
                    hulls1.Any(a => hulls2.Any(b => a.Intersects(b))) ||
                    hulls1.Any(a => walls2.Any(b => a.Intersects(b))) ||
                    hulls2.Any(a => walls1.Any(b => a.Intersects(b)));
                return false;
            }
            catch (Exception e)
            {
                DebugConsole.AddWarning("[TSM] 站点模块重叠检查出错，改用原版判定：" + e.Message);
                return true;
            }
        }
    }
}
