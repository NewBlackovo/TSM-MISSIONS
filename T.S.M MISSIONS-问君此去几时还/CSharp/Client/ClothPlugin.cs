using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using Barotrauma;
using Barotrauma.LuaCs;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
namespace TSM.Cloth
{
    public sealed class ClothPlugin : global::TSM.Runtime.IRuntimeModule
    {
        private sealed class Actor
        {
            internal readonly Character Character;
            internal readonly List<ClothPart> Parts = new();
            internal readonly ClothScene Scene;
            internal double LastDraw;
            internal Submarine Submarine;
            internal Actor(Character c)
            {
                Character = c;
                Scene = new ClothScene(c);
                Submarine = c.Submarine;
            }
        }

        private static ClothPlugin instance;
        private static bool skipWarned;
        private readonly Dictionary<Character, Actor> actors = new();
        private readonly List<Character> expired = new();
        private readonly Dictionary<string, bool> artChecks = new(StringComparer.OrdinalIgnoreCase);
        private readonly Stopwatch watch = new();
        private Harmony harmony;
        private DebugConsole.Command command;
        private static bool ClientContext => GameMain.NetworkMember?.IsServer != true;
        private ClothSettings settings;
        private string directory;
        private object session, level;
        private double clock, lastMs, peakMs, totalMs, nextWarning;
        private long ticks;
        private DateTime configMtime = DateTime.MinValue;
        private int configTick;
        private int queries, contacts;
        public Func<IPluginManagementService> PluginService
        {
            get; set;
        }

        public void Initialize()
        {
            try
            {
                var service = PluginService?.Invoke();
                if (service == null || !service.TryGetPackageForPlugin<global::TSM.Runtime.TsmPlugin>(out var package))
                    throw new InvalidOperationException("Cannot locate cloth content package.");
                directory = package.Dir;
                // 若还有别的模组也提供同一套衣料系统（Config/Cloth.xml），两套 transpiler 会争用
                // Limb.DrawWearable。此时本模组主动让位：不注册任何 patch，交由对方统一模拟。
                // 对方 Cloth 的 loadOtherMods 会读取本模组 Config/ClothRegions.xml，所以斗篷仍会被渲染。
                if (OtherClothModPresent(directory))
                {
                    DebugConsole.NewMessage("[衣料] 检测到其它模组也使用衣料物理，本模组衣料让位（斗篷由对方按共享材质渲染）。", Color.Yellow);
                    Dispose();
                    return;
                }
                settings = LoadSettings();
                instance = this;
                harmony = new Harmony("tsm.cloth.rigid.v2");
                MethodInfo draw = AccessTools.DeclaredMethod(typeof(Limb), "DrawWearable");
                if (draw == null)
                    throw new MissingMethodException("Limb.DrawWearable");
                harmony.Patch(draw, transpiler: new HarmonyMethod(typeof(ClothPlugin), nameof(DrawTranspiler)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(GameScreen), "Update", new[] { typeof(double) }),
                    postfix: new HarmonyMethod(typeof(ClothPlugin), nameof(AfterUpdate)));
                harmony.Patch(AccessTools.DeclaredMethod(typeof(Character), "Remove"),
                    postfix: new HarmonyMethod(typeof(ClothPlugin), nameof(Removed)));
                if (!DebugConsole.Commands.Any(c => c.Names.Contains("thcloth".ToIdentifier())))
                {
                    command = new DebugConsole.Command("thcloth",
                        "衣料/头发物理：thcloth on | off | rest | mask | bodies | status | poke | reload；只改本机画面。",
                        Command, null, false);
                    command.OnClientExecute = Command;
                    command.RelayToServer = false;
                    DebugConsole.Commands.Add(command);
                }
                DebugConsole.NewMessage("[刚体衣料v2.4] 防压扁衣料与后发分区已加载；thcloth mask 检查区域，thcloth off 关闭。", Color.LightGreen);
            }
            catch (Exception e)
            {
                throw new InvalidOperationException("衣料初始化失败，保留原版衣装。", e);
            }
        }

