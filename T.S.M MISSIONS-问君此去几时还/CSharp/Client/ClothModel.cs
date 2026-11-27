using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace TSM.Cloth
{
    internal sealed class ClothSettings
    {
        internal bool Enabled, Simulation, BodyCollision, EnvironmentCollision, Mask, DebugBodies, LoadOtherMods;
        internal int MaxActors;
        internal readonly List<ClothProfile> Profiles = new();
        internal readonly List<string> Warnings = new(), RegionFiles = new();

        internal static ClothSettings Load(string directory, IEnumerable<string> otherRegionFiles = null)
        {
            XElement root = XDocument.Load(Path.Combine(directory, "Config", "Cloth.xml")).Root;
            if (root?.Name != "Cloth" || (string)root.Attribute("solver") != "rigid")
                throw new FormatException("Expected Cloth solver=\"rigid\". Replace the old Cloth.xml.");
            var result = new ClothSettings
            {
                Enabled = (bool?)root.Attribute("enabled") ?? true,
                Simulation = (bool?)root.Attribute("simulation") ?? true,
                BodyCollision = (bool?)root.Attribute("bodyCollision") ?? true,
                EnvironmentCollision = (bool?)root.Attribute("environmentCollision") ?? true,
                LoadOtherMods = (bool?)root.Attribute("loadOtherMods") ?? true,
                MaxActors = (int)ClothProfile.Number(root, "maxActors", 12, 1, 32)
            };
            var materials = ReadMaterials(root, new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase));
            result.Profiles.AddRange(ReadOutfits(root, materials));
            string own = Path.GetFullPath(Path.Combine(directory, "Config", "ClothRegions.xml"));
            if (File.Exists(own))
                LoadFile(own, true);
            if (result.LoadOtherMods && otherRegionFiles != null)
                foreach (string file in otherRegionFiles)
                    LoadFile(Path.GetFullPath(file), false);
            if (result.Profiles.Count == 0)
                throw new FormatException("No cloth patches.");
            Validate(result.Profiles);
            return result;

            void LoadFile(string path, bool required)
            {
                if (!File.Exists(path) || result.RegionFiles.Contains(path, StringComparer.OrdinalIgnoreCase))
                    return;
                try
                {
                    if (new FileInfo(path).Length > 2 * 1024 * 1024)
                        throw new FormatException("Cloth region file exceeds 2 MB.");
                    XElement regions = XDocument.Load(path).Root;
                    if (regions?.Name != "ClothRegions" || ((int?)regions.Attribute("version") ?? 1) != 1)
                        throw new FormatException("Expected ClothRegions version=\"1\".");
                    var local = ReadMaterials(regions, materials);
                    var additions = ReadOutfits(regions, local);
                    Validate(result.Profiles.Concat(additions).ToList());
                    result.Profiles.AddRange(additions);
                    result.RegionFiles.Add(path);
                }
                catch (Exception e)
                {
                    if (required)
                        throw new FormatException(path + ": " + e.Message, e);
                    result.Warnings.Add(path + ": " + e.Message);
                }
            }
        }
        private static Dictionary<string, XElement> ReadMaterials(XElement root, Dictionary<string, XElement> inherited)
        {
            var result = new Dictionary<string, XElement>(inherited, StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (XElement material in root.Elements("Material"))
            {
                string id = (string)material.Attribute("id");
                if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
                    throw new FormatException("Missing or duplicate cloth material id.");
                string parent = (string)material.Attribute("inherit");
                XElement combined;
                if (parent != null)
                {
                    if (!result.TryGetValue(parent, out XElement basis))
                        throw new FormatException("Unknown parent cloth material: " + parent);
                    combined = new XElement(basis);
                }
                else
                    combined = result.TryGetValue(id, out XElement currentMaterial) ? new XElement(currentMaterial) : new XElement("Material");
                foreach (XAttribute a in material.Attributes())
                    combined.SetAttributeValue(a.Name, a.Value);
                result[id] = combined;
            }
            return result;
        }
        private static List<ClothProfile> ReadOutfits(XElement root, Dictionary<string, XElement> materials)
        {
            var result = new List<ClothProfile>();
            foreach (XElement outfit in root.Elements("Outfit"))
                foreach (XElement source in outfit.Elements("Patch"))
                {
                    if ((bool?)source.Attribute("enabled") == false)
                        continue;
                    XElement patch = new(source);
                    string material = (string)patch.Attribute("material");
                    if (material != null)
                    {
                        if (!materials.TryGetValue(material, out XElement defaults))
                            throw new FormatException("Unknown cloth material: " + material);
                        foreach (XAttribute a in defaults.Attributes())
                            if (a.Name != "id" && a.Name != "inherit" && patch.Attribute(a.Name) == null)
                                patch.SetAttributeValue(a.Name, a.Value);
                    }
                    result.Add(ClothProfile.Parse(outfit, patch));
                }
            return result;
        }
        internal static void Validate(IReadOnlyList<ClothProfile> profiles)
        {
            if (profiles.Count > 256)
                throw new FormatException("Too many cloth regions.");
            for (int i = 0; i < profiles.Count; i++)
            {
                int sameCount = 1;
                for (int j = 0; j < i; j++)
                {
                    ClothProfile a = profiles[i], b = profiles[j];
                    bool sameSprite = a.Source == b.Source && a.Limb.Equals(b.Limb, StringComparison.OrdinalIgnoreCase)
                        && (a.TextureSuffix.EndsWith(b.TextureSuffix, StringComparison.OrdinalIgnoreCase)
                            || b.TextureSuffix.EndsWith(a.TextureSuffix, StringComparison.OrdinalIgnoreCase))
                        && a.Identifiers.Overlaps(b.Identifiers);
                    if (sameSprite && (a.Region.Intersects(b.Region) || a.Name.Equals(b.Name, StringComparison.OrdinalIgnoreCase)))
                        throw new FormatException("Overlapping or duplicate cloth regions: " + a.Name + " / " + b.Name);
                    if (sameSprite)
                        sameCount++;
                }
                if (sameCount > 16)
                    throw new FormatException("A sprite supports at most 16 cloth regions.");
            }
        }
    }

    internal sealed class ClothProfile
    {
        internal string Name, Kind, Limb, TextureSuffix, ArtHash;
        internal HashSet<string> Identifiers;
        internal Rectangle Source, Region;
        internal bool BodyCollision, EnvironmentCollision;
        internal int Columns, Rows, RigidColumns, RigidRows;
        internal float Density, Friction, Damping, RelativeDamping, AngularDamping, AngleLimit, LateralFrequency, Thickness;
        internal float RestOverlapTolerance, HemOpenFrom, GravityScale, MotionScale;
        internal float MinAreaRatio, MinSpanRatio, RestDrop;
        internal string RestDropSide;
        internal Vector2[] CollisionPolygon;

        internal static ClothProfile Parse(XElement outfit, XElement patch)
        {
            var p = new ClothProfile
            {
                Name = (string)patch.Attribute("name") ?? "",
                Kind = ((string)patch.Attribute("kind") ?? ((string)patch.Attribute("name") == "skirt" ? "skirt" : "cloth")).ToLowerInvariant(),
                Limb = (string)patch.Attribute("limb") ?? "",
                TextureSuffix = ((string)outfit.Attribute("textureSuffix") ?? "").Replace('\\', '/'),
                ArtHash = ((string)outfit.Attribute("artHash") ?? "").ToUpperInvariant(),
                Identifiers = new HashSet<string>(((string)outfit.Attribute("identifiers") ?? "").Split(',',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), StringComparer.OrdinalIgnoreCase),
                Source = Rect((string)patch.Attribute("source")),
                Region = Rect((string)patch.Attribute("region")),
                BodyCollision = (bool?)patch.Attribute("bodyCollision") ?? true,
                EnvironmentCollision = (bool?)patch.Attribute("environmentCollision") ?? true,
                Columns = (int)Number(patch, "columns", 6, 3, 12),
                Rows = (int)Number(patch, "rows", 6, 3, 12),
                RigidColumns = (int)Number(patch, "rigidColumns", 3, 1, 5),
                RigidRows = (int)Number(patch, "rigidRows", 3, 2, 6),
                Density = Number(patch, "density", 0.8f, 0.05f, 10),
                Friction = Number(patch, "friction", 0.65f, 0, 2),
                Damping = Number(patch, "damping", 0.7f, 0, 20),
                RelativeDamping = Number(patch, "relativeDamping", 0, 0, 20),
                GravityScale = Number(patch, "gravityScale", 1, 0.1f, 4),
                MotionScale = Number(patch, "motionScale", 1, 0, 1),
                MinAreaRatio = Number(patch, "minAreaRatio", 0, 0, 0.95f),
                MinSpanRatio = Number(patch, "minSpanRatio", 0, 0, 0.95f),
                RestDrop = Number(patch, "restDrop", 0, 0, 12),
                RestDropSide = ((string)patch.Attribute("restDropSide") ?? "both").ToLowerInvariant(),
                AngularDamping = Number(patch, "angularDamping", 1.2f, 0, 20),
                AngleLimit = Number(patch, "angleLimit", 55, 5, 100) * MathF.PI / 180,
                LateralFrequency = Number(patch, "lateralFrequency", 5, 0.5f, 20),
                Thickness = Number(patch, "thickness", 1, 0.1f, 5),
                RestOverlapTolerance = Number(patch, "restOverlapTolerance", 3, 0, 10),
                HemOpenFrom = Number(patch, "hemOpenFrom", 0.72f, 0.5f, 1)
            };
            if (p.Name.Length == 0 || p.Limb.Length == 0 || p.TextureSuffix.Length == 0 || p.Identifiers.Count == 0
                || !new Rectangle(0, 0, p.Source.Width, p.Source.Height).Contains(p.Region))
                throw new FormatException("Invalid cloth region.");
            if (p.RestDropSide != "left" && p.RestDropSide != "right" && p.RestDropSide != "both")
                throw new FormatException("restDropSide must be left, right or both.");
            if (p.Kind != "cloth" && p.Kind != "skirt" && p.Kind != "sleeve" && p.Kind != "hair" && p.Kind != "train")
                throw new FormatException("Unknown cloth kind: " + p.Kind);
            if (p.ArtHash.Length != 0 && (p.ArtHash.Length != 64 || !Array.TrueForAll(p.ArtHash.ToCharArray(), Uri.IsHexDigit)))
                throw new FormatException("Invalid cloth art hash.");
            var polygon = new List<Vector2>();
            foreach (string pair in ((string)patch.Attribute("collisionPolygon") ?? "").Split(';'))
            {
                float[] v = Numbers(pair, 2);
                Vector2 point = new(v[0], v[1]);
                if (!Finite(point) || point.X < p.Region.X || point.X > p.Region.Right
                    || point.Y < p.Region.Y || point.Y > p.Region.Bottom)
                    throw new FormatException("Collision polygon leaves its cloth region.");
                polygon.Add(point);
            }
            if (polygon.Count < 3 || polygon.Count > 32)
                throw new FormatException("Cloth needs a 3..32 vertex polygon.");
            float winding = 0;
            for (int i = 0; i < polygon.Count; i++)
            {
                Vector2 a = polygon[(i + 1) % polygon.Count] - polygon[i];
                Vector2 b = polygon[(i + 2) % polygon.Count] - polygon[(i + 1) % polygon.Count];
                float cross = a.X * b.Y - a.Y * b.X;
                if (a.LengthSquared() < .01f || (Math.Abs(cross) > .001f && winding * cross < 0))
                    throw new FormatException("Cloth polygon must be convex, with distinct consecutive vertices.");
                if (Math.Abs(cross) > .001f)
                    winding = cross;
            }
            var roots = polygon.Where(v => Math.Abs(v.Y - p.Region.Y) < .001f).ToArray();
            if (winding == 0 || roots.Length < 2 || roots.Max(v => v.X) - roots.Min(v => v.X) < .1f)
                throw new FormatException("Cloth polygon must have an edge on the top of its region.");
            for (int i = 0; i < polygon.Count; i++)
                for (int j = i + 2; j < polygon.Count; j++)
                {
                    if (i == 0 && j == polygon.Count - 1)
                        continue;
                    Vector2 a = polygon[i], b = polygon[(i + 1) % polygon.Count];
                    Vector2 c = polygon[j], d = polygon[(j + 1) % polygon.Count];
                    float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
                    if (Cross(b - a, c - a) * Cross(b - a, d - a) <= 0 &&
                        Cross(d - c, a - c) * Cross(d - c, b - c) <= 0 &&
                        Math.Max(a.X, b.X) >= Math.Min(c.X, d.X) && Math.Max(c.X, d.X) >= Math.Min(a.X, b.X) &&
                        Math.Max(a.Y, b.Y) >= Math.Min(c.Y, d.Y) && Math.Max(c.Y, d.Y) >= Math.Min(a.Y, b.Y))
                        throw new FormatException("Cloth polygon cannot intersect itself.");
                }
            p.CollisionPolygon = polygon.ToArray();
            return p;
        }
        internal Vector2 RestPoint(Vector2 pixel)
        {
            float u = Math.Clamp((pixel.X - Region.X) / Region.Width, 0, 1);
            float v = Math.Clamp((pixel.Y - Region.Y) / Region.Height, 0, 1);
            float side = RestDropSide == "left" ? 1 - u : RestDropSide == "right" ? u : 1;
            return pixel + new Vector2(0, RestDrop * v * v * side);
        }

        internal bool Matches(string item, string limb, string texture, Rectangle source)
            => Identifiers.Contains(item) && string.Equals(Limb, limb, StringComparison.OrdinalIgnoreCase)
                && source == Source && texture.Replace('\\', '/').EndsWith(TextureSuffix, StringComparison.OrdinalIgnoreCase);

        internal static float Number(XElement e, string key, float fallback, float min, float max)
        {
            string text = (string)e.Attribute(key);
            float value = text == null ? fallback : float.Parse(text, CultureInfo.InvariantCulture);
            if (!float.IsFinite(value) || value < min || value > max)
                throw new FormatException("Invalid cloth value: " + key);
            return value;
        }
        private static float[] Numbers(string text, int count)
        {
            string[] split = (text ?? "").Split(',');
            if (split.Length != count)
                throw new FormatException("Invalid cloth coordinates.");
            var result = new float[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = float.Parse(split[i], CultureInfo.InvariantCulture);
                if (!float.IsFinite(result[i]))
                    throw new FormatException("Nonfinite cloth coordinates.");
            }
            return result;
        }
        private static Rectangle Rect(string text)
        {
            float[] v = Numbers(text, 4);
            foreach (float f in v)
            if (f != MathF.Truncate(f))
                throw new FormatException("Cloth rectangles use whole pixels.");
            if (v[0] < 0 || v[1] < 0 || v[2] <= 0 || v[3] <= 0)
                throw new FormatException("Invalid cloth rectangle.");
            return new Rectangle((int)v[0], (int)v[1], (int)v[2], (int)v[3]);
        }
        internal static bool Finite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);
    }

    internal readonly struct ClothPose
    {
        internal readonly Vector2 Position, Origin;
        internal readonly float Angle, Scale, Width, Height;
        internal readonly bool FlipX, FlipY;
        private readonly Vector2 right, down, offset;
        internal ClothPose(Vector2 position, Vector2 origin, float angle, float scale,
            float width, float height, bool flipX, bool flipY)
        {
            Position = position;
            Origin = origin;
            Angle = angle;
            Scale = scale;
            Width = width;
            Height = height;
            FlipX = flipX;
            FlipY = flipY;
            float c = MathF.Cos(angle), s = MathF.Sin(angle);
            right = new Vector2(c, s) * (flipX ? -scale : scale);
            down = new Vector2(s, -c) * (flipY ? -scale : scale);
            Vector2 local = new(((flipX ? width : 0) - origin.X) * scale, (origin.Y - (flipY ? height : 0)) * scale);
            offset = new Vector2(c * local.X - s * local.Y, s * local.X + c * local.Y);
        }
        internal Vector2 Point(Vector2 pixel) => Position + offset + right * pixel.X + down * pixel.Y;
        internal Vector2 LocalDelta(Vector2 pixelDelta)
            => new((FlipX ? -pixelDelta.X : pixelDelta.X) * Scale, (FlipY ? pixelDelta.Y : -pixelDelta.Y) * Scale);
        internal static Vector2 Rotate(Vector2 v, float angle)
        {
            float c = MathF.Cos(angle), s = MathF.Sin(angle);
            return new Vector2(c * v.X - s * v.Y, s * v.X + c * v.Y);
        }
        internal static float Wrap(float a)
        {
            a %= MathF.PI * 2;
            if (a > MathF.PI)
                a -= MathF.PI * 2;
            if (a < -MathF.PI)
                a += MathF.PI * 2;
            return a;
        }
    }

    // 刚体结果转成显示网格；保形只影响画面，不把纠正再喂回碰撞。
    internal sealed class ClothModel
    {
        internal readonly ClothProfile Profile;
        internal readonly Vector2[] Pixels, Positions, TickPrevious, Targets, TargetPrevious, RestPositions, DrawRest, DrawPositions;
        internal readonly ClothModel[] Single;
        internal readonly float[] Mobility;
        internal readonly int[] Quads;
        internal readonly Rectangle[] StaticRects;
        internal ClothPose Pose;
        internal float ShapeBlend = 1, DrawShapeBlend = 1;
        internal int DynamicCount
        {
            get; private set;
        }
        internal int VertexCount => (Quads.Length + StaticRects.Length * 4) * 2;

        internal ClothModel(ClothProfile profile, ClothPose initial)
        {
            Profile = profile;
            Single = new[] { this };
            int cols = profile.Columns, rows = profile.Rows, count = cols * rows;
            Pixels = new Vector2[count];
            Positions = new Vector2[count];
            TickPrevious = new Vector2[count];
            Targets = new Vector2[count];
            TargetPrevious = new Vector2[count];
            Mobility = new float[count];
            RestPositions = new Vector2[count];
            DrawRest = new Vector2[count];
            DrawPositions = new Vector2[count];
            var quads = new List<int>();
            for (int y = 0; y < rows; y++)
                for (int x = 0; x < cols; x++)
                {
                    int i = x + y * cols;
                    float t = (float)y / (rows - 1);
                    Pixels[i] = new Vector2(profile.Region.X + (float)x / (cols - 1) * profile.Region.Width,
                        profile.Region.Y + t * profile.Region.Height);
                    Mobility[i] = t * t * (3 - 2 * t);
                    if (y > 0)
                        DynamicCount++;
                    if (x > 0 && y > 0)
                    {
                        quads.Add(i - cols - 1);
                        quads.Add(i - cols);
                        quads.Add(i - 1);
                        quads.Add(i);
                    }
                }
            Quads = quads.ToArray();
            Rectangle r = profile.Region;
            var statics = new List<Rectangle>();
            AddRect(0, 0, profile.Source.Width, r.Y);
            AddRect(0, r.Bottom, profile.Source.Width, profile.Source.Height - r.Bottom);
            AddRect(0, r.Y, r.X, r.Height);
            AddRect(r.Right, r.Y, profile.Source.Width - r.Right, r.Height);
            StaticRects = statics.ToArray();
            Reset(initial);
            void AddRect(int x, int y, int w, int h)
            {
                if (w > 0 && h > 0)
                    statics.Add(new Rectangle(x, y, w, h));
            }
        }
        internal void Reset(ClothPose next)
        {
            Pose = next;
            for (int i = 0; i < Positions.Length; i++)
            {
                Targets[i] = TargetPrevious[i] = next.Point(Pixels[i]);
                Positions[i] = TickPrevious[i] = RestPositions[i] = next.Point(Profile.RestPoint(Pixels[i]));
            }
            ShapeBlend = DrawShapeBlend = 1;
        }
        internal void BeginFrame(ClothPose next)
        {
            Array.Copy(Positions, TickPrevious, Positions.Length);
            Array.Copy(Targets, TargetPrevious, Targets.Length);
            for (int i = 0; i < Positions.Length; i++)
            {
                Targets[i] = next.Point(Pixels[i]);
                RestPositions[i] = next.Point(Profile.RestPoint(Pixels[i]));
            }
            Pose = next;
        }
        internal void Transform(Vector2 origin, Vector2 center, float angle)
        {
            for (int i = 0; i < Positions.Length; i++)
            {
                Positions[i] = center + ClothPose.Rotate(Positions[i] - origin, angle);
                TickPrevious[i] = center + ClothPose.Rotate(TickPrevious[i] - origin, angle);
                Targets[i] = center + ClothPose.Rotate(Targets[i] - origin, angle);
                TargetPrevious[i] = center + ClothPose.Rotate(TargetPrevious[i] - origin, angle);
                RestPositions[i] = center + ClothPose.Rotate(RestPositions[i] - origin, angle);
            }
            Pose = new ClothPose(center + ClothPose.Rotate(Pose.Position - origin, angle), Pose.Origin,
                Pose.Angle + angle, Pose.Scale, Pose.Width, Pose.Height, Pose.FlipX, Pose.FlipY);
        }
        internal Vector2 Offset(int i, float alpha)
            => Vector2.Lerp(TickPrevious[i] - TargetPrevious[i], Positions[i] - Targets[i], alpha);
    }

    internal static class ClothMesh
    {
        internal static bool Build(ClothModel model, ClothPose pose, Vector2 textureSize,
            VertexPositionColorTexture[] vertices, Color color, float depth, float alpha, bool simulate, bool mask)
            => BuildCore(model.Single, model.StaticRects, model.VertexCount, pose, textureSize, vertices, color, depth, alpha, simulate, mask);

        internal static bool Build(ClothMeshGroup group, ClothPose pose, Vector2 textureSize,
            VertexPositionColorTexture[] vertices, Color color, float depth, float alpha, bool simulate, bool mask)
            => BuildCore(group.Models, group.StaticRects, group.VertexCount, pose, textureSize, vertices, color, depth, alpha, simulate, mask);

        private static bool BuildCore(ClothModel[] models, Rectangle[] staticRects, int count, ClothPose pose, Vector2 textureSize,
            VertexPositionColorTexture[] vertices, Color color, float depth, float alpha, bool simulate, bool mask)
        {
            if (vertices.Length != count || textureSize.X <= 0 || textureSize.Y <= 0)
                return false;
            ClothProfile p = models[0].Profile;
            int cursor = 0;
            foreach (Rectangle r in staticRects)
                Quad(new Vector2(r.X, r.Y), new Vector2(r.Right, r.Y), new Vector2(r.X, r.Bottom), new Vector2(r.Right, r.Bottom),
                    Vector2.Zero, Vector2.Zero, Vector2.Zero, Vector2.Zero, 0, 0, 0, 0);
            foreach (ClothModel model in models)
            {
                p = model.Profile;
                for (int i = 0; i < model.Pixels.Length; i++)
                {
                    model.DrawRest[i] = pose.Point(p.RestPoint(model.Pixels[i]));
                    model.DrawPositions[i] = pose.Point(model.Pixels[i]) + (simulate ? model.Offset(i, alpha) * 100 : Vector2.Zero);
                }
                // 插值后的三角形也要检查，不能只保证物理帧没压扁。
                model.DrawShapeBlend = simulate
                    ? ClothShape.Apply(model.DrawRest, model.DrawPositions, model.Quads, p.MinAreaRatio, p.MinSpanRatio) : 1;
                for (int q = 0; q < model.Quads.Length; q += 4)
                {
                    int a = model.Quads[q], b = model.Quads[q + 1], c = model.Quads[q + 2], d = model.Quads[q + 3];
                    Quad(model.Pixels[a], model.Pixels[b], model.Pixels[c], model.Pixels[d],
                        model.DrawPositions[a] - pose.Point(model.Pixels[a]), model.DrawPositions[b] - pose.Point(model.Pixels[b]),
                        model.DrawPositions[c] - pose.Point(model.Pixels[c]), model.DrawPositions[d] - pose.Point(model.Pixels[d]),
                        model.Mobility[a], model.Mobility[b], model.Mobility[c], model.Mobility[d]);
                }
            }
            for (int i = 0; i < vertices.Length; i++)
                if (!ClothProfile.Finite(new Vector2(vertices[i].Position.X, vertices[i].Position.Y)))
                    return false;
            return true;

            void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Vector2 da, Vector2 db, Vector2 dc, Vector2 dd,
                float wa, float wb, float wc, float wd)
            {
                var va = Vertex(a, da, wa);
                var vb = Vertex(b, db, wb);
                var vc = Vertex(c, dc, wc);
                var vd = Vertex(d, dd, wd);
                Triangle(va, vb, vc);
                Triangle(vb, vd, vc);
            }
            void Triangle(VertexPositionColorTexture a, VertexPositionColorTexture b, VertexPositionColorTexture c)
            {
                Vector3 ab = b.Position - a.Position, ac = c.Position - a.Position;
                // 真关节会折回布片；正反都沿用现图，不能被背面剔除挖出洞。
                if (ab.X * ac.Y - ab.Y * ac.X < 0)
                    (b, c) = (c, b);
                vertices[cursor++] = a;
                vertices[cursor++] = b;
                vertices[cursor++] = c;
                vertices[cursor++] = c;
            }
            VertexPositionColorTexture Vertex(Vector2 pixel, Vector2 delta, float weight)
            {
                Vector2 world = pose.Point(pixel) + delta;
                Color tint = color;
                if (mask)
                {
                    Color marker = weight == 0 ? new Color(60, 140, 255, (int)color.A)
                        : Color.Lerp(new Color(255, 220, 60, (int)color.A), new Color(255, 70, 70, (int)color.A), weight);
                    tint = Color.Lerp(color, marker, 0.7f);
                }
                return new VertexPositionColorTexture(new Vector3(world.X, -world.Y, depth), tint,
                    new Vector2((p.Source.X + pixel.X) / textureSize.X, (p.Source.Y + pixel.Y) / textureSize.Y));
            }
        }
    }
}
