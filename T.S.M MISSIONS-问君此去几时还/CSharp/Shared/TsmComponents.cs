using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using Barotrauma.Networking;
using HarmonyLib;
using TSM.FogVeil;
using TSM.Quartermaster;
using ScaleSuit = TsmScalingWearable.Components.TsmScalingWearable;
using Tsmspace.Items;
using TsmTransmog.Components;

namespace TSM.Runtime
{
    // Native XML always reserves the slot. Use explicit constructors to avoid
    // per-round reflection discovery of LuaCs types and cross-mod name clashes.
    public sealed class TsmComponents : global::TSM.Runtime.IRuntimeModule
    {
        const string PatchId = "tsm.components.v1";
        static readonly HashSet<string> Failed = new();
        private sealed record Binding(string Role, string Legacy, Func<Item, ContentXElement, ItemComponent> Create)
        {
            public string Slot => Role == "scale" || Role == "transmog" ? "Wearable" : "ItemComponent";
            public bool Matches(ContentXElement xml) =>
                xml.NameAsIdentifier() == Slot && xml.GetAttributeString("tsmcomponent", "") == Role;
            public bool FormerName(ContentXElement xml) =>
                xml.NameAsIdentifier() == Legacy || (Role == "fog" && xml.NameAsIdentifier() == "fogzonecomponent");
        }

        static readonly Binding Suit = new("scale", "TsmScalingWearable", (item, xml) => new ScaleSuit(item, xml));
        static readonly Binding Transmog = new("transmog", "TsmTransmogWearable", (item, xml) => new TsmTransmogWearable(item, xml));
        static readonly Binding Terminal = new("shop", "TSMTerminal", (item, xml) => new TSMTerminal(item, xml));
        static readonly Dictionary<Identifier, Binding> Prefabs = new()
        {
            ["tsm_rap_suit".ToIdentifier()] = Suit,
            ["tsm_rz_3a".ToIdentifier()] = Suit,
            ["tsm_chris".ToIdentifier()] = Transmog,
            ["tsm_hxl".ToIdentifier()] = Transmog,
            ["tsm_lerentine".ToIdentifier()] = Transmog,
            ["tsm_lin".ToIdentifier()] = Transmog,
            ["tsm_mark".ToIdentifier()] = Transmog,
            ["tsm_pifu".ToIdentifier()] = Transmog,
            ["tsm_suger".ToIdentifier()] = Transmog,
            ["tsm_yan".ToIdentifier()] = Transmog,
            ["tsm_youmu".ToIdentifier()] = Transmog,
            ["tsmqm_terminal".ToIdentifier()] = Terminal,
            ["tsm_radiation_zone".ToIdentifier()] = new("fog", "TSMFogZone", (item, xml) => new FogZoneComponent(item, xml)),
            ["set_videoscreen".ToIdentifier()] = new("video", "VideoScreenComponent", (item, xml) => new VideoScreenComponent(item, xml))
        };

        Harmony harmony;
        static bool active;

        public void PreInitPatching()
        {
            active = false;
            Failed.Clear();
            harmony = new Harmony(PatchId);
            harmony.UnpatchSelf();
            var load = AccessTools.Method(typeof(ItemComponent), nameof(ItemComponent.Load),
                new[] { typeof(ContentXElement), typeof(Item), typeof(bool) });
            if (load == null) throw new MissingMethodException("TSM: ItemComponent.Load signature changed");
            harmony.Patch(load, prefix: new HarmonyMethod(typeof(TsmComponents), nameof(BeforeLoad)));
            active = true;
#if CLIENT
            TsmTransmogState.Enabled = false;
            try
            {
                var recreate = AccessTools.Method(typeof(Limb), nameof(Limb.RecreateSprites));
                if (recreate == null) throw new MissingMethodException("Limb.RecreateSprites");
                harmony.Patch(recreate, prefix: new HarmonyMethod(typeof(TsmTransmogState), nameof(TsmTransmogState.BeforeRecreate)));
                TsmTransmogState.Enabled = true;
            }
            catch (Exception e)
            {
                LuaCsLogger.LogError($"[TSM幻化] 无法监听外观重建，回退到原生穿戴。{e}");
            }
#endif
            // Keep the component factory available even if a later game update
            // changes the optional legacy save reader.
            try
            {
                var read = AccessTools.Method(typeof(Item), nameof(Item.Load), new[]
                {
                    typeof(ContentXElement), typeof(Submarine), typeof(IdRemap), typeof(bool), typeof(bool)
                });
                if (read == null) throw new MissingMethodException("Item.Load");
                harmony.Patch(read, prefix: new HarmonyMethod(typeof(TsmComponents), nameof(UpgradeSavedItem)));
            }
            catch (Exception e) { LuaCsLogger.LogError($"[TSM] 旧组件存档兼容未启用。{e}"); }
        }

