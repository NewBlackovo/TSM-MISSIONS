using System;
using System.Globalization;
using System.Linq;
using Barotrauma;
using Barotrauma.Items.Components;
using HarmonyLib;
using Microsoft.Xna.Framework;

namespace TSM.WeaponAttachments
{
    internal static class LaserColors
    {
        private const string SavedPrefix = "tsm_laser_rgb_";
        private static readonly Identifier[] LaserIds =
        {
            "tsm_jgzsq".ToIdentifier(),
            "tsm_jgzsq_blkside".ToIdentifier(),
            "tsm_jgzsq_fdeside".ToIdentifier(),
        };

        private static readonly Identifier InputProperty = "tsmlasercolor".ToIdentifier();

        public static bool IsLaser(Item item) =>
            item?.Prefab != null && LaserIds.Contains(item.Prefab.Identifier);
        public static bool IsInput(CustomInterface.CustomInterfaceElement element) => element?.PropertyName == InputProperty;

        public static bool TryParse(string text, out Color color)
        {
            color = Color.Red;
            if (text == null)
            {
                return false;
            }
            text = text.Trim();
            if (text.StartsWith("#", StringComparison.Ordinal))
            {
                if (text.Length != 7 || !uint.TryParse(text.Substring(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                {
                    return false;
                }
                color = new Color((int)(rgb >> 16), (int)((rgb >> 8) & 255), (int)(rgb & 255), 255);
                return true;
            }
            string[] parts = text.Split(',');
            if (parts.Length != 3 && parts.Length != 4)
            {
                return false;
            }
            int[] values = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]) || values[i] < 0 || values[i] > 255)
                {
                    return false;
                }
            }
            // 固定正常亮度；自定义的是颜色，不改变电池和低电量闪烁逻辑。
            color = new Color(values[0], values[1], values[2], 255);
            return true;
        }
        public static string Text(Color color) => $"{color.R},{color.G},{color.B}";
        public static string SaveTag(Color color) => SavedPrefix + $"{color.R:X2}{color.G:X2}{color.B:X2}";
        public static bool ReadTag(string tags, out Color color)
        {
            color = Color.Red;
            foreach (string tag in (tags ?? "").Split(','))
            {
                string value = tag.Trim();
                if (value.StartsWith(SavedPrefix, StringComparison.Ordinal) && TryParse("#" + value.Substring(SavedPrefix.Length), out color))
                {
                    return true;
                }
            }
            return false;
        }
        public static string StoreTag(string tags, Color color)
        {
            var kept = (tags ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0 && !s.StartsWith(SavedPrefix, StringComparison.Ordinal));
            return string.Join(",", kept.Append(SaveTag(color)));
        }
        public static Color Current(Item item)
        {
            if (ReadTag(item.Tags, out Color saved))
            {
                return saved;
            }
            Color color = Color.Red;
            foreach (LightComponent light in item.GetComponents<LightComponent>())
            {
                color = light.LightColor;
            }
            return new Color(color.R, color.G, color.B, (byte)255);
        }
        public static void Set(Item item, Color color)
        {
            if (!IsLaser(item))
            {
                return;
            }
            foreach (LightComponent light in item.GetComponents<LightComponent>())
            {
                if (light.LightColor != color)
                {
                    light.LightColor = color;
                }
            }
            // 使用原版 Item.Tags 的可存档属性，随物品过关/保存，不依赖会话表或本轮实体ID。
            // 原生网络可能重复回放同一状态；颜色不变就不重建 Tags 的集合。
            string tags = item.Tags;
            if (!ReadTag(tags, out Color saved) || saved != color)
            {
                item.Tags = StoreTag(tags, color);
            }
        }
        public static void SyncInput(CustomInterface component, Color color)
        {
            foreach (var element in component.customInterfaceElementList)
            {
                if (IsInput(element))
                {
                    element.Signal = Text(color);
                }
            }
            // 原生 UI 状态与网络包都读取这些信号；同时刷新本地输入框。
            component.Signals = string.Join(";", component.customInterfaceElementList.Select(element => element.Signal));
        }
        public static void OnLoaded(CustomInterface component)
        {
            if (!IsLaser(component.Item))
            {
                return;
            }
            Color color = Current(component.Item);
            Set(component.Item, color);
            SyncInput(component, color);
        }
        public static void RestoreLight(LightComponent light)
        {
            if (IsLaser(light.Item) && ReadTag(light.Item.Tags, out Color saved))
            {
                light.LightColor = saved;
            }
        }
        public static void UpgradeLegacy(CustomInterface component, ref string[] values, bool labels)
        {
            if (!IsLaser(component.Item) || values == null || component.customInterfaceElementList.Count == 0 ||
                !IsInput(component.customInterfaceElementList[0]) || values.Length != component.customInterfaceElementList.Count - 1)
            {
                return;
            }
            // 老存档只有10个按钮；为新输入框补首项，避免按钮名称/颜色信号错位。
            string first = labels ? component.customInterfaceElementList[0].Label : Text(Current(component.Item));
            values = new[] { first }.Concat(values).ToArray();
        }
    }

    // 使用原生 CustomInterface 的输入、权限检查、服务端接收及客户端回放。
    [HarmonyPatch(typeof(CustomInterface), "TextChanged")]
    internal static class LaserTextPatch
    {
        static void Prefix(CustomInterface __instance, CustomInterface.CustomInterfaceElement textElement, ref string text)
        {
            if (!LaserColors.IsLaser(__instance.Item) || !LaserColors.IsInput(textElement))
            {
                return;
            }
            if (!LaserColors.TryParse(text, out Color color))
            {
                color = LaserColors.Current(__instance.Item);
            }
            text = LaserColors.Text(color);
        }
        static void Postfix(CustomInterface __instance, CustomInterface.CustomInterfaceElement textElement, string text)
        {
            if (!LaserColors.IsLaser(__instance.Item) || !LaserColors.IsInput(textElement) || !LaserColors.TryParse(text, out Color color))
            {
                return;
            }
            LaserColors.Set(__instance.Item, color);
            LaserColors.SyncInput(__instance, color);
        }
    }
    [HarmonyPatch(typeof(CustomInterface), "ButtonClicked")]
    internal static class LaserPresetPatch
    {
        static void Postfix(CustomInterface __instance)
        {
            if (!LaserColors.IsLaser(__instance.Item))
            {
                return;
            }
            // 原按钮的 XML 已改变光源，不能读上一个持久标签来覆盖刚选的新色。
            Color color = Color.Red;
            foreach (LightComponent light in __instance.Item.GetComponents<LightComponent>())
            {
                color = light.LightColor;
            }
            color = new Color(color.R, color.G, color.B, (byte)255);
            LaserColors.Set(__instance.Item, color);
            LaserColors.SyncInput(__instance, color);
        }
    }
    [HarmonyPatch(typeof(CustomInterface), "OnItemLoaded")]
    internal static class LaserInterfaceLoadedPatch
    {
        static void Postfix(CustomInterface __instance)
        {
            LaserColors.OnLoaded(__instance);
        }
    }
    [HarmonyPatch(typeof(LightComponent), "OnItemLoaded")]
    internal static class LaserLightLoadedPatch
    {
        static void Postfix(LightComponent __instance)
        {
            LaserColors.RestoreLight(__instance);
        }
    }
    [HarmonyPatch(typeof(CustomInterface), "UpdateLabels")]
    internal static class LaserLegacyLabelsPatch
    {
        static void Prefix(CustomInterface __instance, ref string[] newLabels)
        {
            LaserColors.UpgradeLegacy(__instance, ref newLabels, true);
        }
    }
    [HarmonyPatch(typeof(CustomInterface), "UpdateSignals")]
    internal static class LaserLegacySignalsPatch
    {
        static void Prefix(CustomInterface __instance, ref string[] newSignals)
        {
            LaserColors.UpgradeLegacy(__instance, ref newSignals, false);
        }
    }
}
