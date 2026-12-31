using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using WPath = System.Windows.Shapes.Path;
using System.Windows.Threading;

namespace CommTool
{
    /// <summary>
    /// 图片转文字：粘截图或拖图片进来，调系统自带 OCR 识别，结果可直接复制。
    /// 左侧看原图，右侧看文字，中间靠「重新识别 / 整理方式」控制。
    /// </summary>
    public class OcrPage : Grid
    {
        // 左：图片
        Image _img;
        ScrollViewer _sv;
        FrameworkElement _empty;
        Border _stage, _busyMask;
        TextBlock _imgName, _imgSize, _zoom;

        // 右：结果
        TextBox _out;
        SelectBox _selLang, _selMode;
        Border _notice, _badge;
        TextBlock _badgeTxt, _noticeTxt;
        TextBlock _mTime, _mChars, _mLines, _mEngine;
        CheckBox _chkCjk, _chkHalf;

        // 状态栏
        Ellipse _dot;
        TextBlock _stMsg, _stDetail;

        readonly List<string> _langTags = new List<string>();
        BitmapSource _src;
        string _srcName = "";
        string _srcInfo = "";
        bool _busy, _init, _fit = true;
        int _lastMs;

        public OcrPage()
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

            PreviewKeyDown += OnKey;
            Loaded += OnLoaded;
        }

        // ================= 标题 =================
        FrameworkElement BuildTitle()
        {
            var chip = Ui.Chip("系统 OCR · 离线 · 不联网");
            var demo = Ui.Btn("示例", delegate { LoadSample(); });
            var clear = Ui.Btn("清空", delegate { ClearAll(); });
            demo.Style = Ui.BtnStyle(false, true);
            clear.Style = Ui.BtnStyle(false, true);

            var right = Ui.Row(6, demo, clear);
            right.VerticalAlignment = VerticalAlignment.Center;
            return Ui.Bar(Ui.Row(9, Ui.Txt("图片转文字", 15, false, true, false), chip), right);
        }

        // ================= 主体 =================
        FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(500) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var left = BuildLeft();
            g.Children.Add(left);

