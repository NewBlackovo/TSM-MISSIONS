using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using HarmonyLib;

namespace TSM.WeaponAttachments
{
    // 与 ChargedSpellCard.cs 一样：原版组件 + XML 数据 + Harmony；不新增 ItemComponent。
    public sealed class WeaponAttachmentsPlugin : global::TSM.Runtime.IRuntimeModule
    {
        // Scope rollback to features that must operate together. A missing
        // posture or suit hook must not remove the entire attachment system.
        private readonly Dictionary<string, Harmony> groups = new();
        public void Initialize() { }
        public void PreInitPatching() { }

        // 每个功能域显式列出自己要挂的补丁类型（客户端专属补丁用 #if CLIENT 包住）。
        // 不扫描程序集：新增/删除补丁必须在这里登记，作用域归属一眼可见，也不会误挂其他模块的补丁。
        private static (string Scope, Type[] Types)[] PatchGroups()
        {
#if CLIENT
            Type[] attachment =
            {
                typeof(AttachmentConditionPatch), typeof(AttachmentRecoilPatch), typeof(WeaponUsePatch),
                typeof(WeaponSpreadPatch), typeof(PelletSpreadPatch), typeof(WeaponStatPatch),
                typeof(WeaponProjectilePatch), typeof(AttachmentInsertedPatch), typeof(AttachmentRemovedPatch),
                typeof(AttachmentResistancePatch), typeof(AttachmentWobblePatch), typeof(AttachmentMovementPatch),
                typeof(AttachmentFlagPatch), typeof(ArmWobbleLimbDamagePatch), typeof(AttachmentThermalPatch), typeof(AttachmentZoomPatch)
            };
            Type[] buttstroke =
            {
                typeof(ButtstrokeAIPatch), typeof(ButtstrokeInputPatch), typeof(ButtstrokeJabPatch),
                typeof(ButtstrokeRoundEndPatch), typeof(ButtstrokePoses.ButtstrokeHoldPatch)
            };
            Type[] sightCrosshair = { typeof(SightCrosshairRemovePatch), typeof(SightCrosshairHudPatch), typeof(SightCrosshairScalePatch) };
            Type[] medicalSight = { typeof(MedicalSightUpdatePatch), typeof(MedicalSightDrawPatch) };
            Type[] tsmKeybind = { typeof(TsmKeybindPauseMenuPatch), typeof(TsmKeybindUpdatePatch) };
            Type[] wheelZoom = { typeof(SightWheelZoomPatch) };
#else
            Type[] attachment =
            {
                typeof(AttachmentConditionPatch), typeof(AttachmentRecoilPatch), typeof(WeaponUsePatch),
                typeof(WeaponSpreadPatch), typeof(PelletSpreadPatch), typeof(WeaponStatPatch),
                typeof(WeaponProjectilePatch), typeof(AttachmentInsertedPatch), typeof(AttachmentRemovedPatch),
                typeof(AttachmentResistancePatch), typeof(AttachmentWobblePatch), typeof(AttachmentMovementPatch),
                typeof(AttachmentFlagPatch), typeof(ArmWobbleLimbDamagePatch)
            };
            Type[] buttstroke = { typeof(ButtstrokeAIPatch) };
#endif
            Type[] laser =
            {
                typeof(LaserTextPatch), typeof(LaserPresetPatch), typeof(LaserInterfaceLoadedPatch),
                typeof(LaserLightLoadedPatch), typeof(LaserLegacyLabelsPatch), typeof(LaserLegacySignalsPatch)
            };
            Type[] severResistance = { typeof(SeverResistancePatch) };
            return new[]
            {
                ("TSM.WeaponAttachments", attachment),
                ("Laser", laser),
                ("Buttstroke", buttstroke),
#if CLIENT
                ("SightWheelZoom", wheelZoom),
                ("SightCrosshair", sightCrosshair),
                ("MedicalSight", medicalSight),
                ("TsmKeybind", tsmKeybind),
#endif
                ("SeverResistance", severResistance),
                ("Tsm.rap", Tsm.rap.RapSuitPressure.PatchTypes),
                ("TSM.WreckAmmo", new[] { typeof(TSM.WreckAmmo.WreckAmmoPatch) })
            };
        }

