using System;
using System.Text;

namespace CommTool
{
    /// <summary>
    /// 字符集下拉，选项与老程序（FrmComm / FrmTCP 的 comboBox6）完全一致：
    ///     Default / Ascii / UTF8 / Big / Unicode / UTF7 / UTF32 / HEX
    /// 各项对应的 Encoding 也照抄老程序 GetEncoding()。
    ///
    /// HEX 不是编码，是「按十六进制显示收到的字节」（BitConverter.ToString，形如 01-0A-FF）；
    /// 老程序里发送侧对 HEX 不做特殊处理，这里保持一致。
    /// </summary>
    static class Charsets
    {
        public static readonly string[] Names = new string[]
        {
            "Default", "Ascii", "UTF8", "Big", "Unicode", "UTF7", "UTF32", "HEX"
        };

        public static bool IsHex(string name)
        {
            return string.Equals((name ?? "").Trim(), "HEX", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>把旧版本存过的值（ASCII / UTF-8 / GB2312）归一到新列表里的写法</summary>
        public static string Norm(string name)
        {
            switch ((name ?? "").Trim())
            {
                case "Ascii": case "ASCII": return "Ascii";
                case "UTF8": case "UTF-8": return "UTF8";
                case "Big": return "Big";
                case "Unicode": return "Unicode";
                case "UTF7": return "UTF7";
                case "UTF32": return "UTF32";
                case "HEX": return "HEX";
                // GB2312 老程序也没有这一档，落回 Default
                default: return "Default";
            }
        }

        public static Encoding Of(string name)
        {
            switch ((name ?? "").Trim())
            {
                case "Ascii": case "ASCII": return Encoding.ASCII;
                case "UTF8": case "UTF-8": return Encoding.UTF8;
                case "Big": return Encoding.BigEndianUnicode;
                case "Unicode": return Encoding.Unicode;
                case "UTF7": return Encoding.UTF7;
                case "UTF32": return Encoding.UTF32;
                case "GB2312":
                    try { return Encoding.GetEncoding("GB2312"); } catch { return Encoding.Default; }
                default: return Encoding.Default;   // Default / HEX 都用系统默认编码
            }
        }

        /// <summary>收到的字节转成日志文字：HEX 走十六进制，其余按编码解码并把控制字符标成 &lt;ENQ&gt; 之类</summary>
        public static string Show(byte[] buf, int len, string name)
        {
            if (buf == null || len <= 0) return "";
            if (IsHex(name)) return BitConverter.ToString(buf, 0, len);
            return Ascii.ToDisplay(Of(name).GetString(buf, 0, len));
        }
    }
}
