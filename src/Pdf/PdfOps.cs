using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace CommTool
{
    /// <summary>一页的显示信息（尺寸已按页面自身 Rotate 换算成显示方向，单位 pt）。</summary>
    public class PdfPageMeta
    {
        public double W, H;
        public int Rot;
        public bool Sel = true;
        public int AddRot;
    }

    public class PdfFileInfo
    {
        public bool Ok;
        public string Error = "";
        public bool Encrypted;
        public int PageCount;
        public List<PdfPageMeta> Pages = new List<PdfPageMeta>();
    }

    /// <summary>
    /// PDF 操作：读信息 / 合并 / 提取页 / 旋转 / 图片转 PDF。
    /// 全部用自带的 PdfDoc + PdfBuilder 完成，不依赖任何外部库或 dll。
    /// </summary>
    static class PdfOps
    {
        class Plan
        {
            public PdfDoc Doc;
            public int SrcPageNum;
            public PDict Dict;
            public int AddRot;
        }

        public static PdfFileInfo ReadInfo(string path)
        {
            var info = new PdfFileInfo();
            try
            {
                if (!File.Exists(path)) { info.Error = "文件不存在"; return info; }
                var doc = PdfDoc.Load(path);
                if (doc.Encrypted) { info.Error = "加密 PDF 暂不支持"; info.Encrypted = true; return info; }
                var defs = doc.GetPages();
                foreach (var d in defs)
                {
                    var box = doc.BoxOf(d.Dict);
                    double w = box[2] - box[0], h = box[3] - box[1];
                    int rot = doc.RotOf(d.Dict);
                    var pm = new PdfPageMeta();
                    if (rot == 90 || rot == 270) { pm.W = h; pm.H = w; }
                    else { pm.W = w; pm.H = h; }
                    pm.Rot = rot;
                    info.Pages.Add(pm);
                }
                info.PageCount = info.Pages.Count;
                if (info.PageCount == 0) { info.Error = "PDF 里没有页面"; return info; }
                info.Ok = true;
            }
            catch (Exception ex)
            {
                info.Error = ex.Message;
            }
            return info;
        }

        static void WritePlans(string outPath, List<Plan> plans)
        {
            if (plans == null || plans.Count == 0) throw new Exception("没有要输出的页面");
            var b = new PdfBuilder();
            int pagesNum = b.Reserve();
            var kids = new PArr();
            var importers = new Dictionary<PdfDoc, PdfImporter>();
            foreach (var p in plans)
            {
                PdfImporter imp;
                if (!importers.TryGetValue(p.Doc, out imp))
                {
                    imp = new PdfImporter(p.Doc, b);
                    importers[p.Doc] = imp;
                }
                int pnum = b.Reserve();
                PDict nd = imp.ClonePage(p.Dict, p.SrcPageNum, pnum, pagesNum, p.AddRot);
                b.SetObj(pnum, nd);
                kids.Items.Add(new PRef(pnum, 0));
            }
            var pages = new PDict();
            pages.Set("Type", new PName("Pages"));
            pages.Set("Kids", kids);
            pages.Set("Count", new PNum(kids.Items.Count));
            b.SetObj(pagesNum, pages);

            var cat = new PDict();
            cat.Set("Type", new PName("Catalog"));
            cat.Set("Pages", new PRef(pagesNum, 0));
            int root = b.Add(cat);
            b.Save(outPath, root);
        }

        static List<Plan> AllPlans(PdfDoc doc)
        {
            var list = new List<Plan>();
            foreach (var d in doc.GetPages())
                list.Add(new Plan { Doc = doc, SrcPageNum = d.SrcNum, Dict = d.Dict });
            return list;
        }

        public static PdfDoc LoadForRead(string path)
        {
            var doc = PdfDoc.Load(path);
            if (doc.Encrypted) throw new Exception("加密 PDF 暂不支持");
            return doc;
        }

        /// <summary>合并多个 PDF，返回总页数。</summary>
        public static int Merge(List<string> files, string outPath, out long bytes)
        {
            var plans = new List<Plan>();
            foreach (string f in files)
            {
                PdfDoc doc;
                try { doc = LoadForRead(f); }
                catch (Exception ex) { throw new Exception(Path.GetFileName(f) + "：" + ex.Message); }
                plans.AddRange(AllPlans(doc));
            }
            WritePlans(outPath, plans);
            bytes = new FileInfo(outPath).Length;
            return plans.Count;
        }

        /// <summary>提取指定页（1 起始）成一个新 PDF，返回页数。</summary>
        public static int Extract(string file, List<int> pages, string outPath, out long bytes)
        {
            var doc = LoadForRead(file);
            var defs = doc.GetPages();
            var plans = new List<Plan>();
            foreach (int pn in pages)
            {
                if (pn < 1 || pn > defs.Count) continue;
                var d = defs[pn - 1];
                plans.Add(new Plan { Doc = doc, SrcPageNum = d.SrcNum, Dict = d.Dict });
            }
            WritePlans(outPath, plans);
            bytes = new FileInfo(outPath).Length;
            return plans.Count;
        }

        /// <summary>整份输出并给指定页加旋转（1 起始页 → delta 数组），返回实际被旋转的页数。</summary>
        public static int Rotate(string file, int[] deltaByPage, string outPath, out long bytes)
        {
            var doc = LoadForRead(file);
            var defs = doc.GetPages();
            var plans = new List<Plan>();
            int rotated = 0;
            for (int i = 0; i < defs.Count; i++)
            {
                int dlt = deltaByPage != null && i < deltaByPage.Length ? deltaByPage[i] : 0;
                if (((dlt % 360) + 360) % 360 != 0) rotated++;
                var d = defs[i];
                plans.Add(new Plan { Doc = doc, SrcPageNum = d.SrcNum, Dict = d.Dict, AddRot = dlt });
            }
            WritePlans(outPath, plans);
            bytes = new FileInfo(outPath).Length;
            return rotated;
        }

        // ================= 图片转 PDF =================
        public static int ImagesToPdf(List<string> images, string outPath, string paper, string orient, double marginMm, out long bytes)
        {
            const double MM = 72.0 / 25.4;
            if (images == null || images.Count == 0) throw new Exception("没有图片");
            var b = new PdfBuilder();
            int pagesNum = b.Reserve();
            var kids = new PArr();
            int count = 0;
            foreach (string f in images)
            {
                byte[] imgData;
                int iw, ih;
                string cs, filter;
                LoadImageStream(f, out imgData, out iw, out ih, out cs, out filter);

                double pw, ph;
                if (paper == "raw")
                {
                    double dpi = 96;
                    try { using (var im = Image.FromFile(f)) { if (im.HorizontalResolution > 10) dpi = im.HorizontalResolution; } }
                    catch { }
                    pw = iw * 72.0 / dpi;
                    ph = ih * 72.0 / dpi;
                    if (pw < 10 || ph < 10) { pw = iw; ph = ih; }
                }
                else if (paper == "a5") { pw = 419.53; ph = 595.28; }
                else { pw = 595.28; ph = 841.89; }

                if (orient == "landscape" || (orient == "auto" && iw > ih))
                {
                    if (ph > pw) { double t = pw; pw = ph; ph = t; }
                }
                else
                {
                    if (pw > ph) { double t = pw; pw = ph; ph = t; }
                }
                double margin = paper == "raw" ? 0 : Math.Max(0, marginMm) * MM;
                double cw = Math.Max(1, pw - 2 * margin), ch = Math.Max(1, ph - 2 * margin);
                double sc = Math.Min(cw / iw, ch / ih);
                double dw = iw * sc, dh = ih * sc;
                double x = (pw - dw) / 2.0, y = (ph - dh) / 2.0;

                var imgDict = new PDict();
                imgDict.Set("Type", new PName("XObject"));
                imgDict.Set("Subtype", new PName("Image"));
                imgDict.Set("Width", new PNum(iw));
                imgDict.Set("Height", new PNum(ih));
                imgDict.Set("ColorSpace", new PName(cs));
                imgDict.Set("BitsPerComponent", new PNum(8));
                imgDict.Set("Filter", new PName(filter));
                int imgObj = b.Add(new PStream(imgDict, imgData));

                string content = "q\r\n" + N(dw) + " 0 0 " + N(dh) + " " + N(x) + " " + N(y) + " cm\r\n/Im0 Do\r\nQ\r\n";
                byte[] cbytes = Encoding.ASCII.GetBytes(content);
                var cdict = new PDict();
                int cObj = b.Add(new PStream(cdict, cbytes));

                var xo = new PDict();
                xo.Set("Im0", new PRef(imgObj, 0));
                var res = new PDict();
                res.Set("XObject", xo);

                var mb = new PArr();
                mb.Items.Add(new PNum(0));
                mb.Items.Add(new PNum(0));
                mb.Items.Add(new PNum(pw));
                mb.Items.Add(new PNum(ph));

                var page = new PDict();
                page.Set("Type", new PName("Page"));
                page.Set("Parent", new PRef(pagesNum, 0));
                page.Set("MediaBox", mb);
                page.Set("Resources", res);
                page.Set("Contents", new PRef(cObj, 0));
                int pObj = b.Add(page);
                kids.Items.Add(new PRef(pObj, 0));
                count++;
            }
            var pages = new PDict();
            pages.Set("Type", new PName("Pages"));
            pages.Set("Kids", kids);
            pages.Set("Count", new PNum(count));
            b.SetObj(pagesNum, pages);
            var cat = new PDict();
            cat.Set("Type", new PName("Catalog"));
            cat.Set("Pages", new PRef(pagesNum, 0));
            int root = b.Add(cat);
            b.Save(outPath, root);
            bytes = new FileInfo(outPath).Length;
            return count;
        }

        static string N(double v)
        {
            double r = Math.Round(v);
            if (Math.Abs(v - r) < 1e-6) return ((long)r).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

        static void LoadImageStream(string path, out byte[] data, out int w, out int h, out string cs, out string filter)
        {
            data = null; w = 0; h = 0; cs = "DeviceRGB"; filter = "FlateDecode";
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            if (ext == ".jpg" || ext == ".jpeg")
            {
                byte[] raw = File.ReadAllBytes(path);
                int jw, jh, ncomp;
                if (JpegInfo(raw, out jw, out jh, out ncomp) && (ncomp == 1 || ncomp == 3))
                {
                    data = raw; w = jw; h = jh;
                    cs = ncomp == 1 ? "DeviceGray" : "DeviceRGB";
                    filter = "DCTDecode";
                    return;
                }
            }
            using (var fs = File.OpenRead(path))
            using (var src = Image.FromStream(fs))
            {
                w = src.Width;
                h = src.Height;
                using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(bmp))
                    {
                        g.Clear(Color.White);
                        g.DrawImage(src, 0, 0, w, h);
                    }
                    var rect = new Rectangle(0, 0, w, h);
                    var bd = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                    try
                    {
                        byte[] rgb = new byte[w * h * 3];
                        byte[] row = new byte[Math.Abs(bd.Stride)];
                        for (int y = 0; y < h; y++)
                        {
                            Marshal.Copy(new IntPtr(bd.Scan0.ToInt64() + (long)y * bd.Stride), row, 0, row.Length);
                            int o = y * w * 3;
                            for (int x = 0; x < w; x++)
                            {
                                rgb[o + x * 3] = row[x * 3 + 2];
                                rgb[o + x * 3 + 1] = row[x * 3 + 1];
                                rgb[o + x * 3 + 2] = row[x * 3];
                            }
                        }
                        data = ZlibCompress(rgb);
                    }
                    finally { bmp.UnlockBits(bd); }
                }
            }
        }

        static bool JpegInfo(byte[] d, out int w, out int h, out int comps)
        {
            w = h = comps = 0;
            if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) return false;
            int p = 2;
            while (p + 3 < d.Length)
            {
                if (d[p] != 0xFF) { p++; continue; }
                byte m = d[p + 1];
                p += 2;
                if (m == 0xD8 || m == 0xD9 || (m >= 0xD0 && m <= 0xD7)) continue;
                if (p + 1 >= d.Length) break;
                int len = (d[p] << 8) | d[p + 1];
                if (len < 2) break;
                if (m >= 0xC0 && m <= 0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC)
                {
                    if (p + 7 >= d.Length) return false;
                    h = (d[p + 3] << 8) | d[p + 4];
                    w = (d[p + 5] << 8) | d[p + 6];
                    comps = d[p + 7];
                    return w > 0 && h > 0;
                }
                p += len;
            }
            return false;
        }

        public static byte[] ZlibCompress(byte[] raw)
        {
            byte[] comp;
            using (var ms = new MemoryStream())
            {
                using (var ds = new DeflateStream(ms, CompressionMode.Compress, true))
                    ds.Write(raw, 0, raw.Length);
                comp = ms.ToArray();
            }
            byte[] outb = new byte[comp.Length + 6];
            outb[0] = 0x78;
            outb[1] = 0x9C;
            Buffer.BlockCopy(comp, 0, outb, 2, comp.Length);
            uint adler = Adler32(raw);
            int n = comp.Length + 2;
            outb[n] = (byte)(adler >> 24);
            outb[n + 1] = (byte)(adler >> 16);
            outb[n + 2] = (byte)(adler >> 8);
            outb[n + 3] = (byte)adler;
            return outb;
        }

        static uint Adler32(byte[] d)
        {
            uint a = 1, b = 0;
            foreach (byte x in d)
            {
                a = (a + x) % 65521;
                b = (b + a) % 65521;
            }
            return (b << 16) | a;
        }
    }
}
