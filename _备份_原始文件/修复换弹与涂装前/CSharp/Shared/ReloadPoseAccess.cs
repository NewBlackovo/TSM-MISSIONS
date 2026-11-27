using System;
using Barotrauma.Items.Components;
#if CLIENT
using Barotrauma.Sounds;
#endif

namespace Barotrauma.TSM
{
    // Keep engine vectors and System.Single values in CLR. Lua receives numeric doubles.
    public static class ReloadPoseAccess
    {
        private static readonly Action<RangedWeapon, float> SetChargeLimit =
            typeof(RangedWeapon)
                .GetProperty(nameof(RangedWeapon.MaxChargeTime)).GetSetMethod(true)
                .CreateDelegate<Action<RangedWeapon, float>>();

        public static double ReadChargeLimit(RangedWeapon weapon) => weapon.MaxChargeTime;

        public static void ChargeLimit(RangedWeapon weapon, double limit) =>
            SetChargeLimit(weapon, (float)limit);

        public static double Angle(Holdable hold, string field) =>
            field == "HoldAngle" ? hold.HoldAngle : hold.AimAngle;

        public static void SetAngle(Holdable hold, string field, double angle)
        {
            if (field == "HoldAngle")
            {
                hold.HoldAngle = (float)angle;
            }
            else
            {
                hold.AimAngle = (float)angle;
            }
        }

        public static int ShellCapacity(ItemInventory inventory, Item ammo, int slot) =>
            Math.Min(ammo.Prefab.GetMaxStackSize(inventory), inventory.Container.GetMaxStackSize(slot));

        public static bool CommitShell(ItemInventory inventory, Item ammo, int slot, Character actor)
        {
            var source = ammo.ParentInventory;
            if (source == null || source == inventory)
            {
                return false;
            }
            if (!inventory.TryPutItem(ammo, slot, false, false, actor,
                    createNetworkEvent: false, triggerOnInsertedEffects: false))
            {
                return false;
            }
#if SERVER
            // Publish the two settled inventories. Sending the internal Drop would briefly put the shell in the world.
            source.CreateNetworkEvent();
            inventory.CreateNetworkEvent();
#endif
            return true;
        }

#if CLIENT
        public static int DraggedItemCount() => Inventory.DraggingItems.Count;

        public static Item DraggedItem(int index) => Inventory.DraggingItems[index];

        public static SoundChannel PlayReloadSound(Sound asset, Item item, float volume, float range, float pitch) =>
            SoundPlayer.PlaySound(asset, item.WorldPosition, volume, range, pitch);

        public static void MoveReloadSound(SoundChannel channel, Item item)
        {
            var position = item.WorldPosition;
            channel.Position = new Microsoft.Xna.Framework.Vector3(position.X, position.Y, 0);
        }
#endif

        public static double Scale(Item item) => item.Scale;

        public static double Coordinate(Holdable hold, string field, bool horizontal)
        {
            var value = field switch
            {
                "HoldPos" => hold.HoldPos,
                "AimPos" => hold.AimPos,
                "Handle1" => hold.Handle1,
                "Handle2" => hold.Handle2,
                _ => throw new System.ArgumentException(field)
            };
            if (!horizontal)
            {
                return value.Y;
            }
            return hold.Item.FlippedX && (field == "Handle1" || field == "Handle2") ? -value.X : value.X;
        }

        public static void SetPoint(Holdable hold, string field, double x, double y)
        {
            switch (field)
            {
                case "HoldPos":
                    hold.HoldPos = new((float)x, (float)y);
                    break;
                case "AimPos":
                    hold.AimPos = new((float)x, (float)y);
                    break;
                case "Handle1":
                    hold.Handle1 = new((float)x, (float)y);
                    break;
                case "Handle2":
                    hold.Handle2 = new((float)x, (float)y);
                    break;
                default:
                    throw new System.ArgumentException(field);
            }
        }
    }
}
