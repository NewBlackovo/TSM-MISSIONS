using System;
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Barotrauma;
using Barotrauma.Media;
using Barotrauma.Networking;
using Barotrauma.Items.Components;

namespace Tsmspace.Items
{
    partial class VideoScreenComponent : IDrawableComponent
    {
        private enum LoadState
        {
            None, Loaded, Failed
        }

        private Video video;
        private LoadState loadState;
        private string loadedFile;
        private Texture2D pausedFrame;      // 暂停时复制的一帧（原版 Video 没有暂停接口，只能静音+冻结画面）
        private bool wasFrozen;
        private bool requestedShow, requestedPaused;

        public Vector2 DrawSize => Vector2.Zero;

        partial void OnStateChangedProjSpecific()
        {
            // 关闭显示时直接释放解码器和音频，重新打开时从头播放
            if (!showVideo)
            {
                Unload();
            }
        }

        public override void Update(float deltaTime, Camera cam)
        {
            if (item.Removed)
            {
                Unload();
                return;
            }
            if (!ShowVideo || string.IsNullOrEmpty(VideoFile))
            {
                Unload();
                return;
            }

            // 镜头离得太远时释放解码器，省 CPU；回来再重新加载
            Vector2 listener = cam?.Position ?? item.WorldPosition;
            float distance = Vector2.Distance(listener, item.WorldPosition);
            if (distance > MaxActiveDistance)
            {
                Unload();
                return;
            }

            if (loadedFile != VideoFile)
            {
                Unload();
                loadState = LoadState.None;
            }
            if (loadState == LoadState.None)
            {
                Load();
            }
            if (video == null)
            {
                return;
            }

            bool frozen = IsPaused || GameMain.Instance.Paused || Screen.Selected != GameMain.GameScreen || GameMain.GameSession == null;
            if (frozen != wasFrozen)
            {
                wasFrozen = frozen;
                if (frozen)
                {
                    CaptureFrame();
                }
                else
                {
                    ReleaseFrame();
                }
            }

            float falloff = AudioRange > 0f ? MathHelper.Clamp(1f - distance / AudioRange, 0f, 1f) : 1f;
            float gain = frozen ? 0f : MathHelper.Clamp(AudioVolume, 0f, 1f) * falloff;
            if (Math.Abs(video.AudioGain - gain) > 0.01f)
            {
                video.AudioGain = gain;
            }

            if (!frozen && Loop && !video.IsPlaying)
            {
                video.Play();
            }
        }

        /// <summary>只接受本模组目录内的 .webm；返回 null 表示路径不合法。</summary>
        private string ResolveVideoPath()
        {
            string modDir = item.Prefab?.ContentPackage?.Dir;
            if (string.IsNullOrEmpty(modDir) || string.IsNullOrWhiteSpace(VideoFile))
            {
                return null;
            }
            string relative = VideoFile.Trim().Replace('\\', '/');
            if (relative.StartsWith("%ModDir%/", StringComparison.OrdinalIgnoreCase))
            {
                relative = relative.Substring("%ModDir%/".Length);
            }
            if (relative.Contains("://"))
            {
                return null;
            }
            string root = Path.GetFullPath(modDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(root, relative));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            if (!full.EndsWith(".webm", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            return full;
        }

        private void Load()
        {
            loadedFile = VideoFile;
            string path = ResolveVideoPath();
            if (path == null || !File.Exists(path))
            {
                // 失败只报一次，不再每帧重试读盘
                loadState = LoadState.Failed;
                DebugConsole.AddWarning($"[TSM视频屏幕] 无法播放 \"{VideoFile}\"：只支持本模组目录内存在的 .webm 文件");
                return;
            }
            try
            {
                // 在主线程同步加载（旧版 async void 加载会在后台线程访问 GraphicsDevice）
                video = Video.Load(GameMain.Instance.GraphicsDevice, GameMain.SoundManager, path);
            }
            catch (Exception e)
            {
                video = null;
                DebugConsole.AddWarning($"[TSM视频屏幕] 加载 \"{VideoFile}\" 失败：{e.Message}");
            }
            if (video == null || video.LoadFailed)
            {
                video?.Dispose();
                video = null;
                loadState = LoadState.Failed;
                return;
            }
            loadState = LoadState.Loaded;
            video.AudioGain = 0f;
            wasFrozen = false;
            video.Play();
        }

        private void Unload()
        {
            ReleaseFrame();
            wasFrozen = false;
            if (video != null)
            {
                video.Dispose();
                video = null;
            }
            if (loadState == LoadState.Loaded)
            {
                loadState = LoadState.None;
            }
        }

        private void CaptureFrame()
        {
            ReleaseFrame();
            Texture2D source = video?.GetTexture();
            if (source == null)
            {
                return;
            }
            try
            {
                var data = new Color[source.Width * source.Height];
                source.GetData(data);
                pausedFrame = new Texture2D(GameMain.Instance.GraphicsDevice, source.Width, source.Height);
                pausedFrame.SetData(data);
            }
            catch (Exception e)
            {
                ReleaseFrame();
                DebugConsole.AddWarning("[TSM视频屏幕] 暂停截帧失败：" + e.Message);
            }
        }

        private void ReleaseFrame()
        {
            pausedFrame?.Dispose();
            pausedFrame = null;
        }

        public void Draw(SpriteBatch spriteBatch, bool editing, float itemDepth = -1, Color? overrideColor = null)
        {
            if (video == null || !ShowVideo)
            {
                return;
            }
            Texture2D texture = pausedFrame ?? video.GetTexture();
            if (texture == null)
            {
                return;
            }

            Vector2 scale = item.Sprite != null
                ? new Vector2(item.Sprite.size.X / texture.Width, item.Sprite.size.Y / texture.Height) * item.Scale * ScreenScale
                : new Vector2(item.Scale * ScreenScale);

            spriteBatch.Draw(
                texture,
                new Vector2(item.DrawPosition.X, -item.DrawPosition.Y),
                null,
                Color.White,
                -item.Rotation,
                new Vector2(texture.Width / 2f, texture.Height / 2f),
                scale,
                SpriteEffects.None,
                itemDepth + 0.001f);
        }

        public override void RemoveComponentSpecific()
        {
            Unload();
            base.RemoveComponentSpecific();
        }

        // ---- 网络 ----
        public void ClientEventWrite(IWriteMessage msg, NetEntityEvent.IData extraData = null)
        {
            msg.WriteBoolean(requestedShow);
            msg.WriteBoolean(requestedPaused);
        }

        public void ClientEventRead(IReadMessage msg, float sendingTime)
        {
            ShowVideo = msg.ReadBoolean();
            IsPaused = msg.ReadBoolean();
        }
    }
}
