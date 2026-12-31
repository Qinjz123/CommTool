using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CommTool
{
    public class HitItem
    {
        ImageSource _ico;

        public string File { get; set; }
        public string Line { get; set; }
        public string Text { get; set; }
        public string Full { get; set; }
        /// <summary>行号的数字形式，给「行」列排序用。</summary>
        public int LineNo { get; set; }

        /// <summary>系统文件图标，第一次显示时才去取。</summary>
        public ImageSource Icon
        {
            get
            {
                if (_ico == null) _ico = FileIcon.Get(Full);
                return _ico;
            }
        }
    }

    public class SearchPage : Grid
    {
        TextBox _dir, _ext, _kw;
        CheckBox _skipBin;
        DataGrid _grid;
        TextBlock _stat, _status;
        Button _btnStart;
        readonly ObservableCollection<HitItem> _rows = new ObservableCollection<HitItem>();
        volatile bool _running;
        int _scanned;
        int _found;
        int _skipped;
        const int MaxHits = 20000;

        public SearchPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());

            Children.Add(BuildConfig());

            var body = BuildBody();
            body.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(body, 1);
            Children.Add(body);
        }

        FrameworkElement BuildConfig()
        {
            _dir = Ui.Input(Last("search.dir", DefaultDir()), 0, false);
            var btnPick = Ui.Btn("选择…", (s, e) => PickDir());
            _ext = Ui.Input(Last("search.ext", "*.log"), 110, true);
            _kw = Ui.Input("", 0, false);
            _btnStart = Ui.BtnPri("开始搜索", (s, e) => { if (_running) Stop(); else Start(); });

            var row1 = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 8) };
            var l1 = Ui.Label("搜索目录");
            l1.Width = 62;
            l1.Margin = new Thickness(0, 0, 8, 0);
            l1.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(l1, Dock.Left);
            DockPanel.SetDock(btnPick, Dock.Right);
            btnPick.Margin = new Thickness(8, 0, 0, 0);
            var l3 = Ui.Label("后缀");
            l3.Margin = new Thickness(12, 0, 8, 0);
            l3.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_ext, Dock.Right);
            DockPanel.SetDock(l3, Dock.Right);
            row1.Children.Add(l1);
            row1.Children.Add(btnPick);
            row1.Children.Add(_ext);
            row1.Children.Add(l3);
            row1.Children.Add(_dir);

            var row2 = new DockPanel { LastChildFill = true };
            var l2 = Ui.Label("搜索内容");
            l2.Width = 62;
            l2.Margin = new Thickness(0, 0, 8, 0);
            l2.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(l2, Dock.Left);
            DockPanel.SetDock(_btnStart, Dock.Right);
            _btnStart.Margin = new Thickness(8, 0, 0, 0);
            _skipBin = Ui.Chk("跳过二进制文件", Last("search.skipbin", "1") == "1");
            _skipBin.Margin = new Thickness(12, 0, 2, 0);
            _skipBin.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_skipBin, Dock.Right);
            row2.Children.Add(l2);
            row2.Children.Add(_btnStart);
            row2.Children.Add(_skipBin);
            row2.Children.Add(_kw);

            var sp = new StackPanel();
            sp.Children.Add(row1);
            sp.Children.Add(row2);

            // 改完就记，不用等点搜索
            _dir.LostFocus += (s, e) => { var d = _dir.Text.Trim(); if (Directory.Exists(d)) Remember(d, _ext.Text.Trim(), _skipBin.IsChecked == true); };
            _ext.LostFocus += (s, e) => { var d = _dir.Text.Trim(); if (Directory.Exists(d)) Remember(d, _ext.Text.Trim(), _skipBin.IsChecked == true); };
            _skipBin.Click += (s, e) => { var d = _dir.Text.Trim(); if (Directory.Exists(d)) Remember(d, _ext.Text.Trim(), _skipBin.IsChecked == true); };

            return Ui.Panel(sp, 12);
        }

        FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _stat = Ui.Muted("0 条记录", 10.5);
            var head = Ui.Bar(Ui.Row(8, Ui.Txt("搜索结果", 12.5, false, true, false), _stat),
                Ui.Btn("打开文件", false, true, (s, e) => OpenHit()));
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            _grid = GridKit.Make();
            _grid.ItemsSource = _rows;
            _grid.Columns.Add(GridKit.IconText("文件", "File", "File", 210, 100));
            _grid.Columns.Add(GridKit.Text("行", "Line", new DataGridLength(64), TextAlignment.Right, "LineNo", 44,
                new Thickness(0, 0, 8, 0)));
            _grid.Columns.Add(GridKit.Text("内容", "Text", new DataGridLength(1, DataGridLengthUnitType.Star), TextAlignment.Left,
                null, 60, new Thickness(6, 0, 0, 0)));
            GridKit.Track(_grid, "search");
            _grid.MouseDoubleClick += (s, e) => OpenHit();

            var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 4, 0, 4), BorderThickness = new Thickness(1) };
            Ui.Res(box, Border.BackgroundProperty, Theme.KLog);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            box.Child = _grid;
            Grid.SetRow(box, 1);
            g.Children.Add(box);

            _status = Ui.Muted("选择目录、填好后缀与内容后开始搜索", 10);
            var foot = Ui.Bar(_status, Ui.Muted("双击一行用默认程序打开文件", 10));
            foot.Margin = new Thickness(2, 8, 2, 0);
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);

            return Ui.Panel(g, 12);
        }

        static string DefaultDir()
        {
            foreach (var d in Cfg.S.Files.Dirs) if (d.On && d.Path.Trim().Length > 0) return d.Path;
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        /// <summary>取上次用过的值（存注册表 Ui 字典），没有就用默认。</summary>
        static string Last(string key, string def)
        {
            string v;
            return Cfg.S.Ui.TryGetValue(key, out v) && !string.IsNullOrEmpty(v) ? v : def;
        }

        void Remember(string dir, string ext, bool skipBin)
        {
            Cfg.S.Ui["search.dir"] = dir;
            Cfg.S.Ui["search.ext"] = ext;
            Cfg.S.Ui["search.skipbin"] = skipBin ? "1" : "0";
            Cfg.Save();
        }

        void PickDir()
        {
            var dlg = new System.Windows.Forms.FolderBrowserDialog();
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                _dir.Text = dlg.SelectedPath;
                Remember(dlg.SelectedPath, _ext.Text.Trim(), _skipBin.IsChecked == true);
            }
        }

        void Start()
        {
            var dir = _dir.Text.Trim();
            var kw = _kw.Text.Trim();
            var ext = FixPunct(_ext.Text.Trim());
            _ext.Text = ext;
            bool skipBin = _skipBin.IsChecked == true;
            if (!Directory.Exists(dir)) { Overlay.Error("目录不存在：" + dir); return; }
            if (kw.Length == 0) { Overlay.Error("请填写搜索内容"); return; }
            Remember(dir, ext, skipBin);

            _rows.Clear();
            _scanned = 0;
            _found = 0;
            _skipped = 0;
            _running = true;
            _btnStart.Content = "停止";
            _btnStart.Style = Ui.BtnStyle(false, false);
            _status.Text = "正在搜索…";

            var t = new Thread(() => Loop(dir, kw, ext, skipBin)) { IsBackground = true };
            t.Start();
        }

        void Stop()
        {
            _running = false;
            _btnStart.Content = "开始搜索";
            _btnStart.Style = Ui.BtnStyle(true, false);
            _status.Text = "已停止 · 共 " + _rows.Count + " 条";
        }

        void Loop(string dir, string kw, string ext, bool skipBin)
        {
            var files = new List<string>();
            try { Collect(dir, ext, files); }
            catch { }

            var batch = new List<HitItem>();
            bool truncated = false;

            foreach (var f in files)
            {
                if (!_running || truncated) break;
                _scanned++;

                List<HitItem> hits = null;
                bool wasBin;
                try { hits = ScanFile(f, kw, skipBin, out wasBin); }
                catch { wasBin = false; }
                if (wasBin) _skipped++;

                if (hits != null && hits.Count > 0)
                {
                    foreach (var h in hits)
                    {
                        if (_found >= MaxHits) { truncated = true; break; }
                        batch.Add(h);
                        _found++;
                    }
                    Flush(batch);
                }

                if (_scanned % 20 == 0)
                    Dispatcher.BeginInvoke(new Action(() => _status.Text = string.Format("已扫描 {0} 个文件 · 命中 {1} 条", _scanned, _rows.Count)));
            }

            Flush(batch);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _running = false;
                _btnStart.Content = "开始搜索";
                _btnStart.Style = Ui.BtnStyle(true, false);
                string skip = _skipped > 0 ? string.Format(" · 跳过 {0} 个二进制", _skipped) : "";
                if (truncated)
                    _status.Text = string.Format("完成 · 扫描 {0} 个文件{1} · 命中已达上限 {2} 条，请缩小范围", _scanned, skip, _rows.Count);
                else
                    _status.Text = string.Format("完成 · 扫描 {0} 个文件{1} · 命中 {2} 条", _scanned, skip, _rows.Count);
            }));
        }

        /// <summary>把一批命中一次性丢给界面，逐条 BeginInvoke 上万次会把 UI 拖死。</summary>
        void Flush(List<HitItem> batch)
        {
            if (batch.Count == 0) return;
            var copy = batch.ToArray();
            batch.Clear();
            Dispatcher.BeginInvoke(new Action(() =>
            {
                foreach (var h in copy) _rows.Add(h);
                _stat.Text = _rows.Count + " 条记录";
            }));
        }

        /// <summary>
        /// 扫一个文件。编码先猜，猜成 UTF-8 但读到非法字节时整篇退回 GBK 重扫，
        /// 避免「鍦ㄧ嚎」这种把 UTF-8 当 GBK 读的乱码。
        /// </summary>
        static List<HitItem> ScanFile(string f, string kw, bool skipBinary, out bool wasBinary)
        {
            var hits = new List<HitItem>();
            bool binary;
            var enc = TextEnc.Detect(f, out binary);
            wasBinary = binary;
            if (binary && skipBinary) return hits;

            try { ReadLines(f, enc, kw, hits, binary); }
            catch (DecoderFallbackException)
            {
                if (ReferenceEquals(enc, TextEnc.Gbk)) throw;
                hits.Clear();
                ReadLines(f, TextEnc.Gbk, kw, hits, binary);
            }
            return hits;
        }

        static void ReadLines(string f, Encoding enc, string kw, List<HitItem> hits, bool binary)
        {
            using (var sr = new StreamReader(f, enc, true))
            {
                int no = 0;
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    no++;
                    if (line.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                        hits.Add(new HitItem
                        {
                            File = Path.GetFileName(f),
                            Full = f,
                            Line = no.ToString(),
                            LineNo = no,
                            Text = binary ? TextEnc.Clean(line.Trim(), 800) : line.Trim()
                        });
                }
            }
        }

        /// <summary>中文输入法下容易打出全角句号（*.。log），这里统一成半角，否则一个文件都匹配不到。</summary>
        static string FixPunct(string s)
        {
            return s.Replace('。', '.').Replace('｡', '.').Replace('＊', '*')
                    .Replace('；', ';').Replace('，', ',');
        }

        static void Collect(string dir, string ext, List<string> outp)
        {
            if (outp.Count > 20000) return;
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    if (ext.Length == 0 || ext == "*" || ext == "*.*") outp.Add(f);
                    else
                    {
                        var patterns = ext.Split(new char[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (var p in patterns)
                        {
                            var pat = p.Trim();
                            if (pat.Length == 0) continue;
                            if (pat.StartsWith("*."))
                            {
                                if (f.EndsWith(pat.Substring(1), StringComparison.OrdinalIgnoreCase)) { outp.Add(f); break; }
                            }
                            else if (string.Equals(Path.GetExtension(f), pat, StringComparison.OrdinalIgnoreCase)) { outp.Add(f); break; }
                        }
                    }
                }
                foreach (var d in Directory.EnumerateDirectories(dir)) Collect(d, ext, outp);
            }
            catch { }
        }

        void OpenHit()
        {
            var h = _grid.SelectedItem as HitItem;
            if (h == null) { Overlay.Error("请先选中一行"); return; }
            try { Process.Start(h.Full); }
            catch (Exception ex) { Overlay.Error(ex.Message); }
        }
    }
}
