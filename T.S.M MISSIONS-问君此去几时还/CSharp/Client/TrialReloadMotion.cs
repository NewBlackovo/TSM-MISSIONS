using System;
using System.Collections.Generic;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Barotrauma.TSM
{
    public sealed class TrialReloadMotion : global::TSM.Runtime.IRuntimeModule
    {
        // Grip offsets use the gun's original, unflipped artwork coordinates.
        // Socket points follow the installed magazine variant; other points use the support grip.
        private readonly record struct Key(float T, float X, float Y, float Angle, bool Socket = false);
        private static readonly Key[] Ak = {
            new(0,0,0,0), new(.16f,-25,-28,30), new(.38f,-24,-114,38,true),
            new(.47f,-24,-114,38,true), new(.565f,0,0,43,true), new(.60f,0,0,36,true),
            new(.68f,0,0,36,true), new(.77f,-80,16,25), new(.825f,-134,12,36), new(.85f,-134,12,36),
            new(.86f,-82,13,26), new(1,0,0,0)
        };
        private static readonly Key[] Belt = {
            new(0,0,0,0), new(.12f,-78,30,34), new(.20f,-72,57,39),
            new(.35f,-45,-104,41,true), new(.42f,-45,-104,41,true),
            new(.51f,0,0,45,true), new(.55f,0,0,39,true),
            new(.65f,-63,31,39), new(.72f,-30,38,37), new(.76f,-38,8,46),
            new(.80f,-38,8,39), new(.86f,-84,10,30), new(.90f,-132,7,38), new(.925f,-132,7,38), new(.96f,-80,10,29), new(1,0,0,0)
        };
        private static readonly Key[] Tube = {
            new(0,0,0,0), new(.26f,-47,-58,0), new(.42f,-63,-56,0),
            new(.66f,-82,-19,0), new(.77f,-76,-18,0), new(1,0,0,0)
        };
        // Keys are in sprite pixels. Socket keys are relative to the real inserted item's draw position.
        private static readonly Key[] Pistol = {
            new(0,0,0,0), new(.16f,-9,-12,16), new(.38f,-7,-48,28,true),
            new(.57f,0,3,33,true), new(.63f,0,-5,24,true), new(.77f,-25,12,13),
            new(.835f,-47,14,23), new(.86f,-47,14,23), new(.90f,-11,9,7), new(1,0,0,0)
        };
        private static readonly Key[] Compact = {
            new(0,0,0,0), new(.15f,-18,-13,21), new(.38f,-12,-70,32,true),
            new(.57f,1,4,38,true), new(.63f,1,-5,28,true), new(.79f,-39,15,21),
            new(.85f,-69,12,32), new(.875f,-69,12,32), new(.92f,-36,13,20), new(1,0,0,0)
        };
        private static readonly Key[] RearFeed = {
            new(0,0,0,0), new(.17f,-40,-12,12), new(.38f,-21,-78,22,true),
            new(.57f,1,4,29,true), new(.64f,-4,-5,20,true),
            new(.78f,-57,16,12), new(.85f,-99,17,24), new(.875f,-99,17,24), new(.92f,-54,15,13), new(1,0,0,0)
        };
        private static readonly Key[] Precision = {
            new(0,0,0,0), new(.17f,-34,18,11), new(.38f,-17,-83,19,true),
            new(.57f,0,3,24,true), new(.64f,0,-4,17,true), new(.72f,-76,24,12),
            new(.82f,-124,23,25), new(.85f,-124,23,25), new(.91f,-69,17,10), new(1,0,0,0)
        };
        private static readonly Key[] Cylinder = {
            new(0,0,0,0), new(.20f,-14,6,17), new(.38f,-29,8,31),
            new(.55f,-38,-25,37), new(.69f,-23,2,35), new(.78f,-16,6,17),
            new(.87f,-8,0,7), new(1,0,0,0)
        };
        private static readonly Key[] Heavy = {
            new(0,0,0,0), new(.15f,23,13,12), new(.38f,75,-31,21),
            new(.56f,119,0,29), new(.70f,41,4,34), new(.76f,23,3,22),
            new(.88f,9,1,13), new(1,0,0,0)
        };
        private static Key[] SelectKeys(Item gun, bool loose)
        {
            if (loose)
            {
                return Tube;
            }
            string id = gun.Prefab.Identifier.Value.ToLowerInvariant();
            return id switch
            {
                "tsm_m500" or "tsm_jm" or "tsm_mr74" or "tsm_m32_launcher" or "tsm_fkj_striker4" => Cylinder,
                "tsm_rpg" or "tsm_bazooka" or "tsm_gravitythrower" => Heavy,
                "tsm_lm_m249" or "tsm_mg42" or "tsm_fkj_rpd" or "tsm_fkj_saw" or "tsm_fkj_pkp" or
                "tsm_lm_mk48" or "tsm_lm_m240b" or "tsm_lm_m60e6" or "tsm_lm_xm250" or
                "tsm_lm_mk46" or "tsm_lm_minigun" or "tsm_qjy_201" or "tsm_fkj_m2" => Belt,
                _ when gun.HasTag("pistolitem".ToIdentifier()) => Pistol,
                "tsm_advanced_95" or "tsm_lm_97" or "tsm_lm_l85a2" or "tsm_lm_famas" or "tsm_lm_aug" or
                "tsm_lm_tavor21" or "tsm_lm_vhs2" or "tsm_lm_mdr" or "tsm_lm_mdr_c" or "tsm_lm_rm277" or
                "tsm_fkj_groza" or "tsm_lm_ash12" or "tsm_p90" => RearFeed,
                _ when gun.HasTag("sniperrifle".ToIdentifier()) || id == "tsm_m200" => Precision,
                _ when gun.HasTag("smg_items".ToIdentifier()) || gun.Sprite.size.X < 315 => Compact,
                _ => Ak
            };
        }
        private sealed class Track
        {
            public Item Gun;
            public Holdable Hold;
            public ItemContainer Container;
            public Key[] Keys;
            public Vector2 Grip, Socket, Hand;
            public float HoldAngle, AimAngle, Pitch, Phase;
            public int Cursor;
            public bool ChangedAngle, MoveMagazine, Loose;
            public float Reach, Cycle, BoltBeat;
        }
        private static readonly Dictionary<Item, Track> Active = new();
        private readonly Harmony harmony = new("tsm.reload.three-gun-trial");

        public void Initialize()
        {
        }
        public void PreInitPatching() =>
            harmony.Patch(AccessTools.DeclaredMethod(typeof(ItemContainer), nameof(ItemContainer.DrawContainedItems),
                new[] { typeof(SpriteBatch), typeof(float), typeof(Color?) }),
                prefix: new HarmonyMethod(typeof(TrialReloadMotion), nameof(BeforeDraw)),
                finalizer: new HarmonyMethod(typeof(TrialReloadMotion), nameof(AfterDraw)));
        public void OnLoadCompleted()
        {
        }
        public void Dispose()
        {
            foreach (var gun in new List<Item>(Active.Keys))
            {
                Finish(gun);
            }
            harmony.UnpatchSelf();
        }
        public static bool Begin(Item gun, bool loose, double cycle, double boltBeat)
        {
            if (gun?.Sprite == null || gun.GetComponent<Holdable>() is not Holdable hold)
            {
                return false;
            }
            Key[] keys = SelectKeys(gun, loose);
            Finish(gun);
            Vector2 grip = hold.Handle2;
            if (gun.FlippedX)
            {
                grip.X = -grip.X;
            }
            var track = new Track
            {
                Gun = gun,
                Hold = hold,
                Keys = keys,
                Grip = grip,
                Hand = grip,
                HoldAngle = hold.HoldAngle,
                AimAngle = hold.AimAngle,
                Container = gun.GetComponent<ItemContainer>()
            };
            track.Socket = keys == Ak ? new(4, -4) : new(-10, -10);
            string id = gun.Prefab.Identifier.Value.ToLowerInvariant();
            bool original = id == "tsm_fkj_akm" || id == "tsm_lm_m249" || id == "tsm_m1014";
            track.Reach = original ? 1 : Math.Clamp(gun.Sprite.size.X / (keys == Pistol || keys == Cylinder ? 210f : 495f), .45f, 1.4f);
            track.Cycle = Math.Max(.001f, (float)cycle);
            track.BoltBeat = Math.Clamp((float)boltBeat, 0, track.Cycle);
            track.Loose = loose;
            track.MoveMagazine = !loose && keys != Heavy && keys != Cylinder && keys != Tube;
            if (!original)
            {
                track.Socket = new Vector2(((gun.FlippedX ? -hold.Handle1.X : hold.Handle1.X) + grip.X) * .5f, grip.Y - gun.Sprite.size.Y * .25f) * gun.Scale;
            }
            ReadSocket(track);
            Active.Add(gun, track);
            return true;
        }
        private static void ReadSocket(Track track)
        {
            if (track.Keys == Tube || track.Container == null)
            {
                return;
            }
            var mag = track.Container.Inventory.GetItemAt(0);
            foreach (var part in track.Container.containedItems)
            {
                if (part.Item == mag && part.ItemPos.HasValue)
                {
                    track.Socket = part.ItemPos.Value;
                    break;
                }
            }
        }
        private static Vector2 Target(Track t, Key k) =>
            (k.Socket ? t.Socket / t.Gun.Scale : t.Grip) + new Vector2(k.X, k.Y) * t.Reach;

        // Both strokes use seconds. Extra time is spent seated or back at rest.
        internal static float MagazinePhase(float elapsed, float cycle, float boltBeat, float seated)
        {
            float insert = Math.Min(.52f, cycle * .48f);
            float pull = Math.Min(.36f, cycle * .34f);
            float gap = Math.Min(.12f, cycle * .12f);
            float startPull = Math.Clamp(boltBeat - pull * .55f, insert + gap, cycle - pull);
            if (elapsed < insert)
            {
                return seated * Math.Clamp(elapsed / insert, 0, 1);
            }
            if (elapsed <= startPull)
            {
                return seated;
            }
            return seated + (1 - seated) * Math.Clamp((elapsed - startPull) / pull, 0, 1);
        }

        public static void Sample(Item gun, double elapsedSeconds)
        {
            if (!Active.TryGetValue(gun, out var t))
            {
                return;
            }
            float elapsed = (float)elapsedSeconds;
            float seated = t.Keys == Belt ? .55f : t.Keys == Ak ? .60f : .63f;
            float p = t.MoveMagazine ? MagazinePhase(elapsed, t.Cycle, t.BoltBeat, seated)
                : Math.Clamp(elapsed / t.Cycle, 0, 1);
            if (p < t.Phase)
            {
                t.Cursor = 0;
            }
            t.Phase = p;
            var keys = t.Keys;
            while (t.Cursor < keys.Length - 2 && keys[t.Cursor + 1].T <= p)
            {
                t.Cursor++;
            }
            var a = keys[t.Cursor];
            var b = keys[t.Cursor + 1];
            float u = (p - a.T) / (b.T - a.T);
            u = u * u * (3 - 2 * u);
            var hand = Vector2.Lerp(Target(t, a), Target(t, b), u);
            if (hand != t.Hand)
            {
                t.Hold.Handle2 = hand;
                t.Hand = hand;
            }
            float pitch = t.Loose ? 0 : a.Angle + (b.Angle - a.Angle) * u;
            if (pitch != t.Pitch)
            {
                t.Hold.HoldAngle = t.HoldAngle + pitch;
                t.Hold.AimAngle = t.AimAngle + pitch;
                t.Pitch = pitch;
                t.ChangedAngle = true;
            }
        }
        public static void Finish(Item gun)
        {
            if (!Active.Remove(gun, out var t) || gun.Removed)
            {
                return;
            }
            if (t.Hand != t.Grip)
            {
                t.Hold.Handle2 = t.Grip;
            }
            if (t.ChangedAngle)
            {
                t.Hold.HoldAngle = t.HoldAngle;
                t.Hold.AimAngle = t.AimAngle;
            }
        }

        private readonly record struct DrawState(ItemContainer Container, int Index, ItemContainer.ContainedItem Original);
        // Change only the native draw entry for slot zero during this draw call.
        private static void BeforeDraw(ItemContainer __instance, out DrawState __state)
        {
            __state = default;
            if (Active.Count == 0 || !Active.TryGetValue(__instance.Item, out var t) ||
                t.Container != __instance || !t.MoveMagazine)
            {
                return;
            }
            float pickup = t.Keys == Belt ? .35f : .38f;
            float seated = t.Keys == Belt ? .51f : t.Keys == Ak ? .565f : .57f;
            if (t.Phase >= seated)
            {
                return;
            }
            var mag = __instance.Inventory.GetItemAt(0);
            if (mag == null)
            {
                return;
            }
            var parts = __instance.containedItems;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                if (part.Item != mag || part.Hide)
                {
                    continue;
                }
                if (part.ItemPos.HasValue)
                {
                    t.Socket = part.ItemPos.Value;
                }
                __state = new(__instance, i, part);
                parts[i] = part with
                {
                    Hide = t.Phase < pickup,
                    ItemPos = t.Hand * t.Gun.Scale
                };
                break;
            }
        }
        private static void AfterDraw(DrawState __state)
        {
            if (__state.Container != null)
            {
                __state.Container.containedItems[__state.Index] = __state.Original;
            }
        }
    }
}

