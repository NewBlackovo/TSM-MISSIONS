using System;
using Barotrauma;
using Barotrauma.LuaCs;

namespace TSM.Runtime
{
    // LuaCs injects services into this entry point only. Preserve its three
    // startup barriers across all modules, with component binding always first.
    public sealed partial class TsmPlugin : IAssemblyPlugin
    {
        public IPluginManagementService PluginService { get; set; }
        private readonly ModuleHost host = new((stage, error) =>
            LuaCsLogger.LogError($"[TSM] {stage} 加载或清理失败。{error}"));

        public TsmPlugin()
        {
            host.Add(() => new TsmComponents());
            host.Add(() => new EyiCombat());
            host.Add(() => new WendigoCombat { PluginService = () => PluginService });
            host.Add(() => new FogVeil.FogVeilPlugin());
            host.Add(() => new Quartermaster.Requisition());
            host.Add(() => new global::Barotrauma.TSM.AbandonedOutpostReinforcementsPlugin());
            host.Add(() => new global::Barotrauma.TSM.OutpostModuleOverlapPlugin());
            host.Add(() => new global::Barotrauma.TSM.MuzzleSmoke());
            RegisterLegacyFeed();
            host.Add(() => new WeaponAttachments.WeaponAttachmentsPlugin());
            // 服务端也需要定位模组目录，才能读取 Config/ButtstrokeWeapons.xml。
            host.Add(() => new WeaponAttachments.ButtstrokePlugin { PluginService = () => PluginService });
            host.Add(() => new global::WeaponMaster.WeaponMasterPlugin());
#if CLIENT
            host.Add(() => new Cloth.ClothPlugin { PluginService = () => PluginService });
            host.Add(() => new global::JiuzhouHint.JiuzhouHint());
            host.Add(() => new global::Barotrauma.TSM.TrialReloadMotion());
#endif
        }

        // Only the older magazine definitions ship this compatibility module.
        partial void RegisterLegacyFeed();

        public void PreInitPatching() => host.Prepare();
        public void Initialize() => host.Initialize();
        public void OnLoadCompleted()
        {
            host.Complete();
            LuaCsLogger.LogMessage($"[TSM] C# 模块 {host.Active}，生命周期异常 {host.Failures}。");
        }
        public void Dispose() => host.Dispose();
    }
}
