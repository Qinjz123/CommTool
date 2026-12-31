using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CommTool
{
    /// <summary>
    /// JSON 工具：校验（精确到行列）、格式化 / 压缩、右侧树形查看，树里可搜索。
    /// 解析器自己写（JsonParser），所以报错能说清楚“第几行第几列、这里应该是什么”。
    /// </summary>
    public class JsonPage : Grid
    {
        const string Sample =
            "{\n" +
            "  \"code\": 0,\n" +
            "  \"msg\": \"成功\",\n" +
            "  \"data\": {\n" +
            "    \"barcode\": \"20261202001\",\n" +
            "    \"patient\": {\n" +
            "      \"name\": \"张三\",\n" +
            "      \"sex\": \"男\",\n" +
            "      \"age\": 42\n" +
            "    },\n" +
            "    \"results\": [\n" +
            "      {\n" +
            "        \"item\": \"WBC\",\n" +
            "        \"value\": 6.32,\n" +
            "        \"unit\": \"10^9/L\",\n" +
            "        \"flag\": \"N\"\n" +
            "      },\n" +
            "      {\n" +
            "        \"item\": \"HGB\",\n" +
            "        \"value\": 138,\n" +
            "        \"unit\": \"g/L\",\n" +
            "        \"flag\": \"L\"\n" +
            "      }\n" +
            "    ],\n" +
            "    \"extra\": null,\n" +
            "    \"ok\": true\n" +
            "  }\n" +
            "}";

        TextBox _src;
        Canvas _gutter, _overlay;
        StackPanel _treeHost;
        TextBox _search;
        TextBlock _sizeTxt, _stSize, _treeStat, _pathTxt, _stMsg, _stDetail;
        Ellipse _dot;

        JsonNode _root;
        int _indent = 2;
        int _errLine;
        string _query = "";
        string _entityLang = "C#";

        readonly Dictionary<JsonNode, Border> _rowOf = new Dictionary<JsonNode, Border>();
        readonly Dictionary<JsonNode, StackPanel> _kidsOf = new Dictionary<JsonNode, StackPanel>();
        readonly Dictionary<JsonNode, Path> _arrowOf = new Dictionary<JsonNode, Path>();
        readonly Dictionary<JsonNode, JsonNode> _parentOf = new Dictionary<JsonNode, JsonNode>();
        readonly HashSet<JsonNode> _open = new HashSet<JsonNode>();
        readonly HashSet<JsonNode> _hit = new HashSet<JsonNode>();
        JsonNode _sel;

        DispatcherTimer _checkTimer, _searchTimer;
        bool _silent;

        public JsonPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            _indent = Cfg.S.Json != null && Cfg.S.Json.Indent > 0 ? Cfg.S.Json.Indent : 2;
            _entityLang = Cfg.S.Json != null && Cfg.S.Json.EntityLang == "Java" ? "Java" : "C#";

            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Children.Add(BuildToolbar());

            var body = BuildBody();
            body.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(body, 1);
            Children.Add(body);

            var st = BuildStatus();
            st.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(st, 2);
            Children.Add(st);

            _checkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
            _checkTimer.Tick += (s, e) => { _checkTimer.Stop(); if (!_silent) Validate(false); };

            _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            _searchTimer.Tick += (s, e) => { _searchTimer.Stop(); DoSearch(_search.Text); };

            Loaded += (s, e) =>
            {
                string t = Cfg.S.Json.Text;
                _silent = true;
                _src.Text = string.IsNullOrEmpty(t) ? Sample : t;
                _silent = false;
                UpdateSize();
                Validate(false);
                LayoutDecor();
            };
        }

        // ================= 界面 =================
        FrameworkElement BuildToolbar()
        {
            var left = Ui.Row(6,
                Ui.Btn("校验", true, false, (s, e) => Validate(true)),
                Ui.Btn("格式化", false, false, (s, e) => FormatText(false)),
                Ui.Btn("压缩", false, false, (s, e) => FormatText(true)),
                Ui.Btn("示例", false, false, (s, e) => { _src.Text = Sample; Validate(true); }),
                Ui.Btn("清空", false, false, (s, e) => ClearAll()),
                Ui.Btn("复制", false, false, (s, e) => Copy(_src.Text, "已复制源文本")),
                Ui.Btn("生成实体", true, false, (s, e) => GenerateEntity()));

            var right = Ui.Row(6,
                Ui.Muted("缩进", 11),
                Ui.Combo(new string[] { "2 空格", "4 空格", "Tab" }, IndentText(_indent), 96, OnIndent),
                Ui.Muted("实体", 11),
                Ui.Combo(new string[] { "C#", "Java" }, _entityLang, 72, OnEntityLang));

            return Ui.Panel(Ui.Bar(left, right), 10);
        }

        static string IndentText(int n)
        {
            if (n == 4) return "4 空格";
            if (n == 1) return "Tab";
            return "2 空格";
        }

        void OnIndent(string s)
        {
            _indent = s.StartsWith("4") ? 4 : s.StartsWith("T") ? 1 : 2;
            Cfg.S.Json.Indent = _indent;
            if (!string.IsNullOrEmpty(_src.Text.Trim())) FormatText(false);
        }

        void OnEntityLang(string s)
        {
            _entityLang = s == "Java" ? "Java" : "C#";
            Cfg.S.Json.EntityLang = _entityLang;
            Cfg.Save();
        }

        FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var left = BuildLeft();
            left.Margin = new Thickness(0, 0, 10, 0);
            g.Children.Add(left);

            var right = BuildRight();
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        FrameworkElement BuildLeft()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            _sizeTxt = Ui.Muted("0 行 · 0 字符", 10.5);
            var head = Ui.Bar(Ui.Row(8, Ui.Txt("源文本", 12.5, false, true, false), _sizeTxt), null);
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            var ed = BuildEditor();
            Grid.SetRow(ed, 1);
            g.Children.Add(ed);

            return Ui.Panel(g, 12);
        }

        FrameworkElement BuildEditor()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            _gutter = new Canvas { ClipToBounds = true, Background = Brushes.Transparent };
            var gb = new Border { CornerRadius = new CornerRadius(8, 0, 0, 8), Child = _gutter };
            Ui.Res(gb, Border.BackgroundProperty, Theme.KSurface2);
            g.Children.Add(gb);

            _overlay = new Canvas { ClipToBounds = true, IsHitTestVisible = false };

            _src = new TextBox
            {
                AcceptsReturn = true,
                AcceptsTab = true,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontFamily = Ui.Mono,
                FontSize = 12.5,
                Padding = new Thickness(8, 6, 8, 6),
                VerticalContentAlignment = VerticalAlignment.Top,
                HorizontalContentAlignment = HorizontalAlignment.Left
            };
            SpellCheck.SetIsEnabled(_src, false);
            Ui.Res(_src, Control.ForegroundProperty, Theme.KText);
            _src.SetResourceReference(TextBoxBase.CaretBrushProperty, Theme.KAccent);
            _src.SetResourceReference(TextBoxBase.SelectionBrushProperty, Theme.KAccent);
            _src.SetValue(TextBoxBase.SelectionOpacityProperty, 0.28);

            _src.TextChanged += (s, e) =>
            {
                UpdateSize();
                LayoutDecor();
                if (_silent) return;
                _checkTimer.Stop();
                _checkTimer.Start();
            };
            _src.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => LayoutDecor()));
            _src.SizeChanged += (s, e) => LayoutDecor();
            _src.PreviewKeyDown += OnEditorKey;

            var cell = new Grid();
            cell.Children.Add(_overlay);
            cell.Children.Add(_src);
            Grid.SetColumn(cell, 1);
            g.Children.Add(cell);

            var box = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = g,
                MinHeight = 160
            };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            return box;
        }

        void OnEditorKey(object s, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
            {
                Validate(true);
                e.Handled = true;
            }
            else if (e.Key == Key.F && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
            {
                FormatText(false);
                e.Handled = true;
            }
            else if (e.Key == Key.Tab)
            {
                int p = _src.SelectionStart;
                _src.Text = _src.Text.Insert(p, "  ");
                _src.SelectionStart = p + 2;
                e.Handled = true;
            }
        }

        FrameworkElement BuildRight()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _treeStat = Ui.Muted("—", 10.5);
            _search = Ui.Input("", 118, false);
            _search.Padding = new Thickness(8, 0, 8, 0);
            _search.TextChanged += (s, e) => { _searchTimer.Stop(); _searchTimer.Start(); };
            _search.KeyDown += (s, e) => { if (e.Key == Key.Enter) { _searchTimer.Stop(); DoSearch(_search.Text); } };

            var head = Ui.Bar(
                Ui.Row(8, Ui.Txt("结构", 12.5, false, true, false), _treeStat),
                Ui.Row(6, _search,
                    Ui.Btn("展开全部", false, true, (s, e) => ExpandAll(true)),
                    Ui.Btn("折叠全部", false, true, (s, e) => ExpandAll(false))));
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            _treeHost = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            var treeScroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _treeHost,
                Padding = new Thickness(0),
                Focusable = false
            };
            Grid.SetRow(treeScroll, 1);
            g.Children.Add(treeScroll);

            _pathTxt = Ui.Txt("—", 11, true, false, true);
            var foot = Ui.Bar(
                Ui.Row(6, Ui.Muted("路径", 10.5), _pathTxt),
                Ui.Btn("复制路径", false, true, (s, e) => CopyPath()));
            foot.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(foot, 2);
            g.Children.Add(foot);

            return Ui.Panel(g, 12);
        }

        FrameworkElement BuildStatus()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);
            _stMsg = Ui.Txt("等待输入", 11.5, false, true, false);
            g.Children.Add(Ui.Row(0, _dot, _stMsg));

            _stDetail = Ui.Muted("", 11.5);
            _stDetail.Margin = new Thickness(10, 0, 10, 0);
            _stDetail.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_stDetail, 1);
            g.Children.Add(_stDetail);

            _stSize = Ui.Muted("", 10.5);
            var right = Ui.Row(12, _stSize, Ui.Muted("Ctrl+Enter 校验 · Ctrl+Shift+F 格式化", 10.5));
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

        // ================= 编辑器装饰 =================
        void UpdateSize()
        {
            if (_sizeTxt == null) return;
            int lines = _src.Text.Length == 0 ? 0 : _src.Text.Split('\n').Length;
            string s = lines + " 行 · " + _src.Text.Length + " 字符";
            _sizeTxt.Text = s;
            if (_stSize != null) _stSize.Text = s;
        }

        double MeasureLine()
        {
            var ft = new FormattedText("汉Ag", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                _src.FontSize, Brushes.Black);
            return Math.Ceiling(ft.Height);
        }

        /// <summary>行号与错误行高亮只画可见的那几十行，几千行的 JSON 也不卡。</summary>
        void LayoutDecor()
        {
            if (!IsLoaded || _gutter == null || _src == null) return;
            _gutter.Children.Clear();
            _overlay.Children.Clear();

            int total = _src.LineCount;
            if (total <= 0) total = 1;

            int first = 0, last = 0;
            try
            {
                first = _src.GetFirstVisibleLineIndex();
                last = _src.GetLastVisibleLineIndex();
            }
            catch { }
            if (first < 0) first = 0;
            if (last < first) last = first;

            double lh = MeasureLine();
            double top = _src.Padding.Top;
            try
            {
                int off = _src.GetCharacterIndexFromLineIndex(first);
                if (off >= 0 && off < _src.Text.Length)
                {
                    Rect r0 = _src.GetRectFromCharacterIndex(off, false);
                    top = r0.Top;
                    int nextLine = first + 1;
                    if (nextLine < total)
                    {
                        int off2 = _src.GetCharacterIndexFromLineIndex(nextLine);
                        if (off2 > 0 && off2 < _src.Text.Length)
                        {
                            Rect r1 = _src.GetRectFromCharacterIndex(off2, false);
                            double h = r1.Top - r0.Top;
                            if (h > 4 && h < 120) lh = h;
                        }
                    }
                }
            }
            catch { }

            int from = Math.Max(0, first - 1);
            int to = Math.Min(total - 1, last + 1);
            for (int i = from; i <= to; i++)
            {
                var t = new TextBlock
                {
                    Text = (i + 1).ToString(),
                    FontFamily = Ui.Mono,
                    FontSize = 11.5,
                    Width = 36,
                    TextAlignment = TextAlignment.Right
                };
                Ui.Res(t, TextBlock.ForegroundProperty, (_errLine > 0 && i + 1 == _errLine) ? Theme.KWarn : Theme.KMuted);
                Canvas.SetLeft(t, 2);
                Canvas.SetTop(t, top + (i - first) * lh + 2);
                _gutter.Children.Add(t);
            }

            if (_errLine > 0)
            {
                double y = top + (_errLine - 1 - first) * lh;
                var hl = new Border
                {
                    Height = lh,
                    Width = Math.Max(0, _src.ActualWidth),
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                Ui.Res(hl, Border.BackgroundProperty, Theme.KWarnSoft);
                Ui.Res(hl, Border.BorderBrushProperty, Theme.KWarn);
                Canvas.SetTop(hl, y);
                _overlay.Children.Add(hl);
            }
        }

        // ================= 校验 / 格式化 =================
        void Validate(bool locate)
        {
            string txt = _src.Text;
            Cfg.S.Json.Text = txt.Length <= 60000 ? txt : "";

            try
            {
                _root = JsonParser.Parse(txt);
                _errLine = 0;
                RenderTree();
                if (_query.Length > 0) DoSearch(_query);
                LayoutDecor();
                SetStatus(true, "JSON 有效", RootSummary(_root));
                if (locate) _src.Focus();
            }
            catch (JsonParseException ex)
            {
                _root = null;
                _hit.Clear();
                int line, col;
                JsonParser.Locate(txt, ex.Offset, out line, out col);
                _errLine = line;
                LayoutDecor();
                ShowTreeError(line, col, ex);
                SetStatus(false, "第 " + line + " 行第 " + col + " 列", ex.Message);

                if (locate)
                {
                    _src.Focus();
                    int off = Math.Max(0, Math.Min(ex.Offset, txt.Length - 1));
                    if (txt.Length > 0) _src.Select(off, 1);
                    _src.ScrollToLine(Math.Max(0, line - 1));
                }
            }
        }

        static string RootSummary(JsonNode root)
        {
            if (root == null) return "";
            if (root.Kind == JKind.Obj) return "根是对象，" + root.Count + " 个键";
            if (root.Kind == JKind.Arr) return "根是数组，" + root.Count + " 项";
            if (root.Kind == JKind.Str) return "根是字符串";
            if (root.Kind == JKind.Num) return "根是数字 " + root.Value;
            if (root.Kind == JKind.Bool) return "根是布尔 " + root.Value;
            return "根是 null";
        }

        void FormatText(bool min)
        {
            string txt = _src.Text.Trim();
            if (txt.Length == 0) { Toast("先粘一段 JSON"); return; }
            JsonNode root;
            try
            {
                root = JsonParser.Parse(txt);
            }
            catch (JsonParseException)
            {
                Validate(true);
                return;
            }
            string outp = min ? JsonParser.Minify(root) : JsonParser.Pretty(root, _indent);
            _silent = true;
            _src.Text = outp;
            _silent = false;
            Validate(false);
            SetStatus(true, min ? "已压缩" : "已格式化（" + IndentText(_indent) + "缩进）", RootSummary(_root));
        }

        void ClearAll()
        {
            _silent = true;
            _src.Text = "";
            _silent = false;
            _root = null;
            _errLine = 0;
            _query = "";
            _hit.Clear();
            _search.Text = "";
            _treeHost.Children.Clear();
            _rowOf.Clear(); _kidsOf.Clear(); _arrowOf.Clear(); _parentOf.Clear(); _open.Clear();
            _sel = null;
            _treeStat.Text = "—";
            _pathTxt.Text = "—";
            Cfg.S.Json.Text = "";
            SetStatus(true, "等待输入", "");
            LayoutDecor();
            _src.Focus();
        }

        void SetStatus(bool ok, string msg, string detail)
        {
            Ui.Res(_dot, Shape.FillProperty, ok ? Theme.KOk : Theme.KWarn);
            Ui.Res(_stMsg, TextBlock.ForegroundProperty, ok ? Theme.KText : Theme.KWarn);
            _stMsg.Text = msg;
            _stDetail.Text = detail ?? "";
        }

        void Toast(string s) { SetStatus(true, s, ""); }

        // ================= 树 =================
        void ShowTreeError(int line, int col, JsonParseException ex)
        {
            _treeHost.Children.Clear();
            _rowOf.Clear(); _kidsOf.Clear(); _arrowOf.Clear(); _parentOf.Clear(); _open.Clear();
            _sel = null;
            _treeStat.Text = "—";
            _pathTxt.Text = "—";

            var sp = new StackPanel { Margin = new Thickness(4, 6, 4, 0) };
            var t1 = Ui.Txt("解析失败 · 第 " + line + " 行第 " + col + " 列", 12.5, false, true, false);
            Ui.Res(t1, TextBlock.ForegroundProperty, Theme.KWarn);
            sp.Children.Add(t1);

            var t2 = Ui.Txt(ex.Message, 11.5, false, false, false);
            t2.TextWrapping = TextWrapping.Wrap;
            t2.TextTrimming = TextTrimming.None;
            t2.Margin = new Thickness(0, 6, 0, 0);
            sp.Children.Add(t2);

            if (!string.IsNullOrEmpty(ex.Hint))
            {
                var t3 = Ui.Muted(ex.Hint, 11);
                t3.TextWrapping = TextWrapping.Wrap;
                t3.TextTrimming = TextTrimming.None;
                t3.Margin = new Thickness(0, 8, 0, 0);
                sp.Children.Add(t3);
            }
            _treeHost.Children.Add(sp);
        }

        void RenderTree()
        {
            _treeHost.Children.Clear();
            _rowOf.Clear(); _kidsOf.Clear(); _arrowOf.Clear(); _parentOf.Clear();
            _open.Clear();
            _sel = null;

            if (_root == null)
            {
                var hint = Ui.Muted("粘贴 JSON 并校验通过后，这里显示树形结构", 11.5);
                hint.Margin = new Thickness(4, 6, 0, 0);
                _treeHost.Children.Add(hint);
                _treeStat.Text = "—";
                return;
            }

            int total = JsonParser.CountAll(_root);
            _open.Clear();
            if (_root.IsContainer) _open.Add(_root);
            if (total <= 900) OpenEveryContainer(_root, 999);
            else OpenEveryContainer(_root, 1);

            _treeHost.Children.Add(BuildNode(_root, 0, "$"));
            _treeStat.Text = total + " 个节点";
            _pathTxt.Text = "—";
            ApplyHits();
        }

        void OpenEveryContainer(JsonNode n, int depth)
        {
            if (n == null || !n.IsContainer) return;
            if (depth <= 0) return;
            _open.Add(n);
            for (int k = 0; k < n.Count; k++) OpenEveryContainer(n.Kids[k], depth - 1);
        }

        FrameworkElement BuildNode(JsonNode n, int depth, string path)
        {
            var host = new StackPanel();
            var row = BuildRow(n, depth, path);
            _rowOf[n] = row;
            host.Children.Add(row);

            if (n.IsContainer && n.Count > 0)
            {
                var kids = new StackPanel { Margin = new Thickness(14, 0, 0, 0) };
                for (int k = 0; k < n.Count; k++)
                {
                    var kid = n.Kids[k];
                    _parentOf[kid] = n;
                    string p = n.Kind == JKind.Arr ? path + "[" + k + "]" : path + "." + kid.Key;
                    kids.Children.Add(BuildNode(kid, depth + 1, p));
                }
                kids.Visibility = _open.Contains(n) ? Visibility.Visible : Visibility.Collapsed;
                host.Children.Add(kids);
                _kidsOf[n] = kids;
            }
            return host;
        }

        Border BuildRow(JsonNode n, int depth, string path)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(5),
                Height = 21,
                Padding = new Thickness(0, 0, 4, 0),
                Margin = new Thickness(depth * 14, 0, 0, 0),
                Background = Brushes.Transparent,
                Tag = n
            };
            row.ToolTip = path;

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            var arrow = new Path
            {
                Data = Geometry.Parse("M1 1 L5 4.5 L1 8"),
                StrokeThickness = 1.3,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                Visibility = n.IsContainer ? Visibility.Visible : Visibility.Hidden
            };
            Ui.Res(arrow, Shape.StrokeProperty, Theme.KMuted);
            g.Children.Add(arrow);

            var tb = new TextBlock
            {
                FontFamily = Ui.Mono,
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.None
            };
            if (n.Key != null)
            {
                AddRun(tb, n.Key, Theme.KAccent, 12);
                AddRun(tb, ": ", Theme.KMuted, 12);
            }

            if (n.IsContainer)
            {
                AddRun(tb, n.Kind == JKind.Obj ? "{" : "[", Theme.KMuted, 12);
                AddRun(tb, " " + (n.Kind == JKind.Obj ? n.Count + " 个键" : n.Count + " 项") + " ", Theme.KMuted, 10.5);
                AddRun(tb, n.Kind == JKind.Obj ? "}" : "]", Theme.KMuted, 12);
            }
            else if (n.Kind == JKind.Str)
            {
                string v = n.Value.Length > 90 ? n.Value.Substring(0, 90) + "…" : n.Value;
                AddRun(tb, "\"" + v + "\"", Theme.KJsonStr, 12);
                if (n.Value.Length > 90) AddRun(tb, " " + n.Value.Length + " 字", Theme.KMuted, 10);
            }
            else if (n.Kind == JKind.Num) AddRun(tb, n.Value, Theme.KJsonNum, 12);
            else if (n.Kind == JKind.Bool) AddRun(tb, n.Value, Theme.KJsonBool, 12);
            else AddRun(tb, "null", Theme.KJsonNull, 12);

            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);
            row.Child = g;

            if (n.IsContainer)
            {
                _arrowOf[n] = arrow;
                arrow.RenderTransform = new RotateTransform(_open.Contains(n) ? 90 : 0);
                row.MouseLeftButtonUp += (s, e) =>
                {
                    Select(n, path);
                    Toggle(n);
                    e.Handled = true;
                };
            }
            else
            {
                row.MouseLeftButtonUp += (s, e) => { Select(n, path); e.Handled = true; };
            }
            row.MouseEnter += (s, e) => { if (!ReferenceEquals(_sel, n)) Ui.Res(row, Border.BackgroundProperty, Theme.KHoverSoft); };
            row.MouseLeave += (s, e) => { if (!ReferenceEquals(_sel, n)) RefreshRowBg(n); };

            return row;
        }

        static void AddRun(TextBlock tb, string text, string colorKey, double size)
        {
            var r = new Run(text) { FontSize = size };
            r.SetResourceReference(TextElement.ForegroundProperty, colorKey);
            tb.Inlines.Add(r);
        }

        void SetKidsVisible(JsonNode n, bool visible)
        {
            StackPanel kids;
            if (_kidsOf.TryGetValue(n, out kids)) kids.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            Path arrow;
            if (_arrowOf.TryGetValue(n, out arrow)) arrow.RenderTransform = new RotateTransform(visible ? 90 : 0);
        }

        void Toggle(JsonNode n)
        {
            bool open = _open.Contains(n);
            if (open) _open.Remove(n); else _open.Add(n);
            SetKidsVisible(n, !open);
        }

        void ExpandAll(bool open)
        {
            if (_root == null) return;
            foreach (var kv in _kidsOf)
            {
                if (!open && ReferenceEquals(kv.Key, _root)) continue;   // 根节点始终展开
                if (open) _open.Add(kv.Key); else _open.Remove(kv.Key);
                kv.Value.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                Path arrow;
                if (_arrowOf.TryGetValue(kv.Key, out arrow)) arrow.RenderTransform = new RotateTransform(open ? 90 : 0);
            }
        }

        void Select(JsonNode n, string path)
        {
            if (_sel != null)
            {
                JsonNode old = _sel;
                RefreshRowBg(old);
            }
            _sel = n;
            Border row;
            if (_rowOf.TryGetValue(n, out row)) Ui.Res(row, Border.BackgroundProperty, Theme.KAccentSoft);
            _pathTxt.Text = path;
        }

        void RefreshRowBg(JsonNode n)
        {
            Border row;
            if (!_rowOf.TryGetValue(n, out row)) return;
            if (_hit.Contains(n)) Ui.Res(row, Border.BackgroundProperty, Theme.KAccentSoft);
            else row.Background = Brushes.Transparent;
        }

        void CopyPath()
        {
            if (_pathTxt.Text == "—" || _pathTxt.Text.Length == 0) { Toast("先点一行再复制路径"); return; }
            Copy(_pathTxt.Text, "已复制路径 " + _pathTxt.Text);
        }

        // ================= 生成实体 =================
        void GenerateEntity()
        {
            string txt = _src.Text.Trim();
            if (txt.Length == 0) { Toast("先粘一段 JSON"); return; }

            JsonNode root = _root;
            if (root == null)
            {
                try { root = JsonParser.Parse(txt); }
                catch (JsonParseException) { Validate(true); Toast("JSON 格式不对，先修正再生成"); return; }
            }

            var lang = _entityLang == "Java" ? EntityGen.Lang.Java : EntityGen.Lang.CSharp;
            string code = EntityGen.Generate(root, lang, "Root");
            if (code == null) { Overlay.Error("根必须是对象或对象数组，标量没法生成实体。"); return; }

            ShowEntity(code, _entityLang);
        }

        void ShowEntity(string code, string lang)
        {
            var shell = ShellWindow.Instance;
            if (shell == null || shell.HasOverlay) return;

            var box = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2),
                Height = 400
            };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface2);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);

            var ta = new TextBox
            {
                Text = code,
                IsReadOnly = true,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                FontFamily = Ui.Mono,
                FontSize = 12,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Padding = new Thickness(10, 8, 10, 8),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top
            };
            SpellCheck.SetIsEnabled(ta, false);
            Ui.Res(ta, Control.ForegroundProperty, Theme.KText);
            box.Child = ta;

            int lines = code.Split('\n').Length;
            var body = Ui.Col(6,
                Ui.Muted(lang + " 实体类 · " + lines + " 行，改完语言下拉可重新生成", 10.5),
                box);

            var foot = Ui.Bar(
                Ui.Btn("全选", false, false, (s, e) => { ta.Focus(); ta.SelectAll(); }),
                Ui.Bar(null, Ui.Row(8,
                    Ui.Btn("复制全部", false, false, (s, e) => Copy(code, "已复制 " + lang + " 实体代码")),
                    Ui.BtnPri("关闭", (s, e) => shell.HideOverlay()))));

            Overlay.ShowEx("生成实体", "根据 JSON 结构生成，字段名已做合法化处理", body, foot, 700, 0, false);
        }

        // ================= 搜索 =================
        void DoSearch(string q)
        {
            _query = (q ?? "").Trim();
            _hit.Clear();

            if (_root != null)
            {
                foreach (var kv in _rowOf) if (!ReferenceEquals(kv.Key, _sel)) kv.Value.Background = Brushes.Transparent;

                if (_query.Length > 0)
                {
                    Collect(_root, _query);
                    foreach (var hitNode in _hit)
                    {
                        JsonNode cur = hitNode;
                        JsonNode p;
                        while (_parentOf.TryGetValue(cur, out p))
                        {
                            if (!_open.Contains(p)) { _open.Add(p); SetKidsVisible(p, true); }
                            cur = p;
                        }
                    }
                }
                ApplyHits();
                _treeStat.Text = _query.Length > 0
                    ? (_hit.Count == 0 ? "没有匹配「" + _query + "」" : "匹配 " + _hit.Count + " 处")
                    : JsonParser.CountAll(_root) + " 个节点";

                if (_hit.Count > 0)
                {
                    JsonNode firstHit = null;
                    foreach (var n in _hit) { firstHit = n; break; }
                    Border row;
                    if (firstHit != null && _rowOf.TryGetValue(firstHit, out row)) row.BringIntoView();
                }
            }
        }

        void Collect(JsonNode n, string q)
        {
            if (n.Key != null && n.Key.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) _hit.Add(n);
            else if (!n.IsContainer && n.Value != null && n.Value.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) _hit.Add(n);
            if (n.Kids != null) for (int k = 0; k < n.Kids.Count; k++) Collect(n.Kids[k], q);
        }

        void ApplyHits()
        {
            foreach (var n in _hit)
            {
                Border row;
                if (_rowOf.TryGetValue(n, out row) && !ReferenceEquals(n, _sel))
                    Ui.Res(row, Border.BackgroundProperty, Theme.KAccentSoft);
            }
        }

        // ================= 杂项 =================
        void Copy(string text, string ok)
        {
            if (string.IsNullOrEmpty(text)) { Toast("没有可复制的内容"); return; }
            try
            {
                Clipboard.SetText(text);
                Toast(ok);
            }
            catch { Toast("复制失败，剪贴板被占用"); }
        }
    }
}
