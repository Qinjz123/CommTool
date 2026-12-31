using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CommTool
{
    /// <summary>
    /// 网络诊断（照原型做的）：左侧命令列表 → 右侧参数区（等价命令行 + 执行）→
    /// 结果区（表格 / 命令输出双视图 + 状态芯片）→ 底部状态栏。
    /// 走系统命令的按输出解析成表格；端口连通用 TCP 握手；都在后台线程跑，随时可停。
    /// </summary>
    public class NetDiagPage : Grid
    {
        const string EmptyHint = "选一条命令，填参数，回车执行";

        readonly ObservableCollection<NetRow> _rows = new ObservableCollection<NetRow>();
        readonly Dictionary<string, FrameworkElement> _eds = new Dictionary<string, FrameworkElement>();
        readonly StringBuilder _rawText = new StringBuilder();

        ListBox _cmdList;
        WrapPanel _form, _chipRow;
        TextBlock _cmdline, _badgeText, _mTime, _mExtra, _resHint, _stMsg, _stDetail, _stRight, _empty;
        Border _badge;
        Button _runBtn, _stopBtn, _tabTable, _tabRaw;
        DataGrid _grid;
        ScrollViewer _rawScroll;
        StackPanel _rawHost;
        Ellipse _dot;

        NetCmd _cur;
        NetCtx _ctx;
        bool _running, _init;
        int _view;                       // 0 = 表格 1 = 命令输出

        public NetDiagPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Children.Add(BuildTitle());

            var mid = BuildMid();
            mid.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(mid, 1);
            Children.Add(mid);

            var st = BuildStatus();
            st.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(st, 2);
            Children.Add(st);

            Focusable = true;
            Loaded += OnLoaded;
        }

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_init) return;
            _init = true;

            string saved;
            string want = Cfg.S.Ui.TryGetValue("netdiag.cmd", out saved) ? saved : "ping";
            SelectById(want);
            FocusFirstInput();
        }

        // ================= 标题 =================
        FrameworkElement BuildTitle()
        {
            var chip = Ui.Chip("ping · 端口 · 路由 · DNS");
            var left = Ui.Row(8, Ui.Txt("网络诊断", 15, false, true, false), chip);

            _stopBtn = Ui.Btn("停止", false, false, delegate { Stop(); });
            _stopBtn.IsEnabled = false;

            return Ui.Panel(Ui.Bar(left, _stopBtn), 4);
        }

        // ================= 中部 =================
        FrameworkElement BuildMid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(238) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var left = BuildCmdList();
            left.Margin = new Thickness(0, 0, 10, 0);
            g.Children.Add(left);

            var right = BuildRight();
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        FrameworkElement BuildCmdList()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = Ui.Bar(Ui.Row(8, Ui.Txt("命令", 12.5, false, true, false),
                                     Ui.Muted(NetCmds.All.Count + " 个", 10.5)), null);
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            _cmdList = new ListBox { Style = Styles.PickList() };
            foreach (var cmd in NetCmds.All) _cmdList.Items.Add(Item(cmd));
            _cmdList.SelectionChanged += delegate
            {
                int i = _cmdList.SelectedIndex;
                if (i >= 0 && i < NetCmds.All.Count) SelectCmd(NetCmds.All[i]);
            };
            Grid.SetRow(_cmdList, 1);
            g.Children.Add(_cmdList);

            var foot = Ui.Muted("除「端口连通」走 TCP 握手外，其余都是本机系统命令的图形封装；顶部显示等价命令行，方便拷给现场。", 10.5);
            foot.TextWrapping = TextWrapping.Wrap;
            foot.TextTrimming = TextTrimming.None;
            foot.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);

            return Ui.Panel(g, 12);
        }

        FrameworkElement Item(NetCmd c)
        {
            var tag = new Border
            {
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 0, 4, 0),
                Height = 16,
                VerticalAlignment = VerticalAlignment.Center
            };
            Ui.Res(tag, Border.BackgroundProperty, Theme.KSurface2);
            Ui.Res(tag, Border.BorderBrushProperty, Theme.KLine);

            var tagText = Ui.Txt(c.Short, 9.5, true, false, true);
            tagText.HorizontalAlignment = HorizontalAlignment.Center;
            tagText.VerticalAlignment = VerticalAlignment.Center;
            tag.Child = tagText;

            var name = Ui.Txt(c.Name, 12, false, true, false);
            var top = Ui.Row(6, tag, name);

            var desc = Ui.Muted(c.Desc, 10.5);
            desc.Margin = new Thickness(0, 2, 0, 0);

            var sp = new StackPanel();
            sp.Children.Add(top);
            sp.Children.Add(desc);
            return sp;
        }

        FrameworkElement BuildRight()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.Children.Add(BuildParamCard());

            var res = BuildResultCard();
            res.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(res, 1);
            g.Children.Add(res);
            return g;
        }

        FrameworkElement BuildParamCard()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            head.Children.Add(Ui.Txt("参数", 12.5, false, true, false));

            _cmdline = Ui.Muted("", 11);
            _cmdline.FontFamily = Ui.Mono;
            _cmdline.TextAlignment = TextAlignment.Right;
            _cmdline.Margin = new Thickness(12, 0, 12, 0);
            Grid.SetColumn(_cmdline, 1);
            head.Children.Add(_cmdline);

            _runBtn = Ui.BtnPri("执行", delegate { Run(); });
            Grid.SetColumn(_runBtn, 2);
            head.Children.Add(_runBtn);
            head.Margin = new Thickness(0, 0, 0, 10);
            g.Children.Add(head);

            _form = new WrapPanel { Orientation = Orientation.Horizontal };
            Grid.SetRow(_form, 1);
            g.Children.Add(_form);

            _chipRow = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 0) };
            Grid.SetRow(_chipRow, 2);
            g.Children.Add(_chipRow);

            return Ui.Panel(g, 12);
        }

        FrameworkElement BuildResultCard()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _resHint = Ui.Muted("", 10.5);
            head.Children.Add(Ui.Row(8, Ui.Txt("结果", 12.5, false, true, false), _resHint));

            _tabTable = Ui.Btn("表格", true, true, delegate { SetView(0); });
            _tabRaw = Ui.Btn("命令输出", false, true, delegate { SetView(1); });
            var copy = Ui.Btn("复制", false, true, delegate { CopyResult(); });
            _tabTable.Margin = new Thickness(0, 0, 6, 0);
            _tabRaw.Margin = new Thickness(0, 0, 6, 0);

            var right = Ui.Row(0, _tabTable, _tabRaw, copy);
            Grid.SetColumn(right, 2);
            head.Children.Add(right);
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            // 状态芯片 + 指标
            _badge = new Border
            {
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(9, 2, 9, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            _badgeText = Ui.Txt("就绪", 11, false, true, true);
            _badge.Child = _badgeText;
            Ui.Res(_badge, Border.BackgroundProperty, Theme.KSurface2);
            Ui.Res(_badgeText, TextBlock.ForegroundProperty, Theme.KMuted);

            _mTime = Ui.Muted("—", 11);
            _mTime.FontFamily = Ui.Mono;
            _mExtra = Ui.Muted("", 11);

            var metrics = Ui.Row(14,
                _badge,
                Ui.Row(4, Ui.Muted("耗时", 10.5), _mTime),
                _mExtra);
            metrics.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(metrics, 1);
            g.Children.Add(metrics);

            var body = new Grid();
            _grid = GridKit.Make();
            _grid.ItemsSource = _rows;
            _grid.CanUserSortColumns = false;
            body.Children.Add(_grid);

            _rawHost = new StackPanel();
            _rawScroll = new ScrollViewer
            {
                Content = _rawHost,
                Visibility = Visibility.Collapsed,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(10, 8, 8, 8)
            };
            Ui.Res(_rawScroll, ScrollViewer.BackgroundProperty, Theme.KSurface2);
            body.Children.Add(_rawScroll);

            _empty = Ui.Muted(EmptyHint, 11.5);
            _empty.HorizontalAlignment = HorizontalAlignment.Center;
            _empty.VerticalAlignment = VerticalAlignment.Center;
            body.Children.Add(_empty);

            Grid.SetRow(body, 2);
            g.Children.Add(body);

            return Ui.Panel(g, 12);
        }

        static Style GridRowStyle()
        {
            var st = new Style(typeof(DataGridRow));
            st.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new Binding("Tip")));
            return st;
        }

        FrameworkElement BuildStatus()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);
            _stMsg = Ui.Txt("就绪", 11.5, false, true, false);

            var left = Ui.Row(0, _dot, _stMsg);
            g.Children.Add(left);

            _stDetail = Ui.Muted("", 10.5);
            _stDetail.Margin = new Thickness(10, 0, 10, 0);
            Grid.SetColumn(_stDetail, 1);
            g.Children.Add(_stDetail);

            _stRight = Ui.Muted("", 10.5);
            var right = Ui.Row(10, _stRight, Ui.Muted("Enter 执行", 10.5));
            Grid.SetColumn(right, 2);
            g.Children.Add(right);

            var b = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Height = 34,
                Padding = new Thickness(11, 0, 11, 0),
                Child = g
            };
            Ui.Res(b, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(b, Border.BorderBrushProperty, Theme.KLine);
            return b;
        }

        // ================= 选中命令 =================
        void SelectById(string id)
        {
            int idx = 0;
            for (int i = 0; i < NetCmds.All.Count; i++)
                if (NetCmds.All[i].Id == id) { idx = i; break; }
            _cmdList.SelectedIndex = idx;
        }

        void SelectCmd(NetCmd c)
        {
            Stop();
            _ctx = null;
            _cur = c;

            BuildForm();
            UpdateCmdLine();
            RebuildColumns();

            _rows.Clear();
            SetRaw("");
            _empty.Text = EmptyHint;
            _empty.Visibility = Visibility.Visible;
            _badgeText.Text = "就绪";
            SetBadgeKind(0);
            _mTime.Text = "—";
            _mExtra.Text = "";
            _resHint.Text = "";
            _stRight.Text = c.Name;
            SetStatus(0, "就绪", "填好参数按回车执行");

            Cfg.S.Ui["netdiag.cmd"] = c.Id;
            Cfg.Save();
        }

        void BuildForm()
        {
            _form.Children.Clear();
            _chipRow.Children.Clear();
            _eds.Clear();

            foreach (var f in _cur.Fields)
            {
                if (f.Kind == "chk")
                {
                    var cb = Ui.Chk(f.ChkText, Saved(f.Key) == "1", delegate { UpdateCmdLine(); });
                    cb.Margin = new Thickness(0, 20, 16, 6);
                    _form.Children.Add(cb);
                    _eds[f.Key] = cb;
                    continue;
                }

                FrameworkElement ctl;
                if (f.Kind == "sel")
                {
                    ctl = Ui.Combo(f.Opts, Saved(f.Key), f.Width, delegate { UpdateCmdLine(); });
                }
                else
                {
                    var tb = Ui.Input(Saved(f.Key), f.Width, f.Kind == "text");
                    tb.TextChanged += delegate { UpdateCmdLine(); };
                    tb.KeyDown += delegate(object s, KeyEventArgs e)
                    {
                        if (e.Key == Key.Enter) { e.Handled = true; Run(); }
                    };
                    ctl = tb;
                }

                var sp = new StackPanel { Margin = new Thickness(0, 0, 14, 8) };
                var lb = Ui.Label(f.Label);
                lb.Margin = new Thickness(0, 0, 0, 4);
                sp.Children.Add(lb);
                sp.Children.Add(ctl);
                _form.Children.Add(sp);
                _eds[f.Key] = ctl;
            }

            if (_cur.Chips.Length > 0)
            {
                var lb = Ui.Muted("常用", 10.5);
                lb.Margin = new Thickness(0, 0, 8, 0);
                _chipRow.Children.Add(lb);

                foreach (string chip in _cur.Chips)
                {
                    string v = chip;
                    var b = Ui.Btn(v, false, true, delegate { ApplyChip(v); });
                    b.FontFamily = Ui.Mono;
                    b.Margin = new Thickness(0, 2, 6, 2);
                    _chipRow.Children.Add(b);
                }
            }
        }

        string Saved(string key)
        {
            string v;
            if (Cfg.S.Ui.TryGetValue("netdiag." + _cur.Id + "." + key, out v) && v != null) return v;

            foreach (var f in _cur.Fields)
                if (f.Key == key) return f.Default;
            return "";
        }

        void ApplyChip(string chip)
        {
            if (_cur.ChipKey == null) return;
            var tb = _eds[_cur.ChipKey] as TextBox;
            if (tb == null) return;

            if (chip == "全部") { tb.Text = ""; return; }

            if (_cur.ChipAppend)
            {
                var list = NetProc.Ports(tb.Text);
                var strs = new List<string>();
                foreach (int p in list) strs.Add(p.ToString());

                if (strs.Contains(chip)) strs.Remove(chip);
                else strs.Add(chip);
                tb.Text = string.Join(",", strs.ToArray());
            }
            else
            {
                tb.Text = chip;
                tb.CaretIndex = chip.Length;
            }
            UpdateCmdLine();
        }

        Dictionary<string, string> Vals()
        {
            var v = new Dictionary<string, string>();
            foreach (var kv in _eds)
            {
                var tb = kv.Value as TextBox;
                if (tb != null) { v[kv.Key] = tb.Text.Trim(); continue; }
                var cb = kv.Value as CheckBox;
                if (cb != null) { v[kv.Key] = cb.IsChecked == true ? "1" : "0"; continue; }
                var sb = kv.Value as SelectBox;
                if (sb != null) { v[kv.Key] = sb.SelectedItem ?? ""; }
            }
            return v;
        }

        void SaveValues(Dictionary<string, string> v)
        {
            foreach (var kv in v) Cfg.S.Ui["netdiag." + _cur.Id + "." + kv.Key] = kv.Value;
            Cfg.S.Ui["netdiag.cmd"] = _cur.Id;
            Cfg.Save();
        }

        void UpdateCmdLine()
        {
            if (_cur == null) return;
            string text;
            try { text = _cur.CmdLine(Vals()); }
            catch { text = ""; }
            _cmdline.Text = text;
            _cmdline.ToolTip = text;
        }

        void FocusFirstInput()
        {
            foreach (var f in _cur.Fields)
            {
                var tb = _eds.ContainsKey(f.Key) ? _eds[f.Key] as TextBox : null;
                if (tb == null) continue;
                tb.Focus();
                tb.CaretIndex = tb.Text.Length;
                return;
            }
            Focus();
        }

        // ================= 结果表 =================
        void RebuildColumns()
        {
            _grid.Columns.Clear();
            if (_cur == null) return;

            for (int i = 0; i < _cur.Cols.Length; i++)
            {
                NetCol col = _cur.Cols[i];
                var dg = new DataGridTemplateColumn { Header = col.Header };
                dg.Width = col.Star ? new DataGridLength(1, DataGridLengthUnitType.Star)
                                    : new DataGridLength(col.Width);
                dg.CellTemplate = CellTpl(i, col.Mono);
                _grid.Columns.Add(dg);
            }
        }

        static DataTemplate CellTpl(int index, bool mono)
        {
            var tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetValue(TextBlock.TextProperty, new Binding("Cells[" + index + "]"));
            tb.SetValue(TextBlock.FontFamilyProperty, mono ? Ui.Mono : Ui.Sans);
            tb.SetValue(TextBlock.FontSizeProperty, 11.5);
            tb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            tb.SetValue(TextBlock.TextWrappingProperty, TextWrapping.NoWrap);
            tb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            tb.SetValue(FrameworkElement.ToolTipProperty, new Binding("Tip"));

            var st = new Style(typeof(TextBlock));
            st.Setters.Add(new Setter(TextBlock.ForegroundProperty, Styles.Dyn(Theme.KText)));
            AddStyleTrigger(st, index, "ok", Theme.KOk, true);
            AddStyleTrigger(st, index, "bad", Theme.KWarn, true);
            AddStyleTrigger(st, index, "dim", Theme.KMuted, false);
            tb.SetValue(FrameworkElement.StyleProperty, st);

            return new DataTemplate { VisualTree = tb };
        }

        static void AddStyleTrigger(Style st, int index, string flag, string brushKey, bool bold)
        {
            var dt = new DataTrigger { Binding = new Binding("Styles[" + index + "]"), Value = flag };
            dt.Setters.Add(new Setter(TextBlock.ForegroundProperty, Styles.Dyn(brushKey)));
            if (bold) dt.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.SemiBold));
            st.Triggers.Add(dt);
        }

        void AddRow(NetRow r)
        {
            int n = _cur == null ? 0 : _cur.Cols.Length;
            if (r.Cells == null) r.Cells = new string[0];

            if (r.Cells.Length != n || r.Styles.Length != n)
            {
                var cs = new string[n];
                var ss = new string[n];
                for (int i = 0; i < n; i++)
                {
                    cs[i] = i < r.Cells.Length ? r.Cells[i] : "";
                    ss[i] = i < r.Styles.Length ? r.Styles[i] : "";
                }
                r.Cells = cs;
                r.Styles = ss;
            }
            _rows.Add(r);
            _empty.Visibility = Visibility.Collapsed;
        }

        // ================= 原始输出 =================
        void SetRaw(string text)
        {
            _rawHost.Children.Clear();
            _rawText.Length = 0;
            _rawText.Append(text);
            if (text.Length > 0) AddRawBlock(text);
        }

        void AppendRaw(string line)
        {
            if (_rawHost.Children.Count > 4000) return;
            if (_rawText.Length > 0) _rawText.AppendLine();
            _rawText.Append(line);
            AddRawBlock(line);
            if (_view == 1) _rawScroll.ScrollToEnd();
        }

        void AddRawBlock(string text)
        {
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            foreach (string one in lines)
            {
                var t = new TextBlock
                {
                    Text = one.Length == 0 ? " " : one,
                    FontFamily = Ui.Mono,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.NoWrap
                };
                if (one.IndexOf("超时") >= 0 || one.IndexOf("拒绝") >= 0 || one.IndexOf("失败") >= 0
                    || one.IndexOf("错误") >= 0 || one.IndexOf("无法访问") >= 0 || one.IndexOf("***") >= 0)
                    Ui.Res(t, TextBlock.ForegroundProperty, Theme.KWarn);
                else if (one.TrimStart().StartsWith("正在"))
                    Ui.Res(t, TextBlock.ForegroundProperty, Theme.KMuted);
                else
                    Ui.Res(t, TextBlock.ForegroundProperty, Theme.KText);
                _rawHost.Children.Add(t);
            }
        }

        void SetView(int v)
        {
            _view = v;
            _grid.Visibility = v == 0 ? Visibility.Visible : Visibility.Collapsed;
            _rawScroll.Visibility = v == 1 ? Visibility.Visible : Visibility.Collapsed;
            _tabTable.Style = Ui.BtnStyle(v == 0, true);
            _tabRaw.Style = Ui.BtnStyle(v == 1, true);
            _empty.Visibility = v == 0 && _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (v == 1) _rawScroll.ScrollToEnd();
        }

        // ================= 执行 =================
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                Run();
                return;
            }
            base.OnPreviewKeyDown(e);
        }

        void Run()
        {
            if (_running || _cur == null) return;

            var v = Vals();
            if (!string.IsNullOrEmpty(_cur.Required))
            {
                string val;
                v.TryGetValue(_cur.Required, out val);
                if (string.IsNullOrEmpty(val))
                {
                    SetStatus(2, "还有必填项没填", "把目标地址 / 名称填上再回车");
                    return;
                }
            }

            SaveValues(v);

            _running = true;
            _runBtn.IsEnabled = false;
            _stopBtn.IsEnabled = true;
            _rows.Clear();
            SetRaw("正在执行：" + SafeCmd(_cur.CmdLine(v)));
            _empty.Visibility = Visibility.Collapsed;
            _badgeText.Text = "检测中…";
            SetBadgeKind(0);
            _mTime.Text = "—";
            _mExtra.Text = "";
            _resHint.Text = "";
            SetStatus(0, "执行中…", SafeCmd(_cur.CmdLine(v)));

            var ctx = new NetCtx { V = v };
            // 换命令 / 重新执行时旧线程可能还在吐结果，比对 ctx 才认
            ctx.Row = delegate(NetRow row)
            {
                Dispatcher.BeginInvoke(new Action(delegate { if (ctx == _ctx) AddRow(row); }));
            };
            ctx.Raw = delegate(string line)
            {
                Dispatcher.BeginInvoke(new Action(delegate { if (ctx == _ctx) AppendRaw(line); }));
            };
            _ctx = ctx;

            var cmd = _cur;
            var sw = Stopwatch.StartNew();

            var th = new Thread(delegate()
            {
                try
                {
                    cmd.Run(ctx);
                }
                catch (Exception ex)
                {
                    ctx.R.SummaryOk = false;
                    ctx.R.Summary = "执行出错";
                    ctx.R.Detail = ex.Message;
                }
                sw.Stop();
                ctx.R.Ms = sw.ElapsedMilliseconds;
                Dispatcher.BeginInvoke(new Action(delegate { Finish(ctx); }));
            });
            th.IsBackground = true;
            th.Priority = ThreadPriority.BelowNormal;
            th.Start();
        }

        static string SafeCmd(string s) { return s == null ? "" : s; }

        void Stop()
        {
            if (_ctx != null) _ctx.Cancel = true;
            _running = false;
            if (_runBtn != null) _runBtn.IsEnabled = true;
            if (_stopBtn != null) _stopBtn.IsEnabled = false;
        }

        void Finish(NetCtx ctx)
        {
            if (ctx != _ctx || _cur == null) return;

            _running = false;
            _runBtn.IsEnabled = true;
            _stopBtn.IsEnabled = false;

            NetResult r = ctx.R;
            if (_rows.Count != r.Rows.Count)
            {
                _rows.Clear();
                foreach (var row in r.Rows) AddRow(row);
            }

            _mTime.Text = r.Ms <= 0 ? "—" : (r.Ms >= 1000 ? (r.Ms / 1000.0).ToString("0.0") + " s" : r.Ms + " ms");
            _mExtra.Text = r.Extra == null ? "" : r.Extra;
            if (!string.IsNullOrEmpty(r.Hint)) _resHint.Text = r.Hint;

            if (!string.IsNullOrEmpty(r.Badge))
            {
                _badgeText.Text = r.Badge;
                SetBadgeKind(r.BadgeKind);
            }

            SetStatus(r.SummaryOk ? 1 : 2, r.Summary, r.Detail);

            bool empty = _rows.Count == 0;
            if (empty && _view == 0) _empty.Visibility = Visibility.Visible;
            if (empty) _empty.Text = string.IsNullOrEmpty(r.Summary) ? "没有结果" : r.Summary;
        }

        void SetBadgeKind(int kind)
        {
            Ui.Res(_badge, Border.BackgroundProperty,
                   kind == 1 ? Theme.KOkSoft : kind == 2 ? Theme.KWarnSoft : Theme.KSurface2);
            Ui.Res(_badgeText, TextBlock.ForegroundProperty,
                   kind == 1 ? Theme.KOk : kind == 2 ? Theme.KWarn : Theme.KMuted);
        }

        /// <summary>0 就绪 / 1 成功 / 2 失败。</summary>
        void SetStatus(int kind, string msg, string detail)
        {
            Ui.Res(_dot, Shape.FillProperty,
                   kind == 1 ? Theme.KOk : kind == 2 ? Theme.KWarn : Theme.KMuted);
            Ui.Res(_stMsg, TextBlock.ForegroundProperty, kind == 2 ? Theme.KWarn : Theme.KText);
            _stMsg.Text = msg == null ? "" : msg;
            _stDetail.Text = detail == null ? "" : detail;
        }

        // ================= 复制 =================
        void CopyResult()
        {
            string text;
            if (_view == 1)
            {
                text = _rawText.ToString();
            }
            else
            {
                var sb = new StringBuilder();
                for (int i = 0; i < _cur.Cols.Length; i++)
                {
                    if (i > 0) sb.Append('\t');
                    sb.Append(_cur.Cols[i].Header);
                }
                foreach (var row in _rows)
                {
                    sb.AppendLine();
                    for (int i = 0; i < row.Cells.Length; i++)
                    {
                        if (i > 0) sb.Append('\t');
                        sb.Append(row.Cells[i]);
                    }
                }
                text = sb.ToString();
            }

            if (string.IsNullOrEmpty(text)) { SetStatus(2, "没有可复制的内容", ""); return; }
            try
            {
                Clipboard.SetText(text);
                SetStatus(1, "已复制", _view == 1 ? "命令输出原文" : _rows.Count + " 行表格");
            }
            catch { SetStatus(2, "复制失败", "剪贴板被别的程序占着"); }
        }
    }
}
