using System;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

using Barotrauma;
using Barotrauma.Items.Components;
using Barotrauma.Media;

namespace Tsmspace.Items
{
#if CLIENT
    partial class VideoScreenComponent : IDrawableComponent
    {
        private Texture2D lastFrameTexture;
        private bool wasShowVideo;
        private bool wasPaused;
        private bool isDownloading;
        private float downloadProgress;
        private string downloadStatus;
        private CancellationTokenSource downloadCancellation;

        [Editable, Serialize("", IsPropertySaveable.Yes)]
        public string VideoFile { get; set; }

        [Editable, Serialize(true, IsPropertySaveable.Yes)]
        public bool Loop { get; set; }

        [Editable, Serialize(0.5f, IsPropertySaveable.Yes)]
        public float AudioVolume { get; set; }

        [Editable, Serialize(1.0f, IsPropertySaveable.Yes)]
        public float ScreenScale { get; set; }

        public Vector2 DrawSize
        {
            get { return Vector2.Zero; }
        }

        public override void Update(float deltaTime, Camera cam)
        {
            if (item.Removed)
            {
                currentVideo?.Dispose();
                currentVideo = null;
                CancelDownload();
                return;
            }

            if (string.IsNullOrEmpty(VideoFile)) return;

            if (currentVideo == null && !isDownloading)
            {
                LoadVideo();
                return;
            }

            bool shouldPause = IsPaused || GameMain.Instance.Paused ||
                              Screen.Selected != GameMain.GameScreen ||
                              GameMain.GameSession == null;

            if (ShowVideo != wasShowVideo)
            {
                wasShowVideo = ShowVideo;
                if (!ShowVideo) StopAudio();
            }

            if (shouldPause != wasPaused)
            {
                wasPaused = shouldPause;
            }

            if (shouldPause)
            {
                StopAudio();
            }
            else if (ShowVideo && Loop && currentVideo != null && !currentVideo.IsPlaying)
            {
                currentVideo.Play();
            }
        }

        private void StopAudio()
        {
            if (currentVideo == null) return;
            try
            {
                var soundField = typeof(Video).GetField("sound", BindingFlags.NonPublic | BindingFlags.Instance);
                var sound = soundField?.GetValue(currentVideo);
                if (sound == null) return;

                var soundChannelField = sound.GetType().GetField("soundChannel", BindingFlags.NonPublic | BindingFlags.Instance);
                if (soundChannelField == null) return;

                var soundChannel = soundChannelField.GetValue(sound);
                if (soundChannel != null)
                {
                    var disposeMethod = soundChannel.GetType().GetMethod("Dispose", BindingFlags.Public | BindingFlags.Instance);
                    disposeMethod?.Invoke(soundChannel, null);
                    soundChannelField.SetValue(sound, null);
                }
            }
            catch (Exception ex)
            {
                LuaCsLogger.LogError($"[VideoScreen] StopAudio failed: {ex.Message}");
            }
        }

        private async Task<bool> DownloadVideoAsync(string url, string outputPath,
            Action<float> progressCallback, CancellationToken cancellationToken)
        {
            try
            {
                using var client = new HttpClient();
                client.Timeout = TimeSpan.FromMinutes(10);

                using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

                if (!response.IsSuccessStatusCode)
                {
                    downloadStatus = $"HTTP {(int)response.StatusCode}";
                    return false;
                }

                long? totalBytes = response.Content.Headers.ContentLength;
                using var contentStream = await response.Content.ReadAsStreamAsync();
                using var fileStream = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

                var buffer = new byte[8192];
                long downloadedBytes = 0;
                int bytesRead;

                while ((bytesRead = await contentStream.ReadAsync(buffer, 0, buffer.Length, cancellationToken)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, bytesRead, cancellationToken);
                    downloadedBytes += bytesRead;

                    if (totalBytes.HasValue && totalBytes.Value > 0)
                    {
                        progressCallback?.Invoke((float)downloadedBytes / totalBytes.Value);
                    }
                }

                return true;
            }
            catch (OperationCanceledException)
            {
                downloadStatus = "下载已取消";
                if (File.Exists(outputPath))
                {
                    try { File.Delete(outputPath); } catch { }
                }
                return false;
            }
            catch (Exception ex)
            {
                downloadStatus = $"下载异常: {ex.Message}";
                if (File.Exists(outputPath))
                {
                    try { File.Delete(outputPath); } catch { }
                }
                return false;
            }
        }

        private void CancelDownload()
        {
            if (downloadCancellation != null && !downloadCancellation.IsCancellationRequested)
            {
                downloadCancellation.Cancel();
            }
        }

