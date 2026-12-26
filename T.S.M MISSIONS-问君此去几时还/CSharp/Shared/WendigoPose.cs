using System;
using Barotrauma;
using Microsoft.Xna.Framework;

namespace TSM.Runtime
{
    // One instance per swing. A single pose is sampled before physics and reused
    // by the game's two-handed hold solver after physics.
    internal sealed class WendigoPose
    {
        internal readonly WendigoMove Move;
        internal readonly Limb Attacker;
        internal readonly Item Weapon;
        internal readonly WendigoChain Chain;
        internal readonly float Dir;
        internal float Time { get; private set; }
        internal bool Hit { get; set; }
        internal bool Expired => Time >= Move.Duration || Timing.TotalTime - started > Move.Duration + .25;

        // A native miss at full duration sets cooldown. A cancelled windup resets
        // the attack without cooldown and must immediately relinquish selection.
        internal bool Cancelled => !Hit && !Attacker.attack.IsRunning && Attacker.attack.CoolDownTimer <= 0;
        private readonly Character target;
        private float gripCorrection;
        private readonly double started = Timing.TotalTime;
        private readonly LimbJoint shoulder;
        private readonly Vector2[] handles = new Vector2[2];
        private readonly float restY;
        private WendigoMove.Frame frame;
        private Vector2 rear, front;
        private bool launched;
        private bool braking;

        internal WendigoPose(AnimController rig, Item weapon, Limb attacker, WendigoMove move, Character target)
        {
            this.target = target;
            Weapon = weapon;
            Attacker = attacker;
            Move = move;
            Dir = rig.Dir;
            if (move.Limb == WendigoMove.Chain) Chain = new WendigoChain(target, move, Dir);
            frame = move.Sample(0);
            foreach (var joint in rig.LimbJoints)
            {
                // The game uses the front shoulder as the origin for two-handed holds.
                if (joint.LimbA == rig.MainLimb && joint.LimbB.type == LimbType.LeftArm)
                {
                    shoulder = joint;
                    break;
                }
            }
            if (move.Limb != WendigoMove.Leap) return;
            var left = rig.GetLimb(LimbType.LeftFoot);
            var right = rig.GetLimb(LimbType.RightFoot);
            if (left != null && right != null)
                restY = (left.SimPosition.Y + right.SimPosition.Y) * .5f - rig.Collider.SimPosition.Y;
        }

        internal bool Advance(AnimController rig, float dt, bool authority)
        {
            Time += dt;
            if (Expired || rig.MainLimb?.body?.Enabled != true)
            {
                StopMotion(rig, authority);
                return false;
            }
            frame = Move.Sample(Time);
            if (!rig.InWater)
                rig.MainLimb.body.SmoothRotate(-Dir * frame.Lean, 215f);
            if (shoulder != null && rear != front) GuideHands(rig);
            if (Move.Limb == WendigoMove.Leap) UpdateJump(rig, dt, authority);
            else if (Move.Limb == WendigoMove.Charge) UpdateCharge(rig, authority, dt);
            return true;
        }

        private void UpdateJump(AnimController rig, float dt, bool authority)
        {
            if (Time < Move.Takeoff || rig.InWater || !rig.Collider.Enabled) return;
            if (!launched && rig.OnGround && Time <= Move.Takeoff + .10f)
            {
                launched = true;
                if (authority && Attacker.attack.IsRunning) Launch(rig);
            }
            // Clients follow the replicated collider, including its real landing time.
            if (!rig.OnGround && restY < 0) GuideLegs(rig, dt);
        }

        private void UpdateCharge(AnimController rig, bool authority, float dt)
        {
            if (!authority || !rig.Collider.Enabled || Time < Move.Takeoff) return;
            if (!launched)
            {
                if (!rig.OnGround || rig.InWater) return;
                launched = true;
            }
            const float rampTime = .10f;
            if (Time >= Move.End + rampTime)
            {
                HaltCharge(rig);
                return;
            }
            float ramp = Math.Clamp((Time - Move.Takeoff + dt) / rampTime, 0f, 1f);
            if (Time > Move.End) ramp *= Math.Clamp(1f - (Time - Move.End) / rampTime, 0f, 1f);
            float speed = Dir * Move.Speed * ramp;
            // Hold every connected part at the dash speed. Each body is corrected from its own
            // velocity: using the collider's change here would accelerate limbs that already move.
            DriveCharge(rig.Collider, speed);
            foreach (var part in rig.Limbs)
            {
                if (!part.Removed && !part.IsSevered && part.body?.Enabled == true)
                    DriveCharge(part.body, speed);
            }
        }

