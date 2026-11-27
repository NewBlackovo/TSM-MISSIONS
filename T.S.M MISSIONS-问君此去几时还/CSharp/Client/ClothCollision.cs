using System;
using System.Collections.Generic;
using FarseerPhysics.Collision;
using FarseerPhysics.Collision.Shapes;
using FarseerPhysics.Common;
using FarseerPhysics.Dynamics;
using Microsoft.Xna.Framework;

namespace TSM.Cloth
{
    internal static class ClothGeometry
    {
        internal static Vector2 World(Vector2 p, Transform t)
            => new(t.p.X + t.q.Real * p.X - t.q.Imaginary * p.Y,
                t.p.Y + t.q.Imaginary * p.X + t.q.Real * p.Y);
        internal static Vector2 Local(Vector2 p, Transform t)
        {
            p -= t.p;
            return new Vector2(t.q.Real * p.X + t.q.Imaginary * p.Y,
                -t.q.Imaginary * p.X + t.q.Real * p.Y);
        }
        internal static Vector2 Nearest(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 d = b - a;
            float l = d.LengthSquared();
            return l < 0.0000001f ? a : a + d * Math.Clamp(Vector2.Dot(p - a, d) / l, 0, 1);
        }

        internal static bool Capsule(ref Vector2 p, Vector2 from, Vector2 a, Vector2 b, float radius, bool sweep)
        {
            bool hit = false;
            Vector2 nearest = Nearest(p, a, b), delta = p - nearest;
            float squaredDistance = delta.LengthSquared();
            if (squaredDistance < radius * radius)
            {
                float distance = MathF.Sqrt(squaredDistance);
                Vector2 normal = distance > 0.000001f ? delta / distance : from - Nearest(from, a, b);
                if (normal.LengthSquared() < 0.000001f)
                {
                    Vector2 axis = b - a;
                    normal = axis.LengthSquared() > 0.000001f ? Vector2.Normalize(new Vector2(-axis.Y, axis.X)) : Vector2.UnitY;
                }
                else
                    normal.Normalize();
                p = nearest + normal * radius;
                hit = true;
            }
            if (!sweep)
                return hit;
            Vector2 motion = p - from;
            if (motion.LengthSquared() < radius * radius)
                return hit;
            // 先找线段的膨胀侧面，再找两个圆端帽，不能只测终点。
            Vector2 edge = b - a;
            float edgeLength = edge.Length();
            float earliest = 2;
            Vector2 bestNormal = Vector2.Zero;
            if (edgeLength > 0.000001f)
            {
                Vector2 tangent = edge / edgeLength, normal = new(-tangent.Y, tangent.X);
                float start = Vector2.Dot(from - a, normal), end = Vector2.Dot(p - a, normal);
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    float plane = radius * sign;
                    if ((start - plane) * sign <= 0 || (end - plane) * sign >= 0)
                        continue;
                    float time = (plane - start) / (end - start);
                    float along = Vector2.Dot(from + motion * time - a, tangent);
                    if (along >= 0 && along <= edgeLength && time < earliest)
                    {
                        earliest = time;
                        bestNormal = normal * sign;
                    }
                }
            }
            CircleTime(a);
            if (edgeLength > 0.000001f)
                CircleTime(b);
            if (earliest <= 1)
            {
                Vector2 rest = motion * (1 - earliest);
                rest -= bestNormal * Math.Min(0, Vector2.Dot(rest, bestNormal));
                p = from + motion * earliest + bestNormal * 0.0001f + rest;
                hit = true;
            }
            return hit;

