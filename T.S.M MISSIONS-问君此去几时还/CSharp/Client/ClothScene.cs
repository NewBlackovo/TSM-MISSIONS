using System;
using System.Collections.Generic;
using Barotrauma;
using Barotrauma.Items.Components;
using FarseerPhysics;
using FarseerPhysics.Collision;
using FarseerPhysics.Collision.Shapes;
using FarseerPhysics.Dynamics;
using Microsoft.Xna.Framework;

namespace TSM.Cloth
{
    // 只把真实形状克隆到衣料世界，绝不把新 Fixture 或关节挂到游戏人物上。
    internal sealed class ClothScene : IDisposable
    {
        private sealed class Proxy
        {
            internal Body Body;
            internal Fixture Fixture;
            internal Shape SourceShape;
            internal readonly ClothProxyTag Tag = new();
            internal int Stamp, DoorWidth, DoorHeight;
        }
        private const Category Solid = Category.Cat1 | Category.Cat3 | Category.Cat4 | Category.Cat8;
        private readonly Character character;
        internal readonly ClothRigidWorld Solver = new();
        private readonly Dictionary<Fixture, Proxy> environment = new();
        private readonly Dictionary<Limb, Proxy> limbs = new();
        private readonly HashSet<Fixture> seen = new();
        private readonly List<Fixture> oldFixtures = new();
        private readonly List<Limb> oldLimbs = new();
        private readonly Func<Fixture, bool> collect;
        private int stamp;
        private float dt;
        internal int Queries
        {
            get; private set;
        }
        internal int ProxyCount => environment.Count + limbs.Count;

        internal ClothScene(Character c)
        {
            character = c;
            collect = Collect;
        }

        internal void Refresh(ClothSettings settings, List<ClothPart> parts, float step, bool reset)
        {
            if (reset)
                ClearProxies();
            stamp++;
            dt = step;
            Queries = 0;
            seen.Clear();
            Vector2 lower = new(float.PositiveInfinity), upper = new(float.NegativeInfinity);
            bool needsBodies = false;
            foreach (ClothPart part in parts)
            {
                if (part.Failed || part.Rig == null)
                    continue;
                needsBodies |= part.Model.Profile.BodyCollision;
                if (!part.Model.Profile.EnvironmentCollision)
                    continue;
                foreach (ClothRigidRig.Cell cell in part.Rig.DynamicBodies)
                {
                    cell.Body.GetTransform(out var transform);
                    cell.Body.FixtureList[0].Shape.ComputeAABB(out AABB box, ref transform, 0);
                    lower = Vector2.Min(lower, box.LowerBound);
                    upper = Vector2.Max(upper, box.UpperBound);
                }
                foreach (Vector2 p in part.Model.Targets)
                {
                    lower = Vector2.Min(lower, p);
                    upper = Vector2.Max(upper, p);
                }
            }
            if (settings.EnvironmentCollision && ClothProfile.Finite(lower) && ClothProfile.Finite(upper))
            {
                var bounds = new AABB(lower - new Vector2(0.12f), upper + new Vector2(0.12f));
                GameMain.World.QueryAABB(collect, ref bounds);
                Queries = 1;
            }
            if (settings.BodyCollision && needsBodies)
                foreach (Limb limb in character.AnimController.Limbs)
                {
                    if (limb?.body?.FarseerBody == null || limb.IsSevered || !limb.body.Enabled)
                        continue;
                    // 手臂摆得比裙子勤，掺进来只会把布推得乱抖，碰撞里直接不认手臂。
                    if (limb.type == LimbType.LeftArm || limb.type == LimbType.RightArm
                        || limb.type == LimbType.LeftForearm || limb.type == LimbType.RightForearm
                        || limb.type == LimbType.LeftHand || limb.type == LimbType.RightHand)
                        continue;
                    Body source = limb.body.FarseerBody;
                    if (source.FixtureList.Count == 0)
                        continue;
                    if (!limbs.TryGetValue(limb, out Proxy proxy))
                    {
                        proxy = new Proxy
                        {
                            Body = Solver.Physics.CreateBody(source.Position, source.Rotation, BodyType.Kinematic, false)
                        };
                        proxy.Tag.Host = limb;
                        proxy.Tag.Core = limb.type == LimbType.Torso || limb.type == LimbType.Waist;
                        proxy.Tag.Leg = limb.type == LimbType.LeftThigh || limb.type == LimbType.RightThigh
                            || limb.type == LimbType.LeftLeg || limb.type == LimbType.RightLeg
                            || limb.type == LimbType.LeftFoot || limb.type == LimbType.RightFoot;
                        proxy.Body.UserData = proxy.Tag;
                        foreach (Fixture fixture in source.FixtureList)
                            Clone(fixture, proxy.Body, ClothRigidWorld.BodyProxyCategory);
                        limbs.Add(limb, proxy);
                    }
                    proxy.Stamp = stamp;
                    Sync(proxy, source.Position, source.Rotation);
                    foreach (ClothRigidRig rig in Solver.Rigs)
                        rig.CalibrateBody(proxy.Body, proxy.Tag);
                }
            oldFixtures.Clear();
            oldLimbs.Clear();
            foreach (var pair in environment)
            if (pair.Value.Stamp != stamp)
                oldFixtures.Add(pair.Key);
            foreach (var pair in limbs)
            if (pair.Value.Stamp != stamp)
                oldLimbs.Add(pair.Key);
            foreach (Fixture f in oldFixtures)
            {
                Remove(environment[f]);
                environment.Remove(f);
            }
            foreach (Limb l in oldLimbs)
            {
                Remove(limbs[l]);
                limbs.Remove(l);
            }
        }

