using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.Xna.Framework.Input;

namespace Barotrauma.TSM
{
    /// <summary>一条按键绑定：键盘键或鼠标键，可带 Alt/Ctrl/Shift，例如 "F"、"Alt+F"、"F6"、"MouseButton4"。</summary>
    public sealed class TsmKeyBind
    {
        public KeyOrMouse Key;
        public bool Alt, Ctrl, Shift;
        private string keyName;

        public static bool TryParse(string text, out TsmKeyBind bind)
        {
            bind = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            var parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var result = new TsmKeyBind();
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                bool last = i == parts.Length - 1;
                if (!last)
                {
                    if (p.Equals("Alt", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Alt = true;
                        continue;
                    }
                    if (p.Equals("Ctrl", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Ctrl = true;
                        continue;
                    }
                    if (p.Equals("Shift", StringComparison.OrdinalIgnoreCase))
                    {
                        result.Shift = true;
                        continue;
                    }
                    return false;
                }
                if (Enum.TryParse(p, true, out MouseButton mouse) && mouse != MouseButton.None)
                {
                    result.Key = new KeyOrMouse(mouse);
                    result.keyName = mouse.ToString();
                }
                else if (Enum.TryParse(p, true, out Keys k) && k != Keys.None)
                {
                    result.Key = new KeyOrMouse(k);
                    result.keyName = k.ToString();
                }
                else
                {
                    return false;
                }
            }
            if (result.Key == null)
            {
                return false;
            }
            bind = result;
            return true;
        }

        public override string ToString() =>
            (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + keyName;

        public bool SameKey(TsmKeyBind other) => other != null && Key.Equals(other.Key);
        public bool SameAs(TsmKeyBind other) => SameKey(other) && Alt == other.Alt && Ctrl == other.Ctrl && Shift == other.Shift;
    }

    /// <summary>
    /// TSM 所有快捷键的统一登记、保存和判定。设置界面在 Esc 菜单 → TSM 按键设置。
    /// 只保存在本机：%LOCALAPPDATA%\Daedalic Entertainment GmbH\Barotrauma\TSM\keybinds.xml
    /// Lua 用法：LuaUserData.RegisterType('Barotrauma.TSM.TsmKeybinds'); local K = LuaUserData.CreateStatic('Barotrauma.TSM.TsmKeybinds'); K.IsHit('poker')
    /// </summary>
    public static class TsmKeybinds
    {
        public sealed class Entry
        {
            public string Id, Label, Default;
            public TsmKeyBind Bind; // null = 关闭
        }

        // 只登记 TSM 原本就有的快捷键，默认键与原来一致
        private static readonly List<Entry> entries = new()
        {
            new Entry { Id = "buttstroke",    Label = "枪托击打",                 Default = "F" },
            new Entry { Id = "gun_up",        Label = "撩枪射击开关",             Default = "Alt+F" },
            new Entry { Id = "helmet",        Label = "头盔功能开关（联盟突击头盔）", Default = "Alt+G" },
            new Entry { Id = "weapon_case",   Label = "武器箱打开/关闭",          Default = "Alt+V" },
            new Entry { Id = "poker",         Label = "扑克牌桌界面",             Default = "F6" },
        };

        public static IReadOnlyList<Entry> Entries => entries;

        private static string Folder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Daedalic Entertainment GmbH", "Barotrauma", "TSM");
        private static string ConfigPath => Path.Combine(Folder, "keybinds.xml");
        private static string LegacyButtstrokePath => Path.Combine(Folder, "buttstroke.xml");

        private static bool loaded;

        private static Entry Find(string id) => entries.FirstOrDefault(e => e.Id == id);

        public static void Load()
        {
            foreach (Entry e in entries)
            {
                TsmKeyBind.TryParse(e.Default, out e.Bind);
            }
            try
            {
                if (File.Exists(ConfigPath))
                {
                    foreach (XElement el in XDocument.Load(ConfigPath).Root?.Elements("Bind") ?? Enumerable.Empty<XElement>())
                    {
                        Entry e = Find(el.Attribute("id")?.Value);
                        if (e == null)
                        {
                            continue;
                        }
                        string key = el.Attribute("key")?.Value;
                        if (string.Equals(key, "off", StringComparison.OrdinalIgnoreCase))
                        {
                            e.Bind = null;
                        }
                        else if (TsmKeyBind.TryParse(key, out TsmKeyBind b))
                        {
                            e.Bind = b;
                        }
                    }
                }
                else if (File.Exists(LegacyButtstrokePath))
                {
                    // 兼容之前单独保存的枪托击打按键
                    string key = XDocument.Load(LegacyButtstrokePath).Root?.Attribute("key")?.Value;
                    TrySet("buttstroke", key, save: true);
                }
            }
            catch (Exception ex) { DebugConsole.AddWarning("[TSM按键] 读取按键设置失败，使用默认按键：" + ex.Message); }
            loaded = true;
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                new XDocument(new XElement("TSMKeybinds",
                    entries.Select(e => new XElement("Bind", new XAttribute("id", e.Id), new XAttribute("key", e.Bind?.ToString() ?? "off")))))
                    .Save(ConfigPath);
            }
            catch (Exception ex) { DebugConsole.AddWarning("[TSM按键] 保存按键设置失败：" + ex.Message); }
        }

        public static string GetKeyText(string id)
        {
            if (!loaded)
            {
                Load();
            }
            return Find(id)?.Bind?.ToString() ?? "off";
        }

        /// <summary>改键。text 为 "off" 表示关闭。返回 false = 按键名无法识别。</summary>
        public static bool TrySet(string id, string text, bool save = true)
        {
            if (!loaded)
            {
                Load();
            }
            Entry e = Find(id);
            if (e == null || string.IsNullOrWhiteSpace(text))
            {
                return false;
            }
            if (text.Trim().Equals("off", StringComparison.OrdinalIgnoreCase) || text.Trim().Equals("none", StringComparison.OrdinalIgnoreCase))
            {
                e.Bind = null;
            }
            else if (TsmKeyBind.TryParse(text, out TsmKeyBind b))
            {
                e.Bind = b;
            }
            else
            {
                return false;
            }
            if (save)
            {
                Save();
            }
            return true;
        }

        public static void ResetToDefault(string id)
        {
            Entry e = Find(id);
            if (e != null)
            {
                TrySet(id, e.Default);
            }
        }

        /// <summary>
        /// 这一帧是否按下了该功能的按键（不消耗按键，同一帧多次调用结果相同）。
        /// 修饰键规则：绑定里写了的 Alt/Ctrl/Shift 必须按着；没写 Alt 的绑定，只有当另一个 TSM 功能用了"Alt+同一个键"时才要求没按 Alt
        /// （这样 F 和 Alt+F 互不干扰），Ctrl/Shift 没写就不管（下蹲、奔跑时也能按）。
        /// </summary>
        public static bool IsHit(string id)
        {
            if (!loaded)
            {
                Load();
            }
            Entry e = Find(id);
            TsmKeyBind b = e?.Bind;
            if (b == null)
            {
                return false;
            }
            if (GUI.KeyboardDispatcher.Subscriber != null || global::TSM.WeaponAttachments.TsmKeybindMenu.IsCapturing)
            {
                return false;
            }
            if (!b.Key.IsHit())
            {
                return false;
            }
            if (b.Ctrl && !PlayerInput.IsCtrlDown())
            {
                return false;
            }
            if (b.Shift && !PlayerInput.IsShiftDown())
            {
                return false;
            }
            bool alt = PlayerInput.IsAltDown();
            if (b.Alt)
            {
                return alt;
            }
            if (alt && entries.Any(o => o != e && o.Bind != null && o.Bind.Alt && o.Bind.SameKey(b)))
            {
                return false;
            }
            return true;
        }

        /// <summary>冲突说明：和其他 TSM 功能的绑定完全相同，或者与原版按键用了同一个键（原版不看修饰键，会一起触发）。</summary>
        public static string Conflicts(Entry e)
        {
            if (e?.Bind == null)
            {
                return "";
            }
            var list = new List<string>();
            foreach (Entry o in entries)
            {
                if (o != e && o.Bind != null && o.Bind.SameAs(e.Bind))
                {
                    list.Add(o.Label);
                }
            }
            try
            {
                foreach (var pair in GameSettings.CurrentConfig.KeyMap.Bindings)
                {
                    if (pair.Value != null && pair.Value.Equals(e.Bind.Key))
                    {
                        list.Add("原版「" + pair.Key + "」");
                    }
                }
            }
            catch { /* 原版按键表读取失败时只检查 TSM 内部冲突 */ }
            return list.Count == 0 ? "" : "与 " + string.Join("、", list) + " 冲突";
        }
    }
}
