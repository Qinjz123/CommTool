using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace CommTool
{
    public class ImgMeta
    {
        public int W, H;
        public double DpiX, DpiY;
        /// <summary>PNG / JPG / BMP / GIF / TIFF / ICO</summary>
        public string Fmt;
        public long Bytes;
        public string Error;
    }

    public class ImgOpts
    {
        public string Fmt;
        public int Quality;
        /// <summary>keep 保持原尺寸 / w 按宽度 / pct 按百分比 / long 长边不超过</summary>
        public string SizeMode;
        public double SizeVal;
        /// <summary>0 / 90 / 180 / 270（顺时针）</summary>
        public int Rotate;
        public bool FlipH, FlipV;
        public bool Watermark;
        public string WmText;
        public string WmPos;
        public float WmSize;
        public bool Base64;

        public ImgOpts()
        {
            Fmt = "PNG"; Quality = 85; SizeMode = "keep"; Rotate = 0;
            WmText = ""; WmPos = "右下角"; WmSize = 18;
        }
    }

    public class ImgOut
    {
        public bool Ok;
        public string Error;
        public long Bytes;
        public int W, H;
    }

    /// <summary>
    /// 图片转换内核：读图 → 旋转/翻转 → 缩放 → 水印 → 按目标格式保存。
    /// 用 GDI+（System.Drawing）做编解码；WebP 系统没有编码器，不在此列。
    /// </summary>
    static class ImgKit
    {
        public static readonly string[] Exts = new string[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico" };

        public static bool IsImage(string path)
        {
            string e = Path.GetExtension(path);
            if (string.IsNullOrEmpty(e)) return false;
            foreach (string x in Exts) if (string.Equals(x, e, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        public static string ExtOf(string fmt)
        {
            switch (fmt)
            {
                case "JPG": return "jpg";
                case "BMP": return "bmp";
                case "GIF": return "gif";
                case "TIFF": return "tif";
                case "ICO": return "ico";
                default: return "png";
            }
        }

        static string FmtOf(ImageFormat f)
        {
            if (f.Guid == ImageFormat.Png.Guid) return "PNG";
            if (f.Guid == ImageFormat.Jpeg.Guid) return "JPG";
            if (f.Guid == ImageFormat.Bmp.Guid) return "BMP";
            if (f.Guid == ImageFormat.Gif.Guid) return "GIF";
            if (f.Guid == ImageFormat.Tiff.Guid) return "TIFF";
            if (f.Guid == ImageFormat.Icon.Guid) return "ICO";
            return "IMG";
        }

        /// <summary>读图片头：宽高、格式、DPI、文件大小。失败时 Error 非空。</summary>
        public static ImgMeta Probe(string path)
        {
            var m = new ImgMeta();
            try { m.Bytes = new FileInfo(path).Length; } catch { }
            try
            {
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var im = Image.FromStream(fs, false, false))
                {
                    m.W = im.Width; m.H = im.Height;
                    m.DpiX = im.HorizontalResolution; m.DpiY = im.VerticalResolution;
                    m.Fmt = FmtOf(im.RawFormat);
                }
            }
            catch
            {
                // GDI+ 读不了的 .ico 退一步用 Icon 读尺寸
                if (string.Equals(Path.GetExtension(path), ".ico", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        using (var ico = new Icon(path))
                        {
                            m.W = ico.Width; m.H = ico.Height; m.DpiX = m.DpiY = 96; m.Fmt = "ICO";
                        }
                        return m;
                    }
                    catch { }
                }
                m.Error = "无法读取";
            }
            return m;
        }

        public static ImgOut Convert(string srcPath, string dstPath, ImgOpts o)
        {
            var r = new ImgOut();
            Bitmap work = null, final = null;
            try
            {
                string dir = Path.GetDirectoryName(dstPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

                using (var fs = new FileStream(srcPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var src = Image.FromStream(fs, false, false))
                {
                    work = new Bitmap(src.Width, src.Height, PixelFormat.Format32bppArgb);
                    using (var g = Graphics.FromImage(work))
                    {
                        g.Clear(Color.Transparent);
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(src, 0, 0, src.Width, src.Height);
                    }
                }

                // 旋转、翻转（GDI+ 的 RotateFlip 按先旋转再翻转的顺序执行，预览也是同一顺序）
                if (o.Rotate == 90) work.RotateFlip(RotateFlipType.Rotate90FlipNone);
                else if (o.Rotate == 180) work.RotateFlip(RotateFlipType.Rotate180FlipNone);
                else if (o.Rotate == 270) work.RotateFlip(RotateFlipType.Rotate270FlipNone);
                if (o.FlipH) work.RotateFlip(RotateFlipType.RotateNoneFlipX);
                if (o.FlipV) work.RotateFlip(RotateFlipType.RotateNoneFlipY);

                if (o.Fmt == "ICO")
                {
                    final = MakeIcoCanvas(work);
                }
                else
                {
                    // 只有 PNG 保留透明；JPG / BMP / GIF / TIFF 统一铺白底，避免透明区域变黑
                    bool whiteBg = o.Fmt != "PNG";
                    double sc = ScaleOf(work.Width, work.Height, o);
                    int ow = Math.Max(1, (int)Math.Round(work.Width * sc));
                    int oh = Math.Max(1, (int)Math.Round(work.Height * sc));
                    final = Resize(work, ow, oh, whiteBg);
                }

                if (o.Watermark && !string.IsNullOrEmpty(o.WmText)) DrawWatermark(final, o.WmText, o.WmPos, o.WmSize);

                if (o.Fmt == "ICO") WriteIco(final, dstPath);
                else if (o.Fmt == "JPG") SaveJpeg(final, dstPath, o.Quality);
                else if (o.Fmt == "BMP") final.Save(dstPath, ImageFormat.Bmp);
                else if (o.Fmt == "GIF") final.Save(dstPath, ImageFormat.Gif);
                else if (o.Fmt == "TIFF") final.Save(dstPath, ImageFormat.Tiff);
                else final.Save(dstPath, ImageFormat.Png);

                if (o.Base64)
                {
                    byte[] raw = File.ReadAllBytes(dstPath);
                    File.WriteAllText(dstPath + ".base64.txt", System.Convert.ToBase64String(raw));
                }

                r.Ok = true;
                r.W = final.Width; r.H = final.Height;
                r.Bytes = new FileInfo(dstPath).Length;
            }
            catch (Exception ex)
            {
                r.Ok = false;
                r.Error = ex.Message;
            }
            finally
            {
                if (final != null) final.Dispose();
                if (work != null) work.Dispose();
            }
            return r;
        }

        static double ScaleOf(int w, int h, ImgOpts o)
        {
            if (o.SizeMode == "keep" || o.SizeVal <= 0) return 1;
            double s = 1;
            if (o.SizeMode == "w") s = o.SizeVal / w;
            else if (o.SizeMode == "pct") s = o.SizeVal / 100.0;
            else if (o.SizeMode == "long") s = o.SizeVal / Math.Max(w, h);
            if (s < 0.05) s = 0.05;
            if (s > 4) s = 4;
            return s;
        }

        static Bitmap Resize(Bitmap src, int w, int h, bool whiteBg)
        {
            var dst = new Bitmap(w, h, whiteBg ? PixelFormat.Format24bppRgb : PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(whiteBg ? Color.White : Color.Transparent);
                using (var ia = new ImageAttributes())
                {
                    // 缩放时边缘按镜像取样，避免四周出现半透明/发虚的边
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(src, new Rectangle(0, 0, w, h), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            return dst;
        }

        static Bitmap MakeIcoCanvas(Bitmap src)
        {
            const int S = 256;
            var dst = new Bitmap(S, S, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.SmoothingMode = SmoothingMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.Clear(Color.Transparent);
                double sc = Math.Min((double)S / src.Width, (double)S / src.Height);
                int dw = Math.Max(1, (int)Math.Round(src.Width * sc));
                int dh = Math.Max(1, (int)Math.Round(src.Height * sc));
                using (var ia = new ImageAttributes())
                {
                    ia.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(src, new Rectangle((S - dw) / 2, (S - dh) / 2, dw, dh), 0, 0, src.Width, src.Height, GraphicsUnit.Pixel, ia);
                }
            }
            return dst;
        }

        static void DrawWatermark(Bitmap bmp, string text, string pos, float px)
        {
            float size = px < 6 ? 6 : px;
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (var font = new Font("Microsoft YaHei", size, FontStyle.Bold, GraphicsUnit.Pixel))
                {
                    var sz = g.MeasureString(text, font);
                    float pad = Math.Max(8f, bmp.Width * 0.015f);
                    float x = pad, y = pad;
                    if (pos == "居中") { x = (bmp.Width - sz.Width) / 2f; y = (bmp.Height - sz.Height) / 2f; }
                    else if (pos != "左上角") { x = bmp.Width - sz.Width - pad; y = bmp.Height - sz.Height - pad; }
                    if (x < 0) x = 0;
                    if (y < 0) y = 0;
                    // 浅色字 + 深色阴影：亮底、暗底上都看得清
                    using (var shadow = new SolidBrush(Color.FromArgb(110, 0, 0, 0)))
                    using (var ink = new SolidBrush(Color.FromArgb(155, 255, 255, 255)))
                    {
                        g.DrawString(text, font, shadow, x + 1.2f, y + 1.2f);
                        g.DrawString(text, font, ink, x, y);
                    }
                }
            }
        }

        static void SaveJpeg(Bitmap bmp, string path, int quality)
        {
            if (quality < 1) quality = 1;
            if (quality > 100) quality = 100;
            ImageCodecInfo codec = null;
            foreach (var c in ImageCodecInfo.GetImageEncoders())
                if (c.MimeType == "image/jpeg") { codec = c; break; }
            if (codec == null) { bmp.Save(path, ImageFormat.Jpeg); return; }
            using (var ep = new EncoderParameters(1))
            {
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                bmp.Save(path, codec, ep);
            }
        }

        /// <summary>写单张 256×256 的 ICO（内嵌 PNG，Vista 以后系统都认）。</summary>
        static void WriteIco(Bitmap bmp, string path)
        {
            byte[] png;
            using (var ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                png = ms.ToArray();
            }
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write((short)0);   // reserved
                bw.Write((short)1);   // type = icon
                bw.Write((short)1);   // count
                bw.Write((byte)(bmp.Width >= 256 ? 0 : bmp.Width));
                bw.Write((byte)(bmp.Height >= 256 ? 0 : bmp.Height));
                bw.Write((byte)0);    // color count
                bw.Write((byte)0);    // reserved
                bw.Write((short)1);   // planes
                bw.Write((short)32);  // bit count
                bw.Write(png.Length);
                bw.Write(22);         // image offset
                bw.Write(png);
            }
        }
    }
}