        private bool Collect(Fixture source)
        {
            if (!seen.Add(source) || source.IsSensor || !source.Body.Enabled || (source.CollisionCategories & Solid) == 0)
                return true;
            object owner = source.Body.UserData;
            bool platform = false;
            Door door = null;
            if (owner is Structure structure)
            {
                if (structure.Removed || structure.DisableCollision || structure.Submarine != character.Submarine
                    || (!structure.HasBody && structure.StairDirection == Direction.None))
                    return true;
                platform = structure.IsPlatform;
            }
            else if (owner is Item item)
            {
                if (item.Removed || item.Submarine != character.Submarine || item.ParentInventory != null)
                    return true;
                door = item.GetComponent<Door>();
                if (door != null && !door.Impassable && (door.OpenState >= 1 || door.IsBroken))
                    return true;
            }
            else if (owner is Submarine)
            {
                if (character.Submarine != null)
                    return true;
            }
            else if (character.Submarine != null || owner is Limb || owner is Character)
                return true;
            if (!environment.TryGetValue(source, out Proxy proxy))
            {
                if (environment.Count >= 96)
                    return true;
                proxy = new Proxy
                {
                    Body = Solver.Physics.CreateBody(source.Body.Position, source.Body.Rotation, BodyType.Kinematic, false)
                };
                proxy.Body.UserData = proxy.Tag;
                environment.Add(source, proxy);
            }
            proxy.Stamp = stamp;
            proxy.Tag.OneWay = platform;
            if (door != null && !door.Impassable)
            {
                // 门的角色碰撞体不随贴图逐步缩短，衣料副本按可见门板创建真 Fixture。
                Rectangle r = door.doorRect;
                if (door.IsConvexHullHorizontal)
                    r.Width = (int)(r.Width * (1 - door.OpenState));
                else
                    r.Height = (int)(r.Height * (1 - door.OpenState));
                if (r.Width <= 0 || r.Height <= 0)
                {
                    proxy.Stamp = 0;
                    return true;
                }
                bool first = proxy.Fixture == null;
                if (first || r.Width != proxy.DoorWidth || r.Height != proxy.DoorHeight)
                {
                    if (proxy.Fixture != null)
                        proxy.Body.Remove(proxy.Fixture);
                    proxy.Fixture = proxy.Body.CreateRectangle(r.Width * 0.01f, r.Height * 0.01f, 0, Vector2.Zero,
                        ClothRigidWorld.ProxyCategory, ClothRigidWorld.ClothCategory);
                    proxy.Fixture.Friction = source.Friction;
                    proxy.DoorWidth = r.Width;
                    proxy.DoorHeight = r.Height;
                }
                Vector2 center = new Vector2(r.X + r.Width * 0.5f, r.Y - r.Height * 0.5f) * 0.01f;
                if (first)
                    proxy.Body.SetTransform(center, 0);
                Sync(proxy, center, 0);
            }
            else
            {
                if (proxy.Fixture == null || !ReferenceEquals(proxy.SourceShape, source.Shape))
                {
                    if (proxy.Fixture != null)
                        proxy.Body.Remove(proxy.Fixture);
                    proxy.Fixture = Clone(source, proxy.Body);
                    proxy.SourceShape = source.Shape;
                }
                if (platform && source.Shape is PolygonShape polygon)
                {
                    Vector2 top = polygon.Vertices[0];
                    foreach (Vector2 v in polygon.Vertices)
                    if (v.Y > top.Y)
                        top = v;
                    proxy.Tag.LocalTop = top;
                }
                Sync(proxy, source.Body.Position, source.Body.Rotation);
            }
            return true;
        }
        private static Fixture Clone(Fixture source, Body body, Category category = ClothRigidWorld.ProxyCategory)
        {
            Fixture fixture = source.CloneOnto(body);
            fixture.CollisionGroup = 0;
            fixture.IsSensor = false;
            body.CollisionCategories = category;
            body.CollidesWith = ClothRigidWorld.ClothCategory;
            fixture.UserData = null;
            return fixture;
        }
        private void Sync(Proxy proxy, Vector2 position, float angle)
        {
            proxy.Tag.PreviousPosition = proxy.Body.Position;
            proxy.Tag.PreviousAngle = proxy.Body.Rotation;
            if (Vector2.DistanceSquared(position, proxy.Body.Position) > 0.64f)
            {
                proxy.Body.SetTransform(position, angle);
                proxy.Body.ResetDynamics();
                proxy.Tag.PreviousPosition = position;
                proxy.Tag.PreviousAngle = angle;
                proxy.Tag.TargetPosition = position;
                proxy.Tag.TargetAngle = angle;
                proxy.Tag.HasTarget = true;
                return;
            }
            // 和布料 Anchor 同理：拿「代理当前位置→目标」求速度会逐帧跳变，
            // 接触点的相对速度跟着跳，布料就被反复推拉。按上一帧目标差分才连续。
            Vector2 velocity = proxy.Tag.HasTarget
                ? (position - proxy.Tag.TargetPosition) / dt
                : (position - proxy.Body.Position) / dt;
            float angular = proxy.Tag.HasTarget
                ? ClothPose.Wrap(angle - proxy.Tag.TargetAngle) / dt
                : ClothPose.Wrap(angle - proxy.Body.Rotation) / dt;
            proxy.Tag.TargetPosition = position;
            proxy.Tag.TargetAngle = angle;
            proxy.Tag.HasTarget = true;
            proxy.Body.LinearVelocity = velocity;
            proxy.Body.AngularVelocity = angular;
            proxy.Body.IgnoreCCD = velocity.LengthSquared() < 0.04f && Math.Abs(angular) < 0.1f;
        }
        private void Remove(Proxy proxy)
        {
            if (proxy.Body.World == Solver.Physics)
                Solver.Physics.Remove(proxy.Body);
        }
        internal void ClearProxies()
        {
            foreach (Proxy p in environment.Values)
                Remove(p);
            foreach (Proxy p in limbs.Values)
                Remove(p);
            environment.Clear();
            limbs.Clear();
        }
        internal void RebaseBodyProxies()
        {
            // 身体瞬间转面时，副本也要同时到位，不能从旧姿势扫过去把裙子撞飞。
            foreach (var pair in limbs)
            {
                Body source = pair.Key.body?.FarseerBody;
                if (source == null)
                    continue;
                Proxy proxy = pair.Value;
                proxy.Body.Enabled = false;
                proxy.Body.SetTransform(source.Position, source.Rotation);
                proxy.Body.ResetDynamics();
                proxy.Body.Enabled = true;
                proxy.Tag.PreviousPosition = proxy.Tag.TargetPosition = source.Position;
                proxy.Tag.PreviousAngle = proxy.Tag.TargetAngle = source.Rotation;
            }
        }
        public void Dispose()
        {
            ClearProxies();
            Solver.Dispose();
        }
    }
}
