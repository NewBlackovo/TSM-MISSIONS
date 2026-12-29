using System;
using System.Collections.Generic;
using Barotrauma;
using Barotrauma.LuaCs;
using Barotrauma.Networking;

namespace TSM.Runtime
{
    /// <summary>
    /// 数据包从哪一侧发往哪一侧。监听与发送都按这个方向校验，避免把“只该服务端发”的通道接错。
    /// </summary>
    internal enum TsmDirection
    {
        ToServer,
        ToClient
    }

    /// <summary>
    /// 一个网络通道的唯一定义：线上名称、方向、用途。名称保留历史格式以保证与旧版本联机兼容。
    /// </summary>
    internal sealed class TsmChannel
    {
        public string Name { get; }
        public TsmDirection Direction { get; }
        public string Description { get; }

        public TsmChannel(string name, TsmDirection direction, string description)
        {
            if (string.IsNullOrWhiteSpace(name)) { throw new ArgumentException("通道名不能为空。", nameof(name)); }
            Name = name;
            Direction = direction;
            Description = description ?? string.Empty;
        }
    }

    /// <summary>
    /// TSM 的全部 C# 网络通道清单。模块只能引用这里定义的通道，不再各自散落字符串常量。
    /// </summary>
    internal static class TsmChannels
    {
        public static readonly TsmChannel ButtstrokeRequest = new("tsm.buttstroke.req.v2", TsmDirection.ToServer, "枪托/肘击按键请求（空包）");
        public static readonly TsmChannel ButtstrokeEffect = new("tsm.buttstroke.fx.v2", TsmDirection.ToClient, "枪托/肘击动作与冷却广播");
        public static readonly TsmChannel MuzzlePuff = new("tsm.muzzle.hot.3", TsmDirection.ToClient, "枪口余烟触发（不可靠）");
        public static readonly TsmChannel StoreRequest = new("tsmqm.store.req.4", TsmDirection.ToServer, "军需商店打开/购买请求");
        public static readonly TsmChannel StoreView = new("tsmqm.store.view.4", TsmDirection.ToClient, "军需商店库存与结果快照");
        public static readonly TsmChannel ScreenRequest = new("tsm.screen.req.1", TsmDirection.ToServer, "视频屏状态修改请求");
        public static readonly TsmChannel ScreenState = new("tsm.screen.state.1", TsmDirection.ToClient, "视频屏开关/暂停广播");

        public static readonly TsmChannel[] All =
        {
            ButtstrokeRequest, ButtstrokeEffect, MuzzlePuff, StoreRequest, StoreView, ScreenRequest, ScreenState
        };

        private static readonly Dictionary<string, TsmChannel> ByName = BuildIndex();

        private static Dictionary<string, TsmChannel> BuildIndex()
        {
            var index = new Dictionary<string, TsmChannel>(StringComparer.Ordinal);
            foreach (TsmChannel channel in All)
            {
                if (!index.TryAdd(channel.Name, channel))
                {
                    throw new InvalidOperationException($"[TSM网络] 通道名重复：{channel.Name}");
                }
            }
            return index;
        }

        public static TsmChannel Find(string name) =>
            name != null && ByName.TryGetValue(name, out TsmChannel channel) ? channel : null;
    }

    /// <summary>数据包不符合通道格式时抛出；由 TsmNetwork 的监听包装器统一限流记录，不会冒泡到游戏主循环。</summary>
    internal sealed class TsmProtocolException : Exception
    {
        public TsmProtocolException(string message) : base(message) { }
    }

