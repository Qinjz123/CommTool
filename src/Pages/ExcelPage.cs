using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using Microsoft.Win32;

namespace CommTool
{
    /// <summary>只读解析 .xlsx（zip + xml）与 .csv，不依赖 Office / NPOI，保证单 exe。</summary>
    static class Xlsx
    {
        public class Sheet
        {
            public string Name { get; set; }
            public List<List<string>> Rows { get; set; }
        }

        public static List<Sheet> Read(string path, int maxRows)
        {
            if (path.ToLower().EndsWith(".csv")) return new List<Sheet> { ReadCsv(path, maxRows) };

            var list = new List<Sheet>();
            using (var zip = ZipFile.OpenRead(path))
            {
                var shared = SharedStrings(zip);
                var rels = Rels(zip);
                foreach (var wb in Workbook(zip))
                {
                    string target;
                    if (!rels.TryGetValue(wb.Value, out target)) continue;
                    string name = "xl/" + target.Replace('\\', '/').TrimStart('/');
                    if (name.StartsWith("xl/xl/")) name = name.Substring(3);
                    var e = zip.GetEntry(name);
                    if (e == null) continue;
                    list.Add(new Sheet { Name = wb.Key, Rows = ReadSheet(e, shared, maxRows) });
                }
            }
            return list;
        }

        static List<string> SharedStrings(ZipArchive zip)
        {
            var list = new List<string>();
            var e = zip.GetEntry("xl/sharedStrings.xml");
            if (e == null) return list;
            using (var st = e.Open())
            {
                var doc = XDocument.Load(st);
                XNamespace ns = doc.Root.Name.Namespace;
                foreach (var si in doc.Root.Elements(ns + "si"))
                {
                    var sb = new StringBuilder();
                    foreach (var t in si.Descendants(ns + "t")) sb.Append(t.Value);
                    list.Add(sb.ToString());
                }
            }
            return list;
        }

        static Dictionary<string, string> Rels(ZipArchive zip)
        {
            var d = new Dictionary<string, string>();
            var e = zip.GetEntry("xl/_rels/workbook.xml.rels");
            if (e == null) return d;
            using (var st = e.Open())
            {
                var doc = XDocument.Load(st);
                foreach (var r in doc.Root.Elements())
                {
                    var id = (string)r.Attribute("Id");
                    var tg = (string)r.Attribute("Target");
                    if (id != null && tg != null) d[id] = tg;
                }
            }
            return d;
        }

        static List<KeyValuePair<string, string>> Workbook(ZipArchive zip)
        {
            var list = new List<KeyValuePair<string, string>>();
            var e = zip.GetEntry("xl/workbook.xml");
            if (e == null) return list;
            XNamespace r = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            using (var st = e.Open())
            {
                var doc = XDocument.Load(st);
                XNamespace ns = doc.Root.Name.Namespace;
                foreach (var s in doc.Root.Descendants(ns + "sheet"))
                {
                    var name = (string)s.Attribute("name");
                    var rid = (string)s.Attribute(r + "id");
                    if (name != null && rid != null) list.Add(new KeyValuePair<string, string>(name, rid));
                }
            }
            return list;
        }

        static List<List<string>> ReadSheet(ZipArchiveEntry e, List<string> shared, int maxRows)
        {
            var rows = new List<List<string>>();
            using (var st = e.Open())
            {
                var doc = XDocument.Load(st);
                XNamespace ns = doc.Root.Name.Namespace;
                var data = doc.Root.Element(ns + "sheetData");
                if (data == null) return rows;

                foreach (var row in data.Elements(ns + "row"))
                {
                    var cells = new List<string>();
                    foreach (var c in row.Elements(ns + "c"))
                    {
                        int idx = ColIndex((string)c.Attribute("r"));
                        string type = (string)c.Attribute("t");
                        string v = null;
                        var elV = c.Element(ns + "v");
                        if (elV != null) v = elV.Value;
                        else
                        {
                            var elIs = c.Element(ns + "is");
                            if (elIs != null)
                            {
                                var sb = new StringBuilder();
                                foreach (var t in elIs.Descendants(ns + "t")) sb.Append(t.Value);
                                v = sb.ToString();
                            }
                        }
                        if (type == "s" && v != null)
                        {
                            int i;
                            if (int.TryParse(v, out i) && i >= 0 && i < shared.Count) v = shared[i];
                        }
                        while (cells.Count < idx) cells.Add("");
                        cells.Add(v == null ? "" : v);
                    }
                    rows.Add(cells);
                    if (rows.Count >= maxRows) break;
                }
            }
            return rows;
        }

        static int ColIndex(string cellRef)
        {
            if (string.IsNullOrEmpty(cellRef)) return 0;
            int idx = 0;
            foreach (var ch in cellRef)
            {
                if (ch >= 'A' && ch <= 'Z') idx = idx * 26 + (ch - 'A' + 1);
                else if (ch >= 'a' && ch <= 'z') idx = idx * 26 + (ch - 'a' + 1);
                else break;
            }
            return Math.Max(0, idx - 1);
        }