        public void OnLoadCompleted()
        {
            Dispose();
            foreach (var entry in PatchGroups())
            {
                string scope = entry.Scope;
                var group = new Harmony(scope == "TSM.WeaponAttachments" ? "tsm.weaponattachments.v1" :
                    "tsm.weaponattachments." + scope);
                Type target = null;
                try
                {
                    group.UnpatchSelf();
                    foreach (Type type in entry.Types)
                    {
                        target = type;
                        group.PatchAll(type);
                    }
                    groups.Add(scope, group);
                    LuaCsLogger.LogMessage($"[TSM配件] {scope} 已加载。");
                }
                catch (Exception ex)
                {
                    group.UnpatchSelf();
                    LuaCsLogger.LogError($"[TSM配件] {scope} 已停用，失败类型 {target?.FullName}: {ex}");
                }
            }
        }
        public void Dispose()
        {
            foreach (var group in groups.Values) group.UnpatchSelf();
            groups.Clear();
            AttachmentData.Reset();
        }
    }

    internal sealed class AttachmentRule
    {
        public string Key;
        public bool SelectedEmpty;
        public int CanRun = -1;
        public bool? Crouching;
        public float MinCondition = -1;
        public Identifier[] Required = Array.Empty<Identifier>();
        public int RequiredSlot = -1;
        public readonly Dictionary<StatTypes, float> Stats = new();
        public readonly Dictionary<string, float> Resistances = new(StringComparer.OrdinalIgnoreCase);
        public bool Stabilize;
        // 仅免疫 GetAimWobble 里手臂伤残累加的晃动；不影响其它晃源，也不动 CalculateMovementPenalty。
        public bool ArmWobbleImmune;
        // 霰弹收束倍率：0=不处理；0.35=把射出的随机散布样本缩小到 35%。
        // 只作用于本配件激活的武器，不影响其他武器。
        public float PelletSpread;
        public float ThermalRange;
        public float ZoomFactor;
        public float ZoomCap;
        // 滚轮变倍（可选）：相对 Camera.globalZoomScale 默认倍率的上下限，未配时禁用。
        public float WheelZoomMin = 1f;
        public float WheelZoomMax;
        public string CrosshairTexture;
        public string CrosshairRect;
        public string CrosshairPointerRect;
        // 矩形内像素锚点（"x,y"），null 时按矩形中心对齐；换算 origin = 锚点 / 矩形宽高
        public string CrosshairAnchor;
        public string CrosshairPointerAnchor;
        // 两层贴图的统一缩放系数（1=原尺寸），XML 用 crosshairscale/crosshairpointerscale 覆盖；
        // CrosshairScale=分划层，CrosshairPointerScale=镜框层（<=0 时回落到分划层的值）
        public float CrosshairScale = 1f;
        public float CrosshairPointerScale = -1f;