    /// <summary>
    /// 带剩余位数检查的只读游标。每次读取前先确认位数充足，避免截断包把半截数据当成有效值。
    /// </summary>
    internal readonly struct TsmPacketReader
    {
        private readonly IReadMessage message;
        private readonly string channel;

        public TsmPacketReader(IReadMessage message, string channel)
        {
            this.message = message ?? throw new ArgumentNullException(nameof(message));
            this.channel = channel ?? "?";
        }

        public int RemainingBits => message == null ? 0 : Math.Max(0, message.LengthBits - message.BitPosition);
        public bool IsEmpty => RemainingBits == 0;

        public void Require(int bits)
        {
            if (bits < 0) { throw new ArgumentOutOfRangeException(nameof(bits)); }
            int remaining = RemainingBits;
            if (remaining < bits)
            {
                throw new TsmProtocolException($"[{channel}] 数据包被截断：需要 {bits} 位，仅剩 {remaining} 位。");
            }
        }

        public void ExpectEnd()
        {
            int remaining = RemainingBits;
            if (remaining != 0)
            {
                throw new TsmProtocolException($"[{channel}] 数据包含有 {remaining} 位未解析的尾随数据。");
            }
        }

        public byte ReadByte() { Require(8); return message.ReadByte(); }
        public bool ReadBoolean() { Require(1); return message.ReadBoolean(); }
        public ushort ReadUInt16() { Require(16); return message.ReadUInt16(); }
        public uint ReadUInt32() { Require(32); return message.ReadUInt32(); }
        public int ReadInt32() { Require(32); return message.ReadInt32(); }
        public float ReadSingle() { Require(32); return message.ReadSingle(); }
    }

    /// <summary>
    /// 一次监听注册的句柄。Dispose 后包装器立即变为惰性（LuaCs 没有注销接口，只能保留回调并让它空转）。
    /// </summary>
    internal sealed class TsmSubscription : IDisposable
    {
        internal const long ErrorLogIntervalMs = 5000;
        internal static readonly TsmSubscription Inactive = new("(inactive)", null, false);

        private readonly string channel;
        private readonly Action<TsmSubscription> release;
        private volatile bool active;
        private long nextErrorTick;
        private int suppressedErrors;

        internal TsmSubscription(string channel, Action<TsmSubscription> release) : this(channel, release, true) { }

        private TsmSubscription(string channel, Action<TsmSubscription> release, bool active)
        {
            this.channel = channel;
            this.release = release;
            this.active = active;
        }

        public bool Active => active;
        public string Channel => channel;

        public void Dispose()
        {
            if (!active) { return; }
            active = false;
            release?.Invoke(this);
        }

        internal void ReportError(Exception exception)
        {
            long now = Environment.TickCount64;
            if (now < nextErrorTick)
            {
                suppressedErrors++;
                return;
            }
            nextErrorTick = now + ErrorLogIntervalMs;
            string suffix = suppressedErrors > 0 ? $"（此前 {suppressedErrors} 条同类错误已省略）" : string.Empty;
            suppressedErrors = 0;
            string detail = exception is TsmProtocolException ? exception.Message : exception.ToString();
            LuaCsLogger.LogError($"[TSM网络] {channel} 数据包处理失败：{detail}{suffix}");
        }
    }

    /// <summary>
    /// C# 网络层统一入口：通道注册、方向校验、重复监听保护、异常限流记录和收发封装。
    /// </summary>
    internal static class TsmNetwork
    {
        private static readonly Dictionary<string, TsmSubscription> ActiveListeners = new(StringComparer.Ordinal);

        private static bool Validate(TsmChannel channel, TsmDirection expected, string action)
        {
            if (channel == null)
            {
                LuaCsLogger.LogError($"[TSM网络] {action}失败：通道未定义。");
                return false;
            }
            if (channel.Direction != expected)
            {
                LuaCsLogger.LogError($"[TSM网络] {action}失败：{channel.Name} 的方向是 {channel.Direction}，不是 {expected}。");
                return false;
            }
            return true;
        }

        private static bool TryReserveListener(TsmChannel channel, string side, out TsmSubscription existing)
        {
            if (ActiveListeners.TryGetValue(channel.Name, out existing) && existing.Active)
            {
                LuaCsLogger.LogError($"[TSM网络] {side}不能重复监听 {channel.Name}：已有其他模块注册。");
                return false;
            }
            existing = null;
            return true;
        }

