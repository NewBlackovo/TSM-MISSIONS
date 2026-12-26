using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using Microsoft.Xna.Framework;
#if CLIENT
// 本文件放在 Shared，服务端也会编译；服务端 LuaCs 不引用 MonoGame.Graphics。
using Microsoft.Xna.Framework.Graphics;
#endif

namespace TsmTransmog.Components
{
    // 幻化器：把原来画在 WearableSprite 层的整套贴图，改成 Limb.ActiveSprite 的 exclusive ConditionalSprite。
    // Limb.Draw 的 ShouldHideLimb() 仍然只判断「要不要画 ActiveSprite」，所以换成基础肢体后，
    // 衣服的 hidelimb / hideotherwearables / alphaclip / 深度继承都会按原版逻辑生效。
    internal sealed class TsmTransmogWearable : Wearable
    {
        private readonly Dictionary<LimbType, ContentXElement> spritesByLimb = new();
        private Character wearer;
        private bool removing;
        private static readonly InvSlotType[] SlotTypes = Enum.GetValues<InvSlotType>();

        public TsmTransmogWearable(Item item, ContentXElement element)
            : base(item, WithoutNativeSprites(element))
        {
            // base 用的是去掉 <sprite> 的副本：Wearable 仍负责槽位 / AllowedSlots / OnWearing 等行为，
            // 但不再把旧幻化图作为 WearableSprite 挂到 Limb.WearingItems 上。
            foreach (var child in element.Elements())
            {
                if (!child.Name.LocalName.Equals("sprite", StringComparison.OrdinalIgnoreCase)) continue;
                string limbText = child.GetAttributeString("limb", "Head");
                if (Enum.TryParse(limbText, true, out LimbType limbType))
                {
                    spritesByLimb[limbType] = child;
                }
            }
        }

        internal bool TryGetSprite(LimbType limb, out ContentXElement sprite) =>
            spritesByLimb.TryGetValue(limb, out sprite);

        // 去掉原生 Wearable 的贴图后，WearableSprite.Equip 不会再把 IsActive 置 true；
        // 这里始终允许 Update 轮询，穿戴/卸下/缩放重建后重新对账都靠它。
        public override bool UpdateWhenInactive => true;

        public override void Update(float deltaTime, Camera cam)
        {
#if CLIENT
            SyncWearer();
            if (wearer != null)
            {
                if (!IsActive) IsActive = true;
                TsmTransmogState.Reconcile(wearer);
                base.Update(deltaTime, cam);
            }
            else if (IsActive)
            {
                IsActive = false;
            }
#else
            IsActive = picker != null && IsInWearableSlots(picker);
            // A card moved to the backpack may still have a picker. Do not run
            // OnWearing or move the item to the picker when not in the card slot.
            if (IsActive) base.Update(deltaTime, cam);
#endif
        }

#if CLIENT
        private void SyncWearer()
        {
            if (removing) return;
            Character current = picker != null && !picker.Removed && IsInWearableSlots(picker) ? picker : null;
            if (ReferenceEquals(current, wearer)) return;
            Character old = wearer;
            wearer = current;
            if (old != null) TsmTransmogState.Reconcile(old);
        }

#endif
        internal bool IsInWearableSlots(Character character)
        {
            if (removing || character?.Inventory == null || character.Removed ||
                item.ParentInventory != character.Inventory || !character.HasEquippedItem(item))
                return false;
            foreach (var allowedSlot in allowedSlots)
            {
                if (allowedSlot == InvSlotType.Any) continue;
                foreach (InvSlotType slot in SlotTypes)
                {
                    if (slot != InvSlotType.Any && slot != InvSlotType.None && allowedSlot.HasFlag(slot) &&
                        !character.Inventory.IsInLimbSlot(item, slot))
                        return false;
                }
            }
            return true;
        }

        public override void RemoveComponentSpecific()
        {
            removing = true;
            Character affected = wearer ?? picker;
            base.RemoveComponentSpecific();
            wearer = null;
#if CLIENT
            if (affected != null) TsmTransmogState.Reconcile(affected);
#endif
        }

