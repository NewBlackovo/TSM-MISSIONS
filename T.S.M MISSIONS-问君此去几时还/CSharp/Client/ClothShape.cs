using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;

namespace TSM.Cloth
{
    // 只收敛显示形变，不把显示网格的纠正再喂回刚体，免得往稳定的碰撞里灌能量。
    internal static class ClothShape
    {
        internal static float Limit(Vector2[] rest, Vector2[] moved, int[] quads, float minArea, float minSpan)
        {
            double limit = 1;
            for (int i = 0; i < quads.Length; i += 4)
            {
                int a = quads[i], b = quads[i + 1], c = quads[i + 2], d = quads[i + 3];
                if (minArea > 0)
                {
                    Triangle(a, b, c);
                    Triangle(b, d, c);
                }
                if (minSpan > 0)
                {
                    Edge(a, b);
                    Edge(c, d);
                    Edge(a, c);
                    Edge(b, d);
                }
            }
            return (float)Math.Clamp(limit, 0, 1);

            void Edge(int a, int b)
            {
                Vector2 r = rest[b] - rest[a], delta = moved[b] - moved[a] - r;
                double shortening = Vector2.Dot(delta, r);
                if (shortening < 0)
                    limit = Math.Min(limit, (1 - minSpan) * r.LengthSquared() / -shortening * 0.999);
            }
            void Triangle(int ia, int ib, int ic)
            {
                Vector2 u = rest[ib] - rest[ia], v = rest[ic] - rest[ia];
                Vector2 du = moved[ib] - moved[ia] - u, dv = moved[ic] - moved[ia] - v;
                double area = Cross(u, v), sign = Math.Sign(area);
                if (sign == 0)
                {
                    limit = 0;
                    return;
                }
                double a = Cross(du, dv) * sign;
                double b = (Cross(u, dv) + Cross(du, v)) * sign;
                double c = Math.Abs(area) * (1 - minArea);
                if (Math.Abs(a) < 1e-14)
                {
                    if (b < 0)
                        Root(-c / b);
                    return;
                }
                double discriminant = b * b - 4 * a * c;
                if (discriminant < 0)
                    return;
                double sqrt = Math.Sqrt(discriminant);
                Root((-b - sqrt) / (2 * a));
                Root((-b + sqrt) / (2 * a));
            }
            void Root(double root)
            {
                if (root >= 0 && root <= 1)
                    limit = Math.Min(limit, root * 0.999);
            }
        }
        internal static float Apply(Vector2[] rest, Vector2[] moved, int[] quads, float minArea, float minSpan)
        {
            float limit = Limit(rest, moved, quads, minArea, minSpan);
            if (limit < 1)
                for (int i = 0; i < moved.Length; i++)
                    moved[i] = Vector2.Lerp(rest[i], moved[i], limit);
            return limit;
        }
        private static double Cross(Vector2 a, Vector2 b) => (double)a.X * b.Y - (double)a.Y * b.X;
    }

    internal sealed class ClothMeshGroup
    {
        internal readonly ClothModel[] Models;
        internal readonly Rectangle[] StaticRects;
        internal readonly int VertexCount;
        internal ClothMeshGroup(ClothModel[] models)
        {
            if (models.Length == 0 || models.Length > 16)
                throw new FormatException("A sprite needs 1..16 cloth regions.");
            Models = models;
            foreach (ClothModel model in models)
                if (model.Profile.Source != models[0].Profile.Source)
                    throw new FormatException("Mixed cloth sprite crops.");
            ClothSettings.Validate(models.Select(m => m.Profile).ToArray());
            if (models.Length == 1)
                StaticRects = models[0].StaticRects;
            else
            {
                var xs = new SortedSet<int> { 0, models[0].Profile.Source.Width };
                var ys = new SortedSet<int> { 0, models[0].Profile.Source.Height };
                foreach (ClothModel model in models)
                {
                    Rectangle r = model.Profile.Region;
                    xs.Add(r.Left);
                    xs.Add(r.Right);
                    ys.Add(r.Top);
                    ys.Add(r.Bottom);
                }
                int[] x = xs.ToArray(), y = ys.ToArray();
                var rectangles = new List<Rectangle>();
                for (int j = 1; j < y.Length; j++)
                    for (int i = 1; i < x.Length; i++)
                    {
                        var tile = new Rectangle(x[i - 1], y[j - 1], x[i] - x[i - 1], y[j] - y[j - 1]);
                        if (!models.Any(m => m.Profile.Region.Contains(tile)))
                            rectangles.Add(tile);
                    }
                StaticRects = rectangles.ToArray();
            }
            VertexCount = StaticRects.Length * 8 + models.Sum(m => m.Quads.Length * 2);
        }
    }
}
