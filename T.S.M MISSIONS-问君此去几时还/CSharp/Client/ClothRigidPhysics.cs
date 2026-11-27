using System;
using System.Collections.Generic;
using FarseerPhysics;
using FarseerPhysics.Collision;
using FarseerPhysics.Collision.Shapes;
using FarseerPhysics.Common;
using FarseerPhysics.Dynamics;
using FarseerPhysics.Dynamics.Contacts;
using FarseerPhysics.Dynamics.Joints;
using Microsoft.Xna.Framework;

namespace TSM.Cloth
{
    internal sealed class ClothProxyTag
    {
        internal object Host;
        internal bool OneWay;
        internal bool Core, Leg;
        internal Vector2 LocalTop, PreviousPosition;
        internal float PreviousAngle;
        internal Vector2 TargetPosition;
        internal float TargetAngle;
        internal bool HasTarget;
    }

    internal sealed class ClothOutlineContact
    {
        internal readonly ClothRigidRig.Cell Cell;
        internal readonly Vector2 MidPixel, NormalPixel;
        internal readonly bool Hem;
        internal readonly Fixture Fixture;
        private readonly Shape calibrationShape;
        private readonly Dictionary<object, float> allowances = new();

        internal ClothOutlineContact(ClothRigidRig.Cell cell, Fixture fixture, Vector2 a, Vector2 b)
        {
            Cell = cell;
            Fixture = fixture;
            MidPixel = (a + b) * 0.5f;
            Vector2 center = Vector2.Zero;
            foreach (Vector2 p in cell.Rig.Model.Profile.CollisionPolygon)
                center += p;
            center /= cell.Rig.Model.Profile.CollisionPolygon.Length;
            Vector2 d = b - a, normal = Vector2.Normalize(new Vector2(d.Y, -d.X));
            if (Vector2.Dot(normal, center - MidPixel) > 0)
                normal = -normal;
            NormalPixel = normal;
            var profile = cell.Rig.Model.Profile;
            Hem = profile.Kind == "skirt" && MidPixel.Y >= profile.Region.Y + profile.Region.Height * profile.HemOpenFrom;
            calibrationShape = fixture.Shape.Clone();
            calibrationShape.Radius += profile.RestOverlapTolerance * cell.Rig.Model.Pose.Scale;
        }
        internal void Calibrate(Body body, ClothProxyTag proxy)
        {
            if (proxy.Host == null || allowances.ContainsKey(proxy.Host))
                return;
            ClothPose pose = Cell.Rig.Model.Pose;
            var clothTransform = new Transform(pose.Point(Cell.RestCenter), pose.Angle);
            var bodyTransform = new Transform(proxy.TargetPosition, proxy.TargetAngle);
            bool overlaps = false;
            foreach (Fixture other in body.FixtureList)
                for (int child = 0; child < other.Shape.ChildCount; child++)
                    overlaps |= FarseerPhysics.Collision.Collision.TestOverlap(calibrationShape, 0, other.Shape, child,
                        ref clothTransform, ref bodyTransform);
            allowances[proxy.Host] = overlaps ? Projection(body, bodyTransform, pose) : float.NegativeInfinity;
        }
        internal bool Allows(Body body, ClothProxyTag proxy)
        {
            if (proxy.Host == null || !allowances.TryGetValue(proxy.Host, out float baseline)
                || float.IsNegativeInfinity(baseline))
                return true;
            body.GetTransform(out var transform);
            // 原画本来就遮住的身体允许重叠；只有继续向轮廓外撑开，才启用真实接触。
            return Projection(body, transform, Cell.Rig.Model.Pose)
                > baseline + Cell.Rig.Model.Profile.RestOverlapTolerance;
        }
        private float Projection(Body body, Transform transform, ClothPose pose)
        {
            Vector2 n = Vector2.Normalize(ClothPose.Rotate(pose.LocalDelta(NormalPixel), pose.Angle));
            float support = float.NegativeInfinity;
            foreach (Fixture f in body.FixtureList)
            {
                Shape shape = f.Shape;
                if (shape is CircleShape circle)
                    support = Math.Max(support, Vector2.Dot(World(circle.Position, transform), n) + circle.Radius);
                else if (shape is PolygonShape polygon)
                {
                    foreach (Vector2 v in polygon.Vertices)
                        support = Math.Max(support, Vector2.Dot(World(v, transform), n) + polygon.Radius);
                }
                else if (shape is EdgeShape edge)
                    support = Math.Max(support, Math.Max(Vector2.Dot(World(edge.Vertex1, transform), n),
                        Vector2.Dot(World(edge.Vertex2, transform), n)) + edge.Radius);
            }
            return (support - Vector2.Dot(pose.Point(Cell.Rig.Model.Profile.RestPoint(MidPixel)), n)) / pose.Scale;
        }
        private static Vector2 World(Vector2 p, Transform t)
            => new(t.p.X + t.q.Real * p.X - t.q.Imaginary * p.Y,
                t.p.Y + t.q.Imaginary * p.X + t.q.Real * p.Y);
    }

