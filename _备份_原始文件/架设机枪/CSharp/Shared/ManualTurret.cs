using System;
using System.Reflection;
using Microsoft.Xna.Framework;
using HarmonyLib;
using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Items.Components;

namespace tsm_js_mg
{
    /// <summary>
    /// 手动架设机枪（items/turrets/heavy_machinegun.xml 的 &lt;ManualTurret /&gt;）。
    /// 玩家选中已安装的机枪后：鼠标瞄准、左键开火、R 键换弹；没弹时开火会自动换弹。
    ///
    /// 联机设计：
    /// - 操作者 = 当前"选中"这件物品的角色。SelectedItem 本身由原版同步，所以每台机器都能自己得出同一个操作者。
    /// - 瞄准角度在每台机器上用操作者的 CursorWorldPosition 计算（原版会把它同步给服务端和其他客户端，原版炮塔也是这么做的）。
    /// - 开火、换弹只在服务端（或单机）执行，客户端的 R 键通过组件事件请求服务端；物品移动由原版库存同步下发。
    /// - 开火走 Turret.TryLaunch 并带上操作者，击杀/伤害记到玩家名下，天赋生效（旧版传 null 会丢失这些）。
    /// </summary>
    partial class ManualTurret : ItemComponent, IClientSerializable
    {
        private const float UserScanInterval = 0.25f;
        private const float AutoReloadCooldown = 1.0f;
        private const float ReloadRequestCooldown = 0.3f;
        private const int AmmoSlot = 0;

        private Turret turret;
        private ItemContainer ammoContainer;
        private Holdable holdable;
        private Character currentUser;
        private float userScanTimer;
        private float autoReloadTimer;
        private float reloadRequestTimer;

        // ---- 原版私有成员：加载时解析一次，失败只警告一次并降级，不再每帧反射 ----
        private delegate bool TryLaunchDelegate(Turret turret, float deltaTime, Character character, bool ignorePower);
        private static readonly AccessTools.FieldRef<Turret, float> TargetRotationRef = FieldRef<float>("targetRotation");
        private static readonly AccessTools.FieldRef<Turret, float> ResetActiveUserTimerRef = FieldRef<float>("resetActiveUserTimer");
        private static readonly AccessTools.FieldRef<Turret, bool> IsUseBeingCalledRef = FieldRef<bool>("isUseBeingCalled");
        private static readonly TryLaunchDelegate TryLaunchCall = MethodRef();

        internal static AccessTools.FieldRef<Turret, T> FieldRef<T>(string name)
        {
            try
            {
                if (AccessTools.Field(typeof(Turret), name) is FieldInfo field && field.FieldType == typeof(T))
                {
                    return AccessTools.FieldRefAccess<Turret, T>(name);
                }
            }
            catch (Exception e) { Warn($"Turret.{name}: {e.Message}"); return null; }
            Warn($"找不到 Turret.{name}（引擎可能改名），相关功能已降级");
            return null;
        }

        private static TryLaunchDelegate MethodRef()
        {
            try
            {
                var method = AccessTools.Method(typeof(Turret), "TryLaunch", new[] { typeof(float), typeof(Character), typeof(bool) });
                if (method != null) { return AccessTools.MethodDelegate<TryLaunchDelegate>(method); }
            }
            catch (Exception e) { Warn("Turret.TryLaunch: " + e.Message); return null; }
            Warn("找不到 Turret.TryLaunch，开火退回旧方式（击杀不记到玩家名下）");
            return null;
        }

        internal static void Warn(string message) => DebugConsole.AddWarning("[TSM手动机枪] " + message);

        public ManualTurret(Item item, ContentXElement element) : base(item, element)
        {
            IsActive = true;
            canBeSelected = true;
            characterUsable = true;
        }

        public override void OnItemLoaded()
        {
            base.OnItemLoaded();
            CacheComponents();
        }

        private bool CacheComponents()
        {
            turret ??= item.GetComponent<Turret>();
            ammoContainer ??= item.GetComponent<ItemContainer>();
            holdable ??= item.GetComponent<Holdable>();
            return turret != null;
        }

        /// <summary>只有安装在墙上/地上（不在任何背包里）时才能操作。</summary>
        private bool IsDeployed() => item.ParentInventory == null && (holdable == null || holdable.Attached);

        private bool IsSelectedBy(Character c) => c != null && (c.SelectedItem == item || c.SelectedSecondaryItem == item);

        private bool CanOperate(Character c) => c != null && !c.Removed && !c.IsDead && !c.IsIncapacitated && IsSelectedBy(c) && IsDeployed();

        public override bool Pick(Character picker) => false;

        public override bool Select(Character character)
        {
            if (character == null || character.Removed || !IsDeployed() || !CacheComponents()) { return false; }
            SetUser(character);
            return true;
        }

        private void SetUser(Character character)
        {
            currentUser = character;
            if (turret != null) { turret.User = character; turret.IsActive = true; }
        }

        private void ClearUser()
        {
            if (turret != null)
            {
                if (turret.User == currentUser) { turret.User = null; }
                turret.IsActive = false;
            }
            currentUser = null;
        }

