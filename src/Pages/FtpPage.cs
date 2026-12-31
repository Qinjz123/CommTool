using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CommTool
{
    /// <summary>FTP 原始命令日志行：TX / RX / SYS / ERR 分色，RX 响应码 2xx / 3xx / 5xx 高亮。</summary>
    public class FtpLogLine : TextBlock
    {
        public FtpLogLine()
        {
            FontFamily = Ui.Mono;
            FontSize = 11.5;
            TextWrapping = TextWrapping.Wrap;
            LineHeight = 18;
            DataContextChanged += (s, e) => Build();
        }

        void Build()
        {
            Inlines.Clear();
            var it = DataContext as LogEntry;
            if (it == null) return;

            var t = new Run(it.Time + " ");
            t.SetResourceReference(TextElement.ForegroundProperty, Theme.KMuted);
            var tag = new Run(Pad(it.Dir));
            tag.FontWeight = FontWeights.SemiBold;
            string tagKey = Theme.KSys;
            if (it.Dir == "TX") tagKey = Theme.KTx;
            else if (it.Dir == "RX") tagKey = Theme.KRx;
            else if (it.Dir == "ERR") tagKey = Theme.KWarn;
            tag.SetResourceReference(TextElement.ForegroundProperty, tagKey);
            Inlines.Add(t);
            Inlines.Add(tag);

            string body = it.Text ?? "";
            if (it.Dir == "RX" && body.Length >= 3)
            {
                string code = body.Substring(0, 3);
                int n;
                if (int.TryParse(code, out n))
                {
                    string ck = n >= 500 || n >= 400 ? Theme.KWarn : (n >= 300 ? Theme.KAccent : Theme.KOk);
                    var cr = new Run(code);
                    cr.FontWeight = FontWeights.SemiBold;
                    cr.SetResourceReference(TextElement.ForegroundProperty, ck);
                    Inlines.Add(cr);
                    body = body.Substring(3);
                }
            }
            var c = new Run(body);
            c.SetResourceReference(TextElement.ForegroundProperty, it.Dir == "ERR" ? Theme.KWarn : Theme.KText);
            Inlines.Add(c);
        }

        static string Pad(string s)
        {
            if (string.IsNullOrEmpty(s)) return "    ";
            return s.Length >= 4 ? s + " " : s.PadRight(4) + " ";
        }
    }

    /// <summary>传输队列里的一条任务</summary>
    public class FtpJob
    {
        public string Dir;
        public string Name;
        public string State = "等待";
        public int Pct;
        public string Speed = "";
        public bool Done;
        public bool Err;
    }

    /// <summary>
    /// FTP 调试工具：连接配置 / 远程目录 / 传输队列 / 原始命令日志与手动命令 /
    /// 定时拉取与定时上传（默认收起，按需开启，收起即停用）。
    /// </summary>
    public class FtpPage : Grid, IClosable, IConfigurable
    {
        readonly object _sync = new object();
        FtpClient _ftp;
        bool _connected, _busyConn;
        string _curPath = "/";
        string _filterExt = "";
        int _rxBytes, _txBytes;
        readonly List<FtpItem> _items = new List<FtpItem>();
        readonly ObservableCollection<LogEntry> _logs = new ObservableCollection<LogEntry>();
        readonly List<FtpJob> _jobs = new List<FtpJob>();
        readonly Dictionary<string, Border> _filters = new Dictionary<string, Border>();
        readonly HashSet<string> _seenPull = new HashSet<string>();
        readonly HashSet<string> _seenPush = new HashSet<string>();
        DispatcherTimer _tick;

        // 顶栏 / 连接行 / 路径行
        Border _cfgChip, _btnSched, _status, _histDrawer;
        Grid _schedBox;
        Ellipse _schedDot;
        TextBlock _schedLabel;
        StackPanel _connStat;
        TextBlock _modeHint;
        SelectBox _typeSel;
        Button _btnRefresh, _btnConn, _btnUp, _btnGo;
        TextBox _pathBox;
        TextBlock _stMsg, _stDetail, _stStat;

        // 定时双卡片
        Border _pullCard, _pushCard, _swPull, _swPush, _pBar, _uBar;
        TextBox _pInt, _pPat, _pFtpDir, _pLocalDir, _uInt, _uPat, _uLocalDir, _uFtpDir;
        TextBlock _pNext, _pLast, _uNext, _uLast;
        CheckBox _uDelLocal;
        int _pLeft = 60, _uLeft = 60;
        string _pLastTime = "", _uLastTime = "";
        int _pLastCount, _uLastCount;

        // 列表 / 队列 / 日志
        DataGrid _grid;
        TextBlock _fileCnt, _selCnt, _curDirLabel, _qCnt, _logCnt;
        StackPanel _qHost;
        ListBox _logList;
        TextBox _cmdInput;
        Button _btnMkdir, _btnRen, _btnDel, _btnDlSel, _btnUpLoad;

        class TaskState
        {
            public bool On;
            public int Left;
            public int Interval;
            public string Last = "";
            public int Count;
            public bool Busy;
        }
        readonly Dictionary<string, TaskState> _tasks = new Dictionary<string, TaskState>();

        public FtpPage()
        {
            var f = Cfg.S.Ftp;
            _curPath = string.IsNullOrEmpty(f.Path) ? "/" : f.Path;
            _pLeft = f.Pull.Interval;
            _uLeft = f.Push.Interval;
            _tasks["pull"] = new TaskState { On = f.ShowSched && f.Pull.Enabled, Left = _pLeft, Interval = f.Pull.Interval };
            _tasks["push"] = new TaskState { On = f.ShowSched && f.Push.Enabled, Left = _uLeft, Interval = f.Push.Interval };

            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Children.Add(BuildTitle());
            var conn = BuildConnBar();
            Grid.SetRow(conn, 1);
            Children.Add(conn);
            var path = BuildPathBar();
            Grid.SetRow(path, 2);
            Children.Add(path);
            var sched = BuildSched();
            Grid.SetRow(sched, 3);
            Children.Add(sched);
            var mid = BuildMid();
            Grid.SetRow(mid, 4);
            Children.Add(mid);
            var status = BuildStatus();
            Grid.SetRow(status, 5);
            Children.Add(status);

            // 历史抽屉盖在页面右侧
            _histDrawer = BuildHistory();
            Children.Add(_histDrawer);

            _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _tick.Tick += OnTick;
            _tick.Start();

            RefreshChip();
            RenderFiles();
            RenderQueue();
            RenderAllTasks();
            Log("SYS", "FTP 工具就绪 · 需要定时拉取 / 上传时点右上「定时任务」展开");
            if (f.ShowSched) ApplySched(true, false);
        }

        // ==================== 顶栏 ====================
        FrameworkElement BuildTitle()
        {
            _btnSched = MakeToggle("定时任务", (s, e) => ApplySched(!Cfg.S.Ftp.ShowSched, true));
            var hist = Ui.Btn("历史", (s, e) => _histDrawer.Visibility = _histDrawer.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
            var set = Ui.Btn("连接设置", (s, e) => OpenSettings());

            var dp = Ui.Bar(
                Ui.Row(10, Ui.Txt("FTP 工具", 15, false, true, false),
                       Ui.Muted("FTP / FTPS · PASV / PORT · 原始命令调试", 11)),
                Ui.Row(6, _btnSched, hist, set));
            return Ui.Panel(dp, 7);
        }

        Border MakeToggle(string text, MouseButtonEventHandler click)
        {
            _schedDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
            Ui.Res(_schedDot, Shape.FillProperty, Theme.KMuted);
            _schedLabel = Ui.Txt(text, 12, true, false, false);
            var b = new Border
            {
                Height = 30,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 0, 12, 0),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = Ui.Row(0, _schedDot, _schedLabel),
                ToolTip = "按需开启定时拉取 / 定时上传；收起时自动停用"
            };
            Ui.Res(b, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(b, Border.BorderBrushProperty, Theme.KLine);
            b.MouseLeftButtonUp += click;
            b.MouseEnter += (s, e) => { if (!Cfg.S.Ftp.ShowSched) Ui.Res(b, Border.BackgroundProperty, Theme.KSurface2); };
            b.MouseLeave += (s, e) => { if (!Cfg.S.Ftp.ShowSched) Ui.Res(b, Border.BackgroundProperty, Theme.KSurface); };
            return b;
        }

        // ==================== 连接行 ====================
        FrameworkElement BuildConnBar()
        {
            _cfgChip = Ui.Chip("");
            _cfgChip.Cursor = Cursors.Hand;
            _cfgChip.ToolTip = "点击修改连接设置";
            _cfgChip.MouseLeftButtonUp += (s, e) => OpenSettings();

            _connStat = Ui.Stat("未连接", false);
            _typeSel = Ui.Combo(new string[] { "二进制 TYPE I", "文本 TYPE A" }, "二进制 TYPE I", 128, OnTypeChanged);
            _btnRefresh = Ui.Btn("刷新", false, false, (s, e) => Refresh());
            _btnRefresh.IsEnabled = false;
            _btnConn = Ui.BtnPri("连接", (s, e) => ToggleConnect());

            _modeHint = Ui.Muted(Cfg.S.Ftp.TransMode == "A" ? "TYPE A · 文本" : "TYPE I · 二进制", 11.5);
            _typeSel.SelectedItem = Cfg.S.Ftp.TransMode == "A" ? "文本 TYPE A" : "二进制 TYPE I";
            var dp = Ui.Bar(
                Ui.Row(10, _cfgChip, _connStat, _modeHint),
                Ui.Row(6, _typeSel, _btnRefresh, _btnConn));
            dp.Margin = new Thickness(0, 8, 0, 0);
            return Ui.Panel(dp, 7);
        }

        void OnTypeChanged(string sel)
        {
            char mode = sel.StartsWith("文本") ? 'A' : 'I';
            Cfg.S.Ftp.TransMode = mode.ToString();
            Cfg.Save();
            if (_modeHint != null) _modeHint.Text = mode == 'A' ? "TYPE A · 文本" : "TYPE I · 二进制";
            if (!_connected) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (_sync)
                {
                    if (!_connected) return;
                    try { _ftp.Type(mode); }
                    catch (Exception ex) { UI(() => Log("ERR", "TYPE 失败：" + ex.Message)); }
                }
            });
        }

        // ==================== 路径行 ====================
        FrameworkElement BuildPathBar()
        {
            _btnUp = Ui.Btn("↑ 上级", false, true, (s, e) => Cd(ParentOf(_curPath)));
            _btnUp.IsEnabled = false;
            _pathBox = Ui.Input(_curPath, 0, true);
            _btnGo = Ui.Btn("转到", false, true, (s, e) => Cd(_pathBox.Text.Trim()));
            _btnGo.IsEnabled = false;
            _pathBox.KeyDown += (s, e) => { if (e.Key == Key.Enter && _connected) Cd(_pathBox.Text.Trim()); };

            var filters = Ui.Row(4, Ui.Muted("筛选", 11));
            string[] exts = new string[] { "", ".txt", ".csv", ".xml", ".pdf" };
            string[] names = new string[] { "全部", "*.txt", "*.csv", "*.xml", "*.pdf" };
            for (int i = 0; i < exts.Length; i++)
            {
                string ext = exts[i];
                var b = new Border
                {
                    Height = 24,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(8, 0, 8, 0),
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    Child = Ui.Txt(names[i], 10.5, false, false, true)
                };
                b.MouseLeftButtonUp += (s, e) =>
                {
                    _filterExt = ext;
                    foreach (var kv in _filters) StyleFilter(kv.Value, kv.Key == ext);
                    RenderFiles();
                };
                _filters[ext] = b;
                filters.Children.Add(b);
            }
            StyleFilter(_filters[""], true);

            var dp = Ui.Bar(Ui.Row(6, _btnUp, _pathBox, _btnGo), filters);
            dp.Margin = new Thickness(0, 8, 0, 0);
            return Ui.Panel(dp, 7);
        }

        void StyleFilter(Border b, bool on)
        {
            Ui.Res(b, Border.BackgroundProperty, on ? Theme.KAccentSoft : Theme.KSurface);
            Ui.Res(b, Border.BorderBrushProperty, on ? Theme.KAccentLine : Theme.KLine);
            Ui.Res(((TextBlock)b.Child), TextBlock.ForegroundProperty, on ? Theme.KAccent : Theme.KMuted);
        }

        // ==================== 定时双卡片 ====================
        FrameworkElement BuildSched()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var pull = BuildTaskCard(true);
            var push = BuildTaskCard(false);
            g.Children.Add(pull);
            Grid.SetColumn(push, 1);
            push.Margin = new Thickness(10, 0, 0, 0);
            g.Children.Add(push);
            g.Margin = new Thickness(0, 8, 0, 0);
            g.Visibility = Visibility.Collapsed;
            _schedBox = g;
            return g;
        }

        Border BuildTaskCard(bool pull)
        {
            var f = Cfg.S.Ftp;
            var tc = pull ? f.Pull : f.Push;
            var sw = MakeSwitch(pull ? _tasks["pull"].On : _tasks["push"].On,
                on => ToggleTask(pull, on));
            if (pull) _swPull = sw; else _swPush = sw;

            var intBox = Ui.Input(tc.Interval.ToString(), 58, true);
            var patBox = Ui.Input(tc.Pattern, 96, true);
            var ftpDir = Ui.Input(tc.FtpDir, 0, true);
            var localDir = Ui.Input(tc.LocalDir, 0, true);
            var btnBrowse = Ui.Btn("浏览", false, true, (s, e) => BrowseDir(localDir));

            var row1 = Ui.Row(6, Ui.Muted("间隔（秒）", 11), intBox, Ui.Muted("文件名", 11), patBox);
            var row2 = new Grid { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) };
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition());
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row2.ColumnDefinitions.Add(new ColumnDefinition());
            row2.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lb1 = Ui.Muted(pull ? "FTP 目录" : "本地目录", 11);
            var lb2 = Ui.Muted(pull ? "本地目录" : "FTP 目录", 11);
            lb1.Margin = new Thickness(0, 0, 6, 0);
            lb2.Margin = new Thickness(8, 0, 6, 0);
            btnBrowse.Margin = new Thickness(6, 0, 0, 0);
            var tb1 = pull ? ftpDir : localDir;
            var tb2 = pull ? localDir : ftpDir;
            Grid.SetColumn(lb1, 0); row2.Children.Add(lb1);
            Grid.SetColumn(tb1, 1); row2.Children.Add(tb1);
            Grid.SetColumn(lb2, 2); row2.Children.Add(lb2);
            Grid.SetColumn(tb2, 3); row2.Children.Add(tb2);
            Grid.SetColumn(btnBrowse, 4); row2.Children.Add(btnBrowse);

            // 倒计时进度条（固定轨道宽度，按剩余时间填内部色块）
            var next = Ui.Muted("已停用", 10.5);
            var last = Ui.Muted("尚未执行", 10.5);
            var track = new Border { Width = 110, Height = 4, CornerRadius = new CornerRadius(2), BorderThickness = new Thickness(0) };
            Ui.Res(track, Border.BackgroundProperty, Theme.KLine);
            var bar = new Border { Width = 0, Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
            Ui.Res(bar, Border.BackgroundProperty, Theme.KAccent);
            track.Child = bar;

            var prog = new DockPanel { Margin = new Thickness(0, 7, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(last, Dock.Right);
            prog.Children.Add(last);
            prog.Children.Add(Ui.Row(8, next, track));

            var chkDel = Ui.Chk("成功后删除本地文件", !pull && tc.DeleteLocalAfter);
            var btnNow = Ui.Btn(pull ? "立即拉取" : "立即上传", true, false,
                (s, e) => { if (pull) RunTask(true, true); else RunTask(false, true); });

            var foot = new DockPanel { Margin = new Thickness(0, 7, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(btnNow, Dock.Right);
            foot.Children.Add(btnNow);
            foot.Children.Add(pull ? (FrameworkElement)Ui.Muted("去重下载 · 不删 FTP 端文件", 11) : chkDel);

            if (pull)
            {
                _pInt = intBox; _pPat = patBox; _pFtpDir = ftpDir; _pLocalDir = localDir;
                _pNext = next; _pLast = last; _pBar = bar;
            }
            else
            {
                _uInt = intBox; _uPat = patBox; _uFtpDir = ftpDir; _uLocalDir = localDir;
                _uNext = next; _uLast = last; _uBar = bar; _uDelLocal = chkDel;
            }

            intBox.LostFocus += (s, e) => SaveTaskCfg(pull);
            patBox.LostFocus += (s, e) => SaveTaskCfg(pull);
            ftpDir.LostFocus += (s, e) => SaveTaskCfg(pull);
            localDir.LostFocus += (s, e) => SaveTaskCfg(pull);
            chkDel.Checked += (s, e) => SaveTaskCfg(false);
            chkDel.Unchecked += (s, e) => SaveTaskCfg(false);

            var head = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(sw, Dock.Right);
            head.Children.Add(sw);
            head.Children.Add(Ui.Row(8,
                TaskIcon(pull),
                Ui.Txt(pull ? "定时拉取" : "定时上传", 12.5, false, true, false),
                Ui.Muted("启用", 11)));

            var body = Ui.Col(7, row1, row2, prog, foot);
            var card = Ui.Panel(Ui.Col(8, head, body), 9);
            card.CornerRadius = new CornerRadius(10);
            if (pull) _pullCard = card; else _pushCard = card;
            SetTaskCardOff(card, !(pull ? _tasks["pull"].On : _tasks["push"].On));
            return card;
        }

        static FrameworkElement TaskIcon(bool pull)
        {
            var b = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(6) };
            Ui.Res(b, Border.BackgroundProperty, Theme.KAccentSoft);
            var t = Ui.Txt(pull ? "↓" : "↑", 12, false, true, true);
            Ui.Res(t, TextBlock.ForegroundProperty, Theme.KAccent);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            b.Child = t;
            return b;
        }

        Border MakeSwitch(bool on, Action<bool> changed)
        {
            var sw = new Border { Width = 32, Height = 18, CornerRadius = new CornerRadius(9), Cursor = Cursors.Hand };
            var knob = new Border
            {
                Width = 14, Height = 14, CornerRadius = new CornerRadius(7),
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2, 0, 0, 0)
            };
            Ui.Res(knob, Border.BackgroundProperty, Theme.KSurface);
            sw.Child = knob;
            sw.Tag = new object[] { knob, changed };
            sw.MouseLeftButtonUp += (s, e) =>
            {
                var arr = (object[])sw.Tag;
                bool now = ((Border)arr[0]).HorizontalAlignment == HorizontalAlignment.Right;
                SetSwitch(sw, !now);
                ((Action<bool>)arr[1])(!now);
            };
            SetSwitch(sw, on);
            return sw;
        }

        static void SetSwitch(Border sw, bool on)
        {
            var arr = (object[])sw.Tag;
            var knob = (Border)arr[0];
            if (on)
            {
                Ui.Res(sw, Border.BackgroundProperty, Theme.KAccent);
                knob.HorizontalAlignment = HorizontalAlignment.Right;
                knob.Margin = new Thickness(0, 0, 2, 0);
            }
            else
            {
                Ui.Res(sw, Border.BackgroundProperty, Theme.KLine);
                knob.HorizontalAlignment = HorizontalAlignment.Left;
                knob.Margin = new Thickness(2, 0, 0, 0);
            }
        }

        static void SetTaskCardOff(Border card, bool off)
        {
            card.Opacity = off ? 0.72 : 1.0;
        }

        /// <summary>顶栏「定时任务」开关：收起时把两个任务一并停用，不后台偷跑。</summary>
        void ApplySched(bool on, bool save)
        {
            var f = Cfg.S.Ftp;
            f.ShowSched = on;
            _schedBox.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            Ui.Res(_btnSched, Border.BackgroundProperty, on ? Theme.KAccentSoft : Theme.KSurface);
            Ui.Res(_btnSched, Border.BorderBrushProperty, on ? Theme.KAccentLine : Theme.KLine);
            Ui.Res(_schedDot, Shape.FillProperty, on ? Theme.KAccent : Theme.KMuted);
            Ui.Res(_schedLabel, TextBlock.ForegroundProperty, on ? Theme.KAccent : Theme.KMuted);
            if (!on)
            {
                f.Pull.Enabled = false;
                f.Push.Enabled = false;
                SetSwitch(_swPull, false);
                SetSwitch(_swPush, false);
                _tasks["pull"].On = false; _tasks["pull"].Left = _tasks["pull"].Interval;
                _tasks["push"].On = false; _tasks["push"].Left = _tasks["push"].Interval;
            }
            RenderAllTasks();
            if (save)
            {
                Cfg.Save();
                Log("SYS", "定时任务面板" + (on ? "已展开（需分别启用拉取 / 上传）" : "已收起并停用"));
            }
        }

        void ToggleTask(bool pull, bool on)
        {
            var t = _tasks[pull ? "pull" : "push"];
            var cfg = pull ? Cfg.S.Ftp.Pull : Cfg.S.Ftp.Push;
            t.On = on;
            cfg.Enabled = on;
            if (on) t.Left = t.Interval;
            Cfg.Save();
            RenderAllTasks();
            Log("SYS", (pull ? "定时拉取" : "定时上传") + (on ? "已启用" : "已停用"));
        }

        void SaveTaskCfg(bool pull)
        {
            var c = pull ? Cfg.S.Ftp.Pull : Cfg.S.Ftp.Push;
            var ti = pull ? _pInt : _uInt;
            int n;
            if (int.TryParse(ti.Text, out n) && n >= 1) { c.Interval = Math.Min(n, 86400); ti.Text = c.Interval.ToString(); }
            else { ti.Text = c.Interval.ToString(); }
            c.Pattern = (pull ? _pPat : _uPat).Text.Trim();
            c.FtpDir = (pull ? _pFtpDir : _uFtpDir).Text.Trim();
            c.LocalDir = (pull ? _pLocalDir : _uLocalDir).Text.Trim();
            if (!pull) c.DeleteLocalAfter = _uDelLocal.IsChecked == true;
            var t = _tasks[pull ? "pull" : "push"];
            t.Interval = c.Interval;
            if (t.On) t.Left = Math.Min(t.Left, t.Interval);
            Cfg.Save();
            RenderTask(pull);
        }

        void RenderAllTasks() { RenderTask(true); RenderTask(false); }

        void RenderTask(bool pull)
        {
            var t = _tasks[pull ? "pull" : "push"];
            var next = pull ? _pNext : _uNext;
            var last = pull ? _pLast : _uLast;
            var bar = pull ? _pBar : _uBar;
            if (pull)
            {
                _pInt.Text = Cfg.S.Ftp.Pull.Interval.ToString();
                _pPat.Text = Cfg.S.Ftp.Pull.Pattern;
                _pFtpDir.Text = Cfg.S.Ftp.Pull.FtpDir;
                _pLocalDir.Text = Cfg.S.Ftp.Pull.LocalDir;
            }
            else
            {
                _uInt.Text = Cfg.S.Ftp.Push.Interval.ToString();
                _uPat.Text = Cfg.S.Ftp.Push.Pattern;
                _uLocalDir.Text = Cfg.S.Ftp.Push.LocalDir;
                _uFtpDir.Text = Cfg.S.Ftp.Push.FtpDir;
                _uDelLocal.IsChecked = Cfg.S.Ftp.Push.DeleteLocalAfter;
            }
            next.Text = !t.On ? "已停用" : (t.Busy ? "正在扫描…" : "等待下次执行 · " + t.Left + " 秒");
            last.Text = string.IsNullOrEmpty(t.Last) ? "尚未执行"
                : ("上次 " + t.Last + " · " + t.Count + " 个新文件");
            double pct = t.On ? (1.0 - t.Left / Math.Max(1.0, t.Interval)) : 0;
            bar.Width = Math.Max(0, Math.Min(110, pct * 110));
            SetTaskCardOff(pull ? _pullCard : _pushCard, !t.On);
        }

        void OnTick(object sender, EventArgs e)
        {
            if (!Cfg.S.Ftp.ShowSched) return;
            string[] keys = new string[] { "pull", "push" };
            foreach (string k in keys)
            {
                var t = _tasks[k];
                if (!t.On || t.Busy) continue;
                t.Left--;
                if (t.Left <= 0) { t.Left = t.Interval; RunTask(k == "pull", false); }
                RenderTask(k == "pull");
            }
        }

        // ==================== 主体两栏 ====================
        FrameworkElement BuildMid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.58, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var left = new Grid();
            left.RowDefinitions.Add(new RowDefinition());
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(126) });

            var remote = BuildRemotePane();
            left.Children.Add(remote);
            var queue = BuildQueuePane();
            Grid.SetRow(queue, 1);
            queue.Margin = new Thickness(0, 8, 0, 0);
            left.Children.Add(queue);

            var right = BuildLogPane();
            Grid.SetColumn(right, 1);
            right.Margin = new Thickness(10, 0, 0, 0);

            g.Children.Add(left);
            g.Children.Add(right);
            return g;
        }

        FrameworkElement BuildRemotePane()
        {
            _grid = GridKit.Make();
            _grid.IsReadOnly = false;
            var ck = new DataGridTemplateColumn { Header = "", Width = new DataGridLength(30), CanUserSort = false };
            var tpl = new FrameworkElementFactory(typeof(CheckBox));
            tpl.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            tpl.SetValue(CheckBox.IsCheckedProperty, new Binding("Checked") { Mode = BindingMode.TwoWay });
            tpl.AddHandler(CheckBox.ClickEvent, new RoutedEventHandler(delegate { UI(SyncSel); }));
            ck.CellTemplate = new DataTemplate { VisualTree = tpl };
            _grid.Columns.Add(ck);

            var cName = GridKit.Text("名称", "Name", new DataGridLength(1, DataGridLengthUnitType.Star), TextAlignment.Left, "Name", 90);
            cName.IsReadOnly = true;
            _grid.Columns.Add(cName);
            var cSize = GridKit.Text("大小", "SizeText", new DataGridLength(74), TextAlignment.Right, "Size", 60);
            cSize.IsReadOnly = true;
            _grid.Columns.Add(cSize);
            var cTime = GridKit.Text("修改时间", "Modified", new DataGridLength(140), TextAlignment.Left, "Modified", 90);
            cTime.IsReadOnly = true;
            _grid.Columns.Add(cTime);
            var cPerm = GridKit.Text("权限", "Perms", new DataGridLength(82), TextAlignment.Left, "Perms", 60);
            cPerm.IsReadOnly = true;
            _grid.Columns.Add(cPerm);
            GridKit.Track(_grid, "ftp");

            _grid.MouseDoubleClick += (s, e) =>
            {
                var row = _grid.SelectedItem as FtpGridRow;
                if (row != null && row.Item.IsDir)
                    Cd(JoinPath(_curPath, row.Item.Name));
            };

            _fileCnt = Ui.Muted("0 项", 10.5);
            _selCnt = Ui.Txt("0", 10.5, false, true, false);
            _curDirLabel = Ui.Txt("/", 10.5, false, false, true);

            _btnMkdir = Ui.Btn("新建目录", false, true, (s, e) => Mkdir());
            _btnRen = Ui.Btn("重命名", false, true, (s, e) => Rename());
            _btnDel = Ui.Btn("删除", false, true, (s, e) => Delete());
            _btnDlSel = Ui.Btn("下载选中", false, true, (s, e) => DownloadSelected());
            _btnUpLoad = Ui.Btn("上传…", true, true, (s, e) => UploadFiles());
            EnableOps(false);

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(_btnUpLoad, Dock.Right);
            head.Children.Add(_btnUpLoad);
            var sep1 = new Border { Width = 1, Height = 15, Margin = new Thickness(4, 0, 4, 0) };
            var sep2 = new Border { Width = 1, Height = 15, Margin = new Thickness(4, 0, 4, 0) };
            Ui.Res(sep1, Border.BackgroundProperty, Theme.KLine);
            Ui.Res(sep2, Border.BackgroundProperty, Theme.KLine);
            head.Children.Add(Ui.Row(5, Ui.Txt("远程文件", 12.5, false, true, false), _fileCnt,
                sep1, _btnMkdir, _btnRen, _btnDel, sep2, _btnDlSel));

            var foot = Ui.Row(12, Ui.Row(4, Ui.Muted("已选", 10.5), _selCnt, Ui.Muted("项", 10.5)),
                Ui.Row(4, Ui.Muted("当前目录", 10.5), _curDirLabel),
                Ui.Muted("双击目录进入 · 勾选后可批量下载", 10.5));
            foot.Margin = new Thickness(0, 7, 0, 0);

            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(head);
            Grid.SetRow(_grid, 1);
            g.Children.Add(_grid);
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);
            return Ui.Panel(g, 10);
        }

        FrameworkElement BuildQueuePane()
        {
            _qCnt = Ui.Muted("0 个任务", 10.5);
            var clear = Ui.Btn("清空完成", false, true, (s, e) =>
            {
                _jobs.RemoveAll(delegate(FtpJob j) { return j.Done; });
                RenderQueue();
            });
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(clear, Dock.Right);
            head.Children.Add(clear);
            head.Children.Add(Ui.Row(8, Ui.Txt("传输队列", 12.5, false, true, false), _qCnt));

            _qHost = new StackPanel();
            var sv = new ScrollViewer { Content = _qHost, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.Children.Add(head);
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);
            return Ui.Panel(g, 10);
        }

        FrameworkElement BuildLogPane()
        {
            _logCnt = Ui.Muted("0 行", 10.5);
            var copy = Ui.Btn("复制", false, true, (s, e) => CopyLog());
            var clear = Ui.Btn("清空", false, true, (s, e) => { _logs.Clear(); _logCnt.Text = "0 行"; });
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var ops = Ui.Row(6, copy, clear);
            DockPanel.SetDock(ops, Dock.Right);
            head.Children.Add(ops);
            head.Children.Add(Ui.Row(8, Ui.Txt("原始命令日志", 12.5, false, true, false), _logCnt));

            _logList = new ListBox
            {
                ItemsSource = _logs,
                Style = Styles.LogList(),
                ItemTemplate = new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(FtpLogLine)) }
            };
            var logBox = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 6, 6, 6), BorderThickness = new Thickness(1) };
            Ui.Res(logBox, Border.BackgroundProperty, Theme.KLog);
            Ui.Res(logBox, Border.BorderBrushProperty, Theme.KLine);
            logBox.Child = _logList;

            _cmdInput = Ui.Input("", 0, true);
            _cmdInput.Height = 26;
            var send = Ui.Btn("发送", false, true, (s, e) => SendCmd());
            _cmdInput.KeyDown += (s, e) => { if (e.Key == Key.Enter) SendCmd(); };
            var cmdLine = Ui.Row(6, Ui.Txt("TX ›", 11.5, false, true, true), _cmdInput, send);
            cmdLine.Margin = new Thickness(0, 8, 0, 0);

            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.Children.Add(head);
            Grid.SetRow(logBox, 1);
            g.Children.Add(logBox);
            Grid.SetRow(cmdLine, 2);
            g.Children.Add(cmdLine);
            return Ui.Panel(g, 10);
        }

        FrameworkElement BuildStatus()
        {
            _stMsg = Ui.Txt("未连接", 11.5, false, true, false);
            _stDetail = Ui.Muted("填好主机与用户名后点「连接」；现场需要定时拉取 / 上传时点右上「定时任务」", 11);
            _stStat = Ui.Muted("收 0 B · 发 0 B", 11);
            var dp = Ui.Bar(
                Ui.Row(9, Ui.Dot(false), _stMsg, _stDetail),
                Ui.Row(12, _stStat, Ui.Muted("<Enter> 发送命令", 11)));
            _status = Ui.Panel(dp, 7);
            _status.CornerRadius = new CornerRadius(8);
            _status.Padding = new Thickness(10, 4, 10, 4);
            return _status;
        }

        Border BuildHistory()
        {
            var b = new Border { Width = 230, HorizontalAlignment = HorizontalAlignment.Right, BorderThickness = new Thickness(1, 0, 0, 0) };
            Ui.Res(b, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(b, Border.BorderBrushProperty, Theme.KLine);
            b.Visibility = Visibility.Collapsed;
            Grid.SetRowSpan(b, 6);

            var close = Ui.Btn("×", false, true, (s, e) => b.Visibility = Visibility.Collapsed);
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(Ui.Txt("最近连接", 11.5, true, true, false));

            var host = new StackPanel();
            var f = Cfg.S.Ftp;
            if (f.History != null)
            {
                foreach (var h in f.History)
                {
                    var item = h;
                    var row = Ui.Col(2, Ui.Txt(item.Host + ":" + item.Port, 11.5, false, true, true),
                        Ui.Muted(item.User + " · " + (item.Passive.StartsWith("被动") ? "PASV" : "PORT") + " · " + item.Encoding, 10.5));
                    row.Margin = new Thickness(6, 5, 6, 5);
                    row.Cursor = Cursors.Hand;
                    row.MouseLeftButtonUp += (s, e) => LoadHistory(item);
                    host.Children.Add(row);
                }
            }
            if (host.Children.Count == 0) host.Children.Add(Ui.Muted("暂无历史连接，连接成功后自动记录", 10.5));
            var sv = new ScrollViewer { Content = host, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            var inner = new Grid();
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.RowDefinitions.Add(new RowDefinition());
            inner.Children.Add(head);
            Grid.SetRow(sv, 1);
            inner.Children.Add(sv);
            b.Child = new Border { Padding = new Thickness(12), Child = inner };
            return b;
        }

        // ==================== 连接 / 命令 / 目录 ====================
        void ToggleConnect()
        {
            if (_connected) Disconnect();
            else Connect();
        }

        void Connect()
        {
            if (_busyConn) return;
            var f = Cfg.S.Ftp;
            if (string.IsNullOrEmpty(f.Host)) { SetStatus(false, "主机不能为空", "点「连接设置」填写 FTP 主机"); return; }
            _busyConn = true;
            _btnConn.IsEnabled = false;
            SetStatus(true, "正在连接…", f.Host + ":" + f.Port);
            var cfg = MakeClient();
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (_sync)
                {
                    try
                    {
                        cfg.Connect();
                        try { cfg.Type(f.TransMode == "A" ? 'A' : 'I'); } catch { }
                        try { cfg.Cd(_curPath); } catch { cfg.Cd("/"); }
                        _ftp = cfg;
                        _connected = true;
                        UI(delegate
                        {
                            SaveHistory();
                            SetConnected(true);
                            SetStatus(true, "已连接", cfgSum());
                            Log("SYS", "连接成功 · " + cfgSum());
                        });
                        Refresh();
                    }
                    catch (Exception ex)
                    {
                        cfg.Disconnect(true);
                        UI(delegate
                        {
                            Log("ERR", "连接失败：" + ex.Message);
                            SetStatus(false, "连接失败", ex.Message);
                        });
                    }
                    finally
                    {
                        UI(delegate { _busyConn = false; _btnConn.IsEnabled = true; });
                    }
                }
            });
        }

        void Disconnect()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (_sync)
                {
                    var c = _ftp;
                    _ftp = null;
                    _connected = false;
                    if (c != null) c.Disconnect(false);
                    UI(delegate
                    {
                        SetConnected(false);
                        _items.Clear();
                        RenderFiles();
                        SetStatus(false, "未连接", "已断开 FTP 控制连接");
                    });
                }
            });
        }

        FtpClient MakeClient()
        {
            var f = Cfg.S.Ftp;
            var c = new FtpClient();
            c.Host = f.Host.Trim();
            int port;
            c.Port = int.TryParse(f.Port, out port) ? port : 21;
            c.User = f.User;
            c.Password = f.Password;
            c.Passive = !f.Passive.StartsWith("主动");
            c.UseSsl = f.Proto.StartsWith("FTPS");
            c.ImplicitSsl = c.UseSsl && c.Port == 990;
            c.PasvOverrideIp = f.PasvIp;
            c.TimeoutSec = f.Timeout > 0 ? f.Timeout : 10;
            c.TextEncoding = EncOf(f.Encoding);
            c.OnLine = delegate(string dir, string text) { UI(delegate { Log(dir, text); }); };
            return c;
        }

        static Encoding EncOf(string name)
        {
            if (name == "GBK") { try { return Encoding.GetEncoding("GBK"); } catch { } }
            if (name == "ASCII") return Encoding.ASCII;
            return new UTF8Encoding(false);
        }

        string cfgSum()
        {
            var f = Cfg.S.Ftp;
            return "ftp://" + f.Host + ":" + f.Port + " · "
                + (f.Passive.StartsWith("被动") ? "PASV" : "PORT") + " · " + f.Encoding
                + (f.Proto.StartsWith("FTPS") ? " · FTPS" : "");
        }

        void RefreshChip()
        {
            var t = _cfgChip.Child as TextBlock;
            if (t != null) t.Text = cfgSum();
        }

        void SetConnected(bool on)
        {
            _connected = on;
            Ui.SetStat(_connStat, on, on ? "已连接" : "未连接");
            _btnConn.Content = on ? "断开" : "连接";
            _btnConn.Style = Ui.BtnStyle(!on, false);
            _btnRefresh.IsEnabled = on;
            _btnUp.IsEnabled = on;
            _btnGo.IsEnabled = on;
            EnableOps(on);
        }

        void EnableOps(bool on)
        {
            if (_btnMkdir == null) return;
            _btnMkdir.IsEnabled = on;
            int n = SelectedCount();
            _btnDlSel.IsEnabled = on && n > 0;
            _btnDel.IsEnabled = on && n > 0;
            _btnRen.IsEnabled = on && n == 1;
            _btnUpLoad.IsEnabled = on;
        }

        void SetStatus(bool ok, string msg, string detail)
        {
            Ui.Res(_status, Border.BorderBrushProperty, ok ? Theme.KLine : Theme.KWarn);
            Ui.Res(_stMsg, TextBlock.ForegroundProperty, ok ? Theme.KText : Theme.KWarn);
            _stMsg.Text = msg;
            _stDetail.Text = detail ?? "";
        }

        void Log(string dir, string text)
        {
            if (!Dispatcher.CheckAccess()) { UI(delegate { Log(dir, text); }); return; }
            _logs.Add(new LogEntry(dir, text));
            while (_logs.Count > 2000) _logs.RemoveAt(0);
            _logCnt.Text = _logs.Count + " 行";
            if (dir == "TX") _txBytes += text.Length;
            else if (dir == "RX") _rxBytes += text.Length;
            _stStat.Text = "收 " + SizeFmt(_rxBytes) + " · 发 " + SizeFmt(_txBytes);
            if (_logList.Items.Count > 0) _logList.ScrollIntoView(_logList.Items[_logList.Items.Count - 1]);
        }

        static string SizeFmt(long n)
        {
            return n < 1024 ? n + " B" : (n / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " KB";
        }

        void UI(Action act)
        {
            if (Dispatcher.CheckAccess()) act();
            else Dispatcher.BeginInvoke(act);
        }

        void Refresh() { Cd(_curPath, true); }

        void Cd(string path, bool silent)
        {
            if (!_connected) return;
            path = string.IsNullOrEmpty(path) ? "/" : path.Trim();
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (_sync)
                {
                    if (!_connected) return;
                    try
                    {
                        _ftp.Cd(path);
                        var arr = _ftp.List("");
                        UI(delegate
                        {
                            _curPath = _ftp.CurrentDir;
                            Cfg.S.Ftp.Path = _curPath;
                            Cfg.Save();
                            _items.Clear();
                            _items.AddRange(arr);
                            RenderFiles();
                            if (!silent) SetStatus(true, "目录已切换", _curPath);
                        });
                    }
                    catch (Exception ex)
                    {
                        UI(delegate
                        {
                            Log("ERR", "目录 / 列表失败：" + ex.Message);
                            SetStatus(false, "读取目录失败", ex.Message);
                        });
                    }
                }
            });
        }

        void Cd(string path) { Cd(path, false); }

        static string ParentOf(string path)
        {
            if (string.IsNullOrEmpty(path) || path == "/") return "/";
            string p = path.TrimEnd('/');
            int i = p.LastIndexOf('/');
            return i <= 0 ? "/" : p.Substring(0, i);
        }

        static string JoinPath(string dir, string name)
        {
            if (dir == "/") return "/" + name;
            return dir.TrimEnd('/') + "/" + name;
        }

        static bool Match(string name, string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern) || pattern.Trim() == "*") return true;
            string p = Regex.Escape(pattern.Trim()).Replace("\\*", ".*").Replace("\\?", ".");
            return Regex.IsMatch(name, "^" + p + "$", RegexOptions.IgnoreCase);
        }

        void RenderFiles()
        {
            var arr = new List<FtpGridRow>();
            foreach (var it in _items)
            {
                if (!string.IsNullOrEmpty(_filterExt) && !it.IsDir && !it.Name.EndsWith(_filterExt, StringComparison.OrdinalIgnoreCase)) continue;
                arr.Add(new FtpGridRow { Item = it, Checked = false });
            }
            _grid.ItemsSource = arr;
            _fileCnt.Text = arr.Count + " 项";
            _pathBox.Text = _curPath;
            _curDirLabel.Text = _curPath;
            SyncSel();
        }

        class FtpGridRow
        {
            public FtpItem Item;
            public bool Checked;
            public string Name { get { return Item.Name; } }
            public string SizeText { get { return Item.IsDir ? "—" : SizeFmt(Item.Size); } }
            public string Modified { get { return Item.Modified; } }
            public string Perms { get { return Item.Perms; } }
        }

        List<FtpGridRow> SelectedRows()
        {
            var list = new List<FtpGridRow>();
            var src = _grid.ItemsSource as List<FtpGridRow>;
            if (src == null) return list;
            foreach (var r in src) if (r.Checked) list.Add(r);
            return list;
        }
        int SelectedCount() { return SelectedRows().Count; }
        void SyncSel()
        {
            int n = SelectedCount();
            _selCnt.Text = n.ToString();
            EnableOps(_connected);
        }

        // ==================== 手动传输 / 文件操作 ====================
        void AddJob(string dir, string name)
        {
            var j = new FtpJob { Dir = dir, Name = name };
            _jobs.Insert(0, j);
            while (_jobs.Count > 30) _jobs.RemoveAt(_jobs.Count - 1);
            RenderQueue();
        }

        void JobProgress(FtpJob j, long done, long total)
        {
            int pct = total > 0 ? (int)Math.Min(100, done * 100 / total) : 100;
            if (pct / 5 == j.Pct / 5 && pct < 100) return;
            j.Pct = pct;
            j.State = pct >= 100 ? "完成" : "传输中 " + pct + "%";
            if (pct >= 100) { j.Done = true; j.State = "完成"; }
            RenderQueue();
        }

        void RenderQueue()
        {
            _qCnt.Text = _jobs.Count + " 个任务";
            _qHost.Children.Clear();
            if (_jobs.Count == 0)
            {
                _qHost.Children.Add(Ui.Muted("暂无传输任务", 11));
                return;
            }
            foreach (var j in _jobs)
            {
                var tag = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
                Ui.Res(tag, Border.BackgroundProperty, j.Dir == "上传" || j.Dir == "推送" ? Theme.KOkSoft : Theme.KAccentSoft);
                var tt = Ui.Txt(j.Dir, 9.5, false, true, true);
                Ui.Res(tt, TextBlock.ForegroundProperty, j.Dir == "上传" || j.Dir == "推送" ? Theme.KOk : Theme.KAccent);
                tag.Child = tt;

                var st = Ui.Txt(j.State + (j.Speed.Length > 0 ? " · " + j.Speed : ""), 10.5, true, false, true);
                if (j.Done) Ui.Res(st, TextBlock.ForegroundProperty, Theme.KOk);
                if (j.Err) Ui.Res(st, TextBlock.ForegroundProperty, Theme.KWarn);

                var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(st, Dock.Right);
                DockPanel.SetDock(tag, Dock.Left);
                line.Children.Add(st);
                line.Children.Add(tag);
                line.Children.Add(Ui.Txt(j.Name, 11, false, false, false));

                var track = new Border { Height = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 4, 0, 2) };
                Ui.Res(track, Border.BackgroundProperty, Theme.KLine);
                var fill = new Border { Width = j.Pct, Height = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
                Ui.Res(fill, Border.BackgroundProperty, j.Err ? Theme.KWarn : (j.Done ? Theme.KOk : Theme.KAccent));
                track.Child = fill;

                var row = Ui.Col(0, line, track);
                row.Margin = new Thickness(0, 2, 0, 4);
                _qHost.Children.Add(row);
            }
        }

        void DownloadSelected()
        {
            var rows = SelectedRows();
            if (rows.Count == 0) return;
            string localDir = string.IsNullOrWhiteSpace(Cfg.S.Ftp.LocalDir) ? Cfg.DefaultDir() : Cfg.S.Ftp.LocalDir.Trim();
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (_sync)
                {
                    if (!_connected) return;
                    foreach (var r in rows)
                    {
                        string local = System.IO.Path.Combine(localDir, r.Item.Name);
                        var job = new FtpJob { Dir = "下载", Name = r.Item.Name };
                        UI(delegate { _jobs.Insert(0, job); RenderQueue(); });
                        try
                        {
                            _ftp.Download(r.Item.Name, local, delegate(long d, long t) { UI(delegate { JobProgress(job, d, t); }); });
                            UI(delegate
                            {
                                job.Pct = 100; job.Done = true; job.State = "完成";
                                SetStatus(true, "下载完成 · " + r.Item.Name, local);
                                RenderQueue();
                            });
                        }
                        catch (Exception ex)
                        {
                            UI(delegate
                            {
                                job.Err = true; job.State = "失败";
                                Log("ERR", "RETR " + r.Item.Name + " 失败：" + ex.Message);
                                SetStatus(false, "下载失败 · " + r.Item.Name, ex.Message);
                                RenderQueue();
                            });
                        }
                    }
                    UI(SyncSel);
                }
            });
        }

        void UploadFiles()
        {
            var dlg = new System.Windows.Forms.OpenFileDialog();
            dlg.Multiselect = true;
            dlg.Title = "选择要上传到当前 FTP 目录的文件";
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            var files = new List<string>(dlg.FileNames);
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (_sync)
                {
                    if (!_connected) return;
                    foreach (string file in files)
                    {
                        string name = System.IO.Path.GetFileName(file);
                        var job = new FtpJob { Dir = "上传", Name = name };
                        UI(delegate { _jobs.Insert(0, job); RenderQueue(); });
                        try
                        {
                            _ftp.Upload(file, name, delegate(long d, long t) { UI(delegate { JobProgress(job, d, t); }); });
                            UI(delegate
                            {
                                job.Pct = 100; job.Done = true; job.State = "完成";
                                SetStatus(true, "上传完成 · " + name, JoinPath(_curPath, name));
                                RenderQueue();
                            });
                        }
                        catch (Exception ex)
                        {
                            UI(delegate
                            {
                                job.Err = true; job.State = "失败";
                                Log("ERR", "STOR " + name + " 失败：" + ex.Message);
                                SetStatus(false, "上传失败 · " + name, ex.Message);
                                RenderQueue();
                            });
                        }
                    }
                    UI(delegate { Refresh(); });
                }
            });
        }

        void Mkdir()
        {
            AskText("新建目录", "请输入要创建的目录名", "", delegate(string name)
            {
                if (string.IsNullOrEmpty(name)) return;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    lock (_sync)
                    {
                        if (!_connected) return;
                        try { _ftp.Mkdir(name); UI(delegate { SetStatus(true, "已创建目录 " + name, ""); Refresh(); }); }
                        catch (Exception ex) { UI(delegate { Log("ERR", "MKD 失败：" + ex.Message); SetStatus(false, "新建目录失败", ex.Message); }); }
                    }
                });
            });
        }

        void Rename()
        {
            var rows = SelectedRows();
            if (rows.Count != 1) return;
            string from = rows[0].Item.Name;
            AskText("重命名", "原名称：" + from, from, delegate(string to)
            {
                if (string.IsNullOrEmpty(to) || to == from) return;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    lock (_sync)
                    {
                        if (!_connected) return;
                        try { _ftp.Rename(from, to); UI(delegate { SetStatus(true, "重命名完成", from + " → " + to); Refresh(); }); }
                        catch (Exception ex) { UI(delegate { Log("ERR", "RNFR/RNTO 失败：" + ex.Message); SetStatus(false, "重命名失败", ex.Message); }); }
                    }
                });
            });
        }

        void Delete()
        {
            var rows = SelectedRows();
            if (rows.Count == 0) return;
            var names = new List<string>();
            foreach (var r in rows) names.Add(r.Item.Name);
            var cancel = Ui.Btn("取消", (s, e) => ShellWindow.Instance.HideOverlay());
            var ok = Ui.Btn("删除", true, false, (s, e) =>
            {
                ShellWindow.Instance.HideOverlay();
                ThreadPool.QueueUserWorkItem(delegate
                {
                    lock (_sync)
                    {
                        if (!_connected) return;
                        foreach (string n in names)
                        {
                            try { _ftp.Delete(n); UI(delegate { SetStatus(true, "已删除 " + n, ""); }); }
                            catch (Exception ex) { UI(delegate { Log("ERR", "DELE " + n + " 失败：" + ex.Message); SetStatus(false, "删除失败", ex.Message); }); }
                        }
                        UI(delegate { Refresh(); });
                    }
                });
            });
            Overlay.ShowEx("删除远端文件", "将删除 FTP 端 " + names.Count + " 个文件，请确认",
                Ui.Txt(string.Join("\n", names.ToArray()), 11.5, false, false, true),
                Ui.Row(8, cancel, ok), 420, 0, true);
        }

        void AskText(string title, string hint, string init, Action<string> onOk)
        {
            var box = Ui.Input(init, 0, true);
            var cancel = Ui.Btn("取消", (s, e) => ShellWindow.Instance.HideOverlay());
            var ok = Ui.BtnPri("确定", (s, e) => { string v = box.Text.Trim(); ShellWindow.Instance.HideOverlay(); onOk(v); });
            box.KeyDown += (s, e) => { if (e.Key == Key.Enter) { string v = box.Text.Trim(); ShellWindow.Instance.HideOverlay(); onOk(v); } };
            Overlay.ShowEx(title, hint, box, Ui.Row(8, cancel, ok), 400, 0, true);
            box.Focus();
        }

        void SendCmd()
        {
            string cmd = _cmdInput.Text.Trim();
            if (cmd.Length == 0) return;
            if (!_connected) { SetStatus(false, "先连接 FTP 服务器", "手动原始命令需要已建立的控制连接"); return; }
            if (cmd.ToUpperInvariant() == "QUIT") { Disconnect(); _cmdInput.Text = ""; return; }
            string sent = cmd;
            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (_sync)
                {
                    if (!_connected) return;
                    try
                    {
                        Log("SYS", "── 手动命令 " + sent + " ──");
                        string r = _ftp.SendRaw(sent);
                        UI(delegate { SetStatus(true, "命令已执行 · " + sent, FirstLine(r)); });
                    }
                    catch (Exception ex) { UI(delegate { Log("ERR", "命令失败：" + ex.Message); SetStatus(false, "命令失败", ex.Message); }); }
                }
            });
            _cmdInput.Text = "";
        }

        static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int i = s.IndexOf('\n');
            return i < 0 ? s : s.Substring(0, i);
        }

        void CopyLog()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var it in _logs) sb.AppendLine(it.Time + " " + it.Dir + "  " + it.Text);
                System.Windows.Clipboard.SetText(sb.ToString());
                SetStatus(true, "日志已复制", _logs.Count + " 行");
            }
            catch (Exception ex) { SetStatus(false, "复制失败", ex.Message); }
        }

        // ==================== 定时拉取 / 定时上传 ====================
        void RunTask(bool pull, bool manual)
        {
            if (!Cfg.S.Ftp.ShowSched) return;
            var key = pull ? "pull" : "push";
            var t = _tasks[key];
            if (t.Busy)
            {
                if (manual) SetStatus(false, "上一轮" + (pull ? "拉取" : "上传") + "还在执行", "请稍候");
                return;
            }
            var cfg = pull ? Cfg.S.Ftp.Pull : Cfg.S.Ftp.Push;
            string dir = cfg.FtpDir.Trim();
            string pat = string.IsNullOrWhiteSpace(cfg.Pattern) ? "*" : cfg.Pattern.Trim();
            string local = cfg.LocalDir.Trim();
            t.Busy = true;
            RenderTask(pull);

            ThreadPool.QueueUserWorkItem(delegate
            {
                lock (_sync)
                {
                    FtpClient c = null;
                    bool temp = false;
                    int found = 0;
                    try
                    {
                        if (_connected && _ftp != null) c = _ftp;
                        else
                        {
                            c = MakeClient();
                            c.Connect();
                            try { c.Type(Cfg.S.Ftp.TransMode == "A" ? 'A' : 'I'); } catch { }
                            try { c.Cd(_curPath); } catch { }
                            temp = true;
                        }

                        Log("SYS", "── " + (pull ? "定时拉取" : "定时上传") + "开始 · 目录 " + dir + " · 匹配 " + pat + " · 本地 " + local + " ──");
                        if (!string.IsNullOrEmpty(dir)) c.Cd(dir);

                        if (pull)
                        {
                            if (!Directory.Exists(local)) Directory.CreateDirectory(local);
                            var arr = c.List("");
                            foreach (var it in arr)
                            {
                                if (it.IsDir || !Match(it.Name, pat)) continue;
                                string key2 = it.Name + "|" + it.Size + "|" + it.Modified;
                                long sz = it.Size > 0 ? it.Size : c.Size(it.Name);
                                string dst = System.IO.Path.Combine(local, it.Name);
                                if (_seenPull.Contains(key2)) { Log("SYS", "SKIP 已下载（去重） " + it.Name); continue; }
                                if (File.Exists(dst) && (sz <= 0 || new FileInfo(dst).Length == sz))
                                { Log("SYS", "SKIP 本地已存在（去重） " + it.Name); _seenPull.Add(key2); continue; }
                                _seenPull.Add(key2);
                                found++;
                                var job = new FtpJob { Dir = "拉取", Name = it.Name };
                                UI(delegate { _jobs.Insert(0, job); RenderQueue(); });
                                c.Download(it.Name, dst, delegate(long d, long tt) { UI(delegate { JobProgress(job, d, tt); }); });
                                UI(delegate
                                {
                                    job.Pct = 100; job.Done = true; job.State = "完成";
                                    SetStatus(true, "拉取完成 · " + it.Name, dst);
                                    RenderQueue();
                                });
                            }
                            Log("SYS", "去重下载完成 · " + found + " 个新文件 · 不删 FTP 端文件");
                        }
                        else
                        {
                            if (Directory.Exists(local))
                            {
                                var files = Directory.GetFiles(local);
                                foreach (string file in files)
                                {
                                    string name = System.IO.Path.GetFileName(file);
                                    if (!Match(name, pat)) continue;
                                    var fi = new FileInfo(file);
                                    string key2 = file + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks;
                                    if (_seenPush.Contains(key2)) continue;
                                    _seenPush.Add(key2);
                                    found++;
                                    var job = new FtpJob { Dir = "推送", Name = name };
                                    UI(delegate { _jobs.Insert(0, job); RenderQueue(); });
                                    c.Upload(file, name, delegate(long d, long tt) { UI(delegate { JobProgress(job, d, tt); }); });
                                    if (cfg.DeleteLocalAfter)
                                    {
                                        try { File.Delete(file); Log("SYS", "成功后删除本地文件：" + file); }
                                        catch (Exception dex) { Log("ERR", "删除本地文件失败：" + dex.Message); }
                                    }
                                    UI(delegate
                                    {
                                        job.Pct = 100; job.Done = true; job.State = "完成";
                                        SetStatus(true, "推送完成 · " + name, JoinPath(_curPath, dir));
                                        RenderQueue();
                                    });
                                }
                            }
                            Log("SYS", "扫描本地目录完成 · " + found + " 个待上传文件");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log("ERR", (pull ? "定时拉取" : "定时上传") + "失败：" + ex.Message);
                        UI(delegate { SetStatus(false, (pull ? "定时拉取" : "定时上传") + "失败", ex.Message); });
                    }
                    finally
                    {
                        if (temp && c != null) c.Disconnect(true);
                        UI(delegate
                        {
                            t.Busy = false;
                            t.Last = DateTime.Now.ToString("HH:mm:ss");
                            t.Count = found;
                            RenderTask(pull);
                            if (manual) SetStatus(true, (pull ? "拉取" : "上传") + "扫描完成", "上次 " + t.Last + " · " + found + " 个新文件");
                        });
                    }
                }
            });
        }

        // ==================== 设置 / 历史 ====================
        void OpenSettings()
        {
            var f = Cfg.S.Ftp;
            var host = Ui.Input(f.Host, 0, true);
            var port = Ui.Input(f.Port, 0, true);
            var proto = Ui.Combo(new string[] { "FTP", "FTPS（显式 AUTH TLS）" }, f.Proto, 0, null);
            var user = Ui.Input(f.User, 0, true);
            var pwd = Ui.Input(f.Password, 0, true);
            var pasv = Ui.Combo(new string[] { "被动 PASV（推荐）", "主动 PORT" }, f.Passive, 0, null);
            var enc = Ui.Combo(new string[] { "UTF-8", "GBK", "ASCII" }, f.Encoding, 0, null);
            var timeout = Ui.Input(f.Timeout.ToString(), 0, true);
            var local = Ui.Input(f.LocalDir, 0, true);
            var pasvIp = Ui.Input(f.PasvIp, 0, true);

            var body = Ui.Col(4,
                FormLine("主机", Ui.Row(8, host, Ui.Muted("端口", 11), port)),
                FormLine("协议", proto),
                FormLine("用户名", user),
                FormLine("密码", pwd),
                FormLine("连接模式", Ui.Row(8, pasv, Ui.Muted("编码", 11), enc)),
                FormLine("超时（秒）", Ui.Row(8, timeout, Ui.Muted("默认本地目录", 11), local)),
                FormLine("被动地址", pasvIp),
                Ui.Txt("仪器 FTP 常把 PASV 的内网地址回给客户端导致 LIST 卡住，遇到 227 返回不可达 IP 时在这里覆盖。"
                     + "连接参数与定时任务配置自动保存到注册表。", 10.5, true, false, false));

            Overlay.Show("连接设置", "保存后自动记住到注册表", body, delegate
            {
                f.Host = host.Text.Trim();
                f.Port = port.Text.Trim();
                f.Proto = proto.SelectedItem ?? "FTP";
                f.User = user.Text.Trim();
                f.Password = pwd.Text;
                f.Passive = pasv.SelectedItem ?? "被动 PASV（推荐）";
                f.Encoding = enc.SelectedItem ?? "UTF-8";
                int to;
                f.Timeout = int.TryParse(timeout.Text, out to) && to > 0 ? to : 10;
                f.LocalDir = local.Text.Trim();
                f.PasvIp = pasvIp.Text.Trim();
                Cfg.Save();
                RefreshChip();
                Log("SYS", "连接设置已更新 · " + cfgSum());
            }, delegate
            {
                Cfg.S.Ftp = new FtpCfg();
                Cfg.Save();
                RefreshChip();
                RenderAllTasks();
                Log("SYS", "FTP 设置已恢复默认");
            });
        }

        static FrameworkElement FormLine(string label, FrameworkElement ctrl)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(88) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            var lb = Ui.Muted(label, 11.5);
            lb.HorizontalAlignment = HorizontalAlignment.Right;
            lb.VerticalAlignment = VerticalAlignment.Center;
            lb.Margin = new Thickness(0, 0, 10, 0);
            g.Children.Add(lb);
            Grid.SetColumn(ctrl, 1);
            g.Children.Add(ctrl);
            return g;
        }

        void SaveHistory()
        {
            var f = Cfg.S.Ftp;
            var h = new FtpHistItem
            {
                Host = f.Host, Port = f.Port, User = f.User, Proto = f.Proto,
                Passive = f.Passive, Encoding = f.Encoding, Path = _curPath
            };
            f.History.RemoveAll(delegate(FtpHistItem x)
            {
                return x.Host == h.Host && x.Port == h.Port && x.User == h.User;
            });
            f.History.Insert(0, h);
            while (f.History.Count > 8) f.History.RemoveAt(f.History.Count - 1);
            Cfg.Save();
            _histDrawer.Child = null;
            var tmp = _histDrawer;
            int idx = Children.IndexOf(tmp);
            if (idx >= 0)
            {
                Children.RemoveAt(idx);
                _histDrawer = BuildHistory();
                Grid.SetRowSpan(_histDrawer, 6);
                Children.Add(_histDrawer);
            }
        }

        void LoadHistory(FtpHistItem h)
        {
            var f = Cfg.S.Ftp;
            f.Host = h.Host; f.Port = h.Port; f.User = h.User;
            f.Proto = h.Proto; f.Passive = h.Passive; f.Encoding = h.Encoding;
            _curPath = string.IsNullOrEmpty(h.Path) ? "/" : h.Path;
            Cfg.Save();
            RefreshChip();
            RenderFiles();
            _histDrawer.Visibility = Visibility.Collapsed;
            Log("SYS", "已载入历史连接 " + h.Host + ":" + h.Port);
            SetStatus(true, "已载入历史连接", cfgSum());
        }

        static void BrowseDir(TextBox box)
        {
            var dlg = new System.Windows.Forms.FolderBrowserDialog();
            dlg.SelectedPath = Directory.Exists(box.Text) ? box.Text : Cfg.DefaultDir();
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) box.Text = dlg.SelectedPath;
        }

        public void OpenConfig() { OpenSettings(); }

        public void OnClose()
        {
            try { _tick.Stop(); } catch { }
            lock (_sync)
            {
                var c = _ftp;
                _ftp = null;
                _connected = false;
                if (c != null) c.Disconnect(true);
            }
        }
    }
}