    internal sealed class ClothRigidWorld : IDisposable
    {
        internal const Category ClothCategory = Category.Cat2, ProxyCategory = Category.Cat1, BodyProxyCategory = Category.Cat3;
        internal readonly World Physics = new(Vector2.Zero);
        internal readonly List<ClothRigidRig> Rigs = new();
        private SolverIterations iterations = new()
        {
            VelocityIterations = 8,
            PositionIterations = 4,
            TOIVelocityIterations = 8,
            TOIPositionIterations = 10
        };
        internal int TouchingContacts
        {
            get; private set;
        }
        internal float NormalImpulse
        {
            get; private set;
        }
        internal int BodyCount
        {
            get
            {
                int n = 0;
                foreach (ClothRigidRig r in Rigs)
                    n += r.DynamicBodies.Count;
                return n;
            }
        }
        internal int JointCount
        {
            get
            {
                int n = 0;
                foreach (ClothRigidRig r in Rigs)
                    n += r.Joints.Count;
                return n;
            }
        }

        internal ClothRigidWorld()
        {
            Physics.ContactManager.ContactFilter = Filter;
            Physics.ContactManager.PreSolve = BeforeSolve;
        }
        internal ClothRigidRig Add(ClothModel model, object host)
        {
            var rig = new ClothRigidRig(this, model, host);
            Rigs.Add(rig);
            return rig;
        }
        internal void Remove(ClothRigidRig rig)
        {
            rig.Dispose();
            Rigs.Remove(rig);
        }
        internal void Step(Vector2 gravity, float dt)
        {
            Physics.Gravity = gravity;
            foreach (ClothRigidRig rig in Rigs)
                foreach (ClothRigidRig.Cell cell in rig.DynamicBodies)
                {
                    Vector2 predicted = cell.Body.LinearVelocity + gravity * (dt * cell.Body.GravityScale);
                    float travelSpeed = predicted.Length() + Math.Abs(cell.Body.AngularVelocity) * cell.SweepRadius;
                    // 静止接触照常解算；只在快速运动时跑 CCD，避免引擎 TOI 为每个静止接触反复分配代理。
                    cell.Body.IgnoreCCD = travelSpeed < 0.2f;
                }
            // 与游戏相同的 Farseer 接触/摩擦/关节求解，不再把顶点手动推出碰撞体。
            for (int substep = 0; substep < 2; substep++)
            {
                // Farseer 每步会清外力；两个子步都要消掉相对摆速，不能只阻尼半帧。
                foreach (ClothRigidRig rig in Rigs)
                    rig.ApplyMotionDamping();
                Physics.Step(dt * 0.5f, ref iterations);
            }
            TouchingContacts = 0;
            NormalImpulse = 0;
            for (Contact c = Physics.ContactList.Next; c != Physics.ContactList; c = c.Next)
            {
                if (!c.Enabled || !c.IsTouching)
                    continue;
                TouchingContacts++;
                for (int i = 0; i < c.Manifold.PointCount; i++)
                    NormalImpulse += c.Manifold.Points[i].NormalImpulse;
            }
            foreach (ClothRigidRig rig in Rigs)
                rig.Capture();
        }
        private static bool Filter(Fixture a, Fixture b)
        {
            ClothRigidRig.Cell cell = a.Body.UserData as ClothRigidRig.Cell ?? b.Body.UserData as ClothRigidRig.Cell;
            ClothProxyTag proxy = a.Body.UserData as ClothProxyTag ?? b.Body.UserData as ClothProxyTag;
            if (cell == null || proxy == null || proxy.Host == null)
                return true;
            if (cell.Root && ReferenceEquals(cell.Rig.Host, proxy.Host))
                return false;
            // 裙摆要能被抬腿/蹲下撑起来，不再把 Hem 与腿的接触一刀切掉。
            if (cell.Rig.Model.Profile.Kind == "skirt" && cell.Root && proxy.Core)
                return false;
            return true;
        }
        private static void BeforeSolve(Contact contact, ref Manifold oldManifold)
        {
            Fixture proxyFixture = contact.FixtureA.Body.UserData is ClothProxyTag ? contact.FixtureA : contact.FixtureB;
            if (proxyFixture.Body.UserData is not ClothProxyTag proxy)
                return;
            Fixture clothFixture = proxyFixture == contact.FixtureA ? contact.FixtureB : contact.FixtureA;
            if (clothFixture.UserData is ClothOutlineContact outline && !outline.Allows(proxyFixture.Body, proxy))
            {
                contact.Enabled = false;
                return;
            }
            if (!proxy.OneWay)
                return;
            if (clothFixture.Body.UserData is not ClothRigidRig.Cell cell)
                return;
            Vector2 up = ClothPose.Rotate(Vector2.UnitY, proxyFixture.Body.Rotation);
            Vector2 oldUp = ClothPose.Rotate(Vector2.UnitY, proxy.PreviousAngle);
            Vector2 oldTop = proxy.PreviousPosition + ClothPose.Rotate(proxy.LocalTop, proxy.PreviousAngle);
            contact.GetWorldManifold(out Vector2 normal, out _);
            if (proxyFixture != contact.FixtureA)
                normal = -normal;
            if (Vector2.Dot(normal, up) < 0.45f || Vector2.Dot(cell.PreviousPosition - oldTop, oldUp) < -0.005f)
                contact.Enabled = false;
        }
        internal void Transform(Vector2 origin, Vector2 center, float angle)
        {
            foreach (ClothRigidRig rig in Rigs)
                rig.Transform(origin, center, angle);
        }
        public void Dispose()
        {
            Physics.Clear();
            Rigs.Clear();
        }
    }