        private void DriveCharge(PhysicsBody body, float speed)
        {
            float change = speed - body.LinearVelocity.X;
            if (Math.Abs(change) >= .01f)
                body.ApplyLinearImpulse(new Vector2(change * body.Mass, 0f), 16f);
        }

        internal void StopMotion(AnimController rig, bool authority)
        {
            Chain?.Break();
            if (!authority || Move.Limb != WendigoMove.Charge) return;
            HaltCharge(rig);
        }

        private void HaltCharge(AnimController rig)
        {
            if (braking || !launched) return;
            braking = true;
            if (rig?.Collider?.Enabled != true) return;
            Halt(rig.Collider);
            foreach (var part in rig.Limbs)
                if (!part.Removed && part.body?.Enabled == true) Halt(part.body);

            static void Halt(PhysicsBody body)
            {
                var v = body.LinearVelocity;
                if (v.X != 0f) body.LinearVelocity = new Vector2(0f, v.Y);
            }
        }

        private void Launch(AnimController rig)
        {
            var body = rig.Collider;
            var v = body.LinearVelocity;
            // Commit once at takeoff. Leave space for the blade instead of jumping
            // past a close target. No steering, teleporting or retargeting in flight.
            float speed = Move.Speed;
            if (target != null && !target.Removed && !target.IsDead && target.Submarine == Attacker.character.Submarine)
            {
                float ahead = (target.SimPosition.X - body.SimPosition.X) * Dir;
                if (ahead <= 0) return;
                float flight = Math.Max(.1f, Move.End - Move.Takeoff);
                float lead = Math.Clamp(target.AnimController.Collider.LinearVelocity.X * Dir * .16f, -.28f, .28f);
                speed = Math.Clamp((ahead + lead - 1.05f) / flight, Move.Speed * .91f, Move.Speed * 1.22f);
            }
            var impulse = new Vector2(Dir * speed - v.X, Math.Max(0, Move.Lift - v.Y));
            // Accelerate the connected body together so the collider cannot yank the feet behind it.
            body.ApplyLinearImpulse(impulse * body.Mass, 8f);
            foreach (var part in rig.Limbs)
            {
                if (!part.Removed && !part.IsSevered && part.body?.Enabled == true)
                    part.body.ApplyLinearImpulse(impulse * part.Mass, 12f);
            }
        }

        private void GuideLegs(AnimController rig, float dt)
        {
            float flight = MathF.Max(.1f, 2f * Move.Lift / 9.81f);
            float u = Math.Clamp((Time - Move.Takeoff) / flight, 0, 1);
            float amount = MathF.Sin(MathF.PI * u);
            float entry = MathHelper.SmoothStep(0, 1, Math.Clamp((Time - Move.Takeoff) / .12f, 0, 1));
            bool leftLeads = Dir > 0;
            Leg(leftLeads ? LimbType.LeftThigh : LimbType.RightThigh, 7 + 29 * amount);
            Leg(leftLeads ? LimbType.LeftLeg : LimbType.RightLeg, -8 - 22 * amount);
            Leg(leftLeads ? LimbType.LeftFoot : LimbType.RightFoot, -9 - 36 * amount);
            Leg(leftLeads ? LimbType.RightThigh : LimbType.LeftThigh, -5 + 10 * amount);
            Leg(leftLeads ? LimbType.RightLeg : LimbType.LeftLeg, -14 - 40 * amount);
            Leg(leftLeads ? LimbType.RightFoot : LimbType.LeftFoot, -12 - 53 * amount);
            Foot(leftLeads ? LimbType.LeftFoot : LimbType.RightFoot, .11f + .04f * amount, .17f);
            Foot(leftLeads ? LimbType.RightFoot : LimbType.LeftFoot, -.11f - .18f * amount, .12f);

            void Leg(LimbType part, float angle)
            {
                var limb = rig.GetLimb(part);
                if (limb?.body?.Enabled == true && !limb.IsSevered)
                    limb.body.SmoothRotate(MathHelper.ToRadians(angle * Dir), 16f);
            }

            void Foot(LimbType part, float width, float lift)
            {
                var foot = rig.GetLimb(part);
                if (foot?.body?.Enabled != true || foot.IsSevered) return;
                var center = rig.Collider.SimPosition + rig.Collider.LinearVelocity * (.055f * entry);
                var target = center + new Vector2(width * Dir, restY + lift * amount);
                foot.PullJointWorldAnchorB = Vector2.Lerp(foot.PullJointWorldAnchorA + foot.LinearVelocity * dt, target, entry);
                foot.PullJointEnabled = true;
            }
        }

