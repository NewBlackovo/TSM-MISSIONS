using System;
using System.Collections.Generic;
using System.Linq;
using Barotrauma;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using Keybinds = Barotrauma.TSM.TsmKeybinds;

namespace TSM.WeaponAttachments
{
    /// <summary>
    /// Esc 暂停菜单最底部加一个"TSM 按键设置"按钮，弹出的窗口列出 TSM 全部快捷键（登记在 Barotrauma.TSM.TsmKeybinds），
    /// 点按键按钮后按下新键即可绑定，支持 Alt/Ctrl/Shift 组合与鼠标中键/侧键。只保存在本机。
    /// </summary>
    internal static class TsmKeybindMenu
    {
        private const string ButtonText = "TSM 按键设置";
        private static GUIMessageBox box;
        private static Keybinds.Entry capturing;
        private static GUIButton capturingButton;
        private static float captureDelay;
        private static readonly Dictionary<Keybinds.Entry, (GUIButton Key, GUITextBlock Conflict)> rows = new();

        private static readonly Keys[] ModifierKeys =
            { Keys.LeftAlt, Keys.RightAlt, Keys.LeftControl, Keys.RightControl, Keys.LeftShift, Keys.RightShift };

        // ---------------- 暂停菜单里的入口按钮 ----------------
        public static void AddPauseMenuButton()
        {
            if (!GUI.PauseMenuOpen || GUI.PauseMenu == null)
            {
                return;
            }
            GUILayoutGroup layout = FindButtonContainer(GUI.PauseMenu);
            if (layout == null || layout.Children.OfType<GUIButton>().Any(b => b.UserData as string == ButtonText))
            {
                return;
            }

            var button = new GUIButton(new RectTransform(new Vector2(1f, 0.1f), layout.RectTransform), ButtonText)
            {
                UserData = ButtonText,
                OnClicked = (_, _) =>
                {
                    if (GUI.PauseMenuOpen)
                    {
                        GUI.TogglePauseMenu();
                    }
                    Open();
                    return true;
                }
            };
            // 放在菜单最底部（新建时本来就追加在末尾），不插到原版选项中间，原版按钮顺序保持不变
            button.RectTransform.SetAsLastChild();
            layout.Recalculate();
            GUITextBlock.AutoScaleAndNormalize(layout.Children.OfType<GUIButton>().Select(b => b.TextBlock));

            // 按原版的算法把菜单框加高，容纳多出来的这个按钮
            if (layout.Parent is GUIComponent frame)
            {
                int needed = (int)(layout.Children.Sum(c => c.Rect.Height + layout.AbsoluteSpacing) / layout.RectTransform.RelativeSize.Y);
                frame.RectTransform.MinSize = new Point(frame.RectTransform.MinSize.X, Math.Max(frame.RectTransform.MinSize.Y, needed));
            }
        }

        private static GUILayoutGroup FindButtonContainer(GUIComponent root)
        {
            foreach (GUIComponent child in root.Children)
            {
                if (child is GUILayoutGroup group && group.Children.OfType<GUIButton>().Count() >= 2)
                {
                    return group;
                }
                GUILayoutGroup found = FindButtonContainer(child);
                if (found != null)
                {
                    return found;
                }
            }
            return null;
        }

        // ---------------- 设置窗口 ----------------
        private static void Open()
        {
            Close();
            Keybinds.Load();
            box = new GUIMessageBox("TSM 按键设置",
                "点按键按钮后按下新键（可配合 Alt / Ctrl / Shift，或用鼠标中键、侧键）；Esc 取消。只保存在本机。",
                new LocalizedString[] { "关闭" }, relativeSize: new Vector2(0.42f, 0.55f), minSize: new Point(560, 460));
            box.Buttons[0].OnClicked = (_, _) =>
            {
                Close();
                return true;
            };
            rows.Clear();

            var list = new GUIListBox(new RectTransform(new Vector2(1f, 0.78f), box.Content.RectTransform));
            foreach (Keybinds.Entry entry in Keybinds.Entries)
            {
                var block = new GUILayoutGroup(new RectTransform(new Vector2(1f, 0.15f), list.Content.RectTransform)) { Stretch = true };
                var row = new GUILayoutGroup(new RectTransform(new Vector2(1f, 0.62f), block.RectTransform), true)
                {
                    Stretch = true,
                    RelativeSpacing = 0.015f
                };
                new GUITextBlock(new RectTransform(new Vector2(0.42f, 1f), row.RectTransform), entry.Label);
                var keyButton = new GUIButton(new RectTransform(new Vector2(0.26f, 1f), row.RectTransform), Keybinds.GetKeyText(entry.Id))
                {
                    OnClicked = (b, _) =>
                    {
                        BeginCapture(entry, b);
                        return true;
                    }
                };
                new GUIButton(new RectTransform(new Vector2(0.14f, 1f), row.RectTransform), "默认")
                {
                    ToolTip = "恢复默认按键 " + entry.Default,
                    OnClicked = (_, _) =>
                    {
                        EndCapture();
                        Keybinds.ResetToDefault(entry.Id);
                        Refresh();
                        return true;
                    }
                };
                new GUIButton(new RectTransform(new Vector2(0.14f, 1f), row.RectTransform), "关闭")
                {
                    ToolTip = "不绑定任何按键",
                    OnClicked = (_, _) =>
                    {
                        EndCapture();
                        Keybinds.TrySet(entry.Id, "off");
                        Refresh();
                        return true;
                    }
                };
                var conflict = new GUITextBlock(new RectTransform(new Vector2(1f, 0.38f), block.RectTransform), "",
                    textColor: GUIStyle.Orange, font: GUIStyle.SmallFont);
                rows[entry] = (keyButton, conflict);
            }
            Refresh();
        }

