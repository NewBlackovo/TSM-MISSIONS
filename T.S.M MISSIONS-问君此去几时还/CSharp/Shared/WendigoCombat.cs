using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.LuaCs;
using HarmonyLib;
using Microsoft.Xna.Framework;

#if CLIENT
using System.Xml.Linq;
using Microsoft.Xna.Framework.Graphics;
#endif

namespace TSM.Runtime
{
    // The game replicates the attacking limb. Only the authority selects the AI attack,
    // applies the leap impulse and deals damage. Each peer poses its own local rig.
    internal sealed class WendigoCombat : IRuntimeModule
    {
        internal Func<IPluginManagementService> PluginService { get; set; }
        private readonly Harmony harmony = new("tsm.wendigo.glaive.v1");
        private static Dictionary<int, WendigoMove> moves = new();
        private static ConditionalWeakTable<Character, WendigoPose> active = new();
        private static bool Authority => GameMain.NetworkMember == null || !GameMain.NetworkMember.IsClient;

        private static bool IsCharging(Character c) =>
            c != null && active.TryGetValue(c, out var pose) &&
            pose.Move.Limb == WendigoMove.Charge && !pose.Expired && !pose.Cancelled;

        // Stun gates both AICharacter.Update and Character.AllowInput, so clearing it after the
        // fact still leaves a frozen tick. Swallow the write while the charge is committed instead.
        private static bool BlockChargeStun(Character __instance, float newStun) =>
            !(newStun > 0f && Authority && IsCharging(__instance));

        private static bool BlockChargeStunAffliction(CharacterHealth __instance, Affliction newAffliction) =>
            !(newAffliction != null && newAffliction.Strength > 0f &&
              newAffliction.Prefab.AfflictionType == AfflictionPrefab.StunType &&
              Authority && IsCharging(__instance.Character));

