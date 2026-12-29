using System;
using System.Runtime.CompilerServices;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using Barotrauma.Networking;
using FarseerPhysics;
using HarmonyLib;
using Microsoft.Xna.Framework;
using TSM.Runtime;

namespace Barotrauma.TSM
{
    public sealed class MuzzleSmoke : global::TSM.Runtime.IRuntimeModule
    {
        private const float PuffSendRange = 6000f;
        private readonly Harmony harmony = new("tsm.muzzle-smoke");
        private static ConditionalWeakTable<RangedWeapon, FiringSequence> sequences = new();
        private static double budgetEnd;
        private static int remaining;

        internal sealed class FiringSequence
        {
#if CLIENT
            internal double NextVisible;
#endif
            private double first, validUntil = double.NegativeInfinity, nextPuff;
            internal bool Record(double now, double cycle)
            {
                if (now > validUntil || now < first)
                {
                    first = now;
                    nextPuff = now + 3;
                }
                // Allow the weapon's own firing interval plus input/network jitter.
                validUntil = now + Math.Max(.45, cycle * 1.4 + .12);
                if (now < nextPuff)
                {
                    return false;
                }
                nextPuff = now + .30;
                return true;
            }
        }

        public void Initialize()
        {
        }
        public void PreInitPatching()
        {
#if CLIENT
            // The same callback the local client uses to draw the XML muzzle flash.
            harmony.Patch(AccessTools.DeclaredMethod(typeof(RangedWeapon), "LaunchProjSpecific"),
                postfix: new HarmonyMethod(typeof(MuzzleSmoke), nameof(OnFlash)));
#else
            harmony.Patch(AccessTools.DeclaredMethod(typeof(RangedWeapon), nameof(RangedWeapon.Use),
                new[] { typeof(float), typeof(Character) }), postfix: new HarmonyMethod(typeof(MuzzleSmoke), nameof(OnShot)));
#endif
        }
#if CLIENT
        private TsmSubscription subscription;
#endif
        public void OnLoadCompleted()
        {
#if CLIENT
            subscription = TsmNetwork.Listen(TsmChannels.MuzzlePuff, ReceivePuff);
#endif
        }
        public void Dispose()
        {
#if CLIENT
            subscription?.Dispose();
            subscription = null;
#endif
            harmony.UnpatchSelf();
            sequences = new();
            budgetEnd = 0;
            remaining = 0;
        }
#if CLIENT
        private static void OnFlash(RangedWeapon __instance) => Shot(__instance);
#else
        private static void OnShot(RangedWeapon __instance, bool __result)
        {
            if (__result)
            {
                Shot(__instance);
            }
        }
#endif
        private static void Shot(RangedWeapon gun)
        {
            if (!gun.Item.Prefab.Identifier.Value.StartsWith("tsm", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            var seq = sequences.GetOrCreateValue(gun);
            double now = Timing.TotalTime;
            if (!seq.Record(now, gun.ReloadTimer))
            {
                return;
            }
            if (now >= budgetEnd)
            {
                budgetEnd = now + 1;
                remaining = 36;
            }
            if (remaining <= 0)
            {
                return;
            }
            remaining--;
#if SERVER
            // 纯视觉效果：用不可靠通道，丢包也无所谓，不占用可靠消息队列（可靠消息堆积是联机卡顿/拉回的常见来源）；
            // 只发给附近（或没有角色的旁观）玩家，远处的人看不到这团烟。
            ushort itemId = gun.Item.ID;
            Vector2 gunPos = gun.Item.WorldPosition;
            foreach (var client in GameMain.Server.ConnectedClients)
            {
                if (client?.Connection == null) { continue; }
                if (client.Character != null && Vector2.DistanceSquared(client.Character.WorldPosition, gunPos) > PuffSendRange * PuffSendRange) { continue; }
                TsmNetwork.SendToClient(TsmChannels.MuzzlePuff, client.Connection, msg => msg.WriteUInt16(itemId), DeliveryMethod.Unreliable);
            }
#else
            Emit(gun);
#endif
        }

#if CLIENT
        private static void ReceivePuff(IReadMessage msg)
        {
            var packet = new TsmPacketReader(msg, TsmChannels.MuzzlePuff.Name);
            if (packet.RemainingBits < 16) return;
            ushort id = packet.ReadUInt16();
            packet.ExpectEnd();
            if (Entity.FindEntityByID(id) is Item item && item.GetComponent<RangedWeapon>() is RangedWeapon gun) Emit(gun);
        }
        private static void Emit(RangedWeapon gun)
        {
            var item = gun.Item;
            if (item.Removed || item.body == null) { return; }
            var seq = sequences.GetOrCreateValue(gun);
            double now = Timing.TotalTime;
            if (now < seq.NextVisible) { return; }
            var offset = ConvertUnits.ToDisplayUnits(gun.TransformedBarrelPos);
            var point = item.WorldPosition + offset;
            var hull = Hull.FindHull(point, item.CurrentHull);
            if (hull == null || (hull.WaterVolume > 0 && point.Y <= hull.WorldSurface)) { return; }
            var prefab = Barotrauma.Particles.ParticleManager.FindPrefab("tsm_muzzle_after_smoke")
                ?? Barotrauma.Particles.ParticleManager.FindPrefab("smoke");
            if (prefab == null) { return; }
            var particle = GameMain.ParticleManager?.CreateParticle(prefab, point,
                new Vector2(Math.Clamp(offset.X * .23f, -22, 22), 29), 0, hull,
                Barotrauma.Particles.ParticleDrawOrder.Foreground, 0, 1, null);
            if (particle == null) { return; }
            seq.NextVisible = now + .23;
        }
#endif
    }
}