    internal sealed class ClothRigidRig : IDisposable
    {
        internal sealed class Cell
        {
            internal ClothRigidRig Rig;
            internal Body Body;
            internal Vector2 CenterPixel, RestCenter, PreviousPosition;
            internal Vector2[] Polygon;
            internal int X, Y;
            internal bool Root;
            internal float SweepRadius;
            internal readonly List<ClothOutlineContact> Outline = new();
        }
        internal readonly ClothRigidWorld Owner;
        internal readonly ClothModel Model;
        internal readonly object Host;
        internal readonly List<Cell> DynamicBodies = new();
        internal readonly List<Joint> Joints = new();
        internal Body Anchor;
        private Cell[,] grid;
        private ClothPose shapePose;
        private float motionDamping;
        private readonly Dictionary<Cell, bool> reached = new();
        private readonly Queue<Cell> queue = new();
        internal int Rebuilds
        {
            get; private set;
        }
        internal int Resets
        {
            get; private set;
        }
        private Vector2 anchorTarget;
        private float anchorTargetAngle;
        private bool hasAnchorTarget;

        internal ClothRigidRig(ClothRigidWorld owner, ClothModel model, object host)
        {
            Owner = owner;
            Model = model;
            Host = host;
            try
            {
                Build(model.Pose);
            }
            catch { ClearBodies(); throw; }
        }

