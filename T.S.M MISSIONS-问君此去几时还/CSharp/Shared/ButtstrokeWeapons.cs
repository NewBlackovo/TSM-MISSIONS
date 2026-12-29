using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace TSM.WeaponAttachments
{
    // 肘击只认明确列出的物品。手枪文件里也有冲锋枪，wm_rifle 还包括射手步枪。
    // 本表同时用于客户端、单机、NPC 和服务器。姿势文件不能给其他物品开放肘击。
    // 名单存放在 Config/ButtstrokeWeapons.xml：服务端和客户端各自在加载完成时读取同一份文件。
    internal static class ButtstrokeWeapons
    {
        internal enum Kind { None, Pistol, Rifle, Shotgun }

        private static volatile Dictionary<string, Kind> classes = new(StringComparer.OrdinalIgnoreCase);

        internal static int Count => classes.Count;

        internal static Kind Classify(string id) =>
            id != null && classes.TryGetValue(id, out var kind) ? kind : Kind.None;

        internal static void Reset() => classes = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 读取并校验名单。先在局部字典里完整解析，成功后才替换当前名单；
        /// 解析失败会抛出异常且旧名单保持不变，由 ButtstrokePlugin 记录日志。
        /// </summary>
        internal static void Load(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) { throw new ArgumentException("肘击武器名单路径为空。", nameof(path)); }
            XDocument document;
            try
            {
                document = XDocument.Load(path, LoadOptions.SetLineInfo);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is XmlException)
            {
                throw new InvalidDataException($"无法读取肘击武器名单 {path}：{ex.Message}", ex);
            }
            classes = Parse(document);
        }

        /// <summary>纯解析与校验，不访问文件系统，方便单元测试。</summary>
        internal static Dictionary<string, Kind> Parse(XDocument document)
        {
            if (document?.Root == null) { throw new FormatException("[肘击武器名单] 缺少根节点。"); }
            XElement root = document.Root;
            if (root.Name != "ButtstrokeWeapons")
            {
                throw Error(root, $"根节点必须是 <ButtstrokeWeapons>，实际是 <{root.Name}>。");
            }
            if (root.HasAttributes) { throw Error(root, "<ButtstrokeWeapons> 不支持属性。"); }

            var map = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
            var seenCategories = new HashSet<Kind>();
            foreach (XElement category in ChildElements(root))
            {
                Kind kind;
                if (category.Name == "Pistol") { kind = Kind.Pistol; }
                else if (category.Name == "Shotgun") { kind = Kind.Shotgun; }
                else if (category.Name == "Rifle") { kind = Kind.Rifle; }
                else { throw Error(category, $"未知的武器类别 <{category.Name}>；只允许 Pistol、Shotgun、Rifle。"); }

                if (!seenCategories.Add(kind)) { throw Error(category, $"武器类别 <{category.Name}> 重复出现。"); }
                if (category.HasAttributes) { throw Error(category, $"<{category.Name}> 不支持属性。"); }

                int count = 0;
                foreach (XElement weapon in ChildElements(category))
                {
                    if (weapon.Name != "Weapon")
                    {
                        throw Error(weapon, $"<{category.Name}> 下只允许 <Weapon id=\"...\" />，发现 <{weapon.Name}>。");
                    }
                    string id = null;
                    foreach (XAttribute attribute in weapon.Attributes())
                    {
                        if (attribute.Name != "id") { throw Error(weapon, $"<Weapon> 不支持属性 {attribute.Name}。"); }
                        id = attribute.Value;
                    }
                    if (string.IsNullOrWhiteSpace(id)) { throw Error(weapon, "<Weapon> 缺少非空的 id 属性。"); }
                    if (weapon.HasElements) { throw Error(weapon, "<Weapon> 不能包含子元素。"); }
                    if (!string.IsNullOrWhiteSpace(weapon.Value)) { throw Error(weapon, "<Weapon> 不能包含文本。"); }
                    foreach (XNode node in weapon.Nodes())
                    {
                        if (node is XComment || node is XText) { continue; }
                        throw Error(weapon, $"<Weapon> 不能包含 {node.NodeType} 内容。");
                    }
                    id = id.Trim();
                    if (!map.TryAdd(id, kind))
                    {
                        throw Error(weapon, $"武器 id \"{id}\" 重复定义（同一类别或不同类别中出现了两次）。");
                    }
                    count++;
                }
                if (count == 0) { throw Error(category, $"<{category.Name}> 至少需要一个 <Weapon>。"); }
            }

            foreach (Kind required in new[] { Kind.Pistol, Kind.Shotgun, Kind.Rifle })
            {
                if (!seenCategories.Contains(required)) { throw Error(root, $"缺少武器类别 <{required}>。"); }
            }
            return map;
        }

        // 只允许元素、注释和格式化空白；拼错的裸文本也会被拒绝，而不是静默忽略。
        private static IEnumerable<XElement> ChildElements(XElement parent)
        {
            foreach (XNode node in parent.Nodes())
            {
                if (node is XComment) { continue; }
                if (node is XText text && string.IsNullOrWhiteSpace(text.Value)) { continue; }
                if (node is XElement element) { yield return element; continue; }
                throw Error(node, $"<{parent.Name}> 下不允许出现 {node.NodeType} 内容。");
            }
        }

        private static FormatException Error(XObject node, string message)
        {
            string where = string.Empty;
            if (node is IXmlLineInfo info && info.HasLineInfo())
            {
                where = $"第 {info.LineNumber} 行第 {info.LinePosition} 列：";
            }
            return new FormatException($"[肘击武器名单] {where}{message}");
        }
    }
}
