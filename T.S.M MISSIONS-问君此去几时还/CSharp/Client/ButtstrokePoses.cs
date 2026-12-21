using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Kind = TSM.WeaponAttachments.ButtstrokeWeapons.Kind;

namespace TSM.WeaponAttachments
{
    // 只改变送给本帧动画的参数。Holdable 本身由原版、换弹动作和存档继续使用。
    internal static class ButtstrokePoses
    {
        private sealed class Frame
        {
            internal float Time;
            internal Vector2? HoldPos, AimPos, Handle1, Handle2;
            internal float? HoldAngle, AimAngle;
        }

        private sealed class Pose
        {
            internal bool Pistol, Absolute;
            internal bool? Aiming, Crouching, InWater;
            internal HashSet<string> Weapons;
            internal Frame[] Frames;

            internal bool Default => Weapons == null && Aiming == null && Crouching == null && InWater == null;
            internal bool Matches(string id, bool pistol, bool aiming, bool crouching, bool wet) =>
                Pistol == pistol && (Weapons == null || Weapons.Contains(id)) &&
                (Aiming == null || Aiming == aiming) && (Crouching == null || Crouching == crouching) &&
                (InWater == null || InWater == wet);
        }

        private static Pose[] poses = Array.Empty<Pose>();
        private static readonly List<Jab> active = new();

        private static InvalidDataException Error(XElement node, string message) =>
            new($"Buttstroke.xml 第 {((IXmlLineInfo)node).LineNumber} 行，{message}");

        private static void CheckFields(XElement node, params string[] names)
        {
            foreach (var a in node.Attributes())
                if (!names.Contains(a.Name.ToString())) throw Error(node, $"未知参数 {a.Name}");
        }

