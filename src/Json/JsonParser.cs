using System;
using System.Collections.Generic;
using System.Text;

namespace CommTool
{
    public enum JKind { Obj, Arr, Str, Num, Bool, Null }

    /// <summary>解析出来的一棵 JSON 树。数字保留原文，避免转 double 掉精度。</summary>
    public class JsonNode
    {
        /// <summary>对象成员名；数组元素和根节点为 null</summary>
        public string Key;
        public JKind Kind;
        /// <summary>Str 是解出来的字符串；Num 是数字原文；Bool / Null 是字面量</summary>
        public string Value;
        public List<JsonNode> Kids;
        /// <summary>在原文里的起始偏移，报错定位用</summary>
        public int Offset;

        public bool IsContainer { get { return Kind == JKind.Obj || Kind == JKind.Arr; } }
        public int Count { get { return Kids == null ? 0 : Kids.Count; } }

        public JsonNode() { Kids = new List<JsonNode>(); }
    }

    public class JsonParseException : Exception
    {
        public int Offset { get; private set; }
        public string Hint { get; private set; }

        public JsonParseException(string msg, int off, string hint)
            : base(msg)
        {
            Offset = off;
            Hint = hint ?? "";
        }
    }

    /// <summary>
    /// 手写的递归下降解析器。不用 JavaScriptSerializer 是因为它报错只说“位置 37”
    /// 这类无用信息，而这里要告诉用户“第几行第几列、应该是什么”。
    /// </summary>
    public static class JsonParser
    {
        public static JsonNode Parse(string text)
        {
            var p = new Reader(text ?? "");
            return p.Run();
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

        public static int CountAll(JsonNode n)
        {
            if (n == null) return 0;
            int c = 1;
            if (n.Kids != null) for (int k = 0; k < n.Kids.Count; k++) c += CountAll(n.Kids[k]);
            return c;
        }

        // ---------------- 输出 ----------------
        public static string Pretty(JsonNode root, int indent)
        {
            if (root == null) return "";
            string unit = indent <= 1 ? "\t" : new string(' ', indent);
            var sb = new StringBuilder();
            Write(sb, root, unit, 0, true);
            return sb.ToString();
        }

        public static string Minify(JsonNode root)
        {
            if (root == null) return "";
            var sb = new StringBuilder();
            Write(sb, root, "", 0, false);
            return sb.ToString();
        }

        static void Indent(StringBuilder sb, string unit, int depth)
        {
            for (int k = 0; k < depth; k++) sb.Append(unit);
        }

        static void Write(StringBuilder sb, JsonNode n, string unit, int depth, bool pretty)
        {
            switch (n.Kind)
            {
                case JKind.Obj:
                    if (n.Count == 0) { sb.Append("{}"); return; }
                    sb.Append('{');
                    if (pretty) sb.Append('\n');
                    for (int k = 0; k < n.Count; k++)
                    {
                        if (pretty) Indent(sb, unit, depth + 1);
                        sb.Append(Quote(n.Kids[k].Key)).Append(':');
                        if (pretty) sb.Append(' ');
                        Write(sb, n.Kids[k], unit, depth + 1, pretty);
                        if (k < n.Count - 1) sb.Append(',');
                        if (pretty) sb.Append('\n');
                    }
                    if (pretty) Indent(sb, unit, depth);
                    sb.Append('}');
                    return;

                case JKind.Arr:
                    if (n.Count == 0) { sb.Append("[]"); return; }
                    sb.Append('[');
                    if (pretty) sb.Append('\n');
                    for (int k = 0; k < n.Count; k++)
                    {
                        if (pretty) Indent(sb, unit, depth + 1);
                        Write(sb, n.Kids[k], unit, depth + 1, pretty);
                        if (k < n.Count - 1) sb.Append(',');
                        if (pretty) sb.Append('\n');
                    }
                    if (pretty) Indent(sb, unit, depth);
                    sb.Append(']');
                    return;

                case JKind.Str:
                    sb.Append(Quote(n.Value));
                    return;

                case JKind.Num:
                    sb.Append(n.Value);
                    return;

                case JKind.Bool:
                    sb.Append(n.Value == "true" ? "true" : "false");
                    return;

                default:
                    sb.Append("null");
                    return;
            }
        }

        /// <summary>把字符串包成 JSON 字面量（转义引号、反斜杠、控制字符）。</summary>
        public static string Quote(string s)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            for (int k = 0; k < s.Length; k++)
            {
                char c = s[k];
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < ' ') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        // ---------------- 解析主体 ----------------
        class Reader
        {
            readonly string t;
            int i;
            readonly int n;

            public Reader(string s) { t = s; n = s.Length; }

            char C() { return i < n ? t[i] : '\0'; }
            char At(int k) { return k < n ? t[k] : '\0'; }
            bool Eof() { return i >= n; }
            static bool Digit(char c) { return c >= '0' && c <= '9'; }

            void Fail(string msg, int off, string hint)
            {
                throw new JsonParseException(msg, off, hint);
            }

            string Desc(char c)
            {
                if (c == '\0') return "文件结束";
                if (c == '\n') return "换行";
                if (c == '\r') return "回车";
                if (c == '\t') return "制表符";
                return "「" + c + "」";
            }

            void Skip()
            {
                while (i < n)
                {
                    char c = t[i];
                    if (c == ' ' || c == '\t' || c == '\r' || c == '\n') { i++; continue; }
                    if (c == '/' && At(i + 1) == '/') Fail("JSON 不支持注释", i, "去掉 // 注释，或改用标准 JSON");
                    if (c == '/' && At(i + 1) == '*') Fail("JSON 不支持注释", i, "去掉 /* */ 注释，或改用标准 JSON");
                    break;
                }
            }

            public JsonNode Run()
            {
                if (n > 0 && t[0] == '\uFEFF') i = 1;   // 带 BOM 的文本直接跳过
                Skip();
                if (Eof()) Fail("内容为空", 0, "先粘一段 JSON 再校验");
                var root = ReadValue();
                Skip();
                if (!Eof()) Fail("JSON 结束之后还有多余内容 " + Desc(C()), i, "检查是不是粘多了，或者少了外层的括号");
                return root;
            }

            JsonNode ReadValue()
            {
                Skip();
                if (Eof()) Fail("这里需要一个值，但内容已经结束", i, "检查括号是否配对");
                char c = C();
                if (c == '{') return ReadObject();
                if (c == '[') return ReadArray();
                if (c == '"')
                {
                    int start = i;
                    return new JsonNode { Kind = JKind.Str, Value = ReadString(), Offset = start };
                }
                if (c == '\'') Fail("字符串必须用双引号", i, "单引号不是合法 JSON");
                if (c == '-' || Digit(c)) return ReadNumber();
                if (i + 4 <= n && string.CompareOrdinal(t, i, "true", 0, 4) == 0)
                {
                    i += 4; return new JsonNode { Kind = JKind.Bool, Value = "true", Offset = i - 4 };
                }
                if (i + 5 <= n && string.CompareOrdinal(t, i, "false", 0, 5) == 0)
                {
                    i += 5; return new JsonNode { Kind = JKind.Bool, Value = "false", Offset = i - 5 };
                }
                if (i + 4 <= n && string.CompareOrdinal(t, i, "null", 0, 4) == 0)
                {
                    i += 4; return new JsonNode { Kind = JKind.Null, Value = "null", Offset = i - 4 };
                }
                if (i + 3 <= n && string.CompareOrdinal(t, i, "NaN", 0, 3) == 0) Fail("JSON 不支持 NaN", i, "用 null 代替 NaN");
                if (i + 9 <= n && string.CompareOrdinal(t, i, "undefined", 0, 9) == 0) Fail("JSON 不支持 undefined", i, "用 null 代替");
                Fail("这里需要一个值，实际是 " + Desc(c), i,
                     "值只能是 对象 / 数组 / 字符串 / 数字 / true / false / null");
                return null;
            }

            string ReadString()
            {
                int start = i;
                i++;                                  // 跳过开头的引号
                var sb = new StringBuilder();
                while (true)
                {
                    if (Eof()) Fail("字符串没有闭合，缺少结尾的双引号", start, "检查是不是漏了 \"");
                    char c = t[i];
                    if (c == '"') { i++; return sb.ToString(); }
                    if (c == '\n' || c == '\r') Fail("字符串没有闭合，缺少结尾的双引号", i, "字符串不能跨行，换行要写成 \\n");
                    if (c == '\\')
                    {
                        int esc = i;
                        char e = At(i + 1);
                        i += 2;
                        switch (e)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (i + 4 > n) Fail("\\u 后面要跟 4 位十六进制数", esc, "例如 \\u4e2d");
                                int code = 0;
                                for (int k = 0; k < 4; k++)
                                {
                                    char h = t[i + k];
                                    int v;
                                    if (h >= '0' && h <= '9') v = h - '0';
                                    else if (h >= 'a' && h <= 'f') v = h - 'a' + 10;
                                    else if (h >= 'A' && h <= 'F') v = h - 'A' + 10;
                                    else { v = -1; }
                                    if (v < 0) Fail("\\u 后面要跟 4 位十六进制数", esc, "例如 \\u4e2d");
                                    code = code * 16 + v;
                                }
                                sb.Append((char)code);
                                i += 4;
                                break;
                            default:
                                Fail("非法的转义字符 \\" + (e == '\0' ? "（结尾）" : e.ToString()), esc,
                                     "合法转义只有 \\\" \\\\ \\/ \\b \\f \\n \\r \\t \\uXXXX");
                                break;
                        }
                        continue;
                    }
                    if (c < ' ') Fail("字符串里不能直接放控制字符（字符码 " + (int)c + "）", i, "改用 \\n \\t 这类转义");
                    sb.Append(c);
                    i++;
                }
            }

            JsonNode ReadNumber()
            {
                int start = i;
                var node = new JsonNode { Kind = JKind.Num };
                if (C() == '-') i++;
                if (C() == '0')
                {
                    i++;
                    if (Digit(C())) Fail("数字不能有多余的前导 0", start, "0123 要写成 123");
                }
                else if (Digit(C()))
                {
                    while (Digit(C())) i++;
                }
                else
                {
                    Fail("数字格式不正确，负号后面应该是数字", i, null);
                }
                if (C() == '.')
                {
                    i++;
                    if (!Digit(C())) Fail("小数点后面必须有数字", i, "例如 3.14");
                    while (Digit(C())) i++;
                }
                if (C() == 'e' || C() == 'E')
                {
                    i++;
                    if (C() == '+' || C() == '-') i++;
                    if (!Digit(C())) Fail("科学计数法的指数部分必须有数字", i, "例如 1e5 / 1.2e-3");
                    while (Digit(C())) i++;
                }
                if (C() == '.' || Digit(C())) Fail("数字格式不正确，可能少了一个逗号", i, "两个值之间要用逗号隔开");
                node.Value = t.Substring(start, i - start);
                node.Offset = start;
                return node;
            }

            JsonNode ReadObject()
            {
                int start = i;
                i++;                                            // {
                var node = new JsonNode { Kind = JKind.Obj, Offset = start };
                Skip();
                if (C() == '}') { i++; return node; }
                while (true)
                {
                    Skip();
                    if (Eof()) Fail("对象没有闭合，缺少 }", start, "检查括号是否配对");
                    char c = C();
                    if (c == '}') Fail("对象里多了一个逗号，最后一个成员后面不能再有 ,", i, "去掉多余的逗号");
                    if (c != '"')
                    {
                        if (c == '\'') Fail("对象的键必须用双引号", i, "单引号不是合法 JSON");
                        Fail("对象的键必须是双引号字符串，实际是 " + Desc(c), i, null);
                    }
                    string key = ReadString();
                    Skip();
                    if (C() != ':') Fail("键和值之间要用冒号隔开", i, "写成 \"键\": 值");
                    i++;                                        // :
                    var v = ReadValue();
                    v.Key = key;
                    node.Kids.Add(v);
                    Skip();
                    if (C() == ',') { i++; continue; }
                    if (C() == '}') { i++; return node; }
                    if (Eof()) Fail("对象没有闭合，缺少 }", start, "检查括号是否配对");
                    Fail("成员之间缺少逗号，这里应该是 , 或 }，实际是 " + Desc(C()), i, "两个成员之间必须有逗号");
                }
            }

            JsonNode ReadArray()
            {
                int start = i;
                i++;                                            // [
                var node = new JsonNode { Kind = JKind.Arr, Offset = start };
                Skip();
                if (C() == ']') { i++; return node; }
                while (true)
                {
                    Skip();
                    if (Eof()) Fail("数组没有闭合，缺少 ]", start, "检查括号是否配对");
                    if (C() == ']') Fail("数组里多了一个逗号，最后一个元素后面不能再有 ,", i, "去掉多余的逗号");
                    node.Kids.Add(ReadValue());
                    Skip();
                    if (C() == ',') { i++; continue; }
                    if (C() == ']') { i++; return node; }
                    if (Eof()) Fail("数组没有闭合，缺少 ]", start, "检查括号是否配对");
                    Fail("元素之间缺少逗号，这里应该是 , 或 ]，实际是 " + Desc(C()), i, "两个元素之间必须有逗号");
                }
            }
        }
    }
}