        private static ContentXElement WithoutNativeSprites(ContentXElement element)
        {
            var copy = new XElement(element);
            foreach (var child in copy.Elements().ToList())
            {
                if (child.Name.LocalName.Equals("sprite", StringComparison.OrdinalIgnoreCase))
                    child.Remove();
            }
            return new ContentXElement(element.ContentPackage, copy);
        }
    }

#if CLIENT
    internal static class TsmTransmogState
    {
        internal static bool Enabled;
        private static readonly ConditionalWeakTable<Character, AppliedForm> Forms = new();
        private static readonly HashSet<string> LoggedErrors = new();
        private static readonly MethodInfo CalculateDrawParametersMethod =
            typeof(Limb).GetMethod("CalculateDrawParameters", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        // Restore the native sprites before the game reconstructs the head.
        // RecreateSprites expects a <conditionalsprite> parent, not a wearable <sprite>.
        internal static void BeforeRecreate(Limb __instance) => Restore(__instance.character);

        internal static void Restore(Character character)
        {
            if (character == null || !Forms.TryGetValue(character, out var form)) return;
            Forms.Remove(character);
            SafeDispose(form);
        }

        internal static void RestoreAll()
        {
            foreach (var pair in Forms.ToArray()) Restore(pair.Key);
            LoggedErrors.Clear();
        }

        internal static void Reconcile(Character character)
        {
            if (!Enabled || character == null) return;

            Forms.TryGetValue(character, out AppliedForm previous);
            if (character.Removed || character.AnimController == null)
            {
                if (previous != null)
                {
                    SafeDispose(previous);
                    Forms.Remove(character);
                }
                return;
            }

            var chosen = FindActive(character);
            if (previous != null && (chosen != previous.Source || !previous.IsValid(character)))
            {
                SafeDispose(previous);
                Forms.Remove(character);
                previous = null;
            }
            if (chosen == null) return;

            if (previous == null)
            {
                var created = TryApply(character, chosen);
                if (created != null) Forms.Add(character, created);
            }
            else
            {
                previous.Refresh();
            }
        }

        private static TsmTransmogWearable FindActive(Character character)
        {
            if (character.Inventory == null) return null;
            foreach (var item in character.Inventory.AllItems)
            {
                if (item == null || item.Removed) continue;
                foreach (var component in item.GetComponents<TsmTransmogWearable>())
                {
                    if (component != null && component.IsInWearableSlots(character)) return component;
                }
            }
            return null;
        }

        private static AppliedForm TryApply(Character character, TsmTransmogWearable source)
        {
            var form = new AppliedForm { Source = source, LimbArray = character.AnimController.Limbs };
            foreach (var limb in character.AnimController.Limbs)
            {
                if (limb == null || limb.Removed) continue;
                if (!source.TryGetSprite(limb.type, out var spriteElement)) continue;
                try
                {
                    var entry = TryCreateEntry(character, limb, source, spriteElement);
                    if (entry != null) form.Entries.Add(entry);
                }
                catch (Exception e)
                {
                    LogOnce("apply:" + source.Item.Prefab.Identifier + ":" + limb.type, e);
                }
            }
            if (form.Entries.Count == 0)
            {
                SafeDispose(form);
                return null;
            }
            return form;
        }

        private static Entry TryCreateEntry(Character character, Limb limb, TsmTransmogWearable source, ContentXElement spriteElement)
        {
            // WearableSprite 仍只作为“读数器”使用，不会放进 Limb.WearingItems。
            // 这样 origin / 缩放 / inheritsourcerect / inheritorigin / rotation 都与旧的绘制完全一致。
            var reader = new WearableSprite(spriteElement, source) { Variant = source.Variant };
            try
            {
                reader.Picker = character;
                if (!reader.IsInitialized) reader.Init(character);
                if (reader.Sprite?.Texture == null) return null;

                var tuple = InvokeCalculateDrawParameters(limb, reader);
                Rectangle rect = reader.Sprite.SourceRect;
                Vector2 origin = tuple.Item2;
                float wearableScale = tuple.Item4;
                float baseScale = limb.Scale * limb.TextureScale;
                if (baseScale <= 0f) return null;
                float scaleMultiplier = wearableScale / baseScale;

                var formSprite = new TsmFormSprite(
                    limb, spriteElement, reader.SpritePath, rect, origin, limb.Sprite.Depth,
                    scaleMultiplier, reader.Rotation);

                var conditionalEl = new XElement("conditionalsprite", new XAttribute("exclusive", "true"));
                var conditional = new ConditionalSprite(
                    new ContentXElement(spriteElement.ContentPackage, conditionalEl), limb);
                conditional.Sprite = formSprite;
                conditional.CheckConditionals(); // 空 condition 且 Target 非空 -> 恒为 true
                limb.ConditionalSprites.Insert(0, conditional);

                var entry = new Entry
                {
                    Limb = limb,
                    Conditional = conditional,
                    OriginalTintMask = limb.TintMask,
                    OriginalDamagedSprite = limb.DamagedSprite,
                    OriginalOtherWearables = limb.OtherWearables.ToList(),
                    SourceElement = spriteElement
                };

                // 不接受染色 / 原版受伤叠加 / 只属于原脸的头发、胡须、脸饰。
                // 颜色乘法由 TsmFormSprite.Draw 里的白色覆盖解决；TintMask 的 ThresholdTint 则必须清空。
                limb.TintMask = null;
                limb.DamagedSprite = null;
                limb.OtherWearables.Clear();
                limb.UpdateWearableTypesToHide();
                return entry;
            }
            finally
            {
                reader.Remove();
            }
        }

        private static (Color, Vector2, float, float, float) InvokeCalculateDrawParameters(Limb limb, WearableSprite sprite)
        {
            if (CalculateDrawParametersMethod == null)
                throw new MissingMethodException("Limb.CalculateDrawParameters");
            try
            {
                object result = CalculateDrawParametersMethod.Invoke(limb, new object[] { sprite, 0f, Color.White, 1f });
                return (ValueTuple<Color, Vector2, float, float, float>)result;
            }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                throw e.InnerException;
            }
        }

