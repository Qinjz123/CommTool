using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Media.Imaging;

namespace CommTool
{
    /// <summary>识别出来的一行文字，带原图中的坐标（像素）。</summary>
    public class OcrLine
    {
        public int X, Y, W, H;
        public string Text = "";
        public int Center { get { return Y + H / 2; } }
    }

    public class OcrOutcome
    {
        public bool Ok;
        public string Error = "";
        public int Ms;
        public int PxW, PxH;
        public string Lang = "";
        public List<OcrLine> Lines = new List<OcrLine>();
    }

    /// <summary>
    /// 调 Windows 自带的 OCR（Windows.Media.Ocr）。
    /// .NET 4.5 + 命令行编译直连 winmd 太绕，这里走一条稳路：
    /// 把内嵌的 ocr.ps1 落到临时目录，起一个隐藏的 PowerShell 进程跑识别，
    /// 结果写成 UTF-8 文本再读回来。单张图约 0.5~1.2 秒。
    /// </summary>
    static class OcrApi
    {
        static string _dir;
        static string[] _langs;
        static string _langErr;
        static bool _langDone;

        static string Dir()
        {
            if (_dir == null)
            {
                _dir = Path.Combine(Path.GetTempPath(), "CommTool_ocr");
                try { if (!Directory.Exists(_dir)) Directory.CreateDirectory(_dir); }
                catch { _dir = Path.GetTempPath(); }
            }
            return _dir;
        }