        private static bool OtherClothModPresent(string ownDir)
        {
            string own = System.IO.Path.GetFullPath(ownDir);
            foreach (ContentPackage cp in ContentPackageManager.EnabledPackages.All)
            {
                if (cp == null || string.IsNullOrEmpty(cp.Dir))
                    continue;
                if (string.Equals(System.IO.Path.GetFullPath(cp.Dir), own, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (System.IO.File.Exists(System.IO.Path.Combine(cp.Dir, "Config", "Cloth.xml")))
                    return true;
            }
            return false;
        }

        internal static MethodInfo SpriteTarget() => AccessTools.DeclaredMethod(typeof(Sprite), "Draw",
            new[] { typeof(ISpriteBatch), typeof(Vector2), typeof(Color), typeof(Vector2), typeof(float),
                typeof(float), typeof(SpriteEffects), typeof(float?) });

        internal static IEnumerable<CodeInstruction> DrawTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            MethodInfo target = SpriteTarget();
            int matches = code.Count(c => target != null && c.Calls(target));
            if (matches == 0)
            {
                // 其它模组（如东方潜渊Lua补丁的衣料）已用 transpiler 接管 DrawWearable，
                // 我们的替换无法叠加；直接跳过，不抛异常、不影响对方。
                if (!skipWarned)
                {
                    skipWarned = true;
                    DebugConsole.NewMessage("[衣料] Limb.DrawWearable 已被其它模组接管，本模组衣料跳过（不冲突）。", Color.Yellow);
                }
                return code;
            }
            if (matches != 1)
                throw new InvalidOperationException("Expected exactly one wearable Sprite.Draw; got " + matches);
            int index = code.FindIndex(c => c.Calls(target));
            CodeInstruction original = code[index];
            var limb = new CodeInstruction(OpCodes.Ldarg_0);
            limb.labels.AddRange(original.labels);
            limb.blocks.AddRange(original.blocks);
            original.labels.Clear();
            original.blocks.Clear();
            code.InsertRange(index, new[] { limb, new CodeInstruction(OpCodes.Ldarg_1) });
            original.opcode = OpCodes.Call;
            original.operand = AccessTools.DeclaredMethod(typeof(ClothPlugin), nameof(DrawSprite));
            return code;
        }

        private static void DrawSprite(Sprite sprite, ISpriteBatch batch, Vector2 position, Color color,
            Vector2 origin, float rotation, float scale, SpriteEffects effects, float? depth,
            Limb limb, WearableSprite wearable)
        {
            var plugin = instance;
            ClothPart activePart = null;
            if (plugin != null && plugin.settings.Enabled && batch is SpriteBatch actual
                && GameMain.GameSession != null && Screen.Selected == GameMain.GameScreen
                && ClientContext && color.A > 0)
            {
                try
                {
                    // 特殊像素裁剪按原图空间算，尚未适配的组合先保留原版。
                    bool clipped = false;
                    foreach (WearableSprite w in limb.WearingItems)
                        if (w.AlphaClipOtherWearables && w != wearable)
                        {
                            clipped = true;
                            break;
                        }
                    if (!clipped)
                    {
                        ClothPart part = plugin.GetPart(limb, wearable);
                        activePart = part;
                        if (part != null && part.Valid())
                        {
                            foreach (ClothPart region in part.RegionParts)
                            {
                                if (plugin.clock - region.LastDraw > 0.12)
                                {
                                    if (region.Rig != null)
                                        region.Rig.Reset(region.PhysicsPose());
                                    else
                                        region.Model.Reset(region.PhysicsPose());
                                }
                                region.LastDraw = plugin.clock;
                            }
                            if (part.Draw(actual, sprite, position, color, origin, rotation, scale, effects,
                                depth ?? sprite.Depth, plugin.settings))
                            {
                                if (plugin.settings.DebugBodies)
                                    foreach (ClothPart region in part.RegionParts)
                                        region.DrawBodies(actual, (depth ?? sprite.Depth) - 0.00001f);
                                return;
                            }
                        }
                    }
                }
                catch (Exception e)
                {
                    if (activePart != null)
                    foreach (ClothPart region in activePart.RegionParts)
                        region.Failed = true;
                    plugin.Warn("绘制已回退：" + e.Message);
                }
            }
            sprite.Draw(batch, position, color, origin, rotation, scale, effects, depth);
        }

        private ClothPart GetPart(Limb limb, WearableSprite wearable)
        {
            if (wearable?.WearableComponent?.Item == null || limb?.character?.AnimController == null)
                return null;
            string identifier = wearable.WearableComponent.Item.Prefab.Identifier.Value;
            bool possible = false;
            foreach (ClothProfile p in settings.Profiles)
            if (p.Identifiers.Contains(identifier))
            {
                possible = true;
                break;
            }
            if (!possible)
                return null;
            if (actors.TryGetValue(limb.character, out Actor actor))
                foreach (ClothPart part in actor.Parts)
                    if (part.Wearable == wearable && part.Host == limb)
                    {
                        actor.LastDraw = clock;
                        return part;
                    }
            var profiles = new List<ClothProfile>();
            foreach (ClothProfile candidate in settings.Profiles)
                if (candidate.Matches(identifier, limb.type.ToString(), wearable.Sprite.FilePath.Value, wearable.Sprite.SourceRect))
                    profiles.Add(candidate);
            if (profiles.Count == 0)
                return null;
            foreach (ClothProfile profile in profiles)
            {
                if (profile.ArtHash.Length == 0)
                    continue;
                string path = wearable.Sprite.FilePath.FullPath;
                string key = path + "|" + profile.ArtHash;
                if (!artChecks.TryGetValue(key, out bool valid))
                {
                    valid = Convert.ToHexString(SHA256.HashData(System.IO.File.ReadAllBytes(path))) == profile.ArtHash;
                    artChecks[key] = valid;
                    if (!valid)
                        Warn("画稿与分区版本不同，保留原版绘制；请校准 Config/ClothRegions.xml。");
                }
                if (!valid)
                    return null;
            }
            if (actor == null)
            {
                if (actors.Count >= settings.MaxActors)
                {
                    if (limb.character != Character.Controlled)
                        return null;
                    Character oldest = null;
                    double age = double.NegativeInfinity;
                    foreach (var pair in actors)
                        if (clock - pair.Value.LastDraw > age)
                        {
                            oldest = pair.Key;
                            age = clock - pair.Value.LastDraw;
                        }
                    if (oldest != null)
                        RemoveActor(oldest);
                }
                actors.Add(limb.character, actor = new Actor(limb.character));
            }
            var created = new List<ClothPart>();
            try
            {
                foreach (ClothProfile profile in profiles)
                {
                    var part = new ClothPart(limb, wearable, profile) { LastDraw = clock };
                    created.Add(part);
                    if (settings.Simulation)
                        part.Rig = actor.Scene.Solver.Add(part.Model, limb);
                }
                created[0].SetRegions(created.ToArray());
                actor.LastDraw = clock;
                actor.Parts.AddRange(created);
                return created[0];
            }
            catch
            {
                foreach (ClothPart part in created)
                {
                    if (part.Rig != null)
                        actor.Scene.Solver.Remove(part.Rig);
                    part.Rig = null;
                    part.Failed = true;
                }
                // 同一件失败的衣装先退回原版，不能每次绘制都重建一遍坏刚体。
                actor.Parts.AddRange(created);
                throw;
            }
        }
        private ClothSettings LoadSettings()
        {
            var files = new List<string>();
            foreach (ContentPackage package in ContentPackageManager.EnabledPackages.All)
                files.Add(System.IO.Path.Combine(package.Dir, "Config", "ClothRegions.xml"));
            ClothSettings loaded = ClothSettings.Load(directory, files);
            foreach (string warning in loaded.Warnings.Take(8))
                DebugConsole.NewMessage("[刚体衣料v2.4] 已跳过无效的外部分区：" + warning, Color.Yellow);
            return loaded;
        }

        private static void AfterUpdate(double deltaTime)
        {
            if (instance == null)
                return;
            try
            {
                instance.Update(deltaTime);
            }
            catch (Exception e)
            {
                instance.ClearActors();
                instance.Warn("模拟已重置：" + e.Message);
            }
        }

        // 设置页写的本机配置：看不看得到、最多同时模拟几个人。只影响自己画面，不和服务器同步。
        private void ApplyClientConfig()
        {
            if (--configTick > 0)
                return;
            configTick = 30;
            try
            {
                string path = System.IO.Path.Combine(ClientSaveDir(), "TSMClothConfig.txt");
                if (!System.IO.File.Exists(path))
                    return;
                DateTime mtime = System.IO.File.GetLastWriteTime(path);
                if (mtime == configMtime)
                    return;
                configMtime = mtime;
                bool enabled = true;
                int maxActors = settings.MaxActors;
                foreach (string line in System.IO.File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0)
                        continue;
                    string key = line.Substring(0, eq).Trim(), value = line.Substring(eq + 1).Trim();
                    if (key.Equals("enabled", StringComparison.OrdinalIgnoreCase))
                        enabled = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
                    else if (key.Equals("maxActors", StringComparison.OrdinalIgnoreCase) && int.TryParse(value, out int n))
                        maxActors = Math.Clamp(n, 1, 32);
                }
                settings.Enabled = enabled;
                settings.MaxActors = maxActors;
                while (actors.Count > settings.MaxActors)
                {
                    Character oldest = null;
                    double age = double.NegativeInfinity;
                    foreach (var pair in actors)
                        if (clock - pair.Value.LastDraw > age)
                        {
                            oldest = pair.Key;
                            age = clock - pair.Value.LastDraw;
                        }
                    if (oldest == null)
                        break;
                    RemoveActor(oldest);
                }
            }
            catch (Exception e) { configMtime = DateTime.MinValue; Warn("读取本机装束物理设置失败：" + e.Message); }
        }