            var right = BuildRight();
            right.Margin = new Thickness(10, 0, 0, 0);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        FrameworkElement BuildLeft()
        {
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var t = Ui.Txt("图片", 12.5, false, true, false);
            t.Margin = new Thickness(0, 0, 8, 0);
            head.Children.Add(t);

            _imgName = Ui.Muted("未载入", 10.5);
            Grid.SetColumn(_imgName, 1);
            head.Children.Add(_imgName);

            var bPaste = Mini("粘贴", delegate { PasteImage(); });
            var bOpen = Mini("打开", delegate { OpenFile(); });
            var btnRow = Ui.Row(6, bPaste, bOpen);
            Grid.SetColumn(btnRow, 3);
            head.Children.Add(btnRow);
            head.Margin = new Thickness(0, 0, 0, 8);

            // 图片区
            _img = new Image { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
            RenderOptions.SetBitmapScalingMode(_img, BitmapScalingMode.HighQuality);

            _sv = new ScrollViewer
            {
                Content = _img,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(10)
            };

            _empty = BuildEmpty();
            _busyMask = BuildBusy();

            var layer = new Grid();
            layer.Children.Add(_sv);
            layer.Children.Add(_empty);
            layer.Children.Add(_busyMask);

            _stage = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = layer };
            Ui.Res(_stage, Border.BackgroundProperty, Theme.KSurface2);
            Ui.Res(_stage, Border.BorderBrushProperty, Theme.KLine);
            _stage.AllowDrop = true;
            _stage.DragOver += OnDragOver;
            _stage.DragLeave += delegate { Ui.Res(_stage, Border.BorderBrushProperty, Theme.KLine); };
            _stage.Drop += OnDrop;

            // 底部信息条
            _imgSize = Ui.Muted("", 10.5);
            _zoom = new TextBlock { Text = "", FontSize = 10, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(_zoom, TextBlock.ForegroundProperty, Theme.KAccent);
            _zoom.MouseLeftButtonUp += delegate { ToggleZoom(); };
            var zoomBox = new Border
            {
                CornerRadius = new CornerRadius(20),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 0, 8, 0),
                Height = 18,
                Child = _zoom,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            Ui.Res(zoomBox, Border.BackgroundProperty, Theme.KAccentSoft);
            Ui.Res(zoomBox, Border.BorderBrushProperty, Theme.KAccentLine);
            _zoomBox = zoomBox;

            var info = new DockPanel { LastChildFill = false, Margin = new Thickness(2, 8, 2, 0) };
            DockPanel.SetDock(zoomBox, Dock.Right);
            info.Children.Add(zoomBox);
            info.Children.Add(_imgSize);

            var sp = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(head, Dock.Top);
            sp.Children.Add(head);
            DockPanel.SetDock(info, Dock.Bottom);
            sp.Children.Add(info);
            sp.Children.Add(_stage);

            return Ui.Panel(sp, 10);
        }

        Border _zoomBox;

        FrameworkElement BuildEmpty()
        {
            var icon = new Border
            {
                Width = 60,
                Height = 60,
                CornerRadius = new CornerRadius(16),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Ui.Res(icon, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(icon, Border.BorderBrushProperty, Theme.KLine);
            icon.Child = new WPath
            {
                Data = Geometry.Parse("M 3 4 L 21 4 L 21 19 L 3 19 Z M 8.5 9 A 1.5 1.5 0 1 0 8.5 12 A 1.5 1.5 0 1 0 8.5 9 M 21 15 L 16 10.5 L 7 19"),
                StrokeThickness = 1.4,
                Width = 24,
                Height = 22,
                Stretch = Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var path = (WPath)icon.Child;
            Ui.Res(path, Shape.StrokeProperty, Theme.KMuted);

            var t1 = Ui.Txt("按 Ctrl + V 粘贴截图", 13, false, true, false);
            t1.HorizontalAlignment = HorizontalAlignment.Center;
            var t2 = Ui.Txt("也可以把图片文件拖到这里，或点上面的「打开」\n截图工具截完直接粘，不用先存成文件", 11.5, true, false, false);
            t2.HorizontalAlignment = HorizontalAlignment.Center;
            t2.TextAlignment = TextAlignment.Center;
            t2.LineHeight = 21;

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(icon);
            t1.Margin = new Thickness(0, 12, 0, 4);
            sp.Children.Add(t1);
            sp.Children.Add(t2);
            return sp;
        }

        Border BuildBusy()
        {
            var bar = new ProgressBar { IsIndeterminate = true, Height = 3, Width = 180, Margin = new Thickness(0, 10, 0, 0) };
            Ui.Res(bar, ProgressBar.ForegroundProperty, Theme.KAccent);
            Ui.Res(bar, ProgressBar.BackgroundProperty, Theme.KLine);
            Ui.Res(bar, ProgressBar.BorderBrushProperty, Theme.KLine);

            var t = Ui.Txt("正在识别…", 12, false, true, false);
            t.HorizontalAlignment = HorizontalAlignment.Center;

            var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            sp.Children.Add(t);
            sp.Children.Add(bar);

            var b = new Border { Child = sp, Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(8) };
            Ui.Res(b, Border.BackgroundProperty, Theme.KSurface);
            b.Opacity = 0.94;
            return b;
        }

        FrameworkElement BuildRight()
        {
            var head = new Grid();
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition());
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var t = Ui.Txt("识别结果", 12.5, false, true, false);
            t.Margin = new Thickness(0, 0, 8, 0);
            head.Children.Add(t);

            _selLang = new SelectBox(new string[] { "自动（系统默认）" }, "自动（系统默认）");
            _selLang.Width = 140;
            _selLang.Changed += delegate(string s) { OnLangChanged(); };
            Grid.SetColumn(_selLang, 2);
            _selLang.Margin = new Thickness(0, 0, 6, 0);
            head.Children.Add(_selLang);

            _selMode = new SelectBox(new string[] { "按行", "整段", "去空行" }, ModeName(Cfg.S.Ocr.Mode));
            _selMode.Width = 88;
            _selMode.Changed += delegate(string s) { ApplyMode(); };
            Grid.SetColumn(_selMode, 3);
            _selMode.Margin = new Thickness(0, 0, 6, 0);
            head.Children.Add(_selMode);

            var again = Mini("重新识别", delegate { Recognize(); });
            Grid.SetColumn(again, 4);
            again.Margin = new Thickness(0, 0, 6, 0);
            head.Children.Add(again);

            var copy = Mini("复制", delegate { CopyOut(); });
            Grid.SetColumn(copy, 5);
            head.Children.Add(copy);
            head.Margin = new Thickness(0, 0, 0, 8);

            // 提示条
            _noticeTxt = Ui.Txt("", 11, false, false, false);
            _noticeTxt.TextWrapping = TextWrapping.Wrap;
            var nk = new Border
            {
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(5, 0, 5, 0),
                Height = 16,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "提示", FontSize = 10, FontWeight = FontWeights.Bold }
            };
            Ui.Res(nk, Border.BackgroundProperty, Theme.KWarn);
            nk.Margin = new Thickness(0, 0, 6, 0);
            var nkt = nk.Child as TextBlock;
            if (nkt != null) nkt.Foreground = Brushes.White;

            var ndp = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(nk, Dock.Left);
            ndp.Children.Add(nk);
            ndp.Children.Add(_noticeTxt);

            _notice = new Border
            {
                Padding = new Thickness(10, 6, 10, 6),
                Child = ndp,
                Visibility = Visibility.Collapsed,
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            Ui.Res(_notice, Border.BackgroundProperty, Theme.KWarnSoft);
            Ui.Res(_notice, Border.BorderBrushProperty, Theme.KWarn);

            // 状态行
            _badgeTxt = Ui.Txt("就绪", 11.5, false, true, true);
            _badge = new Border
            {
                CornerRadius = new CornerRadius(20),
                Padding = new Thickness(9, 2, 9, 2),
                Child = _badgeTxt,
                VerticalAlignment = VerticalAlignment.Center
            };
            SetBadge("就绪", 0);

            _mTime = Ui.Muted("耗时 —", 11);
            _mChars = Ui.Muted("字符 —", 11);
            _mLines = Ui.Muted("行 —", 11);
            _mEngine = Ui.Muted("", 11);

            _chkCjk = Ui.Chk("合并中文", Cfg.S.Ocr.MergeCjk, delegate(bool on) { Cfg.S.Ocr.MergeCjk = on; Save(); ApplyMode(); });
            _chkHalf = Ui.Chk("全角转半角", Cfg.S.Ocr.HalfWidth, delegate(bool on) { Cfg.S.Ocr.HalfWidth = on; Save(); ApplyMode(); });
            _chkCjk.FontSize = 11;
            _chkHalf.FontSize = 11;

            var resRow = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 6) };
            var rightSide = Ui.Row(12, _chkCjk, _chkHalf);
            DockPanel.SetDock(rightSide, Dock.Right);
            resRow.Children.Add(rightSide);

            var leftSide = Ui.Row(10, _badge, Sep(), _mTime, Sep(), _mChars, Sep(), _mLines);
            resRow.Children.Add(leftSide);

            // 结果文本
            _out = Ui.Area("", true);
            _out.FontSize = 13;
            _out.TextWrapping = TextWrapping.NoWrap;
            _out.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            _out.BorderThickness = new Thickness(0);
            _out.Background = Brushes.Transparent;
            _out.Padding = new Thickness(2, 4, 2, 4);
            _out.AcceptsReturn = true;
            _out.TextChanged += delegate { CountOut(); };

            var sp = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(head, Dock.Top);
            sp.Children.Add(head);
            DockPanel.SetDock(_notice, Dock.Top);
            sp.Children.Add(_notice);
            DockPanel.SetDock(resRow, Dock.Top);
            sp.Children.Add(resRow);
            sp.Children.Add(_out);

            return Ui.Panel(sp, 10);
        }

        FrameworkElement Sep()
        {
            var b = new Border { Width = 1, Height = 11, Margin = new Thickness(0, 0, 10, 0) };
            Ui.Res(b, Border.BackgroundProperty, Theme.KLine);
            b.VerticalAlignment = VerticalAlignment.Center;
            return b;
        }

        Button Mini(string text, RoutedEventHandler click)
        {
            var b = Ui.Btn(text, click);
            b.Style = Ui.BtnStyle(false, true);
            return b;
        }

        FrameworkElement BuildStatus()
        {
            _dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);

            _stMsg = Ui.Txt("就绪", 11.5, false, true, false);
            _stDetail = Ui.Muted("按 Ctrl+V 粘贴截图，或把图片拖进来", 11.5);
            _stDetail.Margin = new Thickness(8, 0, 0, 0);
            _stDetail.TextTrimming = TextTrimming.CharacterEllipsis;

            var hint = Ui.Muted("Ctrl+Enter 重新识别", 10.5);

            var dp = new DockPanel { LastChildFill = true };
            var left = Ui.Row(0, _dot, _stMsg);
            DockPanel.SetDock(left, Dock.Left);
            dp.Children.Add(left);
            DockPanel.SetDock(hint, Dock.Right);
            dp.Children.Add(hint);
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
            _statusBox = b;
            return b;
        }

