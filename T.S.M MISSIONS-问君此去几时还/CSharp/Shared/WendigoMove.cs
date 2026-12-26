using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Xna.Framework;

namespace TSM.Runtime
{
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
