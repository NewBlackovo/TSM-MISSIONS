using System;
using Barotrauma;
using HarmonyLib;
using FarseerPhysics.Collision.Shapes;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace TSM.Cloth
{
    internal sealed class ClothPart
    {
        private static readonly AccessTools.FieldRef<SpriteBatch, SpriteSortMode> BatchMode
            = AccessTools.FieldRefAccess<SpriteBatch, SpriteSortMode>("_sortMode");
        internal readonly Limb Host;
        internal readonly WearableSprite Wearable;
        internal readonly ClothProfile Profile;
        internal readonly ClothModel Model;
        internal ClothRigidRig Rig;
        internal double LastDraw;
        internal bool Failed;
        internal ClothPart[] RegionParts;
        private VertexPositionColorTexture[] vertices;
        private ClothMeshGroup meshGroup;
        private readonly Sprite originalSprite;

        internal ClothPart(Limb host, WearableSprite wearable, ClothProfile profile)
        {
            Host = host;
            Wearable = wearable;
            Profile = profile;
            originalSprite = wearable.Sprite;
            Model = new ClothModel(profile, PhysicsPose());
            RegionParts = new[] { this };
            meshGroup = new ClothMeshGroup(new[] { Model });
            vertices = new VertexPositionColorTexture[Model.VertexCount];
        }
        internal void SetRegions(ClothPart[] regions)
        {
            foreach (ClothPart part in regions)
                part.RegionParts = regions;
            var models = new ClothModel[regions.Length];
            for (int i = 0; i < regions.Length; i++)
                models[i] = regions[i].Model;
            meshGroup = new ClothMeshGroup(models);
            vertices = new VertexPositionColorTexture[meshGroup.VertexCount];
        }

        internal ClothPose PhysicsPose()
        {
            var parameters = Host.CalculateDrawParameters(Wearable, 0, Color.White, 1);
            Sprite sprite = Wearable.Sprite;
            Vector2 offset = new Vector2(sprite.offset.X, -sprite.offset.Y) * 0.01f;
            SpriteEffects effects = Host.dir == Direction.Right ? SpriteEffects.None : SpriteEffects.FlipHorizontally;
            if (Host.Params.MirrorHorizontally)
                effects ^= SpriteEffects.FlipHorizontally;
            if (Host.Params.MirrorVertically)
                effects |= SpriteEffects.FlipVertically;
            return new ClothPose(Host.SimPosition + offset, parameters.Origin,
                -parameters.Rotation - sprite.rotation + Host.body.Rotation - Host.body.DrawRotation,
                parameters.Scale * 0.01f, Profile.Source.Width, Profile.Source.Height,
                (effects & SpriteEffects.FlipHorizontally) != 0, (effects & SpriteEffects.FlipVertically) != 0);
        }

        internal bool Attached()
            => Host.body != null && Host.body.Enabled && !Host.IsSevered
                && Host.character.AnimController.GetLimb(Host.type) == Host
                && Host.WearingItems.Contains(Wearable) && Wearable.Sprite != null
                && ReferenceEquals(Wearable.Sprite, originalSprite)
                && Wearable.Sprite.SourceRect == Profile.Source
                && Profile.Identifiers.Contains(Wearable.WearableComponent.Item.Prefab.Identifier.Value);

        internal bool Valid()
        {
            foreach (ClothPart part in RegionParts)
            if (part.Failed || !part.Attached())
                return false;
            return true;
        }

        internal bool Draw(SpriteBatch batch, Sprite sprite, Vector2 position, Color color, Vector2 origin,
            float rotation, float scale, SpriteEffects effects, float depth, ClothSettings settings)
        {
            if (sprite.Texture == null || scale <= 0 || !float.IsFinite(scale)
                || BatchMode(batch) == SpriteSortMode.Immediate)
                return false;
            Vector2 screenPosition = position + sprite.offset;
            var pose = new ClothPose(new Vector2(screenPosition.X, -screenPosition.Y), origin,
                -rotation - sprite.rotation, scale, Profile.Source.Width, Profile.Source.Height,
                (effects & SpriteEffects.FlipHorizontally) != 0, (effects & SpriteEffects.FlipVertically) != 0);
            float alpha = Math.Clamp(Timing.Interpolate(0f, 1f), 0, 1);
            if (!ClothMesh.Build(meshGroup, pose, new Vector2(sprite.Texture.Width, sprite.Texture.Height), vertices,
                color, depth, alpha, settings.Simulation, settings.Mask))
                return false;
            // 沿用游戏自己的批队列，颜色、相机、排序和当前遮罩都不另起一套。
            batch.Draw(sprite.Texture, vertices, depth);
            return true;
        }

        internal void DrawBodies(SpriteBatch batch, float depth)
        {
            if (Rig == null)
                return;
            Vector2 submarine = Host.character.Submarine?.DrawPosition ?? Vector2.Zero;
            foreach (ClothRigidRig.Cell cell in Rig.DynamicBodies)
            {
                foreach (var fixture in cell.Body.FixtureList)
                {
                    if (fixture.Shape is not PolygonShape polygon)
                        continue;
                    bool bodyRim = (fixture.CollidesWith & ClothRigidWorld.BodyProxyCategory) != 0;
                    for (int i = 0, j = polygon.Vertices.Count - 1; i < polygon.Vertices.Count; j = i++)
                    {
                        Vector2 a = ScreenPoint(cell.Body.GetWorldPoint(polygon.Vertices[j]));
                        Vector2 b = ScreenPoint(cell.Body.GetWorldPoint(polygon.Vertices[i]));
                        GUI.DrawLine(batch, a, b, bodyRim ? Color.Yellow : Color.Gray * 0.55f, depth: depth, width: 1);
                    }
                }
            }
            Vector2[] reference = Profile.CollisionPolygon;
            for (int i = 0, j = reference.Length - 1; i < reference.Length; j = i++)
                GUI.DrawLine(batch, ScreenPoint(Model.Pose.Point(reference[j])), ScreenPoint(Model.Pose.Point(reference[i])),
                    Color.LimeGreen, depth: depth - 0.000002f, width: 1);
            foreach (var joint in Rig.Joints)
                GUI.DrawLine(batch, ScreenPoint(joint.WorldAnchorA), ScreenPoint(joint.WorldAnchorB + new Vector2(0.005f, 0)),
                    Color.Cyan, depth: depth - 0.000001f, width: 2);
            Vector2 ScreenPoint(Vector2 p)
            {
                p = p * 100 + submarine;
                return new Vector2(p.X, -p.Y);
            }
        }
    }
}
