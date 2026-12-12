using System;
using System.Reflection;
using Barotrauma;

namespace TSM
{
    internal static class FriendlinessCompatibility
    {
        private static readonly Func<Character, Character, bool> isFriendly = BindIsFriendly();

        internal static bool IsFriendly(Character attacker, Character target) =>
            isFriendly(attacker, target);

        private static Func<Character, Character, bool> BindIsFriendly()
        {
            // Bind to the loaded game's API rather than the LuaCs compile-time reference.
            const string name = nameof(HumanAIController.IsFriendly);
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
            Type controller = typeof(HumanAIController);
            Type character = typeof(Character);
            Type boolean = typeof(bool);

            MethodInfo current = controller.GetMethod(name, flags, null,
                new[] { character, character, boolean, boolean, boolean }, null);
            if (current != null)
            {
                var check = current.CreateDelegate<Func<Character, Character, bool, bool, bool, bool>>();
                // Keep the game's default treatment of pacified creatures.
                return (attacker, target) => check(attacker, target, false, false, false);
            }

            MethodInfo legacy = controller.GetMethod(name, flags, null,
                new[] { character, character, boolean, boolean }, null)
                ?? throw new MissingMethodException(controller.FullName, name);
            var legacyCheck = legacy.CreateDelegate<Func<Character, Character, bool, bool, bool>>();
            return (attacker, target) => legacyCheck(attacker, target, false, false);
        }
    }
}