        static string PsExe()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                                @"WindowsPowerShell\v1.0\powershell.exe");
        }

        static readonly object _gate = new object();

        /// <summary>把内嵌的脚本释放到临时目录，返回路径。</summary>
        static string Script()
        {
            lock (_gate)
            {
                string path = Path.Combine(Dir(), "ocr.ps1");
                try
                {
                    var asm = Assembly.GetExecutingAssembly();
                    string res = null;
                    foreach (string n in asm.GetManifestResourceNames())
                        if (n == "ocr.ps1" || n.EndsWith(".ocr.ps1", StringComparison.OrdinalIgnoreCase)) { res = n; break; }
                    if (res == null) return null;

                    using (var s = asm.GetManifestResourceStream(res))
                    {
                        if (s == null) return null;
                        var ms = new MemoryStream();
                        s.CopyTo(ms);
                        byte[] data = ms.ToArray();

                        // 已经是最新内容就不再重写
                        if (File.Exists(path))
                        {
                            var old = File.ReadAllBytes(path);
                            if (old.Length == data.Length) return path;
                        }
                        File.WriteAllBytes(path, data);
                    }
                    return path;
                }
                catch { return null; }
            }
        }

        /// <summary>跑一次 PowerShell，返回退出码。输出必须异步读，否则重定向缓冲一满就死锁。</summary>
        static int RunPs(string args, int timeoutMs, out string stderr)
        {
            stderr = "";
            var psi = new ProcessStartInfo(PsExe(), args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.WindowStyle = ProcessWindowStyle.Hidden;

            try
            {
                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    p.Start();
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    var errTask = p.StandardError.ReadToEndAsync();

                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        try { p.WaitForExit(2000); } catch { }
                        stderr = "识别超时（超过 " + (timeoutMs / 1000) + " 秒）";
                        return -1;
                    }

                    string o = "", e = "";
                    try { o = outTask.Result ?? ""; } catch { }
                    try { e = errTask.Result ?? ""; } catch { }

                    stderr = e.Trim().Length > 0 ? e.Trim() : o.Trim();
                    return p.ExitCode;
                }
            }
            catch (Exception ex)
            {
                stderr = ex.Message;
                return -1;
            }
        }

        static string Quote(string s)
        {
            return "\"" + s.Replace("\"", "\\\"") + "\"";
        }

        /// <summary>系统装了哪些识别语言（结果缓存，页面里反复用）。</summary>
        public static string[] Languages(out string error)
        {
            if (_langDone) { error = _langErr; return _langs; }
            _langDone = true;
            _langs = new string[0];

            string script = Script();
            if (script == null) { _langErr = "内置的识别脚本缺失"; error = _langErr; return _langs; }

            string outp = Path.Combine(Dir(), "langs.txt");
            string err;
            int code = RunPs("-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden " +
                             "-File " + Quote(script) + " -Mode langs -Out " + Quote(outp), 20000, out err);
            if (code != 0 || !File.Exists(outp))
            {
                _langErr = string.IsNullOrEmpty(err) ? "调用系统 OCR 失败" : err;
                error = _langErr;
                return _langs;
            }

            var list = new List<string>();
            try
            {
                foreach (string raw in File.ReadAllLines(outp, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int bar = line.IndexOf('|');
                    if (bar > 0) list.Add(line.Substring(0, bar));
                }
            }
            catch (Exception ex) { _langErr = ex.Message; }
            try { File.Delete(outp); } catch { }

            _langs = list.ToArray();
            if (_langs.Length == 0) _langErr = "系统没有装任何 OCR 识别语言包";
            error = _langErr;
            return _langs;
        }

        /// <summary>识别一张图。lang 为空时交给系统按用户语言挑。</summary>
        public static OcrOutcome Recognize(BitmapSource src, string lang, int timeoutMs)
        {
            var r = new OcrOutcome();
            if (src == null) { r.Error = "没有图片"; return r; }

            string script = Script();
            if (script == null) { r.Error = "内置的识别脚本缺失"; return r; }

            string id = Guid.NewGuid().ToString("N").Substring(0, 8);
            string png = Path.Combine(Dir(), "in_" + id + ".png");
            string outp = Path.Combine(Dir(), "out_" + id + ".txt");

            try
            {
                // 引擎上限 10000px，超了先等比缩下来
                BitmapSource use = src;
                int max = Math.Max(src.PixelWidth, src.PixelHeight);
                if (max > 9900)
                {
                    double k = 9900.0 / max;
                    var tb = new TransformedBitmap(src, new System.Windows.Media.ScaleTransform(k, k));
                    tb.Freeze();
                    use = tb;
                }

                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(use));
                using (var fs = File.Create(png)) enc.Save(fs);

                string err;
                string args = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden " +
                              "-File " + Quote(script) + " -Mode ocr -In " + Quote(png) + " -Out " + Quote(outp);
                if (!string.IsNullOrEmpty(lang)) args += " -Lang " + Quote(lang);

                long t0 = Environment.TickCount;
                int code = RunPs(args, timeoutMs, out err);
                long wall = Environment.TickCount - t0;

                if (!File.Exists(outp))
                {
                    r.Error = string.IsNullOrEmpty(err) ? "识别失败" : err;
                    return r;
                }

                var lines = new List<OcrLine>();
                foreach (string raw in File.ReadAllLines(outp, Encoding.UTF8))
                {
                    string line = raw;
                    if (line.StartsWith("#meta"))
                    {
                        ParseMeta(line, r);
                        continue;
                    }
                    if (line.StartsWith("#error"))
                    {
                        r.Error = line.Substring(6).Trim();
                        continue;
                    }
                    int bar = line.IndexOf('|');
                    if (bar < 0) continue;

                    string[] xy = line.Substring(0, bar).Split(',');
                    if (xy.Length < 4) continue;

                    var l = new OcrLine { Text = line.Substring(bar + 1) };
                    int.TryParse(xy[0], out l.X);
                    int.TryParse(xy[1], out l.Y);
                    int.TryParse(xy[2], out l.W);
                    int.TryParse(xy[3], out l.H);
                    if (l.Text.Trim().Length > 0) lines.Add(l);
                }

                if (r.Error.Length > 0 && lines.Count == 0) return r;

                r.Lines = lines;
                r.Ok = true;
                if (r.Ms <= 0) r.Ms = (int)wall;
                return r;
            }
            catch (Exception ex)
            {
                r.Error = ex.Message;
                return r;
            }
            finally
            {
                try { if (File.Exists(png)) File.Delete(png); } catch { }
                try { if (File.Exists(outp)) File.Delete(outp); } catch { }
            }
        }

        static void ParseMeta(string line, OcrOutcome r)
        {
            string[] parts = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string p in parts)
            {
                int eq = p.IndexOf('=');
                if (eq <= 0) continue;
                string k = p.Substring(0, eq), v = p.Substring(eq + 1);
                if (k == "ms") int.TryParse(v, out r.Ms);
                else if (k == "lang") r.Lang = v;
                else if (k == "px")
                {
                    string[] wh = v.Split('x');
                    if (wh.Length == 2) { int.TryParse(wh[0], out r.PxW); int.TryParse(wh[1], out r.PxH); }
                }
            }
        }

        // ================= 文本整理 =================

        /// <summary>把识别出的行拼成可读文本：同一视觉行合并、中文之间去空格。</summary>
        public static string BuildText(List<OcrLine> lines, bool mergeCjk, bool fullWidth)
        {
            if (lines == null || lines.Count == 0) return "";

            var sorted = new List<OcrLine>(lines);
            sorted.Sort(delegate(OcrLine a, OcrLine b) { return a.Center.CompareTo(b.Center); });

            var groups = new List<List<OcrLine>>();
            foreach (OcrLine l in sorted)
            {
                bool placed = false;
                foreach (var g in groups)
                {
                    OcrLine f = g[g.Count - 1];
                    int h = Math.Max(8, Math.Max(f.H, l.H));
                    if (Math.Abs(l.Center - f.Center) <= h * 0.5) { g.Add(l); placed = true; break; }
                }
                if (!placed) groups.Add(new List<OcrLine> { l });
            }

            var rows = new List<string>();
            foreach (var g in groups)
            {
                g.Sort(delegate(OcrLine a, OcrLine b) { return a.X.CompareTo(b.X); });

                // 拿字高当尺子：等宽字体里一个空格差不多半个字高，
                // 字符之间几乎贴在一起，按这个比例分得开。
                var hs = new List<int>();
                foreach (OcrLine w in g) if (w.H > 0) hs.Add(w.H);
                hs.Sort();
                int ch = hs.Count > 0 ? hs[hs.Count / 2] : 12;
                if (ch < 6) ch = 12;

                var sb = new StringBuilder();
                int prevRight = int.MinValue, prevLen = 0;
                foreach (OcrLine l in g)
                {
                    string t = l.Text.Trim();
                    if (t.Length == 0) continue;

                    if (sb.Length > 0)
                    {
                        int gap = l.X - prevRight;
                        char a = sb[sb.Length - 1], b = t[0];
                        bool aC = IsCjk(a), bC = IsCjk(b);

                        if (IsPunct(a) || IsPunct(b))
                        {
                            // 15:42、a-b、x/y 这类，符号跟前后是贴着的
                        }
                        else if (aC && bC)
                        {
                            // 汉字之间不加空格
                        }
                        else if (aC || bC)
                        {
                            // 中英文交界补一个空格
                            sb.Append(' ');
                        }
                        else if (!(prevLen == 1 && t.Length == 1) && gap > Math.Max(3, ch * 0.35))
                        {
                            // 两边都是多字符的词、中间又真留着空当，才算空格
                            sb.Append(' ');
                        }
                    }

                    sb.Append(t);
                    prevRight = l.X + l.W;
                    prevLen = t.Length;
                }

                string s = sb.ToString();
                if (mergeCjk) s = JoinCjk(s);
                if (fullWidth) s = HalfWidth(s);
                rows.Add(s.TrimEnd());
            }

            // group 顺序是按首次出现排的，重新按纵坐标排一遍
            return string.Join("\n", rows.ToArray());
        }

        /// <summary>汉字之间的空格删掉，中英之间保留。</summary>
        static string JoinCjk(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == ' ' && sb.Length > 0 && i + 1 < s.Length)
                {
                    char a = sb[sb.Length - 1], b = s[i + 1];
                    if (IsCjk(a) && IsCjk(b)) continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        static bool IsCjk(char c)
        {
            return (c >= 0x4E00 && c <= 0x9FFF)
                || (c >= 0x3400 && c <= 0x4DBF)
                || (c >= 0x3000 && c <= 0x303F)
                || (c >= 0xFF01 && c <= 0xFF60);
        }

        /// <summary>这几种符号跟前后内容应该是贴着的（15:42、a-b、x/y、全角冒号逗号）。</summary>
        static bool IsPunct(char c)
        {
            return ":;,.-—–_/\\|<>+=*%&@#!?$^~'\"".IndexOf(c) >= 0
                || "：；，。、！？…（）【】《》“”‘’".IndexOf(c) >= 0;
        }

        /// <summary>全角数字/字母转半角（中文标点不动）。</summary>
        static string HalfWidth(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c >= 0xFF10 && c <= 0xFF19) sb.Append((char)(c - 0xFEE0));
                else if (c >= 0xFF21 && c <= 0xFF3A) sb.Append((char)(c - 0xFEE0));
                else if (c >= 0xFF41 && c <= 0xFF5A) sb.Append((char)(c - 0xFEE0));
                else if (c == '\u3000') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }
    }
}
