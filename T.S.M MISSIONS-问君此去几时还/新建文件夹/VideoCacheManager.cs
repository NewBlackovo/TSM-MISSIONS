#if CLIENT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Tsmspace.Items
{
    internal class VideoCacheEntry
    {
        public string Url { get; set; }
        public string LocalPath { get; set; }
        public long FileSize { get; set; }
        public DateTime LastAccessTime { get; set; }
    }

    internal static class VideoCacheManager
    {
        private static string cacheDir;
        private static string indexPath;
        private static Dictionary<string, VideoCacheEntry> cacheIndex;
        private static bool initialized;

        public static void Initialize(string modDirectory)
        {
            if (initialized) return;

            cacheDir = Path.Combine(modDirectory, "Assets", "Videos", "Temp");
            indexPath = Path.Combine(cacheDir, ".cache_index.json");

            Directory.CreateDirectory(cacheDir);
            LoadIndex();

            initialized = true;
        }

        public static string GetCachedPath(string url)
        {
            if (!initialized || string.IsNullOrEmpty(url)) return null;

            if (cacheIndex.TryGetValue(url, out var entry))
            {
                if (File.Exists(entry.LocalPath))
                {
                    entry.LastAccessTime = DateTime.UtcNow;
                    SaveIndex();
                    return entry.LocalPath;
                }
                else
                {
                    cacheIndex.Remove(url);
                    SaveIndex();
                }
            }

            return null;
        }

        public static string GenerateCachePath(string url)
        {
            if (!initialized) return null;

            string hash = ComputeUrlHash(url);
            string extension = Path.GetExtension(new Uri(url).LocalPath);
            if (string.IsNullOrEmpty(extension) || extension.Length > 10)
            {
                extension = ".webm";
            }

            return Path.Combine(cacheDir, $"cache_{hash}{extension}");
        }

        public static void AddToCache(string url, string localPath)
        {
            if (!initialized || !File.Exists(localPath)) return;

            var fileInfo = new FileInfo(localPath);
            cacheIndex[url] = new VideoCacheEntry
            {
                Url = url,
                LocalPath = localPath,
                FileSize = fileInfo.Length,
                LastAccessTime = DateTime.UtcNow
            };

            SaveIndex();
        }

        public static void CleanupAll()
        {
            if (!initialized) return;

            try
            {
                if (Directory.Exists(cacheDir))
                {
                    Directory.Delete(cacheDir, true);
                }
                cacheIndex?.Clear();
            }
            catch { }
        }

        private static void LoadIndex()
        {
            cacheIndex = new Dictionary<string, VideoCacheEntry>();

            if (!File.Exists(indexPath)) return;

            try
            {
                string json = File.ReadAllText(indexPath);
                var entries = JsonSerializer.Deserialize<List<VideoCacheEntry>>(json);

                if (entries != null)
                {
                    foreach (var entry in entries)
                    {
                        if (File.Exists(entry.LocalPath))
                        {
                            cacheIndex[entry.Url] = entry;
                        }
                    }
                }
            }
            catch { }
        }

        private static void SaveIndex()
        {
            try
            {
                var entries = cacheIndex.Values.ToList();
                string json = JsonSerializer.Serialize(entries, new JsonSerializerOptions
                {
                    WriteIndented = true
                });
                File.WriteAllText(indexPath, json);
            }
            catch { }
        }

        private static string ComputeUrlHash(string url)
        {
            using var sha256 = SHA256.Create();
            byte[] hash = sha256.ComputeHash(Encoding.UTF8.GetBytes(url));
            return BitConverter.ToString(hash).Replace("-", "").Substring(0, 16).ToLower();
        }
    }
}
#endif
