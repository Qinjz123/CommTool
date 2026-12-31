using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Text;

namespace CommTool
{
    /// <summary>
    /// 调 Windows 自带的 PDF 渲染器（Windows.Data.Pdf）。
    /// 和 OCR 一样：内嵌的 pdf.ps1 落到临时目录，起隐藏 PowerShell 渲染成 PNG，
    /// 不引入任何 dll，保持单 exe。仅 Windows 10 10240+ 可用，其它系统 Supported=false。
    /// </summary>
    static class PdfApi
    {
        public static bool Supported { get { return OsInfo.CanRenderPdf; } }

        static string _dir;

        static string Dir()
        {
            if (_dir == null)
            {
                _dir = Path.Combine(Path.GetTempPath(), "CommTool_pdf");
                try { if (!Directory.Exists(_dir)) Directory.CreateDirectory(_dir); }
                catch { _dir = Path.GetTempPath(); }
            }
            return _dir;
        }

        public static string WorkDir()
        {
            return Dir();
        }

        static string PsExe()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                                @"WindowsPowerShell\v1.0\powershell.exe");
        }

        static readonly object _gate = new object();

        static string Script()
        {
            lock (_gate)
            {
                string path = Path.Combine(Dir(), "pdf.ps1");
                try
                {
                    var asm = Assembly.GetExecutingAssembly();
                    string res = null;
                    foreach (string n in asm.GetManifestResourceNames())
                        if (n == "pdf.ps1" || n.EndsWith(".pdf.ps1", StringComparison.OrdinalIgnoreCase)) { res = n; break; }
                    if (res == null) return null;

                    using (var s = asm.GetManifestResourceStream(res))
                    {
                        if (s == null) return null;
                        var ms = new MemoryStream();
                        s.CopyTo(ms);
                        byte[] data = ms.ToArray();
                        bool same = false;
                        if (File.Exists(path))
                        {
                            var old = File.ReadAllBytes(path);
                            if (old.Length == data.Length)
                            {
                                same = true;
                                for (int i = 0; i < data.Length; i++) if (old[i] != data[i]) { same = false; break; }
                            }
                        }
                        if (!same) File.WriteAllBytes(path, data);
                    }
                    return path;
                }
                catch { return null; }
            }
        }

        static int RunPs(string args, int timeoutMs, out string stdout, out string stderr)
        {
            stdout = ""; stderr = "";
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
                        stderr = "渲染超时（超过 " + (timeoutMs / 1000) + " 秒）";
                        return -1;
                    }
                    try { stdout = outTask.Result ?? ""; } catch { }
                    try { stderr = errTask.Result ?? ""; } catch { }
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

        /// <summary>
        /// 把 PDF 的指定页渲染成 PNG，存到 outDir（文件名 prefix_0001.png ...）。
        /// pages 为 1 起始页码，空表示全部；maxWidth &gt; 0 时按该宽度等比渲染（缩略图），否则按 DPI。
        /// </summary>
        public static bool Render(string pdfPath, List<int> pages, int dpi, int maxWidth, string outDir, string prefix,
                                  int timeoutMs, out string err, out Dictionary<int, int[]> sizes)
        {
            err = "";
            sizes = new Dictionary<int, int[]>();
            string script = Script();
            if (script == null) { err = "内置的 PDF 渲染脚本缺失"; return false; }
            if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);

            string spec = "all";
            if (pages != null && pages.Count > 0)
            {
                var sb = new StringBuilder();
                for (int i = 0; i < pages.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(pages[i].ToString());
                }
                spec = sb.ToString();
            }

            string args = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File " + Quote(script)
                + " -In " + Quote(pdfPath) + " -OutDir " + Quote(outDir) + " -Pages " + Quote(spec)
                + " -Dpi " + dpi.ToString() + " -MaxW " + maxWidth.ToString() + " -Prefix " + Quote(prefix);

            string o, e;
            int code = RunPs(args, timeoutMs, out o, out e);

            string errLine = "";
            foreach (string raw in (o ?? "").Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.StartsWith("OK|"))
                {
                    string[] ps = line.Split('|');
                    int pn, pw = 0, ph = 0;
                    if (ps.Length >= 4 && int.TryParse(ps[1], out pn))
                    {
                        int.TryParse(ps[2], out pw);
                        int.TryParse(ps[3], out ph);
                        string fp = Path.Combine(outDir, prefix + "_" + pn.ToString("0000") + ".png");
                        if (File.Exists(fp)) sizes[pn] = new int[] { pw, ph };
                    }
                }
                else if (line.StartsWith("ERR|"))
                {
                    errLine = line.Substring(4).Trim();
                }
            }

            if (sizes.Count == 0)
            {
                if (errLine.Length > 0) err = errLine;
                else if (e != null && e.Trim().Length > 0) err = e.Trim();
                else err = "渲染失败（退出码 " + code + "）";
                return false;
            }
            return true;
        }

        /// <summary>把 PNG 转成 JPG（GDI+ 编码，质量 60-100）。</summary>
        public static bool PngToJpeg(string pngPath, string jpgPath, int quality)
        {
            try
            {
                using (var fs = File.OpenRead(pngPath))
                using (var img = Image.FromStream(fs))
                {
                    ImageCodecInfo jpeg = null;
                    foreach (var c in ImageCodecInfo.GetImageEncoders())
                        if (c.FormatID == ImageFormat.Jpeg.Guid) { jpeg = c; break; }
                    if (jpeg == null) return false;
                    using (var ep = new EncoderParameters(1))
                    {
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                        img.Save(jpgPath, jpeg, ep);
                    }
                }
                return true;
            }
            catch { return false; }
        }
    }
}
