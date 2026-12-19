using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using Barotrauma.Networking;
using HarmonyLib;
using Microsoft.Xna.Framework;
#if CLIENT
using Microsoft.Xna.Framework.Input;
#endif

namespace TSM.WeaponAttachments
{
    /// <summary>
    /// 枪托击打：手里拿着枪时按快捷键（默认 F，可用控制台命令 tsmbash 改键），用枪托打面前最近的敌人。
    /// 命中：眩晕 0.15 秒 + 推力 20（与子弹 XML 里写 targetforce="20" 等效），不造成伤害。
    ///
    /// 连击限制：从第一下算起 ComboWindow 秒内，砸满 3~5 下（每轮随机）就进入 LongCooldown 秒长冷却；
    ///          窗口到时还没砸满则计数清零。每下之间仍有 Cooldown 秒的短间隔。
    /// AI：服务端/单机里，手持枪械、正在战斗（AIObjectiveCombat）且敌人贴脸的 NPC 会自己用枪托砸人，同样受连击/冷却限制。
    ///
    /// 联机：只有服务端（或单机）判定命中和施加效果，结果通过原版的受击/状态同步下发；
    ///       客户端只发"我按了键"的请求，服务端用自己同步到的准星位置找目标，并按角色限制冷却，客户端无法作弊加快。
    ///       出手动作和受击音效是纯视觉效果，由服务端广播给附近玩家各自播放。
    /// </summary>
    internal static class Buttstroke
    {
        // ---- 可调参数 ----
        public const float StunSeconds = 0.5f;   // 眩晕秒数（原版 stun affliction 的强度就是秒数）
        public const float TargetForce = 40f;     // 推力
        public const float Range = 200f;          // 攻击距离（像素，100 ≈ 1 米），从攻击者躯干算起（约一臂 + 一个身位）
        public const float HalfAngle = 70f;       // 攻击扇形的半角（度），以准星方向为中心
        public const float CloseRange = 70f;      // 贴身距离：这个范围内不看准星角度，只要求目标在身前
        public const float Cooldown = 0.8f;       // 每两下之间的短间隔（秒）
        public const float ComboWindow = 5f;      // 连击计数窗口（秒），从这一轮第一下开始算
        public const int MinCombo = 3;            // 每轮最少几下进入长冷却
        public const int MaxCombo = 5;            // 每轮最多几下进入长冷却（每轮在 MinCombo~MaxCombo 之间随机）
        public const float LongCooldown = 15f;    // 长冷却（秒）

        // ---- AI 参数 ----
        private const float AIThinkInterval = 0.25f;  // AI 多久判断一次
        private const float AIReactionMin = 0.15f;    // 敌人进入范围后的反应延迟（秒），随机区间
        private const float AIReactionMax = 0.45f;

        // v2：特效消息多带一个"长冷却秒数"，旧版客户端与新版服务端不兼容，所以换了消息名
        public const string RequestMessage = "tsm.buttstroke.req.v2";
        public const string EffectMessage = "tsm.buttstroke.fx.v2";
        private const float EffectBroadcastRange = 4000f;

        private sealed class Box
        {
            public double NextUse;     // 这个时间之前不能出手（短间隔或长冷却）
            public double WindowEnd;   // 本轮连击窗口结束时间
            public int Used;           // 本轮已出手次数
            public int Limit;          // 本轮上限（3~5 随机）
        }
        private static readonly ConditionalWeakTable<Character, Box> cooldowns = new();
        private static Attack attack;

        private static Attack GetAttack()
        {
            if (attack != null)
            {
                return attack;
            }
            var element = new XElement("Attack",
                new XAttribute("targetforce", TargetForce),
                new XAttribute("itemdamage", 0),
                new XAttribute("structuredamage", 0),
                new XElement("Affliction", new XAttribute("identifier", "stun"), new XAttribute("strength", StunSeconds)));
            attack = new Attack(new ContentXElement(ContentPackageManager.VanillaCorePackage, element), "TSM buttstroke");
            return attack;
        }

        public static void Reset()
        {
            attack = null;
        }

        public static Item HeldGun(Character character)
        {
            if (character == null)
            {
                return null;
            }
            foreach (Item item in character.HeldItems)
            {
                if (item != null && !item.Removed && item.GetComponent<RangedWeapon>() != null)
                {
                    return item;
                }
            }
            return null;
        }