        private void Build(ClothPose pose)
        {
            shapePose = pose;
            Model.Reset(pose);
            ClothProfile p = Model.Profile;
            grid = new Cell[p.RigidColumns, p.RigidRows];
            Anchor = Owner.Physics.CreateBody(pose.Position, pose.Angle, BodyType.Kinematic, false);
            float dx = (float)p.Region.Width / p.RigidColumns, dy = (float)p.Region.Height / p.RigidRows;
            for (int y = 0; y < p.RigidRows; y++)
                for (int x = 0; x < p.RigidColumns; x++)
                {
                    float left = p.Region.X + x * dx, top = p.Region.Y + y * dy;
                    List<Vector2> polygon = Clip(p.CollisionPolygon, left, top, left + dx, top + dy);
                    if (polygon.Count < 3 || Math.Abs(Area(polygon)) < 1)
                        continue;
                    Vector2 center = Vector2.Zero;
                    foreach (Vector2 v in polygon)
                        center += v;
                    center /= polygon.Count;
                    Vector2 restCenter = p.RestPoint(center);
                    var vertices = new Vertices();
                    foreach (Vector2 v in polygon)
                        vertices.Add(pose.LocalDelta(p.RestPoint(v) - restCenter));
                    vertices.ForceCounterClockWise();
                    Body body = Owner.Physics.CreateBody(pose.Point(restCenter), pose.Angle, BodyType.Dynamic, false);
                    var cell = new Cell
                    {
                        Rig = this,
                        Body = body,
                        CenterPixel = center,
                        RestCenter = restCenter,
                        Polygon = polygon.ToArray(),
                        X = x,
                        Y = y,
                        PreviousPosition = body.Position
                    };
                    DynamicBodies.Add(cell);
                    body.CreatePolygon(vertices, p.Density, ClothRigidWorld.ClothCategory,
                        p.EnvironmentCollision ? ClothRigidWorld.ProxyCategory : Category.None);
                    body.LinearDamping = p.Damping;
                    body.AngularDamping = p.AngularDamping;
                    body.IsBullet = true;
                    body.SleepingAllowed = false;
                    Fixture f = body.FixtureList[0];
                    f.CollisionGroup = -1;
                    f.Friction = p.Friction;
                    f.Restitution = 0.02f;
                    f.Shape.Radius = Math.Min(0.006f, Math.Max(0.001f, p.Thickness * pose.Scale));
                    // 面积用于质量和环境接触；身体只接触原画外边界，不能把整块投影当成实心裙板。
                    for (int e = 0; p.BodyCollision && e < p.CollisionPolygon.Length; e++)
                    {
                        Vector2 a = p.CollisionPolygon[e], b = p.CollisionPolygon[(e + 1) % p.CollisionPolygon.Length];
                        if (!ClipSegment(ref a, ref b, left, top, left + dx, top + dy) || Vector2.DistanceSquared(a, b) < 0.01f)
                            continue;
                        Vector2 la = pose.LocalDelta(p.RestPoint(a) - restCenter), lb = pose.LocalDelta(p.RestPoint(b) - restCenter);
                        Vector2 n = Vector2.Normalize(new Vector2(-(lb - la).Y, (lb - la).X)) * (p.Thickness * pose.Scale * 0.5f);
                        var strip = new Vertices { la + n, lb + n, lb - n, la - n };
                        strip.ForceCounterClockWise();
                        Fixture rim = body.CreatePolygon(strip, 0, ClothRigidWorld.ClothCategory, ClothRigidWorld.BodyProxyCategory);
                        rim.Friction = p.Friction;
                        rim.Restitution = 0;
                        rim.CollisionGroup = -1;
                        rim.Shape.Radius = Math.Max(0.001f, p.Thickness * pose.Scale * 0.5f);
                        var outline = new ClothOutlineContact(cell, rim, a, b);
                        rim.UserData = outline;
                        cell.Outline.Add(outline);
                    }
                    foreach (Vector2 v in vertices)
                        cell.SweepRadius = Math.Max(cell.SweepRadius, v.Length());
                    grid[x, y] = cell;
                    body.UserData = cell;
                }
            if (DynamicBodies.Count == 0)
                throw new FormatException("Cloth polygon contains no rigid panels.");
            reached.Clear();
            queue.Clear();
            foreach (Cell c in DynamicBodies)
            {
                if (c.Y != 0 || !Section(c.Polygon, true, p.Region.Y, out float lo, out float hi) || hi - lo < 0.1f)
                    continue;
                c.Root = true;
                Hinge(Anchor, c.Body, pose.Point(p.RestPoint(new Vector2((lo + hi) * 0.5f, p.Region.Y))));
                reached[c] = true;
                queue.Enqueue(c);
            }
            if (queue.Count == 0)
                throw new FormatException("Cloth contour must meet the configured root line.");
            var tree = new HashSet<long>();
            while (queue.Count > 0)
            {
                Cell a = queue.Dequeue();
                Visit(a.X - 1, a.Y);
                Visit(a.X + 1, a.Y);
                Visit(a.X, a.Y - 1);
                Visit(a.X, a.Y + 1);
                void Visit(int x, int y)
                {
                    if (x < 0 || y < 0 || x >= p.RigidColumns || y >= p.RigidRows)
                        return;
                    Cell b = grid[x, y];
                    if (b == null || reached.ContainsKey(b) || !CommonEdge(a, b, out Vector2 pixel))
                        return;
                    Hinge(a.Body, b.Body, pose.Point(p.RestPoint(pixel)));
                    reached[b] = true;
                    queue.Enqueue(b);
                    tree.Add(Pair(a, b));
                }
            }
            foreach (Cell a in DynamicBodies)
            {
                if (!reached.ContainsKey(a))
                    throw new FormatException("Detached cloth island.");
                Link(a.X + 1, a.Y);
                Link(a.X, a.Y + 1);
                void Link(int x, int y)
                {
                    if (x >= p.RigidColumns || y >= p.RigidRows)
                        return;
                    Cell b = grid[x, y];
                    if (b == null || tree.Contains(Pair(a, b)) || !CommonEdge(a, b, out _))
                        return;
                    var seam = new DistanceJoint(a.Body, b.Body, a.Body.Position, b.Body.Position, true)
                    {
                        Frequency = p.LateralFrequency,
                        DampingRatio = 0.65f,
                        CollideConnected = false
                    };
                    Owner.Physics.Add(seam);
                    Joints.Add(seam);
                }
            }
            Model.Reset(pose);
            Rebuilds++;

            void Hinge(Body a, Body b, Vector2 point)
            {
                var joint = new RevoluteJoint(a, b, point, true)
                {
                    CollideConnected = false,
                    LimitEnabled = true,
                    LowerLimit = -p.AngleLimit,
                    UpperLimit = p.AngleLimit
                };
                Owner.Physics.Add(joint);
                Joints.Add(joint);
            }
            long Pair(Cell a, Cell b)
            {
                int ia = a.X + a.Y * p.RigidColumns, ib = b.X + b.Y * p.RigidColumns;
                return ((long)Math.Min(ia, ib) << 32) | (uint)Math.Max(ia, ib);
            }
            bool CommonEdge(Cell a, Cell b, out Vector2 point)
            {
                bool horizontal = a.Y != b.Y;
                float edge = horizontal ? p.Region.Y + Math.Max(a.Y, b.Y) * dy : p.Region.X + Math.Max(a.X, b.X) * dx;
                point = default;
                if (!Section(a.Polygon, horizontal, edge, out float a0, out float a1)
                    || !Section(b.Polygon, horizontal, edge, out float b0, out float b1))
                    return false;
                float lo = Math.Max(a0, b0), hi = Math.Min(a1, b1);
                if (hi - lo < 0.1f)
                    return false;
                point = horizontal ? new Vector2((lo + hi) * 0.5f, edge) : new Vector2(edge, (lo + hi) * 0.5f);
                return true;
            }
        }