        static Sheet ReadCsv(string path, int maxRows)
        {
            var rows = new List<List<string>>();
            var enc = TextEnc.Detect(path);
            try { ReadCsvInto(path, enc, maxRows, rows); }
            catch (DecoderFallbackException)
            {
                rows.Clear();
                ReadCsvInto(path, TextEnc.Gbk, maxRows, rows);
            }
            return new Sheet { Name = Path.GetFileName(path), Rows = rows };
        }

        static void ReadCsvInto(string path, Encoding enc, int maxRows, List<List<string>> rows)
        {
            using (var sr = new StreamReader(path, enc, true))
            {
                string line;
                while ((line = sr.ReadLine()) != null && rows.Count < maxRows)
                    rows.Add(line.Split(',').ToList());
            }
        }
    }

    public class ExcelPage : Grid
    {
        TextBox _path;
        SelectBox _sheet;
        CheckBox _header;
        DataGrid _grid;
        TextBlock _stat;
        List<Xlsx.Sheet> _sheets = new List<Xlsx.Sheet>();
        string _file;

        public ExcelPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());

            Children.Add(BuildConfig());

            var body = BuildBody();
            body.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(body, 1);
            Children.Add(body);
        }

        FrameworkElement BuildConfig()
        {
            _path = Ui.Input("", 0, true);
            _path.Height = 28;
            _path.IsReadOnly = true;
            _sheet = Ui.Combo(new string[] { "（未载入）" }, "（未载入）");
            _sheet.Width = 170;
            _sheet.Height = 28;
            _sheet.Changed += v => Show();
            _header = Ui.Chk("包含头部", true, v => Show());

            var row1 = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 8) };
            var btn = Ui.Btn("选择文件…", true, false, (s, e) => Pick());
            DockPanel.SetDock(btn, Dock.Left);
            btn.Margin = new Thickness(0, 0, 8, 0);
            row1.Children.Add(btn);
            row1.Children.Add(_path);

            var row2 = Ui.Row(10,
                Ui.Muted("工作表", 11),
                _sheet,
                _header,
                Ui.Muted("支持 .xlsx / .csv；.xls 请先另存为 xlsx", 10.5));
            row2.VerticalAlignment = VerticalAlignment.Center;

            var sp = new StackPanel();
            sp.Children.Add(row1);
            sp.Children.Add(row2);
            return Ui.Panel(sp, 12);
        }

        FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            _stat = Ui.Muted("尚未选择文件", 10.5);
            var head = Ui.Bar(Ui.Row(8, Ui.Txt("数据预览", 12.5, false, true, false), _stat), null);
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            _grid = new DataGrid { Style = Styles.Grid() };
            var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 4, 0, 4), BorderThickness = new Thickness(1), ClipToBounds = true };
            Ui.Res(box, Border.BackgroundProperty, Theme.KLog);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            box.Child = _grid;
            Grid.SetRow(box, 1);
            g.Children.Add(box);

            return Ui.Panel(g, 12);
        }

        void Pick()
        {
            var dlg = new OpenFileDialog { Filter = "Excel / CSV|*.xlsx;*.csv|Excel 97-2003|*.xls|所有文件|*.*" };
            if (dlg.ShowDialog() != true) return;
            Load(dlg.FileName);
        }

        void Load(string path)
        {
            _file = path;
            _path.Text = path;
            _sheets = new List<Xlsx.Sheet>();
            _sheet.ClearItems();
            _grid.ItemsSource = null;

            if (path.ToLower().EndsWith(".xls"))
            {
                _stat.Text = "不支持 .xls，请用 Excel 另存为 .xlsx 后再试";
                return;
            }

            try
            {
                _sheets = Xlsx.Read(path, 1000);
                foreach (var sh in _sheets) _sheet.AddItem(sh.Name);
                if (_sheets.Count > 0) _sheet.SelectedIndex = 0;
                _stat.Text = _sheets.Count + " 个工作表 · " + Path.GetFileName(path);
                Show();
            }
            catch (Exception ex)
            {
                _stat.Text = "读取失败：" + ex.Message;
            }
        }

        void Show()
        {
            var idx = _sheet.SelectedIndex;
            if (idx < 0 || idx >= _sheets.Count) return;
            var sh = _sheets[idx];
            if (sh.Rows.Count == 0) { _grid.ItemsSource = null; return; }

            int cols = 0;
            foreach (var r in sh.Rows) cols = Math.Max(cols, r.Count);
            if (cols == 0) return;

            bool head = _header.IsChecked == true;
            var dt = new DataTable();
            for (int i = 0; i < cols; i++)
            {
                string name = "列" + (i + 1);
                if (head && i < sh.Rows[0].Count && sh.Rows[0][i].Trim().Length > 0) name = sh.Rows[0][i].Trim();
                while (dt.Columns.Contains(name)) name += "_";
                dt.Columns.Add(name);
            }
            int start = head ? 1 : 0;
            for (int r = start; r < sh.Rows.Count; r++)
            {
                var row = dt.NewRow();
                for (int i = 0; i < cols; i++)
                    row[i] = i < sh.Rows[r].Count ? sh.Rows[r][i] : "";
                dt.Rows.Add(row);
            }
            _grid.ItemsSource = dt.DefaultView;
            _stat.Text = string.Format("{0} 行 × {1} 列 · {2}", dt.Rows.Count, cols, sh.Name);
        }
    }
}
