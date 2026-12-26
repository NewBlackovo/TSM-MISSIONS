using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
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
                // Aim to land one blade length short. Use the same estimated airtime
                // as the leg animation, capped by the remaining damage window.
                float flight = MathF.Max(.1f, MathF.Min(Move.End - Time, LeapAirTime));
                const float bladeGap = 1.05f;
                float lead = Math.Clamp(target.AnimController.Collider.LinearVelocity.X * Dir * flight * .65f, -.28f, .28f);
                speed = Math.Clamp((ahead + lead - bladeGap) / flight, 0f, Move.Speed * 1.22f);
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

        private float LeapAirTime => MathF.Max(.1f, 2f * Move.Lift / 9.81f);

        private void GuideLegs(AnimController rig, float dt)
        {
            float flight = LeapAirTime;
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

    // Configuration and interpolation only. No game-world state or Harmony hooks.
    internal sealed class WendigoMove
    {
        // These limb IDs are also the keys in the game's native attack event.
        internal const int Thrust = 3, Sweep = 5, Leap = 14, Slam = 13, Rising = 2, Charge = 4, Chain = 12;
        internal const string BladeId = "tsm_wendigo_glaive";

        internal readonly int Limb;
        internal readonly float Reach, Hit, End, Duration, Takeoff, Speed, Lift, MinDistance, Radius, Catch, FinishRange;
        internal bool CanSwim => Limb == Thrust || Limb == Sweep;
        private readonly Frame[] Keys;

        internal readonly struct Frame
        {
            internal readonly float Time, Angle, Lean;
            internal readonly Vector2 Position;

            internal Frame(float time, Vector2 position, float angle, float lean)
            {
                Time = time;
                Position = position;
                Angle = angle;
                Lean = lean;
            }
        }

        // Parse into a temporary set. A malformed file never replaces a working set.
        internal static Dictionary<int, WendigoMove> ReadAll(string path)
        {
            string characters = Path.Combine(Path.GetDirectoryName(path), "..", "Characters");
            var rag = XElement.Load(Path.Combine(characters, "eyi", "wendigo", "Ragdolls", "wendigoDefaultRagdoll.xml"));
            var item = XElement.Load(Path.Combine(characters, "monsteritem.xml")).Elements("Item")
                .Single(x => (string)x.Attribute("identifier") == BladeId);
            var hold = item.Element("Holdable") ?? throw new FormatException("长柄刃缺少 Holdable");
            float angle = MathHelper.ToRadians(Read(hold, "holdangle", -180, 180));
            var idle = new Frame(0, Vector2.Transform(Position(hold, "holdpos"), Matrix.CreateRotationZ(angle)), angle, 0);

            var root = XElement.Load(path);
            if (root.Name != "WendigoMoves") throw new FormatException("缺少 WendigoMoves 根节点");
            var parsed = new Dictionary<int, WendigoMove>();
            foreach (var node in root.Elements("Move"))
            {
                int id = (int?)node.Attribute("limb") ?? -1;
                string type = id switch
                {
                    Thrust => "RightHand", Sweep => "LeftHand", Leap => "RightForearm",
                    Slam => "LeftForearm", Rising => "RightArm", Charge => "LeftArm", Chain => "Waist",
                    _ => throw new FormatException($"温迪戈未知攻击肢体 {id}")
                };
                var limb = rag.Elements("limb").SingleOrDefault(x => (int?)x.Attribute("ID") == id);
                var attack = limb?.Element("attack");
                if (attack == null || (string)limb.Attribute("Type") != type)
                    throw new FormatException($"温迪戈骨骼 {id} 应为 {type} 并包含 attack");
                if (parsed.ContainsKey(id)) throw new FormatException($"重复的温迪戈招式 {id}");
                parsed.Add(id, new WendigoMove(id, node, attack, idle));
            }
            if (parsed.Count != 7) throw new FormatException("温迪戈需要七个攻击动作");
            return parsed;
        }

        private WendigoMove(int id, XElement node, XElement attack, Frame idle)
        {
            Limb = id;
            float limit = Read(attack, "Duration", .1f, 3);
            Reach = Read(node, "reach", 1, Read(attack, "Range", 1, 10000));
            Hit = Read(node, "hit", .05f, limit);
            End = Read(node, "end", Hit + .025f, limit);
            Duration = Read(node, "recovery", limit, 3);
            if (id == Leap || id == Charge || id == Chain)
            {
                Takeoff = Read(node, "takeoff", 0, Hit);
                Speed = Read(node, "speed", 0, 14);
                MinDistance = Read(node, "minDistance", 100, Reach);
            }
            if (id == Chain)
            {
                Catch = Read(node, "catch", Takeoff + .05f, Hit - .25f);
                FinishRange = Read(node, "finishRange", 90, Read(attack, "DamageRange", 90, 200)) * .01f;
                if (Takeoff < .08f || Speed <= 0) throw new FormatException("锁链缺少有效的出手时间或速度");
            }
            if (id == Leap) Lift = Read(node, "lift", 0, 5);
            Radius = Read(node, "radius", 1, 300);

            var keys = new List<Frame> { idle };
            foreach (var key in node.Elements("Frame"))
            {
                float time = Read(key, "time", keys[^1].Time + .001f, Duration - .001f);
                float angle = MathHelper.ToRadians(Read(key, "angle", -180, 180));
                float lean = MathHelper.ToRadians(Read(key, "lean", -45, 45));
                keys.Add(new Frame(time, Position(key, "pos"), Unwrap(keys[^1].Angle, angle), lean));
            }
            if (keys.Count < 3) throw new FormatException($"温迪戈招式 {id} 至少需要两个关键帧");
            keys.Add(new Frame(Duration, idle.Position, Unwrap(keys[^1].Angle, idle.Angle), 0));
            Keys = keys.ToArray();
        }

        private static float Unwrap(float from, float to) => from + MathHelper.WrapAngle(to - from);

        private static float Read(XElement e, string name, float min, float max)
        {
            float value = (float?)e.Attribute(name) ?? float.NaN;
            if (!float.IsFinite(value) || value < min || value > max)
                throw new FormatException($"温迪戈 {e.Name} 的 {name}={value} 超出范围 [{min}, {max}]");
            return value;
        }

        private static Vector2 Position(XElement e, string name)
        {
            var xy = ((string)e.Attribute(name) ?? "").Split(',');
            if (xy.Length != 2) throw new FormatException($"{name} 需要两个坐标");
            var p = new Vector2(XmlConvert.ToSingle(xy[0]), XmlConvert.ToSingle(xy[1]));
            if (!(p.LengthSquared() <= 6400)) throw new FormatException($"{name} 超出手臂范围");
            return p * .01f;
        }

        // Monotone cubic Hermite interpolation. Adjacent segments share velocity,
        // slowing to zero only at a reversal or either end of a move.
        internal Frame Sample(float t)
        {
            int i = 1;
            while (i < Keys.Length - 1 && t > Keys[i].Time) ++i;
            var a = Keys[i - 1];
            var b = Keys[i];
            var prev = Keys[Math.Max(i - 2, 0)];
            var next = Keys[Math.Min(i + 1, Keys.Length - 1)];
            float span = b.Time - a.Time;
            float u = Math.Clamp((t - a.Time) / span, 0f, 1f);
            static float Slope(float va, float vb, float ta, float tb)
            {
                if (ta <= 0 || tb <= 0 || va * vb <= 0) return 0;
                float x = va / ta, y = vb / tb;
                return 2f * x * y / (x + y);
            }
            float Curve(float v0, float v1, float v2, float v3)
            {
                float x = Slope(v1 - v0, v2 - v1, a.Time - prev.Time, span);
                float y = Slope(v2 - v1, v3 - v2, span, next.Time - b.Time);
                return v1 + u * u * (3f - 2f * u) * (v2 - v1) +
                    u * (1f - u) * span * ((1f - u) * x - u * y);
            }
            return new Frame(t, new Vector2(
                Curve(prev.Position.X, a.Position.X, b.Position.X, next.Position.X),
                Curve(prev.Position.Y, a.Position.Y, b.Position.Y, next.Position.Y)),
                Curve(prev.Angle, a.Angle, b.Angle, next.Angle),
                Curve(prev.Lean, a.Lean, b.Lean, next.Lean));
        }
    }
}