        private static void SafeDispose(AppliedForm form)
        {
            try { form.Dispose(); }
            catch (Exception e) { LogOnce("dispose", e); }
        }

        private static void LogOnce(string key, Exception e)
        {
            if (LoggedErrors.Add(key))
                LuaCsLogger.LogError("[TSM幻化] " + key + ": " + e.Message + "\n" + e.StackTrace);
        }

        private sealed class Entry
        {
            public Limb Limb;
            public ConditionalSprite Conditional;
            public Sprite OriginalTintMask;
            public Sprite OriginalDamagedSprite;
            public List<WearableSprite> OriginalOtherWearables;
            public ContentXElement SourceElement;
        }

        private sealed class AppliedForm
        {
            public TsmTransmogWearable Source;
            public Limb[] LimbArray;
            public readonly List<Entry> Entries = new();

            public bool IsValid(Character character)
            {
                var limbs = character.AnimController.Limbs;
                if (!ReferenceEquals(LimbArray, limbs) || Entries.Count == 0) return false;
                foreach (var entry in Entries)
                {
                    if (entry.Limb == null || entry.Limb.Removed) return false;
                    if (!entry.Limb.ConditionalSprites.Contains(entry.Conditional)) return false;
                }
                // Limb 数组被原地替换或者新增了肢体时也要重新应用。
                foreach (var limb in limbs)
                {
                    if (limb == null || limb.Removed) continue;
                    if (Source.TryGetSprite(limb.type, out _) && !Entries.Any(e => ReferenceEquals(e.Limb, limb)))
                        return false;
                }
                return true;
            }

            public void Refresh()
            {
                // Recreate / LoadHeadAttachments 可能重新塞回原版头发等 OtherWearables，持续压住。
                foreach (var entry in Entries)
                {
                    var limb = entry.Limb;
                    if (limb == null || limb.Removed) continue;
                    if (limb.OtherWearables.Count > 0)
                    {
                        // Head attachments may have changed since the original snapshot.
                        foreach (var old in entry.OriginalOtherWearables)
                            if (!limb.OtherWearables.Contains(old)) old?.Sprite?.Remove();
                        entry.OriginalOtherWearables = limb.OtherWearables.ToList();
                        limb.OtherWearables.Clear();
                        limb.UpdateWearableTypesToHide();
                    }
                    if (limb.TintMask != null) limb.TintMask = null;
                    if (limb.DamagedSprite != null) limb.DamagedSprite = null;
                }
            }