        public void Initialize() { }

        public void OnLoadCompleted()
        {
            if (!active) return;
            int found = 0;
            foreach (var (id, binding) in Prefabs)
            {
                if (ItemPrefab.Prefabs.TryGet(id, out var prefab) &&
                    prefab.ConfigElement.Elements().Count(binding.Matches) == 1)
                    found++;
                else
                    LuaCsLogger.LogError("[TSM组件] " + id + " 的物品或组件配置不匹配，请检查两端覆盖包及重复模组。");
            }
            LuaCsLogger.LogMessage($"[TSM组件] 原生槽位检查 {found}/{Prefabs.Count}，构造失败 {Failed.Count}。");
            try { ScreenSync.Install(); }
            catch (Exception e) { LuaCsLogger.LogError($"[TSM] 屏幕同步不可用。{e}"); }
        }

        internal static bool IsShop(ContentXElement xml) => Terminal.FormerName(xml) || Terminal.Matches(xml);

        // Item.Load matches saved properties by XML tag. Translate only a legacy
        // TSM slot and only in a private copy, leaving the caller's map intact.
        static void UpgradeSavedItem(ref ContentXElement __0)
        {
            if (!active) return;
            var id = __0.GetAttributeIdentifier("identifier", Identifier.Empty);
            if (!Prefabs.TryGetValue(id, out var binding) ||
                !ItemPrefab.Prefabs.TryGet(id, out var prefab) ||
                !prefab.ConfigElement.Elements().Any(binding.Matches)) return;

            var nodes = __0.Elements().ToList();
            int index = nodes.FindIndex(binding.FormerName);
            if (index < 0 || nodes.Any(node => node.NameAsIdentifier() == binding.Slot)) return;
            XElement source = __0;
            var copy = new XElement(source);
            copy.Elements().ElementAt(index).Name = binding.Slot;
            // Preserve the campaign version used by vanilla property migration.
            var root = source.Document?.Root;
            if (root?.Name.LocalName.Equals("gamesession", StringComparison.OrdinalIgnoreCase) == true)
                _ = new XDocument(new XElement(root.Name, root.Attributes(), copy));
            __0 = new ContentXElement(__0.ContentPackage, copy);
        }

        static bool BeforeLoad(ContentXElement __0, Item __1, ref ItemComponent __result)
        {
            if (!active || __1?.Prefab == null || !Prefabs.TryGetValue(__1.Prefab.Identifier, out var binding)) return true;
            try
            {
                if (!binding.Matches(__0) && !binding.FormerName(__0)) return true;
#if CLIENT
                if (binding == Transmog && !TsmTransmogState.Enabled) return true;
#endif
                __result = binding.Create(__1, __0);
                return false;
            }
            catch (Exception e)
            {
                if (Failed.Add(__1.Prefab.Identifier.Value))
                    LuaCsLogger.LogError($"[TSM组件] {__1.Prefab.Identifier} / {__0.Name} 使用原生组件。{e}");
                return true;
            }
        }

