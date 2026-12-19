using System;
using System.Runtime.CompilerServices;
using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace TSM.Runtime
{
    // Limb IDs belong to EyichimerasDefaultRagdoll. Native attacks still own
    // selection, damage, visibility, cooldowns, sounds and network events.
    internal sealed class EyiCombat : IRuntimeModule
    {
        private enum Move { Charge = 0, Bite = 1, Leap = 7, Throw = 10 }
        private sealed class Motion
        {
            public Move Kind;
            public Limb Limb;
            public float Dir, Time, Contact, Recovery;
            public double Started;
            public Character Held;
            public float HoldTime;
        }

        private static ConditionalWeakTable<Character, Motion> actions = new();
        private readonly Harmony harmony = new("tsm.eyi.combat.v1");

        public void PreInitPatching()
        {
            harmony.UnpatchSelf();
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Limb), nameof(Limb.UpdateAttack)),
                prefix: new HarmonyMethod(typeof(EyiCombat), nameof(BeforeAttack)),
                postfix: new HarmonyMethod(typeof(EyiCombat), nameof(AfterAttack)));
            var fish = typeof(AnimController).Assembly.GetType("Barotrauma.FishAnimController", true);
            harmony.Patch(AccessTools.DeclaredMethod(fish, "UpdateAnim", new[] { typeof(float) }),
                postfix: new HarmonyMethod(typeof(EyiCombat), nameof(Animate)));
        }
        public void Initialize() { }
        public void OnLoadCompleted() { }
        public void Dispose()
        {
            harmony.UnpatchSelf();
            actions = new();
        }

        private static bool Authority => GameMain.NetworkMember == null || !GameMain.NetworkMember.IsClient;

        private static void BeforeAttack(Limb __instance, ref float __4, out Vector2? __state)
        {
            __state = null;
            var actor = __instance.character;
            if (actor == null || (actor.SpeciesName != "eyichimeras" && actor.SpeciesName != "eyimudraptor") ||
                __instance.IsSevered || !actor.CanMove || actor.AnimController.SimplePhysicsEnabled) return;
            var rig = actor.AnimController;
            if (!rig.InWater && rig.Collider.Enabled) __state = rig.Collider.SimPosition;
            if (actor.SpeciesName != "eyichimeras") return;

            var kind = (Move)__instance.Params.ID;
            if (!actions.TryGetValue(actor, out var action) || action.Limb != __instance)
            {
                if (__instance.attack.IsRunning) return;
                var (delay, duration) = kind switch
                {
                    Move.Bite => (.075f, .34f),
                    Move.Charge => (.15f, .61f),
                    Move.Throw => (.10f, .58f),
                    Move.Leap => (.25f, .90f),
                    _ => (0f, 0f)
                };
                if (duration == 0f) return;
                actions.Remove(actor);
                action = new Motion
                {
                    Kind = kind, Limb = __instance, Dir = actor.AnimController.Dir,
                    Contact = delay, Recovery = duration, Started = Timing.TotalTime
                };
                actions.Add(actor, action);
            }
            // Let vanilla run the attack timer during anticipation. Never force
            // an in-range hit or bypass the native line-of-sight test.
            if (__instance.attack.AttackTimer < action.Contact)
                __4 = __instance.attack.DamageRange + 1f;
        }

        private static void AfterAttack(Limb __instance, IDamageable __2, AttackResult __3, bool __result, Vector2? __state)
        {
            var actor = __instance.character;
            // Vanilla aligns the collider to the main limb on attack completion.
            // Both tall rigs carry their torso well above their walking collider.
            // Undo only that exact snap, never other movement or knockback.
            if (__state.HasValue && !__instance.attack.IsRunning && actor?.Removed == false)
            {
                var rig = actor.AnimController;
                var body = rig.Collider;
                if (body.Enabled && rig.MainLimb is Limb torso && body.SimPosition == torso.SimPosition &&
                    Vector2.DistanceSquared(body.SimPosition, __state.Value) > .01f)
                    body.SetTransformIgnoreContacts(__state.Value, body.Rotation);
            }
            if (!__result || !Authority || __2 is not Character target || __3.Damage <= 0f) return;
            if (actor == null || !actions.TryGetValue(actor, out var action) ||
                action.Kind != Move.Throw || action.Limb != __instance || action.Held != null || action.HoldTime > 0f ||
                !CanHold(actor, target, action)) return;
            action.Held = target;
            action.Recovery = Math.Max(action.Recovery, action.Time + .42f);
        }

        private static bool CanHold(Character actor, Character target, Motion action)
        {
            if (actor == target || target.Removed || target.IsDead || target.GodMode || target.Submarine != actor.Submarine ||
                target.AnimController.Frozen || target.AnimController.SimplePhysicsEnabled ||
                target.Mass > actor.Mass * 1.2f || target.AnimController.MainLimb is not Limb core ||
                core.Removed || core.IsSevered || !core.body.Enabled || Vector2.DistanceSquared(core.SimPosition, action.Limb.SimPosition) > 2.25f)
                return false;
            return Submarine.CheckVisibility(action.Limb.SimPosition, core.SimPosition) == null;
        }

        private static void HoldAndRelease(Character actor, Motion action, float dt)
        {
            var target = action.Held;
            if (target == null) return;
            if (!Authority || !CanHold(actor, target, action))
            {
                action.Held = null;
                return;
            }
            var core = target.AnimController.MainLimb;
            action.HoldTime += dt;
            if (action.HoldTime < .21f)
            {
                // Soft capture with a short reach. No persistent joint, input
                // lock or teleport to unwind if either character disappears.
                var socket = action.Limb.SimPosition + new Vector2(-.12f * action.Dir, .23f);
                var delta = (socket - core.SimPosition) * 8f - core.LinearVelocity;
                float k = Math.Min(1f, 15f * dt);
                core.body.ApplyLinearImpulse(core.Mass * k * delta / Math.Max(1f, delta.Length() / 3f), 9f);
                return;
            }
            action.Held = null;
            var throwVelocity = new Vector2(action.Dir * 5.5f, 3.2f);
            foreach (var limb in target.AnimController.Limbs)
            {
                if (!limb.IsSevered && limb.body?.Enabled == true)
                    limb.body.ApplyLinearImpulse(limb.Mass * throwVelocity, 10f);
            }
        }

        private static float Pulse(float time, float start, float end) =>
            time <= start || time >= end ? 0f : MathF.Sin(MathF.PI * (time - start) / (end - start));

        private static void Animate(AnimController __instance, float __0)
        {
            var rig = __instance;
            var actor = rig.Character;
            if (actor == null || !actions.TryGetValue(actor, out var m)) return;
            if (actor.Removed || actor.IsDead || !actor.CanMove || rig.Frozen || rig.SimplePhysicsEnabled ||
                rig.Dir != m.Dir || m.Limb.Removed || m.Limb.IsSevered || rig.Limbs.Length < 17 || m.Time >= m.Recovery ||
                Timing.TotalTime - m.Started > 1.4 || (rig.InWater && m.Kind != Move.Bite))
            {
                actions.Remove(actor);
                return;
            }

            float t = m.Time, dir = m.Dir;
            m.Time += __0;
            var head = rig.Limbs[1];
            var torso = rig.Limbs[0];
            float wind = Pulse(t, 0, m.Contact);
            float reach = Pulse(t, m.Contact * .5f, m.Recovery);
            void Pose(int index, float x, float y)
            {
                var limb = rig.Limbs[index];
                if (limb.Removed || limb.IsSevered || limb.body?.Enabled != true) return;
                Vector2 offset = new(x * dir, y);
                if (limb.PullJointEnabled) limb.PullJointWorldAnchorB += offset;
                // Grounded feet use MoveToPos rather than a persistent pull joint.
                // Drive the paw through its existing gait target, inside the joint limits.
                if (index >= 5 && !rig.InWater && offset.LengthSquared() > .0001f &&
                    Vector2.DistanceSquared(limb.AnimTargetPos, limb.SimPosition) < 3f)
                    limb.MoveToPos(limb.AnimTargetPos + offset, 10f);
                else limb.body.ApplyForce(offset * (limb.Mass * 110f));
            }
            switch (m.Kind)
            {
                case Move.Bite:
                    Pose(0, .12f * reach - .08f * wind, -.08f * reach);
                    Pose(1, .24f * reach - .12f * wind, .10f * wind - .17f * reach);
                    if (!head.IsSevered) head.body.SmoothRotate(torso.Rotation - dir * (.16f + .42f * reach), 180f);
                    break;
                case Move.Charge:
                    Pose(0, -.15f * wind, -.22f * wind - .16f * reach);
                    Pose(1, .18f * reach, -.28f * reach);
                    if (Authority && rig.OnGround && t >= .095f && t < .39f)
                        Drive(rig.Collider, dir, 5.7f, 0f);
                    break;
                case Move.Leap:
                    float crouch = Pulse(t, 0, .135f);
                    float flight = Pulse(t, .12f, .74f);
                    Pose(0, -.11f * crouch, -.27f * crouch + .08f * flight);
                    Pose(1, .20f * flight, -.25f * crouch);
                    Pose(7, .32f * flight, .26f * flight);
                    Pose(10, .28f * flight, .20f * flight);
                    Pose(13, -.21f * flight, .28f * flight);
                    Pose(16, -.20f * flight, .24f * flight);
                    if (Authority && rig.OnGround && t >= .12f && t < .21f)
                        Drive(rig.Collider, dir, 4.1f, 3.6f);
                    break;
                case Move.Throw:
                    float lift = Pulse(t, .10f, .39f);
                    float release = Pulse(t, .30f, .55f);
                    Pose(10, .36f * wind - .16f * lift + .42f * release, .51f * lift);
                    Pose(7, .12f * wind + .18f * release, .29f * lift);
                    Pose(0, -.1f * lift, .18f * lift - .16f * release);
                    HoldAndRelease(actor, m, __0);
                    break;
            }
        }

        private static void Drive(PhysicsBody body, float dir, float forward, float up)
        {
            if (!body.Enabled) return;
            var v = body.LinearVelocity;
            var dv = new Vector2(dir * Math.Max(0f, forward - v.X * dir), up > 0f ? Math.Max(0f, up - v.Y) : 0f);
            body.ApplyLinearImpulse(dv * body.Mass, 8f);
        }
    }
}
