using System;
using System.Linq;
using System.Reflection;

using Microsoft.Xna.Framework;

#if CLIENT
using Microsoft.Xna.Framework.Graphics;
#endif

using HarmonyLib;

using Barotrauma;
using Barotrauma.Items.Components;

namespace tsm_js_mg
{
    partial class ManualTurret : ItemComponent
    {
        private Turret turret;
        private FieldInfo targetRotationField;
        private FieldInfo userField;
        private FieldInfo resetActiveUserTimerField;
        private Character currentUser;

        public ManualTurret(Item item, ContentXElement element) : base(item, element)
        {
            IsActive = true;
            canBeSelected = true;
            characterUsable = true;
        }

        private void InitializeReflection()
        {
            if (targetRotationField != null) return;

            Type turretType = typeof(Turret);
            targetRotationField = turretType.GetField("targetRotation", BindingFlags.NonPublic | BindingFlags.Instance);
            userField = turretType.GetField("user", BindingFlags.NonPublic | BindingFlags.Instance);
            resetActiveUserTimerField = turretType.GetField("resetActiveUserTimer", BindingFlags.NonPublic | BindingFlags.Instance);
        }

        public override bool Pick(Character picker)
        {
            return false;
        }

        public override bool Select(Character character)
        {
            if (character == null || character.Removed) return false;

            currentUser = character;
            IsActive = true;

            return true;
        }

        public override void Unequip(Character character)
        {
            if (character == currentUser)
            {
                currentUser = null;
            }
        }

        public override void Update(float deltaTime, Camera cam)
        {
            if (turret == null)
            {
                turret = item.GetComponent<Turret>();
                if (turret == null) return;
            }

            InitializeReflection();

            if (currentUser != null)
            {
                bool isStillSelected = currentUser.SelectedItem == item || currentUser.SelectedSecondaryItem == item;
                if (!isStillSelected || currentUser.Removed)
                {
                    currentUser = null;
                    if (userField != null)
                    {
                        userField.SetValue(turret, null);
                    }
                    turret.IsActive = false;
                    return;
                }

#if CLIENT
                if (PlayerInput.KeyHit(Microsoft.Xna.Framework.Input.Keys.R))
                {
                    TryReload(currentUser);
                }
#endif
            }

            if (currentUser == null)
            {
                return;
            }

            if (userField != null)
            {
                userField.SetValue(turret, currentUser);
            }

            if (resetActiveUserTimerField != null)
            {
                resetActiveUserTimerField.SetValue(turret, 1f);
            }

            Vector2 barrelWorldPos = new Vector2(
                item.WorldRect.X + turret.TransformedBarrelPos.X,
                item.WorldRect.Y - turret.TransformedBarrelPos.Y
            );

            Vector2 offset = currentUser.CursorWorldPosition - barrelWorldPos;
            offset.Y = -offset.Y;
            float targetRotation = MathUtils.WrapAngleTwoPi(MathUtils.VectorToAngle(offset));

            if (targetRotationField != null)
            {
                targetRotationField.SetValue(turret, targetRotation);
            }

            turret.IsActive = true;

#if CLIENT
            UpdateProjSpecific(deltaTime, cam);
#endif
        }

        private void TryReload(Character character)
        {
            if (character?.Inventory == null) return;

            var itemContainer = item.GetComponent<ItemContainer>();
            if (itemContainer?.Inventory == null) return;

            int ammoSlot = 0;
            var currentAmmo = itemContainer.Inventory.GetItemAt(ammoSlot);

            Item bestAmmo = null;
            foreach (var invItem in character.Inventory.AllItemsMod)
            {
                if (invItem == null || invItem == item) continue;
                if (invItem.HasTag("weapon")) continue;
                if (invItem.ConditionPercentage <= 0) continue;

                if (itemContainer.Inventory.CanBePutInSlot(invItem, ammoSlot))
                {
                    if (bestAmmo == null || invItem.ConditionPercentage > bestAmmo.ConditionPercentage)
                    {
                        bestAmmo = invItem;
                    }
                }
            }

            if (bestAmmo == null && currentAmmo == null) return;

            if (bestAmmo != null)
            {
                if (currentAmmo != null)
                {
                    if (!character.Inventory.TryPutItem(currentAmmo, character, CharacterInventory.AnySlot))
                    {
                        currentAmmo.Drop(character);
                    }
                }
                itemContainer.Inventory.TryPutItem(bestAmmo, ammoSlot, allowSwapping: false, allowCombine: false, user: character);
            }
            else if (currentAmmo != null)
            {
                if (!character.Inventory.TryPutItem(currentAmmo, character, CharacterInventory.AnySlot))
                {
                    currentAmmo.Drop(character);
                }
            }
        }

        public override bool Use(float deltaTime, Character character = null)
        {
            if (turret == null) return false;
            if (character != currentUser) return false;

            // 超级绿皮欺骗！本质上其实是传递null给Turret，让它认为是AI控制，从而绕过characterUsable检查~
            return turret.Use(deltaTime, null);
        }

        public override bool SecondaryUse(float deltaTime, Character character = null)
        {
            if (turret == null) return false;
            if (character != currentUser) return false;
            if (character.Inventory == null) return false;

            var itemContainer = item.GetComponent<ItemContainer>();
            if (itemContainer?.Inventory == null) return false;

            int ammoSlot = 0;
            var currentAmmo = itemContainer.Inventory.GetItemAt(ammoSlot);

            // 这些实际上是R换弹和自动换弹逻辑。如果双击角色物品栏内的弹药实际上也可以手动装弹。所以如果不想要可以删除。
            Item bestAmmo = null;
            foreach (var invItem in character.Inventory.AllItemsMod)
            {
                if (invItem == null || invItem == item) continue;
                if (invItem.HasTag("weapon")) continue;
                if (invItem.ConditionPercentage <= 0) continue;

                if (itemContainer.Inventory.CanBePutInSlot(invItem, ammoSlot))
                {
                    if (bestAmmo == null || invItem.ConditionPercentage > bestAmmo.ConditionPercentage)
                    {
                        bestAmmo = invItem;
                    }
                }
            }

            if (bestAmmo == null && currentAmmo == null) return false;

            if (currentAmmo != null)
            {
                if (!character.Inventory.TryPutItem(currentAmmo, character, CharacterInventory.AnySlot))
                {
                    currentAmmo.Drop(character);
                }
            }

            if (bestAmmo != null)
            {
                return itemContainer.Inventory.TryPutItem(bestAmmo, ammoSlot, allowSwapping: false, allowCombine: false, user: character);
            }

            return true;
        }

#if CLIENT
        partial void UpdateProjSpecific(float deltaTime, Camera cam);

        public override void DrawHUD(SpriteBatch spriteBatch, Character character)
        {
            if (turret == null) return;
            if (character != currentUser) return;

            // 遗憾的是，这种方法很难兼容燃烬的义眼义体显示特殊弹容。不过在xml可以自定义自己的准星就是了。
            turret.DrawHUD(spriteBatch, character);
        }

        public override void UpdateHUDComponentSpecific(Character character, float deltaTime, Camera cam)
        {
            if (turret == null) return;
            if (character != currentUser) return;

            turret.UpdateHUDComponentSpecific(character, deltaTime, cam);
        }
#endif
    }
}