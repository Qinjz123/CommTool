using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CommTool
{
    /// <summary>
    /// 数据库连接配置弹窗 —— 版式与主程序「数据库连接配置」一致：
    /// 左边数据库类型列表，右边该类型的参数行，顶部连接串预览，底部提示条 + 测试/查询表/还原/确定。
    /// </summary>
    static class DbDialog
    {
        const int TEST_NONE = 0, TEST_BUSY = 1, TEST_OK = 2, TEST_BAD = 3;

        static DbCfg _db, _old;
        static DbKind _kind;
        static List<DbField> _rows = new List<DbField>();
        static List<RowCtl> _ctls = new List<RowCtl>();
        static List<TypeCtl> _types = new List<TypeCtl>();
        static bool _busy;
        static int _state = TEST_NONE;
        static Action _onApply;

        static TextBlock _connText;
        static TextBlock _grpName, _grpSub;
        static TextBlock _badgeText, _resText;
        static Ellipse _badgeDot, _resDot;
        static Border _badge, _tipBar;
        static TextBlock _tipTitle, _tipBody;
        static Button _btnTest;
        static StackPanel _rowHost;

        class RowCtl
        {
            public DbField F;
            public Control Input;
            public TextBlock State;
            public Grid Host;
        }

        class TypeCtl
        {
            public DbKind Kind;
            public Border Host;
            public Border Badge;
            public TextBlock BadgeText;
            public TextBlock Name;
            public TextBlock Sub;
        }

        public static void Open(Action onApply)
        {
            _db = Cfg.S.Db.Clone();
            _old = Cfg.S.Db.Clone();
            _kind = DbDefs.Parse(_db.Type);
            _onApply = onApply;
            _state = TEST_NONE;
            _busy = false;

            var body = BuildBody();
            var foot = BuildFoot();

            // 首次进入时把选中类型的行建出来
            RebuildRows();
            RebuildTypes();
            RefreshHeader();
            SetState(TEST_NONE, null);

            Overlay.ShowEx("数据库连接配置", "带 * 号的为必填项 · 保存后缓存到本机注册表，下次打开自动加载",
                body, foot, 780, 588, false);
        }

        // ---------------- 骨架 ----------------

        static FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 顶部：连接串预览 + 状态
            _connText = Ui.Txt("", 11, true, false, true);
            _connText.TextTrimming = TextTrimming.CharacterEllipsis;

            _badgeDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            Ui.Res(_badgeDot, Shape.FillProperty, Theme.KMuted);
            _badgeText = Ui.Muted("未测试", 11);
            _badge = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 0, 9, 0),
                Height = 24,
                VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent
            };
            _badge.Child = Ui.Row(0, _badgeDot, _badgeText);

            var conn = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 0, 8, 0),
                Height = 34
            };
            Ui.Res(conn, Border.BackgroundProperty, Theme.KSurface2);
            Ui.Res(conn, Border.BorderBrushProperty, Theme.KLine);
            var connRow = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_badge, Dock.Right);
            _badge.Margin = new Thickness(8, 0, 0, 0);
            connRow.Children.Add(_badge);
            connRow.Children.Add(_connText);
            conn.Child = connRow;
            g.Children.Add(conn);

            // 中间：左类型列表 + 右参数
            var mid = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            mid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(172) });
            mid.ColumnDefinitions.Add(new ColumnDefinition());
            mid.Children.Add(BuildTypes());

            var right = BuildParamArea();
            Grid.SetColumn(right, 1);
            right.Margin = new Thickness(12, 0, 0, 0);
            mid.Children.Add(right);
            Grid.SetRow(mid, 1);
            g.Children.Add(mid);

            // 底部：提示条
            _tipTitle = Ui.Txt("", 11.5, false, true, false);
            _tipBody = Ui.Muted("", 10.5);
            _tipBody.TextWrapping = TextWrapping.Wrap;
            _tipBody.TextTrimming = TextTrimming.None;
            _tipBody.MaxHeight = 64;
            _tipBody.VerticalAlignment = VerticalAlignment.Top;

            _tipBar = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 8, 11, 8),
                Margin = new Thickness(0, 12, 0, 0)
            };
            _tipBar.Child = Ui.Col(3, _tipTitle, _tipBody);
            Grid.SetRow(_tipBar, 2);
            g.Children.Add(_tipBar);

            return g;
        }

        static FrameworkElement BuildTypes()
        {
            _types.Clear();
            var sp = new StackPanel();

            foreach (DbKind k in DbDefs.Order)
            {
                var ctl = new TypeCtl { Kind = k };
                ctl.Name = Ui.Txt(DbDefs.Name(k), 11.5, false, false, false);
                ctl.BadgeText = Ui.Muted(DbDefs.Count(k) + " 项", 10);
                ctl.Badge = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(6, 0, 6, 0),
                    Height = 18,
                    VerticalAlignment = VerticalAlignment.Center
                };
                ctl.Badge.Child = ctl.BadgeText;
                Ui.Res(ctl.Badge, Border.BackgroundProperty, Theme.KSurface2);

                var top = Ui.Bar(ctl.Name, ctl.Badge);
                ctl.Sub = Ui.Muted(DbDefs.FieldsText(k), 10);
                ctl.Sub.Margin = new Thickness(0, 2, 0, 0);

                ctl.Host = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(9, 5, 8, 5),
                    Margin = new Thickness(0, 0, 0, 2),
                    Cursor = Cursors.Hand,
                    Background = Brushes.Transparent,
                    BorderBrush = Brushes.Transparent
                };
                ctl.Host.Child = Ui.Col(0, top, ctl.Sub);
                ctl.Host.MouseLeftButtonUp += (s, e) => SwitchType(ctl.Kind);

                _types.Add(ctl);
                sp.Children.Add(ctl.Host);
            }

            var sv = new ScrollViewer
            {
                Content = sp,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            return sv;
        }

        static FrameworkElement BuildParamArea()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            _grpName = Ui.Txt("Access", 12.5, false, true, false);
            _grpSub = Ui.Muted("共 0 项参数", 10.5);
            var head = Ui.Row(8, _grpName, _grpSub);
            head.Margin = new Thickness(0, 0, 0, 10);
            g.Children.Add(head);

            _rowHost = new StackPanel();
            var sv = new ScrollViewer
            {
                Content = _rowHost,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            Grid.SetRow(sv, 1);
            g.Children.Add(sv);
            return g;
        }

        static FrameworkElement BuildFoot()
        {
            _btnTest = Ui.Btn("测试连接", (s, e) => Test());
            var reset = Ui.Btn("还原", (s, e) =>
            {
                _db = _old.Clone();
                _kind = DbDefs.Parse(_db.Type);
                RebuildTypes();
                RebuildRows();
                RefreshHeader();
                SetState(TEST_NONE, null);
            });

            var cancel = Ui.Btn("取消", (s, e) => ShellWindow.Instance.HideOverlay());
            var ok = Ui.BtnPri("确定", (s, e) => Apply());
            cancel.Margin = new Thickness(0, 0, 8, 0);

            var left = Ui.Row(8, _btnTest, reset);
            var right = Ui.Row(0, cancel, ok);

            // 测试结果那行放在按钮左边（窄一点，长的错误走提示条）
            _resDot = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            Ui.Res(_resDot, Shape.FillProperty, Theme.KMuted);
            _resText = Ui.Muted("未测试", 10.5);
            _resText.MaxWidth = 190;
            var res = Ui.Row(0, _resDot, _resText);
            res.Margin = new Thickness(12, 0, 0, 0);
            left.Children.Add(res);

            return Ui.Bar(left, right);
        }

        // ---------------- 渲染 ----------------

        static void RebuildRows()
        {
            _rows = DbDefs.Build(_kind, _db);
            _ctls.Clear();
            _rowHost.Children.Clear();

            foreach (DbField f in _rows)
            {
                var ctl = new RowCtl { F = f };
                var g = new Grid { Margin = new Thickness(0, 0, 0, 8) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(104) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });

                // 标签（必填加红星）
                var lab = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                lab.Children.Add(Ui.Txt(f.Label, 11, true, false, false));
                if (f.Required)
                {
                    var star = Ui.Txt("*", 11, false, false, false);
                    Ui.Res(star, TextBlock.ForegroundProperty, Theme.KWarn);
                    star.Margin = new Thickness(2, 0, 0, 0);
                    lab.Children.Add(star);
                }
                g.Children.Add(new Border { Child = lab, VerticalAlignment = VerticalAlignment.Center });

                // 输入控件：密码框 / 文件行 / 普通输入
                Control input;
                FrameworkElement inputHost;
                bool ro = f.NotUsed;

                if (f.Kind == DbFieldKind.Password)
                {
                    var pb = new PasswordBox
                    {
                        Height = 30,
                        Padding = new Thickness(10, 0, 10, 0),
                        VerticalContentAlignment = VerticalAlignment.Center,
                        IsEnabled = !ro,
                        FontFamily = Ui.Mono
                    };
                    pb.Password = f.Value;
                    Ui.Res(pb, Control.BackgroundProperty, Theme.KSurface2);
                    Ui.Res(pb, Control.ForegroundProperty, Theme.KText);
                    Ui.Res(pb, Control.BorderBrushProperty, Theme.KLine);
                    pb.PasswordChanged += (s, e) => OnEdit();
                    input = pb;
                    inputHost = pb;
                }
                else if (f.Kind == DbFieldKind.File)
                {
                    var ph = new PhInput(f.Value, f.Hint, false);
                    ph.Box.IsReadOnly = ro;
                    ph.Box.TextChanged += (s, e) => OnEdit();
                    var pick = Ui.Btn("选择…", (s, e) =>
                    {
                        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = FileFilter() };
                        if (dlg.ShowDialog() == true) ph.Box.Text = dlg.FileName;
                    });
                    var row = new DockPanel { LastChildFill = true };
                    DockPanel.SetDock(pick, Dock.Right);
                    pick.Margin = new Thickness(6, 0, 0, 0);
                    row.Children.Add(pick);
                    row.Children.Add(ph);
                    input = ph.Box;
                    inputHost = row;
                }
                else
                {
                    var ph = new PhInput(f.Value, f.Hint, false);
                    ph.Box.IsReadOnly = ro;
                    ph.Box.TextChanged += (s, e) => OnEdit();
                    input = ph.Box;
                    inputHost = ph;
                }

                inputHost.Margin = new Thickness(0, 0, 8, 0);
                if (ro) inputHost.Opacity = 0.55;
                Grid.SetColumn(inputHost, 1);
                g.Children.Add(inputHost);

                // 右侧状态
                ctl.State = Ui.Muted("", 10);
                ctl.State.TextAlignment = TextAlignment.Right;
                ctl.State.TextTrimming = TextTrimming.None;
                ctl.State.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(ctl.State, 2);
                g.Children.Add(ctl.State);

                ctl.Input = input;
                ctl.Host = g;
                _ctls.Add(ctl);
                _rowHost.Children.Add(g);
            }

            _grpName.Text = DbDefs.Name(_kind);
            _grpSub.Text = "共 " + DbDefs.Count(_kind) + " 项参数";
            RefreshRowStates();
        }

        static void RebuildTypes()
        {
            foreach (TypeCtl t in _types)
            {
                bool sel = t.Kind == _kind;
                if (sel)
                {
                    Ui.Res(t.Host, Border.BackgroundProperty, Theme.KAccentSoft);
                    Ui.Res(t.Host, Border.BorderBrushProperty, Theme.KAccent);
                    Ui.Res(t.Name, TextBlock.ForegroundProperty, Theme.KAccent);
                    Ui.Res(t.Badge, Border.BackgroundProperty, Theme.KOkSoft);
                    Ui.Res(t.BadgeText, TextBlock.ForegroundProperty, Theme.KOk);
                }
                else
                {
                    t.Host.Background = Brushes.Transparent;
                    t.Host.BorderBrush = Brushes.Transparent;
                    Ui.Res(t.Name, TextBlock.ForegroundProperty, Theme.KText);
                    Ui.Res(t.Badge, Border.BackgroundProperty, Theme.KSurface2);
                    Ui.Res(t.BadgeText, TextBlock.ForegroundProperty, Theme.KMuted);
                }
                t.BadgeText.Text = sel ? "当前" : DbDefs.Count(t.Kind) + " 项";
                string sum = DbDefs.Summary(t.Kind, _db);
                t.Sub.Text = sel ? (sum.Length == 0 ? "（未配置）" : sum) : DbDefs.FieldsText(t.Kind);
            }
        }

        /// <summary>每行右侧状态：不使用 / 未填写 / 已填写 / 选填；测试失败过才把必填未填标红</summary>
        static void RefreshRowStates()
        {
            foreach (RowCtl c in _ctls)
            {
                DbField f = c.F;
                string text, key;
                if (f.NotUsed) { text = "不使用"; key = Theme.KMuted; }
                else if (f.Value.Length == 0 && f.Required) { text = "未填写"; key = Theme.KWarn; }
                else if (f.Value.Length > 0) { text = "已填写"; key = Theme.KOk; }
                else { text = "选填"; key = Theme.KMuted; }

                c.State.Text = text;
                Ui.Res(c.State, TextBlock.ForegroundProperty, key);
            }
        }

        static void RefreshHeader()
        {
            string s;
            try { s = DbDefs.MaskedConnStr(_db); }
            catch (Exception ex) { s = "（连接串生成失败：" + ex.Message + "）"; }
            if (s == null) s = "";
            _connText.Text = s;
            _connText.ToolTip = s.Length > 0 ? s : null;

            int all = 0, filled = 0;
            foreach (DbField f in _rows)
            {
                if (f.NotUsed) continue;
                all++;
                if (f.Value.Length > 0) filled++;
            }
            _grpSub.Text = "共 " + all + " 项参数 · 已填 " + filled;
        }

        // ---------------- 交互 ----------------

        static void SwitchType(DbKind k)
        {
            if (k == _kind) return;
            DbDefs.Push(_rows, _db);
            _kind = k;
            _db.Type = DbDefs.Name(k);
            RebuildRows();
            RebuildTypes();
            RefreshHeader();
            SetState(TEST_NONE, null);
        }

        /// <summary>任何一格改动：回写配置 → 刷连接串/统计 → 作废上一次连接结论</summary>
        static void OnEdit()
        {
            foreach (RowCtl c in _ctls)
            {
                c.F.Value = ReadValue(c);
            }
            DbDefs.Push(_rows, _db);
            RebuildTypes();
            RefreshHeader();
            RefreshRowStates();
            if (_state == TEST_OK || _state == TEST_BAD) SetState(TEST_NONE, null);
        }

        static string ReadValue(RowCtl c)
        {
            var pb = c.Input as PasswordBox;
            if (pb != null) return pb.Password;
            var tb = c.Input as TextBox;
            if (tb != null) return tb.Text;
            return "";
        }

        // ---------------- 测试连接 / 查询表 / 应用 ----------------

        static void Test()
        {
            if (_busy) return;
            foreach (RowCtl c in _ctls) c.F.Value = ReadValue(c);
            DbDefs.Push(_rows, _db);

            // 驱动 dll 不在（本程序没放到通讯程序目录下）就没必要等异步了，直接说清楚
            string miss = DbDriver.Check(_kind);
            if (miss != null)
            {
                SetState(TEST_BAD, miss + "：请把 CommTool.exe 放到通讯程序目录下（和那几个 dll 同级），"
                    + "或把该 dll 复制到本程序旁边。");
                _resText.Text = "连接失败";
                _resText.ToolTip = miss;
                return;
            }

            _busy = true;
            _btnTest.IsEnabled = false;
            SetState(TEST_BUSY, null);

            DbCfg snap = _db.Clone();
            Task.Factory.StartNew(() =>
            {
                string err = null, val = null;
                long ms = 0;
                try { val = DbDefs.Probe(snap, out ms); }
                catch (Exception ex) { err = ex.Message; }

                string e2 = err, v2 = val;
                long m2 = ms;
                Application.Current.Dispatcher.BeginInvoke(new Action(() => Finish(e2, v2, m2)));
            });
        }

        static void Finish(string err, string value, long ms)
        {
            _busy = false;
            _btnTest.IsEnabled = true;
            if (err == null)
            {
                SetState(TEST_OK, ms + " ms");
                if (!string.IsNullOrEmpty(value)) _resText.Text = "连接成功 · " + ms + " ms · " + value;
                else _resText.Text = "连接成功 · " + ms + " ms";
                _resText.ToolTip = _resText.Text;
            }
            else
            {
                SetState(TEST_BAD, err);
                _resText.Text = "连接失败";
                _resText.ToolTip = err;
            }
        }

        static void Apply()
        {
            foreach (RowCtl c in _ctls) c.F.Value = ReadValue(c);
            DbDefs.Push(_rows, _db);
            _db.Type = DbDefs.Name(_kind);
            Cfg.S.Db = _db.Clone();
            Cfg.Save();
            ShellWindow.Instance.HideOverlay();
            if (_onApply != null) _onApply();
        }

        static void SetState(int s, string msg)
        {
            _state = s;

            string badge, key, bgKey;
            if (s == TEST_BUSY) { badge = "正在连接…"; key = Theme.KMuted; bgKey = null; }
            else if (s == TEST_OK) { badge = msg == null ? "连接成功" : "连接成功 · " + msg; key = Theme.KOk; bgKey = Theme.KOkSoft; }
            else if (s == TEST_BAD) { badge = "连接失败"; key = Theme.KWarn; bgKey = Theme.KWarnSoft; }
            else { badge = "未测试"; key = Theme.KMuted; bgKey = null; }

            _badgeText.Text = badge;
            Ui.Res(_badgeText, TextBlock.ForegroundProperty, key);
            Ui.Res(_badgeDot, Shape.FillProperty, key);
            Ui.Res(_resDot, Shape.FillProperty, key);

            if (bgKey == null) _badge.Background = Brushes.Transparent;
            else Ui.Res(_badge, Border.BackgroundProperty, bgKey);

            if (s == TEST_NONE) { _resText.Text = "未测试"; _resText.ToolTip = null; }
            if (s == TEST_BUSY) { _resText.Text = "正在连接…"; _resText.ToolTip = null; }
            Ui.Res(_resText, TextBlock.ForegroundProperty, key);

            if (s == TEST_BAD) SetTipBad("连接失败", msg ?? "");
            else SetTipNormal();

            RefreshRowStates();
        }

        static void SetTipNormal()
        {
            Ui.Res(_tipBar, Border.BackgroundProperty, Theme.KAccentSoft);
            Ui.Res(_tipBar, Border.BorderBrushProperty, Theme.KAccentLine);
            Ui.Res(_tipTitle, TextBlock.ForegroundProperty, Theme.KAccent);
            _tipTitle.Text = DbDefs.Name(_kind);
            _tipBody.Text = DbDefs.Hint(_kind);
            Ui.Res(_tipBody, TextBlock.ForegroundProperty, Theme.KMuted);
        }

        static void SetTipBad(string title, string body)
        {
            Ui.Res(_tipBar, Border.BackgroundProperty, Theme.KWarnSoft);
            Ui.Res(_tipBar, Border.BorderBrushProperty, Theme.KWarn);
            Ui.Res(_tipTitle, TextBlock.ForegroundProperty, Theme.KWarn);
            _tipTitle.Text = title;
            _tipBody.Text = body;
            Ui.Res(_tipBody, TextBlock.ForegroundProperty, Theme.KWarn);
        }

        static string FileFilter()
        {
            switch (_kind)
            {
                case DbKind.SQLite: return "SQLite 数据库|*.db;*.db3;*.sqlite|所有文件|*.*";
                case DbKind.Access2007: return "Access 数据库|*.accdb;*.mdb|所有文件|*.*";
                default: return "Access 数据库|*.mdb;*.accdb|所有文件|*.*";
            }
        }
    }

    /// <summary>带占位提示的输入框（WPF 没有原生 placeholder，叠一层文字）。</summary>
    class PhInput : Grid
    {
        public TextBox Box;
        TextBlock _ph;

        public PhInput(string text, string hint, bool mono)
        {
            Box = Ui.Input(text, 0, mono);
            if (!string.IsNullOrEmpty(hint))
            {
                _ph = new TextBlock
                {
                    Text = hint,
                    FontSize = 11,
                    Margin = new Thickness(11, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    IsHitTestVisible = false,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Ui.Res(_ph, TextBlock.ForegroundProperty, Theme.KMuted);
                _ph.Opacity = 0.7;
                Children.Add(_ph);
            }
            Children.Add(Box);
            Box.TextChanged += (s, e) => Sync();
            Sync();
        }

        void Sync()
        {
            if (_ph != null) _ph.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