        public bool Matches(Item source, Item weapon, Character user)
        {
            if (SelectedEmpty && user.SelectedItem != null)
            {
                return false;
            }
            if (CanRun >= 0 && user.CanRun != (CanRun == 1))
            {
                return false;
            }
            if (Crouching.HasValue && (user.AnimController is HumanoidAnimController { Crouching: true }) != Crouching.Value)
            {
                return false;
            }
            if (MinCondition >= 0 && source.ConditionPercentage <= MinCondition)
            {
                return false;
            }
            if (Required.Length == 0)
            {
                return true;
            }
            // 旧 RequiredItem 是当前物品的直接容器，不递归读弹匣内部或其他背包。
            foreach (ItemContainer container in source.GetComponents<ItemContainer>())
            {
                if (RequiredSlot >= 0)
                {
                    if (RequiredSlot < container.Inventory.Capacity && MatchItem(container.Inventory.GetItemAt(RequiredSlot)))
                    {
                        return true;
                    }
                }
                else
                {
                    foreach (Item child in container.Inventory.AllItems)
                    {
                        if (MatchItem(child))
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }
        private bool MatchItem(Item item)
        {
            if (item == null || item.Removed)
            {
                return false;
            }
            foreach (Identifier id in Required)
            {
                if (item.Prefab.Identifier == id || item.HasTag(id))
                {
                    return true;
                }
            }
            return false;
        }
    }

    internal sealed class AttachmentState
    {
        public bool Dirty = true;
        public readonly List<(Item Source, AttachmentRule[] Rules)> Sources = new();
        public readonly Dictionary<string, AttachmentRule> Active = new(StringComparer.Ordinal);
        public readonly Dictionary<StatTypes, float> Stats = new();
        public readonly Dictionary<string, float> Resistances = new(StringComparer.OrdinalIgnoreCase);
        public double EvaluatedAt = double.MinValue;
        public double FlagAppliedAt = double.MinValue;
        public Character User;
        public bool CanRun, Crouching, SelectedEmpty, Stabilize, ArmWobbleImmune;
        public float ThermalRange, ZoomFactor, ZoomCap;
        // 滚轮变倍：WheelZoomLevel 是玩家用滚轮调出的倍率（相对 Camera.globalZoomScale 的默认值），
        // 换瞄具时重置到下限；其余字段每次 Evaluate 按当前生效的 Rule 重新计算。
        public float WheelZoomMin, WheelZoomMax, WheelZoomLevel = 1f;
        public string WheelZoomKey;
        // 1=不修改；小于 1 表示弹丸/散布随机量按此倍率收束。
        public float PelletSpread = 1f;
        public AttachmentRule CrosshairRule;

        public float Stat(StatTypes type) => Stats.TryGetValue(type, out float value) ? value : 0f;
        public void Evaluate(RangedWeapon weapon, Character user)
        {
            bool canRun = user.CanRun;
            bool crouching = user.AnimController is HumanoidAnimController { Crouching: true };
            bool selectedEmpty = user.SelectedItem == null;
            if (!Dirty && EvaluatedAt == Timing.TotalTime && User == user && CanRun == canRun && Crouching == crouching && SelectedEmpty == selectedEmpty)
            {
                return;
            }
            if (Dirty)
            {
                Sources.Clear();
                AddSource(weapon.Item);
                foreach (ItemContainer container in weapon.Item.GetComponents<ItemContainer>())
                {
                    foreach (Item child in container.Inventory.AllItems)
                    {
                        // 只纳入原版容器会激活的配件/弹匣；插槽/标签仍由 TSM XML 决定。
                        if (child.Removed || !AttachmentData.IsActiveAttachment(container, child))
                        {
                            continue;
                        }
                        AddSource(child);
                    }
                }
                Dirty = false;
            }
            User = user;
            CanRun = canRun;
            Crouching = crouching;
            SelectedEmpty = selectedEmpty;
            EvaluatedAt = Timing.TotalTime;
            Active.Clear();
            Stats.Clear();
            Resistances.Clear();
            Stabilize = false;
            ArmWobbleImmune = false;
            string previousWheelZoomKey = WheelZoomKey;
            ThermalRange = ZoomFactor = ZoomCap = 0;
            WheelZoomMin = WheelZoomMax = 0;
            WheelZoomKey = null;
            PelletSpread = 1f;
            CrosshairRule = null;
            foreach (var entry in Sources)
            {
                if (entry.Source.Removed)
                {
                    continue;
                }
                foreach (AttachmentRule rule in entry.Rules)
                {
                    if (!rule.Matches(entry.Source, weapon.Item, user) || Active.ContainsKey(rule.Key))
                    {
                        continue;
                    }
                    // 原 aff 有 maxstrength，同一个效果来源不应按配件数量无限叠加。
                    Active.Add(rule.Key, rule);
                    foreach (var stat in rule.Stats)
                    {
                        Stats[stat.Key] = Stat(stat.Key) + stat.Value;
                    }
                    foreach (var resistance in rule.Resistances)
                    {
                        Resistances.TryGetValue(resistance.Key, out float old);
                        Resistances[resistance.Key] = old + resistance.Value;
                    }
                    Stabilize |= rule.Stabilize;
                    ArmWobbleImmune |= rule.ArmWobbleImmune;
                    if (rule.PelletSpread > 0)
                    {
                        // 多个收束装置按乘法叠加；保底 5%、上限 100%，避免叠成一条直线或反而扩大。
                        PelletSpread = Math.Max(0.05f, Math.Min(1f, PelletSpread * rule.PelletSpread));
                    }
                    ThermalRange = Math.Max(ThermalRange, rule.ThermalRange);
                    if (rule.ZoomCap > ZoomCap)
                    {
                        ZoomCap = rule.ZoomCap;
                        ZoomFactor = rule.ZoomFactor;
                    }
                    if (rule.WheelZoomMin > 0f && rule.WheelZoomMax > rule.WheelZoomMin && float.IsFinite(rule.WheelZoomMax))
                    {
                        WheelZoomMin = rule.WheelZoomMin;
                        WheelZoomMax = rule.WheelZoomMax;
                        WheelZoomKey = rule.Key;
                    }
                    // 第一个带准星数据的生效规则决定准星（单层瞄具只有 crosshairpointer 也要算）。
                    if (CrosshairRule == null && (rule.CrosshairRect != null || rule.CrosshairPointerRect != null))
                    {
                        CrosshairRule = rule;
                    }
                }
            }
            if (WheelZoomKey != null)
            {
                if (previousWheelZoomKey != WheelZoomKey)
                {
                    WheelZoomLevel = WheelZoomMin;
                }
                WheelZoomLevel = Math.Max(WheelZoomMin, Math.Min(WheelZoomMax, WheelZoomLevel));
            }
            else
            {
                WheelZoomLevel = 1f;
            }
        }
        private void AddSource(Item source)
        {
            AttachmentRule[] rules = AttachmentData.Rules(source.Prefab);
            if (rules.Length > 0)
            {
                Sources.Add((source, rules));
            }
        }
    }

    internal static class AttachmentData
    {
        private static ConditionalWeakTable<RangedWeapon, AttachmentState> states = new();
        private static readonly Dictionary<ItemPrefab, AttachmentRule[]> rules = new();
        [ThreadStatic] internal static RangedWeapon CurrentWeapon;
        [ThreadStatic] internal static Character CurrentUser;
        public static void Reset()
        {
            states = new();
            rules.Clear();
            CurrentWeapon = null;
            CurrentUser = null;
            heldCache = new();
            flagPrefabs = null;
#if CLIENT
            MedicalSightHud.Reset();
            SightCrosshair.Reset();
#endif
        }
        public static void Invalidate(Item item)
        {
            var weapon = item?.GetComponent<RangedWeapon>();
            if (weapon != null && states.TryGetValue(weapon, out var state))
            {
                state.Dirty = true;
            }
#if CLIENT
            MedicalSightHud.ContentsChanged(item);
#endif
        }
        public static AttachmentState Get(RangedWeapon weapon, Character user)
        {
            if (weapon?.Item == null || weapon.Item.Removed || user == null || user.Removed)
            {
                return null;
            }
            var state = states.GetValue(weapon, _ => new AttachmentState());
            state.Evaluate(weapon, user);
            return state;
        }
        // ItemContainer.FindContainableItem 在原版里是 private。直接调用依赖 LuaCs 以
        // InternalsAwareAssembly 方式编译；换了编译方式/LuaCs 版本时会在运行期抛
        // MethodAccessException（配件系统一插拔就崩）。改为反射取方法、生成委托缓存：
        // 反射访问私有成员不受这个访问检查限制。只在插拔时调用，热路径不受影响。
        private static Func<ItemContainer, Item, RelatedItem> findContainableItem;
        private static bool findContainableItemResolved;
        internal static bool IsActiveAttachment(ItemContainer container, Item child)
        {
            if (!findContainableItemResolved)
            {
                findContainableItemResolved = true;
                try
                {
                    var method = typeof(ItemContainer).GetMethod("FindContainableItem",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic,
                        null, new[] { typeof(Item) }, null);
                    if (method != null && method.ReturnType == typeof(RelatedItem))
                    {
                        findContainableItem = (Func<ItemContainer, Item, RelatedItem>)Delegate.CreateDelegate(typeof(Func<ItemContainer, Item, RelatedItem>), method);
                    }
                }
                catch (Exception e)
                {
                    DebugConsole.AddWarning("[TSM配件] 无法获取 ItemContainer.FindContainableItem，改用近似判断：" + e.Message);
                }
            }
            if (findContainableItem != null)
            {
                return findContainableItem(container, child)?.SetActive == true;
            }
            // 兜底：原版方法不存在时，任一可激活的可容纳规则匹配即算激活（不区分槽位）。
            return (container.ContainableItems?.Exists(ci => ci.SetActive && ci.MatchesItem(child)) ?? false) ||
                   (container.AllSubContainableItems?.Exists(ci => ci.SetActive && ci.MatchesItem(child)) ?? false);
        }
        public static AttachmentRule[] Rules(ItemPrefab prefab)
        {
            if (rules.TryGetValue(prefab, out var cached))
            {
                return cached;
            }
            var parsed = new List<AttachmentRule>();
            foreach (var component in prefab.ConfigElement.Elements())
            {
                if (!component.Name.LocalName.Equals("Holdable", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                foreach (var element in component.Elements())
                {
                    if (!element.Name.LocalName.Equals("TSMWeaponAttachment", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    foreach (var child in element.Elements())
                    {
                        if (child is not ContentXElement node || node.Name.LocalName != "Rule")
                        {
                            continue;
                        }
                        var rule = new AttachmentRule
                        {
                            Key = node.GetAttributeString("key", ""),
                            SelectedEmpty = node.GetAttributeBool("selectedempty", false),
                            CanRun = node.GetAttributeInt("canrun", -1),
                            Crouching = bool.TryParse(node.GetAttributeString("crouching", ""), out bool crouching) ? crouching : null,
                            MinCondition = node.GetAttributeFloat("mincondition", -1),
                            // 条件标识只在解析 prefab 时转换，重复查询直接比较 Identifier。
                            Required = Array.ConvertAll(node.GetAttributeString("required", "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), id => id.ToIdentifier()),
                            RequiredSlot = node.GetAttributeInt("requiredslot", -1),
                            Stabilize = node.GetAttributeBool("stabilize", false),
                            ArmWobbleImmune = node.GetAttributeBool("armwobbleimmune", false),
                            PelletSpread = node.GetAttributeFloat("pelletspread", 0),
                            ThermalRange = node.GetAttributeFloat("thermalrange", 0),
                            ZoomFactor = node.GetAttributeFloat("zoomfactor", 0),
                            ZoomCap = node.GetAttributeFloat("zoomcap", 0),
                            WheelZoomMin = node.GetAttributeFloat("wheelzoommin", 1),
                            WheelZoomMax = node.GetAttributeFloat("wheelzoommax", 0),
                            CrosshairTexture = node.GetAttributeString("crosshairtexture", null),
                            CrosshairRect = node.GetAttributeString("crosshair", null),
                            CrosshairPointerRect = node.GetAttributeString("crosshairpointer", null),
                            CrosshairAnchor = node.GetAttributeString("crosshairanchor", null),
                            CrosshairPointerAnchor = node.GetAttributeString("crosshairpointeranchor", null),
                            CrosshairScale = node.GetAttributeFloat("crosshairscale", 1),
                            CrosshairPointerScale = node.GetAttributeFloat("crosshairpointerscale", -1)
                        };
                        foreach (var valueElement in node.Elements())
                        {
                            if (valueElement is not ContentXElement value)
                            {
                                continue;
                            }
                            if (value.Name.LocalName == "Stat")
                            {
                                if (!Enum.TryParse(value.GetAttributeString("type", ""), true, out StatTypes type))
                                {
                                    throw new InvalidOperationException("[TSM配件] 未知 StatTypes: " + value.GetAttributeString("type", ""));
                                }
                                rule.Stats[type] = value.GetAttributeFloat("value", 0);
                            }
                            else if (value.Name.LocalName == "Resistance")
                            {
                                rule.Resistances[value.GetAttributeString("type", "")] = value.GetAttributeFloat("value", 0);
                            }
                        }
                        if (rule.Key.Length == 0)
                        {
                            throw new InvalidOperationException("[TSM配件] Rule 缺少 key");
                        }
                        // 旧收束器数据兼容：旧 XML 的 tsm_shotgun_choke 还带 +10% 伤害 / -20% 射速，
                        // tsm_shotgun_choke1 还带 30% 基础散布；新设计只保留 pelletspread。
                        // 以后若要恢复某个 Stat，请换一个 Rule key，或删掉这段兼容。
                        if (rule.Key == "tsm_shotgun_choke")
                        {
                            rule.Stats.Remove(StatTypes.AttackMultiplier);
                            rule.Stats.Remove(StatTypes.RangedAttackSpeed);
                        }
                        else if (rule.Key == "tsm_shotgun_choke1")
                        {
                            rule.Stats.Remove(StatTypes.RangedSpreadReduction);
                        }
                        // 兼容尚未改 XML 的旧数据：收束器没写 pelletspread 时也先按 0.35 生效。
                        if (rule.PelletSpread <= 0 && rule.Key == "tsm_shotgun_choke")
                        {
                            rule.PelletSpread = 0.35f;
                        }
                        parsed.Add(rule);
                    }
                }
            }
            return rules[prefab] = parsed.ToArray(); // 负缓存也保存，普通物品只解析一次。
        }
        // 双手武器查找结果按"角色 + 当前时间步"缓存：GetStatValue / GetResistance 每帧对每个角色会被调用很多次
        // （服务端要模拟所有角色），以前每次都要查两次手部槽位和组件。
        private sealed class HeldCache
        {
            public double Time = double.MinValue;
            public Item RightItem, LeftItem;
            public RangedWeapon Right, Left;
        }
        private static ConditionalWeakTable<Character, HeldCache> heldCache = new();

        public static void Held(Character user, out AttachmentState right, out AttachmentState left)
        {
            right = left = null;
            if (user == null || user.Removed || user.Inventory == null)
            {
                return;
            }
            var cache = heldCache.GetValue(user, _ => new HeldCache());
            if (cache.Time != Timing.TotalTime)
            {
                cache.Time = Timing.TotalTime;
                var first = user.Inventory.GetItemInLimbSlot(InvSlotType.RightHand);
                var second = user.Inventory.GetItemInLimbSlot(InvSlotType.LeftHand);
                if (first != cache.RightItem || second != cache.LeftItem)
                {
                    cache.RightItem = first;
                    cache.LeftItem = second;
                    cache.Right = first?.GetComponent<RangedWeapon>();
                    cache.Left = second == first ? null : second?.GetComponent<RangedWeapon>();
                }
            }
            if (cache.Right == null && cache.Left == null)
            {
                return;
            }
            right = Get(cache.Right, user);
            left = Get(cache.Left, user);
        }
        public static float HeldStat(Character user, StatTypes type)
        {
            Held(user, out var right, out var left);
            float result = right?.Stat(type) ?? 0;
            if (left != null)
            {
                foreach (var entry in left.Active)
                {
                    if (right != null && right.Active.ContainsKey(entry.Key))
                    {
                        continue;
                    }
                    if (entry.Value.Stats.TryGetValue(type, out float value))
                    {
                        result += value;
                    }
                }
            }
            return result;
        }
        public static float HeldResistance(Character user, string id)
        {
            Held(user, out var right, out var left);
            float result = 0;
            if (right != null)
            {
                right.Resistances.TryGetValue(id, out result);
            }
            if (left != null)
            {
                foreach (var entry in left.Active)
                {
                    if (right != null && right.Active.ContainsKey(entry.Key))
                    {
                        continue;
                    }
                    if (entry.Value.Resistances.TryGetValue(id, out float value))
                    {
                        result += value;
                    }
                }
            }
            return result;
        }
        public static bool Stabilizes(Character user)
        {
            Held(user, out var right, out var left);
            return right?.Stabilize == true || left?.Stabilize == true;
        }

        // 迁移后仍被武器 XML 以 <Conditional tsm_xxx_buff="gt 0"> 引用的旧 affliction 开关。
        // 属性已由本系统直接计算，这些 affliction 只保留为纯标记（见 Afflictions_accessories.xml）。
        private static readonly string[] FlagAfflictionIds =
        {
            "tsm_mounts_grip_buff", "tsm_mounts_grip_buff1",
            "tsm_grip_rk1_buff", "tsm_reload_grip_buff",
        };
        private const double FlagRefreshInterval = 0.4;
        private static AfflictionPrefab[] flagPrefabs;

        public static void RefreshFlagAfflictions(Character user)
        {
            if (user?.CharacterHealth == null || user.Removed)
            {
                return;
            }
            Held(user, out var right, out var left);
            RefreshOne(right, user);
            RefreshOne(left, user);
        }
        private static void RefreshOne(AttachmentState state, Character user)
        {
            if (state == null)
            {
                return;
            }
            if (Timing.TotalTime - state.FlagAppliedAt < FlagRefreshInterval)
            {
                return;
            }
            state.FlagAppliedAt = Timing.TotalTime;
            // 以前每 0.4 秒对每个角色线性扫描一遍全部 AfflictionPrefab；改为内容加载后只查一次
            flagPrefabs ??= Array.ConvertAll(FlagAfflictionIds, id => AfflictionPrefab.Prefabs.Find(p => p.Identifier.Value == id));
            for (int i = 0; i < FlagAfflictionIds.Length; i++)
            {
                string id = FlagAfflictionIds[i];
                AfflictionPrefab prefab = flagPrefabs[i];
                if (prefab == null)
                {
                    continue;
                }
                Affliction existing = user.CharacterHealth.GetAffliction(id);
                if (state.Active.ContainsKey(id))
                {
                    if (existing == null)
                    {
                        user.CharacterHealth.ApplyAffliction(null, prefab.Instantiate(1f));
                    }
                    else if (existing.Strength < 1f)
                    {
                        existing.Strength = 1f;
                    }
                }
                // 未激活时交由 strengthchange=-1 自然衰减，不主动移除。
            }
        }
    }

    // Use/GetSpread 中的角色 stat 查询只看到正在处理的武器，双持不会相互借用瞄具加成。
    internal struct WeaponScope
    {
        public RangedWeapon PreviousWeapon;
        public Character PreviousUser;
        public static WeaponScope Enter(RangedWeapon weapon, Character user)
        {
            var scope = new WeaponScope { PreviousWeapon = AttachmentData.CurrentWeapon, PreviousUser = AttachmentData.CurrentUser };
            AttachmentData.CurrentWeapon = weapon;
            AttachmentData.CurrentUser = user;
            return scope;
        }
        public void Restore()
        {
            AttachmentData.CurrentWeapon = PreviousWeapon;
            AttachmentData.CurrentUser = PreviousUser;
        }
    }
    [HarmonyPatch(typeof(RangedWeapon), "Use")]
    internal static class WeaponUsePatch
    {
        static void Prefix(RangedWeapon __instance, Character character, out WeaponScope __state)
        {
            __state = WeaponScope.Enter(__instance, character);
        }
        static Exception Finalizer(Exception __exception, WeaponScope __state)
        {
            __state.Restore();
            return __exception;
        }
        static void Postfix(RangedWeapon __instance, Character character, bool __result)
        {
            if (!__result || __instance.Item.AiTarget == null)
            {
                return;
            }
            float bonus = AttachmentData.Get(__instance, character)?.Stat(StatTypes.SoundRangeMultiplier) ?? 0;
            __instance.Item.AiTarget.SoundRange *= Math.Max(0, 1 + bonus);
        }
    }
    [HarmonyPatch(typeof(RangedWeapon), "GetSpread")]
    internal static class WeaponSpreadPatch
    {
        static void Prefix(RangedWeapon __instance, Character user, out WeaponScope __state)
        {
            __state = WeaponScope.Enter(__instance, user);
        }
        static Exception Finalizer(Exception __exception, WeaponScope __state)
        {
            __state.Restore();
            return __exception;
        }
    }
    // 收束器：GetSpreadFromPool 同时供给武器基础散布和每颗弹丸的随机锥角。
    // 在 RangedWeapon.Use 的 WeaponScope 内乘上倍率，霰弹弹丸才会真正向中心收拢；
    // 不直接改 Projectile.Spread，避免影响未开火或已经发射的弹体。
    [HarmonyPatch(typeof(Projectile), nameof(Projectile.GetSpreadFromPool))]
    internal static class PelletSpreadPatch
    {
        static void Postfix(ref float __result)
        {
            float factor = AttachmentData.Get(AttachmentData.CurrentWeapon, AttachmentData.CurrentUser)?.PelletSpread ?? 1f;
            if (factor < 0.999f)
            {
                __result *= factor;
            }
        }
    }
    [HarmonyPatch(typeof(Character), "GetStatValue")]
    internal static class WeaponStatPatch
    {
        static void Postfix(Character __instance, StatTypes statType, ref float __result)
        {
            float bonus;
            switch (statType)
            {
                case StatTypes.RangedSpreadReduction:
                case StatTypes.RangedAttackSpeed:
                case StatTypes.WeaponsSkillBonus:
                    if (AttachmentData.CurrentUser != __instance)
                    {
                        return;
                    }
                    bonus = AttachmentData.Get(AttachmentData.CurrentWeapon, __instance)?.Stat(statType) ?? 0;
                    break;
                case StatTypes.MovementSpeed:
                case StatTypes.FlowResistance:
                case StatTypes.SkillGainSpeed:
                    bonus = AttachmentData.HeldStat(__instance, statType);
                    break;
                default:
                    return;
            }
            __result += bonus;
            if (bonus != 0 && (statType == StatTypes.RangedSpreadReduction || statType == StatTypes.RangedAttackSpeed))
            {
                __result = Math.Max(-0.95f, __result);
            }
        }
    }
    // Shoot 在命中扫描前处理伤害；伤害快照随弹体走，飞行期间卸配件/换枪也不会改旧弹。
    [HarmonyPatch(typeof(Projectile), "Shoot")]
    internal static class WeaponProjectilePatch
    {
        static void Prefix(Projectile __instance, Character user, ref float damageMultiplier)
        {
            var weapon = __instance.Launcher?.GetComponent<RangedWeapon>();
            var state = AttachmentData.Get(weapon, user);
            if (state == null)
            {
                return;
            }
            float bonus = state.Stat(StatTypes.AttackMultiplier);
            if (bonus == 0)
            {
                return;
            }
            // 原 AttackMultiplier 在命中时与天赋相加；这里折算倍率，不重复乘一次天赋。
            float original = Math.Max(0.05f, 1 + user.GetStatValue(StatTypes.AttackMultiplier));
            damageMultiplier *= Math.Max(0, original + bonus) / original;
        }
    }
    [HarmonyPatch(typeof(ItemContainer), "OnItemContained")]
    internal static class AttachmentInsertedPatch
    {
        static void Postfix(ItemContainer __instance)
        {
            AttachmentData.Invalidate(__instance.Item);
        }
    }
    [HarmonyPatch(typeof(ItemContainer), "OnItemRemoved")]
    internal static class AttachmentRemovedPatch
    {
        static void Postfix(ItemContainer __instance)
        {
            AttachmentData.Invalidate(__instance.Item);
        }
    }
    [HarmonyPatch(typeof(CharacterHealth), "GetResistance")]
    internal static class AttachmentResistancePatch
    {
        static void Postfix(CharacterHealth __instance, AfflictionPrefab afflictionPrefab, ref float __result)
        {
            if (afflictionPrefab == null)
            {
                return;
            }
            float bonus = AttachmentData.HeldResistance(__instance.Character, afflictionPrefab.Identifier.Value);
            if (bonus == 0)
            {
                return;
            }
            __result = Math.Min(1, __result + bonus * __instance.Character.GetAbilityResistance(afflictionPrefab));
        }
    }
    /// <summary>
    /// 原 Lua\Autorun\accessoriesbuff.lua：外骨骼背包 / 镇痛 buff（强度 ≥ 1）时，去掉瞄准晃动和腿伤移速惩罚。
    /// 这两个方法每个角色每帧要调用好几次，Lua 补丁的封送开销很大，所以搬到 C#，并按"角色 + 当前帧"缓存结果。
    /// </summary>
    internal static class PenaltyImmunity
    {
        private static readonly Identifier ExoBag = "tsm_buff_dsdj_exo_bag".ToIdentifier();
        private static readonly Identifier Analgesic = "tsm_analgesic_buff".ToIdentifier();
        private sealed class Box
        {
            public double Time = -1; public bool Value;
        }
        private static readonly ConditionalWeakTable<Character, Box> cache = new();

        public static bool Has(Character c)
        {
            CharacterHealth health = c?.CharacterHealth;
            if (health == null)
            {
                return false;
            }
            Box box = cache.GetValue(c, _ => new Box());
            if (box.Time != Timing.TotalTime)
            {
                box.Time = Timing.TotalTime;
                box.Value = (health.GetAffliction(ExoBag)?.Strength ?? 0f) >= 1f
                         || (health.GetAffliction(Analgesic)?.Strength ?? 0f) >= 1f;
            }
            return box.Value;
        }
    }
    // 托腮板：只去掉 GetAimWobble 里两只手的伤残项，保留原版噪声和其它来源的晃动。
    // 该作用域内原版恰好会调用两次 CharacterHealth.GetLimbDamage(hand, DamageType)。
    internal static class ArmWobbleImmunityScope
    {
        [ThreadStatic] internal static CharacterHealth Health;
    }
    [HarmonyPatch(typeof(CharacterHealth), nameof(CharacterHealth.GetLimbDamage))]
    internal static class ArmWobbleLimbDamagePatch
    {
        static bool Prefix(CharacterHealth __instance, Limb limb, Identifier afflictionType, ref float __result)
        {
            if (ArmWobbleImmunityScope.Health != __instance || afflictionType != AfflictionPrefab.DamageType)
            {
                return true;
            }
            __result = 0f;
            return false;
        }
    }
    [HarmonyPatch(typeof(AnimController), "GetAimWobble")]
    internal static class AttachmentWobblePatch
    {
        static bool Prefix(AnimController __instance, Item heldItem, ref float __result)
        {
            if (PenaltyImmunity.Has(__instance.Character))
            {
                __result = 0;
                return false;
            }
            AttachmentState state = AttachmentData.Get(heldItem?.GetComponent<RangedWeapon>(), __instance.Character);
            if (state?.Stabilize == true)
            {
                __result = 0;
                return false;
            }
            if (state?.ArmWobbleImmune == true)
            {
                ArmWobbleImmunityScope.Health = __instance.Character.CharacterHealth;
            }
            return true;
        }
        static Exception Finalizer(Exception __exception)
        {
            ArmWobbleImmunityScope.Health = null;
            return __exception;
        }
    }
    [HarmonyPatch(typeof(Character), "CalculateMovementPenalty")]
    internal static class AttachmentMovementPatch
    {
        static bool Prefix(Character __instance, ref float __result)
        {
            if (!PenaltyImmunity.Has(__instance) && !AttachmentData.Stabilizes(__instance))
            {
                return true;
            }
            __result = 0;
            return false;
        }
    }
    // 补挂旧 affliction 开关：武器 XML 仍靠 <Conditional tsm_mounts_grip_buff="gt 0"> 抵消后坐力/换弹加速。
    [HarmonyPatch(typeof(Character), "Update", new[] { typeof(float), typeof(Camera) })]
    internal static class AttachmentFlagPatch
    {
        static void Postfix(Character __instance)
        {
            if (__instance.Removed || __instance.IsDead)
            {
                return;
            }
            if (GameMain.NetworkMember?.IsClient == true)
            {
                return;
            }
            AttachmentData.RefreshFlagAfflictions(__instance);
        }
    }
}
