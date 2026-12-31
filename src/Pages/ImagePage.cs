using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Path = System.IO.Path;

namespace CommTool
{
    /// <summary>
    /// 图片工具：批量转格式（PNG / JPG / BMP / GIF / TIFF / ICO）、缩放、旋转翻转、文字水印、导出 Base64。
    /// 左侧排队看缩略图，右侧预览 + 设置，底部一键转换。
    /// </summary>
    public class ImagePage : Grid
    {
        class ImgItem
        {
            public string Path, Name, Fmt;
            public int W, H;
            public double Dpi;
            public long Bytes;
            public BitmapSource Preview, Thumb;
            /// <summary>"" 待转换 / "done" 完成 / "fail" 失败</summary>
            public string State = "";
            public string StateText;
            public long OutBytes;
            public string OutPath;
            public Border Row;
            public TextBlock StateT;
        }

        // 左：队列
        StackPanel _qList;
        TextBlock _qEmpty, _qCnt;
        Border _drop;
        TextBox _outDir;
        Button _btnAdd, _btnAddDir, _btnClear;

        // 右：预览
        Border _previewBox;
        Image _pimg;
        FrameworkElement _pEmpty;

        // 信息条
        TextBlock _fname, _dim, _srcBadgeT, _tgtBadgeT, _pctT;
        Border _pctBox;
        StackPanel _estBox;

        // 设置
        readonly Dictionary<string, Button> _fmtBtns = new Dictionary<string, Button>();
        Slider _qSlider;
        TextBlock _qv, _sizeUnit, _sizeHint;
        SelectBox _sizeMode, _rot, _wmPos;
        TextBox _sizeVal, _wmTxt, _wmSize;
        Button _flipH, _flipV;
        CheckBox _wmOn, _b64, _sameDir;
        TextBlock _actHint;
        Button _go, _btnOpen;
        /// <summary>最近一次转换成功的输出目录，供「打开目录」按钮用</summary>
        string _lastOutDir;

        // 状态栏
        Ellipse _dot;
        TextBlock _stMsg, _stDetail, _stRight;

        readonly List<ImgItem> _items = new List<ImgItem>();
        int _sel = -1;
        bool _busy, _ready, _syncing;
        string _fmt = "PNG";
        int _q = 85;
        int _rotDeg;
        bool _fh, _fv;

        public ImagePage()
        {
            Background = Brushes.Transparent;
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Children.Add(BuildTitle());

            var body = BuildBody();
            body.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(body, 1);
            Children.Add(body);

            var st = BuildStatus();
            st.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(st, 2);
            Children.Add(st);

            // 恢复上次设置
            _fmt = Cfg.S.Img.Fmt;
            if (!_fmtBtns.ContainsKey(_fmt)) _fmt = "PNG";
            _q = Cfg.S.Img.Quality;
            if (_q < 30) _q = 30;
            if (_q > 100) _q = 100;
            _qSlider.Value = _q;
            _qv.Text = _q.ToString();
            _wmTxt.Text = Cfg.S.Img.WmText ?? "内部资料";

            string dir = Cfg.S.Img.OutDir;
            if (string.IsNullOrEmpty(dir))
            {
                string baseDir = "";
                try { baseDir = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures); } catch { }
                if (string.IsNullOrEmpty(baseDir)) { try { baseDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } catch { } }
                dir = string.IsNullOrEmpty(baseDir) ? "converted" : Path.Combine(baseDir, "converted");
            }
            _outDir.Text = dir;

            _ready = true;
            SyncFmtButtons();
            SyncOpts();
            SyncWatermark();
            SyncFlip();
            SyncSize();
            RenderQueue();
            UpdateInfo();
            SetStat("", "就绪", "添加图片后选好格式，点「开始转换」；Ctrl+Enter 也可以开始");

            PreviewKeyDown += OnKey;
            AllowDrop = true;
            DragOver += OnDragOver;
            DragLeave += delegate { SetDropHot(false); };
            Drop += OnDrop;
            Theme.Changed += OnTheme;
        }

        // ================= 标题 =================
        FrameworkElement BuildTitle()
        {
            var chip = Ui.Chip("格式转换 · 批量 · 离线");
            _btnClear = Ui.Btn("清空", false, true, (s, e) => ClearAll());
            var right = Ui.Row(6, _btnClear);
            right.VerticalAlignment = VerticalAlignment.Center;
            return Ui.Bar(Ui.Row(9, Ui.Txt("图片工具", 15, false, true, false), chip), right);
        }

        // ================= 主体 =================
        FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var left = BuildQueue();
            g.Children.Add(left);

            var right = BuildWork();
            right.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        FrameworkElement BuildQueue()
        {
            _qCnt = Ui.Muted("空", 10.5);
            _btnAdd = Ui.Btn("添加图片", false, true, (s, e) => AddImages());
            _btnAddDir = Ui.Btn("文件夹", false, true, (s, e) => AddFolder());
            var head = Ui.Bar(Ui.Row(7, Ui.Txt("图片队列", 12.5, false, true, false), _qCnt), Ui.Row(5, _btnAdd, _btnAddDir));
            head.Margin = new Thickness(12, 10, 12, 8);

            var dropSp = Ui.Row(7, Icons.Make("img", 15, 1.5, Theme.KMuted), Ui.Txt("把图片或文件夹拖到这里", 11, true, false, false));
            dropSp.HorizontalAlignment = HorizontalAlignment.Center;
            _drop = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = dropSp,
                Cursor = Cursors.Hand,
                Margin = new Thickness(12, 0, 12, 6)
            };
            Ui.Res(_drop, Border.BorderBrushProperty, Theme.KLine);
            Ui.Res(_drop, Border.BackgroundProperty, Theme.KSurface2);
            _drop.MouseLeftButtonUp += (s, e) => AddImages();