        // Guide the existing pull joints. Never overwrite hand velocities or force elbow angles.
        private void GuideHands(AnimController rig)
        {
            var rotation = Matrix.CreateRotationZ(rig.MainLimb.Rotation + frame.Angle * Dir);
            var offset = new Vector2(frame.Position.X * Dir, frame.Position.Y);
            var center = shoulder.WorldAnchorA + Vector2.Transform(offset, Matrix.CreateRotationZ(rig.MainLimb.Rotation));
            Guide(LimbType.RightHand, rear);
            Guide(LimbType.LeftHand, front);

            void Guide(LimbType side, Vector2 handle)
            {
                var hand = rig.GetLimb(side);
                var anchor = center + Vector2.Transform(handle, rotation);
                if (Chain != null && side == LimbType.LeftHand)
                {
                    float reach = MathHelper.SmoothStep(.18f, .55f, Time / Move.Takeoff) -
                        MathHelper.SmoothStep(0f, .37f, (Time - Move.Catch) / (Move.Hit - Move.Catch));
                    var cast = shoulder.WorldAnchorA + new Vector2(Dir * reach, -.07f);
                    anchor = Vector2.Lerp(anchor, cast, Chain.HandBlend(Time));
                }
                hand.PullJointWorldAnchorB = anchor;
                hand.PullJointEnabled = true;
            }
        }

        // DoHoldItem uses the previous blade angle for both handle offsets.
        // Give it corrected offsets without mutating the original item array.
        internal void PrepareGrip(AnimController rig, ref Vector2 itemPos, ref Vector2[] handlePos, ref float holdAngle)
        {
            holdAngle = frame.Angle;
            var change = Matrix.CreateRotationZ(rig.MainLimb.Rotation + holdAngle * Dir - Weapon.body.Rotation);
            rear = handlePos[0];
            front = handlePos[1];
            handles[0] = Vector2.Transform(rear, change);
            handles[1] = Vector2.Transform(front, change);
            handlePos = handles;
            itemPos = Vector2.Transform(frame.Position, Matrix.CreateRotationZ(-holdAngle));
        }

        internal void FitBlade(AnimController rig)
        {
            var right = rig.GetLimb(LimbType.RightHand);
            var left = rig.GetLimb(LimbType.LeftHand);
            if (right == null || left == null || Weapon.Removed || Weapon.body == null) return;
            var palm = right.PullJointWorldAnchorA;
            var axis = (left.PullJointWorldAnchorA - palm) * Dir;
            float intended = rig.MainLimb.Rotation + frame.Angle * Dir;
            float delta = MathHelper.WrapAngle(MathF.Atan2(axis.Y, axis.X) - intended);
            // Ease from the native hold and fade out before returning control. Near-overlapping
            // palms cannot define a stable angle, so trust the keyed orientation in that case.
            float blend = MathHelper.SmoothStep(0, 1, Math.Min(Time, Move.Duration - Time) / .075f);
            float confidence = Math.Clamp(axis.LengthSquared() / .025f, 0f, 1f);
            // Filter only the palm correction, never delay the authored strike.
            float desired = Math.Clamp(delta, -1.3f, 1.3f) * confidence;
            gripCorrection = desired + Math.Clamp((gripCorrection - desired) * .34f, -.055f, .055f);
            float angle = intended + gripCorrection * blend;
            if (Chain != null && shoulder != null)
            {
                float release = Chain.HandBlend(Time);
                angle = MathHelper.Lerp(angle, intended, release);
                // The native hold solver also writes the left wrist after animation.
                GuideHands(rig);
            }
            var pos = palm - Vector2.Transform(rear, Matrix.CreateRotationZ(angle));
            Weapon.SetTransform(pos, angle, findNewHull: false, setPrevTransform: false);
        }
    }
}