        private bool IsUrl(string source)
        {
            return !string.IsNullOrEmpty(source) &&
                   (source.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                    source.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        }

        public override void OnItemLoaded()
        {
            base.OnItemLoaded();
            CancelDownload();
        }

        private async void LoadVideo()
        {
            try
            {
                string modDir = item.Prefab?.ContentPackage?.Dir;
                if (string.IsNullOrEmpty(modDir)) return;

                VideoCacheManager.Initialize(modDir);

                string videoPath;

                if (IsUrl(VideoFile))
                {
                    string cachedPath = VideoCacheManager.GetCachedPath(VideoFile);

                    if (cachedPath != null)
                    {
                        downloadStatus = "使用缓存";
                        videoPath = cachedPath;
                    }
                    else
                    {
                        downloadStatus = "下载中...";
                        isDownloading = true;
                        downloadProgress = 0f;
                        downloadCancellation = new CancellationTokenSource();

                        string tempPath = VideoCacheManager.GenerateCachePath(VideoFile);

                        bool success = await DownloadVideoAsync(VideoFile, tempPath,
                            progress => downloadProgress = progress,
                            downloadCancellation.Token);

                        isDownloading = false;
                        downloadCancellation?.Dispose();
                        downloadCancellation = null;

                        if (!success)
                        {
                            downloadStatus = "下载失败";
                            return;
                        }

                        VideoCacheManager.AddToCache(VideoFile, tempPath);
                        downloadStatus = "下载完成";
                        videoPath = tempPath;
                    }
                }
                else
                {
                    videoPath = Path.Combine(modDir, VideoFile);
                    downloadStatus = "";
                }

                if (!File.Exists(videoPath))
                {
                    downloadStatus = "文件不存在";
                    return;
                }

                currentVideo = Video.Load(GameMain.Instance.GraphicsDevice, GameMain.SoundManager, videoPath);
                if (currentVideo == null)
                {
                    downloadStatus = "加载失败";
                    return;
                }

                currentVideo.AudioGain = AudioVolume;

                bool shouldPause = IsPaused || GameMain.Instance.Paused ||
                                  Screen.Selected != GameMain.GameScreen ||
                                  GameMain.GameSession == null;

                if (!shouldPause && ShowVideo)
                {
                    currentVideo.Play();
                }

                downloadStatus = "";
            }
            catch (Exception ex)
            {
                downloadStatus = $"错误: {ex.Message}";
                isDownloading = false;
            }
        }

        public void Draw(SpriteBatch spriteBatch, bool editing, float itemDepth = -1, Color? overrideColor = null)
        {
            if (currentVideo == null || !ShowVideo) return;

            bool shouldPause = IsPaused || GameMain.Instance.Paused ||
                              Screen.Selected != GameMain.GameScreen ||
                              GameMain.GameSession == null;

            if (shouldPause)
            {
                StopAudio();
                if (lastFrameTexture != null)
                {
                    float depth = itemDepth + 0.001f;
                    float scaleX = item.Sprite != null ? (item.Sprite.size.X / lastFrameTexture.Width) * item.Scale * ScreenScale : item.Scale * ScreenScale;
                    float scaleY = item.Sprite != null ? (item.Sprite.size.Y / lastFrameTexture.Height) * item.Scale * ScreenScale : item.Scale * ScreenScale;

                    spriteBatch.Draw(
                        lastFrameTexture,
                        new Vector2(item.DrawPosition.X, -item.DrawPosition.Y),
                        null,
                        Color.White,
                        -item.Rotation,
                        new Vector2(lastFrameTexture.Width / 2f, lastFrameTexture.Height / 2f),
                        new Vector2(scaleX, scaleY),
                        SpriteEffects.None,
                        depth
                    );
                }
                return;
            }

            Texture2D videoTexture = currentVideo.GetTexture();
            if (videoTexture == null) return;

            lastFrameTexture = videoTexture;

            float finalDepth = itemDepth + 0.001f;
            float finalScaleX = item.Sprite != null ? (item.Sprite.size.X / videoTexture.Width) * item.Scale * ScreenScale : item.Scale * ScreenScale;
            float finalScaleY = item.Sprite != null ? (item.Sprite.size.Y / videoTexture.Height) * item.Scale * ScreenScale : item.Scale * ScreenScale;

            spriteBatch.Draw(
                videoTexture,
                new Vector2(item.DrawPosition.X, -item.DrawPosition.Y),
                null,
                Color.White,
                -item.Rotation,
                new Vector2(videoTexture.Width / 2f, videoTexture.Height / 2f),
                new Vector2(finalScaleX, finalScaleY),
                SpriteEffects.None,
                finalDepth
            );
        }
    }
#endif
}