        private static void Refresh()
        {
            foreach (var (entry, ui) in rows)
            {
                if (entry != capturing)
                {
                    ui.Key.Text = Keybinds.GetKeyText(entry.Id);
                }
                ui.Conflict.Text = Keybinds.Conflicts(entry);
            }
        }

        private static void Close()
        {
            EndCapture();
            box?.Close();
            box = null;
            rows.Clear();
        }

        // ---------------- 录入按键 ----------------
        private static void BeginCapture(Keybinds.Entry entry, GUIButton button)
        {
            EndCapture();
            capturing = entry;
            capturingButton = button;
            capturingButton.Text = "请按下新按键…";
            captureDelay = 0.15f;              // 忽略点击按钮本身的那次鼠标
            GUI.PreventPauseMenuToggle = true; // 按 Esc 取消时不要顺手打开暂停菜单
        }

        private static void EndCapture()
        {
            if (capturing != null && capturingButton != null)
            {
                capturingButton.Text = Keybinds.GetKeyText(capturing.Id);
            }
            capturing = null;
            capturingButton = null;
            GUI.PreventPauseMenuToggle = false;
        }

        private static string Modifiers() =>
            (PlayerInput.IsCtrlDown() ? "Ctrl+" : "") + (PlayerInput.IsShiftDown() ? "Shift+" : "") + (PlayerInput.IsAltDown() ? "Alt+" : "");

        public static void Update(float deltaTime)
        {
            if (capturing == null)
            {
                return;
            }
            if (box == null || !GUIMessageBox.MessageBoxes.Contains(box))
            {
                box = null;
                EndCapture();
                return;
            }
            if (captureDelay > 0f)
            {
                captureDelay -= deltaTime;
                return;
            }
            if (PlayerInput.KeyHit(Keys.Escape))
            {
                EndCapture();
                return;
            }

            string key = null;
            if (PlayerInput.Mouse4ButtonClicked())
            {
                key = Modifiers() + MouseButton.MouseButton4;
            }
            else if (PlayerInput.Mouse5ButtonClicked())
            {
                key = Modifiers() + MouseButton.MouseButton5;
            }
            else if (PlayerInput.MidButtonClicked())
            {
                key = Modifiers() + MouseButton.MiddleMouse;
            }
            else
            {
                Keys[] pressed = PlayerInput.GetKeyboardState.GetPressedKeys();
                // 先找普通键（带上当时按着的修饰键）；只按了修饰键本身时，在松开前不记录，避免想按 Alt+F 却记成 Alt
                foreach (Keys k in pressed)
                {
                    if (k == Keys.None || k == Keys.Escape || ModifierKeys.Contains(k))
                    {
                        continue;
                    }
                    if (PlayerInput.KeyHit(k))
                    {
                        key = Modifiers() + k;
                        break;
                    }
                }
            }
            if (key == null)
            {
                return;
            }

            Keybinds.Entry entry = capturing;
            EndCapture();
            if (!Keybinds.TrySet(entry.Id, key))
            {
                DebugConsole.NewMessage("[TSM按键] 无法绑定 " + key, Color.Orange);
            }
            Refresh();
        }

        /// <summary>正在录入按键时，其他功能不应响应按键。</summary>
        public static bool IsCapturing => capturing != null;

        public static void Dispose() => Close();
    }

    [HarmonyPatch(typeof(GUI), nameof(GUI.TogglePauseMenu), new Type[0])]
    internal static class TsmKeybindPauseMenuPatch
    {
        static void Postfix() => TsmKeybindMenu.AddPauseMenuButton();
    }

    [HarmonyPatch(typeof(GUI), nameof(GUI.Update), new[] { typeof(float) })]
    internal static class TsmKeybindUpdatePatch
    {
        static void Postfix(float deltaTime) => TsmKeybindMenu.Update(deltaTime);
    }
}
