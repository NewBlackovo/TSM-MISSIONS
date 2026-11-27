using Barotrauma;
using Barotrauma.Networking;
using Barotrauma.Items.Components;

namespace Tsmspace.Items
{
    /// <summary>
    /// 在物品贴图上播放模组目录里的 .webm 视频（items/misc/videoscreen.xml）。
    ///
    /// 联机：ShowVideo / IsPaused 由服务端决定并广播；客户端只能"请求"修改，服务端校验后再广播。
    ///       播放进度不同步（原版 Video 没有跳转接口），每个客户端从自己加载时开始播放。
    /// 安全：只播放本模组目录内的 .webm 文件；不再支持从网络 URL 下载（旧版会把任意 URL 的文件写进模组目录）。
    ///
    /// 信号（需要在 XML 里给物品加 ConnectionPanel 才能接线）：
    ///   toggle        任意信号切换显示
    ///   set_state     "0" 关闭，其他值打开
    ///   toggle_pause  任意信号切换暂停
    ///   set_pause     "0" 继续，其他值暂停
    /// </summary>
    partial class VideoScreenComponent : ItemComponent, IServerSerializable, IClientSerializable
    {
        private bool showVideo = true;
        private bool isPaused;

        [Editable, Serialize(true, IsPropertySaveable.Yes, description: "是否显示视频（联机由服务端同步）")]
        public bool ShowVideo
        {
            get => showVideo;
            set
            {
                if (showVideo == value)
                {
                    return;
                }
                showVideo = value;
                OnStateChanged();
            }
        }

        [Editable, Serialize(false, IsPropertySaveable.Yes, description: "是否暂停（联机由服务端同步）")]
        public bool IsPaused
        {
            get => isPaused;
            set
            {
                if (isPaused == value)
                {
                    return;
                }
                isPaused = value;
                OnStateChanged();
            }
        }

        [Editable, Serialize("", IsPropertySaveable.Yes, description: "模组目录内的 .webm 相对路径，例如 SplashScreens/tsm_logo.webm")]
        public string VideoFile
        {
            get; set;
        }

        [Editable, Serialize(true, IsPropertySaveable.Yes, description: "播放结束后是否循环")]
        public bool Loop
        {
            get; set;
        }

        [Editable(MinValueFloat = 0.0f, MaxValueFloat = 1.0f), Serialize(0.5f, IsPropertySaveable.Yes, description: "音量 0~1")]
        public float AudioVolume
        {
            get; set;
        }

        [Editable(MinValueFloat = 100.0f, MaxValueFloat = 10000.0f), Serialize(1200.0f, IsPropertySaveable.Yes, description: "声音可听范围（像素）；视频声音不是位置声源，按距离手动衰减")]
        public float AudioRange
        {
            get; set;
        }

        [Editable(MinValueFloat = 500.0f, MaxValueFloat = 20000.0f), Serialize(4000.0f, IsPropertySaveable.Yes, description: "镜头离屏幕超过这个距离就释放解码器，回到范围内重新开始播放")]
        public float MaxActiveDistance
        {
            get; set;
        }

        [Editable, Serialize(1.0f, IsPropertySaveable.Yes, description: "画面相对物品贴图的缩放")]
        public float ScreenScale
        {
            get; set;
        }

        /// <summary>旧 XML 里的 AutoPlay：为 false 时初始不显示。</summary>
        [Serialize(true, IsPropertySaveable.No)]
        public bool AutoPlay
        {
            get; set;
        }

        public VideoScreenComponent(Item item, ContentXElement element) : base(item, element)
        {
#if CLIENT
            IsActive = true;
#else
            IsActive = false; // 服务端只管状态和信号，不需要每帧更新
#endif
            if (!AutoPlay)
            {
                showVideo = false;
            }
        }

        private static bool IsAuthority => GameMain.NetworkMember == null || GameMain.NetworkMember.IsServer;

        partial void OnStateChangedProjSpecific();

        private void OnStateChanged()
        {
#if SERVER
            // 编辑器/信号/控制台在服务端改了状态，就广播给所有客户端
            if (GameMain.Server != null && item != null && !item.Removed && item.FullyInitialized) { item.CreateServerEvent(this); }
#endif
            OnStateChangedProjSpecific();
        }

        public override void ReceiveSignal(Signal signal, Connection connection)
        {
            if (!IsAuthority)
            {
                return;
            }
            switch (connection.Name)
            {
                case "toggle":
                    ShowVideo = !ShowVideo;
                    break;
                case "set_state":
                    ShowVideo = signal.value != "0";
                    break;
                case "toggle_pause":
                    IsPaused = !IsPaused;
                    break;
                case "set_pause":
                    IsPaused = signal.value != "0";
                    break;
            }
        }

        /// <summary>供以后的 UI 调用：单机直接改；联机客户端发请求给服务端。</summary>
        public void RequestState(bool show, bool paused)
        {
            if (IsAuthority)
            {
                ShowVideo = show;
                IsPaused = paused;
                return;
            }
#if CLIENT
            requestedShow = show;
            requestedPaused = paused;
            item.CreateClientEvent(this);
#endif
        }

        // ---- 网络 ----
#if SERVER
        public void ServerEventWrite(IWriteMessage msg, Client c, NetEntityEvent.IData extraData = null)
        {
            msg.WriteBoolean(ShowVideo);
            msg.WriteBoolean(IsPaused);
        }

        public void ServerEventRead(IReadMessage msg, Client c)
        {
            bool show = msg.ReadBoolean();
            bool paused = msg.ReadBoolean();
            // 只接受能碰到这件物品的玩家的请求
            if (c?.Character == null || !item.CanClientAccess(c)) { item.CreateServerEvent(this); return; }
            ShowVideo = show;
            IsPaused = paused;
            item.CreateServerEvent(this);
        }
#endif
    }
}
