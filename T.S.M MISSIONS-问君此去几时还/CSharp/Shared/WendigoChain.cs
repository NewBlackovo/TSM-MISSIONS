using System;
using Barotrauma;
using Microsoft.Xna.Framework;

namespace TSM.Runtime
{
    // One cast belongs to one native attack. Never retarget a flying hook.
    internal sealed class WendigoChain
    {
        private readonly Character victim;
        private readonly WendigoMove move;
        private readonly float dir;
        private Vector2 aim;
        private bool thrown, hooked, broken;
        private float reel, applied;

        internal WendigoChain(Character victim, WendigoMove move, float dir)
        {
            this.victim = victim;
            this.move = move;
            this.dir = dir;
        }

        internal static bool Clear(Character owner, Character target)
        {
            if (target == null || target == owner || target.Removed || !target.Enabled || target.IsDead ||
                !target.IsHuman || target.GodMode || owner.IsFriendly(target) || owner.IsSameSpeciesOrGroup(target) ||
                target.Submarine != owner.Submarine || target.AnimController?.Collider?.Enabled != true ||
                target.AnimController.InWater || target.AnimController.Frozen || target.AnimController.SimplePhysicsEnabled)
                return false;
            var from = owner.AnimController.MainLimb.SimPosition;
            var to = target.AnimController.MainLimb.SimPosition;
            return Math.Abs(from.Y - to.Y) <= 1.15f &&
                Submarine.CheckVisibility(from, to) == null &&
                Submarine.CheckVisibility(owner.SimPosition, target.SimPosition) == null;
        }

        internal bool Advance(Character owner, IDamageable current, float t, float dt, bool authority)
        {
            if (broken || t > move.End + dt) return false;
            if (victim != current || !Clear(owner, victim) || owner.Stun > 0 || owner.AnimController.InWater)
                return Break();

            Vector2 origin = owner.AnimController.MainLimb.SimPosition;
            Vector2 offset = victim.AnimController.MainLimb.SimPosition - origin;
            float gap = dir * offset.X;
            if (gap <= 0 || gap > move.Reach * .01f + .35f) return Break();
            if (t < move.Takeoff) return false;
            if (!thrown)
            {
                thrown = true;
                aim = offset;
            }
            if (t < move.Catch) return false;
            if (!hooked)
            {
                // Side-step or retreat before contact to dodge. Check the full cast ray.
                if (Vector2.DistanceSquared(offset, aim) > .85f * .85f ||
                    Submarine.CheckVisibility(origin, origin + aim) != null) return Break();
                hooked = true;
            }
            if (t >= move.Hit)
            {
                StopPull();
                return gap <= move.FinishRange && offset.LengthSquared() <= move.FinishRange * move.FinishRange;
            }

            if (!authority) return false;
            // Accelerate towards a braking point in front of the blade. Drop the
            // constraint before impact so the native knockback is never cancelled.
            float remaining = gap - .86f;
            float desired = Math.Clamp(remaining * 7f, 0f, move.Speed);
            reel = Math.Min(desired, reel + dt * 60f);
            var rig = victim.AnimController;
            var collider = rig.Collider;
            float delta = Math.Clamp(-reel - collider.LinearVelocity.X * dir, -60f * dt, 60f * dt);
            if (remaining < 0 && collider.LinearVelocity.X * dir >= 0) return false;
            applied = Math.Clamp(applied - delta, 0, move.Speed);
            Shift(rig, delta * dir);
            return false;
        }

        private static void Shift(AnimController rig, float x)
        {
            var collider = rig.Collider;
            var change = new Vector2(x, 0);
            collider.ApplyLinearImpulse(change * collider.Mass, 16f);
            foreach (var part in rig.Limbs)
                if (!part.Removed && !part.IsSevered && part.body?.Enabled == true)
                    part.body.ApplyLinearImpulse(change * part.body.Mass, 16f);
        }

        private void StopPull()
        {
            // Only the authority accrues applied speed. Preserve unrelated impulses.
            if (applied <= 0) return;
            float budget = applied;
            applied = 0;
            if (victim == null || victim.Removed || victim.IsDead ||
                victim.AnimController?.Collider?.Enabled != true) return;
            var rig = victim.AnimController;
            float approach = -dir * rig.Collider.LinearVelocity.X;
            if (approach > 0) Shift(rig, dir * Math.Min(budget, approach));
        }

        internal bool Break()
        {
            StopPull();
            broken = true;
            return false;
        }

        internal float HandBlend(float t) =>
            MathHelper.SmoothStep(0, 1, t / move.Takeoff) *
            MathHelper.SmoothStep(1, 0, (t - (move.Hit - .26f)) / .22f);

#if CLIENT
        internal bool TryTip(Character owner, Vector2 hand, float time, out Vector2 tip)
        {
            tip = hand;
            if (!thrown || broken || victim.Removed || victim.IsDead || time < move.Takeoff || time >= move.Hit) return false;
            Vector2 point = hooked ? victim.AnimController.MainLimb.WorldPosition :
                owner.AnimController.MainLimb.WorldPosition + aim * 100f;
            float travel = MathHelper.SmoothStep(0, 1, (time - move.Takeoff) / (move.Catch - move.Takeoff));
            tip = Vector2.Lerp(hand, point, travel * MathHelper.SmoothStep(1, 0, (time - move.Hit + .13f) / .13f));
            return true;
        }
#endif
    }
}