        private static void Release(TsmSubscription subscription)
        {
            if (ActiveListeners.TryGetValue(subscription.Channel, out TsmSubscription current) &&
                ReferenceEquals(current, subscription))
            {
                ActiveListeners.Remove(subscription.Channel);
            }
        }

#if SERVER
        public static TsmSubscription Listen(TsmChannel channel, Action<IReadMessage, Client> handler)
        {
            if (!Validate(channel, TsmDirection.ToServer, "服务端监听"))
            {
                return TsmSubscription.Inactive;
            }
            if (handler == null)
            {
                LuaCsLogger.LogError($"[TSM网络] 服务端监听 {channel.Name} 失败：回调为空。");
                return TsmSubscription.Inactive;
            }
            if (!TryReserveListener(channel, "服务端", out _))
            {
                return TsmSubscription.Inactive;
            }
            var subscription = new TsmSubscription(channel.Name, Release);
            ActiveListeners[channel.Name] = subscription;
            var net = LuaCsSetup.Instance?.NetworkingService;
            if (net == null)
            {
                subscription.Dispose();
                LuaCsLogger.LogError($"[TSM网络] 网络服务尚未就绪，无法监听 {channel.Name}。");
                return subscription;
            }
            net.Receive(channel.Name, (message, client) =>
            {
                if (!subscription.Active) { return; }
                try
                {
                    handler(message, client);
                }
                catch (Exception ex)
                {
                    subscription.ReportError(ex);
                }
            });
            return subscription;
        }

        public static bool SendToClient(TsmChannel channel, NetworkConnection connection, Action<IWriteMessage> write,
            DeliveryMethod delivery = DeliveryMethod.Reliable)
        {
            if (!Validate(channel, TsmDirection.ToClient, "服务端发送"))
            {
                return false;
            }
            if (connection == null)
            {
                LuaCsLogger.LogError($"[TSM网络] 服务端发送 {channel.Name} 失败：目标连接为空。");
                return false;
            }
            var net = LuaCsSetup.Instance?.NetworkingService;
            if (net == null) { return false; }
            var message = net.Start(channel.Name);
            try
            {
                write?.Invoke(message);
            }
            catch (Exception ex)
            {
                LuaCsLogger.LogError($"[TSM网络] 构造 {channel.Name} 数据包失败：{ex}");
                return false;
            }
            net.SendToClient(message, connection, delivery);
            return true;
        }
#else
        public static TsmSubscription Listen(TsmChannel channel, Action<IReadMessage> handler)
        {
            if (!Validate(channel, TsmDirection.ToClient, "客户端监听"))
            {
                return TsmSubscription.Inactive;
            }
            if (handler == null)
            {
                LuaCsLogger.LogError($"[TSM网络] 客户端监听 {channel.Name} 失败：回调为空。");
                return TsmSubscription.Inactive;
            }
            if (!TryReserveListener(channel, "客户端", out _))
            {
                return TsmSubscription.Inactive;
            }
            var subscription = new TsmSubscription(channel.Name, Release);
            ActiveListeners[channel.Name] = subscription;
            var net = LuaCsSetup.Instance?.NetworkingService;
            if (net == null)
            {
                subscription.Dispose();
                LuaCsLogger.LogError($"[TSM网络] 网络服务尚未就绪，无法监听 {channel.Name}。");
                return subscription;
            }
            net.Receive(channel.Name, message =>
            {
                if (!subscription.Active) { return; }
                try
                {
                    handler(message);
                }
                catch (Exception ex)
                {
                    subscription.ReportError(ex);
                }
            });
            return subscription;
        }

        public static bool SendToServer(TsmChannel channel, Action<IWriteMessage> write,
            DeliveryMethod delivery = DeliveryMethod.Reliable)
        {
            if (!Validate(channel, TsmDirection.ToServer, "客户端发送"))
            {
                return false;
            }
            var net = LuaCsSetup.Instance?.NetworkingService;
            if (net == null) { return false; }
            var message = net.Start(channel.Name);
            try
            {
                write?.Invoke(message);
            }
            catch (Exception ex)
            {
                LuaCsLogger.LogError($"[TSM网络] 构造 {channel.Name} 数据包失败：{ex}");
                return false;
            }
            net.SendToServer(message, delivery);
            return true;
        }
#endif
    }
}
