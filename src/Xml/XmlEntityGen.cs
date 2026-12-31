using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CommTool
{
    /// <summary>
    /// 根据 XML 元素树生成实体类：C#（自动属性）/ Java（私有字段 + getter/setter）。
    /// 属性 -> 字段；子元素 -> 字段（同名多个用 List&lt;T&gt;）；嵌套元素生成独立类；
    /// 只有文本的元素按内容推断成 int / long / double / bool / string。
    /// </summary>
    static class XmlEntityGen
    {
        class Fld
        {
            public string Name;
            public string Type;
            public string Note;   // 原始 xml 名：属性带 @，元素改名时带原标签名
        }

        class Cls
        {
            public string Name;
            public readonly List<Fld> Fields = new List<Fld>();
        }

        /// <summary>root 必须是元素节点；标量没有实体结构，返回 null。</summary>
        public static string Generate(XmlNode root, EntityGen.Lang lang, string rootName)
        {
            if (root == null || root.Kind != XKind.Elem) return null;

            var classes = new List<Cls>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string rn = EntityGen.Unique(EntityGen.Ident(rootName, lang, true), used);
            var rc = new Cls { Name = rn };
            classes.Add(rc);
            Fill(rc, root, lang, classes, used);
            return Render(classes, lang);
        }

        static void Fill(Cls cls, XmlNode elem, EntityGen.Lang lang, List<Cls> classes, HashSet<string> used)
        {
            var fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 属性
            for (int a = 0; a < elem.Attrs.Count; a++)
            {
                var at = elem.Attrs[a];
                string name = EntityGen.Ident(at.Key, lang, false);
                if (fieldNames.Contains(name)) name = EntityGen.Unique(name, fieldNames);
                fieldNames.Add(name);
                cls.Fields.Add(new Fld
                {
                    Name = name,
                    Type = Infer(at.Value, lang),
                    Note = "@" + at.Key
                });
            }

            // 子元素按名字分组，保持首次出现的顺序
            var groups = new List<List<XmlNode>>();
            var index = new Dictionary<string, List<XmlNode>>(StringComparer.Ordinal);
            for (int k = 0; k < elem.Kids.Count; k++)
            {
                var kid = elem.Kids[k];
                if (kid.Kind != XKind.Elem) continue;
                List<XmlNode> g;
                if (!index.TryGetValue(kid.Key, out g))
                {
                    g = new List<XmlNode>();
                    index[kid.Key] = g;
                    groups.Add(g);
                }
                g.Add(kid);
            }

            for (int gi = 0; gi < groups.Count; gi++)
            {
                var g = groups[gi];
                string key = g[0].Key;
                string name = EntityGen.Ident(key, lang, false);
                if (fieldNames.Contains(name)) name = EntityGen.Unique(name, fieldNames);
                fieldNames.Add(name);

                var f = new Fld { Name = name };
                if (!string.Equals(name, key, StringComparison.Ordinal)) f.Note = key;

                string inner;
                if (HasStructure(g[0]))
                {
                    string cn = EntityGen.Unique(EntityGen.Ident(key + "Item", lang, true), used);
                    var c = new Cls { Name = cn };
                    classes.Add(c);
                    Fill(c, g[0], lang, classes, used);
                    inner = cn;
                }
                else
                {
                    inner = Infer(TextOf(g[0]), lang);
                }
                f.Type = g.Count > 1 ? "List<" + inner + ">" : inner;
                cls.Fields.Add(f);
            }
        }

        static bool HasStructure(XmlNode e)
        {
            if (e.Attrs.Count > 0) return true;
            for (int k = 0; k < e.Kids.Count; k++)
                if (e.Kids[k].Kind == XKind.Elem) return true;
            return false;
        }

        static string TextOf(XmlNode e)
        {
            var sb = new StringBuilder();
            for (int k = 0; k < e.Kids.Count; k++)
            {
                var kid = e.Kids[k];
                if (kid.Kind == XKind.Text || kid.Kind == XKind.CData) sb.Append(kid.Value);
            }
            return sb.ToString().Trim();
        }

        static string Infer(string raw, EntityGen.Lang lang)
        {
            string s = (raw ?? "").Trim();
            if (s.Length == 0) return Obj(lang);
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "false", StringComparison.OrdinalIgnoreCase))
                return lang == EntityGen.Lang.CSharp ? "bool" : "boolean";

            long l;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out l))
                return (l >= int.MinValue && l <= int.MaxValue) ? "int" : "long";

            double d;
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return "double";

            return lang == EntityGen.Lang.CSharp ? "string" : "String";
        }

        static string Obj(EntityGen.Lang lang) { return lang == EntityGen.Lang.CSharp ? "object" : "Object"; }

        static string Render(List<Cls> classes, EntityGen.Lang lang)
        {
            var sb = new StringBuilder();
            if (lang == EntityGen.Lang.CSharp)
            {
                sb.AppendLine("using System;");
                sb.AppendLine("using System.Collections.Generic;");
                sb.AppendLine();
                foreach (var c in classes)
                {
                    sb.AppendLine("public class " + c.Name);
                    sb.AppendLine("{");
                    foreach (var f in c.Fields)
                    {
                        sb.Append("    public ").Append(f.Type).Append(' ').Append(f.Name).Append(" { get; set; }");
                        if (f.Note != null) sb.Append("  // xml: ").Append(f.Note);
                        sb.AppendLine();
                    }
                    sb.AppendLine("}");
                    sb.AppendLine();
                }
            }
            else
            {
                sb.AppendLine("import java.util.List;");
                sb.AppendLine();
                foreach (var c in classes)
                {
                    sb.AppendLine("public class " + c.Name + " {");
                    foreach (var f in c.Fields)
                    {
                        sb.Append("    private ").Append(f.Type).Append(' ').Append(f.Name).Append(';');
                        if (f.Note != null) sb.Append("  // xml: ").Append(f.Note);
                        sb.AppendLine();
                    }
                    sb.AppendLine();
                    foreach (var f in c.Fields)
                    {
                        string cap = char.ToUpperInvariant(f.Name[0]) + f.Name.Substring(1);
                        string get = f.Type == "boolean" ? "is" : "get";   // JavaBean：boolean 用 isXxx()
                        sb.Append("    public ").Append(f.Type).Append(' ').Append(get).Append(cap).Append("() { return ")
                          .Append(f.Name).Append("; }").AppendLine();
                        sb.Append("    public void set").Append(cap).Append('(').Append(f.Type).Append(' ')
                          .Append(f.Name).Append(") { this.").Append(f.Name).Append(" = ").Append(f.Name).Append("; }").AppendLine();
                    }
                    sb.AppendLine("}");
                    sb.AppendLine();
                }
            }
            return sb.ToString().TrimEnd();
        }
    }
}