        private static string ClientSaveDir()
        {
            try
            {
                string dir = SaveUtil.DefaultSaveFolder;
                if (!string.IsNullOrEmpty(dir))
                    return dir;
            }
            catch { }
            return System.IO.Path.Combine("Data", "Saves");
        }
        private void Update(double deltaTime)
        {
            if (!ReferenceEquals(session, GameMain.GameSession) || !ReferenceEquals(level, Level.Loaded))
            {
                ClearActors();
                session = GameMain.GameSession;
                level = Level.Loaded;
            }
            ApplyClientConfig();
            if (!settings.Enabled)
            {
                if (actors.Count > 0)
                    ClearActors();
                return;
            }
            if (GameMain.GameSession == null || !ClientContext || deltaTime <= 0)
                return;
            // 原生 GameScreen.Update 在此之前按 1/60 推进物理；Draw 只负责插值。
            const float dt = 1f / 60f;
            clock += dt;
            watch.Restart();
            expired.Clear();
            queries = contacts = 0;
            foreach (var pair in actors)
            {
                Actor actor = pair.Value;
                Character c = actor.Character;
                if (c.Removed || !c.Enabled || clock - actor.LastDraw > 1)
                {
                    expired.Add(c);
                    continue;
                }
                for (int i = actor.Parts.Count - 1; i >= 0; i--)
                {
                    ClothPart p = actor.Parts[i];
                    if (!p.Attached() || p.Failed)
                    {
                        if (p.Rig != null)
                        {
                            actor.Scene.Solver.Remove(p.Rig);
                            p.Rig = null;
                        }
                        if (!p.Attached())
                            actor.Parts.RemoveAt(i);
                    }
                }
                if (actor.Parts.Count == 0)
                {
                    expired.Add(c);
                    continue;
                }
                bool reset = actor.Submarine != c.Submarine;
                actor.Submarine = c.Submarine;
                if (clock - actor.LastDraw > 0.12)
                    continue;
                Vector2 gravity = GameMain.World.Gravity;
                foreach (ClothPart part in actor.Parts)
                {
                    if (part.Failed)
                        continue;
                    ClothPose pose = part.PhysicsPose();
                    if (!settings.Simulation)
                        part.Model.Reset(pose);
                    else
                    {
                        part.Rig ??= actor.Scene.Solver.Add(part.Model, part.Host);
                        part.Rig.Prepare(pose, dt, c.AnimController.InWater, reset || clock - part.LastDraw > 0.12);
                    }
                }
                if (settings.Simulation)
                {
                    actor.Scene.Refresh(settings, actor.Parts, dt, reset);
                    actor.Scene.Solver.Step(gravity, dt);
                    queries += actor.Scene.Queries;
                    contacts += actor.Scene.Solver.TouchingContacts;
                }
            }
            foreach (Character c in expired)
                RemoveActor(c);
            watch.Stop();
            lastMs = watch.Elapsed.TotalMilliseconds;
            peakMs = Math.Max(peakMs, lastMs);
            totalMs += lastMs;
            ticks++;
        }