        public static bool CanBash(Character c) =>
            c != null && !c.Removed && !c.IsDead && !c.IsIncapacitated && !c.IsRagdolled && !c.IsHandcuffed &&
            !c.LockHands && !c.IsClimbing && c.Stun <= 0f && c.SelectedItem == null && HeldGun(c) != null;

        /// <summary>
        /// 判定起点：攻击者躯干。以前从持枪的手算，贴脸的敌人身体在伸出去的手"后面"，
        /// 会被角度判定排除，导致越近越打不到。
        /// </summary>
        private static Limb OriginLimb(Character c) =>
            c.AnimController?.GetLimb(LimbType.Torso) ?? c.AnimController?.MainLimb;

        private static Vector2 Origin(Character c) => OriginLimb(c)?.WorldPosition ?? c.WorldPosition;

        public static Vector2 AimDirection(Character c)
        {
            Vector2 dir = c.CursorWorldPosition - Origin(c);
            if (dir.LengthSquared() < 100f)
            {
                dir = new Vector2(c.AnimController?.Dir ?? 1f, 0f);
            }
            return Vector2.Normalize(dir);
        }

        private static bool IsReady(Character c) =>
            !cooldowns.TryGetValue(c, out Box box) || Timing.TotalTime >= box.NextUse;

        /// <summary>消耗一次出手。longCooldown 返回本次是否触发了长冷却（秒，0 表示没有）。</summary>
        private static bool TryConsumeCooldown(Character c, out float longCooldown)
        {
            longCooldown = 0f;
            Box box = cooldowns.GetValue(c, _ => new Box());
            double now = Timing.TotalTime;
            if (now < box.NextUse)
            {
                return false;
            }
            if (box.Used == 0 || now > box.WindowEnd)
            {
                // 新一轮连击
                box.Used = 0;
                box.WindowEnd = now + ComboWindow;
                box.Limit = System.Random.Shared.Next(MinCombo, MaxCombo + 1);
            }
            box.Used++;
            if (box.Used >= box.Limit)
            {
                box.Used = 0;
                box.NextUse = now + LongCooldown;
                longCooldown = LongCooldown;
            }
            else
            {
                box.NextUse = now + Cooldown;
            }
            return true;
        }

        /// <summary>
        /// 找视线没被墙挡住、离躯干最近的敌方肢体：
        /// CloseRange 内只要在身前（不在背后）就算；更远到 Range 为止，需在准星方向的扇形内。
        /// </summary>
        private static Limb FindTarget(Character attacker, Vector2 origin, Vector2 dir)
        {
            Limb best = null;
            float bestDist = float.MaxValue;
            float minDot = MathF.Cos(MathHelper.ToRadians(HalfAngle));
            const float closeMinDot = -0.25f; // 贴身时允许到身侧，但不打背后的人
            Limb originLimb = OriginLimb(attacker);
            foreach (Character target in Character.CharacterList)
            {
                if (target == attacker || target.Removed || target.IsDead || target.AnimController == null)
                {
                    continue;
                }
                if (global::TSM.FriendlinessCompatibility.IsFriendly(attacker, target))
                {
                    continue;
                }
                if (target.Submarine != attacker.Submarine)
                {
                    continue;
                }
                if (Vector2.DistanceSquared(target.WorldPosition, origin) > (Range + 300f) * (Range + 300f))
                {
                    continue;
                }
                foreach (Limb limb in target.AnimController.Limbs)
                {
                    if (limb == null || limb.Removed || limb.IsSevered || limb.IgnoreCollisions)
                    {
                        continue;
                    }
                    Vector2 to = limb.WorldPosition - origin;
                    float dist = to.Length();
                    if (dist > Range || dist >= bestDist)
                    {
                        continue;
                    }
                    if (dist > 20f && Vector2.Dot(to / dist, dir) < (dist <= CloseRange ? closeMinDot : minDot))
                    {
                        continue;
                    }
                    if (originLimb != null && Submarine.CheckVisibility(originLimb.SimPosition, limb.SimPosition, ignoreSensors: true) != null)
                    {
                        continue;
                    }
                    best = limb;
                    bestDist = dist;
                }
            }
            return best;
        }