        private static float Number(XElement node, string name, string text)
        {
            if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) ||
                !float.IsFinite(result)) throw Error(node, $"{name} 需要填写有限数字");
            return result;
        }

        private static Vector2? Point(XElement node, string name)
        {
            if (node.Attribute(name) is not XAttribute field) return null;
            var xy = field.Value.Split(',');
            if (xy.Length != 2) throw Error(node, $"{name} 应写成 X,Y");
            return new Vector2(Number(node, name, xy[0]), Number(node, name, xy[1]));
        }

        private static bool? Flag(XElement node, string name)
        {
            if (node.Attribute(name) is not XAttribute field) return null;
            if (bool.TryParse(field.Value, out bool value)) return value;
            throw Error(node, $"{name} 只能填 true 或 false");
        }

        private static Pose ReadPose(XElement node)
        {
            if (node.Name != "Pose") throw Error(node, "需要 Pose");
            CheckFields(node, "group", "mode", "duration", "weapons", "aiming", "crouching", "inwater");
            var pose = new Pose
            {
                Pistol = (string)node.Attribute("group") switch
                {
                    "pistol" => true, "longgun" => false, _ => throw Error(node, "group 只能填 pistol 或 longgun")
                },
                Absolute = (string)node.Attribute("mode") switch
                {
                    "absolute" => true, "offset" => false, _ => throw Error(node, "mode 只能填 absolute 或 offset")
                },
                Aiming = Flag(node, "aiming"), Crouching = Flag(node, "crouching"), InWater = Flag(node, "inwater")
            };
            if (node.Attribute("weapons") is XAttribute ids)
            {
                pose.Weapons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string id in ids.Value.Split(',', StringSplitOptions.TrimEntries))
                {
                    Kind kind = ButtstrokeWeapons.Classify(id);
                    if (kind == Kind.None || (kind == Kind.Pistol) != pose.Pistol)
                        throw Error(node, $"武器 {id} 不在此组肘击名单内");
                    pose.Weapons.Add(id);
                }
            }
            float duration = Number(node, "duration", (string)node.Attribute("duration"));
            var frames = new List<Frame> { new() };
            foreach (var f in node.Elements())
            {
                if (f.Name != "Frame" || f.HasElements) throw Error(f, "需要 Frame");
                CheckFields(f, "time", "holdpos", "aimpos", "holdangle", "aimangle", "handle1", "handle2");
                float t = Number(f, "time", (string)f.Attribute("time"));
                if (t <= frames[^1].Time || t >= duration)
                    throw Error(f, "时间必须递增，大于 0 且小于 duration");
                frames.Add(new Frame
                {
                    Time = t, HoldPos = Point(f, "holdpos"), AimPos = Point(f, "aimpos"),
                    Handle1 = Point(f, "handle1"), Handle2 = Point(f, "handle2"),
                    HoldAngle = f.Attribute("holdangle") is XAttribute h ? Number(f, "holdangle", h.Value) : null,
                    AimAngle = f.Attribute("aimangle") is XAttribute a ? Number(f, "aimangle", a.Value) : null
                });
            }
            if (frames.Count == 1) throw Error(node, "每段至少需要一个 Frame");
            frames.Add(new Frame { Time = duration });
            pose.Frames = frames.ToArray();
            return pose;
        }

        // 全部解析成功才替换，编辑时写错任意一行都保留上一套可用动作。
        internal static void Load(string path)
        {
            var root = XDocument.Load(path, LoadOptions.SetLineInfo).Root;
            if (root?.Name != "Buttstroke") throw new InvalidDataException("根节点应为 Buttstroke");
            var next = new List<Pose>();
            foreach (var node in root.Elements())
            {
                var pose = ReadPose(node);
                if (next.Any(p => p.Pistol == pose.Pistol && p.Default))
                    throw Error(node, "请把有条件的姿势放在同组默认姿势上方，每组只留一套默认姿势");
                next.Add(pose);
            }
            if (!next.Any(p => p.Pistol && p.Default) || !next.Any(p => !p.Pistol && p.Default))
                throw Error(root, "请为 pistol 和 longgun 各保留一套无条件的默认姿势");
            poses = next.ToArray();
        }

        private sealed class Jab
        {
            internal Character Owner;
            internal Holdable Hold;
            internal Pose Pose;
            internal float Time;
            internal readonly Vector2[] Handles = new Vector2[2];

            internal void Apply(bool aim, ref Vector2[] handles, ref Vector2 pos, ref float holdAngle, ref float aimAngle)
            {
                Frame[] frames = Pose.Frames;
                int i = 1;
                while (i < frames.Length - 1 && Time > frames[i].Time) i++;
                Frame a = frames[i - 1], b = frames[i];
                float t = Math.Clamp((Time - a.Time) / (b.Time - a.Time), 0f, 1f);
                t = t * t * (3 - 2 * t);

                // 原生 HoldItem 接收模拟单位、弧度和已按物品缩放、翻转的握点。
                // 只叠加差值，保留当前摇摆、装备修正和换弹动画。
                Vector2 Delta(Vector2? from, Vector2? to, Vector2 basis)
                {
                    if (!Pose.Absolute) basis = Vector2.Zero;
                    return Vector2.Lerp(from ?? basis, to ?? basis, t) - basis;
                }
                float Angle(float? from, float? to, float basis)
                {
                    if (!Pose.Absolute) basis = 0;
                    return MathHelper.ToRadians(MathHelper.Lerp(from ?? basis, to ?? basis, t) - basis);
                }
                Vector2 offset = aim ? Delta(a.AimPos, b.AimPos, Hold.AimPos) : Delta(a.HoldPos, b.HoldPos, Hold.HoldPos);
                pos += FarseerPhysics.ConvertUnits.ToSimUnits(offset);
                holdAngle += Angle(a.HoldAngle, b.HoldAngle, Hold.HoldAngle);
                if (aim) aimAngle += Angle(a.AimAngle, b.AimAngle, Hold.AimAngle);
                if (handles?.Length != 2 || (a.Handle1 == null && b.Handle1 == null && a.Handle2 == null && b.Handle2 == null)) return;
                Vector2 mirror = new(Hold.Item.FlippedX ? -1f : 1f, 1f);
                Vector2 scale = mirror * Hold.Item.Scale;
                Handles[0] = handles[0] + FarseerPhysics.ConvertUnits.ToSimUnits(Delta(a.Handle1, b.Handle1, Hold.Handle1 * mirror) * scale);
                Handles[1] = handles[1] + FarseerPhysics.ConvertUnits.ToSimUnits(Delta(a.Handle2, b.Handle2, Hold.Handle2 * mirror) * scale);
                handles = Handles;
            }
        }

        internal static void Start(Character owner)
        {
            Item item = Buttstroke.HeldGun(owner);
            if (item?.GetComponent<Holdable>() is not Holdable hold) return;
            string id = item.Prefab.Identifier.Value;
            bool pistol = ButtstrokeWeapons.Classify(id) == Kind.Pistol;
            bool aiming = owner.IsKeyDown(InputType.Aim) && owner.CanAim;
            bool crouching = owner.AnimController is HumanoidAnimController { Crouching: true };
            var pose = poses.FirstOrDefault(p => p.Matches(id, pistol, aiming, crouching, owner.InWater));
            if (pose == null) return;
            active.RemoveAll(j => j.Owner == owner || j.Hold == hold);
            active.Add(new Jab { Owner = owner, Hold = hold, Pose = pose });
        }

        internal static void Update(float dt)
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                var j = active[i];
                j.Time += dt;
                if (j.Time >= j.Pose.Frames[^1].Time || j.Owner.Removed || j.Owner.IsDead || j.Hold.Item.Removed ||
                    !j.Owner.HeldItems.Contains(j.Hold.Item)) active.RemoveAt(i);
            }
        }

        internal static void Clear() => active.Clear();
        internal static void Unload()
        {
            Clear();
            poses = Array.Empty<Pose>();
        }

        [HarmonyPatch(typeof(AnimController), nameof(AnimController.HoldItem))]
        internal static class ButtstrokeHoldPatch
        {
            static void Prefix(AnimController __instance, Item item, ref Vector2[] handlePos, ref Vector2 itemPos,
                bool aim, ref float holdAngle, ref float itemAngleRelativeToHoldAngle)
            {
                if (active.Count == 0) return;
                foreach (var jab in active)
                {
                    if (jab.Hold.Item != item || jab.Owner.AnimController != __instance || jab.Owner.IsDead) continue;
                    jab.Apply(aim, ref handlePos, ref itemPos, ref holdAngle, ref itemAngleRelativeToHoldAngle);
                    return;
                }
            }
        }
    }
}
