using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace CommTool
{
    // ================= PDF 值模型 =================
    abstract class PVal { }
    sealed class PNull : PVal { public static readonly PNull I = new PNull(); }
    sealed class PBool : PVal { public readonly bool V; public PBool(bool v) { V = v; } }
    sealed class PNum : PVal
    {
        public readonly double V;
        public PNum(double v) { V = v; }
        public int Int { get { return (int)Math.Round(V); } }
    }
    sealed class PName : PVal { public readonly string V; public PName(string v) { V = v; } }
    sealed class PStr : PVal { public readonly byte[] B; public PStr(byte[] b) { B = b; } }
    sealed class PRef : PVal { public readonly int Num, Gen; public PRef(int n, int g) { Num = n; Gen = g; } }
    sealed class PArr : PVal { public readonly List<PVal> Items = new List<PVal>(); }
    sealed class PDict : PVal
    {
        public readonly Dictionary<string, PVal> D = new Dictionary<string, PVal>();
        public PVal Get(string k) { PVal v; return D.TryGetValue(k, out v) ? v : null; }
        public PDict Set(string k, PVal v) { if (v == null) D.Remove(k); else D[k] = v; return this; }
        public string NameOf(string k) { var n = Get(k) as PName; return n == null ? null : n.V; }
    }
    sealed class PStream : PVal
    {
        public PDict Dict;
        public byte[] Raw;
        public PStream(PDict d, byte[] r) { Dict = d; Raw = r; }
    }

    // ================= 字节扫描 =================
    sealed class PdfScan
    {
        public byte[] B;
        public int P;
        public PdfScan(byte[] b, int p) { B = b; P = p; }
        public bool Eof { get { return P >= B.Length; } }
        public static bool IsWs(byte c) { return c == 0 || c == 9 || c == 10 || c == 12 || c == 13 || c == 32; }
        public static bool IsDelim(byte c)
        {
            return c == '(' || c == ')' || c == '<' || c == '>' || c == '[' || c == ']'
                || c == '{' || c == '}' || c == '/' || c == '%';
        }
        public void Ws()
        {
            while (P < B.Length)
            {
                byte c = B[P];
                if (IsWs(c)) { P++; }
                else if (c == '%') { while (P < B.Length && B[P] != '\n' && B[P] != '\r') P++; }
                else break;
            }
        }
        public bool Lit(string s)
        {
            if (P + s.Length > B.Length) return false;
            for (int i = 0; i < s.Length; i++) if (B[P + i] != (byte)s[i]) return false;
            P += s.Length;
            return true;
        }
        public string Word()
        {
            var sb = new StringBuilder();
            while (P < B.Length)
            {
                byte c = B[P];
                if (IsWs(c) || IsDelim(c)) break;
                sb.Append((char)c);
                P++;
            }
            return sb.ToString();
        }
        public long ReadLong()
        {
            Ws();
            int start = P;
            if (P < B.Length && (B[P] == '+' || B[P] == '-')) P++;
            while (P < B.Length && B[P] >= '0' && B[P] <= '9') P++;
            if (P == start) return 0;
            long v;
            long.TryParse(Encoding.ASCII.GetString(B, start, P - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out v);
            return v;
        }
    }

    // ================= PDF 读取 =================
    /// <summary>
    /// 自己写的精简 PDF 读取器：支持经典 xref 表、PDF 1.5+ 的 xref 流与对象流（Flate + PNG 预测器）。
    /// 只解析结构，不处理加密 PDF（外层检测到 Encrypt 会明确拒绝）。
    /// </summary>
    sealed class PdfDoc
    {
        public class PageDef
        {
            public PDict Dict;
            public int SrcNum;
        }

        byte[] _b;
        readonly Dictionary<int, long> _offs = new Dictionary<int, long>();
        readonly Dictionary<int, int[]> _objStm = new Dictionary<int, int[]>(); // obj -> [stmNum, idx]
        readonly Dictionary<int, PVal> _cache = new Dictionary<int, PVal>();
        readonly Dictionary<int, bool> _loading = new Dictionary<int, bool>();
        readonly HashSet<int> _stmLoaded = new HashSet<int>();

        public PDict Trailer = new PDict();
        public bool Encrypted;
        public string Path;

        static readonly string[] InheritKeys = { "MediaBox", "CropBox", "Resources", "Rotate" };

        public static PdfDoc Load(string path)
        {
            var d = new PdfDoc();
            d.Path = path;
            d._b = File.ReadAllBytes(path);
            d.Parse();
            return d;
        }

        void Parse()
        {
            if (_b.Length < 16) throw new Exception("不是有效的 PDF（文件太小）");
            int sx = LastIndex(Ascii("startxref"), _b.Length - 1);
            if (sx < 0) throw new Exception("不是有效的 PDF（找不到 startxref）");
            var s = new PdfScan(_b, sx + 9);
            long off = s.ReadLong();
            var seen = new HashSet<long>();
            int guard = 0;
            while (off > 0 && off < _b.Length && guard++ < 200 && seen.Add(off))
            {
                long prev = 0;
                var s2 = new PdfScan(_b, (int)off);
                s2.Ws();
                if (s2.Lit("xref"))
                {
                    long xrefStm = 0;
                    ParseXrefTable(s2, out prev, out xrefStm);
                    if (xrefStm > 0 && xrefStm < _b.Length) ParseXrefStreamAt((int)xrefStm);
                }
                else
                {
                    prev = ParseXrefStreamAt((int)off);
                }
                off = prev;
            }
            if (!_offs.ContainsKey(0) && _offs.Count == 0 && _objStm.Count == 0)
                throw new Exception("不是有效的 PDF（交叉引用表为空）");
            Encrypted = Trailer.Get("Encrypt") != null;
        }

        void ParseXrefTable(PdfScan s, out long prev, out long xrefStm)
        {
            prev = 0; xrefStm = 0;
            while (true)
            {
                s.Ws();
                if (s.Eof) break;
                string tok = s.Word();
                if (tok == "trailer") { s.P -= 7; break; }
                long start;
                if (!long.TryParse(tok, out start)) break;
                long count = s.ReadLong();
                if (count < 0 || count > 5000000) break;
                for (long i = 0; i < count; i++)
                {
                    s.Ws();
                    long o = s.ReadLong();
                    long g = s.ReadLong();
                    s.Ws();
                    string flag = s.Word();
                    long num = start + i;
                    if (num > int.MaxValue) continue;
                    if (flag == "n" && o > 0 && !_offs.ContainsKey((int)num) && !_objStm.ContainsKey((int)num))
                        _offs[(int)num] = o;
                }
            }
            s.Ws();
            if (s.Lit("trailer"))
            {
                s.Ws();
                var t = ParseVal(s) as PDict;
                if (t != null)
                {
                    MergeTrailer(t);
                    var p = Resolve(t.Get("Prev")) as PNum;
                    if (p != null) prev = (long)p.V;
                    var x = Resolve(t.Get("XRefStm")) as PNum;
                    if (x != null) xrefStm = (long)x.V;
                }
            }
        }

        long ParseXrefStreamAt(int off)
        {
            int num, gen;
            var st = ParseIndirectAt(off, out num, out gen) as PStream;
            if (st == null) return 0;
            var d = st.Dict;
            MergeTrailer(d);
            byte[] data;
            try { data = DecodeStream(st); } catch { return 0; }
            var w = Resolve(d.Get("W")) as PArr;
            if (w == null || w.Items.Count < 3) return 0;
            int w1 = ToInt(Resolve(w.Items[0])), w2 = ToInt(Resolve(w.Items[1])), w3 = ToInt(Resolve(w.Items[2]));
            if (w1 < 0 || w2 < 0 || w3 < 0 || w1 + w2 + w3 <= 0 || w1 + w2 + w3 > 24) return 0;
            int size = ToInt(Resolve(d.Get("Size")));
            var idx = new List<int>();
            var ia = Resolve(d.Get("Index")) as PArr;
            if (ia != null) { foreach (var x in ia.Items) idx.Add(ToInt(Resolve(x))); }
            if (idx.Count < 2) { idx.Clear(); idx.Add(0); idx.Add(size); }
            int pos = 0;
            for (int i = 0; i + 1 < idx.Count; i += 2)
            {
                int start = idx[i], count = idx[i + 1];
                for (int k = 0; k < count; k++)
                {
                    if (pos + w1 + w2 + w3 > data.Length) break;
                    long f1 = w1 > 0 ? ReadBE(data, pos, w1) : 1;
                    long f2 = w2 > 0 ? ReadBE(data, pos + w1, w2) : 0;
                    long f3 = w3 > 0 ? ReadBE(data, pos + w1 + w2, w3) : 0;
                    pos += w1 + w2 + w3;
                    long objNum = start + k;
                    if (objNum > int.MaxValue) continue;
                    long type = w1 == 0 ? 1 : f1;
                    if (type == 1)
                    {
                        if (f2 > 0 && !_offs.ContainsKey((int)objNum) && !_objStm.ContainsKey((int)objNum))
                            _offs[(int)objNum] = f2;
                    }
                    else if (type == 2)
                    {
                        if (!_offs.ContainsKey((int)objNum) && !_objStm.ContainsKey((int)objNum))
                            _objStm[(int)objNum] = new int[] { (int)f2, (int)f3 };
                    }
                }
            }
            var p = Resolve(d.Get("Prev")) as PNum;
            return p == null ? 0 : (long)p.V;
        }

        void MergeTrailer(PDict t)
        {
            foreach (var kv in t.D) if (!Trailer.D.ContainsKey(kv.Key)) Trailer.D[kv.Key] = kv.Value;
        }

        // ---------- 对象读取 ----------
        public PVal Get(int num)
        {
            PVal v;
            if (_cache.TryGetValue(num, out v)) return v;
            if (_loading.ContainsKey(num)) return PNull.I;
            _loading[num] = true;
            try
            {
                int[] loc;
                if (_objStm.TryGetValue(num, out loc))
                {
                    LoadObjStm(loc[0]);
                    if (_cache.TryGetValue(num, out v)) return v;
                    _cache[num] = PNull.I;
                    return PNull.I;
                }
                long off;
                if (!_offs.TryGetValue(num, out off) || off <= 0 || off >= _b.Length)
                {
                    _cache[num] = PNull.I;
                    return PNull.I;
                }
                int n, g;
                PVal o = ParseIndirectAt((int)off, out n, out g);
                _cache[num] = o ?? PNull.I;
                return _cache[num];
            }
            finally { _loading.Remove(num); }
        }

        void LoadObjStm(int stmNum)
        {
            if (!_stmLoaded.Add(stmNum)) return;
            var st = Get(stmNum) as PStream;
            if (st == null) return;
            byte[] data;
            try { data = DecodeStream(st); } catch { return; }
            int n = ToInt(Resolve(st.Dict.Get("N")));
            int first = ToInt(Resolve(st.Dict.Get("First")));
            if (n <= 0 || first < 0 || first > data.Length) return;
            var s = new PdfScan(data, 0);
            var nums = new List<int>();
            var offs = new List<int>();
            for (int i = 0; i < n && !s.Eof; i++)
            {
                long a = s.ReadLong();
                long b = s.ReadLong();
                if (a <= 0 || a > int.MaxValue) break;
                nums.Add((int)a);
                offs.Add((int)b);
            }
            for (int i = 0; i < nums.Count; i++)
            {
                if (_cache.ContainsKey(nums[i])) continue;
                int pos = first + offs[i];
                if (pos < 0 || pos >= data.Length) continue;
                var s2 = new PdfScan(data, pos);
                PVal v = ParseVal(s2);
                _cache[nums[i]] = v ?? PNull.I;
            }
        }

        public PVal Resolve(PVal v)
        {
            int guard = 0;
            while (v is PRef && guard++ < 32) v = Get(((PRef)v).Num);
            return v;
        }

        PVal ParseIndirectAt(int off, out int num, out int gen)
        {
            num = 0; gen = 0;
            if (off < 0 || off >= _b.Length) return PNull.I;
            var s = new PdfScan(_b, off);
            s.Ws();
            num = (int)s.ReadLong();
            gen = (int)s.ReadLong();
            s.Ws();
            if (!s.Lit("obj")) return PNull.I;
            PVal v = ParseVal(s);
            if (v is PDict)
            {
                int save = s.P;
                s.Ws();
                if (s.Lit("stream"))
                {
                    if (s.P < _b.Length && _b[s.P] == '\r') s.P++;
                    if (s.P < _b.Length && _b[s.P] == '\n') s.P++;
                    int dataStart = s.P;
                    var dict = (PDict)v;
                    long len = -1;
                    var lv = dict.Get("Length");
                    if (lv is PNum) len = (long)((PNum)lv).V;
                    else if (lv is PRef)
                    {
                        try
                        {
                            var r = Get(((PRef)lv).Num) as PNum;
                            if (r != null) len = (long)r.V;
                        }
                        catch { }
                    }
                    int end = -1;
                    if (len >= 0 && dataStart + len <= _b.Length)
                    {
                        int q = dataStart + (int)len;
                        int q2 = q;
                        while (q2 < _b.Length && (_b[q2] == '\r' || _b[q2] == '\n' || _b[q2] == ' ' || _b[q2] == '\t')) q2++;
                        if (MatchesAt(q2, "endstream")) end = q;
                    }
                    if (end < 0)
                    {
                        int es = IndexOf(Ascii("endstream"), dataStart);
                        if (es < 0) es = _b.Length;
                        end = es;
                        while (end > dataStart && (_b[end - 1] == '\r' || _b[end - 1] == '\n')) end--;
                    }
                    if (end < dataStart) end = dataStart;
                    byte[] raw = new byte[end - dataStart];
                    Buffer.BlockCopy(_b, dataStart, raw, 0, raw.Length);
                    dict.Set("Length", new PNum(raw.Length));
                    return new PStream(dict, raw);
                }
                s.P = save;
            }
            return v;
        }

        // ---------- 语法解析 ----------
        PVal ParseVal(PdfScan s)
        {
            s.Ws();
            if (s.Eof) return null;
            byte c = s.B[s.P];
            if (c == '/') return ParseName(s);
            if (c == '(') return ParseLitStr(s);
            if (c == '<')
            {
                if (s.P + 1 < s.B.Length && s.B[s.P + 1] == '<') { s.P += 2; return ParseDict(s); }
                return ParseHexStr(s);
            }
            if (c == '[')
            {
                s.P++;
                var a = new PArr();
                while (true)
                {
                    s.Ws();
                    if (s.Eof) break;
                    if (s.B[s.P] == ']') { s.P++; break; }
                    PVal v = ParseVal(s);
                    if (v == null) break;
                    a.Items.Add(v);
                }
                return a;
            }
            if (c == '+' || c == '-' || c == '.' || (c >= '0' && c <= '9')) return ParseNumOrRef(s);
            string w = s.Word();
            if (w.Length == 0) { s.P++; return PNull.I; }
            if (w == "true") return new PBool(true);
            if (w == "false") return new PBool(false);
            if (w == "null") return PNull.I;
            return PNull.I;
        }

        PDict ParseDict(PdfScan s)
        {
            var d = new PDict();
            while (true)
            {
                s.Ws();
                if (s.Eof) break;
                if (s.P + 1 < s.B.Length && s.B[s.P] == '>' && s.B[s.P + 1] == '>') { s.P += 2; break; }
                if (s.B[s.P] != '/')
                {
                    int before = s.P;
                    string skip = s.Word();
                    if (skip.Length == 0) s.P++;
                    if (s.P == before) s.P++;
                    continue;
                }
                var key = ParseName(s);
                PVal v = ParseVal(s);
                if (v == null) break;
                d.D[key.V] = v;
            }
            return d;
        }

        PName ParseName(PdfScan s)
        {
            s.P++; // '/'
            var sb = new StringBuilder();
            while (s.P < s.B.Length)
            {
                byte c = s.B[s.P];
                if (PdfScan.IsWs(c) || PdfScan.IsDelim(c)) break;
                if (c == '#' && s.P + 2 < s.B.Length)
                {
                    int h1 = HexVal(s.B[s.P + 1]), h2 = HexVal(s.B[s.P + 2]);
                    if (h1 >= 0 && h2 >= 0) { sb.Append((char)((h1 << 4) | h2)); s.P += 3; continue; }
                }
                sb.Append((char)c);
                s.P++;
            }
            return new PName(sb.ToString());
        }

        PStr ParseLitStr(PdfScan s)
        {
            s.P++; // '('
            var ms = new MemoryStream();
            int depth = 1;
            while (s.P < s.B.Length)
            {
                byte c = s.B[s.P++];
                if (c == '\\')
                {
                    if (s.P >= s.B.Length) break;
                    byte e = s.B[s.P++];
                    switch ((char)e)
                    {
                        case 'n': ms.WriteByte(10); break;
                        case 'r': ms.WriteByte(13); break;
                        case 't': ms.WriteByte(9); break;
                        case 'b': ms.WriteByte(8); break;
                        case 'f': ms.WriteByte(12); break;
                        case '(': ms.WriteByte((byte)'('); break;
                        case ')': ms.WriteByte((byte)')'); break;
                        case '\\': ms.WriteByte((byte)'\\'); break;
                        case '\r': if (s.P < s.B.Length && s.B[s.P] == '\n') s.P++; break;
                        case '\n': break;
                        default:
                            if (e >= '0' && e <= '7')
                            {
                                int val = e - '0';
                                int n = 1;
                                while (n < 3 && s.P < s.B.Length && s.B[s.P] >= '0' && s.B[s.P] <= '7')
                                {
                                    val = val * 8 + (s.B[s.P] - '0');
                                    s.P++;
                                    n++;
                                }
                                ms.WriteByte((byte)(val & 0xFF));
                            }
                            else ms.WriteByte(e);
                            break;
                    }
                }
                else if (c == '(') { depth++; ms.WriteByte(c); }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0) break;
                    ms.WriteByte(c);
                }
                else ms.WriteByte(c);
            }
            return new PStr(ms.ToArray());
        }

        PStr ParseHexStr(PdfScan s)
        {
            s.P++; // '<'
            var ms = new MemoryStream();
            int hi = -1;
            while (s.P < s.B.Length)
            {
                byte c = s.B[s.P++];
                if (c == '>') break;
                int v = HexVal(c);
                if (v < 0) continue;
                if (hi < 0) hi = v;
                else { ms.WriteByte((byte)((hi << 4) | v)); hi = -1; }
            }
            if (hi >= 0) ms.WriteByte((byte)(hi << 4));
            return new PStr(ms.ToArray());
        }

        PVal ParseNumOrRef(PdfScan s)
        {
            int start = s.P;
            if (s.B[s.P] == '+' || s.B[s.P] == '-') s.P++;
            bool dot = false;
            while (s.P < s.B.Length)
            {
                byte c = s.B[s.P];
                if (c >= '0' && c <= '9') { s.P++; continue; }
                if (c == '.' && !dot) { dot = true; s.P++; continue; }
                break;
            }
            string tok = Encoding.ASCII.GetString(s.B, start, s.P - start);
            double val;
            if (!double.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out val))
            {
                if (tok.Length == 0) s.P++;
                return PNull.I;
            }
            if (!dot)
            {
                int save = s.P;
                s.Ws();
                if (!s.Eof && s.B[s.P] >= '0' && s.B[s.P] <= '9')
                {
                    int gstart = s.P;
                    while (s.P < s.B.Length && s.B[s.P] >= '0' && s.B[s.P] <= '9') s.P++;
                    string gtok = Encoding.ASCII.GetString(s.B, gstart, s.P - gstart);
                    s.Ws();
                    if (!s.Eof && s.B[s.P] == 'R'
                        && (s.P + 1 >= s.B.Length || PdfScan.IsWs(s.B[s.P + 1]) || PdfScan.IsDelim(s.B[s.P + 1])))
                    {
                        s.P++;
                        long g;
                        long.TryParse(gtok, out g);
                        return new PRef((int)val, (int)g);
                    }
                }
                s.P = save;
            }
            return new PNum(val);
        }

        static int HexVal(byte c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c >= 'a' && c <= 'f') return c - 'a' + 10;
            if (c >= 'A' && c <= 'F') return c - 'A' + 10;
            return -1;
        }

        // ---------- 流解码 ----------
        public byte[] DecodeStream(PStream st)
        {
            if (st == null) return new byte[0];
            var f = Resolve(st.Dict.Get("Filter"));
            if (f == null) return st.Raw;
            var filters = new List<string>();
            if (f is PName) filters.Add(((PName)f).V);
            else if (f is PArr)
            {
                foreach (var it in ((PArr)f).Items)
                {
                    var nm = Resolve(it) as PName;
                    if (nm != null) filters.Add(nm.V);
                }
            }
            else return st.Raw;
            var dp = Resolve(st.Dict.Get("DecodeParms"));
            byte[] data = st.Raw;
            for (int i = 0; i < filters.Count; i++)
            {
                PDict parm = null;
                if (dp is PDict && filters.Count == 1) parm = (PDict)dp;
                else if (dp is PArr && i < ((PArr)dp).Items.Count) parm = Resolve(((PArr)dp).Items[i]) as PDict;
                string fn = filters[i];
                if (fn == "FlateDecode" || fn == "Fl")
                {
                    data = Inflate(data);
                    data = ApplyPredictor(data, parm);
                }
                else if (fn == "ASCIIHexDecode" || fn == "AHx")
                {
                    data = AsciiHex(data);
                }
                else
                {
                    throw new Exception("PDF 使用了暂不支持的压缩方式：" + fn);
                }
            }
            return data;
        }

        byte[] ApplyPredictor(byte[] data, PDict p)
        {
            if (p == null) return data;
            int pred = NumOf(p, "Predictor", 1);
            if (pred <= 1) return data;
            int colors = Math.Max(1, NumOf(p, "Colors", 1));
            int bpc = Math.Max(1, NumOf(p, "BitsPerComponent", 8));
            int cols = Math.Max(1, NumOf(p, "Columns", 1));
            if (bpc != 8) return data;
            int bpp = Math.Max(1, (colors * bpc + 7) / 8);
            int rowLen = (cols * colors * bpc + 7) / 8;
            if (rowLen <= 0) return data;
            if (pred == 2)
            {
                byte[] o = (byte[])data.Clone();
                for (int row = 0; row * rowLen + rowLen <= o.Length; row++)
                {
                    int bi = row * rowLen;
                    for (int i = bpp; i < rowLen; i++) o[bi + i] = (byte)(o[bi + i] + o[bi + i - bpp]);
                }
                return o;
            }
            if (pred < 10) return data;
            int stride = rowLen + 1;
            int rows = data.Length / stride;
            byte[] res = new byte[rows * rowLen];
            int src = 0;
            for (int r = 0; r < rows; r++)
            {
                int ft = data[src++];
                int dst = r * rowLen;
                int prev = r > 0 ? dst - rowLen : -1;
                for (int i = 0; i < rowLen; i++)
                {
                    int x = data[src++];
                    int a = i >= bpp ? res[dst + i - bpp] : 0;
                    int b = prev >= 0 ? res[prev + i] : 0;
                    int cc = (prev >= 0 && i >= bpp) ? res[prev + i - bpp] : 0;
                    int val;
                    switch (ft)
                    {
                        case 1: val = x + a; break;
                        case 2: val = x + b; break;
                        case 3: val = x + ((a + b) >> 1); break;
                        case 4: val = x + Paeth(a, b, cc); break;
                        default: val = x; break;
                    }
                    res[dst + i] = (byte)(val & 0xFF);
                }
            }
            return res;
        }

        static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
            if (pa <= pb && pa <= pc) return a;
            if (pb <= pc) return b;
            return c;
        }

        int NumOf(PDict d, string k, int def)
        {
            var n = Resolve(d.Get(k)) as PNum;
            return n == null ? def : n.Int;
        }

        static byte[] Inflate(byte[] z)
        {
            Exception last = null;
            int[] tries = new int[] { 2, 0 };
            foreach (int skip in tries)
            {
                try
                {
                    using (var ms = new MemoryStream(z, skip, Math.Max(0, z.Length - skip)))
                    using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                    using (var outp = new MemoryStream())
                    {
                        byte[] buf = new byte[8192];
                        int n;
                        while ((n = ds.Read(buf, 0, buf.Length)) > 0) outp.Write(buf, 0, n);
                        return outp.ToArray();
                    }
                }
                catch (Exception ex) { last = ex; }
            }
            throw new Exception("PDF 数据解压失败" + (last == null ? "" : "：" + last.Message));
        }

        static byte[] AsciiHex(byte[] d)
        {
            var ms = new MemoryStream();
            int hi = -1;
            foreach (byte c in d)
            {
                if (c == '>') break;
                int v = HexVal(c);
                if (v < 0) continue;
                if (hi < 0) hi = v;
                else { ms.WriteByte((byte)((hi << 4) | v)); hi = -1; }
            }
            if (hi >= 0) ms.WriteByte((byte)(hi << 4));
            return ms.ToArray();
        }

        // ---------- 页树 ----------
        public List<PageDef> GetPages()
        {
            var res = new List<PageDef>();
            var root = Resolve(Trailer.Get("Root")) as PDict;
            if (root == null) throw new Exception("PDF 缺少文档目录（Catalog）");
            var inh = new Dictionary<string, PVal>();
            var visited = new HashSet<int>();
            WalkPages(root.Get("Pages"), inh, res, visited, 0);
            return res;
        }

        void WalkPages(PVal node, Dictionary<string, PVal> inh, List<PageDef> res, HashSet<int> visited, int depth)
        {
            if (depth > 64 || node == null) return;
            int srcNum = 0;
            if (node is PRef)
            {
                srcNum = ((PRef)node).Num;
                if (!visited.Add(srcNum)) return;
            }
            var d = Resolve(node) as PDict;
            if (d == null) return;
            var local = new Dictionary<string, PVal>(inh);
            foreach (string k in InheritKeys) { var v = d.Get(k); if (v != null) local[k] = v; }
            var kids = Resolve(d.Get("Kids")) as PArr;
            string type = d.NameOf("Type");
            if (kids != null && type != "Page")
            {
                foreach (var k in kids.Items) WalkPages(k, local, res, visited, depth + 1);
                return;
            }
            var pd = new PDict();
            foreach (var kv in d.D) pd.D[kv.Key] = kv.Value;
            foreach (string k in InheritKeys) if (pd.Get(k) == null && local.ContainsKey(k)) pd.Set(k, local[k]);
            pd.Set("Type", new PName("Page"));
            res.Add(new PageDef { Dict = pd, SrcNum = srcNum });
        }

        /// <summary>页面可见区域（优先 CropBox），返回 [x1,y1,x2,y2]，单位 pt。</summary>
        public double[] BoxOf(PDict page)
        {
            var a = Resolve(page.Get("CropBox")) as PArr;
            if (a == null) a = Resolve(page.Get("MediaBox")) as PArr;
            var def = new double[] { 0, 0, 595.28, 841.89 };
            if (a == null || a.Items.Count < 4) return def;
            double x1 = ToD(Resolve(a.Items[0])), y1 = ToD(Resolve(a.Items[1])), x2 = ToD(Resolve(a.Items[2])), y2 = ToD(Resolve(a.Items[3]));
            if (x2 < x1) { double t = x1; x1 = x2; x2 = t; }
            if (y2 < y1) { double t = y1; y1 = y2; y2 = t; }
            if (x2 - x1 <= 0 || y2 - y1 <= 0) return def;
            return new double[] { x1, y1, x2, y2 };
        }

        public int RotOf(PDict page)
        {
            var p = Resolve(page.Get("Rotate")) as PNum;
            int r = p == null ? 0 : p.Int;
            return ((r % 360) + 360) % 360;
        }

        // ---------- 小工具 ----------
        static byte[] Ascii(string s) { return Encoding.ASCII.GetBytes(s); }

        int LastIndex(byte[] pat, int start)
        {
            for (int i = Math.Min(start, _b.Length - pat.Length); i >= 0; i--)
            {
                bool ok = true;
                for (int j = 0; j < pat.Length; j++) if (_b[i + j] != pat[j]) { ok = false; break; }
                if (ok) return i;
            }
            return -1;
        }

        int IndexOf(byte[] pat, int start)
        {
            for (int i = Math.Max(0, start); i <= _b.Length - pat.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < pat.Length; j++) if (_b[i + j] != pat[j]) { ok = false; break; }
                if (ok) return i;
            }
            return -1;
        }

        bool MatchesAt(int pos, string s)
        {
            if (pos < 0 || pos + s.Length > _b.Length) return false;
            for (int i = 0; i < s.Length; i++) if (_b[pos + i] != (byte)s[i]) return false;
            return true;
        }

        static long ReadBE(byte[] d, int pos, int width)
        {
            long v = 0;
            for (int i = 0; i < width && pos + i < d.Length; i++) v = (v << 8) | d[pos + i];
            return v;
        }

        public static int ToInt(PVal v)
        {
            var n = v as PNum;
            if (n != null) return n.Int;
            return 0;
        }

        public static double ToD(PVal v)
        {
            var n = v as PNum;
            return n == null ? 0 : n.V;
        }
    }

    // ================= PDF 写出 =================
    sealed class PdfBuilder
    {
        readonly List<PVal> _objs = new List<PVal>();

        public int Reserve() { _objs.Add(null); return _objs.Count; }
        public void SetObj(int num, PVal v) { if (num >= 1 && num <= _objs.Count) _objs[num - 1] = v; }
        public int Add(PVal v) { _objs.Add(v); return _objs.Count; }

        public void Save(string path, int rootObj)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            {
                byte[] hdr = new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x34, 0x0A, 0x25, 0xE2, 0xE3, 0xCF, 0xD3, 0x0A };
                fs.Write(hdr, 0, hdr.Length);
                long[] offs = new long[_objs.Count];
                for (int i = 0; i < _objs.Count; i++)
                {
                    offs[i] = fs.Position;
                    WriteAscii(fs, (i + 1) + " 0 obj\n");
                    WriteVal(fs, _objs[i] ?? PNull.I);
                    WriteAscii(fs, "\nendobj\n");
                }
                long xref = fs.Position;
                WriteAscii(fs, "xref\n0 " + (_objs.Count + 1) + "\n");
                WriteAscii(fs, "0000000000 65535 f\r\n");
                for (int i = 0; i < offs.Length; i++)
                    WriteAscii(fs, offs[i].ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n\r\n");
                WriteAscii(fs, "trailer\n<< /Size " + (_objs.Count + 1) + " /Root " + rootObj + " 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
            }
        }

        static void WriteAscii(Stream s, string t)
        {
            byte[] b = Encoding.ASCII.GetBytes(t);
            s.Write(b, 0, b.Length);
        }

        static void WriteVal(Stream s, PVal v)
        {
            if (v == null || v is PNull) { WriteAscii(s, "null"); return; }
            var bo = v as PBool;
            if (bo != null) { WriteAscii(s, bo.V ? "true" : "false"); return; }
            var n = v as PNum;
            if (n != null) { WriteAscii(s, FmtNum(n.V)); return; }
            var nm = v as PName;
            if (nm != null) { WriteAscii(s, "/" + EscapeName(nm.V)); return; }
            var st = v as PStr;
            if (st != null)
            {
                var sb = new StringBuilder("<");
                foreach (byte x in st.B) sb.Append(x.ToString("X2"));
                sb.Append(">");
                WriteAscii(s, sb.ToString());
                return;
            }
            var r = v as PRef;
            if (r != null) { WriteAscii(s, r.Num + " 0 R"); return; }
            var a = v as PArr;
            if (a != null)
            {
                WriteAscii(s, "[ ");
                for (int i = 0; i < a.Items.Count; i++)
                {
                    if (i > 0) WriteAscii(s, " ");
                    WriteVal(s, a.Items[i]);
                }
                WriteAscii(s, " ]");
                return;
            }
            var d = v as PDict;
            if (d != null) { WriteDict(s, d, -1); return; }
            var ps = v as PStream;
            if (ps != null)
            {
                WriteDict(s, ps.Dict, ps.Raw.Length);
                WriteAscii(s, "\nstream\n");
                s.Write(ps.Raw, 0, ps.Raw.Length);
                WriteAscii(s, "\nendstream");
                return;
            }
        }

        static void WriteDict(Stream s, PDict d, long streamLen)
        {
            WriteAscii(s, "<<");
            foreach (var kv in d.D)
            {
                if (streamLen >= 0 && kv.Key == "Length") continue;
                WriteAscii(s, " /" + EscapeName(kv.Key) + " ");
                WriteVal(s, kv.Value);
            }
            if (streamLen >= 0) WriteAscii(s, " /Length " + streamLen);
            WriteAscii(s, " >>");
        }

        static string FmtNum(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "0";
            double r = Math.Round(v);
            if (Math.Abs(v - r) < 1e-9) return ((long)r).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        static string EscapeName(string s)
        {
            var sb = new StringBuilder();
            foreach (char ch in s)
            {
                int c = ch;
                if (c < 0x21 || c > 0x7E || c == '#' || c == '%' || c == '{' || c == '}'
                    || (c < 256 && PdfScan.IsDelim((byte)c)))
                {
                    sb.Append('#').Append(c.ToString("X2"));
                }
                else sb.Append(ch);
            }
            return sb.ToString();
        }
    }

    // ================= 跨文档对象导入 =================
    sealed class PdfImporter
    {
        readonly PdfDoc _src;
        readonly PdfBuilder _dst;
        readonly Dictionary<int, int> _map = new Dictionary<int, int>();

        public PdfImporter(PdfDoc src, PdfBuilder dst) { _src = src; _dst = dst; }

        int ImportRef(PRef r)
        {
            int nn;
            if (_map.TryGetValue(r.Num, out nn)) return nn;
            nn = _dst.Reserve();
            _map[r.Num] = nn;
            PVal o;
            try { o = _src.Get(r.Num); } catch { o = PNull.I; }
            _dst.SetObj(nn, Clone(o));
            return nn;
        }

        public PVal Clone(PVal v)
        {
            if (v == null) return PNull.I;
            var r = v as PRef;
            if (r != null) return new PRef(ImportRef(r), 0);
            var a = v as PArr;
            if (a != null)
            {
                var na = new PArr();
                foreach (var x in a.Items) na.Items.Add(Clone(x));
                return na;
            }
            var d = v as PDict;
            if (d != null)
            {
                var nd = new PDict();
                foreach (var kv in d.D) nd.D[kv.Key] = Clone(kv.Value);
                return nd;
            }
            var st = v as PStream;
            if (st != null)
            {
                var nd = Clone(st.Dict) as PDict;
                nd.Set("Length", new PNum(st.Raw.Length));
                return new PStream(nd, st.Raw);
            }
            return v;
        }

        public PDict ClonePage(PDict page, int srcPageNum, int dstPageNum, int parentNum, int addRot)
        {
            if (srcPageNum > 0) _map[srcPageNum] = dstPageNum;
            var d = new PDict();
            foreach (var kv in page.D)
            {
                if (kv.Key == "Parent" || kv.Key == "Rotate" || kv.Key == "B" || kv.Key == "Thumb") continue;
                d.D[kv.Key] = Clone(kv.Value);
            }
            d.D["Type"] = new PName("Page");
            d.D["Parent"] = new PRef(parentNum, 0);
            int oldRot = 0;
            var rv = _src.Resolve(page.Get("Rotate")) as PNum;
            if (rv != null) oldRot = rv.Int;
            int nr = ((oldRot + addRot) % 360 + 360) % 360;
            if (nr != 0) d.D["Rotate"] = new PNum(nr);
            return d;
        }
    }
}