        /// <summary>只在服务端/单机调用：判定并施加效果，然后广播动作和音效。</summary>
        /// <param name="aimDir">AI 传入朝向敌人的方向；玩家为 null，用准星方向。</param>
        public static void Perform(Character attacker, Vector2? aimDir = null)
        {
            if (GameMain.NetworkMember?.IsClient == true)
            {
                return;
            }
            if (!CanBash(attacker) || !TryConsumeCooldown(attacker, out float longCooldown))
            {
                return;
            }
            Vector2 origin = Origin(attacker);
            Vector2 dir = aimDir ?? AimDirection(attacker);
            Limb limb = FindTarget(attacker, origin, dir);
            if (limb != null)
            {
                limb.character.ApplyAttack(attacker, limb.WorldPosition, GetAttack(), 1f, dir, playSound: false, targetLimb: limb);
            }
            BroadcastEffect(attacker, limb, longCooldown);
        }

        // ================= AI：服务端/单机 =================
        private sealed class AIBox
        {
            public double NextThink; public double ReadyAt;
        }
        private static readonly ConditionalWeakTable<Character, AIBox> aiStates = new();

        /// <summary>每帧对每个角色调用（Character.Update 后缀）；只处理启用中的人类 AI。</summary>
        public static void UpdateAI(Character c)
        {
            if (GameMain.NetworkMember?.IsClient == true)
            {
                return;
            }
            if (c == null || c.Removed || c.IsDead || c.IsPlayer)
            {
                return;
            }
            if (c.AIController is not HumanAIController ai || !ai.Enabled)
            {
                return;
            }

            AIBox st = aiStates.GetValue(c, _ => new AIBox());
            double now = Timing.TotalTime;
            if (now < st.NextThink)
            {
                return;
            }
            st.NextThink = now + AIThinkInterval;

            if (!CanBash(c) || !IsReady(c))
            {
                st.ReadyAt = 0;
                return;
            }
            // 只在战斗目标里出手，避免对路人/友方 NPC 乱砸
            Character enemy = ai.ObjectiveManager?.GetActiveObjectives<AIObjectiveCombat>().FirstOrDefault()?.Enemy;
            if (enemy == null || enemy.Removed || enemy.IsDead || enemy.IsIncapacitated || enemy.Submarine != c.Submarine)
            {
                st.ReadyAt = 0;
                return;
            }

            Vector2 origin = Origin(c);
            Vector2 to = enemy.WorldPosition - origin;
            if (to.LengthSquared() > (Range + 100f) * (Range + 100f))
            {
                st.ReadyAt = 0;
                return;
            }
            Vector2 dir = to.LengthSquared() < 1f ? new Vector2(c.AnimController?.Dir ?? 1f, 0f) : Vector2.Normalize(to);
            if (FindTarget(c, origin, dir) == null)
            {
                st.ReadyAt = 0;
                return;
            }

            // 敌人进入范围后稍等一下再出手，不至于像开了挂一样
            if (st.ReadyAt <= 0)
            {
                st.ReadyAt = now + AIReactionMin + System.Random.Shared.NextDouble() * (AIReactionMax - AIReactionMin);
                return;
            }
            if (now < st.ReadyAt)
            {
                return;
            }
            st.ReadyAt = 0;
            Perform(c, dir);
        }

        private static void BroadcastEffect(Character attacker, Limb hit, float longCooldown)
        {
#if SERVER
            var net = LuaCsSetup.Instance.NetworkingService;
            if (net == null || GameMain.Server == null) { return; }
            foreach (Client client in GameMain.Server.ConnectedClients)
            {
                if (client?.Connection == null) { continue; }
                if (client.Character != null && Vector2.DistanceSquared(client.Character.WorldPosition, attacker.WorldPosition) > EffectBroadcastRange * EffectBroadcastRange) { continue; }
                IWriteMessage msg = net.Start(EffectMessage);
                msg.WriteUInt16(attacker.ID);
                msg.WriteBoolean(hit != null);
                if (hit != null)
                {
                    msg.WriteSingle(hit.WorldPosition.X);
                    msg.WriteSingle(hit.WorldPosition.Y);
                }
                // 只告诉出手者本人有没有进长冷却，别人收到的都是 0
                msg.WriteSingle(client.Character == attacker ? longCooldown : 0f);
                // 进长冷却的那条消息要可靠送达，否则客户端不知道要等 15 秒
                net.SendToClient(msg, client.Connection, longCooldown > 0f && client.Character == attacker ? DeliveryMethod.Reliable : DeliveryMethod.Unreliable);
            }
#else
            // 单机：直接在本地播放
            PlayEffect(attacker, hit != null, hit?.WorldPosition ?? Vector2.Zero, isLocalPrediction: false);
            if (attacker == Character.Controlled)
            {
                ApplyLocalLongCooldown(longCooldown);
            }
#endif
        }

#if CLIENT
        // ================= 客户端：按键、出手动作、音效 =================
        private const string KeyId = "buttstroke";
        private static double localNextUse;

