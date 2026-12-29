using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using FarseerPhysics;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace WeaponMaster
{
    /// <summary>
    /// 武器大师的精确机制：
    /// 1. 霰弹枪 1–15 米距离伤害衰减（独头弹单独曲线）
    /// 2. 冲锋枪命中叠层穿甲，每层 0.2%，最多 12%
    /// 3. 步枪散布固定为 (最小 + 最大) / 2，且不再随开火增长
    /// 4. 狙击枪对每个目标的第一击 +15%
    ///
    /// 全部是服务端命中/散布计算，没有每帧 Update 循环。
    /// </summary>
    public sealed class WeaponMasterPlugin : global::TSM.Runtime.IRuntimeModule
    {
        private Harmony harmony;

        public void Initialize()
        {
            harmony = new Harmony("weaponmaster.v1");
        }

        public void PreInitPatching()
        {
        }

        public void OnLoadCompleted()
        {
            harmony.UnpatchSelf();

            int failed = 0;
            // 标签补装失败不应该阻止后面真正打补丁。
            try
            {
                WeaponTags.Install();
            }
            catch (Exception ex)
            {
                failed++;
                LuaCsLogger.LogError($"[WeaponMaster] weapon tag install failed: {ex}");
            }

            // 只打明确列出的四个补丁，不扫描程序集。
            // 逐个 try/catch：某个补丁失败不会中断其余补丁，最后汇总失败数。
            Type[] patchTypes =
            {
                typeof(AttackDamagePatch),
                typeof(RangedWeaponSpreadPatch),
                typeof(RangedWeaponCrosshairZoomPatch),
                typeof(RangedWeaponAmmoSaverPatch)
            };
            try
            {
                foreach (Type type in patchTypes)
                {
                    // UpdateHUDComponentSpecific 只在客户端程序集里有；服务端直接跳过这个补丁，避免报错刷日志。
                    if (type == typeof(RangedWeaponCrosshairZoomPatch)
                        && AccessTools.Method(typeof(RangedWeapon), "UpdateHUDComponentSpecific") == null)
                    {
                        continue;
                    }
                    try
                    {
                        harmony.PatchAll(type);
                    }
                    catch (Exception ex)
                    {
                        failed++;
                        LuaCsLogger.LogError($"[WeaponMaster] patch {type.Name} failed: {ex}");
                    }
                }
                if (failed == 0) LuaCsLogger.LogMessage("[WeaponMaster] plugin loaded");
                else LuaCsLogger.LogError($"[WeaponMaster] {failed} 个初始化步骤失败，详见上方日志。");
            }
            catch (Exception ex)
            {
                LuaCsLogger.LogError($"[WeaponMaster] patch pass failed: {ex}");
            }
        }

        public void Dispose()
        {
            harmony?.UnpatchSelf();
        }
    }

    internal static class Wm
    {
        public static readonly Identifier TalentId = "tsm_weaponmaster".ToIdentifier();
        public static readonly Identifier AmmoSaverTalentId = "tsm_ammosaver".ToIdentifier();
        public static readonly Identifier SniperSpeedId = "tsm_sniper_speed".ToIdentifier();

        // 狙击首击附带的 +20% 移速（短时加速 buff）。
        public static void GiveSniperSpeed(Character attacker)
        {
            if (attacker?.CharacterHealth == null)
            {
                return;
            }
            AfflictionPrefab prefab = null;
            foreach (AfflictionPrefab candidate in AfflictionPrefab.Prefabs)
            {
                if (candidate.Identifier == SniperSpeedId)
                {
                    prefab = candidate;
                    break;
                }
            }
            if (prefab == null)
            {
                return;
            }
            attacker.CharacterHealth.ApplyAffliction(null, new Affliction(prefab, 1f), true, true, true);
        }

        private static readonly Identifier[] SlugProjectileIds =
        {
            "tsm_12_apdt".ToIdentifier(),
            "tsm_sabot".ToIdentifier()
        };

        // Attack.Penetration 的 setter 不是 public，缓存成委托避免每次反射查找。
        public static readonly Action<Attack, float> SetPenetration = CreatePenetrationSetter();

        private static ConditionalWeakTable<Character, SmgState> SmgStates =
            new ConditionalWeakTable<Character, SmgState>();

        private static ConditionalWeakTable<Character, HashSet<Character>> SniperFirstTargets =
            new ConditionalWeakTable<Character, HashSet<Character>>();

        private static float lastRoundDuration = -1f;

        private sealed class SmgState
        {
            public Item Weapon;
            public int Hits;
        }

        private static Action<Attack, float> CreatePenetrationSetter()
        {
            PropertyInfo property = typeof(Attack).GetProperty(
                "Penetration",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            MethodInfo setter = property?.GetSetMethod(nonPublic: true);
            if (setter == null)
            {
                throw new MissingMethodException("Attack.Penetration setter not found");
            }
            return (Action<Attack, float>)Delegate.CreateDelegate(typeof(Action<Attack, float>), setter);
        }

        // 武器大师（日暮山作战部）要求角色等级 > 16；等级不到时天赋可以点，但不生效。
        public static bool HasLevel(Character character)
        {
            return character?.Info != null && character.Info.GetCurrentLevel() > 16;
        }

        // 九州作战部：5 级及以上即可生效。
        public static bool HasAmmoSaverLevel(Character character)
        {
            return character?.Info != null && character.Info.GetCurrentLevel() >= 5;
        }

        public static bool HasTalent(Character character)
        {
            return HasLevel(character) && character.HasTalent(TalentId);
        }

        public static bool HasAmmoSaver(Character character)
        {
            return HasAmmoSaverLevel(character) && character.HasTalent(AmmoSaverTalentId);
        }

        public static bool IsEnemy(Character attacker, Character target)
        {
            return attacker != null
                && target != null
                && target != attacker
                && !global::TSM.FriendlinessCompatibility.IsFriendly(attacker, target);
        }

        public static Item GetWeapon(Attack attack, Character attacker)
        {
            Item source = attack?.SourceItem;
            Item launcher = source?.GetComponent<Projectile>()?.Launcher;
            return launcher ?? attacker?.SelectedItem;
        }

        public static bool IsShotgunAmmo(Item item)
        {
            return item != null && item.HasTag("shotgunammo".ToIdentifier());
        }

        public static bool IsSlug(Item item)
        {
            if (item?.Prefab == null)
            {
                return false;
            }
            for (int i = 0; i < SlugProjectileIds.Length; i++)
            {
                if (item.Prefab.Identifier == SlugProjectileIds[i])
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsSniper(Item weapon, Item source)
        {
            return (weapon != null && weapon.HasTag("sniperrifle".ToIdentifier()))
                || (source != null && source.HasTag("sniperammo".ToIdentifier()));
        }

        public static bool IsSmg(Item weapon)
        {
            return weapon != null && weapon.HasTag("wm_smg".ToIdentifier());
        }

        public static bool IsRifle(Item weapon)
        {
            return weapon != null && weapon.HasTag("wm_rifle".ToIdentifier());
        }

        public static bool IsPistol(Item weapon)
        {
            return weapon != null && weapon.HasTag("pistolitem".ToIdentifier());
        }

        public static void AddSmgPenetration(Character attacker, Item weapon, Attack attack)
        {
            SmgState state = SmgStates.GetValue(attacker, _ => new SmgState());
            if (!ReferenceEquals(state.Weapon, weapon))
            {
                state.Weapon = weapon;
                state.Hits = 0;
            }

            int hits = Math.Min(60, state.Hits + 1);
            if (hits > 0)
            {
                SetPenetration(attack, attack.Penetration + hits * 0.002f);
            }
            if (state.Hits < 60)
            {
                state.Hits++;
            }
        }

        public static bool RegisterSniperFirstHit(Character attacker, Character target)
        {
            HashSet<Character> targets = SniperFirstTargets.GetValue(attacker, _ => new HashSet<Character>());
            return targets.Add(target);
        }

        public static void Reset(Character character)
        {
            if (character == null)
            {
                return;
            }
            SmgStates.Remove(character);
            SniperFirstTargets.Remove(character);
        }

        public static void TickRound()
        {
            if (GameMain.GameSession == null)
            {
                return;
            }
            float duration = GameMain.GameSession.RoundDuration;
            if (duration < lastRoundDuration)
            {
                SmgStates = new ConditionalWeakTable<Character, SmgState>();
                SniperFirstTargets = new ConditionalWeakTable<Character, HashSet<Character>>();
            }
            lastRoundDuration = duration;
        }
    }

    /// <summary>
    /// 统一武器分类标签：
    /// 先复用问君/原版已有的 tag（sniperrifle / pistolitem / stunner / smg_items / apc9_items / sharptool），
    /// 缺失的分类在载入时补成 wm_shotgun / wm_smg / wm_machinegun / wm_rifle / wm_melee。
    /// 只改 ItemPrefab 的内存标签，不写回任何 xml 文件。
    /// </summary>
    internal static class WeaponTags
    {
        private static readonly Identifier Sniper = "sniperrifle".ToIdentifier();
        private static readonly Identifier Pistol = "pistolitem".ToIdentifier();
        private static readonly Identifier Shotgun = "wm_shotgun".ToIdentifier();
        private static readonly Identifier Smg = "wm_smg".ToIdentifier();
        private static readonly Identifier MachineGun = "wm_machinegun".ToIdentifier();
        private static readonly Identifier Rifle = "wm_rifle".ToIdentifier();
        private static readonly Identifier Melee = "wm_melee".ToIdentifier();

        private static readonly Identifier Gun = "gun".ToIdentifier();
        private static readonly Identifier WeaponTag = "weapon".ToIdentifier();
        private static readonly Identifier TsmWeapon = "tsmweapon".ToIdentifier();
        private static readonly Identifier Stunner = "stunner".ToIdentifier();
        private static readonly Identifier SmgItems = "smg_items".ToIdentifier();
        private static readonly Identifier Apc9Items = "apc9_items".ToIdentifier();
        private static readonly Identifier SharpTool = "sharptool".ToIdentifier();
        private static readonly Identifier Explosive = "explosive".ToIdentifier();
        private static readonly Identifier BigGun = "biggun".ToIdentifier();
        private static readonly Identifier TsmBigGun = "tsm_biggun".ToIdentifier();

        private static readonly Identifier[] AmmoTags =
        {
            "magazine".ToIdentifier(),
            "ammo".ToIdentifier(),
            "ammobox".ToIdentifier(),
            "bullet".ToIdentifier(),
            "handheldammo".ToIdentifier(),
            "shotgunammo".ToIdentifier(),
            "sniperammo".ToIdentifier(),
            "pistolammoitem".ToIdentifier(),
            "tsmrifleammo".ToIdentifier(),
            "grenade".ToIdentifier(),
            "flare".ToIdentifier()
        };

        private static readonly HashSet<string> SniperIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tsm_fkj_svd",
            "tsm_fkj_vss"
        };

        private static readonly HashSet<string> SmgIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tsm_fkj_uzi",
            "tsm_fkj_tac9",
            "tsm_fkj_ppk20"
        };

        private static readonly HashSet<string> MachineGunIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tsm_mg42",
            "tsm_fkj_jts",
            "tsm_fkj_pkp",
            "tsm_fkj_rpk16",
            "tsm_fkj_rpd",
            "tsm_fkj_m2",
            "tsm_fkj_saw",
            "tsm_lm_m240b",
            "tsm_lm_m249",
            "tsm_lm_m60e6",
            "tsm_lm_mk46",
            "tsm_lm_mk48",
            "tsm_lm_xm250",
            "tsm_lm_minigun",
            "tsm_lm_97",
            "tsm_qjb_201",
            "tsm_qjy_201"
        };

        private static readonly HashSet<string> MeleeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tsm_moonlight_sword",
            "tsm_pmf_melee",
            "tsm_pqc_melee",
            "tsm_beowulf_melee",
            "tsm_stunbaton_melee",
            "tsm_steel_knife",
            "tsm_kaishan_knife",
            "tsm_thermal_knife"
        };

        private static readonly HashSet<string> MeleeExcludeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "collider_sword",
            "tsm_round_riotshields",
            "tsm_square_riotshields"
        };

        private static readonly HashSet<string> RifleExcludeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "tsm_fire_gun",
            "tsm_fire_gun_nujiang",
            "tsm_gravitythrower",
            "tsm_m32_launcher",
            "tsm_bazooka",
            "tsm_xylz"
        };

        private static bool Has(ItemPrefab prefab, Identifier tag)
        {
            return prefab.tags != null && prefab.tags.Contains(tag);
        }

        private static bool IsAmmo(ItemPrefab prefab)
        {
            for (int i = 0; i < AmmoTags.Length; i++)
            {
                if (Has(prefab, AmmoTags[i]))
                {
                    return true;
                }
            }
            return false;
        }

        public static void Install()
        {
            int changed = 0;
            foreach (ItemPrefab prefab in ItemPrefab.Prefabs)
            {
                if (prefab == null || prefab.tags == null)
                {
                    continue;
                }
                if (IsAmmo(prefab))
                {
                    continue;
                }
                bool hasMeleeComponent = prefab.ConfigElement != null
                    && prefab.ConfigElement.GetChildElement("MeleeWeapon") != null;
                if (!Has(prefab, Gun) && !Has(prefab, WeaponTag) && !Has(prefab, TsmWeapon) && !hasMeleeComponent)
                {
                    continue;
                }

                string id = prefab.Identifier.Value;
                string sub = prefab.Subcategory ?? string.Empty;
                var originalTags = prefab.tags;
                var tags = originalTags;

                bool sniper = tags.Contains(Sniper) || SniperIds.Contains(id);
                bool pistol = tags.Contains(Pistol) || sub.Equals("pistols", StringComparison.OrdinalIgnoreCase);
                bool shotgun = sub.Equals("shotgun", StringComparison.OrdinalIgnoreCase)
                    || (tags.Contains(Stunner) && tags.Contains(Gun))
                    || id.Equals("tsm_qbs", StringComparison.OrdinalIgnoreCase);
                bool smg = sub.Equals("SMG", StringComparison.OrdinalIgnoreCase)
                    || tags.Contains(SmgItems)
                    || tags.Contains(Apc9Items)
                    || id.IndexOf("smg", StringComparison.OrdinalIgnoreCase) >= 0
                    || SmgIds.Contains(id);
                bool machineGun = MachineGunIds.Contains(id);
                bool melee = !MeleeExcludeIds.Contains(id)
                    && (MeleeIds.Contains(id)
                        || sub.Equals("tsm_melee", StringComparison.OrdinalIgnoreCase)
                        || tags.Contains(SharpTool)
                        || (tags.Contains(TsmWeapon) && !tags.Contains(Gun))
                        || hasMeleeComponent);
                bool rifle = tags.Contains(Gun)
                    && !sniper && !pistol && !shotgun && !smg && !machineGun && !melee
                    && !tags.Contains(Explosive)
                    && !tags.Contains(BigGun)
                    && !tags.Contains(TsmBigGun)
                    && !RifleExcludeIds.Contains(id);

                if (sniper && !tags.Contains(Sniper))
                {
                    tags = tags.Add(Sniper);
                }
                if (pistol && !tags.Contains(Pistol))
                {
                    tags = tags.Add(Pistol);
                }
                if (shotgun && !tags.Contains(Shotgun))
                {
                    tags = tags.Add(Shotgun);
                }
                if (smg && !tags.Contains(Smg))
                {
                    tags = tags.Add(Smg);
                }
                if (machineGun && !tags.Contains(MachineGun))
                {
                    tags = tags.Add(MachineGun);
                }
                if (melee && !tags.Contains(Melee))
                {
                    tags = tags.Add(Melee);
                }
                if (rifle && !tags.Contains(Rifle))
                {
                    tags = tags.Add(Rifle);
                }

                if (!ReferenceEquals(tags, originalTags))
                {
                    prefab.tags = tags;
                    changed++;
                }
            }
            LuaCsLogger.LogMessage($"[WeaponMaster] weapon tags installed on {changed} prefabs");
        }
    }

    [HarmonyPatch(typeof(Attack), nameof(Attack.DoDamageToLimb))]
    internal static class AttackDamagePatch
    {
        // 其他模组（例如东方潜渊行动组的 MeleeImpact）也会在 DoDamageToLimb 前临时改同一个 Attack.DamageMultiplier，
        // 结算后各自写回"自己记下的原值"。Harmony 的前缀和后缀/终结器都按优先级从高到低执行（不会反向），
        // 所以要让改动像括号一样层层嵌套：本前缀最先执行（First）记下真正的原值，本终结器最后执行（Last）写回它。
        // 这样无论别的模组在中间怎么改、怎么恢复，结算后倍率都回到本次命中之前的值，不会漏进下一次命中。
        [HarmonyPriority(Priority.First)]
        private static void Prefix(
            Attack __instance,
            Character attacker,
            Limb targetLimb,
            out DamageState __state)
        {
            // Restore the shared Attack object after this hit. A shotgun fires several
            // pellets through the same Attack instance; without restoring, the distance
            // multiplier would compound pellet by pellet.
            __state = new DamageState
            {
                DamageMultiplier = __instance.DamageMultiplier,
                Penetration = __instance.Penetration,
            };

            // 伤害/穿甲只由服务端或单机结算，客户端不做二次修改。
            if (GameMain.NetworkMember?.IsClient == true)
            {
                return;
            }
            if (__instance == null || attacker == null || targetLimb == null)
            {
                return;
            }
            if (!Wm.HasTalent(attacker))
            {
                return;
            }
            Wm.TickRound();
            if (attacker.IsDead)
            {
                Wm.Reset(attacker);
                return;
            }

            Character target = targetLimb.character;
            if (!Wm.IsEnemy(attacker, target))
            {
                return;
            }

            Item source = __instance.SourceItem;
            Item weapon = Wm.GetWeapon(__instance, attacker);

            // 1) 霰弹枪距离伤害：1 米 1.4 倍 → 15 米 0.8 倍；独头弹 1.2 → 0.9。
            //    WorldPosition 距离是显示单位（厘米），100 单位 = 1 米（截杀者/深潜同款约定）。
            if (Wm.IsShotgunAmmo(source))
            {
                float distanceCm = Vector2.Distance(attacker.WorldPosition, targetLimb.WorldPosition);
                float t = MathHelper.Clamp((distanceCm - 100f) / 1400f, 0f, 1f);
                float multiplier = Wm.IsSlug(source)
                    ? MathHelper.Lerp(1.2f, 0.9f, t)
                    : MathHelper.Lerp(1.4f, 0.8f, t);
                __instance.DamageMultiplier *= multiplier;
            }

            // 2) 狙击枪：对每个目标的第一击 +15%，并获得 +20% 移速。
            if (Wm.IsSniper(weapon, source) && Wm.RegisterSniperFirstHit(attacker, target))
            {
                __instance.DamageMultiplier *= 1.15f;
                Wm.GiveSniperSpeed(attacker);
            }

            // 3) 冲锋枪：按已命中的敌方单位次数叠穿透，每层 0.2%，最多 12%。
            if (Wm.IsSmg(weapon))
            {
                Wm.AddSmgPenetration(attacker, weapon, __instance);
            }

            // 4) 步枪：伤害 +7%（XML 的 OnAttack 条件不稳定，直接在这里加）。
            if (Wm.IsRifle(weapon))
            {
                __instance.DamageMultiplier += 0.07f;
            }

            // 5) 手枪：对倒地的敌人直接处决——这一枪正常结算，随后在 Postfix 里直接击杀。
            if (Wm.IsPistol(weapon) && target != null && target.IsUnconscious)
            {
                __state.ExecuteTarget = target;
            }
        }

        // 倍率和穿甲的恢复放在终结器里（见类开头的说明），原版结算抛异常时也一定会恢复。
        [HarmonyPriority(Priority.Last)]
        private static Exception Finalizer(Attack __instance, DamageState __state, Exception __exception)
        {
            if (__instance != null)
            {
                __instance.DamageMultiplier = __state.DamageMultiplier;
                Wm.SetPenetration(__instance, __state.Penetration);
            }
            return __exception;
        }

        private static void Postfix(Attack __instance, DamageState __state)
        {
            // 手枪处决：命中结算完后直接击杀目标（只服务端/单机，客户端 prefix 已提前返回）。
            if (__state.ExecuteTarget != null
                && !__state.ExecuteTarget.IsDead
                && !__state.ExecuteTarget.Removed
                && __state.ExecuteTarget.IsUnconscious)
            {
                // CauseOfDeathType.Affliction 必须携带一个实际的 Affliction，否则 Kill 会抛异常。
                Affliction cause = null;
                if (__instance.Afflictions != null)
                {
                    foreach (Affliction affliction in __instance.Afflictions.Keys)
                    {
                        if (affliction != null)
                        {
                            cause = affliction;
                            break;
                        }
                    }
                }
                __state.ExecuteTarget.Kill(
                    cause != null ? CauseOfDeathType.Affliction : CauseOfDeathType.Unknown,
                    cause, false, true);
            }
        }

        // Harmony 只认 __state / __state1 / __state2 … 这种名字；__stateDamage 会被当成
        // “带索引的状态参数”解析失败（Parameter __stateDamage does not contain a valid index），
        // 所以两个值装进一个结构体传递。
        private struct DamageState
        {
            public float DamageMultiplier;
            public float Penetration;
            public Character ExecuteTarget;
        }
    }

    [HarmonyPatch(typeof(RangedWeapon), nameof(RangedWeapon.GetSpread))]
    internal static class RangedWeaponSpreadPatch
    {
        private static void Postfix(RangedWeapon __instance, Character user, ref float __result)
        {
            if (__instance == null || user == null)
            {
                return;
            }
            if (!Wm.HasTalent(user))
            {
                return;
            }
            if (!Wm.IsRifle(__instance.Item))
            {
                return;
            }

            // 固定基础散布：最大/最小散布的中间值，再增幅 15%；
            // 不再随开火或武器技能（DegreeOfSuccess）增减。
            float min = Math.Min(__instance.Spread, __instance.UnskilledSpread);
            float max = Math.Max(__instance.Spread, __instance.UnskilledSpread);
            float spread = (min + max) * 0.5f * 1.15f;

            // 配件 / aff 提供的加成或减益仍然生效：
            // 原版 GetSpread 是除以 (1 + RangedSpreadReduction)，这里保留。
            float spreadReduction = user.GetStatValue(StatTypes.RangedSpreadReduction, true);
            spread /= 1f + spreadReduction;

            // 双持散布惩罚保持原版逻辑。
            if (user.IsDualWieldingRangedWeapons())
            {
                spread += Math.Max(0f, RangedWeapon.ApplyDualWieldPenaltyReduction(
                    user, __instance.DualWieldAccuracyPenalty, 0f));
            }

            // GetSpread 返回弧度。
            __result = MathHelper.ToRadians(spread);
        }
    }

    /// <summary>
    /// 步枪“取消准星缩放”：开火时问君瞄具会把准星/镜框随散布放大（bloom），
    /// 这里在 HUD 更新的最后一步（finalizer 在所有 postfix 之后执行）把两个缩放字段
    /// 固定回自然大小（1 倍），瞄准不缩小、开火不放大。
    ///
    /// 注意：UpdateHUDComponentSpecific 只在客户端程序集里有，服务端编译时没有这个方法，
    /// 所以这里用字符串方法名而不是 nameof；服务端那侧 PatchAll 会失败并被逐个 try/catch 吞掉。
    /// </summary>
    [HarmonyPatch(typeof(RangedWeapon), "UpdateHUDComponentSpecific")]
    internal static class RangedWeaponCrosshairZoomPatch
    {
        private static readonly FieldInfo scaleField =
            AccessTools.Field(typeof(RangedWeapon), "currentCrossHairScale");
        private static readonly FieldInfo pointerScaleField =
            AccessTools.Field(typeof(RangedWeapon), "currentCrossHairPointerScale");

        private static Exception Finalizer(Exception __exception, RangedWeapon __instance, Character character)
        {
            if (__exception != null)
            {
                return __exception;
            }
            if (__instance?.Item == null || character == null)
            {
                return __exception;
            }
            if (!Wm.HasTalent(character))
            {
                return __exception;
            }
            if (!Wm.IsRifle(__instance.Item))
            {
                return __exception;
            }

            scaleField?.SetValue(__instance, 1f);
            pointerScaleField?.SetValue(__instance, 1f);
            return __exception;
        }
    }

    /// <summary>
    /// 弹药节约：每次成功射击后掷一次 20%，不消耗这一发。
    ///
    /// 不在 RemoveContained 上拦截，是因为拦截后子弹会留在武器容器里，
    /// 下一发会重复使用同一个子弹实体。这里让射击照常结算，再补回一发：
    /// - 直接装在武器里的弹药：Container 已被清空，重新生成一件同 prefab 的弹药放进武器。
    /// - 装在弹匣里的弹药：子弹仍留在弹匣里，弹匣的 Condition 才是剩余弹数；补 1 点 Condition。
    ///
    /// 只在服务端/单机结算，客户端靠物品同步看到补回的弹药，避免双份。
    /// </summary>
    [HarmonyPatch(typeof(RangedWeapon), nameof(RangedWeapon.Use))]
    internal static class RangedWeaponAmmoSaverPatch
    {
        private const float SaveChance = 0.2f;

        private static void Postfix(RangedWeapon __instance, Character character, bool __result)
        {
            if (!__result || __instance?.Item == null || character == null)
            {
                return;
            }

            if (!Wm.HasAmmoSaver(character))
            {
                return;
            }
            if (GameMain.NetworkMember?.IsClient == true)
            {
                return;
            }
            if (Rand.Range(0f, 1f, Rand.RandSync.Unsynced) >= SaveChance)
            {
                return;
            }

            Item ammo = __instance.LastProjectile?.Item;
            if (ammo?.Prefab == null)
            {
                return;
            }

            // 弹匣类武器：弹匣耐久就是剩余弹数。
            // 注意：直接装填的弹药在开火后可能把 Container 指回武器本身；
            // 这时不能去加武器耐久，应该走下面的“补一件弹药”。
            Item container = ammo.Container;
            if (container != null && container != __instance.Item)
            {
                if (container.Condition < container.MaxCondition)
                {
                    container.Condition = Math.Min(container.MaxCondition, container.Condition + 1f);
                }
                return;
            }

            // 弹匣武器的子弹被移除后 Container 会变成 null，
            // 但弹匣本身还留在武器的 ItemContainer 里，找它加 1 点耐久。
            Item magazine = FindMagazine(__instance.Item);
            if (magazine != null)
            {
                if (magazine.Condition < magazine.MaxCondition)
                {
                    magazine.Condition = Math.Min(magazine.MaxCondition, magazine.Condition + 1f);
                }
                return;
            }

            // 直接装填类武器：补一件同样的弹药。
            EntitySpawner spawner = Entity.Spawner;
            if (spawner == null)
            {
                return;
            }
            spawner.AddItemToSpawnQueue(
                ammo.Prefab,
                __instance.Item.OwnInventory,
                ammo.Condition,
                ammo.Quality);
        }

        private static Item FindMagazine(Item weapon)
        {
            Inventory inventory = weapon?.OwnInventory;
            if (inventory == null)
            {
                return null;
            }
            foreach (Item item in inventory.AllItems)
            {
                if (item?.Prefab == null)
                {
                    continue;
                }
                if (item.GetComponent<ItemContainer>() == null)
                {
                    continue;
                }
                if (item.Prefab.Identifier.Value.IndexOf("mag", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return item;
                }
            }
            return null;
        }
    }
}