            public void Dispose()
            {
                foreach (var entry in Entries)
                {
                    var limb = entry.Limb;
                    if (limb == null) continue;
                    if (!limb.Removed)
                    {
                        limb.ConditionalSprites.Remove(entry.Conditional);
                        entry.Conditional.Remove();
                        // RecreateSprites()（例如 ReloadHead）会把同一个源元素的 ConditionalSprite 换成普通 Sprite，
                        // 不再是带缩放/去染色的 TsmFormSprite。若还有这种残留，也从列表移除，否则卸下幻化后仍会留着它。
                        for (int i = limb.ConditionalSprites.Count - 1; i >= 0; i--)
                        {
                            var other = limb.ConditionalSprites[i];
                            if (other == null || ReferenceEquals(other, entry.Conditional)) continue;
                            var otherSprite = other.Sprite ?? other.DeformableSprite?.Sprite;
                            if (otherSprite != null && ReferenceEquals(otherSprite.SourceElement, entry.SourceElement))
                            {
                                limb.ConditionalSprites.RemoveAt(i);
                                other.Remove();
                            }
                        }
                        limb.TintMask = entry.OriginalTintMask;
                        limb.DamagedSprite = entry.OriginalDamagedSprite;
                        if (limb.OtherWearables.Count > 0)
                        {
                            foreach (var wearable in limb.OtherWearables)
                                wearable?.Sprite?.Remove();
                            limb.OtherWearables.Clear();
                        }
                        limb.OtherWearables.AddRange(entry.OriginalOtherWearables);
                        limb.UpdateWearableTypesToHide();
                    }
                    else
                    {
                        // Limb.RemoveProjSpecific 清掉了 ConditionalSprites / TintMask / DamagedSprite
                        // （我们之前把它们置 null 了，所以这里要手动释放保存的引用）。
                        entry.OriginalTintMask?.Remove();
                        entry.OriginalDamagedSprite?.Remove();
                        foreach (var wearable in entry.OriginalOtherWearables)
                            wearable?.Sprite?.Remove();
                    }
                }
                Entries.Clear();
            }
        }

        // Sprite.Draw 是 virtual：用它做三件 ConditionalSprite 本身做不到的事：
        // 1) 每次 Draw 前恢复被 CalculateHeadPosition 改写的 SourceRect（头部定位保持原样）；
        // 2) 乘上原 WearableSprite 的独立 scale；
        // 3) 传入白色（只保留 alpha），不接收肤色等染色。
        private sealed class TsmFormSprite : Sprite
        {
            private readonly Limb limb;
            private readonly Rectangle tunedRect;
            private readonly float scaleMultiplier;
            private readonly float wearableRotation;

            public TsmFormSprite(Limb limb, ContentXElement element, string path, Rectangle rect, Vector2 origin,
                float depth, float scaleMultiplier, float wearableRotation)
                : base(element, "", path)
            {
                this.limb = limb;
                tunedRect = rect;
                this.scaleMultiplier = scaleMultiplier;
                this.wearableRotation = wearableRotation;
                SourceRect = rect;
                Origin = origin;
                Depth = depth;
            }

            public override void Draw(ISpriteBatch spriteBatch, Vector2 pos, Color color, Vector2 origin,
                float rotate, Vector2 scale, SpriteEffects spriteEffect = SpriteEffects.None, float? depth = null)
            {
                // CharacterInfo.CalculateHeadPosition 会把 head 的 SourceRect 改成 SheetIndex 网格。
                // 幻化头的 sourcerect/origin 是调好的，这里每次绘制前恢复。
                if (SourceRect != tunedRect) SourceRect = tunedRect;

                // 与原 WearableSprite 的 CalculateDrawParameters 一致：rotation —— wearable.Rotation * Dir。
                float rotationOffset = -wearableRotation * limb.Dir;

                // 普通渲染用白色覆盖肤色等染色；但 LightManager 的光照遮挡 pass 会用
                // overrideColor（舱室环境光，暗处为黑色）再画一次角色，必须原样使用该 color，
                // 否则整个幻化皮肤在光照 pass 里也变成白色，看起来发白发光。
                var rawBatch = spriteBatch as SpriteBatch;
                var currentEffect = rawBatch?.GetCurrentEffect();
                bool preserveSuppliedColor = currentEffect != null ||
                    (limb.character != null && limb.character.ExternalHighlight);
                Color drawColor = preserveSuppliedColor
                    ? color
                    : new Color((byte)255, (byte)255, (byte)255, color.A);

                base.Draw(spriteBatch, pos, drawColor, origin, rotate + rotationOffset,
                    scale * scaleMultiplier, spriteEffect, depth);
            }
        }
    }
#endif
}