        // 按键统一由 Barotrauma.TSM.TsmKeybinds 管理（Esc 菜单 → TSM 按键设置）；这两个接口保留给控制台命令 tsmbash
        public static string KeyName => global::Barotrauma.TSM.TsmKeybinds.GetKeyText(KeyId);
        public static bool TrySetKey(string name, bool save) => global::Barotrauma.TSM.TsmKeybinds.TrySet(KeyId, name, save);

        /// <summary>本地玩家每帧调用（Character.ControlLocalPlayer 后缀）。</summary>
        public static void UpdateInput(Character controlled)
        {
            if (controlled == null || controlled != Character.Controlled) { return; }
            if (GUI.InputBlockingMenuOpen || CharacterHealth.OpenHealthWindow != null) { return; }
            if (!global::Barotrauma.TSM.TsmKeybinds.IsHit(KeyId)) { return; }
            if (!CanBash(controlled)) { return; }
            if (Timing.TotalTime < localNextUse)
            {
                if (Timing.TotalTime < localLongCooldownEnd) { ShowCooldownMessage(localLongCooldownEnd - Timing.TotalTime); }
                return;
            }
            localNextUse = Timing.TotalTime + Cooldown;

            if (GameMain.NetworkMember == null)
            {
                Perform(controlled); // 单机：本地判定，Perform 里会播放动作和音效
                return;
            }
            // 联机：本地先播出手动作（不等网络往返），命中与否由服务端判定后广播
            StartJab(controlled);
            var net = LuaCsSetup.Instance.NetworkingService;
            net?.SendToServer(net.Start(RequestMessage), DeliveryMethod.Reliable);
        }

        public static void ReceiveEffect(IReadMessage msg)
        {
            if (msg.LengthBits - msg.BitPosition < 49) return;
            ushort id = msg.ReadUInt16();
            bool hit = msg.ReadBoolean();
            if (hit && msg.LengthBits - msg.BitPosition < 96) return;
            Vector2 pos = hit ? new Vector2(msg.ReadSingle(), msg.ReadSingle()) : Vector2.Zero;
            float longCooldown = msg.ReadSingle();
            if (Entity.FindEntityByID(id) is not Character attacker || attacker.Removed) { return; }
            // 本地玩家的出手动作在按键时已经播过了
            PlayEffect(attacker, hit, pos, isLocalPrediction: attacker == Character.Controlled);
            if (attacker == Character.Controlled) { ApplyLocalLongCooldown(longCooldown); }
        }

        // ---- 长冷却提示（只影响本机按键预判，真正的限制在服务端） ----
        private static double localLongCooldownEnd;
        private static double nextCooldownMessage;

        private static void ApplyLocalLongCooldown(float seconds)
        {
            if (seconds <= 0f) { return; }
            localLongCooldownEnd = Timing.TotalTime + seconds;
            localNextUse = Math.Max(localNextUse, localLongCooldownEnd);
            nextCooldownMessage = 0;
            ShowCooldownMessage(seconds);
        }

        private static void ShowCooldownMessage(double remaining)
        {
            if (Timing.TotalTime < nextCooldownMessage) { return; }
            nextCooldownMessage = Timing.TotalTime + 1.0;
            GUI.AddMessage($"枪托连击已达上限，冷却中：{Math.Ceiling(remaining):0} 秒", Color.Orange, 1.5f, false, null);
        }

