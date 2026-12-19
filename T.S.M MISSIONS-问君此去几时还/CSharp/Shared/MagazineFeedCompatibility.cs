using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Barotrauma.Items.Components;
using Barotrauma.LuaCs;
using HarmonyLib;

namespace Barotrauma.TSM
{
    public sealed class MagazineFeedCompatibility : global::TSM.Runtime.IRuntimeModule
    {
        private readonly Harmony harmony = new Harmony("tsm.magazine.feed");
        private sealed class FeedConfiguration
        {
            public bool RefillsMagazine;
        }

        private static readonly ConditionalWeakTable<ItemPrefab, FeedConfiguration> FeedConfigurations =
            new ConditionalWeakTable<ItemPrefab, FeedConfiguration>();

        public void Initialize() { }
        public void OnLoadCompleted() { }
        public void Dispose() => harmony.UnpatchSelf();

        public void PreInitPatching()
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(RangedWeapon), nameof(RangedWeapon.FindProjectile),
                new[] { typeof(bool) }), transpiler: new HarmonyMethod(typeof(MagazineFeedCompatibility), nameof(RepairFeedReceiver)));
        }

        // 1.15.34.1 checks the projectile's condition and then applies the magazine's use
        // effects to that same projectile. Redirect both receivers for TSM's refillable magazines.
        public static IEnumerable<CodeInstruction> RepairFeedReceiver(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var getCondition = AccessTools.PropertyGetter(typeof(Item), nameof(Item.Condition));
            var selectReceiver = AccessTools.DeclaredMethod(typeof(MagazineFeedCompatibility), nameof(SelectFeedReceiver));
            var receivers = new List<int>();
            for (int i = 6; i + 5 < code.Count; i++)
            {
                if (!code[i].Calls(getCondition) || !IsGetComponent(code[i - 5], typeof(Projectile)) ||
                    !IsGetComponent(code[i + 4], typeof(ItemContainer)) ||
                    !SameLocal(code[i - 6], code[i - 1]) ||
                    !SameLocal(code[i - 1], code[i + 3])) { continue; }
                receivers.Add(i);
                receivers.Add(i + 4);
            }
            if (receivers.Count != 2) { return code; }
            for (int i = receivers.Count - 1; i >= 0; i--)
            {
                code.Insert(receivers[i], new CodeInstruction(OpCodes.Call, selectReceiver));
            }
            return code;
        }

        private static bool SameLocal(CodeInstruction left, CodeInstruction right) =>
            left.IsLdloc() && right.IsLdloc() && GetLocalIndex(left) == GetLocalIndex(right);

        private static int GetLocalIndex(CodeInstruction instruction) =>
            instruction.operand is LocalBuilder local ? local.LocalIndex : instruction.LocalIndex();

        private static bool IsGetComponent(CodeInstruction instruction, Type component) =>
            instruction.operand is MethodInfo method && method.DeclaringType == typeof(Item) &&
            method.Name == nameof(Item.GetComponent) && method.IsGenericMethod &&
            method.GetGenericArguments()[0] == component;

        private static Item SelectFeedReceiver(Item projectile)
        {
            if (!(projectile.ParentInventory?.Owner is Item magazine)) { return projectile; }
            return FeedConfigurations.GetValue(magazine.Prefab, CheckFeed).RefillsMagazine ? magazine : projectile;
        }

        private static FeedConfiguration CheckFeed(ItemPrefab prefab)
        {
            bool refillsMagazine = prefab.ContentPackage?.Name.StartsWith("T.S.M MISSIONS") == true &&
                prefab.ConfigElement.Elements().Where(e => e.NameAsIdentifier() == "itemcontainer")
                    .SelectMany(e => e.Elements())
                    .Where(e => e.NameAsIdentifier() == "statuseffect" &&
                        e.GetAttributeIdentifier("type", Identifier.Empty) == "onuse")
                    .SelectMany(e => e.Elements())
                    .Any(e => e.NameAsIdentifier() == "spawnitem" &&
                        e.GetAttributeIdentifier("spawnposition", Identifier.Empty) == "thisinventory");
            return new FeedConfiguration { RefillsMagazine = refillsMagazine };
        }
    }
}

namespace TSM.Runtime
{
    public sealed partial class TsmPlugin
    {
        partial void RegisterLegacyFeed() =>
            host.Add(() => new global::Barotrauma.TSM.MagazineFeedCompatibility());
    }
}
