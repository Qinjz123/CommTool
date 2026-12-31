using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace CommTool
{
    public class FileItem
    {
        ImageSource _ico;

        public string Name { get; set; }
        public string Dir { get; set; }
        public string Size { get; set; }
        public string Modified { get; set; }
        /// <summary>字节数，给「大小」列排序用（显示的是格式化后的 Size）。</summary>
        public long SizeBytes { get; set; }
        /// <summary>真实时间，给「修改时间」列排序用（显示的是 Modified）。</summary>
        public DateTime ModifiedTime { get; set; }
        /// <summary>这一条是文件夹（双击进入，大小列留空）。</summary>
        public bool IsDir { get; set; }
        public string Full { get { return Path.Combine(Dir, Name); } }

        /// <summary>系统文件图标，第一次显示时才去取。</summary>
        public ImageSource Icon
        {
            get
            {
                if (_ico == null) _ico = IsDir ? FileIcon.Folder : FileIcon.Get(Full);
                return _ico;
            }
        }
    }

    public class FilesPage : Grid, IConfigurable
    {
        TextBox _kw;
        DataGrid _grid;
        readonly ObservableCollection<FileItem> _rows = new ObservableCollection<FileItem>();
        readonly List<FileItem> _index = new List<FileItem>();
        TextBlock _statText, _idxText;
        CheckBox _ckOnlyDir, _ckOnlyFile, _ckHideExt;
        readonly List<FileItem> _hits = new List<FileItem>();
        volatile bool _indexing;
        int _indexCount;
        double _lastSec;
        bool _syncFilter;
        string _lastStat = "输入关键字后回车搜索";
        bool _warn;

        public FilesPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());

            if (Cfg.S.Files.Dirs.Count == 0)
            {
                var desk = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (desk.Length > 0) Cfg.S.Files.Dirs.Add(new DirItem(desk, true));
            }

            Children.Add(BuildBar());

            var body = BuildBody();
            body.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(body, 1);
            Children.Add(body);

            StartIndex();
        }

        FrameworkElement BuildBar()
        {
            _kw = Ui.Input(Cfg.S.Files.Keyword, 0, false);
            _kw.Height = 28;
            _kw.KeyDown += (s, e) => { if (e.Key == Key.Enter) DoSearch(); };

            var right = Ui.Row(6,
                Ui.Btn("搜索", true, false, (s, e) => DoSearch()),
                Ui.Btn("设置", false, false, (s, e) => OpenSettings()));
            var dp = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(right, Dock.Right);
            right.Margin = new Thickness(6, 0, 0, 0);
            dp.Children.Add(right);
            dp.Children.Add(_kw);
            return Ui.Panel(dp, 7);
        }

        FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _statText = Ui.Muted(_lastStat, 10.5);
            _ckOnlyDir = Ui.Chk("仅显示文件夹", Cfg.S.Files.OnlyDir, (on) => OnFilterChanged("dir", on));
            _ckOnlyFile = Ui.Chk("仅显示文件", Cfg.S.Files.OnlyFile, (on) => OnFilterChanged("file", on));
            _ckHideExt = Ui.Chk("隐藏后缀", Cfg.S.Files.HideExtOn, (on) => OnFilterChanged("hide", on));
            _ckOnlyDir.ToolTip = "只显示文件夹（与「仅显示文件」互斥）";
            _ckOnlyFile.ToolTip = "只显示文件；允许的后缀在「设置」中配置，留空表示不限";
            _ckHideExt.ToolTip = "按「设置」中「不显示的文件后缀」排除指定文件";

            var right = Ui.Row(6,
                Ui.Btn("打开所在目录", false, true, (s, e) => OpenDir()),
                Ui.Btn("复制路径", false, true, (s, e) => CopyPath()),
                Ui.Btn("重建索引", false, true, (s, e) => StartIndex()));
            var filters = Ui.Row(14, _ckOnlyDir, _ckOnlyFile, _ckHideExt);
            filters.Margin = new Thickness(0, 0, 14, 0);
            var head = new DockPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(right, Dock.Right);
            head.Children.Add(right);
            DockPanel.SetDock(filters, Dock.Right);
            head.Children.Add(filters);
            head.Children.Add(Ui.Row(8, Ui.Txt("搜索结果", 12.5, false, true, false), _statText));
            g.Children.Add(head);

            _grid = GridKit.Make();
            _grid.ItemsSource = _rows;
            _grid.Columns.Add(GridKit.IconText("名称", "Name", "Name", 240, 110));
            _grid.Columns.Add(GridKit.Text("路径", "Dir", new DataGridLength(1, DataGridLengthUnitType.Star), TextAlignment.Left));
            _grid.Columns.Add(GridKit.Text("大小", "Size", new DataGridLength(84), TextAlignment.Right, "SizeBytes"));
            _grid.Columns.Add(GridKit.Text("修改时间", "Modified", new DataGridLength(132), TextAlignment.Right, "ModifiedTime"));
            GridKit.Track(_grid, "files");
            _grid.MouseDoubleClick += (s, e) =>
            {
                var f = RowAt(e);
                if (f == null) return;          // 双击列头/空白处不算
                e.Handled = true;
                _grid.SelectedItem = f;
                OpenItem(f);
            };
            _grid.MouseRightButtonUp += (s, e) =>
            {
                var f = RowAt(e);
                if (f == null) return;
                _grid.SelectedItem = f;

                var cm = MenuKit.Build("执行", "打开所在目录", "复制路径");
                ((MenuItem)cm.Items[0]).Click += (a, b) => OpenItem(f);
                ((MenuItem)cm.Items[1]).Click += (a, b) => Reveal(f);
                ((MenuItem)cm.Items[2]).Click += (a, b) => { try { Clipboard.SetText(f.Full); } catch { } };
                cm.PlacementTarget = _grid;
                cm.IsOpen = true;
                e.Handled = true;
            };

            var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(0, 4, 0, 4), BorderThickness = new Thickness(1) };
            Ui.Res(box, Border.BackgroundProperty, Theme.KLog);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            box.Child = _grid;
            Grid.SetRow(box, 1);
            g.Children.Add(box);

            _idxText = Ui.Muted("正在建立索引…", 10);
            var foot = Ui.Bar(
                Ui.Muted("双击打开：文件用默认程序，文件夹直接进目录 · 右键可执行 / 定位 / 复制路径 · 关键字用空格分隔（多个为“且”）", 10),
                _idxText);
            foot.Margin = new Thickness(2, 8, 2, 0);
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);

            return Ui.Panel(g, 12);
        }

        // ---------------- 索引 ----------------
        void StartIndex()
        {
            if (_indexing) return;
            _indexing = true;
            lock (_index) { _index.Clear(); _indexCount = 0; }
            _idxText.Text = "正在建立索引…";
            var t = new Thread(IndexLoop) { IsBackground = true };
            t.Start();
        }

        void IndexLoop()
        {
            var stack = new Stack<string>();
            foreach (var r in Roots()) if (Directory.Exists(r)) stack.Push(r);
            int limit = 400000;

            while (stack.Count > 0 && _indexing)
            {
                var dir = stack.Pop();
                if (Cfg.S.Files.SkipSystem && IsSystemDir(dir)) continue;
                if (_indexCount >= limit) { _indexing = false; break; }
                AddIndexDir(dir);
                try
                {
                    foreach (var f in Directory.EnumerateFiles(dir))
                    {
                        FileInfo fi;
                        try { fi = new FileInfo(f); } catch { continue; }
                        var item = new FileItem
                        {
                            Name = fi.Name,
                            Dir = dir,
                            Size = FmtSize(fi.Length),
                            SizeBytes = fi.Length,
                            Modified = fi.LastWriteTime.ToString("yyyy/MM/dd HH:mm"),
                            ModifiedTime = fi.LastWriteTime
                        };
                        lock (_index)
                        {
                            _index.Add(item);
                            _indexCount = _index.Count;
                        }
                        if (_indexCount >= limit) { _indexing = false; break; }
                    }
                    if (Cfg.S.Files.SubDir)
                        foreach (var d in Directory.EnumerateDirectories(dir)) stack.Push(d);
                }
                catch { }

                if (_indexCount % 1000 < 60)
                    Dispatcher.BeginInvoke(new Action(UpdateIdx));
            }
            Dispatcher.BeginInvoke(new Action(() => { _indexing = false; UpdateIdx(); }));
        }

        /// <summary>把目录本身也进索引，这样按名字搜时文件夹能跟着出来一条。</summary>
        void AddIndexDir(string dir)
        {
            try
            {
                var di = new DirectoryInfo(dir);
                var name = di.Name;
                if (name.Length == 0) return;                   // 盘符根目录没有名字，跳过
                var item = new FileItem
                {
                    Name = name,
                    Dir = di.Parent != null ? di.Parent.FullName : dir,
                    IsDir = true,
                    Size = "",
                    SizeBytes = -1,                             // 排序时文件夹排在前面
                    Modified = di.LastWriteTime.ToString("yyyy/MM/dd HH:mm"),
                    ModifiedTime = di.LastWriteTime
                };
                lock (_index) { _index.Add(item); _indexCount = _index.Count; }
            }
            catch { }
        }

        void UpdateIdx()
        {
            _idxText.Text = string.Format("索引 {0} 项（文件 + 文件夹）{1}", _indexCount.ToString("N0"), _indexing ? " · 建立中…" : " · 已就绪");
            if (!_indexing && _warn)
                SetStat(_lastStat + " · 索引已就绪，可重新搜索", false);
        }

        /// <summary>就地提示，不弹窗、不抢焦点；琥珀色为语义色，不随主题变化。</summary>
        void SetStat(string text, bool warn)
        {
            _statText.Text = text;
            _warn = warn;
            if (warn) _statText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#C77B00"));
            else Ui.Res(_statText, TextBlock.ForegroundProperty, Theme.KMuted);
        }

        static bool IsSystemDir(string dir)
        {
            var d = dir.ToLower();
            return d.Contains("\\windows") || d.Contains("$recycle.bin") || d.Contains("system volume information")
                || d.Contains("\\program files") || d.Contains("\\programdata\\package cache");
        }

        string[] Roots()
        {
            var list = new List<string>();
            if (Cfg.S.Files.Scope == "all")
            {
                try
                {
                    foreach (var d in DriveInfo.GetDrives())
                    {
                        try { if (d.IsReady && d.DriveType == DriveType.Fixed) list.Add(d.RootDirectory.FullName); }
                        catch { }
                    }
                }
                catch { }
            }
            else
            {
                foreach (var d in Cfg.S.Files.Dirs)
                    if (d.On && d.Path.Trim().Length > 0) list.Add(d.Path.Trim());
            }
            if (list.Count == 0) list.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            return list.ToArray();
        }

        string ScopeText()
        {
            if (Cfg.S.Files.Scope == "all") return "所有分区 · 已配 " + Cfg.S.Files.Dirs.Count + " 个目录";
            int n = 0;
            foreach (var d in Cfg.S.Files.Dirs) if (d.On) n++;
            return "仅指定目录 · " + n + " 个目录";
        }

        static string FmtSize(long b)
        {
            if (b < 1024) return b + " B";
            if (b < 1024 * 1024) return (b / 1024) + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1024.0 / 1024.0).ToString("0.#") + " MB";
            return (b / 1024.0 / 1024 / 1024).ToString("0.#") + " GB";
        }

        // ---------------- 搜索 ----------------
        void DoSearch()
        {
            var raw = _kw.Text.Trim();
            Cfg.S.Files.Keyword = _kw.Text;
            Cfg.Save();
            _hits.Clear();
            _rows.Clear();

            if (raw.Length == 0)
            {
                _lastStat = "输入关键字后回车搜索";
                _lastSec = 0;
                SetStat(_lastStat, false);
                return;
            }
            var kws = raw.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < kws.Length; i++) kws[i] = kws[i].Replace("*", "");

            var sw = Stopwatch.StartNew();
            lock (_index)
            {
                foreach (var f in _index)
                {
                    if (Match(f.Name, kws))
                    {
                        _hits.Add(f);
                        if (_hits.Count >= 5000) break;
                    }
                }
            }
            sw.Stop();
            _lastSec = sw.Elapsed.TotalSeconds;
            RenderHits();
        }

        /// <summary>按「仅显示文件夹 / 仅显示文件 / 隐藏后缀」过滤已命中的结果，开关切换时无需重扫索引。</summary>
        void RenderHits()
        {
            if (_hits.Count == 0 && string.IsNullOrEmpty(_kw.Text.Trim()))
            {
                _rows.Clear();
                SetStat("输入关键字后回车搜索", false);
                return;
            }
            var f = Cfg.S.Files;
            var only = f.OnlyFile ? Exts(f.OnlyExt) : null;
            var hide = f.HideExtOn ? Exts(f.HideExt) : null;
            _rows.Clear();
            int hit = 0, dirs = 0;
            foreach (var it in _hits)
            {
                if (f.OnlyDir && !it.IsDir) continue;
                if (f.OnlyFile && it.IsDir) continue;
                if (!it.IsDir && only != null && only.Count > 0 && !HasExt(it.Name, only)) continue;
                if (!it.IsDir && hide != null && HasExt(it.Name, hide)) continue;
                _rows.Add(it);
                hit++;
                if (it.IsDir) dirs++;
                if (hit >= 500) break;
            }
            _lastStat = string.Format("{0} 项{3} · {1:0.00} 秒 · 范围：{2}", hit, _lastSec, ScopeText(),
                dirs > 0 ? (hit == dirs ? "（全部为文件夹）" : string.Format("（含 {0} 个文件夹）", dirs)) : "");
            if (_indexing)
            {
                int n;
                lock (_index) { n = _indexCount; }
                SetStat("索引建立中（已 " + n.ToString("N0") + " 项），结果可能不完整 · " + _lastStat, true);
            }
            else SetStat(_lastStat, false);
        }

        static List<string> Exts(string raw)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(raw)) return list;
            foreach (var p in raw.Split(new char[] { ',', ';', '，', '；', '|', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var e = p.Trim().ToLowerInvariant();
                if (e.Length == 0) continue;
                if (e[0] != '.') e = "." + e;
                list.Add(e);
            }
            return list;
        }

        static bool HasExt(string name, List<string> exts)
        {
            for (int i = 0; i < exts.Count; i++)
                if (name.EndsWith(exts[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        void OnFilterChanged(string which, bool on)
        {
            if (_syncFilter) return;
            _syncFilter = true;
            try
            {
                var f = Cfg.S.Files;
                if (which == "dir")
                {
                    f.OnlyDir = on;
                    if (on) { f.OnlyFile = false; _ckOnlyFile.IsChecked = false; }
                }
                else if (which == "file")
                {
                    f.OnlyFile = on;
                    if (on) { f.OnlyDir = false; _ckOnlyDir.IsChecked = false; }
                }
                else f.HideExtOn = on;
                Cfg.Save();
                RenderHits();
            }
            finally { _syncFilter = false; }
        }

        static bool Match(string name, string[] kws)
        {
            for (int i = 0; i < kws.Length; i++)
                if (name.IndexOf(kws[i], StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        }

        FileItem Selected()
        {
            return _grid.SelectedItem as FileItem;
        }

        /// <summary>鼠标点在哪个行上；点在列头、滚动条或空白处返回 null。</summary>
        FileItem RowAt(MouseButtonEventArgs e)
        {
            return RowAt(e.GetPosition(_grid));
        }

        FileItem RowAt(Point p)
        {
            var d = _grid.InputHitTest(p) as DependencyObject;
            while (d != null && !(d is DataGridRow)) d = VisualTreeHelper.GetParent(d);
            var row = d as DataGridRow;
            return row == null ? null : row.Item as FileItem;
        }

        /// <summary>文件用默认程序打开，文件夹直接进目录。</summary>
        void OpenItem(FileItem f)
        {
            if (f == null) return;
            try { Process.Start(f.Full); }
            catch (Exception ex) { Overlay.Error("打开失败：" + ex.Message); }
        }

        /// <summary>在资源管理器里定位：文件选中它，文件夹选中它的父目录并高亮它。</summary>
        void Reveal(FileItem f)
        {
            if (f == null) return;
            try
            {
                if (f.IsDir)
                {
                    var parent = Path.GetDirectoryName(f.Full);
                    if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                        Process.Start("explorer.exe", "/select,\"" + f.Full + "\"");
                    else
                        Process.Start(f.Full);          // 盘符根目录没有父目录，直接打开
                }
                else Process.Start("explorer.exe", "/select,\"" + f.Full + "\"");
            }
            catch (Exception ex) { Overlay.Error(ex.Message); }
        }

        void OpenDir()
        {
            var f = Selected();
            if (f == null) { Overlay.Error("请先选中一行"); return; }
            Reveal(f);
        }

        void CopyPath()
        {
            var f = Selected();
            if (f == null) { Overlay.Error("请先选中一行"); return; }
            try { Clipboard.SetText(f.Full); } catch { }
        }

        public void OpenConfig() { OpenSettings(); }

        // ---------------- 设置 ----------------
        void OpenSettings()
        {
            var f = Cfg.S.Files;

            var cbScope = Ui.Combo(new string[] { "所有分区", "仅指定目录" }, f.Scope == "all" ? "所有分区" : "仅指定目录");
            var ckSub = Ui.Chk("包含子目录", f.SubDir);
            var ckSkip = Ui.Chk("跳过系统目录与隐藏文件", f.SkipSystem);
            var tbOnlyExt = Ui.Input(f.OnlyExt);
            tbOnlyExt.Height = 28;
            var tbHideExt = Ui.Input(f.HideExt);
            tbHideExt.Height = 28;

            var listHost = new StackPanel();
            var items = new List<DirRow>();

            Action rebuild = null;
            rebuild = () =>
            {
                listHost.Children.Clear();
                items.Clear();
                foreach (var d in f.Dirs) listHost.Children.Add(MakeDirRow(d, listHost, rebuild, items));
            };
            rebuild();

            var btnAdd = Ui.Btn("添加目录…", false, true, (s, e) =>
            {
                var dlg = new System.Windows.Forms.FolderBrowserDialog();
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    f.Dirs.Add(new DirItem(dlg.SelectedPath, true));
                    cbScope.SelectedItem = "仅指定目录";
                    rebuild();
                }
            });

            btnAdd.HorizontalAlignment = HorizontalAlignment.Left;

            var body = Ui.Col(0,
                Overlay.Sec("搜索范围"),
                Overlay.Form(2, new string[] { "范围", "" }, new FrameworkElement[] { cbScope, new Border() }),
                Overlay.Sec("指定目录（可填多个，勾选的才参与搜索）"),
                listHost,
                btnAdd,
                Overlay.Sec("选项"),
                Ui.Col(8, ckSub, ckSkip),
                Overlay.Sec("文件后缀过滤（逗号 / 分号分隔，带不带点均可；仅对文件生效）"),
                Overlay.Form(1,
                    new string[] { "「仅显示文件」时允许的后缀（留空表示不限）", "「隐藏后缀」时不显示的后缀" },
                    new FrameworkElement[] { tbOnlyExt, tbHideExt }));

            Overlay.Show("文件搜索设置", "保存后缓存到本机注册表，下次打开自动加载", body, () =>
            {
                f.Scope = Str(cbScope) == "所有分区" ? "all" : "dirs";
                f.ScopeExplicit = true;
                f.SubDir = ckSub.IsChecked == true;
                f.SkipSystem = ckSkip.IsChecked == true;
                f.OnlyExt = tbOnlyExt.Text.Trim();
                f.HideExt = tbHideExt.Text.Trim();
                foreach (var r in items) r.Apply();
                Cfg.Save();
                StartIndex();
                RenderHits();
            }, () =>
            {
                Cfg.S.Files = new FilesCfg();
                Cfg.Save();
                _ckOnlyDir.IsChecked = false;
                _ckOnlyFile.IsChecked = false;
                _ckHideExt.IsChecked = false;
                StartIndex();
                RenderHits();
            });
        }

        FrameworkElement MakeDirRow(DirItem d, StackPanel host, Action rebuild, List<DirRow> items)
        {
            var ck = Ui.Chk("", d.On);
            ck.Margin = new Thickness(0, 0, 8, 0);
            var tb = Ui.Input(d.Path, 0, false);
            tb.Height = 28;
            var del = Ui.Btn("×", false, true, null);
            del.Width = 26;

            var row = new DirRow { Item = d, Ck = ck, Tb = tb, Owner = d };
            del.Click += (s, e) =>
            {
                Cfg.S.Files.Dirs.Remove(d);
                rebuild();
            };

            var dp = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(ck, Dock.Left);
            DockPanel.SetDock(del, Dock.Right);
            dp.Children.Add(ck);
            dp.Children.Add(del);
            dp.Children.Add(tb);
            row.Children.Add(dp);
            items.Add(row);
            return row;
        }

        class DirRow : StackPanel
        {
            public DirItem Item;
            public CheckBox Ck;
            public TextBox Tb;
            public DirItem Owner;
            public void Apply()
            {
                if (Item == null) return;
                Item.Path = Tb.Text.Trim();
                Item.On = Ck.IsChecked == true;
            }
        }

        static string Str(SelectBox c) { return c.SelectedItem == null ? "" : c.SelectedItem.ToString(); }
    }

}