            void CircleTime(Vector2 center)
            {
                Vector2 relative = from - center;
                float aa = motion.LengthSquared(), bb = Vector2.Dot(relative, motion);
                float cc = relative.LengthSquared() - radius * radius;
                float disc = bb * bb - aa * cc;
                if (cc <= 0 || bb >= 0 || disc < 0 || aa < 0.0000001f)
                    return;
                float time = (-bb - MathF.Sqrt(disc)) / aa;
                if (time >= 0 && time <= 1 && time < earliest)
                {
                    earliest = time;
                    bestNormal = Vector2.Normalize(from + motion * time - center);
                }
            }
        }
    }

    internal sealed class ClothObstacle
    {
        internal Fixture Fixture;
        private Transform transform;
        private PolygonShape polygon;
        private CircleShape circle;
        private EdgeShape edge;
        private ChainShape chain;
        private bool box, oneWay;
        private Vector2 min, max;
        private readonly Vector2[] boxVertices = new Vector2[4];
        private readonly Vector2[] boxNormals = { -Vector2.UnitY, Vector2.UnitX, Vector2.UnitY, -Vector2.UnitX };

        internal void Set(Fixture fixture, bool platform = false)
        {
            Fixture = fixture;
            box = false;
            oneWay = platform;
            fixture.Body.GetTransform(out transform);
            polygon = fixture.Shape as PolygonShape;
            circle = fixture.Shape as CircleShape;
            edge = fixture.Shape as EdgeShape;
            chain = fixture.Shape as ChainShape;
        }

        internal void SetBox(Vector2 lower, Vector2 upper)
        {
            box = true;
            oneWay = false;
            min = lower;
            max = upper;
            boxVertices[0] = new Vector2(min.X, min.Y);
            boxVertices[1] = new Vector2(max.X, min.Y);
            boxVertices[2] = new Vector2(max.X, max.Y);
            boxVertices[3] = new Vector2(min.X, max.Y);
        }

        internal bool Project(ref Vector2 point, Vector2 from, float radius, bool sweep)
        {
            Vector2 p = box ? point : ClothGeometry.Local(point, transform);
            Vector2 old = box ? from : ClothGeometry.Local(from, transform);
            bool hit = false;
            if (box)
                hit = Convex(ref p, old, radius, sweep, boxVertices, boxNormals, false);
            else if (polygon != null)
                hit = Convex(ref p, old, radius, sweep, polygon.Vertices, polygon.Normals, oneWay);
            else if (circle != null)
                hit = ClothGeometry.Capsule(ref p, old, circle.Position, circle.Position, circle.Radius + radius, sweep);
            else if (edge != null)
                hit = ClothGeometry.Capsule(ref p, old, edge.Vertex1, edge.Vertex2, edge.Radius + radius, sweep);
            else if (chain != null)
            {
                // 舱外链形地形先按线段包围框裁剪，远处边不进精确计算。
                for (int i = 0; i < chain.Vertices.Count - 1; i++)
                {
                    Vector2 a = chain.Vertices[i], b = chain.Vertices[i + 1];
                    float left = Math.Min(p.X, old.X) - radius, right = Math.Max(p.X, old.X) + radius;
                    float bottom = Math.Min(p.Y, old.Y) - radius, top = Math.Max(p.Y, old.Y) + radius;
                    if (Math.Max(a.X, b.X) < left || Math.Min(a.X, b.X) > right
                        || Math.Max(a.Y, b.Y) < bottom || Math.Min(a.Y, b.Y) > top)
                        continue;
                    hit |= ClothGeometry.Capsule(ref p, old, a, b, chain.Radius + radius, sweep);
                }
            }
            if (hit)
                point = box ? p : ClothGeometry.World(p, transform);
            return hit;
        }

        private static bool Convex(ref Vector2 p, Vector2 old, float radius, bool sweep,
            IList<Vector2> vertices, IList<Vector2> normals, bool oneWay)
        {
            int count = vertices.Count, closestPlane = 0;
            float maxDistance = float.NegativeInfinity, enter = 0, exit = 1;
            int enterPlane = -1;
            for (int i = 0; i < count; i++)
            {
                Vector2 n = normals[i];
                float d = Vector2.Dot(p - vertices[i], n);
                if (d > maxDistance)
                {
                    maxDistance = d;
                    closestPlane = i;
                }
                if (!sweep)
                    continue;
                float start = Vector2.Dot(old - vertices[i], n) - radius, end = d - radius;
                float change = end - start;
                if (Math.Abs(change) < 0.0000001f)
                {
                    if (start > 0)
                        exit = -1;
                    continue;
                }
                float time = -start / change;
                if (change < 0 && time >= enter)
                {
                    enter = time;
                    enterPlane = i;
                }
                else if (change > 0)
                    exit = Math.Min(exit, time);
            }
            if (oneWay)
            {
                int face = 0;
                for (int i = 1; i < count; i++)
                if (normals[i].Y > normals[face].Y)
                    face = i;
                Vector2 n = normals[face];
                float oldHeight = Vector2.Dot(old - vertices[face], n);
                if (oldHeight < radius * 0.5f || Vector2.Dot(p - old, n) >= 0)
                    return false;
                // 只在平台实体宽度内响应，边缘和底面不生成空气墙。
                if (p.X < Math.Min(vertices[face].X, vertices[(face + 1) % count].X) - radius
                    || p.X > Math.Max(vertices[face].X, vertices[(face + 1) % count].X) + radius)
                    return false;
                float height = Vector2.Dot(p - vertices[face], n);
                if (height >= radius)
                    return false;
                p += n * (radius - height);
                return true;
            }
            if (sweep && enterPlane >= 0 && enter >= 0 && enter <= exit && enter <= 1)
            {
                Vector2 n = normals[enterPlane], motion = p - old;
                Vector2 rest = motion * (1 - enter);
                rest -= n * Math.Min(0, Vector2.Dot(rest, n));
                p = old + motion * enter + n * 0.0001f + rest;
                return true;
            }
            if (maxDistance <= 0)
            {
                p += normals[closestPlane] * (radius - maxDistance);
                return true;
            }
            Vector2 closest = default;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                Vector2 q = ClothGeometry.Nearest(p, vertices[i], vertices[(i + 1) % count]);
                float distance = Vector2.DistanceSquared(p, q);
                if (distance < nearest)
                {
                    nearest = distance;
                    closest = q;
                }
            }
            if (nearest >= radius * radius)
                return false;
            Vector2 delta = p - closest;
            float length = MathF.Sqrt(nearest);
            Vector2 normal = length > 0.000001f ? delta / length : normals[closestPlane];
            p += normal * (radius - length);
            return true;
        }
    }
}
