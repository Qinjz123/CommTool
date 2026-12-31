using System;
using System.IO;
using System.Text;

namespace CommTool
{
    /// <summary>
    /// 猜文件编码。通讯日志大多是无 BOM 的 UTF-8，直接按系统 ANSI(936) 读整篇都会变成
    /// 「鍦ㄧ嚎」这种乱码；反过来 GBK 日志按 UTF-8 读又是问号。
    /// 做法：先看 BOM；再按 NUL / 控制字符占比判断是不是二进制（WebView2、LevelDB 的 .log 就是）；
    /// 最后取几段样本按严格 UTF-8 试解码，能过就是 UTF-8，否则当 GBK。
    /// </summary>
    public static class TextEnc
    {
        /// <summary>严格 UTF-8：遇到非法字节抛 DecoderFallbackException，用来判定编码。</summary>
        public static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        /// <summary>宽松 UTF-8：非法字节变替换符，读二进制文件时用，至少让里面的中文能显示。</summary>
        public static readonly Encoding Utf8Loose = new UTF8Encoding(false, false);

        /// <summary>系统 ANSI，中文系统上就是 GBK(936)。</summary>
        public static readonly Encoding Gbk = Encoding.GetEncoding(936);

        const int Sample = 64 * 1024;

        public static Encoding Detect(string path)
        {
            bool binary;
            return Detect(path, out binary);
        }

        public static Encoding Detect(string path, out bool binary)
        {
            binary = false;
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read,
                                               FileShare.ReadWrite | FileShare.Delete))
                {
                    long len = fs.Length;
                    int cap = (int)Math.Min(Sample, len);
                    var head = new byte[cap];
                    int n = ReadFull(fs, head, 0, cap);

                    if (n >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF) return Utf8;
                    if (n >= 4 && head[0] == 0xFF && head[1] == 0xFE && head[2] == 0x00 && head[3] == 0x00) return Encoding.UTF32;
                    if (n >= 2 && head[0] == 0xFF && head[1] == 0xFE) return Encoding.Unicode;
                    if (n >= 2 && head[0] == 0xFE && head[1] == 0xFF) return Encoding.BigEndianUnicode;

                    if (Binary(head, n)) { binary = true; return Utf8Loose; }

                    int j = Judge(head, n);
                    if (j != 0) return j > 0 ? (Encoding)Utf8 : Gbk;   // 样本里有非 ASCII，已能定性

                    // 头部全是英文（日志常见），再抽中段和尾段看中文
                    if (len > cap)
                    {
                        var mid = new byte[cap];
                        fs.Seek(Math.Max(0, len / 2 - cap / 2), SeekOrigin.Begin);
                        int m = ReadFull(fs, mid, 0, cap);
                        if (Binary(mid, m)) { binary = true; return Utf8Loose; }
                        j = Judge(mid, m);
                        if (j != 0) return j > 0 ? (Encoding)Utf8 : Gbk;

                        if (len > cap * 2)
                        {
                            var tail = new byte[cap];
                            fs.Seek(Math.Max(0, len - cap), SeekOrigin.Begin);
                            int t = ReadFull(fs, tail, 0, cap);
                            if (Binary(tail, t)) { binary = true; return Utf8Loose; }
                            j = Judge(tail, t);
                            if (j != 0) return j > 0 ? (Encoding)Utf8 : Gbk;
                        }
                    }
                    return Utf8;   // 全 ASCII，两种编码结果一样
                }
            }
            catch { return Gbk; }
        }

        static int ReadFull(Stream s, byte[] buf, int off, int count)
        {
            int got = 0;
            while (got < count)
            {
                int r = s.Read(buf, off + got, count - got);
                if (r <= 0) break;
                got += r;
            }
            return got;
        }

        /// <summary>NUL 或成片的控制字符（不含 \t \r \n）说明是二进制文件。</summary>
        static bool Binary(byte[] b, int n)
        {
            if (n < 256) return false;
            int bad = 0;
            for (int i = 0; i < n; i++)
            {
                byte c = b[i];
                if (c == 0x00 || (c < 0x20 && c != 0x09 && c != 0x0A && c != 0x0D)) bad++;
            }
            return bad * 100 / n >= 3;
        }

        /// <summary>1 = 合法 UTF-8 且含非 ASCII；0 = 纯 ASCII（定不了）；-1 = 不是 UTF-8。</summary>
        static int Judge(byte[] b, int n)
        {
            if (n <= 0) return 0;

            bool ascii = true;
            for (int i = 0; i < n; i++)
                if (b[i] >= 0x80) { ascii = false; break; }
            if (ascii) return 0;

            // 样本可能正好切在多字节字符中间，末尾那半个字符先剔掉再判定
            int cut = 0;
            while (cut < 3 && n - cut - 1 >= 0 && (b[n - cut - 1] & 0xC0) == 0x80) cut++;
            int last = b[n - cut - 1];
            int need = (last & 0x80) == 0 ? 1
                     : (last & 0xE0) == 0xC0 ? 2
                     : (last & 0xF0) == 0xE0 ? 3
                     : (last & 0xF8) == 0xF0 ? 4 : -1;
            if (need < 0) return -1;
            if (cut + 1 < need) n -= cut + 1;

            try { Utf8.GetString(b, 0, n); return 1; }
            catch (DecoderFallbackException) { return -1; }
            catch { return -1; }
        }

        /// <summary>
        /// 二进制文件按行读出来会夹着大量控制字符，显示成一片方块。这里把控制字符、
        /// 替换符（非法字节）和私用区字符统一压成一个中点，中文和英文原样保留。
        /// </summary>
        public static string Clean(string s, int maxLen)
        {
            if (s == null) return "";
            if (s.Length > maxLen) s = s.Substring(0, maxLen) + "…";

            StringBuilder sb = null;
            bool gap = false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 0x20 && c != 0x7F && (c < 0x80 || c > 0x9F)
                           && c != '\uFFFD' && (c < 0xE000 || c > 0xF8FF));
                if (ok)
                {
                    gap = false;
                    if (sb != null) sb.Append(c);
                }
                else
                {
                    if (sb == null) { sb = new StringBuilder(s.Length); sb.Append(s, 0, i); }
                    if (!gap) { sb.Append('·'); gap = true; }
                }
            }
            return sb == null ? s : sb.ToString();
        }
    }
}