        private static void PlayEffect(Character attacker, bool hit, Vector2 hitPos, bool isLocalPrediction)
        {
            if (!isLocalPrediction) { StartJab(attacker); }
            if (hit) { SoundPlayer.PlayDamageSound("LimbBlunt", 25f, hitPos); }
        }

        // ---- 出手动作（只改本机画面，不影响判定）----
        // 不翻转枪身：后撤半拍、枪口微抬 → 整枪向前顶出（枪托随之前顶）→ 短暂停顿 → 收回。
        // 每个关键帧 = (时间秒, 向前偏移, 向上偏移, 枪身旋转角度)，偏移单位像素，角度单位度（正数 = 枪口抬起，引擎会按朝向自动镜像）。
        // 角度保持在几十度以内：超过 90 度枪就会转到人物背后。
        // 想更用力就加大"向前偏移"；想更收敛就把角度和偏移一起调小。
        private static readonly (float Time, float Forward, float Up, float Angle)[] JabKeys =
        {
          (0.00f,   0f, 0f,  0f),  // 原始持枪姿势
             (0.06f,  -6f, 4f, 12f),  // 蓄力：略后撤，枪口微抬
             (0.12f,  26f, 2f, 28f),  // 顶出：整枪向前，枪口上扬让枪托下沿前顶
             (0.17f,  22f, 2f, 26f),  // 停顿一下，打击感
             (0.30f,   0f, 0f,  0f),  // 收回
        };
        private static float JabDuration => JabKeys[^1].Time;

        private sealed class Jab
        {
            public Holdable Holdable;
            public Vector2 AimPos, HoldPos;
            public float AimAngle, HoldAngle;
            public float Time;
        }
        private static readonly List<Jab> jabs = new();

        private static void StartJab(Character attacker)
        {
            Holdable holdable = HeldGun(attacker)?.GetComponent<Holdable>();
            if (holdable == null || jabs.Any(j => j.Holdable == holdable)) { return; }
            jabs.Add(new Jab
            {
                Holdable = holdable,
                AimPos = holdable.AimPos, HoldPos = holdable.HoldPos,
                AimAngle = holdable.AimAngle, HoldAngle = holdable.HoldAngle
            });
        }

        private static (Vector2 offset, float angle) SamplePose(float time)
        {
            for (int k = 1; k < JabKeys.Length; k++)
            {
                var a = JabKeys[k - 1];
                var b = JabKeys[k];
                if (time > b.Time) { continue; }
                float t = b.Time > a.Time ? (time - a.Time) / (b.Time - a.Time) : 1f;
                t = t * t * (3f - 2f * t); // smoothstep，起止更柔和
                return (new Vector2(MathHelper.Lerp(a.Forward, b.Forward, t), MathHelper.Lerp(a.Up, b.Up, t)),
                        MathHelper.Lerp(a.Angle, b.Angle, t));
            }
            return (Vector2.Zero, 0f);
        }

        private static void ApplyPose(Jab jab, Vector2 offset, float angle)
        {
            jab.Holdable.AimPos = jab.AimPos + offset;
            jab.Holdable.HoldPos = jab.HoldPos + offset;
            jab.Holdable.AimAngle = jab.AimAngle + angle;
            jab.Holdable.HoldAngle = jab.HoldAngle + angle;
        }

        public static void UpdateJabs(float deltaTime)
        {
            for (int i = jabs.Count - 1; i >= 0; i--)
            {
                Jab jab = jabs[i];
                if (jab.Holdable?.Item == null || jab.Holdable.Item.Removed) { jabs.RemoveAt(i); continue; }
                jab.Time += deltaTime;
                bool done = jab.Time >= JabDuration;
                var (offset, angle) = done ? (Vector2.Zero, 0f) : SamplePose(jab.Time);
                ApplyPose(jab, offset, angle);
                if (done) { jabs.RemoveAt(i); }
            }
        }

        public static void RestoreAllJabs()
        {
            foreach (Jab jab in jabs)
            {
                if (jab.Holdable?.Item == null || jab.Holdable.Item.Removed) { continue; }
                ApplyPose(jab, Vector2.Zero, 0f);
            }
            jabs.Clear();
        }
#endif
    }

#if CLIENT
    [HarmonyPatch(typeof(Character), "ControlLocalPlayer")]
    internal static class ButtstrokeInputPatch
    {
        static void Postfix(Character __instance) => Buttstroke.UpdateInput(__instance);
    }

