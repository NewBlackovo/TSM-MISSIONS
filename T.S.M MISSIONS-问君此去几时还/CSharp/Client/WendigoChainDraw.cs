using System;
using System.IO;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.LuaCs;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace TSM.Runtime
{
    internal sealed partial class WendigoCombat
    {
        private static Sprite chainArt;

        private void PatchChainDraw()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "Draw",
                new[] { typeof(SpriteBatch), typeof(Camera) }),
                postfix: new HarmonyMethod(typeof(WendigoCombat), nameof(DrawChain)));
        }

        private static void LoadChainArt(ContentPackage package)
        {
            ReleaseChainArt();
            string path = Path.Combine(package.Dir, "Characters", "eyi", "wendigo", "rope.png");
            if (!File.Exists(path))
            {
                LuaCsLogger.LogError("[TSM] Missing Wendigo chain texture: " + path);
                return;
            }
            chainArt = new Sprite(new ContentXElement(package, new XElement("Sprite",
                new XAttribute("texture", path), new XAttribute("sourcerect", "0,0,1471,1169"))), "");
        }

        private static void ReleaseChainArt()
        {
            chainArt?.Remove();
            chainArt = null;
        }

        // Reuse the current world batch. Only this actor's native attack can show a chain.
        private static void DrawChain(Character __instance, SpriteBatch __0)
        {
            if (__instance.SpeciesName != "wendigo" || !__instance.Enabled || __instance.InvisibleTimer > 0 ||
                !active.TryGetValue(__instance, out var pose) || pose.Chain == null || pose.Expired ||
                pose.Hit || pose.Cancelled || chainArt?.Texture == null) return;
            Vector2 hand = __instance.AnimController.GetLimb(LimbType.LeftHand).WorldPosition;
            if (!pose.Chain.TryTip(__instance, hand, pose.Time, out var tip)) return;
            hand.Y = -hand.Y;
            tip.Y = -tip.Y;
            Vector2 axis = tip - hand;
            float length = axis.Length();
            if (length < 2 || !float.IsFinite(length)) return;
            float angle = MathF.Atan2(axis.Y, axis.X);
            // Repeat a section of links to avoid stretching them as the victim approaches.
            int count = Math.Clamp((int)MathF.Round(length / 88f), 1, 12);
            var links = new Rectangle(785, 960, 510, 98);
            var scale = new Vector2((length / count + 1f) / links.Width, .17f);
            for (int i = 0; i < count; i++)
                __0.Draw(chainArt.Texture, hand + axis * ((float)i / count), links, Color.White,
                    angle, new Vector2(0, 48), scale, SpriteEffects.None, .014f);
            __0.Draw(chainArt.Texture, tip, new Rectangle(1332, 927, 128, 155), Color.White,
                angle, new Vector2(58, 79), new Vector2(.22f), SpriteEffects.None, .013f);
        }
    }
}
