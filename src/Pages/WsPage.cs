using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CommTool
{
    /// <summary>
    /// WebService 调试器（照原型做的）：WSDL 地址行（版本 / 解析 / 发送）→ 左侧方法列表 →
    /// 右上请求面板（参数 / 请求头 / SOAP 请求）→ 右下响应面板（状态芯片 + 行号）→ 底部状态栏。
    /// 解析和发送都走后台线程，参数值按 方法|参数 记住。
    /// </summary>
    public class WsPage : Grid
    {
        TextBox _wsdl, _hdrBox, _soapBox, _respBox, _respHdrBox;
        Canvas _soapGutter, _respGutter;
        Border _paramPanel, _hdrPanel, _soapPanel, _respPanel, _respHdrPanel, _codeChip;
        StackPanel _paramHost, _mHost;
        Button _sendBtn, _loadBtn, _tabParam, _tabHdr, _tabSoap, _tabRBody, _tabRHdr, _btnPretty, _btnCopy;
        SelectBox _verSel, _timeoutSel;
        TextBlock _sig, _svcInfo, _mCount, _respDetail, _stMsg, _stDetail, _stCount;
        Ellipse _dot;
        TextBlock _emptyHint;

        int _reqTab;                       // 0=参数 1=请求头 2=SOAP 请求
        int _respTab;                      // 0=响应体 1=响应头
        bool _loading, _sending, _pretty, _soapDirty;
        WsService _svc;                    // 当前解析出来的服务
        WsMethod _method;                  // 当前选中的方法
        string _rawBody = "";
        long _parseMs;

        public WsPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 标题行
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // WSDL 行
            RowDefinitions.Add(new RowDefinition());                              // 中间主区
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 状态栏

            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)192 | (SecurityProtocolType)768 | (SecurityProtocolType)3072;
            }
            catch { }

            Children.Add(BuildTitle());

            var line = BuildWsdlLine();
            line.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(line, 1);
            Children.Add(line);

            var mid = BuildMiddle();
            Grid.SetRow(mid, 2);
            Children.Add(mid);

            var st = BuildStatusBar();
            st.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(st, 3);
            Children.Add(st);

            Loaded += (s, e) =>
            {
                var c = Cfg.S.Ws;
                _wsdl.Text = c.Url ?? "";
                _verSel.SelectedItem = string.IsNullOrEmpty(c.SoapVer) ? "SOAP 1.1" : c.SoapVer;
                _timeoutSel.SelectedItem = TimeoutText(c.Timeout);
                _hdrBox.Text = c.Headers ?? "";
                if (!string.IsNullOrEmpty(c.Soap)) { _soapBox.Text = c.Soap; _soapDirty = true; }
                SelectReqTab(0);
                SelectRespTab(0);
                UpdateCounts();
            };
        }

        // ================= 标题行 =================
        FrameworkElement BuildTitle()
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 3, 8, 3),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            Ui.Res(chip, Border.BackgroundProperty, Theme.KSurface2);
            chip.Child = Ui.Muted("WSDL → SOAP", 10.5);

            var left = Ui.Row(0, Ui.Txt("WebService 调试器", 15, false, true, false), chip);

            _timeoutSel = Ui.Combo(new string[] { "超时 10 秒", "超时 30 秒", "超时 60 秒", "超时 120 秒" }, "超时 30 秒", 100,
                t => { Cfg.S.Ws.Timeout = ParseTimeout(t); Cfg.Save(); });
            var right = Ui.Row(6,
                Ui.Btn("保存", false, false, (s, e) => SaveResponse()),
                _timeoutSel);

            return Ui.Panel(Ui.Bar(left, right), 4);
        }

        // ================= WSDL 行 =================
        FrameworkElement BuildWsdlLine()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            g.Children.Add(Ui.Muted("WSDL", 11.5));

            _wsdl = Ui.Input("", 0, true);
            _wsdl.KeyDown += (s, e) => { if (e.Key == Key.Enter) { e.Handled = true; LoadWsdl(); } };
            Grid.SetColumn(_wsdl, 2);
            g.Children.Add(_wsdl);

            _verSel = Ui.Combo(new string[] { "自动", "SOAP 1.1", "SOAP 1.2" }, "SOAP 1.1", 96,
                v => { Cfg.S.Ws.SoapVer = v; Cfg.Save(); });
            Grid.SetColumn(_verSel, 4);
            g.Children.Add(_verSel);

            _loadBtn = Ui.Btn("解析", false, false, (s, e) => LoadWsdl());
            Grid.SetColumn(_loadBtn, 6);
            g.Children.Add(_loadBtn);

            _sendBtn = Ui.BtnPri("发送", (s, e) => Send());
            _sendBtn.Padding = new Thickness(20, 0, 20, 0);
            Grid.SetColumn(_sendBtn, 8);
            g.Children.Add(_sendBtn);

            return g;
        }

        static string TimeoutText(int sec)
        {
            return "超时 " + (sec <= 10 ? 10 : sec <= 30 ? 30 : sec <= 60 ? 60 : 120) + " 秒";
        }

        static int ParseTimeout(string t)
        {
            if (t.Contains("10")) return 10;
            if (t.Contains("60")) return 60;
            if (t.Contains("120")) return 120;
            return 30;
        }

        // ================= 中间主区：方法列表 + 右侧 =================
        FrameworkElement BuildMiddle()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            g.ColumnDefinitions.Add(new ColumnDefinition());

            g.Children.Add(BuildMethods());

            var right = new Grid();
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(215) });
            right.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            right.RowDefinitions.Add(new RowDefinition());
            var req = BuildRequestPanel();
            Grid.SetRow(req, 0);
            right.Children.Add(req);
            var resp = BuildResponsePanel();
            Grid.SetRow(resp, 2);
            right.Children.Add(resp);

            Grid.SetColumn(right, 2);
            g.Children.Add(right);
            return g;
        }

        FrameworkElement BuildMethods()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _mCount = Ui.Muted("还没解析", 10.5);
            var head = Ui.Bar(Ui.Txt("方法", 12, false, true, false), _mCount);
            head.Margin = new Thickness(10, 0, 10, 0);
            g.Children.Add(head);

            _mHost = new StackPanel();
            _emptyHint = Ui.Muted("填 WSDL 地址点「解析」\n方法会列在这里", 11);
            _emptyHint.Padding = new Thickness(0);
            _emptyHint.Margin = new Thickness(10, 14, 10, 0);
            _emptyHint.LineHeight = 20;
            _emptyHint.TextAlignment = TextAlignment.Center;
            _mHost.Children.Add(_emptyHint);

            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _mHost,
                Focusable = false
            };
            Grid.SetRow(scroll, 1);
            g.Children.Add(scroll);

            _svcInfo = Ui.Muted("", 10.5);
            _svcInfo.Padding = new Thickness(10, 8, 10, 8);
            _svcInfo.LineHeight = 16;
            _svcInfo.TextWrapping = TextWrapping.Wrap;
            var svcBox = new Border();
            Ui.Res(svcBox, Border.BackgroundProperty, Theme.KSurface2);
            svcBox.Child = _svcInfo;
            svcBox.Visibility = Visibility.Collapsed;
            Grid.SetRow(svcBox, 2);
            g.Children.Add(svcBox);
            _svcBox = svcBox;

            var box = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Child = g
            };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            return box;
        }

        Border _svcBox;

        // ================= 请求面板 =================
        FrameworkElement BuildRequestPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            _tabParam = Ui.Btn("参数", true, true, (s, e) => SelectReqTab(0));
            _tabHdr = Ui.Btn("请求头", false, true, (s, e) => SelectReqTab(1));
            _tabSoap = Ui.Btn("SOAP 请求", false, true, (s, e) => SelectReqTab(2));
            _sig = Ui.Muted("", 11);
            var head = Ui.Bar(Ui.Row(6, _tabParam, _tabHdr, _tabSoap), _sig);
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            var host = new Grid();
            _paramPanel = BuildParamPanel();
            _hdrPanel = MakePlainEditor(out _hdrBox, false);
            _hdrBox.TextChanged += (s, e) => { Cfg.S.Ws.Headers = _hdrBox.Text; Cfg.Save(); UpdateTabBadges(); };
            _soapPanel = MakeCodeEditor(out _soapBox, out _soapGutter);
            _soapBox.TextChanged += (s, e) => { _soapDirty = true; Cfg.S.Ws.Soap = _soapBox.Text.Length <= 20000 ? _soapBox.Text : ""; Cfg.Save(); UpdateCounts(); };
            _soapBox.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => DrawGutter(_soapBox, _soapGutter)));
            _soapBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { Send(); e.Handled = true; }
            };
            host.Children.Add(_paramPanel);
            host.Children.Add(_hdrPanel);
            host.Children.Add(_soapPanel);
            Grid.SetRow(host, 1);
            g.Children.Add(host);

            return Ui.Panel(g, 12);
        }

        Border BuildParamPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _paramHost = new StackPanel();
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _paramHost,
                Focusable = false
            };
            g.Children.Add(scroll);

            var hint = Ui.Muted("值里放整段 XML 时自动按 XML 片段嵌入，不再转义", 10.5);
            hint.Margin = new Thickness(2, 6, 0, 2);
            Grid.SetRow(hint, 1);
            g.Children.Add(hint);

            var box = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6, 4, 6, 4),
                Child = g
            };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            return box;
        }

        /// <summary>按当前方法重建参数表（值从配置记忆里带出来）。</summary>
        void RebuildParams()
        {
            _paramHost.Children.Clear();
            if (_method == null || _method.Params.Count == 0)
            {
                var t = Ui.Muted(_method == null ? "先解析 WSDL 并选择方法" : "这个方法没有参数", 11);
                t.Margin = new Thickness(4, 8, 0, 4);
                _paramHost.Children.Add(t);
                return;
            }
            foreach (var p in _method.Params)
            {
                string key = _method.Name + "|" + p.Name;
                string val;
                if (!Cfg.S.Ws.ParamValues.TryGetValue(key, out val)) val = "";
                AddParamRow(key, p.Name, val, p.Type);
            }
        }

        void AddParamRow(string key, string name, string val, string type)
        {
            var row = new Border { Padding = new Thickness(2, 2, 2, 2), Tag = key };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });

            var cb = Ui.Chk("", true, null);
            cb.VerticalAlignment = VerticalAlignment.Center;
            cb.Click += (s, e) => SaveValues();
            g.Children.Add(cb);

            var nameT = Ui.Txt(name, 12, false, false, true);
            nameT.VerticalAlignment = VerticalAlignment.Center;
            nameT.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(nameT, 1);
            g.Children.Add(nameT);

            var valTb = Ui.Input(val, 0, true);
            valTb.VerticalAlignment = VerticalAlignment.Center;
            valTb.TextChanged += (s, e) => SaveValues();
            Grid.SetColumn(valTb, 3);
            g.Children.Add(valTb);

            var typeT = Ui.Muted(type, 10.5);
            typeT.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(typeT, 5);
            g.Children.Add(typeT);

            row.Child = g;
            _paramHost.Children.Add(row);
        }

        /// <summary>把参数值收进配置记忆。</summary>
        void SaveValues()
        {
            if (_paramHost == null) return;
            var dict = Cfg.S.Ws.ParamValues;
            foreach (Border row in _paramHost.Children)
            {
                string key = row.Tag as string;
                if (string.IsNullOrEmpty(key)) continue;
                var g = row.Child as Grid;
                if (g == null || g.Children.Count < 4) continue;
                var cb = g.Children[0] as CheckBox;
                var valTb = g.Children[3] as TextBox;
                if (cb == null || valTb == null) continue;
                if (cb.IsChecked == true && valTb.Text.Length > 0) dict[key] = valTb.Text;
                else dict.Remove(key);
            }
            Cfg.Save();
        }

        /// <summary>收当前勾选参数：名 → 值。</summary>
        Dictionary<string, string> CollectValues()
        {
            var dict = new Dictionary<string, string>();
            if (_paramHost == null) return dict;
            foreach (Border row in _paramHost.Children)
            {
                string key = row.Tag as string;
                if (string.IsNullOrEmpty(key)) continue;
                var g = row.Child as Grid;
                if (g == null || g.Children.Count < 4) continue;
                var cb = g.Children[0] as CheckBox;
                var valTb = g.Children[3] as TextBox;
                if (cb == null || valTb == null) continue;
                if (cb.IsChecked != true) continue;
                int p = key.IndexOf('|');
                string name = p >= 0 ? key.Substring(p + 1) : key;
                dict[name] = valTb.Text;
            }
            return dict;
        }

        void SelectReqTab(int tab)
        {
            _reqTab = tab;
            _tabParam.Style = Ui.BtnStyle(tab == 0, true);
            _tabHdr.Style = Ui.BtnStyle(tab == 1, true);
            _tabSoap.Style = Ui.BtnStyle(tab == 2, true);
            _paramPanel.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
            _hdrPanel.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
            _soapPanel.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
            UpdateTabBadges();
        }

        // ================= 响应面板 =================
        FrameworkElement BuildResponsePanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            _tabRBody = Ui.Btn("响应体", true, true, (s, e) => SelectRespTab(0));
            _tabRHdr = Ui.Btn("响应头", false, true, (s, e) => SelectRespTab(1));
            _btnPretty = Ui.Btn("美化", false, true, (s, e) => TogglePretty());
            _btnPretty.Visibility = Visibility.Collapsed;
            _btnCopy = Ui.Btn("复制", false, true, (s, e) => CopyResponse());
            var head = Ui.Bar(Ui.Row(6, _tabRBody, _tabRHdr), Ui.Row(6, _btnPretty, _btnCopy));
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            var statRow = Ui.Row(0, _codeChip = BuildStatChip(), _respDetail = Ui.Muted("发送后这里显示耗时 / 大小 / 类型", 11));
            _respDetail.VerticalAlignment = VerticalAlignment.Center;
            _respDetail.Margin = new Thickness(10, 0, 0, 0);
            statRow.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(statRow, 1);
            g.Children.Add(statRow);

            var host = new Grid();
            _respPanel = MakeCodeEditor(out _respBox, out _respGutter);
            _respBox.IsReadOnly = true;
            _respHdrPanel = MakePlainEditor(out _respHdrBox, false);
            _respHdrBox.IsReadOnly = true;
            host.Children.Add(_respPanel);
            host.Children.Add(_respHdrPanel);
            Grid.SetRow(host, 2);
            g.Children.Add(host);

            return Ui.Panel(g, 12);
        }

        Border BuildStatChip()
        {
            var chip = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(9, 3, 9, 3),
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            chip.Child = Ui.Txt("—", 11, false, true, false);
            return chip;
        }

        void SelectRespTab(int tab)
        {
            _respTab = tab;
            _tabRBody.Style = Ui.BtnStyle(tab == 0, true);
            _tabRHdr.Style = Ui.BtnStyle(tab == 1, true);
            _respPanel.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
            _respHdrPanel.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        // ================= 编辑器 =================
        Border MakePlainEditor(out TextBox tb, bool mono)
        {
            tb = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontSize = 12.5,
                Padding = new Thickness(10, 8, 10, 8),
                VerticalContentAlignment = VerticalAlignment.Top,
                MinHeight = 60
            };
            if (mono) tb.FontFamily = Ui.Mono;
            SpellCheck.SetIsEnabled(tb, false);
            Ui.Res(tb, Control.ForegroundProperty, Theme.KText);
            tb.SetResourceReference(TextBoxBase.CaretBrushProperty, Theme.KAccent);
            tb.SetResourceReference(TextBoxBase.SelectionBrushProperty, Theme.KAccent);
            tb.SetValue(TextBoxBase.SelectionOpacityProperty, 0.28);

            var box = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = tb
            };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            return box;
        }

        Border MakeCodeEditor(out TextBox tb, out Canvas gutter)
        {
            var tbLocal = BuildMonoBox();
            var gLocal = new Canvas { ClipToBounds = true, Background = Brushes.Transparent, Width = 40 };
            tb = tbLocal;
            gutter = gLocal;
            tbLocal.TextChanged += (s, e) => DrawGutter(tbLocal, gLocal);
            tbLocal.SizeChanged += (s, e) => DrawGutter(tbLocal, gLocal);

            var gb = new Border { CornerRadius = new CornerRadius(8, 0, 0, 8), Child = gLocal };
            Ui.Res(gb, Border.BackgroundProperty, Theme.KSurface2);

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(gb);
            Grid.SetColumn(tbLocal, 1);
            g.Children.Add(tbLocal);

            var box = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = g
            };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            return box;
        }

        TextBox BuildMonoBox()
        {
            var tb = new TextBox
            {
                AcceptsReturn = true,
                AcceptsTab = false,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                FontFamily = Ui.Mono,
                FontSize = 12.5,
                Padding = new Thickness(10, 8, 10, 8),
                VerticalContentAlignment = VerticalAlignment.Top,
                MinHeight = 60
            };
            SpellCheck.SetIsEnabled(tb, false);
            Ui.Res(tb, Control.ForegroundProperty, Theme.KText);
            tb.SetResourceReference(TextBoxBase.CaretBrushProperty, Theme.KAccent);
            tb.SetResourceReference(TextBoxBase.SelectionBrushProperty, Theme.KAccent);
            tb.SetValue(TextBoxBase.SelectionOpacityProperty, 0.28);
            return tb;
        }

        double MeasureLineH(TextBox tb)
        {
            var ft = new FormattedText("汉Ag", System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                tb.FontSize, Brushes.Black);
            return Math.Ceiling(ft.Height);
        }

        void DrawGutter(TextBox tb, Canvas gutter)
        {
            if (gutter == null || !IsLoaded) return;
            gutter.Children.Clear();
            int total;
            try { total = tb.LineCount; } catch { total = 1; }
            if (total <= 0) total = 1;

            int first = 0, last = 0;
            try
            {
                first = tb.GetFirstVisibleLineIndex();
                last = tb.GetLastVisibleLineIndex();
            }
            catch { }
            if (first < 0) first = 0;
            if (last < first) last = first;

            double lh = MeasureLineH(tb);
            double top = tb.Padding.Top;
            try
            {
                int off = tb.GetCharacterIndexFromLineIndex(first);
                if (off >= 0 && off < tb.Text.Length)
                {
                    var r0 = tb.GetRectFromCharacterIndex(off, false);
                    top = r0.Top;
                }
            }
            catch { }

            for (int i = first; i <= last; i++)
            {
                var t = new TextBlock
                {
                    Text = (i + 1).ToString(),
                    FontFamily = Ui.Mono,
                    FontSize = 11.5,
                    Width = 32,
                    TextAlignment = TextAlignment.Right
                };
                Ui.Res(t, TextBlock.ForegroundProperty, Theme.KMuted);
                Canvas.SetLeft(t, 2);
                Canvas.SetTop(t, top + (i - first) * lh + 2);
                gutter.Children.Add(t);
            }
        }

        // ================= 解析 WSDL =================
        void LoadWsdl()
        {
            if (_loading) { Toast("正在解析中…"); return; }
            string url = (_wsdl.Text ?? "").Trim();
            if (url.Length == 0) { Toast("先填 WSDL 地址"); _wsdl.Focus(); return; }
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "http://" + url;

            _loading = true;
            _loadBtn.IsEnabled = false;
            SetBusy("解析中…", url);
            var sw = Stopwatch.StartNew();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                WsService svc = null;
                string err = "";
                try { svc = WsdlParser.Load(url); }
                catch (Exception ex) { err = ex.Message; }
                sw.Stop();
                long ms = sw.ElapsedMilliseconds;

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _loading = false;
                    _loadBtn.IsEnabled = true;
                    if (svc == null || svc.Methods.Count == 0)
                    {
                        SetStatus(false, "解析失败", string.IsNullOrEmpty(err) ? "WSDL 里没有 SOAP 方法" : err);
                        if (!string.IsNullOrEmpty(err)) Overlay.Error(err);
                        return;
                    }
                    ApplyService(svc, ms, url);
                }));
            });
        }

        void ApplyService(WsService svc, long ms, string url)
        {
            _svc = svc;
            _parseMs = ms;
            Cfg.S.Ws.Url = _wsdl.Text;
            Cfg.Save();

            _mHost.Children.Clear();
            for (int i = 0; i < svc.Methods.Count; i++)
            {
                _mHost.Children.Add(MakeMethodRow(svc.Methods[i], i == 0));
            }
            _mCount.Text = svc.Methods.Count + " 个";

            string addr = svc.Addr11.Length > 0 ? svc.Addr11 : svc.Addr12;
            _svcBox.Visibility = Visibility.Visible;
            _svcInfo.Text = svc.Name + "\r\n命名空间 " + svc.Ns + "\r\n端点 " + addr + "\r\n解析耗时 " + ms + " ms";

            // 恢复上次选的方法，否则选第一个
            WsMethod pick = null;
            string last = Cfg.S.Ws.Method;
            if (!string.IsNullOrEmpty(last))
                foreach (var m in svc.Methods) if (m.Name == last) { pick = m; break; }
            if (pick == null) pick = svc.Methods[0];
            SelectMethod(pick);

            SetStatus(true, "解析完成 · " + svc.Methods.Count + " 个方法", svc.Name + " · " + (ms) + " ms");
        }

        FrameworkElement MakeMethodRow(WsMethod m, bool on)
        {
            var row = new Border
            {
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 7, 9, 7),
                Margin = new Thickness(6, 0, 6, 3),
                Cursor = Cursors.Hand,
                Tag = false   // 是否选中
            };
            var col = new StackPanel();
            var name = Ui.Txt(m.Name, 12, false, true, true);
            col.Children.Add(name);
            if (!string.IsNullOrEmpty(m.Doc))
            {
                var doc = Ui.Muted(m.Doc, 10.5);
                doc.TextTrimming = TextTrimming.CharacterEllipsis;
                col.Children.Add(doc);
            }
            row.Child = col;
            SetMethodRowLook(row, name, on);

            row.MouseLeftButtonUp += (s, e) => { SelectMethod(m); e.Handled = true; };
            row.MouseEnter += (s2, e2) => { if (!Equals(row.Tag, true)) Ui.Res(row, Border.BackgroundProperty, Theme.KHoverSoft); };
            row.MouseLeave += (s2, e2) => { if (!Equals(row.Tag, true)) row.Background = Brushes.Transparent; };
            return row;
        }

        static void SetMethodRowLook(Border row, TextBlock name, bool on)
        {
            row.Tag = on;
            if (on) Ui.Res(row, Border.BackgroundProperty, Theme.KAccentSoft);
            else row.Background = Brushes.Transparent;
            Ui.Res(name, TextBlock.ForegroundProperty, on ? Theme.KAccent : Theme.KText);
        }

        /// <summary>选中一个方法：刷列表高亮、参数表、签名、SOAP 模板。</summary>
        void SelectMethod(WsMethod m)
        {
            _method = m;
            Cfg.S.Ws.Method = m.Name;
            Cfg.Save();

            // 按方法名刷列表高亮
            foreach (Border row in _mHost.Children)
            {
                var g = row.Child as StackPanel;
                if (g == null || g.Children.Count == 0) continue;
                var name = g.Children[0] as TextBlock;
                if (name == null) continue;
                bool on = name.Text == m.Name;
                SetMethodRowLook(row, name, on);
            }

            _sig.Text = m.Sig() + (m.Only12 ? "  · 仅 SOAP 1.2" : "");
            RebuildParams();
            _soapDirty = false;   // 换方法后手改的信封作废，按新方法重新生成
            RegenerateSoap();
        }

        /// <summary>用户没手改过信封时，按参数重新生成。</summary>
        void RegenerateSoap()
        {
            if (_svc == null || _method == null) return;
            if (_soapDirty) return;   // 手改过就不覆盖
            bool soap12 = IsSoap12();
            _soapBox.Text = SoapClient.BuildEnvelope(_svc, _method, CollectValues(), soap12);
            _soapDirty = false;
            DrawGutter(_soapBox, _soapGutter);
            UpdateCounts();
        }

        /// <summary>按版本选择和解析结果决定用不用 SOAP 1.2。</summary>
        bool IsSoap12()
        {
            string v = _verSel.SelectedItem;
            if (v == "SOAP 1.2") return true;
            if (v == "自动") return _svc != null && _svc.Addr11.Length == 0 && _svc.Addr12.Length > 0;
            return false;
        }

        string Endpoint()
        {
            if (_svc == null) return "";
            bool soap12 = IsSoap12();
            if (soap12 && _svc.Addr12.Length > 0) return _svc.Addr12;
            if (_svc.Addr11.Length > 0) return _svc.Addr11;
            return _svc.Addr12;
        }

        // ================= 发送 =================
        void Send()
        {
            if (_sending) { Toast("正在调用中…"); return; }
            if (_svc == null || _method == null) { Toast("先解析 WSDL 并选择方法"); return; }
            string url = Endpoint();
            if (url.Length == 0) { Toast("WSDL 里没有 SOAP 端点地址"); return; }

            bool soap12 = IsSoap12();
            string envelope;
            if (_soapDirty && _soapBox.Text.Trim().Length > 0)
            {
                envelope = _soapBox.Text;   // 手改过，按手改的来
            }
            else
            {
                envelope = SoapClient.BuildEnvelope(_svc, _method, CollectValues(), soap12);
                _soapBox.Text = envelope;
                DrawGutter(_soapBox, _soapGutter);
            }
            string action = _method.Action ?? "";
            int timeout = Cfg.S.Ws.Timeout > 0 ? Cfg.S.Ws.Timeout : 30;
            string extraHeaders = _hdrBox.Text ?? "";

            _sending = true;
            _sendBtn.IsEnabled = false;
            SetBusy("发送中…", "POST " + url);
            SaveSoap();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                var r = SoapClient.Send(url, action, envelope, soap12, timeout, extraHeaders);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _sending = false;
                    _sendBtn.IsEnabled = true;
                    if (r.Ok) ShowResult(r);
                    else ShowError(r.Err, r.Ms);
                }));
            });
        }

        void SaveSoap()
        {
            string s = _soapBox.Text ?? "";
            Cfg.S.Ws.Soap = s.Length <= 20000 ? s : "";
            Cfg.Save();
        }

        // ================= 响应展示 =================
        void ShowResult(SoapResult r)
        {
            _rawBody = r.Body ?? "";
            _pretty = false;
            string t = _rawBody.TrimStart();
            _btnPretty.Visibility = t.StartsWith("<") ? Visibility.Visible : Visibility.Collapsed;
            _btnPretty.Content = "美化";
            _respBox.Text = _rawBody;
            _respHdrBox.Text = r.Headers ?? "";
            SelectRespTab(0);
            DrawGutter(_respBox, _respGutter);

            bool fault = !string.IsNullOrEmpty(r.Fault);
            bool good = r.Code >= 200 && r.Code < 400 && !fault;
            string fg = good ? Theme.KOk : Theme.KWarn;
            string bg = good ? Theme.KOkSoft : Theme.KWarnSoft;
            _codeChip.Visibility = Visibility.Visible;
            Ui.Res(_codeChip, Border.BackgroundProperty, bg);
            var chipT = _codeChip.Child as TextBlock;
            if (chipT != null)
            {
                chipT.Text = fault ? "SOAP Fault" : r.Status;
                Ui.Res(chipT, TextBlock.ForegroundProperty, fg);
            }
            _respDetail.Text = "耗时 " + r.Ms + " ms    大小 " + SizeText(_rawBody) +
                (string.IsNullOrEmpty(r.Type) ? "" : "    类型 " + r.Type);
            UpdateCounts();
            UpdateTabBadges();

            if (fault) SetStatus(false, "调用失败 · SOAP Fault", r.Fault);
            else SetStatus(true, _method.Name + " · " + r.Status, r.Ms + " ms · " + SizeText(_rawBody));
        }

        void ShowError(string msg, long ms)
        {
            _respBox.Text = "调用失败（" + ms + " ms）\r\n\r\n" + msg;
            _respHdrBox.Text = "";
            _pretty = false;
            _rawBody = "";
            _btnPretty.Visibility = Visibility.Collapsed;
            SelectRespTab(0);
            DrawGutter(_respBox, _respGutter);

            _codeChip.Visibility = Visibility.Visible;
            Ui.Res(_codeChip, Border.BackgroundProperty, Theme.KWarnSoft);
            var chipT = _codeChip.Child as TextBlock;
            if (chipT != null)
            {
                chipT.Text = "失败";
                Ui.Res(chipT, TextBlock.ForegroundProperty, Theme.KWarn);
            }
            _respDetail.Text = "耗时 " + ms + " ms";
            UpdateCounts();
            UpdateTabBadges();
            SetStatus(false, "调用失败", msg);
        }

        void TogglePretty()
        {
            if (_rawBody.Length == 0) return;
            if (_pretty)
            {
                _respBox.Text = _rawBody;
                _pretty = false;
                _btnPretty.Content = "美化";
                DrawGutter(_respBox, _respGutter);
                return;
            }
            try
            {
                _respBox.Text = XmlParser.Pretty(XmlParser.Parse(_rawBody), 2);
                _pretty = true;
                _btnPretty.Content = "原始";
                DrawGutter(_respBox, _respGutter);
            }
            catch
            {
                Toast("内容解析不了，保持原样");
            }
        }

        static string SizeText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "0 B";
            int bytes = Encoding.UTF8.GetByteCount(s);
            if (bytes < 1024) return bytes + " B";
            return (bytes / 1024.0).ToString("F1") + " KB";
        }

        void CopyResponse()
        {
            if (_respTab == 0) Copy(_respBox.Text, "已复制响应体");
            else Copy(_respHdrBox.Text, "已复制响应头");
        }

        void SaveResponse()
        {
            string txt = _respBox.Text;
            if (string.IsNullOrEmpty(txt)) { Toast("还没有响应可保存"); return; }
            var dlg = new SaveFileDialog
            {
                Filter = "文本文件 (*.txt)|*.txt|全部文件 (*.*)|*.*",
                FileName = "soap-response.txt"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, _rawBody.Length > 0 ? _rawBody : txt, new UTF8Encoding(true));
                Toast("已保存 " + dlg.FileName);
            }
            catch (Exception ex)
            {
                Toast("保存失败：" + ex.Message);
            }
        }

        // ================= 状态栏 / 杂项 =================
        void UpdateTabBadges()
        {
            if (_tabHdr == null) return;
            _tabHdr.Content = "请求头 " + CountLines(_hdrBox.Text);
            _tabRHdr.Content = "响应头 " + CountLines(_respHdrBox.Text);
        }

        static int CountLines(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 0;
            foreach (var l in s.Split('\n')) if (l.Trim().Length > 0) n++;
            return n;
        }

        void UpdateCounts()
        {
            if (_stCount == null) return;
            _stCount.Text = "请求 " + (_soapBox.Text ?? "").Length + " · 响应 " + _rawBody.Length;
        }

        FrameworkElement BuildStatusBar()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);
            _stMsg = Ui.Txt("就绪", 11.5, false, true, false);
            g.Children.Add(Ui.Row(0, _dot, _stMsg));

            _stDetail = Ui.Muted("解析 WSDL → 选方法 → 填参数 → 发送", 11.5);
            _stDetail.Margin = new Thickness(10, 0, 10, 0);
            _stDetail.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(_stDetail, 1);
            g.Children.Add(_stDetail);

            _stCount = Ui.Muted("", 10.5);
            var right = Ui.Row(12, _stCount, Ui.Muted("Ctrl + Enter 发送", 10.5));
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

        void SetStatus(bool ok, string msg, string detail)
        {
            Ui.Res(_dot, Shape.FillProperty, ok ? Theme.KOk : Theme.KWarn);
            Ui.Res(_stMsg, TextBlock.ForegroundProperty, ok ? Theme.KText : Theme.KWarn);
            _stMsg.Text = msg;
            _stDetail.Text = detail ?? "";
        }

        void SetBusy(string msg, string detail)
        {
            Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);
            Ui.Res(_stMsg, TextBlock.ForegroundProperty, Theme.KText);
            _stMsg.Text = msg;
            _stDetail.Text = detail;
        }

        void Toast(string s) { SetStatus(true, s, ""); }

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
