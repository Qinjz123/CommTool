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
    /// PDF 工具：合并 / 拆分提取页 / 转图片 / 图片转 PDF / 页面旋转。
    /// 读写全部由内置的纯 C# PDF 内核完成，不依赖任何 dll；
    /// 只有「转图片」和缩略图借用 Windows 10 自带的渲染器（Windows.Data.Pdf），Win7 上自动禁用并提示。
    /// </summary>
    public class PdfPage : Grid
    {
        enum Pmode { Merge, Split, ToImg, Img2Pdf, Rotate }

        class PdfItem
        {
            public string Path, Name;
            public long Bytes;
            public List<PdfPageMeta> Pages = new List<PdfPageMeta>();
            public bool Encrypted;
            public string Error;
            public BitmapSource[] Thumbs;
            public bool ThumbsBusy, ThumbsDone;
            public bool HasErr { get { return !string.IsNullOrEmpty(Error); } }
        }

        class ImgItem
        {
            public string Path, Name;
            public int W, H;
            public long Bytes;
            public BitmapSource Thumb, Preview;
        }

        // 左：队列
        StackPanel _qList;
        TextBlock _qTitle, _qCnt, _qEmpty;
        Border _drop;
        TextBox _outDir;
        Button _btnAddPdf, _btnAddImg, _btnClear;

        // 模式
        readonly Dictionary<Pmode, Button> _modeBtns = new Dictionary<Pmode, Button>();
        Pmode _mode = Pmode.Merge;

        // 右：预览
        Border _previewBox;
        ScrollViewer _pvScroll;
        WrapPanel _pvWrap;
        Image _pvImg;
        Border _pvEmptyBox;
        TextBlock _emptyTitle, _emptySub, _emptySub2;
        Border _pvNotice;
        TextBlock _noticeBody;

        // 信息条
        TextBlock _fname, _dim;
        StackPanel _est;

        // 设置区
        readonly Dictionary<Pmode, StackPanel> _optPanels = new Dictionary<Pmode, StackPanel>();
        TextBox _mName;
        TextBox _pages, _sName;
        SelectBox _splitMode;
        Button _fmtPng, _fmtJpg;
        readonly Dictionary<string, Button> _dpiBtns = new Dictionary<string, Button>();
        Slider _qSlider;
        TextBlock _qv, _toHint, _toSys;
        SelectBox _paper, _orient;
        TextBox _margin, _iName;
        Button _rotL, _rotR, _rot180, _rotReset;

        // 操作条
        TextBlock _actHint;
        Button _btnOpen, _go;

        // 状态栏
        Ellipse _dot;
        TextBlock _stMsg, _stDetail, _stRight;

        // 数据 / 状态
        readonly List<PdfItem> _pdfs = new List<PdfItem>();
        readonly List<ImgItem> _imgs = new List<ImgItem>();
        int _selPdf = -1, _selImg = -1;
        bool _busy, _ready, _syncing;
        bool _canRender = PdfApi.Supported;
        string _imgFmt = "PNG";
        int _dpi = 150, _qual = 85;
        string _lastOutDir;

        public PdfPage()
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
            _mode = ParseMode(Cfg.S.Pdf.Mode);
            if (Cfg.S.Pdf.ImgFmt == "JPG") _imgFmt = "JPG";
            if (Cfg.S.Pdf.Dpi == 72 || Cfg.S.Pdf.Dpi == 150 || Cfg.S.Pdf.Dpi == 200 || Cfg.S.Pdf.Dpi == 300) _dpi = Cfg.S.Pdf.Dpi;
            _qual = Cfg.S.Pdf.Quality;
            if (_qual < 60) _qual = 60;
            if (_qual > 100) _qual = 100;
            _qSlider.Value = _qual;
            _qv.Text = _qual.ToString();

            string dir = Cfg.S.Pdf.OutDir;
            if (string.IsNullOrEmpty(dir))
            {
                string baseDir = "";
                try { baseDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); } catch { }
                if (string.IsNullOrEmpty(baseDir)) { try { baseDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory); } catch { } }
                dir = string.IsNullOrEmpty(baseDir) ? "pdf_out" : Path.Combine(baseDir, "pdf_out");
            }
            _outDir.Text = dir;

            _ready = true;
            SyncModeUi();
            SyncToImgUi();
            RenderAll();
            SetRight();
            SetStat("", "就绪", _canRender
                ? "添加 PDF 后选择功能；Ctrl+Enter 也可以开始 · 系统 " + OsInfo.Name + " 渲染可用"
                : "添加 PDF 后选择功能；当前系统 " + OsInfo.Name + " 不支持转图片，其余功能正常");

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
            var chip = Ui.Chip("合并 · 拆分 · 转图片 · 离线");
            _btnClear = Ui.Btn("清空", false, true, (s, e) => ClearAll());
            var right = Ui.Row(6, _btnClear);
            right.VerticalAlignment = VerticalAlignment.Center;
            return Ui.Bar(Ui.Row(9, Ui.Txt("PDF 工具", 15, false, true, false), chip), right);
        }

        // ================= 主体 =================
        FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            var modes = BuildModeBar();
            g.Children.Add(modes);

            var split = new Grid();
            split.Margin = new Thickness(0, 10, 0, 0);
            split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            split.ColumnDefinitions.Add(new ColumnDefinition());
            var left = BuildQueue();
            split.Children.Add(left);
            var right = BuildWork();
            right.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(right, 1);
            split.Children.Add(right);
            Grid.SetRow(split, 1);
            g.Children.Add(split);
            return g;
        }

        FrameworkElement BuildModeBar()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            AddModeBtn(sp, Pmode.Merge, "合并 PDF");
            AddModeBtn(sp, Pmode.Split, "拆分 / 提取页");
            AddModeBtn(sp, Pmode.ToImg, _canRender ? "转图片" : "转图片（需 Win10）");
            AddModeBtn(sp, Pmode.Img2Pdf, "图片转 PDF");
            AddModeBtn(sp, Pmode.Rotate, "页面旋转");
            return sp;
        }

        void AddModeBtn(StackPanel sp, Pmode m, string text)
        {
            var b = Ui.Btn(text, false, false, (s, e) => SetMode(m));
            b.Margin = new Thickness(0, 0, 6, 0);
            _modeBtns[m] = b;
            sp.Children.Add(b);
        }

        // ================= 左：队列 =================
        FrameworkElement BuildQueue()
        {
            var dsp = Ui.Row(7, Icons.Make("pdf", 15, 1.5, Theme.KMuted), Ui.Txt("把 PDF 拖到这里（可多选）", 11, true, false, false));
            dsp.HorizontalAlignment = HorizontalAlignment.Center;
            _drop = new Border
            {
                Height = 36,
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = dsp,
                Cursor = Cursors.Hand,
                Margin = new Thickness(12, 0, 12, 6)
            };
            Ui.Res(_drop, Border.BorderBrushProperty, Theme.KLine);
            Ui.Res(_drop, Border.BackgroundProperty, Theme.KSurface2);
            _drop.MouseLeftButtonUp += (s, e) => { if (_mode == Pmode.Img2Pdf) AddImages(); else AddPdfs(); };

            _qTitle = Ui.Txt("PDF 队列", 12.5, false, true, false);
            _qCnt = Ui.Muted("", 10.5);
            _btnAddPdf = Ui.Btn("添加 PDF", false, true, (s, e) => AddPdfs());
            _btnAddImg = Ui.Btn("添加图片", false, true, (s, e) => AddImages());
            _btnAddImg.Visibility = Visibility.Collapsed;
            var head = Ui.Bar(Ui.Row(7, _qTitle, _qCnt), Ui.Row(5, _btnAddPdf, _btnAddImg));
            head.Margin = new Thickness(12, 10, 12, 8);

            _qList = new StackPanel();
            _qEmpty = Ui.Muted("队列为空\n添加后在这里排队", 11);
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
            _outDir.TextChanged += (s, e) => { if (_ready) { _lastOutDir = null; UpdateActions(); } };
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
            DockPanel.SetDock(head, Dock.Top);
            dp.Children.Add(head);
            DockPanel.SetDock(_drop, Dock.Top);
            dp.Children.Add(_drop);
            DockPanel.SetDock(foot, Dock.Bottom);
            dp.Children.Add(foot);
            dp.Children.Add(scroll);

            var pane = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = dp };
            Ui.Res(pane, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(pane, Border.BorderBrushProperty, Theme.KLine);
            return pane;
        }

        // ================= 右：工作区 =================
        FrameworkElement BuildWork()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 预览层
            _pvWrap = new WrapPanel { Orientation = Orientation.Horizontal };
            _pvScroll = new ScrollViewer
            {
                Content = _pvWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = new Thickness(14, 12, 14, 12),
                Visibility = Visibility.Collapsed,
                Focusable = false
            };

            _pvImg = new Image
            {
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(14),
                Visibility = Visibility.Collapsed
            };
            RenderOptions.SetBitmapScalingMode(_pvImg, BitmapScalingMode.HighQuality);

            _emptyTitle = Ui.Txt("还没有 PDF", 12.5, false, true, false);
            _emptyTitle.HorizontalAlignment = HorizontalAlignment.Center;
            _emptySub = Ui.Muted("", 11.5);
            _emptySub.HorizontalAlignment = HorizontalAlignment.Center;
            _emptySub.TextAlignment = TextAlignment.Center;
            _emptySub2 = Ui.Muted("", 10.5);
            _emptySub2.HorizontalAlignment = HorizontalAlignment.Center;
            _emptySub2.TextAlignment = TextAlignment.Center;
            _emptySub2.Margin = new Thickness(0, 6, 0, 0);
            var emptySp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24) };
            var emptyIco = new Border
            {
                Width = 52, Height = 52, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = Icons.Make("pdf", 22, 1.4, Theme.KMuted)
            };
            Ui.Res(emptyIco, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(emptyIco, Border.BorderBrushProperty, Theme.KLine);
            emptySp.Children.Add(emptyIco);
            _emptyTitle.Margin = new Thickness(0, 12, 0, 4);
            emptySp.Children.Add(_emptyTitle);
            emptySp.Children.Add(_emptySub);
            emptySp.Children.Add(_emptySub2);
            _pvEmptyBox = new Border { Child = emptySp, Visibility = Visibility.Collapsed };

            var noticeTitle = Ui.Txt("当前系统不支持 PDF 转图片", 13, false, true, false);
            Ui.Res(noticeTitle, TextBlock.ForegroundProperty, Theme.KWarn);
            _noticeBody = Ui.Txt("", 12, false, false, false);
            _noticeBody.TextWrapping = TextWrapping.Wrap;
            _noticeBody.TextTrimming = TextTrimming.None;
            _noticeBody.LineHeight = 22;
            _noticeBody.Margin = new Thickness(0, 6, 0, 0);
            var noticeSp = new StackPanel();
            noticeSp.Children.Add(noticeTitle);
            noticeSp.Children.Add(_noticeBody);
            _pvNotice = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 14, 16, 14),
                MaxWidth = 520,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Child = noticeSp,
                Visibility = Visibility.Collapsed
            };
            Ui.Res(_pvNotice, Border.BackgroundProperty, Theme.KWarnSoft);
            Ui.Res(_pvNotice, Border.BorderBrushProperty, Theme.KWarn);

            var layer = new Grid();
            layer.Children.Add(_pvScroll);
            layer.Children.Add(_pvImg);
            layer.Children.Add(_pvEmptyBox);
            layer.Children.Add(_pvNotice);

            _previewBox = new Border { Child = layer, ClipToBounds = true, CornerRadius = new CornerRadius(9, 9, 0, 0) };
            _previewBox.Background = MakeChecker();
            Grid.SetRow(_previewBox, 0);
            g.Children.Add(_previewBox);

            // 信息条
            _fname = Ui.Txt("—", 11.5, false, true, false);
            _fname.MaxWidth = 220;
            _dim = Ui.Muted("", 10.5);
            _est = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var infoG = new DockPanel { LastChildFill = true };
            var estWrap = new Border { Child = _est, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(estWrap, Dock.Right);
            infoG.Children.Add(estWrap);
            infoG.Children.Add(Ui.Row(8, _fname, _dim));
            var info = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Height = 34, Padding = new Thickness(12, 0, 12, 0), Child = infoG };
            Ui.Res(info, Border.BorderBrushProperty, Theme.KLine);
            Grid.SetRow(info, 1);
            g.Children.Add(info);

            // 设置区
            var opts = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 8, 12, 8) };
            Ui.Res(opts, Border.BorderBrushProperty, Theme.KLine);
            var optHost = new Grid();
            _optPanels[Pmode.Merge] = BuildOptMerge();
            _optPanels[Pmode.Split] = BuildOptSplit();
            _optPanels[Pmode.ToImg] = BuildOptToImg();
            _optPanels[Pmode.Img2Pdf] = BuildOptImg2Pdf();
            _optPanels[Pmode.Rotate] = BuildOptRotate();
            foreach (var kv in _optPanels) optHost.Children.Add(kv.Value);
            opts.Child = optHost;
            Grid.SetRow(opts, 2);
            g.Children.Add(opts);

            // 操作条
            _actHint = Ui.Muted("", 10.5);
            _actHint.MaxWidth = 460;
            _actHint.Margin = new Thickness(0, 0, 10, 0);
            _go = Ui.Btn("开始合并", true, false, (s, e) => StartRun());
            _go.MinWidth = 88;
            _btnOpen = Ui.Btn("打开目录", false, false, (s, e) => OpenOutDir());
            _btnOpen.Margin = new Thickness(0, 0, 6, 0);
            _btnOpen.Visibility = Visibility.Collapsed;

            var actG = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(_go, Dock.Right); actG.Children.Add(_go);
            DockPanel.SetDock(_btnOpen, Dock.Right); actG.Children.Add(_btnOpen);
            DockPanel.SetDock(_actHint, Dock.Right); actG.Children.Add(_actHint);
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

        // ---------- 各模式设置面板 ----------
        static TextBlock Lbl(string s)
        {
            var t = Ui.Muted(s, 11);
            t.Margin = new Thickness(0, 0, 6, 0);
            t.VerticalAlignment = VerticalAlignment.Center;
            return t;
        }

        static StackPanel OptRow(params FrameworkElement[] kids)
        {
            var sp = Ui.Row(7, kids);
            sp.Margin = new Thickness(0, 2, 0, 2);
            return sp;
        }

        StackPanel BuildOptMerge()
        {
            var sp = new StackPanel();
            _mName = Ui.Input("合并_" + DateTime.Now.ToString("yyyyMMdd") + ".pdf", 190, true);
            _mName.Height = 28;
            _mName.FontSize = 11.5;
            _mName.TextChanged += (s, e) => { if (_ready) { _lastOutDir = null; UpdateActions(); } };
            sp.Children.Add(OptRow(Lbl("输出文件名"), _mName, Ui.Muted("左侧列表顺序即合并顺序，可用 ▲▼ 调整", 10.5)));
            return sp;
        }

        StackPanel BuildOptSplit()
        {
            var sp = new StackPanel();
            _pages = Ui.Input("1-3", 130, true);
            _pages.Height = 28;
            _pages.FontSize = 11.5;
            _pages.TextChanged += (s, e) => { if (_ready && !_syncing) OnPagesTextChanged(); };
            var bAll = Ui.Btn("全部", false, true, (s, e) => QuickSel(0));
            var bOdd = Ui.Btn("奇数页", false, true, (s, e) => QuickSel(1));
            var bEven = Ui.Btn("偶数页", false, true, (s, e) => QuickSel(2));
            sp.Children.Add(OptRow(Lbl("页码范围"), _pages, bAll, bOdd, bEven, Ui.Muted("也可点上方页面勾选，格式如 1-3,5,8", 10.5)));

            _splitMode = new SelectBox(new string[] { "合并为一个 PDF", "每页单独一个 PDF", "按范围拆成多个" }, "合并为一个 PDF");
            _splitMode.Width = 150;
            _splitMode.Changed += delegate(string s)
            {
                if (!_ready) return;
                _lastOutDir = null;
                UpdateInfo();
                UpdateActions();
            };
            _sName = Ui.Input("提取结果.pdf", 140, true);
            _sName.Height = 28;
            _sName.FontSize = 11.5;
            _sName.TextChanged += (s, e) => { if (_ready) { _lastOutDir = null; UpdateActions(); } };
            var ml = Lbl("输出名");
            ml.Margin = new Thickness(8, 0, 6, 0);
            var r2 = OptRow(Lbl("拆分方式"), _splitMode, ml, _sName);
            r2.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(r2);
            return sp;
        }

        StackPanel BuildOptToImg()
        {
            var sp = new StackPanel();
            _fmtPng = Ui.Btn("PNG", true, true, (s, e) => SetFmt("PNG"));
            _fmtJpg = Ui.Btn("JPG", false, true, (s, e) => SetFmt("JPG"));
            var r1 = new StackPanel { Orientation = Orientation.Horizontal };
            r1.Children.Add(Lbl("目标格式"));
            r1.Children.Add(_fmtPng);
            _fmtJpg.Margin = new Thickness(4, 0, 0, 0);
            r1.Children.Add(_fmtJpg);

            var dl = Lbl("DPI");
            dl.Margin = new Thickness(10, 0, 6, 0);
            r1.Children.Add(dl);
            foreach (string d in new string[] { "72", "150", "200", "300" })
            {
                string dd = d;
                var b = Ui.Btn(d, false, true, (s, e) => SetDpi(dd));
                b.MinWidth = 38;
                b.Margin = new Thickness(0, 0, 4, 0);
                _dpiBtns[d] = b;
                r1.Children.Add(b);
            }
            var ql = Lbl("质量");
            ql.Margin = new Thickness(8, 0, 6, 0);
            r1.Children.Add(ql);
            _qSlider = new Slider
            {
                Minimum = 60, Maximum = 100, Value = 85, Width = 108,
                IsSnapToTickEnabled = true, TickFrequency = 1,
                Style = Styles.Slider(),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 6, 2)
            };
            _qSlider.ValueChanged += (s, e) =>
            {
                _qual = (int)Math.Round(e.NewValue);
                if (_qv != null) _qv.Text = _qual.ToString();
                if (_ready) { _lastOutDir = null; SyncToImgUi(); UpdateInfo(); }
            };
            r1.Children.Add(_qSlider);
            _qv = Ui.Txt("85", 11.5, false, true, true);
            _qv.Width = 24;
            _qv.Margin = new Thickness(0, 0, 0, 0);
            r1.Children.Add(_qv);
            sp.Children.Add(r1);

            _toHint = Ui.Muted("页码沿用上方勾选页，未勾选则导出全部页", 10.5);
            _toSys = Ui.Muted("", 10.5);
            var r2 = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 4, 0, 0) };
            DockPanel.SetDock(_toSys, Dock.Right);
            r2.Children.Add(_toSys);
            r2.Children.Add(_toHint);
            sp.Children.Add(r2);
            return sp;
        }

        StackPanel BuildOptImg2Pdf()
        {
            var sp = new StackPanel();
            _paper = new SelectBox(new string[] { "A4 210×297mm", "原图尺寸", "A5 148×210mm" }, "A4 210×297mm");
            _paper.Width = 140;
            _paper.Changed += delegate(string s) { if (_ready) { _lastOutDir = null; UpdateInfo(); UpdateActions(); } };
            _orient = new SelectBox(new string[] { "自动", "纵向", "横向" }, "自动");
            _orient.Width = 72;
            _orient.Changed += delegate(string s) { if (_ready) { _lastOutDir = null; UpdateInfo(); UpdateActions(); } };
            _margin = Ui.Input("10", 58, true);
            _margin.Height = 28;
            _margin.FontSize = 11.5;
            _margin.Padding = new Thickness(8, 0, 8, 0);
            _margin.HorizontalContentAlignment = HorizontalAlignment.Center;
            _margin.TextChanged += (s, e) => { if (_ready) { _lastOutDir = null; UpdateInfo(); UpdateActions(); } };
            _iName = Ui.Input("图片合集.pdf", 130, true);
            _iName.Height = 28;
            _iName.FontSize = 11.5;
            _iName.TextChanged += (s, e) => { if (_ready) { _lastOutDir = null; UpdateActions(); } };
            var ml = Lbl("边距");
            ml.Margin = new Thickness(6, 0, 6, 0);
            var nl = Lbl("输出名");
            nl.Margin = new Thickness(6, 0, 6, 0);
            sp.Children.Add(OptRow(Lbl("纸张"), _paper, Lbl("方向"), _orient, ml, _margin, Ui.Muted("mm", 10.5), nl, _iName));
            return sp;
        }

        StackPanel BuildOptRotate()
        {
            var sp = new StackPanel();
            _rotL = Ui.Btn("↺ 左转 90°", false, true, (s, e) => ApplyRot(-90));
            _rotR = Ui.Btn("↻ 右转 90°", false, true, (s, e) => ApplyRot(90));
            _rot180 = Ui.Btn("旋转 180°", false, true, (s, e) => ApplyRot(180));
            _rotReset = Ui.Btn("重置", false, true, (s, e) => ResetRot());
            sp.Children.Add(OptRow(Lbl("旋转选中页"), _rotL, _rotR, _rot180, _rotReset, Ui.Muted("先点上方页面勾选要旋转的页（不勾则全部）", 10.5)));
            return sp;
        }

        // ---------- 状态栏 ----------
        FrameworkElement BuildStatus()
        {
            _dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);

            _stMsg = Ui.Txt("就绪", 11.5, false, true, false);
            _stDetail = Ui.Muted("", 11.5);
            _stDetail.Margin = new Thickness(8, 0, 0, 8);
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

        // ================= 状态 / 数据访问 =================
        Pmode Mode { get { return _mode; } }
        PdfItem SelPdf { get { return _selPdf >= 0 && _selPdf < _pdfs.Count ? _pdfs[_selPdf] : null; } }
        ImgItem SelImg { get { return _selImg >= 0 && _selImg < _imgs.Count ? _imgs[_selImg] : null; } }
        bool CanSelectPages { get { return _mode == Pmode.Split || _mode == Pmode.ToImg || _mode == Pmode.Rotate; } }

        static string ModeKey(Pmode m)
        {
            switch (m)
            {
                case Pmode.Split: return "split";
                case Pmode.ToImg: return "toimg";
                case Pmode.Img2Pdf: return "img2pdf";
                case Pmode.Rotate: return "rotate";
                default: return "merge";
            }
        }

        static Pmode ParseMode(string s)
        {
            if (s == "split") return Pmode.Split;
            if (s == "toimg") return Pmode.ToImg;
            if (s == "img2pdf") return Pmode.Img2Pdf;
            if (s == "rotate") return Pmode.Rotate;
            return Pmode.Merge;
        }

        void SaveCfg()
        {
            Cfg.S.Pdf.Mode = ModeKey(_mode);
            Cfg.S.Pdf.OutDir = (_outDir.Text ?? "").Trim();
            Cfg.S.Pdf.ImgFmt = _imgFmt;
            Cfg.S.Pdf.Dpi = _dpi;
            Cfg.S.Pdf.Quality = _qual;
            Cfg.Save();
        }

        void SetRight()
        {
            _stRight.Text = _canRender
                ? "系统：" + OsInfo.Name + " · 渲染可用（Win10 1607+）"
                : "系统：" + OsInfo.Name + "（转图片不可用）";
        }

        // ================= 模式切换 =================
        void SetMode(Pmode m)
        {
            if (_busy || _mode == m) return;
            _mode = m;
            _lastOutDir = null;
            SyncModeUi();
            if (m == Pmode.Split || m == Pmode.ToImg || m == Pmode.Rotate) SyncPagesText();
            SaveCfg();
            RenderAll();
            if (m == Pmode.ToImg && !_canRender) SetStat("", "就绪", "当前系统为 " + OsInfo.Name + "，PDF 转图片不可用");
            else SetStat("", "就绪", "已切换到「" + _modeBtns[m].Content + "」");
        }

        void SyncModeUi()
        {
            foreach (var kv in _modeBtns) kv.Value.Style = Ui.BtnStyle(kv.Key == _mode, false);
            bool isImg = _mode == Pmode.Img2Pdf;
            _qTitle.Text = isImg ? "图片队列" : "PDF 队列";
            _btnAddPdf.Visibility = isImg ? Visibility.Collapsed : Visibility.Visible;
            _btnAddImg.Visibility = isImg ? Visibility.Visible : Visibility.Collapsed;
            var dsp = _drop.Child as StackPanel;
            if (dsp != null && dsp.Children.Count > 1)
            {
                var t = dsp.Children[1] as TextBlock;
                if (t != null) t.Text = isImg ? "把图片拖到这里（可多选）" : "把 PDF 拖到这里（可多选）";
            }
            _qEmpty.Text = isImg ? "队列为空\n添加图片后在这里排队" : "队列为空\n添加 PDF 后在这里排队";
            foreach (var kv in _optPanels)
                kv.Value.Visibility = kv.Key == _mode ? Visibility.Visible : Visibility.Collapsed;
            SyncToImgUi();
        }

        void SyncToImgUi()
        {
            if (_fmtPng == null) return;
            _fmtPng.Style = Ui.BtnStyle(_imgFmt == "PNG", true);
            _fmtJpg.Style = Ui.BtnStyle(_imgFmt == "JPG", true);
            foreach (var kv in _dpiBtns) kv.Value.Style = Ui.BtnStyle(kv.Key == _dpi.ToString(), true);
            bool dis = !_canRender;
            bool qOn = !dis && _imgFmt == "JPG";
            _fmtPng.IsEnabled = !dis;
            _fmtJpg.IsEnabled = !dis;
            foreach (var kv in _dpiBtns) kv.Value.IsEnabled = !dis;
            _qSlider.IsEnabled = qOn;
            _qSlider.Opacity = qOn ? 1 : 0.4;
            _qv.Opacity = qOn ? 1 : 0.4;
            if (_toSys != null)
            {
                _toSys.Text = _canRender
                    ? "当前系统：" + OsInfo.Name + " · 系统渲染可用"
                    : "当前系统：" + OsInfo.Name + " · 仅合并 / 拆分 / 旋转可用";
                Ui.Res(_toSys, TextBlock.ForegroundProperty, _canRender ? Theme.KMuted : Theme.KWarn);
            }
        }

        void SetFmt(string f)
        {
            if (_busy || _imgFmt == f) return;
            _imgFmt = f;
            _lastOutDir = null;
            SyncToImgUi();
            UpdateInfo();
            SaveCfg();
        }

        void SetDpi(string d)
        {
            if (_busy) return;
            int v;
            if (!int.TryParse(d, out v) || v == _dpi) return;
            _dpi = v;
            _lastOutDir = null;
            SyncToImgUi();
            UpdateInfo();
            SaveCfg();
        }

        // ================= 页码解析 =================
        static string FormatRanges(List<int> nums)
        {
            if (nums == null || nums.Count == 0) return "";
            nums = new List<int>(nums);
            nums.Sort();
            var outs = new List<string>();
            int i = 0;
            while (i < nums.Count)
            {
                int a = nums[i], b = a;
                while (i + 1 < nums.Count && nums[i + 1] == b + 1) { i++; b = nums[i]; }
                outs.Add(a == b ? a.ToString() : (a + "-" + b));
                i++;
            }
            return string.Join(",", outs.ToArray());
        }

        static List<int> ParseToken(string tok, int max)
        {
            var res = new List<int>();
            tok = (tok ?? "").Trim();
            if (tok.Length == 0) return res;
            int dash = tok.IndexOf('-');
            if (dash < 0)
            {
                int a;
                if (int.TryParse(tok, out a) && a >= 1 && a <= max) res.Add(a);
                return res;
            }
            int lo, hi;
            if (!int.TryParse(tok.Substring(0, dash).Trim(), out lo)) return res;
            if (!int.TryParse(tok.Substring(dash + 1).Trim(), out hi)) return res;
            if (lo > hi) { int t = lo; lo = hi; hi = t; }
            for (int k = Math.Max(1, lo); k <= Math.Min(max, hi); k++) res.Add(k);
            return res;
        }

        static List<int> ParsePageText(string text, int max)
        {
            var set = new SortedDictionary<int, bool>();
            foreach (string raw in (text ?? "").Split(new char[] { ',', '，', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                foreach (int n in ParseToken(raw, max)) set[n] = true;
            }
            return new List<int>(set.Keys);
        }

        List<int> SelectedPages(PdfItem it)
        {
            var r = new List<int>();
            if (it == null) return r;
            for (int i = 0; i < it.Pages.Count; i++) if (it.Pages[i].Sel) r.Add(i + 1);
            return r;
        }

        string PageRangeText(PdfItem it)
        {
            return FormatRanges(SelectedPages(it));
        }

        void SyncPagesText()
        {
            if (_pages == null) return;
            var pdf = SelPdf;
            _syncing = true;
            try { _pages.Text = pdf == null ? "" : PageRangeText(pdf); }
            finally { _syncing = false; }
        }

        void OnPagesTextChanged()
        {
            var pdf = SelPdf;
            if (pdf == null) return;
            int max = pdf.Pages.Count;
            var set = new HashSet<int>(ParsePageText(_pages.Text, max));
            for (int i = 0; i < max; i++) pdf.Pages[i].Sel = set.Contains(i + 1);
            _lastOutDir = null;
            RenderPreview();
            UpdateInfo();
            UpdateActions();
        }

        void QuickSel(int kind)
        {
            var pdf = SelPdf;
            if (pdf == null || _busy) return;
            for (int i = 0; i < pdf.Pages.Count; i++)
            {
                int n = i + 1;
                pdf.Pages[i].Sel = kind == 0 ? true : (kind == 1 ? (n % 2 == 1) : (n % 2 == 0));
            }
            SyncPagesText();
            _lastOutDir = null;
            RenderPreview();
            UpdateInfo();
            UpdateActions();
        }

        void TogglePage(PdfItem pdf, int idx)
        {
            if (_busy || pdf == null || idx < 0 || idx >= pdf.Pages.Count) return;
            pdf.Pages[idx].Sel = !pdf.Pages[idx].Sel;
            SyncPagesText();
            _lastOutDir = null;
            RenderPreview();
            UpdateInfo();
            UpdateActions();
        }

        // ================= 渲染入口 =================
        void RenderAll()
        {
            RenderQueue();
            RenderPreview();
            UpdateInfo();
            UpdateOptsForMode();
            UpdateActions();
        }

        void UpdateOptsForMode()
        {
            SyncToImgUi();
        }

        // ================= 队列 =================
        void RenderQueue()
        {
            _qList.Children.Clear();
            bool isImg = _mode == Pmode.Img2Pdf;
            if (isImg)
            {
                _qEmpty.Visibility = _imgs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                long total = 0;
                foreach (var it in _imgs)
                {
                    total += it.Bytes;
                    _qList.Children.Add(MakeImgRow(it));
                }
                _qCnt.Text = _imgs.Count == 0 ? "空" : (_imgs.Count + " 张 · " + FmtBytes(total));
                return;
            }
            _qEmpty.Visibility = _pdfs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            long totalB = 0;
            int totalP = 0;
            foreach (var p in _pdfs) { totalB += p.Bytes; totalP += p.Pages.Count; }
            for (int i = 0; i < _pdfs.Count; i++) _qList.Children.Add(MakePdfRow(_pdfs[i], i));
            _qCnt.Text = _pdfs.Count == 0 ? "空" : (_pdfs.Count + " 个 · " + totalP + " 页 · " + FmtBytes(totalB));
        }

        Border MakePdfRow(PdfItem it, int index)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var ico = new Border
            {
                Width = 34, Height = 40, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            Ui.Res(ico, Border.BackgroundProperty, Theme.KSurface2);
            Ui.Res(ico, Border.BorderBrushProperty, Theme.KLine);
            var icoT = Ui.Txt("PDF", 9.5, false, true, true);
            Ui.Res(icoT, TextBlock.ForegroundProperty, Theme.KWarn);
            icoT.HorizontalAlignment = HorizontalAlignment.Center;
            icoT.VerticalAlignment = VerticalAlignment.Center;
            ico.Child = icoT;
            g.Children.Add(ico);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
            var nm = Ui.Txt(it.Name, 11.5, false, true, false);
            sp.Children.Add(nm);
            string meta;
            if (it.HasErr) meta = it.Error;
            else meta = it.Pages.Count + " 页 · " + FmtBytes(it.Bytes);
            var mt = Ui.Muted(meta, 10);
            if (it.HasErr) Ui.Res(mt, TextBlock.ForegroundProperty, Theme.KWarn);
            mt.ToolTip = it.HasErr ? it.Error : it.Path;
            sp.Children.Add(mt);
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            if (_mode == Pmode.Merge)
            {
                var mv = new StackPanel { Orientation = Orientation.Vertical, VerticalAlignment = VerticalAlignment.Center };
                var up = Ui.Btn("▲", false, true, (s, e) => MovePdf(index, -1));
                var dn = Ui.Btn("▼", false, true, (s, e) => MovePdf(index, 1));
                up.Width = 20; dn.Width = 20;
                up.Height = 18; dn.Height = 18;
                up.Padding = new Thickness(0); dn.Padding = new Thickness(0);
                up.FontSize = 9; dn.FontSize = 9;
                up.IsEnabled = index > 0;
                dn.IsEnabled = index < _pdfs.Count - 1;
                up.Margin = new Thickness(0, 0, 0, 2);
                mv.Children.Add(up);
                mv.Children.Add(dn);
                Grid.SetColumn(mv, 2);
                g.Children.Add(mv);
            }
            else
            {
                var stT = Ui.Muted(it.Pages.Count > 0 ? it.Pages.Count + " 页" : "", 10.5);
                Grid.SetColumn(stT, 2);
                g.Children.Add(stT);
            }

            var row = new Border
            {
                Child = g,
                Padding = new Thickness(10, 6, 10, 6),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(3, 0, 0, 0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent
            };
            row.MouseLeftButtonUp += (s, e) => SelectPdfIndex(index);
            row.MouseEnter += delegate { if (SelPdf != it) Ui.Res(row, Border.BackgroundProperty, Theme.KHoverSoft); };
            row.MouseLeave += delegate { if (SelPdf != it) row.Background = Brushes.Transparent; };
            if (SelPdf == it)
            {
                Ui.Res(row, Border.BackgroundProperty, Theme.KAccentSoft);
                Ui.Res(row, Border.BorderBrushProperty, Theme.KAccent);
            }
            return row;
        }

        Border MakeImgRow(ImgItem it)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var thBox = new Border
            {
                Width = 40, Height = 30, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1),
                Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left,
                Child = new Image { Source = it.Thumb, Stretch = Stretch.UniformToFill }
            };
            Ui.Res(thBox, Border.BorderBrushProperty, Theme.KLine);
            g.Children.Add(thBox);

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0) };
            sp.Children.Add(Ui.Txt(it.Name, 11.5, false, true, false));
            sp.Children.Add(Ui.Muted(it.W + "×" + it.H + " · " + FmtBytes(it.Bytes), 10));
            Grid.SetColumn(sp, 1);
            g.Children.Add(sp);

            var row = new Border
            {
                Child = g,
                Padding = new Thickness(10, 6, 10, 6),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(3, 0, 0, 0),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent
            };
            int idx = _imgs.IndexOf(it);
            row.MouseLeftButtonUp += (s, e) => SelectImgIndex(idx);
            row.MouseEnter += delegate { if (SelImg != it) Ui.Res(row, Border.BackgroundProperty, Theme.KHoverSoft); };
            row.MouseLeave += delegate { if (SelImg != it) row.Background = Brushes.Transparent; };
            if (SelImg == it)
            {
                Ui.Res(row, Border.BackgroundProperty, Theme.KAccentSoft);
                Ui.Res(row, Border.BorderBrushProperty, Theme.KAccent);
            }
            return row;
        }

        void SelectPdfIndex(int idx)
        {
            if (_busy || idx < 0 || idx >= _pdfs.Count) return;
            if (_selPdf == idx) return;
            _selPdf = idx;
            _lastOutDir = null;
            SyncPagesText();
            RenderQueue();
            RenderPreview();
            UpdateInfo();
            UpdateActions();
        }

        void SelectImgIndex(int idx)
        {
            if (_busy || idx < 0 || idx >= _imgs.Count) return;
            if (_selImg == idx) return;
            _selImg = idx;
            _lastOutDir = null;
            RenderQueue();
            RenderPreview();
            UpdateInfo();
            UpdateActions();
        }

        void MovePdf(int index, int delta)
        {
            if (_busy) return;
            int j = index + delta;
            if (index < 0 || index >= _pdfs.Count || j < 0 || j >= _pdfs.Count) return;
            var t = _pdfs[index];
            _pdfs[index] = _pdfs[j];
            _pdfs[j] = t;
            if (_selPdf == index) _selPdf = j;
            else if (_selPdf == j) _selPdf = index;
            _lastOutDir = null;
            RenderQueue();
            UpdateInfo();
            UpdateActions();
        }

        void RemoveSelected()
        {
            if (_busy) return;
            if (_mode == Pmode.Img2Pdf)
            {
                if (_selImg < 0 || _selImg >= _imgs.Count) return;
                _imgs.RemoveAt(_selImg);
                if (_imgs.Count == 0) _selImg = -1; else if (_selImg >= _imgs.Count) _selImg = _imgs.Count - 1;
            }
            else
            {
                if (_selPdf < 0 || _selPdf >= _pdfs.Count) return;
                _pdfs.RemoveAt(_selPdf);
                if (_pdfs.Count == 0) _selPdf = -1; else if (_selPdf >= _pdfs.Count) _selPdf = _pdfs.Count - 1;
                SyncPagesText();
            }
            _lastOutDir = null;
            RenderAll();
        }

        void ClearAll()
        {
            if (_busy) return;
            if (_mode == Pmode.Img2Pdf) { _imgs.Clear(); _selImg = -1; }
            else { _pdfs.Clear(); _selPdf = -1; }
            _lastOutDir = null;
            SyncPagesText();
            RenderAll();
            SetStat("", "就绪", "队列已清空");
        }

        // ================= 预览 =================
        void ShowOnly(FrameworkElement only)
        {
            _pvScroll.Visibility = only == _pvScroll ? Visibility.Visible : Visibility.Collapsed;
            _pvImg.Visibility = only == _pvImg ? Visibility.Visible : Visibility.Collapsed;
            _pvEmptyBox.Visibility = only == _pvEmptyBox ? Visibility.Visible : Visibility.Collapsed;
            _pvNotice.Visibility = only == _pvNotice ? Visibility.Visible : Visibility.Collapsed;
        }

        void SetEmpty(string title, string sub, string sub2)
        {
            _emptyTitle.Text = title;
            _emptySub.Text = sub ?? "";
            _emptySub2.Text = sub2 ?? "";
            _emptySub2.Visibility = string.IsNullOrEmpty(sub2) ? Visibility.Collapsed : Visibility.Visible;
        }

        static string NormDeg(int deg)
        {
            return (((deg % 360) + 360) % 360).ToString();
        }

        void RenderPreview()
        {
            if (_mode == Pmode.Img2Pdf)
            {
                var it = SelImg;
                if (it == null)
                {
                    SetEmpty("还没有图片", "把图片拖进来即可合成 PDF", "");
                    ShowOnly(_pvEmptyBox);
                    return;
                }
                if (it.Preview == null)
                {
                    try { it.Preview = LoadBitmap(it.Path, 0); }
                    catch { it.Preview = it.Thumb; }
                }
                _pvImg.Source = it.Preview;
                ShowOnly(_pvImg);
                return;
            }

            var pdf = SelPdf;
            if (pdf == null)
            {
                SetEmpty("还没有 PDF", "把 PDF 文件拖进来，或点左侧「添加 PDF」", "");
                ShowOnly(_pvEmptyBox);
                return;
            }
            if (pdf.HasErr)
            {
                SetEmpty("无法读取这个 PDF", pdf.Error, "可以清空后换一个文件");
                ShowOnly(_pvEmptyBox);
                return;
            }
            if (_mode == Pmode.ToImg && !_canRender)
            {
                _noticeBody.Text = "PDF 转图片依赖系统自带的渲染组件，需要 Windows 10（1607 及以上）。\n本机检测到 "
                    + OsInfo.Name + "，此功能已禁用；合并、拆分 / 提取页、图片转 PDF、页面旋转仍可正常使用。";
                ShowOnly(_pvNotice);
                return;
            }

            EnsureThumbs(pdf);
            _pvWrap.Children.Clear();
            int show = Math.Min(pdf.Pages.Count, 300);
            for (int i = 0; i < show; i++) _pvWrap.Children.Add(BuildPageCard(pdf, i));
            if (pdf.Pages.Count > show)
            {
                var more = Ui.Muted("共 " + pdf.Pages.Count + " 页，这里只显示前 " + show + " 页；其余页可在「页码范围」里直接填数字", 10.5);
                more.Margin = new Thickness(10, 20, 0, 0);
                _pvWrap.Children.Add(more);
            }
            ShowOnly(_pvScroll);
        }

        FrameworkElement BuildPageCard(PdfItem pdf, int idx)
        {
            var pm = pdf.Pages[idx];
            int deg = ((pm.AddRot % 360) + 360) % 360;
            bool sel = CanSelectPages && pm.Sel;

            var card = new Border
            {
                Width = 166, Height = 235,
                CornerRadius = new CornerRadius(4),
                BorderThickness = new Thickness(2),
                ClipToBounds = true
            };
            Ui.Res(card, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(card, Border.BorderBrushProperty, sel ? Theme.KAccent : Theme.KLine);

            var inner = new Grid();
            BitmapSource th = pdf.Thumbs != null && idx < pdf.Thumbs.Length ? pdf.Thumbs[idx] : null;
            if (!_canRender)
            {
                var ph = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                var t1 = Ui.Txt((idx + 1).ToString(), 14, false, true, false);
                t1.HorizontalAlignment = HorizontalAlignment.Center;
                var t2 = Ui.Muted("无预览", 10.5);
                t2.HorizontalAlignment = HorizontalAlignment.Center;
                ph.Children.Add(t1);
                ph.Children.Add(t2);
                inner.Children.Add(ph);
            }
            else if (th != null)
            {
                var img = new Image { Source = th, Stretch = Stretch.Uniform, Width = 162, Height = 231 };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                if (deg != 0)
                {
                    var tg = new TransformGroup();
                    tg.Children.Add(new RotateTransform(deg));
                    if (deg == 90 || deg == 270) tg.Children.Add(new ScaleTransform(0.7, 0.7));
                    img.LayoutTransform = tg;
                }
                inner.Children.Add(img);
            }
            else
            {
                var t = Ui.Muted(pdf.ThumbsBusy || !pdf.ThumbsDone ? "预览加载中…" : "无预览", 10.5);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                inner.Children.Add(t);
            }

            if (sel)
            {
                var bt = Ui.Txt("✓", 11, false, true, false);
                Ui.Res(bt, TextBlock.ForegroundProperty, Theme.KAccentText);
                bt.HorizontalAlignment = HorizontalAlignment.Center;
                bt.VerticalAlignment = VerticalAlignment.Center;
                var badge = new Border
                {
                    Width = 18, Height = 18, CornerRadius = new CornerRadius(9),
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 6, 6, 0), Child = bt, IsHitTestVisible = false
                };
                Ui.Res(badge, Border.BackgroundProperty, Theme.KAccent);
                inner.Children.Add(badge);
            }
            if (deg != 0)
            {
                var rt = Ui.Txt(deg + "°", 9.5, false, true, true);
                rt.Foreground = Brushes.White;
                var rtb = new Border
                {
                    CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 1, 4, 1),
                    Background = new SolidColorBrush(Color.FromArgb(0xB0, 0x0F, 0x17, 0x2A)),
                    HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(6, 6, 0, 0), Child = rt, IsHitTestVisible = false
                };
                inner.Children.Add(rtb);
            }
            card.Child = inner;

            var label = Ui.Muted("第 " + (idx + 1) + " 页" + (deg != 0 ? " · 已转 " + deg + "°" : ""), 10.5);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Width = 166;
            label.TextAlignment = TextAlignment.Center;
            label.TextTrimming = TextTrimming.None;
            label.Margin = new Thickness(0, 4, 0, 0);

            var box = new StackPanel { Width = 166, Margin = new Thickness(0, 0, 6, 4) };
            box.Children.Add(card);
            box.Children.Add(label);
            if (CanSelectPages)
            {
                box.Cursor = Cursors.Hand;
                box.MouseLeftButtonUp += (s, e) => TogglePage(pdf, idx);
            }
            return box;
        }

        // ---------- 缩略图（后台渲染 + 缓存） ----------
        void EnsureThumbs(PdfItem it)
        {
            if (!_canRender || it == null || it.ThumbsDone || it.ThumbsBusy || it.HasErr || it.Pages.Count == 0) return;
            it.ThumbsBusy = true;
            int count = Math.Min(it.Pages.Count, 200);
            var pages = new List<int>();
            for (int i = 1; i <= count; i++) pages.Add(i);
            string dir = Path.Combine(PdfApi.WorkDir(), "th_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            var th = new Thread(delegate()
            {
                var loaded = new BitmapSource[it.Pages.Count];
                try
                {
                    string err;
                    Dictionary<int, int[]> sizes;
                    bool ok = PdfApi.Render(it.Path, pages, 0, 210, dir, "t", 90000, out err, out sizes);
                    if (ok)
                    {
                        for (int pn = 1; pn <= count; pn++)
                        {
                            string fp = Path.Combine(dir, "t_" + pn.ToString("0000") + ".png");
                            if (!File.Exists(fp)) continue;
                            try
                            {
                                var bi = new BitmapImage();
                                bi.BeginInit();
                                bi.CacheOption = BitmapCacheOption.OnLoad;
                                bi.UriSource = new Uri(fp, UriKind.Absolute);
                                bi.EndInit();
                                bi.Freeze();
                                loaded[pn - 1] = bi;
                            }
                            catch { }
                        }
                    }
                }
                catch { }
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate()
                    {
                        it.Thumbs = loaded;
                        it.ThumbsDone = true;
                        it.ThumbsBusy = false;
                        if (_mode != Pmode.Img2Pdf && SelPdf == it) RenderPreview();
                    }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // ================= 信息条 / 提示 =================
        static Border MakeBadge(string text, int kind)
        {
            var t = Ui.Txt(text, 10.5, false, kind == 1, kind == 0);
            if (kind == 1) Ui.Res(t, TextBlock.ForegroundProperty, Theme.KAccent);
            else if (kind == 2) Ui.Res(t, TextBlock.ForegroundProperty, Theme.KWarn);
            var b = new Border
            {
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 1, 6, 1),
                Child = t,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 4, 0)
            };
            if (kind == 1)
            {
                Ui.Res(b, Border.BackgroundProperty, Theme.KAccentSoft);
                Ui.Res(b, Border.BorderBrushProperty, Theme.KAccentLine);
            }
            else if (kind == 2)
            {
                Ui.Res(b, Border.BackgroundProperty, Theme.KWarnSoft);
                Ui.Res(b, Border.BorderBrushProperty, Theme.KWarn);
            }
            else
            {
                Ui.Res(b, Border.BackgroundProperty, Theme.KSurface2);
                Ui.Res(b, Border.BorderBrushProperty, Theme.KLine);
            }
            return b;
        }

        void ClearEst()
        {
            _est.Children.Clear();
        }

        void AddEst(string badge, int kind)
        {
            _est.Children.Add(MakeBadge(badge, kind));
        }

        void AddArrow()
        {
            var a = Ui.Muted("→", 11);
            a.Margin = new Thickness(0, 0, 5, 0);
            _est.Children.Add(a);
        }

        static string PageSizeLabel(double wpt, double hpt)
        {
            double wmm = wpt * 25.4 / 72.0, hmm = hpt * 25.4 / 72.0;
            double a = Math.Min(wmm, hmm), b = Math.Max(wmm, hmm);
            if (Math.Abs(a - 210) < 4 && Math.Abs(b - 297) < 4) return "A4";
            if (Math.Abs(a - 148) < 4 && Math.Abs(b - 210) < 4) return "A5";
            return Math.Round(wmm) + "×" + Math.Round(hmm) + "mm";
        }

        void UpdateInfo()
        {
            ClearEst();
            if (_mode == Pmode.Img2Pdf)
            {
                var it = SelImg;
                if (it == null)
                {
                    _fname.Text = "—";
                    _dim.Text = "";
                    UpdateActions();
                    return;
                }
                _fname.Text = it.Name;
                _dim.Text = it.W + "×" + it.H + " · " + FmtBytes(it.Bytes);
                string paper = _paper.SelectedItem;
                string pl = paper.StartsWith("A5") ? "A5" : (paper.StartsWith("A4") ? "A4" : "原图尺寸");
                AddEst(it.W + "×" + it.H, 0);
                AddArrow();
                string o = _orient.SelectedItem;
                AddEst(paper == "原图尺寸" ? pl : (pl + " · " + o), 1);
                UpdateActions();
                return;
            }

            var pdf = SelPdf;
            if (pdf == null)
            {
                _fname.Text = "—";
                _dim.Text = "";
                UpdateActions();
                return;
            }
            _fname.Text = pdf.Name;
            if (pdf.HasErr)
            {
                _dim.Text = "无法读取：" + pdf.Error;
                UpdateActions();
                return;
            }
            var p0 = pdf.Pages[0];
            string sizeLabel = PageSizeLabel(p0.W, p0.H);
            _dim.Text = pdf.Pages.Count + " 页 · " + sizeLabel + " · " + FmtBytes(pdf.Bytes);
            int nSel = SelectedPages(pdf).Count;

            if (_mode == Pmode.Merge)
            {
                int tp = 0;
                foreach (var p in _pdfs) tp += p.Pages.Count;
                AddEst(_pdfs.Count + " 个文件", 0);
                AddArrow();
                AddEst(tp + " 页", 1);
            }
            else if (_mode == Pmode.Split)
            {
                string sm = _splitMode.SelectedItem;
                string outTxt = sm == "合并为一个 PDF" ? "1 个 PDF" : (sm == "每页单独一个 PDF" ? nSel + " 个文件" : nSel + " 页");
                AddEst("已选 " + nSel + " 页", 0);
                AddArrow();
                AddEst(outTxt, 1);
            }
            else if (_mode == Pmode.ToImg)
            {
                if (!_canRender)
                {
                    AddEst(OsInfo.Name + " 不支持转图片", 2);
                }
                else
                {
                    int pw = (int)Math.Round(p0.W / 72.0 * _dpi);
                    int ph = (int)Math.Round(p0.H / 72.0 * _dpi);
                    double px = (double)pw * ph;
                    double per = _imgFmt == "PNG" ? px * 0.34 : px * 0.13 * (_qual / 85.0);
                    int cnt = nSel > 0 ? nSel : pdf.Pages.Count;
                    AddEst(sizeLabel + " @" + _dpi + " DPI", 0);
                    AddArrow();
                    AddEst(pw + "×" + ph + " · " + _imgFmt, 1);
                    AddEst("≈ " + FmtBytes((long)per) + "/页 × " + cnt + " 页", 0);
                }
            }
            else if (_mode == Pmode.Rotate)
            {
                int rotated = 0;
                foreach (var p in pdf.Pages) if (((p.AddRot % 360) + 360) % 360 != 0) rotated++;
                AddEst("已选 " + nSel + " 页", 0);
                AddArrow();
                AddEst(rotated > 0 ? rotated + " 页已旋转" : "未旋转", 1);
            }
            UpdateActions();
        }

        void UpdateActions()
        {
            if (_go == null) return;
            _btnOpen.Visibility = string.IsNullOrEmpty(_lastOutDir) ? Visibility.Collapsed : Visibility.Visible;
            string[] labels = { "开始合并", "开始拆分", "开始转换", "生成 PDF", "保存旋转结果" };
            _go.Content = _busy ? "处理中…" : labels[(int)_mode];

            bool ok = true;
            string h = "";
            string dir = (_outDir.Text ?? "").Trim();
            if (dir.Length == 0) { ok = false; h = "请先填写输出目录"; }

            if (ok)
            {
                if (_mode == Pmode.Img2Pdf)
                {
                    if (_imgs.Count == 0) { ok = false; h = "队列为空"; }
                    else h = _imgs.Count + " 张图片 → " + SafeName(_iName.Text, "图片合集.pdf") + " → " + dir;
                }
                else
                {
                    var pdf = SelPdf;
                    if (pdf == null) { ok = false; h = "队列为空"; }
                    else if (pdf.HasErr) { ok = false; h = "这个 PDF 无法读取：" + pdf.Error; }
                    else if (_mode == Pmode.Merge)
                    {
                        bool bad = false;
                        int tp = 0;
                        foreach (var p in _pdfs) { if (p.HasErr) bad = true; tp += p.Pages.Count; }
                        if (bad) { ok = false; h = "队列里有无法读取的 PDF，请先移除"; }
                        else h = _pdfs.Count + " 个文件 → " + tp + " 页 → " + SafeName(_mName.Text, "合并.pdf");
                    }
                    else if (_mode == Pmode.Split)
                    {
                        int n = SelectedPages(pdf).Count;
                        string sm = _splitMode.SelectedItem;
                        ok = n > 0;
                        h = n > 0
                            ? (n + " 页 → " + (sm == "合并为一个 PDF" ? SafeName(_sName.Text, "提取结果.pdf") : (sm == "每页单独一个 PDF" ? n + " 个单独文件" : "按范围拆分")) + " → " + dir)
                            : "请先在上方勾选要提取的页码";
                    }
                    else if (_mode == Pmode.ToImg)
                    {
                        if (!_canRender) { ok = false; h = "当前系统不支持 PDF 转图片（需 Windows 10 及以上）"; }
                        else
                        {
                            int c = SelectedPages(pdf).Count;
                            if (c == 0) c = pdf.Pages.Count;
                            h = c + " 页 → " + c + " 张 " + _imgFmt + "（" + _dpi + " DPI） → " + dir;
                        }
                    }
                    else if (_mode == Pmode.Rotate)
                    {
                        int rot = 0;
                        foreach (var p in pdf.Pages) if (((p.AddRot % 360) + 360) % 360 != 0) rot++;
                        ok = rot > 0;
                        h = rot > 0
                            ? (rot + " 页 → " + Path.GetFileNameWithoutExtension(pdf.Name) + "_rotated.pdf")
                            : "还没有旋转任何页面";
                    }
                }
            }
            _actHint.Text = h;
            bool warn = _mode == Pmode.ToImg && !_canRender;
            Ui.Res(_actHint, TextBlock.ForegroundProperty, warn ? Theme.KWarn : Theme.KMuted);
            _go.IsEnabled = !_busy && ok;
        }

        void SetBusyUi(bool busy)
        {
            _btnAddPdf.IsEnabled = !busy;
            _btnAddImg.IsEnabled = !busy;
            _btnClear.IsEnabled = !busy;
            _drop.IsEnabled = !busy;
            _outDir.IsEnabled = !busy;
            foreach (var kv in _modeBtns) kv.Value.IsEnabled = !busy;
            if (busy) { SyncToImgUiBusy(true); } else SyncToImgUiBusy(false);
        }

        void SyncToImgUiBusy(bool busy)
        {
            bool dis = busy || !_canRender;
            _fmtPng.IsEnabled = !dis;
            _fmtJpg.IsEnabled = !dis;
            foreach (var kv in _dpiBtns) kv.Value.IsEnabled = !dis;
            _qSlider.IsEnabled = !dis && _imgFmt == "JPG";
        }

        // ================= 添加 / 拖放 / 键盘 =================
        void AddPdfs()
        {
            if (_busy) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择 PDF（可多选）",
                Multiselect = true,
                Filter = "PDF 文件|*.pdf|所有文件|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            AddPdfPaths(dlg.FileNames);
        }

        void AddPdfPaths(string[] paths)
        {
            if (_busy || paths == null) return;
            int added = 0, skipped = 0, firstNew = -1;
            foreach (string f in paths)
            {
                if (_pdfs.Count >= 200) { skipped++; continue; }
                if (string.IsNullOrEmpty(f) || !File.Exists(f)) { skipped++; continue; }
                if (!string.Equals(Path.GetExtension(f), ".pdf", StringComparison.OrdinalIgnoreCase)) { skipped++; continue; }
                long size = 0;
                try { size = new FileInfo(f).Length; } catch { }
                var info = PdfOps.ReadInfo(f);
                var it = new PdfItem { Path = f, Name = Path.GetFileName(f), Bytes = size };
                if (info.Ok) it.Pages = info.Pages;
                else { it.Error = info.Error; it.Encrypted = info.Encrypted; }
                _pdfs.Add(it);
                if (firstNew < 0) firstNew = _pdfs.Count - 1;
                added++;
            }
            if (added > 0)
            {
                if (_selPdf < 0 || _selPdf >= _pdfs.Count) _selPdf = firstNew;
                else if (_selPdf >= 0 && _selPdf < firstNew && _pdfs.Count == added) _selPdf = firstNew;
                SyncPagesText();
            }
            _lastOutDir = null;
            RenderAll();
            if (added == 0) SetStat("", "没有可添加的 PDF", "支持 .pdf 文件");
            else SetStat("ok", "已添加 " + added + " 个 PDF", skipped > 0 ? "跳过 " + skipped + " 个无法识别或不支持的文件 · 共 " + _pdfs.Count + " 个" : "共 " + _pdfs.Count + " 个");
        }

        void AddImages()
        {
            if (_busy) return;
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择图片（可多选）",
                Multiselect = true,
                Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            AddImagePaths(dlg.FileNames);
        }

        void AddImagePaths(string[] paths)
        {
            if (_busy || paths == null) return;
            int added = 0, skipped = 0, firstNew = -1;
            foreach (string f in paths)
            {
                if (_imgs.Count >= 500) { skipped++; continue; }
                if (string.IsNullOrEmpty(f) || !File.Exists(f)) { skipped++; continue; }
                if (!ImgKit.IsImage(f)) { skipped++; continue; }
                var m = ImgKit.Probe(f);
                if (!string.IsNullOrEmpty(m.Error)) { skipped++; continue; }
                BitmapSource th;
                try { th = LoadBitmap(f, 80); }
                catch { skipped++; continue; }
                _imgs.Add(new ImgItem { Path = f, Name = Path.GetFileName(f), W = m.W, H = m.H, Bytes = m.Bytes, Thumb = th });
                if (firstNew < 0) firstNew = _imgs.Count - 1;
                added++;
            }
            if (added > 0 && _selImg < 0) _selImg = firstNew;
            _lastOutDir = null;
            RenderAll();
            if (added == 0) SetStat("", "没有可添加的图片", "支持 png / jpg / bmp / gif / tif");
            else SetStat("ok", "已添加 " + added + " 张图片", skipped > 0 ? "跳过 " + skipped + " 个无法读取的文件 · 共 " + _imgs.Count + " 张" : "共 " + _imgs.Count + " 张");
        }

        void PickOutDir()
        {
            if (_busy) return;
            var dlg = new System.Windows.Forms.FolderBrowserDialog();
            dlg.Description = "选择输出目录";
            if (!string.IsNullOrEmpty(_outDir.Text) && Directory.Exists(_outDir.Text)) dlg.SelectedPath = _outDir.Text;
            if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                _outDir.Text = dlg.SelectedPath;
                _lastOutDir = null;
                UpdateActions();
            }
        }

        void SetDropHot(bool on)
        {
            Ui.Res(_drop, Border.BorderBrushProperty, on ? Theme.KAccent : Theme.KLine);
            Ui.Res(_drop, Border.BackgroundProperty, on ? Theme.KAccentSoft : Theme.KSurface2);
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
            if (files == null || files.Length == 0) return;
            if (_mode == Pmode.Img2Pdf) AddImagePaths(files); else AddPdfPaths(files);
        }

        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                StartRun();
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
            RenderQueue();
            RenderPreview();
            UpdateInfo();
        }

        // ================= 执行 =================
        string OutDirText() { return (_outDir.Text ?? "").Trim(); }

        static string SafeName(string name, string fallback)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) name = fallback;
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            name = name.Trim();
            if (name.Length == 0) name = fallback;
            if (!name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase)) name += ".pdf";
            return name;
        }

        static string UniqueOut(string dir, string name, IList<string> inputs)
        {
            string outPath = Path.Combine(dir, name);
            if (inputs != null)
            {
                foreach (string f in inputs)
                {
                    if (string.IsNullOrEmpty(f)) continue;
                    try
                    {
                        if (string.Equals(Path.GetFullPath(outPath), Path.GetFullPath(f), StringComparison.OrdinalIgnoreCase))
                        {
                            string baseName = Path.GetFileNameWithoutExtension(name);
                            string ext = Path.GetExtension(name);
                            outPath = Path.Combine(dir, baseName + "_out" + ext);
                            break;
                        }
                    }
                    catch { }
                }
            }
            return outPath;
        }

        static string Sec(double sec)
        {
            return sec < 60
                ? sec.ToString("0.0", CultureInfo.InvariantCulture) + " 秒"
                : (sec / 60).ToString("0.0", CultureInfo.InvariantCulture) + " 分钟";
        }

        void StartRun()
        {
            if (_busy) return;
            string dir = OutDirText();
            if (dir.Length == 0) { Toast("请先填写输出目录"); return; }
            try { if (!Directory.Exists(dir)) Directory.CreateDirectory(dir); }
            catch (Exception ex) { SetStat("bad", "输出目录无法创建", ex.Message); return; }

            if (_mode == Pmode.Img2Pdf) { StartImg2Pdf(dir); return; }
            var pdf = SelPdf;
            if (pdf == null) { Toast("先添加 PDF"); return; }
            if (pdf.HasErr) { Toast("这个 PDF 无法读取：" + pdf.Error); return; }

            if (_mode == Pmode.Merge) StartMerge(dir);
            else if (_mode == Pmode.Split) StartSplit(pdf, dir);
            else if (_mode == Pmode.ToImg) StartToImg(pdf, dir);
            else if (_mode == Pmode.Rotate) StartRotate(pdf, dir);
        }

        void BeginBusy(string detail)
        {
            _busy = true;
            _lastOutDir = null;
            SetBusyUi(true);
            UpdateInfo();
            UpdateActions();
            SetStat("busy", "正在处理", detail);
        }

        void Finish(bool ok, string msg, string detail, string outDir)
        {
            _busy = false;
            if (ok && !string.IsNullOrEmpty(outDir)) _lastOutDir = outDir;
            SetBusyUi(false);
            if (ok) SetStat("ok", msg, detail);
            else SetStat("bad", msg, detail);
            SyncToImgUi();
            UpdateInfo();
            UpdateActions();
        }

        void StartMerge(string dir)
        {
            var files = new List<string>();
            foreach (var p in _pdfs)
            {
                if (p.HasErr) { Toast("队列里有无法读取的 PDF，请先移除：" + p.Name); return; }
                files.Add(p.Path);
            }
            if (files.Count == 0) { Toast("先添加 PDF"); return; }
            string outPath = UniqueOut(dir, SafeName(_mName.Text, "合并.pdf"), files);
            string fileName = Path.GetFileName(outPath);
            BeginBusy("正在合并 " + files.Count + " 个文件…");
            var sw = Stopwatch.StartNew();
            var th = new Thread(delegate()
            {
                bool ok = false;
                string msg = "", detail = "";
                try
                {
                    long bytes;
                    int pages = PdfOps.Merge(files, outPath, out bytes);
                    sw.Stop();
                    ok = true;
                    msg = "合并完成 · " + fileName + "（" + pages + " 页）";
                    detail = "输出到 " + dir + " · 共 " + FmtBytes(bytes) + " · 用时 " + Sec(sw.Elapsed.TotalSeconds);
                }
                catch (Exception ex)
                {
                    msg = "合并失败";
                    detail = ex.Message;
                }
                bool okF = ok; string msgF = msg, detF = detail;
                try { Dispatcher.BeginInvoke(new Action(delegate { Finish(okF, msgF, detF, dir); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void StartSplit(PdfItem pdf, string dir)
        {
            var pages = SelectedPages(pdf);
            if (pages.Count == 0) { Toast("请先在上方勾选要提取的页码"); return; }
            string sm = _splitMode.SelectedItem;
            string srcPath = pdf.Path;
            string baseName = Path.GetFileNameWithoutExtension(pdf.Name);
            string sName = SafeName(_sName.Text, "提取结果.pdf");
            string pageText = (_pages.Text ?? "").Trim();
            int maxPage = pdf.Pages.Count;
            var inputs = new List<string> { srcPath };

            BeginBusy(sm == "合并为一个 PDF" ? "正在提取 " + pages.Count + " 页…" : "正在拆分…");
            var sw = Stopwatch.StartNew();
            var th = new Thread(delegate()
            {
                bool ok = false;
                string msg = "", detail = "";
                try
                {
                    if (sm == "合并为一个 PDF")
                    {
                        string outPath = UniqueOut(dir, sName, inputs);
                        long bytes;
                        int cnt = PdfOps.Extract(srcPath, pages, outPath, out bytes);
                        sw.Stop();
                        ok = true;
                        msg = "提取完成 · " + Path.GetFileName(outPath) + "（" + cnt + " 页）";
                        detail = "输出到 " + dir + " · 共 " + FmtBytes(bytes) + " · 用时 " + Sec(sw.Elapsed.TotalSeconds);
                    }
                    else if (sm == "每页单独一个 PDF")
                    {
                        int okc = 0;
                        long sum = 0;
                        string firstErr = null;
                        foreach (int pn in pages)
                        {
                            string nm = baseName + "_p" + pn.ToString("000") + ".pdf";
                            string outPath = UniqueOut(dir, nm, inputs);
                            try
                            {
                                long bytes;
                                PdfOps.Extract(srcPath, new List<int> { pn }, outPath, out bytes);
                                okc++;
                                sum += bytes;
                            }
                            catch (Exception ex)
                            {
                                if (firstErr == null) firstErr = "第 " + pn + " 页：" + ex.Message;
                            }
                        }
                        sw.Stop();
                        ok = okc > 0;
                        if (ok)
                        {
                            msg = "拆分完成 · " + okc + " 个文件" + (firstErr == null ? "" : "（1 个失败）");
                            detail = "输出到 " + dir + " · 共 " + FmtBytes(sum) + " · 用时 " + Sec(sw.Elapsed.TotalSeconds);
                        }
                        else { msg = "拆分失败"; detail = firstErr ?? "没有生成任何文件"; }
                    }
                    else
                    {
                        var groups = new List<List<int>>();
                        foreach (string raw in pageText.Split(new char[] { ',', '，' }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            var g = ParseToken(raw, maxPage);
                            if (g.Count > 0) groups.Add(g);
                        }
                        if (groups.Count == 0) { groups.Add(pages); }
                        int okc = 0;
                        long sum = 0;
                        string firstErr = null;
                        foreach (var g in groups)
                        {
                            string tag = "p" + FormatRanges(g);
                            string nm = baseName + "_" + tag + ".pdf";
                            string outPath = UniqueOut(dir, nm, inputs);
                            try
                            {
                                long bytes;
                                PdfOps.Extract(srcPath, g, outPath, out bytes);
                                okc++;
                                sum += bytes;
                            }
                            catch (Exception ex)
                            {
                                if (firstErr == null) firstErr = ex.Message;
                            }
                        }
                        sw.Stop();
                        ok = okc > 0;
                        if (ok)
                        {
                            msg = "拆分完成 · " + okc + " 个文件（按范围）";
                            detail = "输出到 " + dir + " · 范围：" + pageText + " · 用时 " + Sec(sw.Elapsed.TotalSeconds);
                        }
                        else { msg = "拆分失败"; detail = firstErr ?? "没有生成任何文件"; }
                    }
                }
                catch (Exception ex)
                {
                    msg = "拆分失败";
                    detail = ex.Message;
                }
                bool okF = ok; string msgF = msg, detF = detail;
                try { Dispatcher.BeginInvoke(new Action(delegate { Finish(okF, msgF, detF, dir); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void StartRotate(PdfItem pdf, string dir)
        {
            int n = pdf.Pages.Count;
            int[] deltas = new int[n];
            int rotated = 0;
            for (int i = 0; i < n; i++)
            {
                deltas[i] = pdf.Pages[i].AddRot;
                if (((deltas[i] % 360) + 360) % 360 != 0) rotated++;
            }
            if (rotated == 0) { Toast("还没有旋转任何页面"); return; }
            string srcPath = pdf.Path;
            string baseName = Path.GetFileNameWithoutExtension(pdf.Name);
            string outPath = UniqueOut(dir, baseName + "_rotated.pdf", new List<string> { srcPath });
            string fileName = Path.GetFileName(outPath);
            BeginBusy("正在写入旋转后的页面…");
            var sw = Stopwatch.StartNew();
            var th = new Thread(delegate()
            {
                bool ok = false;
                string msg = "", detail = "";
                try
                {
                    long bytes;
                    int r = PdfOps.Rotate(srcPath, deltas, outPath, out bytes);
                    sw.Stop();
                    ok = true;
                    msg = "旋转完成 · " + r + " 页";
                    detail = "输出 " + fileName + " 到 " + dir + " · 共 " + FmtBytes(bytes) + " · 用时 " + Sec(sw.Elapsed.TotalSeconds);
                }
                catch (Exception ex)
                {
                    msg = "旋转失败";
                    detail = ex.Message;
                }
                bool okF = ok; string msgF = msg, detF = detail;
                try { Dispatcher.BeginInvoke(new Action(delegate { Finish(okF, msgF, detF, dir); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void StartToImg(PdfItem pdf, string dir)
        {
            if (!_canRender) { Toast("当前系统不支持 PDF 转图片（需要 Windows 10 及以上）"); return; }
            var pages = SelectedPages(pdf);
            if (pages.Count == 0)
            {
                for (int i = 1; i <= pdf.Pages.Count; i++) pages.Add(i);
            }
            if (pages.Count == 0) { Toast("没有可导出的页面"); return; }
            string srcPath = pdf.Path;
            string baseName = Path.GetFileNameWithoutExtension(pdf.Name);
            string fmt = _imgFmt;
            int dpi = _dpi;
            int qual = _qual;
            int total = pages.Count;

            BeginBusy("正在渲染 " + total + " 页（" + dpi + " DPI）…");
            var sw = Stopwatch.StartNew();
            var th = new Thread(delegate()
            {
                bool ok = false;
                string msg = "", detail = "";
                string tmp = Path.Combine(PdfApi.WorkDir(), "r_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                try
                {
                    string err;
                    Dictionary<int, int[]> sizes;
                    if (!PdfApi.Render(srcPath, pages, dpi, 0, tmp, "p", 180000, out err, out sizes))
                    {
                        msg = "转图片失败";
                        detail = err;
                    }
                    else
                    {
                        int okc = 0;
                        long sum = 0;
                        string firstErr = null;
                        int pw = 0, ph = 0;
                        foreach (var s in sizes.Values)
                        {
                            if (s != null && s.Length >= 2) { pw = s[0]; ph = s[1]; break; }
                        }
                        foreach (int pn in pages)
                        {
                            if (!sizes.ContainsKey(pn))
                            {
                                if (firstErr == null) firstErr = "第 " + pn + " 页没有渲染出来";
                                continue;
                            }
                            string src = Path.Combine(tmp, "p_" + pn.ToString("0000") + ".png");
                            string dst = Path.Combine(dir, baseName + "_p" + pn.ToString("000") + (fmt == "JPG" ? ".jpg" : ".png"));
                            try
                            {
                                if (fmt == "JPG")
                                {
                                    if (!File.Exists(src) || !PdfApi.PngToJpeg(src, dst, qual)) throw new Exception("编码 JPG 失败");
                                }
                                else
                                {
                                    if (!File.Exists(src)) throw new Exception("渲染文件缺失");
                                    File.Copy(src, dst, true);
                                }
                                okc++;
                                sum += new FileInfo(dst).Length;
                            }
                            catch (Exception ex)
                            {
                                if (firstErr == null) firstErr = "第 " + pn + " 页：" + ex.Message;
                            }
                        }
                        sw.Stop();
                        ok = okc > 0;
                        if (ok)
                        {
                            msg = "转换完成 " + okc + "/" + total + (firstErr == null ? "" : "（" + (total - okc) + " 个失败）");
                            detail = "输出到 " + dir + " · 共 " + FmtBytes(sum) + " · " + pw + "×" + ph + " · 用时 " + Sec(sw.Elapsed.TotalSeconds);
                            if (firstErr != null) detail += " · " + firstErr;
                        }
                        else
                        {
                            msg = "转换失败";
                            detail = firstErr ?? "没有生成任何图片";
                        }
                    }
                }
                catch (Exception ex)
                {
                    msg = "转换失败";
                    detail = ex.Message;
                }
                finally
                {
                    try { if (Directory.Exists(tmp)) Directory.Delete(tmp, true); } catch { }
                }
                bool okF = ok; string msgF = msg, detF = detail;
                try { Dispatcher.BeginInvoke(new Action(delegate { Finish(okF, msgF, detF, dir); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void StartImg2Pdf(string dir)
        {
            var files = new List<string>();
            foreach (var it in _imgs) files.Add(it.Path);
            if (files.Count == 0) { Toast("先添加图片"); return; }
            string paper = _paper.SelectedItem;
            string paperKey = paper.StartsWith("A5") ? "a5" : (paper.StartsWith("A4") ? "a4" : "raw");
            string orient = _orient.SelectedItem;
            string orientKey = orient == "横向" ? "landscape" : (orient == "纵向" ? "portrait" : "auto");
            double margin = 10;
            double.TryParse((_margin.Text ?? "").Trim(), out margin);
            if (margin < 0) margin = 0;
            if (margin > 100) margin = 100;
            string outPath = UniqueOut(dir, SafeName(_iName.Text, "图片合集.pdf"), files);
            string fileName = Path.GetFileName(outPath);
            BeginBusy("正在生成 PDF…");
            var sw = Stopwatch.StartNew();
            var th = new Thread(delegate()
            {
                bool ok = false;
                string msg = "", detail = "";
                try
                {
                    long bytes;
                    int pages = PdfOps.ImagesToPdf(files, outPath, paperKey, orientKey, margin, out bytes);
                    sw.Stop();
                    ok = true;
                    msg = "生成完成 · " + fileName + "（" + pages + " 页）";
                    detail = "输出到 " + dir + " · 共 " + FmtBytes(bytes) + " · 用时 " + Sec(sw.Elapsed.TotalSeconds);
                }
                catch (Exception ex)
                {
                    msg = "生成失败";
                    detail = ex.Message;
                }
                bool okF = ok; string msgF = msg, detF = detail;
                try { Dispatcher.BeginInvoke(new Action(delegate { Finish(okF, msgF, detF, dir); })); } catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        // ================= 旋转 =================
        void ApplyRot(int delta)
        {
            var pdf = SelPdf;
            if (pdf == null || _busy || pdf.HasErr) return;
            var sel = SelectedPages(pdf);
            if (sel.Count == 0)
            {
                for (int i = 0; i < pdf.Pages.Count; i++) sel.Add(i + 1);
            }
            foreach (int pn in sel)
            {
                var pm = pdf.Pages[pn - 1];
                pm.AddRot = ((pm.AddRot + delta) % 360 + 360) % 360;
            }
            _lastOutDir = null;
            RenderPreview();
            UpdateInfo();
            UpdateActions();
        }

        void ResetRot()
        {
            var pdf = SelPdf;
            if (pdf == null || _busy) return;
            foreach (var pm in pdf.Pages) pm.AddRot = 0;
            _lastOutDir = null;
            RenderPreview();
            UpdateInfo();
            UpdateActions();
        }

        // ================= 小工具 =================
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

        static string FmtBytes(long n)
        {
            if (n >= 1048576) return (n / 1048576.0).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
            if (n >= 1024) return Math.Round(n / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
            return n + " B";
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