        internal void Prepare(ClothPose next, float dt, bool water, bool forceReset)
        {
            ClothPose previous = Model.Pose;
            if (next.FlipX != shapePose.FlipX || next.FlipY != shapePose.FlipY
                || Math.Abs(next.Scale - shapePose.Scale) > shapePose.Scale * 0.025f)
            {
                ClearBodies();
                Build(next);
            }
            else if (forceReset || Vector2.DistanceSquared(next.Position, previous.Position) > 0.64f)
                Reset(next);
            Model.BeginFrame(next);
            // Anchor 是 kinematic，靠速度积分推到目标。若拿「当前位置→目标」求速度，
            // 站住不动时速度会在 0 和原速之间逐帧跳，阻尼力跟着抖，布就高频抖。
            // 用「上一帧目标→本帧目标」的差分，速度才等于角色真实速度。
            Vector2 anchorDelta = hasAnchorTarget ? next.Position - anchorTarget : next.Position - Anchor.Position;
            float anchorTurn = hasAnchorTarget ? ClothPose.Wrap(next.Angle - anchorTargetAngle) : ClothPose.Wrap(next.Angle - Anchor.Rotation);
            anchorTarget = next.Position;
            anchorTargetAngle = next.Angle;
            hasAnchorTarget = true;
            Anchor.LinearVelocity = anchorDelta / dt;
            Anchor.AngularVelocity = anchorTurn / dt;
            motionDamping = water ? 0 : Model.Profile.RelativeDamping;
            foreach (Cell cell in DynamicBodies)
            {
                cell.PreviousPosition = cell.Body.Position;
                cell.Body.GravityScale = water ? 0.16f : Model.Profile.GravityScale;
                cell.Body.LinearDamping = water ? 8 : Model.Profile.Damping;
                cell.Body.AngularDamping = water ? 5 : Model.Profile.AngularDamping;
            }
        }
        internal void ApplyMotionDamping()
        {
            if (motionDamping <= 0)
                return;
            foreach (Cell cell in DynamicBodies)
            {
                // 随人物匀速前进不该一直往后拖；只耗散布片相对根部平移的摆动。
                Vector2 force = (Anchor.LinearVelocity - cell.Body.LinearVelocity) * (cell.Body.Mass * motionDamping);
                cell.Body.ApplyForce(force, cell.Body.WorldCenter);
            }
        }
        internal void Reset(ClothPose next)
        {
            foreach (Cell cell in DynamicBodies)
            {
                cell.Body.Enabled = false;
                cell.Body.SetTransform(next.Point(cell.RestCenter), next.Angle);
                cell.Body.ResetDynamics();
                cell.Body.Enabled = true;
                cell.PreviousPosition = cell.Body.Position;
            }
            Anchor.SetTransform(next.Position, next.Angle);
            Anchor.ResetDynamics();
            hasAnchorTarget = false;
            RecreateJoints();
            Model.Reset(next);
            Resets++;
        }
        internal void Capture()
        {
            ClothProfile p = Model.Profile;
            ClothPose current = Model.Pose;
            float extent = Math.Max(p.Region.Width, p.Region.Height) * current.Scale * 5 + 0.1f;
            foreach (Cell cell in DynamicBodies)
            {
                if (!ClothProfile.Finite(cell.Body.Position) || !float.IsFinite(cell.Body.Rotation)
                    || Vector2.DistanceSquared(cell.Body.Position, current.Point(cell.RestCenter)) > extent * extent)
                {
                    Reset(current);
                    return;
                }
            }
            for (int i = 0; i < Model.Pixels.Length; i++)
            {
                Vector2 pixel = Model.Pixels[i];
                if (Model.Mobility[i] == 0)
                {
                    Model.Positions[i] = Model.Targets[i];
                    continue;
                }
                float u = Math.Clamp((pixel.X - p.Region.X) / p.Region.Width, 0, 1);
                float v = Math.Clamp((pixel.Y - p.Region.Y) / p.Region.Height, 0, 1);
                float gx = u * p.RigidColumns - 0.5f, gy = v * p.RigidRows - 0.5f;
                int ix = (int)MathF.Floor(gx), iy = (int)MathF.Floor(gy);
                float tx = gx - ix, ty = gy - iy;
                Vector2 first = Vector2.Lerp(Point(ix, iy, pixel), Point(ix + 1, iy, pixel), tx);
                Vector2 second = Vector2.Lerp(Point(ix, iy + 1, pixel), Point(ix + 1, iy + 1, pixel), tx);
                Vector2 result = Vector2.Lerp(first, second, ty);
                float rootBlend = Math.Clamp(v * p.RigidRows * 2, 0, 1);
                Model.Positions[i] = Vector2.Lerp(Model.RestPositions[i], result, rootBlend * p.MotionScale);
            }
            Model.ShapeBlend = ClothShape.Apply(Model.RestPositions, Model.Positions, Model.Quads, p.MinAreaRatio, p.MinSpanRatio);
        }
        private Vector2 Point(int x, int y, Vector2 pixel)
        {
            x = Math.Clamp(x, 0, Model.Profile.RigidColumns - 1);
            y = Math.Clamp(y, 0, Model.Profile.RigidRows - 1);
            Cell cell = grid[x, y];
            if (cell == null)
            {
                float nearest = float.PositiveInfinity;
                foreach (Cell candidate in DynamicBodies)
                {
                    float d = Vector2.DistanceSquared(candidate.CenterPixel, pixel);
                    if (d < nearest)
                    {
                        nearest = d;
                        cell = candidate;
                    }
                }
            }
            return cell.Body.GetWorldPoint(shapePose.LocalDelta(Model.Profile.RestPoint(pixel) - cell.RestCenter));
        }
        internal void Transform(Vector2 origin, Vector2 center, float angle)
        {
            TransformBody(Anchor);
            foreach (Cell cell in DynamicBodies)
            {
                TransformBody(cell.Body);
                cell.PreviousPosition = cell.Body.Position;
            }
            Model.Transform(origin, center, angle);
            // 关节旧的热启动冲量是世界向量，转面后不能拿它再甩一次衣料。
            RecreateJoints();
            void TransformBody(Body body)
            {
                Vector2 p = center + ClothPose.Rotate(body.Position - origin, angle);
                Vector2 velocity = ClothPose.Rotate(body.LinearVelocity, angle);
                body.Enabled = false;
                body.SetTransform(p, body.Rotation + angle);
                body.LinearVelocity = velocity;
                body.Enabled = true;
            }
        }
        private void RecreateJoints()
        {
            for (int i = 0; i < Joints.Count; i++)
            {
                Joint old = Joints[i], replacement;
                if (old is RevoluteJoint hinge)
                    replacement = new RevoluteJoint(old.BodyA, old.BodyB, hinge.LocalAnchorA, hinge.LocalAnchorB)
                    {
                        ReferenceAngle = hinge.ReferenceAngle,
                        LimitEnabled = hinge.LimitEnabled,
                        LowerLimit = hinge.LowerLimit,
                        UpperLimit = hinge.UpperLimit,
                        CollideConnected = false
                    };
                else if (old is DistanceJoint seam)
                    replacement = new DistanceJoint(old.BodyA, old.BodyB, seam.LocalAnchorA, seam.LocalAnchorB)
                    {
                        Length = seam.Length,
                        Frequency = seam.Frequency,
                        DampingRatio = seam.DampingRatio,
                        CollideConnected = false
                    };
                else
                    throw new InvalidOperationException("Unknown cloth joint.");
                Owner.Physics.Remove(old);
                Owner.Physics.Add(replacement);
                Joints[i] = replacement;
            }
        }
        internal void Impulse(Vector2 velocity)
        {
            foreach (Cell c in DynamicBodies)
                c.Body.ApplyLinearImpulse(velocity * c.Body.Mass);
        }
        internal void CalibrateBody(Body body, ClothProxyTag proxy)
        {
            foreach (Cell cell in DynamicBodies)
                foreach (ClothOutlineContact outline in cell.Outline)
                    outline.Calibrate(body, proxy);
        }
        private void ClearBodies()
        {
            foreach (Cell c in DynamicBodies)
            if (c.Body.World == Owner.Physics)
                Owner.Physics.Remove(c.Body);
            if (Anchor?.World == Owner.Physics)
                Owner.Physics.Remove(Anchor);
            DynamicBodies.Clear();
            Joints.Clear();
            reached.Clear();
            queue.Clear();
        }
        public void Dispose() => ClearBodies();