        public override void Update(float deltaTime, Camera cam)
        {
            if (!CacheComponents()) { return; }
            if (autoReloadTimer > 0f) { autoReloadTimer -= deltaTime; }
            if (reloadRequestTimer > 0f) { reloadRequestTimer -= deltaTime; }

            if (currentUser != null && !CanOperate(currentUser)) { ClearUser(); }
            if (currentUser == null)
            {
                // 远端客户端不会收到 Select 调用，只能看到同步过来的 SelectedItem，所以低频扫描一下。
                userScanTimer -= deltaTime;
                if (userScanTimer > 0f) { return; }
                userScanTimer = UserScanInterval;
                foreach (Character c in Character.CharacterList)
                {
                    if (CanOperate(c)) { SetUser(c); break; }
                }
                if (currentUser == null) { return; }
            }

            turret.User = currentUser;
            if (ResetActiveUserTimerRef != null) { ResetActiveUserTimerRef(turret) = 1f; }
            AimAt(currentUser.CursorWorldPosition);
            turret.IsActive = true;

#if CLIENT
            UpdateClient(deltaTime, cam);
#endif
        }

        private void AimAt(Vector2 worldTarget)
        {
            if (TargetRotationRef == null) { return; }
            Vector2 barrelWorldPos = new Vector2(
                item.WorldRect.X + turret.TransformedBarrelPos.X,
                item.WorldRect.Y - turret.TransformedBarrelPos.Y);
            Vector2 offset = worldTarget - barrelWorldPos;
            offset.Y = -offset.Y;
            TargetRotationRef(turret) = MathUtils.WrapAngleTwoPi(MathUtils.VectorToAngle(offset));
        }

        private static bool IsAuthority => GameMain.NetworkMember == null || GameMain.NetworkMember.IsServer;

        public override bool Use(float deltaTime, Character character = null)
        {
            if (turret == null || character == null || character != currentUser || !IsDeployed()) { return false; }
            // 发射由服务端判定，结果通过原版 Turret 事件同步到客户端（原版 TryLaunch 在客户端也会直接返回）
            if (!IsAuthority) { return false; }

            if (NeedsReload())
            {
                if (autoReloadTimer <= 0f)
                {
                    autoReloadTimer = AutoReloadCooldown;
                    TryReload(character, ejectIfNoSpare: false);
                }
                return false;
            }

            turret.User = character;
            if (TryLaunchCall == null) { return turret.Use(deltaTime, null); }
            if (IsUseBeingCalledRef != null) { IsUseBeingCalledRef(turret) = true; }
            return TryLaunchCall(turret, deltaTime, character, false);
        }

        // 旧版在右键里换弹，右键按住时会每帧换一次弹；换弹只保留 R 键和空弹自动换弹。
        public override bool SecondaryUse(float deltaTime, Character character = null) => false;

        private Item CurrentAmmo => ammoContainer?.Inventory?.GetItemAt(AmmoSlot);

        private bool NeedsReload()
        {
            if (ammoContainer?.Inventory == null) { return false; }
            Item ammo = CurrentAmmo;
            return ammo == null || ammo.Condition <= 0f;
        }

        /// <summary>
        /// 换弹（只在服务端/单机调用）：从操作者身上找状态最好的可用弹药箱换上，换下的放回身上，放不下就掉在地上。
        /// 没有备用弹药时，ejectIfNoSpare=true 会把当前弹药箱卸下（R 键），自动换弹则什么都不做。
        /// </summary>
        private void TryReload(Character character, bool ejectIfNoSpare)
        {
            if (!IsAuthority || character?.Inventory == null || ammoContainer?.Inventory == null) { return; }
            Item current = CurrentAmmo;

            Item best = null;
            foreach (Item candidate in character.Inventory.AllItemsMod)
            {
                if (candidate == null || candidate.Removed || candidate == item || candidate == current) { continue; }
                if (candidate.HasTag("weapon".ToIdentifier()) || candidate.Condition <= 0f) { continue; }
                if (!ammoContainer.CanBeContained(candidate, AmmoSlot)) { continue; }
                if (best == null || candidate.ConditionPercentage > best.ConditionPercentage) { best = candidate; }
            }

            if (best == null && (!ejectIfNoSpare || current == null)) { return; }

            if (current != null)
            {
                // 先卸下旧弹药箱，槽位空出来后新弹药箱才放得进去
                if (!character.Inventory.TryPutItem(current, character, CharacterInventory.AnySlot))
                {
                    current.Drop(character);
                }
            }
            if (best != null)
            {
                ammoContainer.Inventory.TryPutItem(best, AmmoSlot, allowSwapping: false, allowCombine: false, user: character);
            }
        }

        // ---- 网络：客户端 → 服务端 的换弹请求 ----
        private const byte RequestReload = 1;

#if CLIENT
        public void ClientEventWrite(IWriteMessage msg, NetEntityEvent.IData extraData = null)
        {
            msg.WriteByte(RequestReload);
        }
#endif

#if SERVER
        public void ServerEventRead(IReadMessage msg, Client c)
        {
            byte request = msg.ReadByte();
            if (request != RequestReload) { return; }
            Character sender = c?.Character;
            // 只接受当前操作者、且仍能操作时的请求；按物品限频，防止刷包
            if (sender == null || sender != currentUser || !CanOperate(sender) || reloadRequestTimer > 0f) { return; }
            if (!item.CanClientAccess(c)) { return; }
            reloadRequestTimer = ReloadRequestCooldown;
            TryReload(sender, ejectIfNoSpare: true);
        }
#endif
    }
}