        public void Initialize() { }
        public void PreInitPatching()
        {
            harmony.UnpatchSelf();
#if CLIENT
            PatchChainDraw();
#endif
            harmony.Patch(AccessTools.DeclaredMethod(typeof(EnemyAIController), "IsValidAttack"),
                postfix: new HarmonyMethod(typeof(WendigoCombat), nameof(Filter)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Limb), nameof(Limb.UpdateAttack)),
                prefix: new HarmonyMethod(typeof(WendigoCombat), nameof(Before)),
                postfix: new HarmonyMethod(typeof(WendigoCombat), nameof(After)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AnimController), nameof(AnimController.UpdateAnimations)),
                postfix: new HarmonyMethod(typeof(WendigoCombat), nameof(Animate)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(AnimController), "DoHoldItem"),
                prefix: new HarmonyMethod(typeof(WendigoCombat), nameof(Grip)),
                postfix: new HarmonyMethod(typeof(WendigoCombat), nameof(FitHands)));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "SetStun"),
                prefix: new HarmonyMethod(typeof(WendigoCombat), nameof(BlockChargeStun)));
            var affliction = typeof(CharacterHealth).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .SingleOrDefault(m => m.Name == "AddLimbAffliction" && m.GetParameters().Length == 5);
            if (affliction == null) throw new MissingMethodException("CharacterHealth.AddLimbAffliction(5)");
            harmony.Patch(affliction,
                prefix: new HarmonyMethod(typeof(WendigoCombat), nameof(BlockChargeStunAffliction)));
        }
        public void OnLoadCompleted()
        {
            var service = PluginService?.Invoke();
            if (service == null || !service.TryGetPackageForPlugin<TsmPlugin>(out var package))
                throw new InvalidOperationException("找不到温迪戈的动作配置目录");
            string path = Path.Combine(package.Dir, "Config", "WendigoMoves.xml");
#if CLIENT
            try { LoadChainArt(package); }
            catch (Exception error) { LuaCsLogger.LogError($"[TSM] 温迪戈锁链贴图加载失败。{error}"); }
#endif
            try { Load(path); }
            catch (Exception error)
            {
                // Keep the selection and damage guards installed if there is no usable move set.
                LuaCsLogger.LogError($"[TSM] 温迪戈动作配置读取失败，保留上次有效配置。{error}");
            }
        }
        public void Dispose()
        {
            harmony.UnpatchSelf();
#if CLIENT
            ReleaseChainArt();
#endif
            active = new();
            moves = new();
        }

        internal static void Load(string path) => moves = WendigoMove.ReadAll(path);

        private static Item Blade(Character c)
        {
            if (c.Removed || c.IsDead || c.IsRagdolled || !c.CanMove || c.IsClimbing || c.Inventory == null ||
                c.AnimController.Frozen || c.AnimController.SimplePhysicsEnabled) return null;
            var right = c.Inventory.GetItemInLimbSlot(InvSlotType.RightHand);
            if (right == null || right.Removed || right.Prefab.Identifier != WendigoMove.BladeId ||
                right != c.Inventory.GetItemInLimbSlot(InvSlotType.LeftHand)) return null;
            var rig = c.AnimController;
            return rig.GetLimb(LimbType.RightHand)?.IsSevered == false &&
                   rig.GetLimb(LimbType.LeftHand)?.IsSevered == false ? right : null;
        }

        private static bool CanContinue(Character c, WendigoPose pose) =>
            !pose.Attacker.Removed && !pose.Attacker.IsSevered && pose.Dir == c.AnimController.Dir &&
            Blade(c) == pose.Weapon && (!c.AnimController.InWater || pose.Move.CanSwim);

        // Retain native target, cooldown, swimming and attack-weight checks.
        private static void Filter(Limb __0, Entity __2, ref bool __result)
        {
            if (!__result || __0?.character is not Character c || c.SpeciesName != "wendigo") return;
            if (!moves.TryGetValue(__0.Params.ID, out var move) || Blade(c) == null ||
                __2 is not Character target || c.IsSameSpeciesOrGroup(target))
            {
                __result = false;
                return;
            }
            if (__0.attack.IsRunning) return;
            if (active.TryGetValue(c, out var prev) && !prev.Expired && !prev.Cancelled)
            {
                __result = false;
                return;
            }
            // Choose by body distance. Leave the larger native Range for the arm's backswing.
            float distance = Vector2.Distance(target.WorldPosition, c.WorldPosition);
            var rig = c.AnimController;
            var arm = rig.GetLimb(LimbType.RightForearm);
            var chargeArm = rig.GetLimb(LimbType.LeftArm);
            var leap = moves[WendigoMove.Leap];
            var charge = moves[WendigoMove.Charge];
            bool jump = distance >= leap.MinDistance && distance <= leap.Reach && rig.OnGround && !rig.InWater &&
                arm != null && !arm.IsSevered && arm.attack?.CoolDownTimer <= 0 &&
                Math.Abs(target.WorldPosition.Y - c.WorldPosition.Y) < 125;
            bool rush = !jump && distance >= charge.MinDistance && distance <= charge.Reach &&
                rig.OnGround && !rig.InWater && chargeArm != null && !chargeArm.IsSevered &&
                chargeArm.attack?.CoolDownTimer <= 0 &&
                Math.Abs(target.WorldPosition.Y - c.WorldPosition.Y) < 125;
            if (move.Limb == WendigoMove.Chain)
            {
                // Do not replace a ready leap or rush. Cover their cooldowns and longer corridors.
                __result = !jump && !rush && distance >= move.MinDistance && distance <= move.Reach &&
                    rig.OnGround && !rig.InWater && WendigoChain.Clear(c, target);
                return;
            }
            __result = distance <= move.Reach &&
                (move.Limb == WendigoMove.Leap ? jump : move.Limb == WendigoMove.Charge ? rush : !jump && !rush);
        }

        private static void Before(Limb __instance, float __0, Vector2 __1, IDamageable __2, ref float __4, out Vector2? __state)
        {
            __state = null;
            var c = __instance.character;
            if (c == null || c.SpeciesName != "wendigo") return;
            var rig = c.AnimController;
            if (rig.Collider.Enabled && !rig.InWater) __state = rig.Collider.SimPosition;
            var weapon = Blade(c);
            if (weapon == null || !moves.TryGetValue(__instance.Params.ID, out var move))
            {
                if (active.TryGetValue(c, out var lost))
                    lost.StopMotion(rig, Authority);
                active.Remove(c);
                __4 = float.MaxValue;
                return;
            }
            if (!active.TryGetValue(c, out var pose) || pose.Expired || pose.Cancelled)
            {
                pose?.StopMotion(rig, Authority);
                active.Remove(c);
                if (__instance.attack.IsRunning) { __4 = float.MaxValue; return; }
                pose = new WendigoPose(rig, weapon, __instance, move, __2 as Character);
                active.Add(c, pose);
            }
            // Advance the native timer through windup and recovery without forcing a hit.
            float elapsed = __instance.attack.AttackTimer + __0;
            if (pose.Chain != null && pose.Attacker == __instance)
            {
                __4 = float.MaxValue;
                if (!pose.Hit && CanContinue(c, pose) && pose.Chain.Advance(c, __2, elapsed, __0, Authority)
                    && Authority && __2 is Character victim)
                    __4 = Vector2.Distance(__instance.SimPosition, victim.AnimController.MainLimb.SimPosition) * 100f;
                return;
            }
            if (!Authority || pose.Attacker != __instance || pose.Hit || !CanContinue(c, pose) ||
                elapsed < move.Hit || __instance.attack.AttackTimer > move.End)
            {
                __4 = float.MaxValue;
                return;
            }
            // AI steering distance includes a velocity prediction. At contact use the
            // actual limb-to-target distance, still subject to native LOS and DamageRange.
            if (__4 != float.MaxValue && __2 is Character target && target.Submarine == c.Submarine &&
                move.Limb is WendigoMove.Thrust or WendigoMove.Leap or WendigoMove.Slam)
                __4 = Vector2.Distance(__instance.SimPosition, __1) * 100f;
        }

        private static void After(Limb __instance, IDamageable __2, bool __result, Vector2? __state)
        {
            var c = __instance.character;
            if (c == null || c.SpeciesName != "wendigo") return;
            var rig = c.AnimController;
            // Undo only the native collider-to-torso snap on the final attack frame.
            if (__state.HasValue && !__instance.attack.IsRunning && rig.Collider.Enabled &&
                rig.Collider.SimPosition == rig.MainLimb.SimPosition &&
                Vector2.DistanceSquared(rig.Collider.SimPosition, __state.Value) > .01f)
                rig.Collider.SetTransformIgnoreContacts(__state.Value, rig.Collider.Rotation);
            if (!__result || !Authority || !active.TryGetValue(c, out var pose) ||
                pose.Hit || pose.Attacker != __instance) return;
            pose.Hit = true;
            if (__2 is Character primary)
                Splash(c, primary, pose.Attacker, pose.Move.Radius * .01f);
        }

        private static void Splash(Character c, Character primary, Limb attacker, float radius)
        {
            var center = primary.AnimController.MainLimb;
            if (center == null || primary.Submarine != c.Submarine) return;
            foreach (var other in new List<Character>(Character.CharacterList))
            {
                if (other == c || other == primary || other.Removed || other.IsDead || !other.Enabled ||
                    other.Submarine != c.Submarine || c.IsSameSpeciesOrGroup(other) || c.IsFriendly(other) ||
                    other.GodMode || !attacker.attack.IsValidTarget(other)) continue;
                var limb = other.AnimController.MainLimb;
                if (limb == null || limb.IsSevered || limb.Removed ||
                    Vector2.DistanceSquared(limb.SimPosition, center.SimPosition) > radius * radius ||
                    Submarine.CheckVisibility(center.SimPosition, limb.SimPosition) != null ||
                    Submarine.CheckVisibility(attacker.SimPosition, limb.SimPosition) != null) continue;
                attacker.attack.DoDamageToLimb(c, limb, attacker.WorldPosition, 1f, false, attacker.body, attacker);
            }
        }

        private static void Animate(AnimController __instance, float __0)
        {
            var c = __instance.Character;
            if (c == null || c.SpeciesName != "wendigo" || !active.TryGetValue(c, out var pose)) return;
            if (pose.Cancelled || !CanContinue(c, pose))
            {
                pose.StopMotion(__instance, Authority);
                active.Remove(c);
            }
            else if (!pose.Advance(__instance, __0, Authority)) active.Remove(c);
        }

        private static void Grip(AnimController __instance, Item item, ref Vector2 itemPos, ref Vector2[] handlePos,
            ref bool aim, ref float holdAngle, ref float itemAngleRelativeToHoldAngle, out WendigoPose __state)
        {
            __state = null;
            var c = __instance.Character;
            if (c == null || c.SpeciesName != "wendigo" || !active.TryGetValue(c, out var pose) ||
                item != pose.Weapon || item.body == null || handlePos.Length < 2 || !CanContinue(c, pose)) return;
            __state = pose;
            aim = false;
            itemAngleRelativeToHoldAngle = 0f;
            pose.PrepareGrip(__instance, ref itemPos, ref handlePos, ref holdAngle);
        }

        private static void FitHands(AnimController __instance, WendigoPose __state) =>
            __state?.FitBlade(__instance);