        public void Dispose()
        {
            active = false;
#if CLIENT
            TsmTransmogState.Enabled = false;
            TsmTransmogState.RestoreAll();
#endif
            ScreenSync.Stop();
            harmony?.UnpatchSelf();
            harmony = null;
            Failed.Clear();
        }
    }

    // Screens no longer write native Item.ComponentState events. A peer without
    // the optional renderer still has the exact same non-serializable base slot.
    internal static class ScreenSync
    {
        static TsmSubscription subscription;
        static bool enabled;
        public static void Install()
        {
#if SERVER
            subscription = TsmNetwork.Listen(TsmChannels.ScreenRequest, Receive);
#else
            subscription = TsmNetwork.Listen(TsmChannels.ScreenState, Receive);
#endif
            enabled = subscription.Active;
        }
        public static void Stop()
        {
            enabled = false;
            subscription?.Dispose();
            subscription = null;
#if SERVER
            Limits.Clear();
#endif
        }

        static VideoScreenComponent ReadScreen(ref TsmPacketReader packet)
        {
            if (packet.RemainingBits < 24) return null;
            var item = Entity.FindEntityByID(packet.ReadUInt16()) as Item;
            if (item == null || item.Removed || item.Prefab.Identifier != "set_videoscreen") return null;
            return item.GetComponent<VideoScreenComponent>();
        }

#if SERVER
        static readonly Dictionary<byte, (double start, int count)> Limits = new();
        static void Receive(IReadMessage message, Client client)
        {
            if (client?.Connection == null || GameMain.GameSession?.IsRunning != true) return;
            var now = Timing.TotalTime;
            var key = client.SessionId;
            if (!Limits.TryGetValue(key, out var window) || now < window.start || now - window.start >= 1)
                window = (now, 0);
            if (++window.count > 32) return;
            Limits[key] = window;
            var packet = new TsmPacketReader(message, TsmChannels.ScreenRequest.Name);
            var screen = ReadScreen(ref packet);
            if (screen == null) return;
            byte bits = packet.ReadByte();
            packet.ExpectEnd();
            if (bits < 4 && client.Character != null && !client.Character.IsDead && screen.Item.CanClientAccess(client))
            {
                screen.ApplyState((bits & 1) != 0, (bits & 2) != 0);
                Send(screen);
            }
            else Send(screen, client);
        }

        public static void Send(VideoScreenComponent screen, Client only = null)
        {
            if (!enabled || GameMain.Server == null || screen.Item == null || screen.Item.Removed ||
                !screen.Item.FullyInitialized) return;
            foreach (var peer in GameMain.Server.ConnectedClients)
            {
                if (peer.Connection == null || (only != null && only != peer)) continue;
                ushort itemId = screen.Item.ID;
                byte bits = (byte)((screen.ShowVideo ? 1 : 0) | (screen.IsPaused ? 2 : 0));
                TsmNetwork.SendToClient(TsmChannels.ScreenState, peer.Connection, msg =>
                {
                    msg.WriteUInt16(itemId);
                    msg.WriteByte(bits);
                });
            }
        }
#else
        static void Receive(IReadMessage message)
        {
            var packet = new TsmPacketReader(message, TsmChannels.ScreenState.Name);
            var screen = ReadScreen(ref packet);
            if (screen == null) return;
            byte bits = packet.ReadByte();
            packet.ExpectEnd();
            if (bits < 4) screen.ApplyState((bits & 1) != 0, (bits & 2) != 0);
        }

        public static bool Request(Item item, byte bits = 4)
        {
            if (!enabled || !GameMain.IsMultiplayer || GameMain.GameSession?.IsRunning != true ||
                item == null || item.Removed || !item.FullyInitialized) return false;
            ushort itemId = item.ID;
            return TsmNetwork.SendToServer(TsmChannels.ScreenRequest, msg =>
            {
                msg.WriteUInt16(itemId);
                msg.WriteByte(bits);
            });
        }
#endif
    }
}