        Border _statusBox;

        // ================= 生命周期 =================
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_init) return;
            _init = true;
            var th = new Thread(delegate()
            {
                string err;
                string[] langs = OcrApi.Languages(out err);
                Dispatcher.BeginInvoke(new Action(delegate { OnLangs(langs, err); }));
            });
            th.IsBackground = true;
            th.Start();
        }

        void OnLangs(string[] langs, string err)
        {
            _selLang.ClearItems();
            _langTags.Clear();
            _selLang.AddItem("自动（系统默认）");
            _langTags.Add("");

            foreach (string tag in langs)
            {
                _selLang.AddItem(LangName(tag) + "  " + tag);
                _langTags.Add(tag);
            }

            string want = Cfg.S.Ocr.Lang;
            int idx = want == null ? 0 : _langTags.IndexOf(want);
            if (idx < 0) idx = 0;
            _selLang.SelectedIndex = idx;

            if (!string.IsNullOrEmpty(err) && langs.Length == 0)
            {
                ShowNotice(err + "。到「设置 → 时间和语言 → 语言」里补装中文的可选功能即可。");
                SetStat("bad", "系统 OCR 不可用", err);
            }
            else
            {
                SetStat("", "就绪", "系统识别语言：" + string.Join("、", langs));
            }
        }

        static string LangName(string tag)
        {
            if (tag == null) return "";
            if (tag.StartsWith("zh-Hans")) return "简体中文";
            if (tag.StartsWith("zh-Hant")) return "繁體中文";
            if (tag.StartsWith("en")) return "English";
            if (tag.StartsWith("ja")) return "日本語";
            if (tag.StartsWith("ko")) return "한국어";
            return tag;
        }

        string LangTag()
        {
            int i = _selLang.SelectedIndex;
            return (i >= 0 && i < _langTags.Count) ? _langTags[i] : "";
        }

        // ================= 图片 =================
        void LoadImage(BitmapSource src, string name, string info)
        {
            if (src == null) return;
            try { if (src.CanFreeze) src.Freeze(); } catch { }

            _src = src;
            _srcName = name;
            _srcInfo = info;
            _img.Source = src;
            _empty.Visibility = Visibility.Collapsed;
            _imgName.Text = name;
            _imgSize.Text = info;
            _zoomBox.Visibility = Visibility.Visible;
            _fit = true;
            ApplyZoom();
            _out.Text = "";
            _lastMs = 0;
            SetBadge("待识别", 0);
            UpdateMetrics(null);
        }

        void ApplyZoom()
        {
            if (_src == null) { _zoom.Text = ""; return; }
            if (_fit)
            {
                double room = Math.Max(120, _stage.ActualWidth - 24);
                _img.Width = Math.Min(_src.PixelWidth, room);
                _img.Stretch = Stretch.Uniform;
            }
            else
            {
                _img.Width = _src.PixelWidth;
                _img.Stretch = Stretch.Fill;
            }
            double shown = _img.Width;
            _zoom.Text = (_fit ? "适应 " : "原始 ") + (int)Math.Round(shown / Math.Max(1, _src.PixelWidth) * 100) + "%";
        }

        void ToggleZoom()
        {
            if (_src == null) return;
            _fit = !_fit;
            ApplyZoom();
        }

        void ClearAll()
        {
            _src = null;
            _img.Source = null;
            _empty.Visibility = Visibility.Visible;
            _imgName.Text = "未载入";
            _imgSize.Text = "";
            _zoomBox.Visibility = Visibility.Collapsed;
            _out.Text = "";
            _lastMs = 0;
            SetBadge("就绪", 0);
            UpdateMetrics(null);
            HideNotice();
            SetStat("", "就绪", "按 Ctrl+V 粘贴截图，或把图片拖进来");
        }

        void LoadSample()
        {
            LoadImage(MakeSample(), "示例日志.png", "880 × 300");
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { Recognize(); }));
        }

        void PasteImage()
        {
            try
            {
                if (Clipboard.ContainsImage())
                {
                    var src = Clipboard.GetImage();
                    if (src != null) { LoadImage(src, "剪贴板图片", src.PixelWidth + " × " + src.PixelHeight); Recognize(); return; }
                }
                if (Clipboard.ContainsFileDropList())
                {
                    foreach (string f in Clipboard.GetFileDropList())
                        if (LoadFile(f)) { Recognize(); return; }
                }
                Toast("剪贴板里没有图片");
            }
            catch (Exception ex) { Toast("读取剪贴板失败：" + ex.Message); }
        }

        void OpenFile()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "选择图片",
                Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|所有文件|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            if (LoadFile(dlg.FileName)) Recognize();
        }

        bool LoadFile(string path)
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.UriSource = new Uri(path, UriKind.Absolute);
                bi.EndInit();
                bi.Freeze();

                string info = bi.PixelWidth + " × " + bi.PixelHeight;
                try
                {
                    var fi = new FileInfo(path);
                    info += " · " + Math.Max(1, (long)fi.Length / 1024) + " KB";
                }
                catch { }
                LoadImage(bi, System.IO.Path.GetFileName(path), info);
                return true;
            }
            catch (Exception ex)
            {
                Toast("打不开这张图：" + ex.Message);
                return false;
            }
        }

        void OnDragOver(object sender, DragEventArgs e)
        {
            e.Effects = (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop)) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
            Ui.Res(_stage, Border.BorderBrushProperty, Theme.KAccent);
        }

        void OnDrop(object sender, DragEventArgs e)
        {
            Ui.Res(_stage, Border.BorderBrushProperty, Theme.KLine);
            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0) return;
            if (LoadFile(files[0])) Recognize();
        }

        // ================= 识别 =================
        void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.V && Keyboard.Modifiers == ModifierKeys.Control)
            {
                if (Clipboard.ContainsImage())
                {
                    e.Handled = true;
                    PasteImage();
                }
                return;
            }
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                e.Handled = true;
                Recognize();
            }
        }

        void Recognize()
        {
            if (_busy) return;
            if (_src == null) { Toast("先粘贴一张图片"); return; }

            _busy = true;
            _busyMask.Visibility = Visibility.Visible;
            SetBadge("识别中", 0);
            SetStat("busy", "正在识别…", "系统 OCR · 首次调用需要加载语言模型");
            _out.Text = "";

            BitmapSource src = _src;
            string lang = LangTag();
            string langName = LangName(lang);

            var th = new Thread(delegate()
            {
                OcrOutcome r;
                try { r = OcrApi.Recognize(src, lang, 60000); }
                catch (Exception ex) { r = new OcrOutcome(); r.Error = ex.Message; }
                try
                {
                    Dispatcher.BeginInvoke(new Action(delegate { OnDone(r, langName); }));
                }
                catch { }
            });
            th.IsBackground = true;
            th.Start();
        }

        void OnDone(OcrOutcome r, string langName)
        {
            _busy = false;
            _busyMask.Visibility = Visibility.Collapsed;

            if (!r.Ok)
            {
                SetBadge("失败", 2);
                SetStat("bad", "识别失败", r.Error);
                if (r.Error != null && r.Error.IndexOf("language pack", StringComparison.OrdinalIgnoreCase) >= 0)
                    ShowNotice("系统没有装「" + langName + "」的识别语言包，换个语言或到系统设置里补装。");
                return;
            }

            _lastMs = r.Ms;
            _rawLines = r.Lines;
            ApplyMode();
            UpdateMetrics(r);

            int chars = CountChars(_out.Text);
            int lines = _out.Text.Length == 0 ? 0 : _out.Text.Split('\n').Length;

            SetBadge("完成", 1);
            SetStat("ok", "识别完成", lines + " 行 / " + chars + " 字符，用时 " + FmtMs(r.Ms) + "；结果可以直接全选复制");
        }

        List<OcrLine> _rawLines;

        void ApplyMode()
        {
            if (_rawLines == null) return;
            Cfg.S.Ocr.Mode = ModeKey(_selMode.SelectedItem);
            Save();

            string text = OcrApi.BuildText(_rawLines, _chkCjk.IsChecked == true, _chkHalf.IsChecked == true);
            string mode = Cfg.S.Ocr.Mode;

            if (mode == "para")
            {
                var parts = new List<string>();
                foreach (string l in text.Split('\n')) if (l.Trim().Length > 0) parts.Add(l.Trim());
                text = string.Join(" ", parts.ToArray());
                _out.TextWrapping = TextWrapping.Wrap;
                _out.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            }
            else if (mode == "trim")
            {
                var parts = new List<string>();
                foreach (string l in text.Split('\n')) if (l.Trim().Length > 0) parts.Add(l.TrimEnd());
                text = string.Join("\n", parts.ToArray());
                _out.TextWrapping = TextWrapping.NoWrap;
                _out.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            else
            {
                _out.TextWrapping = TextWrapping.NoWrap;
                _out.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            }

            _out.Text = text;
        }

        static string ModeKey(string name)
        {
            if (name == "整段") return "para";
            if (name == "去空行") return "trim";
            return "line";
        }

        static string ModeName(string key)
        {
            if (key == "para") return "整段";
            if (key == "trim") return "去空行";
            return "按行";
        }

        void UpdateMetrics(OcrOutcome r)
        {
            _mTime.Text = "耗时 " + (r == null ? "—" : FmtMs(r.Ms));
            string engine = (r == null || string.IsNullOrEmpty(r.Lang)) ? "" : "Windows OCR · " + r.Lang;
            _badge.ToolTip = engine.Length > 0 ? engine : null;
            _mEngine.Text = engine;
            CountOut();
        }

        void CountOut()
        {
            string v = _out.Text ?? "";
            int chars = CountChars(v);
            _mChars.Text = "字符 " + (v.Length == 0 ? "—" : chars.ToString());
            _mLines.Text = "行 " + (v.Length == 0 ? "—" : (v.Split('\n').Length).ToString());
        }

        static int CountChars(string s)
        {
            int n = 0;
            foreach (char c in s) if (!char.IsWhiteSpace(c)) n++;
            return n;
        }

        static string FmtMs(int ms)
        {
            if (ms <= 0) return "—";
            return ms < 1000 ? ms + " ms" : (ms / 1000.0).ToString("0.00", CultureInfo.InvariantCulture) + " s";
        }

        void CopyOut()
        {
            if (string.IsNullOrEmpty(_out.Text)) { Toast("还没有识别结果"); return; }
            try
            {
                Clipboard.SetText(_out.Text);
                Toast("已复制 " + _out.Text.Length + " 个字符");
            }
            catch (Exception ex) { Toast("复制失败：" + ex.Message); }
        }

        void Save()
        {
            // 语言列表还没探测回来时别写，否则会把用户上次选的清空
            if (_langTags.Count > 1) Cfg.S.Ocr.Lang = LangTag();
            Cfg.S.Ocr.Mode = ModeKey(_selMode.SelectedItem);
            Cfg.Save();
        }

        void OnLangChanged()
        {
            Cfg.S.Ocr.Lang = LangTag();
            Save();
            HideNotice();
            if (_rawLines != null) Toast("语言改了，点「重新识别」生效");
        }

        // ================= 小工具 =================
        void SetBadge(string text, int kind)
        {
            _badgeTxt.Text = text;
            if (kind == 1)
            {
                Ui.Res(_badge, Border.BackgroundProperty, Theme.KOkSoft);
                Ui.Res(_badgeTxt, TextBlock.ForegroundProperty, Theme.KOk);
            }
            else if (kind == 2)
            {
                Ui.Res(_badge, Border.BackgroundProperty, Theme.KWarnSoft);
                Ui.Res(_badgeTxt, TextBlock.ForegroundProperty, Theme.KWarn);
            }
            else
            {
                Ui.Res(_badge, Border.BackgroundProperty, Theme.KSurface2);
                Ui.Res(_badgeTxt, TextBlock.ForegroundProperty, Theme.KMuted);
            }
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

        void ShowNotice(string text)
        {
            _noticeTxt.Text = text;
            _notice.Visibility = Visibility.Visible;
        }

        void HideNotice()
        {
            _notice.Visibility = Visibility.Collapsed;
        }

        void Toast(string text)
        {
            _stDetail.Text = text;
        }

        // ================= 示例图 =================
        static BitmapSource MakeSample()
        {
            const int W = 880, H = 300;
            var dv = new DrawingVisual();
            using (DrawingContext dc = dv.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, W, H));
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xEE, 0xF2, 0xF7)), null, new Rect(0, 0, W, 34));

                DrawText(dc, "Labcom 仪器通讯日志 — COM3 · 9600,n,8,1", 14, 14, 16, Brushes.Black, true);
                DrawText(dc, "已连接", 790, 14, 13, new SolidColorBrush(Color.FromRgb(0x16, 0xA3, 0x4A)), false);

                string[] rows = new string[]
                {
                    "15:42:18  [COM3] 发送 -> 0B 31 30 30 31 0D",
                    "15:42:18  [COM3] 接收 <- 06 31 30 30 31 30 32 0D",
                    "15:42:19  [COM3] 超时 3000ms，样本号 1001 重发第 1 次",
                    "15:42:20  [COM3] 接收 <- 06 31 30 30 31 30 32 0D",
                    "15:42:20  [COM3] 解析失败：结果字段数量为 0，请检查结果转换配置"
                };
                int y = 62;
                foreach (string r in rows)
                {
                    DrawText(dc, r, 22, y, 15, new SolidColorBrush(Color.FromRgb(0x1E, 0x29, 0x3B)), false);
                    y += 30;
                }

                DrawText(dc, "收 1,284 帧   发 1,284 帧   超时 3   错误 1", 22, 262, 13,
                    new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)), false);
            }

            var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        static void DrawText(DrawingContext dc, string s, double x, double y, double size, Brush brush, bool bold)
        {
            var ft = new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Microsoft YaHei"), FontStyles.Normal,
                             bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal),
                size, brush);
            dc.DrawText(ft, new Point(x, y));
        }
    }
}