        private static bool Section(Vector2[] polygon, bool horizontal, float line, out float lo, out float hi)
        {
            lo = float.PositiveInfinity;
            hi = float.NegativeInfinity;
            foreach (Vector2 v in polygon)
            {
                float axis = horizontal ? v.Y : v.X;
                if (Math.Abs(axis - line) > 0.02f)
                    continue;
                float along = horizontal ? v.X : v.Y;
                lo = Math.Min(lo, along);
                hi = Math.Max(hi, along);
            }
            return hi >= lo;
        }
        private static float Area(List<Vector2> polygon)
        {
            float sum = 0;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
                sum += polygon[j].X * polygon[i].Y - polygon[i].X * polygon[j].Y;
            return sum * 0.5f;
        }
        private static List<Vector2> Clip(Vector2[] polygon, float left, float top, float right, float bottom)
        {
            var input = new List<Vector2>(polygon);
            Cut(0, left, true);
            Cut(0, right, false);
            Cut(1, top, true);
            Cut(1, bottom, false);
            return input;
            void Cut(int axis, float line, bool greater)
            {
                var output = new List<Vector2>();
                if (input.Count == 0)
                    return;
                Vector2 previous = input[^1];
                float prev = axis == 0 ? previous.X : previous.Y;
                foreach (Vector2 current in input)
                {
                    float value = axis == 0 ? current.X : current.Y;
                    bool a = greater ? prev >= line : prev <= line, b = greater ? value >= line : value <= line;
                    if (a != b)
                        output.Add(Vector2.Lerp(previous, current, (line - prev) / (value - prev)));
                    if (b)
                        output.Add(current);
                    previous = current;
                    prev = value;
                }
                input = output;
            }
        }
        private static bool ClipSegment(ref Vector2 a, ref Vector2 b, float left, float top, float right, float bottom)
        {
            Vector2 start = a, d = b - a;
            float enter = 0, exit = 1;
            if (!Plane(-d.X, start.X - left) || !Plane(d.X, right - start.X)
                || !Plane(-d.Y, start.Y - top) || !Plane(d.Y, bottom - start.Y))
                return false;
            a = start + d * enter;
            b = start + d * exit;
            return true;
            bool Plane(float direction, float distance)
            {
                if (Math.Abs(direction) < 0.00001f)
                    return distance >= -0.001f;
                float t = distance / direction;
                if (direction < 0)
                    enter = Math.Max(enter, t);
                else
                    exit = Math.Min(exit, t);
                return enter <= exit;
            }
        }
    }
}