#if CLIENT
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
#endif
    }

    // One cast belongs to one native attack. Never retarget a flying hook.
    internal sealed class WendigoChain
    {
        private readonly Character victim;
        private readonly WendigoMove move;
        private readonly float dir;
        private Vector2 aim;
        private bool thrown, hooked, broken;
        private float reel, applied;

        internal WendigoChain(Character victim, WendigoMove move, float dir)
        {
            this.victim = victim;
            this.move = move;
            this.dir = dir;
        }

        internal static bool Clear(Character owner, Character target)
        {
            if (target == null || target == owner || target.Removed || !target.Enabled || target.IsDead ||
                !target.IsHuman || target.GodMode || owner.IsFriendly(target) || owner.IsSameSpeciesOrGroup(target) ||
                target.Submarine != owner.Submarine || target.AnimController?.Collider?.Enabled != true ||
                target.AnimController.InWater || target.AnimController.Frozen || target.AnimController.SimplePhysicsEnabled)
                return false;
            var from = owner.AnimController.MainLimb.SimPosition;
            var to = target.AnimController.MainLimb.SimPosition;
            return Math.Abs(from.Y - to.Y) <= 1.15f &&
                Submarine.CheckVisibility(from, to) == null &&
                Submarine.CheckVisibility(owner.SimPosition, target.SimPosition) == null;
        }

        internal bool Advance(Character owner, IDamageable current, float t, float dt, bool authority)
        {
            if (broken || t > move.End + dt) return false;
            if (victim != current || !Clear(owner, victim) || owner.Stun > 0 || owner.AnimController.InWater)
                return Break();

            Vector2 origin = owner.AnimController.MainLimb.SimPosition;
            Vector2 offset = victim.AnimController.MainLimb.SimPosition - origin;
            float gap = dir * offset.X;
            if (gap <= 0 || gap > move.Reach * .01f + .35f) return Break();
            if (t < move.Takeoff) return false;
            if (!thrown)
            {
                thrown = true;
                aim = offset;
            }
            if (t < move.Catch) return false;
            if (!hooked)
            {
                // Side-step or retreat before contact to dodge. Check the full cast ray.
                if (Vector2.DistanceSquared(offset, aim) > .85f * .85f ||
                    Submarine.CheckVisibility(origin, origin + aim) != null) return Break();
                hooked = true;
            }
            if (t >= move.Hit)
            {
                StopPull();
                return gap <= move.FinishRange && offset.LengthSquared() <= move.FinishRange * move.FinishRange;
            }

            if (!authority) return false;
            // Accelerate towards a braking point in front of the blade. Drop the
            // constraint before impact so the native knockback is never cancelled.
            float remaining = gap - .86f;
            float desired = Math.Clamp(remaining * 7f, 0f, move.Speed);
            reel = Math.Min(desired, reel + dt * 60f);
            var rig = victim.AnimController;
            var collider = rig.Collider;
            float delta = Math.Clamp(-reel - collider.LinearVelocity.X * dir, -60f * dt, 60f * dt);
            if (remaining < 0 && collider.LinearVelocity.X * dir >= 0) return false;
            applied = Math.Clamp(applied - delta, 0, move.Speed);
            Shift(rig, delta * dir);
            return false;
        }

        private static void Shift(AnimController rig, float x)
        {
            var collider = rig.Collider;
            var change = new Vector2(x, 0);
            collider.ApplyLinearImpulse(change * collider.Mass, 16f);
            foreach (var part in rig.Limbs)
                if (!part.Removed && !part.IsSevered && part.body?.Enabled == true)
                    part.body.ApplyLinearImpulse(change * part.body.Mass, 16f);
        }

        private void StopPull()
        {
            // Only the authority accrues applied speed. Preserve unrelated impulses.
            if (applied <= 0) return;
            float budget = applied;
            applied = 0;
            if (victim == null || victim.Removed || victim.IsDead ||
                victim.AnimController?.Collider?.Enabled != true) return;
            var rig = victim.AnimController;
            float approach = -dir * rig.Collider.LinearVelocity.X;
            if (approach > 0) Shift(rig, dir * Math.Min(budget, approach));
        }

        internal bool Break()
        {
            StopPull();
            broken = true;
            return false;
        }

        internal float HandBlend(float t) =>
            MathHelper.SmoothStep(0, 1, t / move.Takeoff) *
            MathHelper.SmoothStep(1, 0, (t - (move.Hit - .26f)) / .22f);

#if CLIENT
        internal bool TryTip(Character owner, Vector2 hand, float time, out Vector2 tip)
        {
            tip = hand;
            if (!thrown || broken || victim.Removed || victim.IsDead || time < move.Takeoff || time >= move.Hit) return false;
            Vector2 point = hooked ? victim.AnimController.MainLimb.WorldPosition :
                owner.AnimController.MainLimb.WorldPosition + aim * 100f;
            float travel = MathHelper.SmoothStep(0, 1, (time - move.Takeoff) / (move.Catch - move.Takeoff));
            tip = Vector2.Lerp(hand, point, travel * MathHelper.SmoothStep(1, 0, (time - move.Hit + .13f) / .13f));
            return true;
        }
#endif
    }
}