            _qList = new StackPanel();
            _qEmpty = Ui.Muted("队列为空\n添加图片后在这里排队", 11);
            _qEmpty.TextAlignment = TextAlignment.Center;
            _qEmpty.TextWrapping = TextWrapping.Wrap;
            _qEmpty.LineHeight = 19;
            _qEmpty.Margin = new Thickness(12, 26, 12, 0);
            var listHost = new StackPanel();
            listHost.Children.Add(_qEmpty);
            listHost.Children.Add(_qList);
            var scroll = new ScrollViewer
            {
                Content = listHost,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(0, 0, 0, 6),
                Focusable = false
            };

            _outDir = Ui.Input("", 0, true);
            _outDir.Height = 28;
            _outDir.FontSize = 11;
            _outDir.TextChanged += (s, e) => { if (_ready) UpdateInfo(); };
            var bDir = Ui.Btn("选择", false, true, (s, e) => PickOutDir());

            var footG = new Grid();
            footG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footG.ColumnDefinitions.Add(new ColumnDefinition());
            footG.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var fl = Ui.Muted("输出目录", 11);
            fl.Margin = new Thickness(0, 0, 6, 0);
            footG.Children.Add(fl);
            _outDir.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(_outDir, 1);
            footG.Children.Add(_outDir);
            Grid.SetColumn(bDir, 2);
            footG.Children.Add(bDir);
            var foot = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 8, 12, 8), Child = footG };
            Ui.Res(foot, Border.BorderBrushProperty, Theme.KLine);

            var dp = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(head, Dock.Top); dp.Children.Add(head);
            DockPanel.SetDock(_drop, Dock.Top); dp.Children.Add(_drop);
            DockPanel.SetDock(foot, Dock.Bottom); dp.Children.Add(foot);
            dp.Children.Add(scroll);

            var pane = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = dp };
            Ui.Res(pane, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(pane, Border.BorderBrushProperty, Theme.KLine);
            return pane;
        }

        FrameworkElement BuildWork()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 预览区
            _pimg = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14),
                Visibility = Visibility.Collapsed
            };
            RenderOptions.SetBitmapScalingMode(_pimg, BitmapScalingMode.HighQuality);
            _pEmpty = BuildPreviewEmpty();
            var layer = new Grid();
            layer.Children.Add(_pimg);
            layer.Children.Add(_pEmpty);
            _previewBox = new Border { Child = layer, ClipToBounds = true, CornerRadius = new CornerRadius(9, 9, 0, 0) };
            _previewBox.Background = MakeChecker();
            g.Children.Add(_previewBox);

            // 信息条：原格式/大小 → 目标格式/预计大小 ±%
            _fname = Ui.Txt("—", 11.5, false, true, false);
            _fname.MaxWidth = 220;
            _dim = Ui.Muted("", 10.5);
            _srcBadgeT = Ui.Txt("", 10.5, false, false, true);
            _tgtBadgeT = Ui.Txt("", 10.5, false, true, true);
            var srcBadge = MakeBadge(_srcBadgeT, false);
            var tgtBadge = MakeBadge(_tgtBadgeT, true);
            _pctT = Ui.Txt("", 10.5, false, true, false);
            _pctBox = new Border { CornerRadius = new CornerRadius(20), Padding = new Thickness(7, 1, 7, 1), Child = _pctT, VerticalAlignment = VerticalAlignment.Center };
            _estBox = Ui.Row(6, srcBadge, Ui.Muted("→", 11), tgtBadge, _pctBox);
            _estBox.Visibility = Visibility.Collapsed;

            var infoG = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_estBox, Dock.Right);
            infoG.Children.Add(_estBox);
            infoG.Children.Add(Ui.Row(8, _fname, _dim));
            var info = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Height = 34, Padding = new Thickness(12, 0, 12, 0), Child = infoG };
            Ui.Res(info, Border.BorderBrushProperty, Theme.KLine);
            Grid.SetRow(info, 1);
            g.Children.Add(info);

            // 设置区
            var opts = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 6, 12, 6) };
            Ui.Res(opts, Border.BorderBrushProperty, Theme.KLine);
            var optCol = new StackPanel();

            // 行 1：目标格式 + 质量
            var r1 = new WrapPanel();
            r1.Children.Add(Lbl("目标格式"));
            foreach (string f in new string[] { "PNG", "JPG", "BMP", "GIF", "TIFF", "ICO" })
            {
                string ff = f;
                var b = Ui.Btn(f, false, true, (s, e) => SetFmt(ff));
                b.Margin = new Thickness(0, 2, 4, 2);
                b.MinWidth = 42;
                _fmtBtns[f] = b;
                r1.Children.Add(b);
            }
            var ql = Lbl("质量");
            ql.Margin = new Thickness(8, 0, 5, 0);
            r1.Children.Add(ql);
            _qSlider = new Slider
            {
                Minimum = 30, Maximum = 100, Value = 85, Width = 108,
                IsSnapToTickEnabled = true, TickFrequency = 1,
                Style = Styles.Slider(),
                Margin = new Thickness(0, 2, 6, 2),
                VerticalAlignment = VerticalAlignment.Center
            };
            _qSlider.ValueChanged += (s, e) =>
            {
                _q = (int)Math.Round(e.NewValue);
                if (_qv != null) _qv.Text = _q.ToString();
                if (_ready) { ResetDone(); UpdateInfo(); }
            };
            r1.Children.Add(_qSlider);
            _qv = Ui.Txt("85", 11.5, false, true, true);
            _qv.Width = 24;
            _qv.Margin = new Thickness(0, 2, 0, 2);
            r1.Children.Add(_qv);
            optCol.Children.Add(r1);

            // 行 2：尺寸 + 旋转 / 翻转
            var r2 = new WrapPanel();
            r2.Children.Add(Lbl("尺寸"));
            _sizeMode = new SelectBox(new string[] { "保持原尺寸", "按宽度", "按百分比", "长边不超过" }, "保持原尺寸");
            _sizeMode.Width = 108;
            _sizeMode.Margin = new Thickness(0, 2, 6, 2);
            _sizeMode.Changed += delegate(string s) { if (!_ready) return; SyncSize(); ResetDone(); UpdateInfo(); };
            r2.Children.Add(_sizeMode);

            _sizeVal = Ui.Input("900", 54, true);
            _sizeVal.Height = 28;
            _sizeVal.FontSize = 11;
            _sizeVal.HorizontalContentAlignment = HorizontalAlignment.Right;
            _sizeVal.Padding = new Thickness(4, 0, 6, 0);
            _sizeVal.Margin = new Thickness(0, 2, 5, 2);
            _sizeVal.TextChanged += (s, e) => { if (!_ready || _syncing) return; ResetDone(); UpdateInfo(); };
            r2.Children.Add(_sizeVal);

            _sizeUnit = Ui.Muted("px", 10.5);
            _sizeUnit.Margin = new Thickness(0, 0, 10, 0);
            r2.Children.Add(_sizeUnit);
            _sizeHint = Ui.Muted("", 10.5);
            _sizeHint.Margin = new Thickness(0, 0, 12, 0);
            r2.Children.Add(_sizeHint);

            var rl = Lbl("旋转");
            rl.Margin = new Thickness(4, 0, 6, 0);
            r2.Children.Add(rl);
            _rot = new SelectBox(new string[] { "0°", "90°", "180°", "270°" }, "0°");
            _rot.Width = 66;
            _rot.Margin = new Thickness(0, 2, 6, 2);
            _rot.Changed += delegate(string s)
            {
                _rotDeg = ParseDeg(s);
                if (_ready) { UpdatePreviewTransform(); ResetDone(); UpdateInfo(); }
            };
            r2.Children.Add(_rot);

            _flipH = Ui.Btn("⇆", false, true, (s, e) => { _fh = !_fh; SyncFlip(); });
            _flipV = Ui.Btn("⇅", false, true, (s, e) => { _fv = !_fv; SyncFlip(); });
            _flipH.ToolTip = "水平翻转";
            _flipV.ToolTip = "垂直翻转";
            _flipH.Width = 28; _flipV.Width = 28;
            _flipH.Padding = new Thickness(0); _flipV.Padding = new Thickness(0);
            _flipH.FontSize = 13; _flipV.FontSize = 13;
            _flipH.Margin = new Thickness(0, 2, 4, 2); _flipV.Margin = new Thickness(0, 2, 0, 2);
            r2.Children.Add(_flipH);
            r2.Children.Add(_flipV);
            optCol.Children.Add(r2);

            // 行 3：文字水印 + Base64
            var r3 = new WrapPanel();
            _wmOn = Ui.Chk("文字水印", false, delegate(bool on) { if (_ready) SyncWatermark(); });
            _wmOn.FontSize = 11.5;
            _wmOn.Margin = new Thickness(0, 2, 8, 2);
            r3.Children.Add(_wmOn);

            _wmTxt = Ui.Input("内部资料", 110, false);
            _wmTxt.Height = 28;
            _wmTxt.FontSize = 11;
            _wmTxt.Margin = new Thickness(0, 2, 6, 2);
            r3.Children.Add(_wmTxt);

            _wmPos = new SelectBox(new string[] { "右下角", "居中", "左上角" }, "右下角");
            _wmPos.Width = 82;
            _wmPos.Margin = new Thickness(0, 2, 8, 2);
            r3.Children.Add(_wmPos);

            var wl = Lbl("字号");
            wl.Margin = new Thickness(0, 0, 5, 0);
            r3.Children.Add(wl);
            _wmSize = Ui.Input("18", 38, true);
            _wmSize.Height = 28;
            _wmSize.FontSize = 11;
            _wmSize.HorizontalContentAlignment = HorizontalAlignment.Right;
            _wmSize.Padding = new Thickness(4, 0, 5, 0);
            _wmSize.Margin = new Thickness(0, 2, 14, 2);
            r3.Children.Add(_wmSize);

            _b64 = Ui.Chk("同时导出 Base64", false, null);
            _b64.FontSize = 11.5;
            _b64.Margin = new Thickness(0, 2, 0, 2);
            r3.Children.Add(_b64);
            optCol.Children.Add(r3);

            opts.Child = optCol;
            Grid.SetRow(opts, 2);
            g.Children.Add(opts);

            // 操作条
            _sameDir = Ui.Chk("输出到原图目录", false, delegate(bool on)
            {
                SetEnabled(_outDir, !on);
                if (_ready) UpdateInfo();
            });
            _sameDir.FontSize = 11.5;
            _actHint = Ui.Muted("", 10.5);
            _actHint.MaxWidth = 360;
            _actHint.Margin = new Thickness(0, 0, 10, 0);
            _go = Ui.Btn("开始转换", true, false, (s, e) => StartConvert());
            _go.MinWidth = 88;
            _btnOpen = Ui.Btn("打开目录", false, false, (s, e) => OpenOutDir());
            _btnOpen.Margin = new Thickness(0, 0, 6, 0);
            _btnOpen.Visibility = Visibility.Collapsed;

            var actG = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(_go, Dock.Right); actG.Children.Add(_go);
            DockPanel.SetDock(_btnOpen, Dock.Right); actG.Children.Add(_btnOpen);
            DockPanel.SetDock(_actHint, Dock.Right); actG.Children.Add(_actHint);
            actG.Children.Add(_sameDir);
            var actions = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Height = 46,
                Padding = new Thickness(12, 0, 12, 0),
                Child = actG,
                CornerRadius = new CornerRadius(0, 0, 9, 9)
            };
            Ui.Res(actions, Border.BorderBrushProperty, Theme.KLine);
            Ui.Res(actions, Border.BackgroundProperty, Theme.KSurface2);
            Grid.SetRow(actions, 3);
            g.Children.Add(actions);

            var pane = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = g };
            Ui.Res(pane, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(pane, Border.BorderBrushProperty, Theme.KLine);
            return pane;
        }

        FrameworkElement BuildPreviewEmpty()
        {
            var icon = new Border
            {
                Width = 56, Height = 56, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = Icons.Make("img", 24, 1.4, Theme.KMuted)
            };
            Ui.Res(icon, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(icon, Border.BorderBrushProperty, Theme.KLine);

            var t1 = Ui.Txt("还没有图片", 13, false, true, false);
            t1.HorizontalAlignment = HorizontalAlignment.Center;
            var t2 = Ui.Txt("把图片或文件夹拖进来，或点左侧「添加图片」", 11.5, true, false, false);
            t2.HorizontalAlignment = HorizontalAlignment.Center;
            t2.TextAlignment = TextAlignment.Center;

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(icon);
            t1.Margin = new Thickness(0, 12, 0, 4);
            sp.Children.Add(t1);
            sp.Children.Add(t2);
            return sp;
        }

        FrameworkElement BuildStatus()
        {
            _dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);

            _stMsg = Ui.Txt("就绪", 11.5, false, true, false);
            _stDetail = Ui.Muted("", 11.5);
            _stDetail.Margin = new Thickness(8, 0, 0, 0);
            _stDetail.TextTrimming = TextTrimming.CharacterEllipsis;
            _stRight = Ui.Muted("", 10.5);

            var dp = new DockPanel { LastChildFill = true };
            var left = Ui.Row(0, _dot, _stMsg);
            DockPanel.SetDock(left, Dock.Left);
            dp.Children.Add(left);
            DockPanel.SetDock(_stRight, Dock.Right);
            dp.Children.Add(_stRight);
            dp.Children.Add(_stDetail);

            var b = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 0, 11, 0),
                Height = 32,
                Child = dp
            };
            Ui.Res(b, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(b, Border.BorderBrushProperty, Theme.KLine);
            return b;
        }

        // ================= 小控件 =================
        static TextBlock Lbl(string s)
        {
            var t = Ui.Muted(s, 11);
            t.Margin = new Thickness(0, 0, 6, 0);
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        static Border MakeBadge(TextBlock t, bool accent)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 1, 6, 1),
                Child = t,
                VerticalAlignment = VerticalAlignment.Center
            };
            Ui.Res(b, Border.BackgroundProperty, accent ? Theme.KAccentSoft : Theme.KSurface2);
            Ui.Res(b, Border.BorderBrushProperty, accent ? Theme.KAccentLine : Theme.KLine);
            if (accent) Ui.Res(t, TextBlock.ForegroundProperty, Theme.KAccent);
            return b;
        }

        static void SetEnabled(UIElement el, bool on)
        {
            if (el == null) return;
            el.IsEnabled = on;
            el.Opacity = on ? 1 : 0.45;
        }

        DrawingBrush MakeChecker()
        {
            Color baseC = Colors.White, altC = Color.FromRgb(0xE7, 0xED, 0xF4);
            var sb = Theme.B(Theme.KSurface2) as SolidColorBrush;
            if (sb != null) baseC = sb.Color;
            if (Theme.IsDark) altC = Color.FromRgb(0x1A, 0x2C, 0x3B);
            var b1 = new SolidColorBrush(baseC); b1.Freeze();
            var b2 = new SolidColorBrush(altC); b2.Freeze();
            var dg = new DrawingGroup();
            dg.Children.Add(new GeometryDrawing(b1, null, new RectangleGeometry(new Rect(0, 0, 18, 18))));
            dg.Children.Add(new GeometryDrawing(b2, null, new RectangleGeometry(new Rect(0, 0, 9, 9))));
            dg.Children.Add(new GeometryDrawing(b2, null, new RectangleGeometry(new Rect(9, 9, 9, 9))));
            dg.Freeze();
            var db = new DrawingBrush(dg)
            {
                TileMode = TileMode.Tile,
                Viewport = new Rect(0, 0, 18, 18),
                ViewportUnits = BrushMappingMode.Absolute,
                Stretch = Stretch.None
            };
            db.Freeze();
            return db;
        }

        static string FmtBytes(long n)
        {
            if (n >= 1048576) return (n / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
            if (n >= 1024) return Math.Round(n / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
            return n + " B";
        }

        static int ParseDeg(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            string d = s.Replace("°", "").Trim();
            int v;
            return int.TryParse(d, out v) ? v : 0;
        }

        static BitmapSource LoadBitmap(string path, int decodeWidth)
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            if (decodeWidth > 0) bi.DecodePixelWidth = decodeWidth;
            bi.UriSource = new Uri(path, UriKind.Absolute);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }

        ImgItem Sel { get { return _sel >= 0 && _sel < _items.Count ? _items[_sel] : null; } }

        // ================= 状态同步 =================
        void SyncFmtButtons()
        {
            foreach (var kv in _fmtBtns) kv.Value.Style = Ui.BtnStyle(kv.Key == _fmt, true);
        }

        void SetFmt(string f)
        {
            if (_busy || _fmt == f) return;
            _fmt = f;
            SyncFmtButtons();
            SyncOpts();
            SyncSize();
            ResetDone();
            UpdateInfo();
            SaveCfg();
        }

        void SyncOpts()
        {
            bool qOn = _fmt == "JPG";
            SetEnabled(_qSlider, qOn);
            _qv.Opacity = qOn ? 1 : 0.45;
        }

        void SyncFlip()
        {
            _flipH.Style = Ui.BtnStyle(_fh, true);
            _flipV.Style = Ui.BtnStyle(_fv, true);
            if (_ready) { UpdatePreviewTransform(); ResetDone(); UpdateInfo(); }
        }

        void SyncWatermark()
        {
            bool on = _wmOn.IsChecked == true;
            SetEnabled(_wmTxt, on);
            SetEnabled(_wmPos, on);
            SetEnabled(_wmSize, on);
        }

        void SyncSize()
        {
            var it = Sel;
            bool ico = _fmt == "ICO";
            _syncing = true;
            SetEnabled(_sizeMode, !ico);
            if (ico)
            {
                SetEnabled(_sizeVal, false);
                _sizeUnit.Text = "px";
                _syncing = false;
                return;
            }
            string m = _sizeMode.SelectedItem;
            if (m == "按宽度")
            {
                _sizeVal.Text = it == null ? "0" : it.W.ToString();
                SetEnabled(_sizeVal, true);
                _sizeUnit.Text = "px";
            }
            else if (m == "按百分比")
            {
                _sizeVal.Text = "100";
                SetEnabled(_sizeVal, true);
                _sizeUnit.Text = "%";
            }
            else if (m == "长边不超过")
            {
                _sizeVal.Text = it == null ? "0" : Math.Max(it.W, it.H).ToString();
                SetEnabled(_sizeVal, true);
                _sizeUnit.Text = "px";
            }
            else
            {
                _sizeVal.Text = it == null ? "0" : it.W.ToString();
                SetEnabled(_sizeVal, false);
                _sizeUnit.Text = "px";
            }
            _syncing = false;
        }

        void UpdatePreviewTransform()
        {
            var tg = new TransformGroup();
            if (_rotDeg != 0) tg.Children.Add(new RotateTransform(_rotDeg));
            if (_fh || _fv) tg.Children.Add(new ScaleTransform(_fh ? -1 : 1, _fv ? -1 : 1));
            _pimg.LayoutTransform = tg;
        }

        void ResetDone()
        {
            if (_busy) return;
            foreach (var it in _items)
            {
                it.State = "";
                it.OutBytes = 0;
                it.OutPath = null;
                UpdateRowState(it);
            }
        }

        // ================= 估算 =================
        double ScaleOf(int w, int h)
        {
            if (_fmt == "ICO") return 1;
            string m = _sizeMode.SelectedItem;
            if (m == "保持原尺寸") return 1;
            double v;
            if (!double.TryParse((_sizeVal.Text ?? "").Trim(), out v) || v <= 0) return 1;
            double s = 1;
            if (m == "按宽度") s = v / w;
            else if (m == "按百分比") s = v / 100.0;
            else if (m == "长边不超过") s = v / Math.Max(w, h);
            if (s < 0.05) s = 0.05;
            if (s > 4) s = 4;
            return s;
        }

        long EstBytes(ImgItem it, out int ow, out int oh)
        {
            if (_fmt == "ICO") { ow = 256; oh = 256; return 24576; }
            double sc = ScaleOf(it.W, it.H);
            ow = Math.Max(1, (int)Math.Round(it.W * sc));
            oh = Math.Max(1, (int)Math.Round(it.H * sc));
            if (_rotDeg == 90 || _rotDeg == 270) { int t = ow; ow = oh; oh = t; }
            if (_fmt == it.Fmt && sc == 1 && _rotDeg == 0) return it.Bytes;
            double px = (double)it.W * it.H * sc * sc;
            switch (_fmt)
            {
                case "JPG": return (long)(px * 0.18 * (_q / 85.0));
                case "BMP": return (long)(px * 3);
                case "GIF": return (long)(px * 0.5);
                case "TIFF": return (long)(px * 1.2);
                default: return (long)(px * 0.42);
            }
        }

        void UpdateInfo()
        {
            var it = Sel;
            if (it == null)
            {
                _pimg.Visibility = Visibility.Collapsed;
                _pEmpty.Visibility = Visibility.Visible;
                _fname.Text = "—";
                _dim.Text = "";
                _estBox.Visibility = Visibility.Collapsed;
                _sizeHint.Text = "";
                _actHint.Text = "队列为空";
                _stRight.Text = "";
                _go.IsEnabled = false;
                return;
            }
            _pimg.Visibility = Visibility.Visible;
            _pEmpty.Visibility = Visibility.Collapsed;
            _fname.Text = it.Name;
            _dim.Text = it.W + "×" + it.H + " · " + it.Fmt + " · " + Math.Round(it.Dpi) + " DPI";

            int ow, oh;
            long est = EstBytes(it, out ow, out oh);
            _estBox.Visibility = Visibility.Visible;
            _srcBadgeT.Text = it.Fmt + " " + FmtBytes(it.Bytes);
            _tgtBadgeT.Text = _fmt + " " + FmtBytes(est);
            double delta = (double)(est - it.Bytes) / Math.Max(1L, it.Bytes);
            if (Math.Abs(delta) < 0.01)
            {
                _pctT.Text = "大小相近";
                Ui.Res(_pctBox, Border.BackgroundProperty, Theme.KSurface2);
                Ui.Res(_pctT, TextBlock.ForegroundProperty, Theme.KMuted);
            }
            else if (delta < 0)
            {
                _pctT.Text = Math.Round(delta * 100) + "%";
                Ui.Res(_pctBox, Border.BackgroundProperty, Theme.KOkSoft);
                Ui.Res(_pctT, TextBlock.ForegroundProperty, Theme.KOk);
            }
            else
            {
                _pctT.Text = "+" + Math.Round(delta * 100) + "%";
                Ui.Res(_pctBox, Border.BackgroundProperty, Theme.KWarnSoft);
                Ui.Res(_pctT, TextBlock.ForegroundProperty, Theme.KWarn);
            }

            _sizeHint.Text = _fmt == "ICO" ? "ICO 固定输出 256×256" : ("输出 " + ow + "×" + oh);
            string dir = _sameDir.IsChecked == true ? "原图所在目录" : (_outDir.Text ?? "").Trim();
            _actHint.Text = _items.Count + " 个文件 → " + (dir.Length == 0 ? "（未填输出目录）" : dir);
            _stRight.Text = "输出：" + _fmt + (_fmt == "JPG" ? " · 质量 " + _q : "");
            _go.IsEnabled = !_busy && _items.Count > 0;
        }

        // ================= 队列 =================
        void RenderQueue()
        {
            _qList.Children.Clear();
            _qEmpty.Visibility = _items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            long total = 0;
            foreach (var it in _items)
            {
                total += it.Bytes;
                _qList.Children.Add(MakeRow(it));
            }
            _qCnt.Text = _items.Count == 0 ? "空" : (_items.Count + " 个 · " + FmtBytes(total));
        }

        Border MakeRow(ImgItem it)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var thBox = new Border
            {
                Width = 40, Height = 30, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                Background = Brushes.White,
                Child = new Image { Source = it.Thumb, Stretch = Stretch.UniformToFill }
            };
            Ui.Res(thBox, Border.BorderBrushProperty, Theme.KLine);
            g.Children.Add(thBox);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
            sp.Children.Add(Ui.Txt(it.Name, 11.5, false, true, false));
            sp.Children.Add(Ui.Muted(it.W + "×" + it.H + " · " + it.Fmt + " · " + FmtBytes(it.Bytes), 10));
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            it.StateT = Ui.Txt("待转换", 10.5, true, false, false);
            Grid.SetColumn(it.StateT, 2);
            g.Children.Add(it.StateT);

            var row = new Border
            {
                Child = g,
                Padding = new Thickness(10, 6, 10, 6),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(3, 0, 0, 0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent
            };
            row.MouseLeftButtonUp += (s, e) => SelectItem(it);
            row.MouseEnter += delegate { if (Sel != it) Ui.Res(row, Border.BackgroundProperty, Theme.KHoverSoft); };
            row.MouseLeave += delegate { if (Sel != it) row.Background = Brushes.Transparent; };
            it.Row = row;
            ApplyRowStyle(it);
            UpdateRowState(it);
            return row;
        }

        void ApplyRowStyle(ImgItem it)
        {
            if (it.Row == null) return;
            if (Sel == it)
            {
                Ui.Res(it.Row, Border.BackgroundProperty, Theme.KAccentSoft);
                Ui.Res(it.Row, Border.BorderBrushProperty, Theme.KAccent);
            }
            else
            {
                it.Row.Background = Brushes.Transparent;
                it.Row.BorderBrush = Brushes.Transparent;
            }
        }

        void UpdateRowState(ImgItem it)
        {
            if (it.StateT == null) return;
            if (it.State == "busy")
            {
                it.StateT.Text = "转换中…";
                it.StateT.FontWeight = FontWeights.SemiBold;
                Ui.Res(it.StateT, TextBlock.ForegroundProperty, Theme.KAccent);
                it.StateT.ToolTip = null;
            }
            else if (it.State == "done")
            {
                it.StateT.Text = "✓ " + FmtBytes(it.OutBytes);
                it.StateT.FontWeight = FontWeights.SemiBold;
                Ui.Res(it.StateT, TextBlock.ForegroundProperty, Theme.KOk);
                it.StateT.ToolTip = it.OutPath;
            }
            else if (it.State == "fail")
            {
                it.StateT.Text = "失败";
                it.StateT.FontWeight = FontWeights.SemiBold;
                Ui.Res(it.StateT, TextBlock.ForegroundProperty, Theme.KWarn);
                it.StateT.ToolTip = it.StateText;
            }
            else
            {
                it.StateT.Text = "待转换";
                it.StateT.FontWeight = FontWeights.Normal;
                Ui.Res(it.StateT, TextBlock.ForegroundProperty, Theme.KMuted);
                it.StateT.ToolTip = null;
            }
        }

        void SelectItem(ImgItem it)
        {
            if (it == null) return;
            int old = _sel;
            int idx = _items.IndexOf(it);
            if (idx < 0) return;
            _sel = idx;
            if (it.Preview == null)
            {
                try { it.Preview = LoadBitmap(it.Path, 0); }
                catch { it.Preview = it.Thumb; }
            }
            _pimg.Source = it.Preview;
            _pimg.Visibility = Visibility.Visible;
            _pEmpty.Visibility = Visibility.Collapsed;
            foreach (var x in _items) ApplyRowStyle(x);
            UpdatePreviewTransform();
            if (old != idx) SyncSize();
            UpdateInfo();
        }

        void RemoveSelected()
        {
            if (_busy || Sel == null) return;
            int idx = _sel;
            _items.RemoveAt(idx);
            _sel = _items.Count == 0 ? -1 : Math.Min(idx, _items.Count - 1);
            RenderQueue();
            if (Sel != null)
            {
                var it = Sel;
                _sel = -1;
                SelectItem(it);
            }
            else
            {
                _pimg.Source = null;
                UpdateInfo();
            }
            SetStat("", "已移除 1 张图片", "队列剩 " + _items.Count + " 张");
        }

        void ClearAll()
        {
            if (_busy) return;
            _items.Clear();
            _sel = -1;
            _pimg.Source = null;
            RenderQueue();
            SyncSize();
            UpdateInfo();
            SetStat("", "就绪", "队列已清空");
        }

        // ================= 添加图片 =================
        void AddImages()
        {
            if (_busy) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择图片（可多选）",
                Multiselect = true,
                Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.ico|所有文件|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            AddPaths(dlg.FileNames);
        }

        void AddFolder()
        {
            if (_busy) return;
            var dlg = new System.Windows.Forms.FolderBrowserDialog();
            dlg.Description = "选择图片所在的文件夹（会包含子文件夹里的图片）";
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
            AddPaths(new string[] { dlg.SelectedPath });
        }

        void PickOutDir()
        {
            if (_busy) return;
            var dlg = new System.Windows.Forms.FolderBrowserDialog();
            dlg.Description = "选择输出目录";
            if (!string.IsNullOrEmpty(_outDir.Text) && Directory.Exists(_outDir.Text)) dlg.SelectedPath = _outDir.Text;
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) _outDir.Text = dlg.SelectedPath;
        }

        void AddPaths(IEnumerable<string> paths)
        {
            if (_busy) return;
            const int Cap = 500;
            var files = new List<string>();
            int skipped = 0;
            foreach (string p in paths)
            {
                if (string.IsNullOrEmpty(p)) continue;
                if (File.Exists(p))
                {
                    if (ImgKit.IsImage(p)) files.Add(p); else skipped++;
                }
                else if (Directory.Exists(p))
                {
                    try
                    {
                        foreach (string f in Directory.GetFiles(p, "*.*", SearchOption.AllDirectories))
                        {
                            if (!ImgKit.IsImage(f)) continue;
                            files.Add(f);
                            if (files.Count >= Cap) break;
                        }
                    }
                    catch { }
                }
                if (files.Count >= Cap) break;
            }

            int added = 0;
            foreach (string f in files)
            {
                if (_items.Count >= Cap) { skipped++; continue; }
                var m = ImgKit.Probe(f);
                if (!string.IsNullOrEmpty(m.Error)) { skipped++; continue; }
                BitmapSource th;
                try { th = LoadBitmap(f, 80); }
                catch { skipped++; continue; }
                _items.Add(new ImgItem
                {
                    Path = f, Name = Path.GetFileName(f), Fmt = m.Fmt,
                    W = m.W, H = m.H, Dpi = m.DpiX, Bytes = m.Bytes, Thumb = th
                });
                added++;
            }

            if (_items.Count > 0 && _sel < 0)
            {
                // 先保持 _sel=-1 再走 SelectItem，让它把尺寸输入框按新选中的图同步一遍
                var first = _items[0];
                RenderQueue();
                SelectItem(first);
            }
            else
            {
                RenderQueue();
                if (Sel != null) SelectItem(Sel); else UpdateInfo();
            }

            if (added == 0)
                SetStat("", "没有可添加的图片", skipped > 0 ? "跳过了 " + skipped + " 个不支持或无法读取的文件" : "支持 png / jpg / bmp / gif / tif / ico");
            else
                SetStat("ok", "已添加 " + added + " 张图片",
                    skipped > 0 ? "跳过 " + skipped + " 个不支持或无法读取的文件 · 共 " + _items.Count + " 张"
                                : "共 " + _items.Count + " 张，选好格式后点「开始转换」");
        }

        // ================= 拖放 / 键盘 =================
        void SetDropHot(bool on)
        {
            if (on)
            {
                Ui.Res(_drop, Border.BorderBrushProperty, Theme.KAccent);
                Ui.Res(_drop, Border.BackgroundProperty, Theme.KAccentSoft);
            }
            else
            {
                Ui.Res(_drop, Border.BorderBrushProperty, Theme.KLine);
                Ui.Res(_drop, Border.BackgroundProperty, Theme.KSurface2);
            }
        }

        void OnDragOver(object sender, DragEventArgs e)
        {
            bool ok = e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop);
            e.Effects = ok ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            if (ok) SetDropHot(true);
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            SetDropHot(false);
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0) AddPaths(files);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                StartConvert();
                return;
            }
            if (e.Key == Key.Delete && !(Keyboard.FocusedElement is TextBox))
            {
                e.Handled = true;
                RemoveSelected();
            }
        }

        void OnTheme()
        {
            if (_previewBox != null) _previewBox.Background = MakeChecker();
            foreach (var it in _items) ApplyRowStyle(it);
        }

        // ================= 转换 =================
        ImgOpts BuildOpts()
        {
            var o = new ImgOpts();
            o.Fmt = _fmt;
            o.Quality = _q;
            string m = _sizeMode.SelectedItem;
            o.SizeMode = m == "按宽度" ? "w" : m == "按百分比" ? "pct" : m == "长边不超过" ? "long" : "keep";
            double v;
            if (double.TryParse((_sizeVal.Text ?? "").Trim(), out v)) o.SizeVal = v;
            o.Rotate = _rotDeg;
            o.FlipH = _fh;
            o.FlipV = _fv;
            o.Watermark = _wmOn.IsChecked == true;
            o.WmText = _wmTxt.Text ?? "";
            o.WmPos = _wmPos.SelectedItem;
            float fs;
            if (float.TryParse((_wmSize.Text ?? "").Trim(), out fs) && fs > 0) o.WmSize = fs;
            o.Base64 = _b64.IsChecked == true;
            return o;
        }

        void SaveCfg()
        {
            Cfg.S.Img.OutDir = (_outDir.Text ?? "").Trim();
            Cfg.S.Img.Fmt = _fmt;
            Cfg.S.Img.Quality = _q;
            Cfg.S.Img.WmText = _wmTxt.Text ?? "";
            Cfg.Save();
        }

        void SetBusyUi(bool busy)
        {
            _btnAdd.IsEnabled = !busy;
            _btnAddDir.IsEnabled = !busy;
            _btnClear.IsEnabled = !busy;
            _drop.IsEnabled = !busy;
            _go.Content = busy ? "转换中…" : "开始转换";
            _go.IsEnabled = !busy && _items.Count > 0;
        }

        void StartConvert()
        {
            if (_busy) return;
            if (_items.Count == 0) { Toast("先添加图片"); return; }
            string outDir = _sameDir.IsChecked == true ? null : (_outDir.Text ?? "").Trim();
            if (outDir != null && outDir.Length == 0) { Toast("请先填写输出目录，或勾选「输出到原图目录」"); return; }

            _busy = true;
            SaveCfg();
            var opts = BuildOpts();
            var snap = new List<ImgItem>(_items);
            foreach (var it in snap)
            {
                it.State = "";
                it.OutBytes = 0;
                it.OutPath = null;
                UpdateRowState(it);
            }
            SetBusyUi(true);
            _btnOpen.Visibility = Visibility.Collapsed;
            SetStat("busy", "正在转换", "0 / " + snap.Count);

            var th = new Thread(delegate()
            {
                int ok = 0, fail = 0, done = 0;
                string firstErr = null;
                string lastDir = null;
                var sw = Stopwatch.StartNew();
                foreach (var it in snap)
                {
                    string dir = outDir;
                    if (dir == null) { try { dir = Path.GetDirectoryName(it.Path); } catch { } }
                    if (string.IsNullOrEmpty(dir)) dir = ".";
                    string name = Path.GetFileNameWithoutExtension(it.Path);
                    string ext = ImgKit.ExtOf(opts.Fmt);
                    string dst = Path.Combine(dir, name + "." + ext);
                    try
                    {
                        // 输出路径和原图是同一个文件时加 _out，避免把原图覆盖掉
                        if (string.Equals(Path.GetFullPath(dst), Path.GetFullPath(it.Path), StringComparison.OrdinalIgnoreCase))
                            dst = Path.Combine(dir, name + "_out." + ext);
                    }
                    catch { }

                    ImgOut r;
                    try { r = ImgKit.Convert(it.Path, dst, opts); }
                    catch (Exception ex) { r = new ImgOut(); r.Error = ex.Message; }
                    done++;
                    if (r.Ok) { ok++; lastDir = dir; }
                    else { fail++; if (firstErr == null) firstErr = it.Name + "：" + r.Error; }

                    ImgItem cur = it; ImgOut res = r; int dd = done; string outPath = dst;
                    try { Dispatcher.BeginInvoke(new Action(delegate { OnItemDone(cur, res, dd, snap.Count, outPath); })); }
                    catch { }
                }
                sw.Stop();
                int okF = ok, failF = fail, total = snap.Count;
                string errF = firstErr;
                double sec = sw.Elapsed.TotalSeconds;
                string dirTxt = outDir ?? "原图所在目录";
                string realDir = lastDir;
                try { Dispatcher.BeginInvoke(new Action(delegate { OnConvertAllDone(okF, failF, total, errF, sec, dirTxt, snap, realDir); })); }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void OpenOutDir()
        {
            if (string.IsNullOrEmpty(_lastOutDir)) { Toast("还没有转换结果"); return; }
            try
            {
                if (!Directory.Exists(_lastOutDir)) { Toast("目录不存在：" + _lastOutDir); return; }
                Process.Start("explorer.exe", "\"" + _lastOutDir + "\"");
            }
            catch (Exception ex) { Toast("打开目录失败：" + ex.Message); }
        }

        void OnItemDone(ImgItem it, ImgOut r, int done, int total, string outPath)
        {
            it.State = r.Ok ? "done" : "fail";
            it.OutBytes = r.Ok ? r.Bytes : 0;
            it.OutPath = r.Ok ? outPath : null;
            it.StateText = r.Error;
            UpdateRowState(it);
            SetStat("busy", "正在转换", done + " / " + total + " · " + it.Name);
        }

        void OnConvertAllDone(int ok, int fail, int total, string firstErr, double sec, string dirTxt, List<ImgItem> snap, string realDir)
        {
            _busy = false;
            SetBusyUi(false);
            long sum = 0;
            foreach (var it in snap) if (it.State == "done") sum += it.OutBytes;
            string used = sec < 60
                ? sec.ToString("0.0", CultureInfo.InvariantCulture) + " 秒"
                : (sec / 60).ToString("0.0", CultureInfo.InvariantCulture) + " 分钟";
            if (fail == 0)
                SetStat("ok", "转换完成 " + ok + "/" + total, "输出到 " + dirTxt + " · 共 " + FmtBytes(sum) + " · 用时 " + used);
            else
                SetStat("bad", "转换完成 " + ok + "/" + total + "（" + fail + " 个失败）", "输出到 " + dirTxt + " · " + firstErr);
            // 只要有成功的就露出「打开目录」，点一下直接进输出目录
            if (ok > 0 && !string.IsNullOrEmpty(realDir))
            {
                _lastOutDir = realDir;
                _btnOpen.ToolTip = "打开 " + realDir;
                _btnOpen.Visibility = Visibility.Visible;
            }
            else
            {
                _btnOpen.Visibility = Visibility.Collapsed;
            }
            UpdateInfo();
        }

        // ================= 小工具 =================
        void SetStat(string kind, string msg, string detail)
        {
            if (kind == "ok") Ui.Res(_dot, Shape.FillProperty, Theme.KOk);
            else if (kind == "bad") Ui.Res(_dot, Shape.FillProperty, Theme.KWarn);
            else if (kind == "busy") Ui.Res(_dot, Shape.FillProperty, Theme.KAccent);
            else Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);

            _stMsg.Text = msg;
            if (kind == "bad") Ui.Res(_stMsg, TextBlock.ForegroundProperty, Theme.KWarn);
            else Ui.Res(_stMsg, TextBlock.ForegroundProperty, Theme.KText);

            if (detail != null) _stDetail.Text = detail;
        }

        void Toast(string text)
        {
            _stDetail.Text = text;
        }
    }
}
