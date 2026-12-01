// TSM 的 C# 会访问游戏程序集里的 internal / private 成员（Propulsion、CustomInterface、
// DebugConsole、ItemPrefab.tags 等）。运行期能通过访问检查，靠的是程序集上的
// IgnoresAccessChecksTo 标记。LuaCs 以 InternalsAwareAssembly 方式编译时会自动注入
// BarotraumaCore / DedicatedServer 两条，但不是所有环境都会注入，缺了它运行期就会抛
// MethodAccessException / FieldAccessException 崩溃。这里由 TSM 自己声明一遍。
// 客户端程序集叫 Barotrauma，服务端叫 DedicatedServer，两者都写上，同名重复声明无害。
// 注意：不要在 TSM 里自己定义 IgnoresAccessChecksToAttribute 类型 ——
// 其他 C# mod 编译时能看到 TSM 的内部类型，会与 MonoMod.Utils 里的同名类型冲突（CS0433）。
// 这里直接使用游戏自带 MonoMod.Utils 中的公开类型。
[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("Barotrauma")]
[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("BarotraumaCore")]
[assembly: System.Runtime.CompilerServices.IgnoresAccessChecksTo("DedicatedServer")]
