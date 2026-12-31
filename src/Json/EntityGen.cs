using System;
using System.Collections.Generic;
using System.Text;

namespace CommTool
{
    /// <summary>
    /// 根据 JSON 树生成实体类代码：C#（自动属性）/ Java（私有字段 + getter/setter）。
    /// 字段名做合法化处理，名字被改动时用行尾注释标出原始 key。
    /// </summary>
    static class EntityGen
    {
        public enum Lang { CSharp, Java }

        class Fld
        {
            public string Name;
            public string Type;
            public string Note;   // 原始 key（仅当字段名被改动时）
        }

        class Cls
        {
            public string Name;
            public readonly List<Fld> Fields = new List<Fld>();
        }

        /// <summary>root 必须是对象或数组（数组取首个对象元素）；标量返回 null。</summary>
        public static string Generate(JsonNode root, Lang lang, string rootName)
        {
            if (root == null) return null;
            if (root.Kind != JKind.Obj && root.Kind != JKind.Arr) return null;
            if (root.Kind == JKind.Arr && (root.Count == 0 || root.Kids[0].Kind != JKind.Obj)) return null;

            var classes = new List<Cls>();
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string rn = Unique(Ident(rootName, lang, true), used);
            var rc = new Cls { Name = rn };
            classes.Add(rc);

            JsonNode obj = root.Kind == JKind.Obj ? root : root.Kids[0];
            Fill(rc, obj, lang, classes, used);

            return Render(classes, lang);
        }

        static void Fill(Cls cls, JsonNode obj, Lang lang, List<Cls> classes, HashSet<string> used)
        {
            var fieldNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int k = 0; k < obj.Count; k++)
            {
                var kid = obj.Kids[k];
                string key = kid.Key ?? ("item" + k);
                string name = Ident(key, lang, false);
                if (fieldNames.Contains(name)) name = Unique(name, fieldNames);
                fieldNames.Add(name);

                var f = new Fld { Name = name };
                if (!string.Equals(name, key, StringComparison.Ordinal)) f.Note = key;

                if (kid.Kind == JKind.Obj)
                {
                    string cn = Unique(Ident(key + "Item", lang, true), used);
                    var c = new Cls { Name = cn };
                    classes.Add(c);
                    Fill(c, kid, lang, classes, used);
                    f.Type = cn;
                }
                else if (kid.Kind == JKind.Arr)
                {
                    f.Type = ListType(kid, lang, classes, used, key);
                }
                else
                {
                    f.Type = ScalarType(kid, lang);
                }
                cls.Fields.Add(f);
            }
        }

        static string ListType(JsonNode arr, Lang lang, List<Cls> classes, HashSet<string> used, string key)
        {
            string wrap = lang == Lang.CSharp ? "List<{0}>" : "List<{0}>";
            if (arr.Count == 0) return string.Format(wrap, Obj(lang));

            // 元素全部是对象 → 生成一个元素类（用首个元素填字段）
            bool allObj = true;
            for (int i = 0; i < arr.Count; i++) if (arr.Kids[i].Kind != JKind.Obj) { allObj = false; break; }
            if (allObj)
            {
                string cn = Unique(Ident(key + "Item", lang, true), used);
                var c = new Cls { Name = cn };
                classes.Add(c);
                Fill(c, arr.Kids[0], lang, classes, used);
                return string.Format(wrap, cn);
            }

            // 标量数组：类型一致就取该类型，否则 object
            string first = ScalarType(arr.Kids[0], lang);
            for (int i = 1; i < arr.Count; i++)
                if (!string.Equals(first, ScalarType(arr.Kids[i], lang), StringComparison.Ordinal)) return string.Format(wrap, Obj(lang));
            return string.Format(wrap, first);
        }

        static string ScalarType(JsonNode n, Lang lang)
        {
            switch (n.Kind)
            {
                case JKind.Str: return lang == Lang.CSharp ? "string" : "String";
                case JKind.Bool: return lang == Lang.CSharp ? "bool" : "boolean";
                case JKind.Null: return lang == Lang.CSharp ? "string" : "String";
                case JKind.Num:
                    string v = n.Value ?? "";
                    if (v.IndexOf('.') >= 0 || v.IndexOf('e') >= 0 || v.IndexOf('E') >= 0)
                        return "double";
                    long l;
                    if (long.TryParse(v, out l) && l >= int.MinValue && l <= int.MaxValue) return "int";
                    return "long";
                default: return Obj(lang);
            }
        }

        static string Obj(Lang lang) { return lang == Lang.CSharp ? "object" : "Object"; }

        static string Render(List<Cls> classes, Lang lang)
        {
            var sb = new StringBuilder();
            if (lang == Lang.CSharp)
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
                        if (f.Note != null) sb.Append("  // json: \"").Append(f.Note).Append('"');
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
                        if (f.Note != null) sb.Append("  // json: \"").Append(f.Note).Append('"');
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

        /// <summary>把任意 JSON key 转成合法标识符：非字母数字下划线分隔，Pascal/camel 归一，关键字避让。</summary>
        internal static string Ident(string key, Lang lang, bool upperFirst)
        {
            if (string.IsNullOrEmpty(key)) return upperFirst ? "Item" : (lang == Lang.CSharp ? "Value" : "value");
            var sb = new StringBuilder();
            bool upper = upperFirst;
            foreach (char ch in key)
            {
                if (char.IsLetterOrDigit(ch) || ch == '_')
                {
                    sb.Append(upper ? char.ToUpperInvariant(ch) : ch);
                    upper = false;
                }
                else if (sb.Length > 0)
                {
                    upper = true;   // 分隔符：下一个字符大写
                }
            }
            string s = sb.ToString();
            if (s.Length == 0) s = upperFirst ? "Item" : (lang == Lang.CSharp ? "Value" : "value");
            if (char.IsDigit(s[0])) s = "_" + s;
            if (IsKeyword(s, lang)) s = lang == Lang.CSharp ? "@" + s : s + "_";
            return s;
        }

        internal static bool IsKeyword(string s, Lang lang)
        {
            string[] words = lang == Lang.CSharp
                ? new string[] { "class", "struct", "enum", "namespace", "public", "private", "protected", "internal", "static", "readonly", "const", "virtual", "override", "abstract", "sealed", "new", "this", "base", "void", "int", "long", "double", "bool", "string", "object", "var", "if", "else", "for", "foreach", "while", "do", "switch", "case", "default", "break", "continue", "return", "throw", "try", "catch", "finally", "using", "is", "as", "in", "out", "ref", "params", "delegate", "event", "operator", "true", "false", "null" }
                : new string[] { "class", "interface", "enum", "package", "public", "private", "protected", "static", "final", "abstract", "native", "synchronized", "transient", "volatile", "strictfp", "void", "int", "long", "double", "float", "boolean", "byte", "short", "char", "if", "else", "for", "while", "do", "switch", "case", "default", "break", "continue", "return", "throw", "throws", "try", "catch", "finally", "new", "this", "super", "import", "extends", "implements", "instanceof", "true", "false", "null" };
            for (int i = 0; i < words.Length; i++) if (string.Equals(s, words[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        internal static string Unique(string name, HashSet<string> used)
        {
            if (!used.Contains(name)) { used.Add(name); return name; }
            for (int i = 2; ; i++)
            {
                string s = name + i;
                if (!used.Contains(s)) { used.Add(s); return s; }
            }
        }
    }
}
