using Barotrauma;
using Barotrauma.Items.Components;
using Microsoft.Xna.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace TsmScalingWearable.Components
{
    class TsmScalingWearable : Wearable
    {
        private const float MIN_SCALE = 0.1f;
        private const float MAX_SCALE = 10.0f;

        //通过在xml中配置<Wearable tsmcomponent="scale" slots="OuterClothes" ScaleMultiplier="X.X"/>即可应用。推荐安全范围是0.1-2.0。
        [Serialize(1.0f, IsPropertySaveable.Yes, description: "缩放倍率 (0.1-10.0)")]
        public float ScaleMultiplier
        {
            get; set;
        }

        private sealed class ScaleState
        {
            internal HumanRagdollParams Original;
            internal RagdollParams OriginalInfo;
            internal HumanRagdollParams Applied;
            internal float Multiplier;
        }

        private static readonly ConditionalWeakTable<Character, ScaleState> states = new();
        private readonly HashSet<Character> pendingCharacters = new();
        private Character wearer;
        private bool removing;

        // 1.15.30 起 Item.Equip 直接调用非虚的 Wearable.Equip(Character, bool)，
        // 重写的 Equip(Character) 不会在穿戴时触发；所以有拾取者时保持更新，在 Update 里检测穿戴变化。
        public override bool UpdateWhenInactive => pendingCharacters.Count > 0 || wearer != null || picker != null;

        public TsmScalingWearable(Item item, ContentXElement element) : base(item, element)
        {
            ScaleMultiplier = MathHelper.Clamp(ScaleMultiplier, MIN_SCALE, MAX_SCALE);
        }

        public override void Equip(Character character)
        {
            base.Equip(character);
            SyncWearer();
        }

        public override void Unequip(Character character)
        {
            base.Unequip(character);
            QueueScaling(wearer);
            QueueScaling(character);
            if (character == null || wearer == character)
                wearer = null;
        }

        /// <summary>穿戴者变化时（穿上/脱下/换人）排队重算缩放。每帧调用，只做引用比较和槽位检查。</summary>
        private void SyncWearer()
        {
            if (removing)
                return;
            Character current = picker != null && IsInWearableSlots(picker) ? picker : null;
            if (current == wearer)
                return;
            QueueScaling(wearer);
            wearer = current;
            QueueScaling(current);
        }

        private void QueueScaling(Character character)
        {
            if (removing || character == null || !pendingCharacters.Add(character))
                return;
            // 脱下后仍需更新一次，且不能在库存同步事务中重建角色。
            OnActiveStateChanged?.Invoke(IsActive);
        }

        public override void Update(float deltaTime, Camera cam)
        {
            SyncWearer();
            if (pendingCharacters.Count > 0)
            {
                var characters = pendingCharacters.ToArray();
                pendingCharacters.Clear();
                try
                {
                    foreach (var character in characters)
                        ReconcileScaling(character);
                }
                finally
                {
                    OnActiveStateChanged?.Invoke(IsActive);
                }
            }
            if (wearer != null && !wearer.Removed && IsActive)
                base.Update(deltaTime, cam);
        }

        private bool IsInWearableSlots(Character character)
        {
            if (character?.Inventory == null || character.Removed || item.ParentInventory != character.Inventory ||
                !character.HasEquippedItem(item))
                return false;
            foreach (var allowedSlot in allowedSlots)
            {
                if (allowedSlot == InvSlotType.Any)
                    continue;
                foreach (InvSlotType slot in System.Enum.GetValues(typeof(InvSlotType)))
                {
                    if (slot != InvSlotType.Any && slot != InvSlotType.None && allowedSlot.HasFlag(slot) &&
                        !character.Inventory.IsInLimbSlot(item, slot))
                        return false;
                }
            }
            return true;
        }

        private static void ReconcileScaling(Character character)
        {
            if (!ValidateCharacter(character))
            {
                states.Remove(character);
                return;
            }

            states.TryGetValue(character, out ScaleState state);
            if (state != null && character.AnimController.RagdollParams != state.Applied)
            {
                states.Remove(character);
                state = null;
            }

            var equipped = new HashSet<TsmScalingWearable>();
            double multiplier = 1.0;
            foreach (var equippedItem in character.Inventory.AllItems)
            {
                if (equippedItem.Removed)
                    continue;
                foreach (var component in equippedItem.GetComponents<TsmScalingWearable>())
                {
                    if (component.removing || !component.IsInWearableSlots(character) || !equipped.Add(component))
                        continue;
                    float scale = component.ScaleMultiplier;
                    multiplier *= float.IsFinite(scale) ? MathHelper.Clamp(scale, MIN_SCALE, MAX_SCALE) : 1f;
                }
            }

            if (equipped.Count == 0)
            {
                if (state == null)
                    return;
                Rebuild(character, state.Original);
                character.Info.Ragdoll = state.OriginalInfo;
                states.Remove(character);
                return;
            }

            float desiredScale = (float)System.Math.Clamp(multiplier, MIN_SCALE, MAX_SCALE);
            if (state != null && state.Multiplier == desiredScale)
                return;
            var original = state?.Original ?? character.AnimController.RagdollParams as HumanRagdollParams;
            if (original == null)
                return;
            var cloned = CloneRagdollParams(original, desiredScale);
            if (cloned == null)
                return;
            if (state == null)
            {
                state = new ScaleState { Original = original, OriginalInfo = character.Info.Ragdoll };
                states.Add(character, state);
            }
            // 同一角色的所有装备共用原始基准-这样才能返回正常体型
            state.Applied = cloned;
            state.Multiplier = desiredScale;
            Rebuild(character, cloned);
        }

        private static void Rebuild(Character character, HumanRagdollParams ragdoll)
        {
            var anim = character.AnimController;
            var position = character.SimPosition;
            var velocity = anim.Collider.LinearVelocity;
            var direction = anim.Dir;
            var submarine = character.Submarine;
            int colliderIndex = anim.ColliderIndex;
            // Companion Update：断肢状态挂在旧布娃娃的关节上，Recreate 会把肢体"长回来"。
            // 先记下哪些关节断了，重建后按同样的肢体类型再断开（不播特效、不掉义肢）。
            var severedJoints = new List<(LimbType A, LimbType B)>();
            foreach (var joint in anim.LimbJoints)
            {
                if (joint != null && joint.IsSevered && joint.LimbA != null && joint.LimbB != null)
                    severedJoints.Add((joint.LimbA.type, joint.LimbB.type));
            }
            var wearables = new HashSet<Wearable>();
            foreach (var equippedItem in character.Inventory.AllItems)
            {
                if (!character.HasEquippedItem(equippedItem))
                    continue;
                foreach (var wearable in equippedItem.GetComponents<Wearable>())
                    if (wearable.IsActive && wearable.Picker == character)
                        wearables.Add(wearable);
            }

            character.Info.Ragdoll = ragdoll;
            anim.prevCollisionCategory = 0;
            anim.Recreate(ragdoll);
            anim.colliderIndex = 0;
            for (int i = 0; anim.TryGetCollider(i, out PhysicsBody collider); i++)
                collider.Submarine = submarine;
            foreach (var limb in anim.Limbs)
                limb.body.Submarine = submarine;
            if (anim.TryGetCollider(colliderIndex, out _))
                anim.ColliderIndex = colliderIndex;
            if (anim.Dir != direction)
                anim.Flip();
            anim.SetPosition(position, lerp: false);
            anim.Collider.LinearVelocity = velocity;
            anim.prevCollisionCategory = 0;
            anim.UpdateCollisionCategories();
            anim.Collider.UpdateDrawPosition(interpolate: false);
            foreach (var limb in anim.Limbs)
            {
                limb.body.LinearVelocity = velocity;
                limb.body.UpdateDrawPosition(interpolate: false);
#if CLIENT
                // 1.15.30：Limb.LightSource 改为 Limb.LimbLights（一个肢体可有多个光源）
                foreach (var light in limb.LimbLights)
                {
                    if (light?.LightSource != null) light.LightSource.ParentSub = submarine;
                }
#endif
            }

            if (severedJoints.Count > 0)
                RestoreSeveredJoints(anim, severedJoints);

            // 只重绑穿戴（义肢的 Wearable 也在这里重新装回断开的肢体位置）
            foreach (var wearable in wearables)
            {
                if (wearable.Item.Removed)
                    continue;
                if (wearable is TsmScalingWearable scaling)
                    scaling.Rebind(character);
                else
                    wearable.Equip(character);
            }
        }

        private static void RestoreSeveredJoints(AnimController anim, List<(LimbType A, LimbType B)> severed)
        {
            foreach (var joint in anim.LimbJoints)
            {
                if (joint == null || joint.IsSevered || joint.LimbA == null || joint.LimbB == null)
                    continue;
                foreach (var (a, b) in severed)
                {
                    bool match = (joint.LimbA.type == a && joint.LimbB.type == b) || (joint.LimbA.type == b && joint.LimbB.type == a);
                    if (!match)
                        continue;
                    try
                    {
                        anim.SeverLimbJoint(joint, showHints: false, disableSeverEffects: true, dropProstheses: false);
                        // 断下来的那一截在重建前已经处理过，不要再掉一截新的在地上
                        Limb loose = joint.LimbA.IsSevered ? joint.LimbA : joint.LimbB.IsSevered ? joint.LimbB : null;
                        loose?.SkipSeveredFadeOutTimer();
                    }
                    catch (System.Exception e)
                    {
                        LuaCsLogger.LogError($"[TSM缩放] 恢复断肢失败 {a}-{b}: {e.Message}");
                    }
                    break;
                }
            }
        }

        private void Rebind(Character character) => base.Equip(character);

        public override void RemoveComponentSpecific()
        {
            removing = true;
            if (wearer != null)
                pendingCharacters.Add(wearer);
            base.Unequip(wearer ?? picker);
            wearer = null;
            foreach (var character in pendingCharacters)
                ReconcileScaling(character);
            pendingCharacters.Clear();
            base.RemoveComponentSpecific();
        }

        private static bool ValidateCharacter(Character character)
        {
            if (character == null || character.Removed)
                return false;
            if (!character.IsHuman)
                return false;
            if (character.Info?.Ragdoll == null)
                return false;
            if (character.Inventory == null || character.AnimController?.Collider == null)
                return false;
            return true;
        }

        private static HumanRagdollParams CloneRagdollParams(HumanRagdollParams original, float scale)
        {
            try
            {
                var clonedDoc = new XDocument(original.doc);
                original.Serialize(clonedDoc.Root, alsoChildren: false);
                var cloned = new HumanRagdollParams
                {
                    doc = clonedDoc,
                    IsLoaded = true,
                    Path = original.Path,
                    SpeciesName = original.SpeciesName
                };

                cloned.CreateColliders();
                cloned.CreateLimbs();
                cloned.CreateJoints();
                cloned.Deserialize();
                cloned.isVariantScaleApplied = original.isVariantScaleApplied;
                cloned.TextureScale = original.TextureScale;
                cloned.SourceRectScale = original.SourceRectScale;
                cloned.LimbScale = original.LimbScale * scale;
                cloned.JointScale = original.JointScale * scale;

                return cloned;
            }
            catch (System.Exception e)
            {
                LuaCsLogger.LogError($"缩放副本分离异常了: {e.Message}");
                return null;
            }
        }

    }
}