    [HarmonyPatch(typeof(GameScreen), nameof(GameScreen.Update), new[] { typeof(double) })]
    internal static class ButtstrokeJabPatch
    {
        static void Postfix(double deltaTime) => Buttstroke.UpdateJabs((float)deltaTime);
    }

    /// <summary>
    /// 巡回结束时立刻还原进行中的枪托动作。持枪位置/角度会写进存档，
    /// 如果正好在砸的那一下结束巡回，枪会以歪着的姿势被保存到下一巡回。
    /// 用前缀，保证在游戏保存角色背包之前执行。
    /// </summary>
    [HarmonyPatch(typeof(GameSession), nameof(GameSession.EndRound))]
    internal static class ButtstrokeRoundEndPatch
    {
        static void Prefix() => Buttstroke.RestoreAllJabs();
    }
#endif

    /// <summary>AI 枪托：服务端/单机每帧检查人类 AI（UpdateAI 内部自带节流和联机客户端判断）。</summary>
    [HarmonyPatch(typeof(Character), "Update", new[] { typeof(float), typeof(Camera) })]
    internal static class ButtstrokeAIPatch
    {
        static void Postfix(Character __instance) => Buttstroke.UpdateAI(__instance);
    }

    /// <summary>注册网络消息和改键命令。Harmony 补丁由 WeaponAttachmentsPlugin 按命名空间统一挂载。</summary>
    public sealed class ButtstrokePlugin : global::TSM.Runtime.IRuntimeModule
    {
#if CLIENT
        private DebugConsole.Command command;
#endif

        public void Initialize()
        {
        }
        public void PreInitPatching()
        {
        }

        private bool listening;
        public void OnLoadCompleted()
        {
            Buttstroke.Reset();
            var net = LuaCsSetup.Instance.NetworkingService;
            listening = true;
#if SERVER
            net?.Receive(Buttstroke.RequestMessage, (msg, client) =>
            {
                if (!listening) return;
                Character c = client?.Character;
                if (c != null && !c.Removed) { Buttstroke.Perform(c); }
            });
#else
            net?.Receive(Buttstroke.EffectMessage, msg => { if (listening) Buttstroke.ReceiveEffect(msg); });
            global::Barotrauma.TSM.TsmKeybinds.Load();
            if (!DebugConsole.Commands.Any(c => c.Names.Contains("tsmbash".ToIdentifier())))
            {
                command = new DebugConsole.Command("tsmbash",
                    "枪托击打按键：tsmbash 查看当前键；tsmbash F / tsmbash MouseButton4 改键；tsmbash off 关闭。只改本机，自动保存。",
                    OnCommand, null, false);
                command.OnClientExecute = OnCommand;
                command.RelayToServer = false;
                DebugConsole.Commands.Add(command);
            }
            DebugConsole.NewMessage($"[TSM枪托] 已加载，当前按键：{Buttstroke.KeyName}（Esc 菜单 → TSM 按键设置，或控制台输入 tsmbash 可改键）", Color.LightGreen);
#endif
        }

#if CLIENT
        private static void OnCommand(string[] args)
        {
            if (args.Length == 0)
            {
                DebugConsole.NewMessage($"[TSM枪托] 当前按键：{Buttstroke.KeyName}。用法：tsmbash F / tsmbash MouseButton4 / tsmbash off", Color.LightGreen);
                return;
            }
            if (Buttstroke.TrySetKey(args[0], save: true))
            {
                DebugConsole.NewMessage($"[TSM枪托] 按键已改为：{Buttstroke.KeyName}", Color.LightGreen);
            }
            else
            {
                DebugConsole.NewMessage($"[TSM枪托] 无法识别的按键：{args[0]}（键盘键写 F、V、LeftAlt 这样的名字，鼠标侧键写 MouseButton4 / MouseButton5）", Color.Orange);
            }
        }
#endif

        public void Dispose()
        {
            listening = false;
#if CLIENT
            TsmKeybindMenu.Dispose();
            Buttstroke.RestoreAllJabs();
            if (command != null) { DebugConsole.Commands.Remove(command); command = null; }
#endif
            Buttstroke.Reset();
        }
    }
}
