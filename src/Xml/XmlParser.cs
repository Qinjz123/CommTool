using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CommTool
{
    public enum XKind { Elem, Attr, Text, CData }

    /// <summary>解析出来的一棵 XML 树。元素带属性列表和子节点列表。</summary>
    public class XmlNode
    {
        /// <summary>元素名 / 属性名；文本、CDATA 节点为 null</summary>
        public string Key;
        public XKind Kind;
        /// <summary>Attr / Text / CData 的值</summary>
        public string Value;
        public List<XmlNode> Kids;
        public List<XmlNode> Attrs;
        /// <summary>在原文里的起始偏移，报错定位用</summary>
        public int Offset;
        /// <summary>仅根节点保存 XML 声明原文，格式化时原样写回</summary>
        public string Decl;

        public bool IsContainer { get { return Kind == XKind.Elem; } }
        public int Count { get { return (Attrs == null ? 0 : Attrs.Count) + (Kids == null ? 0 : Kids.Count); } }

        public XmlNode() { Kids = new List<XmlNode>(); Attrs = new List<XmlNode>(); }
    }

    public class XmlParseException : Exception
    {
        public int Offset { get; private set; }
        public string Hint { get; private set; }

        public XmlParseException(string msg, int off, string hint)
            : base(msg)
        {
            Offset = off;
            Hint = hint ?? "";
        }
    }

    /// <summary>
    /// 手写递归下降解析器。不用 XmlDocument / XDocument 是因为它们报错是英文且只给行列，
    /// 这里要能说清楚“第几行第几列、这里应该是什么、怎么改”。
    /// 支持：XML 声明、注释、CDATA、DOCTYPE（含内部子集）、处理指令、属性、实体、自闭合标签。
    /// </summary>
    public static class XmlParser
    {
        public static XmlNode Parse(string text)
        {
            return new Reader(text ?? "").Run();
        }

        /// <summary>把偏移换成行列（都从 1 开始）。</summary>
        public static void Locate(string text, int off, out int line, out int col)
        {
            line = 1; col = 1;
            if (text == null) return;
            if (off > text.Length) off = text.Length;
            for (int k = 0; k < off; k++)
            {
                if (text[k] == '\n') { line++; col = 1; }
                else if (text[k] == '\r') { /* \r\n 只算一次换行 */ }
                else col++;
            }
        }

        public static int CountAll(XmlNode n)
        {
            if (n == null) return 0;
            int c = 1;
            if (n.Attrs != null) for (int k = 0; k < n.Attrs.Count; k++) c += CountAll(n.Attrs[k]);
            if (n.Kids != null) for (int k = 0; k < n.Kids.Count; k++) c += CountAll(n.Kids[k]);
            return c;
        }

        // ---------------- 输出 ----------------
        public static string Pretty(XmlNode root, int indent)
        {
            if (root == null) return "";
            string unit = indent <= 1 ? "\t" : new string(' ', indent);
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(root.Decl)) sb.Append(root.Decl).Append('\n');
            Write(sb, root, unit, 0, true);
            return sb.ToString();
        }

        public static string Minify(XmlNode root)
        {
            if (root == null) return "";
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(root.Decl)) sb.Append(root.Decl);
            Write(sb, root, "", 0, false);
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, string unit, int depth)
        {
            for (int k = 0; k < depth; k++) sb.Append(unit);
        }

        static void Write(StringBuilder sb, XmlNode n, string unit, int depth, bool pretty)
        {
            sb.Append('<').Append(n.Key);
            for (int a = 0; a < n.Attrs.Count; a++)
            {
                var at = n.Attrs[a];
                sb.Append(' ').Append(at.Key).Append("=\"").Append(EscapeAttr(at.Value ?? "")).Append('"');
            }

            if (n.Kids.Count == 0) { sb.Append("/>"); return; }

            // 只有一个文本 / CDATA 子节点：写成单行 <a>text</a>
            if (n.Kids.Count == 1 && (n.Kids[0].Kind == XKind.Text || n.Kids[0].Kind == XKind.CData))
            {
                var only = n.Kids[0];
                sb.Append('>');
                AppendKid(sb, only);
                sb.Append("</").Append(n.Key).Append('>');
                return;
            }

            // 混合内容（文字里夹着子元素）：全部内联，避免加缩进改变语义
            bool mixed = false;
            for (int k = 0; k < n.Kids.Count; k++)
                if (n.Kids[k].Kind == XKind.Text && (n.Kids[k].Value ?? "").Trim().Length > 0) { mixed = true; break; }

            sb.Append('>');
            if (pretty && !mixed) sb.Append('\n');
            for (int k = 0; k < n.Kids.Count; k++)
            {
                var kid = n.Kids[k];
                if (kid.Kind == XKind.Elem && pretty && !mixed) Indent(sb, unit, depth + 1);
                AppendKid(sb, kid);
                if (pretty && !mixed) sb.Append('\n');
            }
            if (pretty && !mixed) Indent(sb, unit, depth);
            sb.Append("</").Append(n.Key).Append('>');
        }

        static void AppendKid(StringBuilder sb, XmlNode kid)
        {
            if (kid.Kind == XKind.Elem) Write(sb, kid, "", 0, false);
            else if (kid.Kind == XKind.CData) sb.Append("<![CDATA[").Append(kid.Value ?? "").Append("]]>");
            else sb.Append(EscapeText(kid.Value ?? ""));
        }

        public static string EscapeText(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            for (int k = 0; k < s.Length; k++)
            {
                char c = s[k];
                if (c == '&') sb.Append("&amp;");
                else if (c == '<') sb.Append("&lt;");
                else if (c == '>') sb.Append("&gt;");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static string EscapeAttr(string s)
        {
            var sb = new StringBuilder(s.Length + 8);
            for (int k = 0; k < s.Length; k++)
            {
                char c = s[k];
                if (c == '&') sb.Append("&amp;");
                else if (c == '<') sb.Append("&lt;");
                else if (c == '"') sb.Append("&quot;");
                else if (c == '\t') sb.Append("&#9;");
                else if (c == '\n') sb.Append("&#10;");
                else if (c == '\r') sb.Append("&#13;");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        // ---------------- 解析主体 ----------------
        class Reader
        {
            readonly string t;
            readonly int n;
            int i;

            public Reader(string s) { t = s; n = s.Length; }

            char C() { return i < n ? t[i] : '\0'; }
            char At(int k) { return k >= 0 && k < n ? t[k] : '\0'; }
            bool Eof() { return i >= n; }

            void Fail(string msg, int off, string hint)
            {
                throw new XmlParseException(msg, off, hint);
            }

            string Desc(char c)
            {
                if (c == '\0') return "文件结束";
                if (c == '\n') return "换行";
                if (c == '\r') return "回车";
                if (c == '\t') return "制表符";
                return "「" + c + "」";
            }

            void SkipWs()
            {
                while (i < n)
                {
                    char c = t[i];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') i++;
                    else break;
                }
            }

            public XmlNode Run()
            {
                if (n > 0 && t[0] == '\uFEFF') i = 1;   // 带 BOM 的文本直接跳过
                string decl = null;

                SkipWs();
                // 根元素之前只允许：声明、注释、DOCTYPE、处理指令
                while (true)
                {
                    if (i + 1 < n && t[i] == '<' && t[i + 1] == '?')
                    {
                        int st = i;
                        int end = t.IndexOf("?>", i + 2, StringComparison.Ordinal);
                        if (end < 0) Fail("处理指令没有以 ?> 结束", st, "检查 <? ... ?> 是否配对");
                        string pi = t.Substring(st + 2, end - st - 2).TrimStart();
                        if (pi.StartsWith("xml", StringComparison.OrdinalIgnoreCase) && decl == null)
                            decl = t.Substring(st, end + 2 - st);
                        i = end + 2;
                        SkipWs();
                        continue;
                    }
                    if (i + 4 <= n && string.CompareOrdinal(t, i, "<!--", 0, 4) == 0)
                    {
                        SkipComment(); SkipWs(); continue;
                    }
                    if (i + 9 <= n && string.CompareOrdinal(t, i, "<!DOCTYPE", 0, 9) == 0)
                    {
                        SkipDoctype(); SkipWs(); continue;
                    }
                    break;
                }

                if (Eof()) Fail("内容为空", 0, "先粘一段 XML 再校验");
                if (C() != '<') Fail("XML 必须以 < 开头的根元素开始，实际是 " + Desc(C()), i,
                                     "例如 <root>...</root>");
                if (i + 1 < n && (t[i + 1] == '/' || t[i + 1] == '?' || t[i + 1] == '!'))
                    Fail("这里不能出现 " + Desc(t[i + 1]) + "，缺少根元素", i, "XML 只能有一个根元素");

                var root = ReadElem();

                while (true)
                {
                    SkipWs();
                    if (Eof()) break;
                    if (i + 4 <= n && string.CompareOrdinal(t, i, "<!--", 0, 4) == 0) { SkipComment(); continue; }
                    if (i + 1 < n && t[i] == '<' && t[i + 1] == '?') { SkipPi(); continue; }
                    Fail("根元素之后还有多余内容 " + Desc(C()), i,
                         "XML 只能有一个根元素，检查是不是粘多了，或者根标签没闭合");
                }

                root.Decl = decl;
                return root;
            }

            void SkipComment()
            {
                int st = i;
                int end = t.IndexOf("-->", i + 4, StringComparison.Ordinal);
                if (end < 0) Fail("注释没有以 --> 结束", st, "检查 <!-- ... --> 是否配对");
                i = end + 3;
            }

            void SkipPi()
            {
                int st = i;
                int end = t.IndexOf("?>", i + 2, StringComparison.Ordinal);
                if (end < 0) Fail("处理指令没有以 ?> 结束", st, "检查 <? ... ?> 是否配对");
                i = end + 2;
            }

            void SkipDoctype()
            {
                int st = i;
                i += 9;
                int bracket = 0;
                while (i < n)
                {
                    char c = t[i];
                    if (c == '[') bracket++;
                    else if (c == ']') bracket--;
                    else if (c == '>' && bracket <= 0) { i++; return; }
                    i++;
                }
                Fail("DOCTYPE 没有闭合，缺少 >", st, "检查 <!DOCTYPE ...> 是否完整");
            }

            string ReadName()
            {
                int st = i;
                char c = C();
                if (!(char.IsLetter(c) || c == '_' || c == ':'))
                    Fail("标签名 / 属性名不合法，实际是 " + Desc(c), i, "名字要以字母、_ 或 : 开头");
                while (i < n)
                {
                    c = t[i];
                    if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == '.' || c == ':') i++;
                    else break;
                }
                return t.Substring(st, i - st);
            }

            XmlNode ReadElem()
            {
                int st = i;
                i++;                                   // <
                string name = ReadName();
                var node = new XmlNode { Kind = XKind.Elem, Key = name, Offset = st };

                // 属性
                while (true)
                {
                    SkipWs();
                    if (Eof()) Fail("元素 <" + name + "> 没有闭合，缺少 >", st, "检查标签是否写完整");
                    if (C() == '>') { i++; break; }
                    if (C() == '/' && At(i + 1) == '>') { i += 2; return node; }

                    string an = ReadName();
                    SkipWs();
                    if (C() != '=') Fail("属性 " + an + " 后面缺少 =", i, "写成 " + an + "=\"值\"");
                    i++;
                    SkipWs();
                    char q = C();
                    if (q != '"' && q != '\'')
                        Fail("属性 " + an + " 的值必须用引号包起来", i, "写成 " + an + "=\"值\"，单引号也可以");
                    i++;
                    int vs = i;
                    while (i < n && C() != q) i++;
                    if (Eof()) Fail("属性 " + an + " 的值没有闭合，缺少 " + q, vs, "补上结尾的引号");
                    string val = t.Substring(vs, i - vs);
                    i++;
                    node.Attrs.Add(new XmlNode
                    {
                        Kind = XKind.Attr,
                        Key = an,
                        Value = DecodeEntities(val, vs),
                        Offset = vs
                    });
                }

                // 内容
                var sb = new StringBuilder();
                while (true)
                {
                    if (Eof()) Fail("元素 <" + name + "> 没有闭合，缺少 </" + name + ">", st, "检查闭合标签是否漏写");

                    if (C() != '<') { sb.Append(C()); i++; continue; }

                    if (At(i + 1) == '/')
                    {
                        FlushText(sb, node);
                        int closeAt = i;
                        i += 2;
                        string cn = ReadName();
                        SkipWs();
                        if (C() != '>') Fail("闭合标签 </" + cn + "> 后面应该是 >", i, "检查闭合标签写法");
                        i++;
                        if (!string.Equals(cn, name, StringComparison.Ordinal))
                            Fail("闭合标签 </" + cn + "> 和开始标签 <" + name + "> 不匹配", closeAt,
                                 "标签名要一致，且 XML 区分大小写");
                        return node;
                    }

                    FlushText(sb, node);

                    if (i + 4 <= n && string.CompareOrdinal(t, i, "<!--", 0, 4) == 0) { SkipComment(); continue; }
                    if (i + 9 <= n && string.CompareOrdinal(t, i, "<![CDATA[", 0, 9) == 0)
                    {
                        int cs = i;
                        i += 9;
                        int ce = t.IndexOf("]]>", i, StringComparison.Ordinal);
                        if (ce < 0) Fail("CDATA 没有以 ]]> 结束", cs, "检查 <![CDATA[ ... ]]> 是否配对");
                        node.Kids.Add(new XmlNode { Kind = XKind.CData, Value = t.Substring(i, ce - i), Offset = cs });
                        i = ce + 3;
                        continue;
                    }
                    if (i + 1 < n && t[i + 1] == '?') { SkipPi(); continue; }
                    if (i + 2 < n && t[i + 1] == '!')
                        Fail("不支持的语法 <!" + Desc(At(i + 2)), i, "检查是不是漏写了 CDATA 或注释的标记");

                    node.Kids.Add(ReadElem());
                }
            }

            void FlushText(StringBuilder sb, XmlNode node)
            {
                if (sb.Length == 0) return;
                string raw = sb.ToString();
                sb.Length = 0;
                string val = DecodeEntities(raw, node.Offset);
                // 纯空白（元素之间的换行 / 缩进）不进树，避免多出一堆空文本节点
                if (val.Trim().Length == 0) return;
                node.Kids.Add(new XmlNode { Kind = XKind.Text, Value = val, Offset = node.Offset });
            }

            string DecodeEntities(string s, int baseOff)
            {
                if (s.IndexOf('&') < 0) return s;
                var sb = new StringBuilder();
                for (int k = 0; k < s.Length; k++)
                {
                    if (s[k] != '&') { sb.Append(s[k]); continue; }
                    int semi = s.IndexOf(';', k + 1);
                    if (semi < 0) Fail("实体引用缺少结尾的分号", baseOff + k, "写成 &amp; 这类形式");
                    string e = s.Substring(k + 1, semi - k - 1);
                    string v;
                    switch (e)
                    {
                        case "amp": v = "&"; break;
                        case "lt": v = "<"; break;
                        case "gt": v = ">"; break;
                        case "quot": v = "\""; break;
                        case "apos": v = "'"; break;
                        default:
                            int cp;
                            if (e.Length > 2 && e.StartsWith("#x", StringComparison.OrdinalIgnoreCase) &&
                                int.TryParse(e.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out cp) &&
                                cp > 0 && cp <= 0x10FFFF)
                            {
                                v = char.ConvertFromUtf32(cp);
                            }
                            else if (e.Length > 1 && e[0] == '#' &&
                                     int.TryParse(e.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out cp) &&
                                     cp > 0 && cp <= 0x10FFFF)
                            {
                                v = char.ConvertFromUtf32(cp);
                            }
                            else
                            {
                                Fail("未知的实体引用 &" + e + ";", baseOff + k,
                                     "XML 里 & 要写成 &amp;，< 要写成 &lt;");
                                return null;
                            }
                            break;
                    }
                    sb.Append(v);
                    k = semi;
                }
                return sb.ToString();
            }
        }
    }
}