        private static void Removed(Character __instance) => instance?.RemoveActor(__instance);

        private void RemoveActor(Character c)
        {
            if (!actors.TryGetValue(c, out Actor actor))
                return;
            actor.Scene.Dispose();
            actors.Remove(c);
        }
        private void ClearActors()
        {
            foreach (Actor actor in actors.Values)
                actor.Scene.Dispose();
            actors.Clear();
        }

        private void Command(string[] args)
        {
            string action = args.Length == 0 ? "status" : args[0].ToLowerInvariant();
            try
            {
                if (action == "reload")
                {
                    settings = LoadSettings();
                    ClearActors();
                    artChecks.Clear();
                    peakMs = totalMs = 0;
                    ticks = 0;
                }
                else if (action == "off")
                {
                    settings.Enabled = false;
                    ClearActors();
                }
                else if (action == "on" || action == "rest" || action == "mask" || action == "bodies")
                {
                    settings.Enabled = true;
                    settings.Simulation = action == "on" || action == "bodies";
                    settings.Mask = action == "mask";
                    settings.DebugBodies = action == "bodies";
                    ClearActors();
                    peakMs = totalMs = 0;
                    ticks = 0;
                }
                else if (action == "poke")
                {
                    if (Character.Controlled != null && actors.TryGetValue(Character.Controlled, out Actor actor))
                        foreach (ClothPart part in actor.Parts)
                            part.Rig?.Impulse(new Vector2(0.7f, 0.3f));
                }
                else if (action != "status")
                {
                    DebugConsole.NewMessage("thcloth on | off | rest | mask | bodies | status | poke | reload", Color.LightBlue);
                    return;
                }
                int parts = 0, dynamic = 0, joints = 0, proxies = 0, resets = 0;
                float impulse = 0;
                foreach (Actor actor in actors.Values)
                {
                    dynamic += actor.Scene.Solver.BodyCount;
                    joints += actor.Scene.Solver.JointCount;
                    impulse += actor.Scene.Solver.NormalImpulse;
                    proxies += actor.Scene.ProxyCount;
                    foreach (ClothPart part in actor.Parts)
                    {
                        parts++;
                        resets += part.Rig?.Resets ?? 0;
                    }
                }
                DebugConsole.NewMessage($"[刚体衣料v2.4] 开启={settings.Enabled} 模拟={settings.Simulation}"
                    + $"；分区文件={settings.RegionFiles.Count} 已配置区域={settings.Profiles.Count}"
                    + $"；角色={actors.Count} 布片={parts} 动态刚体={dynamic} 关节={joints} 环境/身体副本={proxies}"
                    + $"；查询={queries} 真接触={contacts} 法向冲量={impulse:F5} 重置={resets}"
                    + $"；CPU 当前/均值/峰值={lastMs:F3}/{(ticks == 0 ? 0 : totalMs / ticks):F3}/{peakMs:F3}ms（不含绘制）。",
                    Color.LightBlue);
                if (action == "status")
                    foreach (ClothProfile profile in settings.Profiles)
                        DebugConsole.NewMessage($"[衣料参数] {profile.Name} 类型={profile.Kind} 重力={profile.GravityScale:F2}x"
                            + $" 形变={profile.MotionScale:P0} 环境碰撞={profile.EnvironmentCollision}"
                            + $" 身体碰撞={profile.BodyCollision} 保形面积/跨度={profile.MinAreaRatio:P0}/{profile.MinSpanRatio:P0}"
                            + $" 下垂修形={profile.RestDrop:F1}px", Color.LightBlue);
            }
            catch (Exception e) { Warn("命令未完成，原配置保留：" + e.Message); }
        }

        private void Warn(string text)
        {
            if (clock < nextWarning)
                return;
            nextWarning = clock + 5;
            DebugConsole.NewMessage("[刚体衣料v2.4] " + text, Color.Yellow);
        }

        public void OnLoadCompleted()
        {
        }
        public void PreInitPatching()
        {
        }
        public void Dispose()
        {
            harmony?.UnpatchSelf();
            harmony = null;
            if (command != null)
                DebugConsole.Commands.Remove(command);
            command = null;
            ClearActors();
            artChecks.Clear();
            if (instance == this)
                instance = null;
        }
    }
}
