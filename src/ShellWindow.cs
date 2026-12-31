using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace CommTool
{
    public class ShellWindow : Window
    {
        public static ShellWindow Instance;

        StackPanel _navHost, _tabHost;
        ScrollViewer _tabScroll;
        ContentControl _content;
        TextBox _search;
        Grid _root;
        Border _overlay, _shell, _titleBar, _sidebar;
        Action _overlayClose;
        Button _btnMax;
        bool _max;
        bool _startMax;
        double _normW, _normH, _normL, _normT;
        readonly Dictionary<string, NavItem> _navs = new Dictionary<string, NavItem>();
        readonly Dictionary<string, FrameworkElement> _pages = new Dictionary<string, FrameworkElement>();
        readonly List<string> _open = new List<string>();
        string _cur = "";
        Button _btnDark, _btnLight;

        public ShellWindow()
        {
            Instance = this;
            Title = "调试工具 " + Tools.Ver;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            // 无边框透明窗口系统不会给拖边缩放，边框热区在 WM_NCHITTEST 钩子里自己算
            ResizeMode = ResizeMode.CanResize;
            MinWidth = 960;
            MinHeight = 600;
            // 默认给大一点：宽屏好放并排的源码/树，高一点少滚动
            Width = 1360;
            Height = 840;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ApplySavedBounds();
            FontFamily = Ui.Sans;
            FontSize = 12;
            SnapsToDevicePixels = true;
            UseLayoutRounding = true;
            Build();
            Theme.Changed += RefreshThemeButtons;
            // 启动时 Theme.Apply 已经在 Program 里跑过了，这里没有 Changed 事件，
            // 得自己按当前主题把「深色/浅色」的选中态刷一遍，否则总显示默认的深色被选中。
            RefreshThemeButtons();
            ShowTool("home");
            Closing += OnClosing;
            // 上次是最大化的话，等布局好了再切，否则 ToggleMax 里取的还原尺寸不对
            Loaded += (s, e) => { if (_startMax) ToggleMax(); };
            // 窗口句柄就绪后注册全局「显示 / 隐藏」快捷键 + 边框缩放热区
            SourceInitialized += (s, e) =>
            {
                Hotkey.Attach(this);
                var src = PresentationSource.FromVisual(this) as HwndSource;
                if (src != null) src.AddHook(WndProc);
            };
        }

        /// <summary>托盘菜单里点「退出」时置 true，让关闭走真正退出而不是缩到托盘。</summary>
        public bool Exiting { get; set; }

        // ---------------- 窗口大小记忆 ----------------
        // 存在 Cfg.S.Ui（键 win.w / win.h / win.l / win.t / win.max），跟其他界面记忆一起进注册表。

        static bool TryNum(string key, out double v)
        {
            string s;
            v = 0;
            return Cfg.S.Ui.TryGetValue(key, out s)
                   && double.TryParse(s, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out v)
                   && !double.IsNaN(v) && !double.IsInfinity(v);
        }

        static void PutNum(string key, double v)
        {
            Cfg.S.Ui[key] = v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>开窗时把上次的大小 / 位置套回去；没有记录或屏幕变了就按默认居中。</summary>
        void ApplySavedBounds()
        {
            double w, h, l, t;
            if (!TryNum("win.w", out w) || !TryNum("win.h", out h)) return;

            // 虚拟屏范围（多显示器拼起来），防止上次在副屏上、这次副屏拔了窗口跑到看不见的地方
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
            double vw = SystemParameters.VirtualScreenWidth, vh = SystemParameters.VirtualScreenHeight;
            w = Math.Min(Math.Max(w, MinWidth), Math.Max(vw, MinWidth));
            h = Math.Min(Math.Max(h, MinHeight), Math.Max(vh, MinHeight));

            if (TryNum("win.l", out l) && TryNum("win.t", out t)
                && l + w > vl + 120 && l < vl + vw - 120        // 左右至少露出 120 像素
                && t + 40 > vt && t < vt + vh - 40)             // 标题栏别在屏幕外
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = l; Top = t;
            }
            Width = w; Height = h;
            _startMax = Cfg.S.Ui.ContainsKey("win.max") && Cfg.S.Ui["win.max"] == "1";
        }

        /// <summary>关闭（含缩到托盘）前记下当前大小；最大化时记还原后的那一份。</summary>
        void SaveBounds()
        {
            if (_max)
            {
                PutNum("win.w", _normW); PutNum("win.h", _normH);
                PutNum("win.l", _normL); PutNum("win.t", _normT);
                Cfg.S.Ui["win.max"] = "1";
                return;
            }
            Rect r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (r.Width < 1 || r.Height < 1) return;    // 还没正常显示过就不覆盖旧记录
            PutNum("win.w", r.Width); PutNum("win.h", r.Height);
            PutNum("win.l", r.Left); PutNum("win.t", r.Top);
            Cfg.S.Ui["win.max"] = "0";
        }

        // ---------------- 边框拖拽缩放 ----------------
        const int WM_NCHITTEST = 0x0084;
        const double ResizeEdge = 6;

        IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_NCHITTEST || _max) return IntPtr.Zero;

            long lp = lParam.ToInt64();
            int sx = (short)(lp & 0xFFFF);
            int sy = (short)((lp >> 16) & 0xFFFF);
            var p = PointFromScreen(new Point(sx, sy));
            double w = ActualWidth, h = ActualHeight;

            bool left = p.X >= -ResizeEdge && p.X <= ResizeEdge;
            bool right = p.X >= w - ResizeEdge && p.X <= w + ResizeEdge;
            bool top = p.Y >= -ResizeEdge && p.Y <= ResizeEdge;
            bool bottom = p.Y >= h - ResizeEdge && p.Y <= h + ResizeEdge;

            int code = 0;
            if (top && left) code = 13;              // HTTOPLEFT
            else if (top && right) code = 14;        // HTTOPRIGHT
            else if (bottom && left) code = 16;      // HTBOTTOMLEFT
            else if (bottom && right) code = 17;     // HTBOTTOMRIGHT
            else if (left) code = 10;                // HTLEFT
            else if (right) code = 11;               // HTRIGHT
            else if (top) code = 12;                 // HTTOP
            else if (bottom) code = 15;              // HTBOTTOM
            if (code == 0) return IntPtr.Zero;

            handled = true;
            return new IntPtr(code);
        }

        void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            SaveBounds();
            // 选「最小化到托盘」时，点 × 只是藏起来
            if (!Exiting && Cfg.S.CloseToTray)
            {
                e.Cancel = true;
                Cfg.Save();
                Tray.ShowTray(true);
                Hide();
                return;
            }
            foreach (var p in _pages.Values) { var c = p as IClosable; if (c != null) c.OnClose(); }
            Cfg.Save();
            Tray.Dispose();
        }

        void Build()
        {
            var shell = new Border { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1) };
            _shell = shell;
            Ui.Res(shell, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(shell, Border.BorderBrushProperty, Theme.KLine);

            var root = new Grid();
            _root = root;
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            root.RowDefinitions.Add(new RowDefinition());

            var title = BuildTitleBar();
            root.Children.Add(title);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            body.ColumnDefinitions.Add(new ColumnDefinition());

            var side = BuildSidebar();
            _sidebar = side;
            body.Children.Add(side);

            var main = new Grid();
            main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            main.RowDefinitions.Add(new RowDefinition());

            var tabs = BuildTabStrip();
            main.Children.Add(tabs);

            _content = new ContentControl();
            var holder = new Border { Padding = new Thickness(12), Child = _content };
            Grid.SetRow(holder, 1);
            main.Children.Add(holder);

            Grid.SetColumn(main, 1);
            body.Children.Add(main);

            Grid.SetRow(body, 1);
            root.Children.Add(body);
            shell.Child = root;
            Content = shell;
        }

        FrameworkElement BuildTitleBar()
        {
            var bar = new Border { BorderThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(14, 14, 0, 0) };
            _titleBar = bar;
            Ui.Res(bar, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(bar, Border.BorderBrushProperty, Theme.KLine);
            bar.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed && !_max) DragMove(); };

            // 左上角标识：和 exe 图标同一套造型（圆角方块 + 循环双箭头）
            var logo = Icons.AppLogo(24);

            var name = Ui.Txt("调试工具", 13.5, false, true, false);
            var ver = Ui.Muted("· CommTool / " + Tools.Ver, 11);

            _btnDark = Ui.Btn("深色", true, true, (s, e) => { if (!Theme.IsDark) Theme.Toggle(); });
            _btnLight = Ui.Btn("浅色", false, true, (s, e) => { if (Theme.IsDark) Theme.Toggle(); });
            _btnMax = Ui.Btn("□", false, true, (s, e) => ToggleMax());
            _btnMax.FontSize = 14;
            _btnMax.Width = 30;
            var min = Ui.Btn("–", false, true, (s, e) => WindowState = WindowState.Minimized);
            min.Width = 30;
            var close = Ui.Btn("×", false, true, (s, e) => Close());
            close.Margin = new Thickness(6, 0, 0, 0);
            close.Width = 30;

            var right = Ui.Row(6, _btnDark, _btnLight, min, _btnMax, close);

            var dp = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 10, 0) };
            DockPanel.SetDock(right, Dock.Right);
            dp.Children.Add(right);
            dp.Children.Add(Ui.Row(10, logo, name, ver));
            bar.Child = dp;
            return bar;
        }

        void RefreshThemeButtons()
        {
            if (_btnDark == null) return;
            _btnDark.Style = Ui.BtnStyle(Theme.IsDark, true);
            _btnLight.Style = Ui.BtnStyle(!Theme.IsDark, true);
        }

        /// <summary>F11 / 标题栏按钮切换最大化：按工作区铺满（保留任务栏），圆角与边框一并去掉。</summary>
        public void ToggleMax()
        {
            if (!_max)
            {
                _normW = Width; _normH = Height; _normL = Left; _normT = Top;
                var wa = SystemParameters.WorkArea;
                Left = wa.Left; Top = wa.Top;
                Width = wa.Width; Height = wa.Height;
                _shell.CornerRadius = new CornerRadius(0);
                _shell.BorderThickness = new Thickness(0);
                _titleBar.CornerRadius = new CornerRadius(0);
                _titleBar.BorderThickness = new Thickness(0);
                _sidebar.CornerRadius = new CornerRadius(0);
                _btnMax.Content = "❐";
                _max = true;
            }
            else
            {
                Width = _normW; Height = _normH; Left = _normL; Top = _normT;
                _shell.CornerRadius = new CornerRadius(14);
                _shell.BorderThickness = new Thickness(1);
                _titleBar.CornerRadius = new CornerRadius(14, 14, 0, 0);
                _titleBar.BorderThickness = new Thickness(0, 0, 0, 1);
                _sidebar.CornerRadius = new CornerRadius(0, 0, 0, 14);
                _btnMax.Content = "□";
                _max = false;
            }
        }

        Border BuildSidebar()
        {
            // 左下角要跟着窗口圆角走：Border 不裁剪子元素，方角的白底会把外壳的圆角边框盖掉，
            // 看上去就是「左下角的线断了」。
            var sb = new Border { BorderThickness = new Thickness(0, 0, 1, 0), CornerRadius = new CornerRadius(0, 0, 0, 14) };
            Ui.Res(sb, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(sb, Border.BorderBrushProperty, Theme.KLine);

            var host = new StackPanel();
            _navHost = host;

            var pw = new Grid { Margin = new Thickness(12, 12, 12, 2) };
            var tb = Ui.Input("", 0, false);
            tb.Height = 30;
            var ph = Ui.Txt("搜索工具…", 12, true, false, false);
            ph.Margin = new Thickness(11, 0, 0, 0);
            ph.IsHitTestVisible = false;
            pw.Children.Add(tb);
            pw.Children.Add(ph);
            tb.TextChanged += (s, e) =>
            {
                ph.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                Filter(tb.Text);
            };
            _search = tb;

            string grp = null;
            foreach (var t in Tools.All)
            {
                if (t.Group != grp)
                {
                    grp = t.Group;
                    var gl = Ui.Muted(grp, 10.5);
                    gl.Margin = new Thickness(18, 12, 12, 5);
                    host.Children.Add(gl);
                }
                var item = new NavItem(t, ShowTool);
                _navs[t.Id] = item;
                host.Children.Add(item);
            }

            var foot = BuildSidebarFoot();

            // 窗口拉矮时导航条目会超出侧栏高度，套一层滚动：搜索框和底部按钮固定，只滚中间的列表
            var navScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                Content = host,
                Padding = new Thickness(0, 0, 0, 6)
            };
            navScroll.PreviewMouseWheel += (s, e) =>
            {
                if (navScroll.ScrollableHeight <= 0) return;
                navScroll.ScrollToVerticalOffset(navScroll.VerticalOffset - e.Delta);
                e.Handled = true;
            };

            var dp = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(pw, Dock.Top);
            dp.Children.Add(pw);
            DockPanel.SetDock(foot, Dock.Bottom);
            dp.Children.Add(foot);
            dp.Children.Add(navScroll);

            sb.Child = dp;
            return sb;
        }

        /// <summary>侧栏底部的「设置」「关于」，等宽两块，和上面导航条目留一条分隔线。</summary>
        FrameworkElement BuildSidebarFoot()
        {
            var g = new Grid { Margin = new Thickness(10, 8, 10, 10) };
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var set = Ui.Btn("设置", false, true, (s, e) => AppDialogs.OpenSettings());
            var about = Ui.Btn("关于", false, true, (s, e) => AppDialogs.About());
            set.Height = 26;
            about.Height = 26;
            set.HorizontalAlignment = HorizontalAlignment.Stretch;
            about.HorizontalAlignment = HorizontalAlignment.Stretch;
            about.Margin = new Thickness(6, 0, 0, 0);
            g.Children.Add(set);
            Grid.SetColumn(about, 1);
            g.Children.Add(about);

            var line = new Border { Height = 1, Margin = new Thickness(0, 0, 0, 10) };
            Ui.Res(line, Border.BackgroundProperty, Theme.KLine);

            var wrap = new StackPanel();
            wrap.Children.Add(line);
            wrap.Children.Add(g);
            return wrap;
        }

        void Filter(string key)
        {
            key = (key ?? "").Trim().ToLower();
            foreach (var kv in _navs)
            {
                var t = Tools.Get(kv.Key);
                var hit = key.Length == 0 || t.Name.ToLower().Contains(key) || kv.Key.Contains(key);
                kv.Value.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        FrameworkElement BuildTabStrip()
        {
            _tabHost = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 0, 0) };
            // 开的标签太多时会溢出，套一层隐藏滚动条的横向滚动：滚轮横滚 + 激活页自动滚进视野
            _tabScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _tabHost
            };
            _tabScroll.MouseWheel += (s, e) =>
            {
                if (_tabScroll.ScrollableWidth > 0)
                {
                    _tabScroll.ScrollToHorizontalOffset(_tabScroll.HorizontalOffset - e.Delta);
                    e.Handled = true;
                }
            };
            var b = new Border { ClipToBounds = true, Child = _tabScroll };
            return b;
        }

        FrameworkElement MakeTab(string id, string name, bool closable)
        {
            bool on = id == _cur;
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            var lbl = Ui.Txt(name, 12.5, !on, false, false);
            if (on) Ui.Res(lbl, TextBlock.ForegroundProperty, Theme.KAccent);
            row.Children.Add(lbl);

            if (closable)
            {
                var x = Ui.Txt("×", 14, true, false, false);
                x.Margin = new Thickness(8, -2, 0, 0);
                x.Cursor = Cursors.Hand;
                x.MouseLeftButtonUp += (s, e) => { e.Handled = true; CloseTab(id); };
                row.Children.Add(x);
            }

            var line = new Border { Height = 2, CornerRadius = new CornerRadius(1) };
            Ui.Res(line, Border.BackgroundProperty, Theme.KAccent);
            line.Visibility = on ? Visibility.Visible : Visibility.Hidden;

            g.Children.Add(row);
            Grid.SetRow(line, 1);
            g.Children.Add(line);

            var b = new Border { Height = 40, Padding = new Thickness(14, 0, 14, 0), Child = g, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            b.MouseLeftButtonUp += (s, e) => ShowTool(id);
            return b;
        }

        void RefreshTabs()
        {
            _tabHost.Children.Clear();
            FrameworkElement on = null;
            _tabHost.Children.Add(MakeTab("home", "首页", false));
            foreach (var id in _open)
            {
                var t = Tools.Get(id);
                if (t == null) continue;
                var tab = MakeTab(id, t.Name, true);
                _tabHost.Children.Add(tab);
                if (id == _cur) on = tab;
            }
            if (on != null)
                Dispatcher.BeginInvoke(new Action(() => on.BringIntoView()), DispatcherPriority.Loaded);
        }

        public void ShowTool(string id)
        {
            if (id == "home")
            {
                if (!_pages.ContainsKey("home")) _pages["home"] = new HomePage();
            }
            else
            {
                if (!_pages.ContainsKey(id))
                {
                    var t = Tools.Get(id);
                    if (t == null) return;
                    _pages[id] = t.Make();
                }
                if (!_open.Contains(id)) _open.Add(id);
            }
            _cur = id;
            _content.Content = _pages[id];
            RefreshTabs();
            foreach (var kv in _navs) kv.Value.SetActive(kv.Key == id);
        }

        public FrameworkElement CurrentPage
        {
            get { FrameworkElement p; return _pages.TryGetValue(_cur, out p) ? p : null; }
        }

        public void CloseTab(string id)
        {
            if (id == "home") return;
            FrameworkElement p;
            if (_pages.TryGetValue(id, out p))
            {
                var c = p as IClosable;
                if (c != null) c.OnClose();
                _pages.Remove(id);
            }
            _open.Remove(id);
            if (_cur == id) { _cur = ""; ShowTool("home"); }
            else RefreshTabs();
        }

        // ---------------- 遮罩弹窗 ----------------
        public void ShowOverlay(FrameworkElement card, Action onClose = null)
        {
            HideOverlay();
            var bg = new Border { Background = new SolidColorBrush(Color.FromArgb(0x8C, 0, 0, 0)) };
            bg.Child = card;
            card.HorizontalAlignment = HorizontalAlignment.Center;
            card.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRowSpan(bg, _root.RowDefinitions.Count);
            _overlay = bg;
            _overlayClose = onClose;
            _root.Children.Add(bg);
            bg.MouseLeftButtonDown += (s, e) => { if (e.OriginalSource == bg) HideOverlay(); };
        }

        public void HideOverlay()
        {
            if (_overlay == null) return;
            var onClose = _overlayClose;
            _overlayClose = null;
            _root.Children.Remove(_overlay);
            _overlay = null;
            if (onClose != null) { try { onClose(); } catch { } }
        }

        public bool HasOverlay { get { return _overlay != null; } }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (HasOverlay) { HideOverlay(); e.Handled = true; return; }
                // 快捷键录入框正等着按键，Esc 是它自己的「取消录入」，别把窗口收走
                if (Keyboard.FocusedElement is HotkeyBox) { base.OnPreviewKeyDown(e); return; }
                e.Handled = true;
                Minimize();
                return;
            }
            if (e.Key == Key.F11) { ToggleMax(); e.Handled = true; return; }
            base.OnPreviewKeyDown(e);
        }

        /// <summary>Esc / 标题栏「–」：收进任务栏，不藏到托盘。</summary>
        public void Minimize()
        {
            WindowState = WindowState.Minimized;
        }

        // ---------------- 侧栏条目 ----------------
        class NavItem : Border
        {
            readonly Border _icon;
            readonly System.Windows.Shapes.Path _glyph;
            readonly TextBlock _label;
            public bool Active { get; private set; }

            public NavItem(ToolDef t, Action<string> open)
            {
                CornerRadius = new CornerRadius(8);
                Height = 34;
                Margin = new Thickness(8, 1, 8, 1);
                Padding = new Thickness(8, 0, 8, 0);
                Cursor = Cursors.Hand;
                Background = Brushes.Transparent;

                _icon = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center };
                Ui.Res(_icon, Border.BackgroundProperty, Theme.KSurface2);
                _glyph = Icons.Make(t.Id, 15, 1.6, Theme.KMuted);
                _icon.Child = _glyph;

                _label = Ui.Txt(t.Name, 12.5, false, false, false);
                Child = Ui.Row(10, _icon, _label);

                MouseLeftButtonUp += (s, e) => open(t.Id);
                MouseEnter += (s, e) => { if (!Active) Ui.Res(this, Border.BackgroundProperty, Theme.KSurface2); };
                MouseLeave += (s, e) => { if (!Active) Background = Brushes.Transparent; };
            }

            public void SetActive(bool on)
            {
                Active = on;
                if (on) Ui.Res(this, Border.BackgroundProperty, Theme.KAccentSoft);
                else Background = Brushes.Transparent;
                Ui.Res(_icon, Border.BackgroundProperty, on ? Theme.KAccent : Theme.KSurface2);
                Ui.Res(_glyph, System.Windows.Shapes.Shape.StrokeProperty, on ? Theme.KAccentText : Theme.KMuted);
                Ui.Res(_label, TextBlock.ForegroundProperty, on ? Theme.KAccent : Theme.KText);
            }
        }
    }

    public interface IClosable
    {
        void OnClose();
    }

    public interface IConfigurable
    {
        void OpenConfig();
    }
}
