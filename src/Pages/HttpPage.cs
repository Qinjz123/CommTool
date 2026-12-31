using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace CommTool
{
    /// <summary>
    /// HTTP 请求调试器（照原型做的上下布局）：
    /// 标题行（历史 / 保存 / 超时）→ 请求行（方法 + URL + 发送）→ 请求面板（参数键值表 / 请求头 / 请求体）→
    /// 响应面板（响应体带行号 / 响应头，状态芯片 + 耗时 / 大小 / 类型，美化 / 复制）→ 底部状态栏。
    /// 发送走后台线程，超时可调，界面不卡。
    /// </summary>
    public class HttpPage : Grid
    {
        const string SampleUrl = "http://127.0.0.1:8088/api/lis/result/upload";
        const string SampleHdr =
            "Content-Type: text/xml;charset=utf-8\n" +
            "Accept: application/xml";
        const string SampleBody =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
            "<request>\n" +
            "  <barcode>20261202001</barcode>\n" +
            "  <patient name=\"张三\" sex=\"男\" age=\"42\" />\n" +
            "</request>";

        TextBox _url, _bdyBox, _gqlQueryBox, _gqlVarsBox, _binPathBox, _respBox, _respHdrBox;
        Canvas _respGutter;
        Border _hdrPanel, _bdyPanel, _paramPanel, _respPanel, _respHdrPanel, _codeChip;
        Border _nonePanel, _formPanel, _urlFormPanel, _rawPanel, _binPanel, _gqlPanel;
        StackPanel _paramHost, _hdrHost, _formHost, _urlFormHost;
        TextBlock _paramAdd, _hdrAdd, _formAdd, _urlFormAdd;
        Button _sendBtn, _tabParam, _tabHdr, _tabBdy, _tabRBody, _tabRHdr, _btnPretty, _btnCopyReq, _btnCopyResp, _btnFmt;
        SelectBox _methodSel, _timeoutSel, _rawLangSel;
        TextBlock _respDetail, _stMsg, _stDetail, _stCount;
        Ellipse _dot;
        RowDefinition _reqContentRow;
        readonly Dictionary<string, Border> _modeBtns = new Dictionary<string, Border>();
        readonly List<HdrRow> _hdrRows = new List<HdrRow>();
        readonly List<FormRow> _formRows = new List<FormRow>();
        readonly List<FormRow> _urlRows = new List<FormRow>();

        int _reqTab;                      // 0=参数 1=请求头 2=请求体
        int _respTab;                     // 0=响应体 1=响应头
        bool _sending, _pretty;           // _pretty：响应区当前显示的是美化版
        string _bodyMode = "raw";         // none / form-data / x-www-form-urlencoded / raw / binary / GraphQL
        string _rawBody = "";             // 原始响应体，美化/原始来回切
        string _rawType = "";             // 响应 Content-Type，状态行显示
        string _lastKey = "";             // 去重：同一 URL 连发不重复进历史

        /// <summary>请求头表格的一行控件</summary>
        class HdrRow
        {
            public CheckBox On;
            public TextBox Key, Val, Desc;
        }

        /// <summary>form-data / urlencoded 表格的一行控件</summary>
        class FormRow
        {
            public CheckBox On;
            public TextBox Key, Val, Desc;
            public SelectBox Type;
            public Grid FileCell;
            public TextBox Path;
            public bool HasType;
        }

        public HttpPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 标题行
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 请求行
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 请求面板
            RowDefinitions.Add(new RowDefinition());                              // 响应面板
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 状态栏

            try
            {
                // 医院内网老机器常见只有 TLS1.0，新接口又要 1.2，全都打开
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)192 | (SecurityProtocolType)768 | (SecurityProtocolType)3072;
            }
            catch { }

            Children.Add(BuildTitle());

            var reqLine = BuildRequestLine();
            reqLine.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(reqLine, 1);
            Children.Add(reqLine);

            var reqPanel = BuildRequestPanel();
            reqPanel.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(reqPanel, 2);
            Children.Add(reqPanel);

            var respPanel = BuildResponsePanel();
            Grid.SetRow(respPanel, 3);
            Children.Add(respPanel);

            var st = BuildStatusBar();
            st.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(st, 4);
            Children.Add(st);

            Loaded += (s, e) =>
            {
                var c = Cfg.S.Http;
                _url.Text = c.Url ?? "";

                // 老版本的请求头是「每行 Name: Value」文本，没有勾选框；首次打开自动转成表格行
                if (c.HeaderRows == null || c.HeaderRows.Count == 0)
                    c.HeaderRows = ParseHeaderText(string.IsNullOrEmpty(c.Headers) ? SampleHdr : c.Headers);
                RebuildHeaderRows();

                _bdyBox.Text = c.Body ?? "";
                _binPathBox.Text = c.BinaryPath ?? "";
                _gqlQueryBox.Text = c.GqlQuery ?? "";
                _gqlVarsBox.Text = c.GqlVars ?? "";
                _rawLangSel.SelectedItem = c.RawLang ?? "自动";
                RebuildFormRows();
                RebuildUrlRows();
                _methodSel.SelectedItem = string.IsNullOrEmpty(c.Method) ? "POST" : c.Method;
                _timeoutSel.SelectedItem = TimeoutText(c.Timeout);
                RebuildParams();
                SelectBodyMode(string.IsNullOrEmpty(c.BodyMode) ? "raw" : c.BodyMode);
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
            chip.Child = Ui.Muted("GET / POST / PUT / DELETE", 10.5);

            var left = Ui.Row(0, Ui.Txt("HTTP 请求调试器", 15, false, true, false), chip);

            _timeoutSel = Ui.Combo(new string[] { "超时 10 秒", "超时 30 秒", "超时 60 秒", "超时 120 秒" }, "超时 30 秒", 100,
                t => { Cfg.S.Http.Timeout = ParseTimeout(t); Cfg.Save(); });
            var right = Ui.Row(6,
                Ui.Btn("历史", false, false, (s, e) => ShowHistory()),
                Ui.Btn("保存", false, false, (s, e) => SaveResponse()),
                _timeoutSel);

            return Ui.Panel(Ui.Bar(left, right), 4);
        }

        // ================= 请求行 =================
        FrameworkElement BuildRequestLine()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });  // 方法
            g.ColumnDefinitions.Add(new ColumnDefinition());                            // URL
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });  // 发送

            _methodSel = Ui.Combo(new string[] { "GET", "POST", "PUT", "DELETE" },
                string.IsNullOrEmpty(Cfg.S.Http.Method) ? "POST" : Cfg.S.Http.Method, 96,
                m => { Cfg.S.Http.Method = m; Cfg.Save(); });
            _methodSel.Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(_methodSel);

            _url = Ui.Input("", 0, true);
            _url.VerticalAlignment = VerticalAlignment.Center;
            _url.KeyDown += (s, e) => { if (e.Key == Key.Enter) { Send(); e.Handled = true; } };
            Grid.SetColumn(_url, 1);
            g.Children.Add(_url);

            _sendBtn = Ui.BtnPri("发送", (s, e) => Send());
            _sendBtn.Padding = new Thickness(22, 0, 22, 0);
            Grid.SetColumn(_sendBtn, 2);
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

        // ================= 请求面板 =================
        FrameworkElement BuildRequestPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _reqContentRow = new RowDefinition { Height = new GridLength(178) };
            g.RowDefinitions.Add(_reqContentRow);   // 固定高度，响应区占大头；body 表格模式时临时加高

            _tabParam = Ui.Btn("参数", true, true, (s, e) => SelectReqTab(0));
            _tabHdr = Ui.Btn("请求头", false, true, (s, e) => SelectReqTab(1));
            _tabBdy = Ui.Btn("请求体", false, true, (s, e) => SelectReqTab(2));
            _btnFmt = Ui.Btn("格式化", false, true, (s, e) => FormatBody());
            _btnCopyReq = Ui.Btn("复制", false, true, (s, e) => CopyRequest());
            var head = Ui.Bar(Ui.Row(6, _tabParam, _tabHdr, _tabBdy), Ui.Row(6, _btnFmt, _btnCopyReq));
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            var host = new Grid();
            _paramPanel = BuildParams();
            _hdrPanel = BuildHeaderTable();
            _bdyPanel = BuildBodyPanel();
            host.Children.Add(_paramPanel);
            host.Children.Add(_hdrPanel);
            host.Children.Add(_bdyPanel);
            Grid.SetRow(host, 1);
            g.Children.Add(host);

            return Ui.Panel(g, 12);
        }

        /// <summary>参数键值表：勾选 + 键 + 值 + 删除，底部「+ 添加一行」。</summary>
        Border BuildParams()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _paramHost = new StackPanel();
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _paramHost,
                Padding = new Thickness(0),
                Focusable = false
            };
            g.Children.Add(scroll);

            _paramAdd = Ui.Muted("＋ 添加一行", 11.5);
            _paramAdd.Margin = new Thickness(2, 6, 0, 2);
            _paramAdd.Cursor = Cursors.Hand;
            _paramAdd.MouseLeftButtonUp += (s, e) => { AddParamRow("", "", true); SaveParams(); e.Handled = true; };
            Grid.SetRow(_paramAdd, 1);
            g.Children.Add(_paramAdd);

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

        void RebuildParams()
        {
            _paramHost.Children.Clear();
            var list = Cfg.S.Http.Params;
            if (list == null || list.Count == 0) { AddParamRow("", "", true); return; }
            foreach (var p in list) AddParamRow(p.Key, p.Value, p.On);
        }

        void AddParamRow(string key, string val, bool on)
        {
            var row = new Border { Padding = new Thickness(2, 2, 2, 2) };
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });

            var cb = Ui.Chk("", on, null);
            cb.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(cb);

            var keyTb = Ui.Input(key, 0, false);
            keyTb.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(keyTb, 2);
            g.Children.Add(keyTb);

            var valTb = Ui.Input(val, 0, false);
            valTb.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(valTb, 4);
            g.Children.Add(valTb);

            var del = Ui.Txt("×", 13, true, false, false);
            del.Cursor = Cursors.Hand;
            del.HorizontalAlignment = HorizontalAlignment.Center;
            del.VerticalAlignment = VerticalAlignment.Center;
            del.MouseLeftButtonUp += (s, e) =>
            {
                if (_paramHost.Children.Count <= 1) AddParamRow("", "", true);
                _paramHost.Children.Remove(row);
                SaveParams();
                e.Handled = true;
            };
            Grid.SetColumn(del, 5);
            g.Children.Add(del);

            row.Child = g;
            keyTb.TextChanged += (s, e) => SaveParams();
            valTb.TextChanged += (s, e) => SaveParams();
            cb.Click += (s, e) => SaveParams();
            _paramHost.Children.Add(row);
        }

        /// <summary>把参数表收进配置（勾选行 + 空行都记，保序）。</summary>
        void SaveParams()
        {
            if (_paramHost == null) return;
            var list = new List<HttpParam>();
            foreach (Border row in _paramHost.Children)
            {
                var g = row.Child as Grid;
                if (g == null || g.Children.Count < 3) continue;
                var cb = g.Children[0] as CheckBox;
                var keyTb = g.Children[1] as TextBox;
                var valTb = g.Children[2] as TextBox;
                if (cb == null || keyTb == null || valTb == null) continue;
                list.Add(new HttpParam { Key = keyTb.Text, Value = valTb.Text, On = cb.IsChecked == true });
            }
            Cfg.S.Http.Params = list;
            Cfg.Save();
        }

        /// <summary>把勾选的参数拼成查询串。</summary>
        string BuildQuery()
        {
            SaveParams();
            var sb = new StringBuilder();
            foreach (Border row in _paramHost.Children)
            {
                var g = row.Child as Grid;
                if (g == null || g.Children.Count < 3) continue;
                var cb = g.Children[0] as CheckBox;
                var keyTb = g.Children[1] as TextBox;
                var valTb = g.Children[2] as TextBox;
                if (cb == null || keyTb == null || valTb == null) continue;
                if (cb.IsChecked != true || keyTb.Text.Trim().Length == 0) continue;
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(keyTb.Text.Trim()));
                if (valTb.Text.Length > 0) sb.Append('=').Append(Uri.EscapeDataString(valTb.Text));
            }
            return sb.ToString();
        }

        void SelectReqTab(int tab)
        {
            _reqTab = tab;
            _tabParam.Style = Ui.BtnStyle(tab == 0, true);
            _tabHdr.Style = Ui.BtnStyle(tab == 1, true);
            _tabBdy.Style = Ui.BtnStyle(tab == 2, true);
            _paramPanel.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
            _hdrPanel.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
            _bdyPanel.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
            if (_reqContentRow != null)
                _reqContentRow.Height = new GridLength(tab == 2 && _bodyMode != "none" ? 246 : 178);
            UpdateTabBadges();
        }

        // ================= 请求头表格（Postman 风格） =================
        static TextBox CellInput(string text, bool mono)
        {
            var tb = Ui.Input(text, 0, mono);
            tb.Height = 26;
            tb.BorderThickness = new Thickness(0);
            tb.Padding = new Thickness(6, 0, 6, 0);
            return tb;
        }

        static TextBlock CellHead(string text)
        {
            var t = Ui.Txt(text, 11, true, false, false);
            t.Margin = new Thickness(6, 0, 6, 0);
            return t;
        }

        static TextBlock CellDel(MouseButtonEventHandler click)
        {
            var t = Ui.Txt("×", 13, true, false, false);
            t.Cursor = Cursors.Hand;
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            t.MouseLeftButtonUp += click;
            return t;
        }

        static void AddCols(Grid g, GridLength[] widths)
        {
            foreach (var w in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        }

        static GridLength[] HeaderCols()
        {
            return new[]
            {
                new GridLength(26), new GridLength(1.3, GridUnitType.Star),
                new GridLength(1.7, GridUnitType.Star), new GridLength(1.0, GridUnitType.Star),
                new GridLength(26)
            };
        }

        static GridLength[] FormCols()
        {
            return new[]
            {
                new GridLength(26), new GridLength(110), new GridLength(78),
                new GridLength(1.4, GridUnitType.Star), new GridLength(90), new GridLength(26)
            };
        }

        /// <summary>表格外壳：列标题 + 可滚动的行 + 「添加一行」。</summary>
        static Border BuildTableShell(string[] heads, GridLength[] widths, out StackPanel host, out TextBlock add, Action onAdd)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var headGrid = new Grid();
            AddCols(headGrid, widths);
            for (int i = 0; i < heads.Length; i++)
            {
                var t = CellHead(heads[i]);
                Grid.SetColumn(t, i);
                headGrid.Children.Add(t);
            }
            headGrid.Margin = new Thickness(2, 0, 2, 4);
            g.Children.Add(headGrid);

            host = new StackPanel();
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = host,
                Focusable = false
            };
            Grid.SetRow(scroll, 1);
            g.Children.Add(scroll);

            add = Ui.Muted("＋ 添加一行", 11.5);
            add.Margin = new Thickness(2, 6, 0, 2);
            add.Cursor = Cursors.Hand;
            add.MouseLeftButtonUp += (s, e) => { onAdd(); e.Handled = true; };
            Grid.SetRow(add, 2);
            g.Children.Add(add);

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

        Border BuildHeaderTable()
        {
            return BuildTableShell(
                new[] { "", "Key", "Value", "Description", "" }, HeaderCols(),
                out _hdrHost, out _hdrAdd,
                () => { AddHeaderRow("", "", "", true); SaveHeaders(); });
        }

        void RebuildHeaderRows()
        {
            _hdrHost.Children.Clear();
            _hdrRows.Clear();
            var list = Cfg.S.Http.HeaderRows;
            if (list == null || list.Count == 0) { AddHeaderRow("", "", "", true); return; }
            foreach (var p in list) AddHeaderRow(p.Key ?? "", p.Value ?? "", p.Desc ?? "", p.On);
        }

        void AddHeaderRow(string key, string val, string desc, bool on)
        {
            var g = new Grid();
            AddCols(g, HeaderCols());

            var cb = Ui.Chk("", on, null);
            cb.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(cb);

            var kt = CellInput(key, false);
            Grid.SetColumn(kt, 1);
            g.Children.Add(kt);
            var vt = CellInput(val, false);
            Grid.SetColumn(vt, 2);
            g.Children.Add(vt);
            var dt = CellInput(desc, false);
            Grid.SetColumn(dt, 3);
            g.Children.Add(dt);

            Border border = null;
            HdrRow r = null;
            var del = CellDel((s, e) =>
            {
                _hdrRows.Remove(r);
                if (border != null) _hdrHost.Children.Remove(border);
                if (_hdrRows.Count == 0) AddHeaderRow("", "", "", true);
                SaveHeaders();
                e.Handled = true;
            });
            Grid.SetColumn(del, 4);
            g.Children.Add(del);

            border = new Border { Padding = new Thickness(2, 1, 2, 1), Child = g };
            r = new HdrRow { On = cb, Key = kt, Val = vt, Desc = dt };
            cb.Click += (s, e) => SaveHeaders();
            kt.TextChanged += (s, e) => SaveHeaders();
            vt.TextChanged += (s, e) => SaveHeaders();
            dt.TextChanged += (s, e) => SaveHeaders();
            _hdrRows.Add(r);
            _hdrHost.Children.Add(border);
        }

        /// <summary>勾选且填了 Key 的行才发出去；Value 允许含冒号，不再按行文本切割。</summary>
        string BuildHeaderText()
        {
            var sb = new StringBuilder();
            foreach (var r in _hdrRows)
            {
                if (r.On.IsChecked != true) continue;
                string k = (r.Key.Text ?? "").Trim();
                if (k.Length == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(k).Append(": ").Append(r.Val.Text ?? "");
            }
            return sb.ToString();
        }

        static List<HttpHdr> ParseHeaderText(string text)
        {
            var list = new List<HttpHdr>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (var line in text.Split('\n'))
            {
                string s = line.Trim('\r', ' ');
                if (s.Length == 0) continue;
                int p = s.IndexOf(':');
                if (p <= 0) continue;
                list.Add(new HttpHdr { Key = s.Substring(0, p).Trim(), Value = s.Substring(p + 1).Trim(), On = true });
            }
            if (list.Count == 0) list.Add(new HttpHdr());
            return list;
        }

        void SaveHeaders()
        {
            var list = new List<HttpHdr>();
            foreach (var r in _hdrRows)
                list.Add(new HttpHdr
                {
                    Key = r.Key.Text ?? "",
                    Value = r.Val.Text ?? "",
                    Desc = r.Desc.Text ?? "",
                    On = r.On.IsChecked == true
                });
            Cfg.S.Http.HeaderRows = list;
            Cfg.S.Http.Headers = BuildHeaderText();
            Cfg.Save();
            UpdateTabBadges();
            UpdateCounts();
        }

        // ================= 请求体：六种模式 =================
        Border MakeHintPanel(string text)
        {
            var t = Ui.Muted(text, 12);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            var b = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                MinHeight = 100,
                Child = t
            };
            Ui.Res(b, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(b, Border.BorderBrushProperty, Theme.KLine);
            return b;
        }

        Border MakeModeBtn(string text, string mode)
        {
            var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(dot, Shape.FillProperty, Theme.KMuted);
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(dot);
            sp.Children.Add(Ui.Txt(text, 11.5, false, false, false));
            var b = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 4, 9, 4),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                Child = sp
            };
            b.MouseLeftButtonUp += (s, e) => { SelectBodyMode(mode); e.Handled = true; };
            _modeBtns[mode] = b;
            return b;
        }

        Border BuildBodyPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            _rawLangSel = Ui.Combo(
                new[] { "自动", "Text", "JSON", "XML", "JavaScript", "HTML" },
                Cfg.S.Http.RawLang ?? "自动", 104,
                l => { Cfg.S.Http.RawLang = l; Cfg.Save(); });
            var modes = Ui.Row(10,
                MakeModeBtn("none", "none"),
                MakeModeBtn("form-data", "form-data"),
                MakeModeBtn("x-www-form-urlencoded", "x-www-form-urlencoded"),
                MakeModeBtn("raw", "raw"),
                MakeModeBtn("binary", "binary"),
                MakeModeBtn("GraphQL", "GraphQL"));
            var bar = Ui.Bar(modes, _rawLangSel);
            bar.Margin = new Thickness(0, 0, 0, 6);
            g.Children.Add(bar);

            var host = new Grid();
            _nonePanel = MakeHintPanel("此请求不带请求体（GET 一般选 none）");
            _formPanel = BuildFormTableShell(false);
            _urlFormPanel = BuildFormTableShell(true);
            _rawPanel = MakePlainEditor(out _bdyBox);
            _bdyBox.TextChanged += (s, e) => { Cfg.S.Http.Body = _bdyBox.Text ?? ""; UpdateCounts(); };
            _bdyBox.PreviewKeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { Send(); e.Handled = true; }
                else if (e.Key == Key.Tab)
                {
                    int p = _bdyBox.SelectionStart;
                    _bdyBox.Text = _bdyBox.Text.Insert(p, "  ");
                    _bdyBox.SelectionStart = p + 2;
                    e.Handled = true;
                }
            };
            _binPanel = BuildBinaryPanel();
            _gqlPanel = BuildGraphQLPanel();
            host.Children.Add(_nonePanel);
            host.Children.Add(_formPanel);
            host.Children.Add(_urlFormPanel);
            host.Children.Add(_rawPanel);
            host.Children.Add(_binPanel);
            host.Children.Add(_gqlPanel);
            Grid.SetRow(host, 1);
            g.Children.Add(host);

            var box = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
                Child = g
            };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface2);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            return box;
        }

        void SelectBodyMode(string mode)
        {
            if (string.IsNullOrEmpty(mode)) mode = "raw";
            _bodyMode = mode;
            foreach (var kv in _modeBtns)
            {
                bool on = kv.Key == mode;
                Ui.Res(kv.Value, Border.BackgroundProperty, on ? Theme.KAccentSoft : Theme.KSurface);
                Ui.Res(kv.Value, Border.BorderBrushProperty, on ? Theme.KAccentLine : Theme.KLine);
                var sp = kv.Value.Child as StackPanel;
                var dot = sp != null && sp.Children.Count > 0 ? sp.Children[0] as Ellipse : null;
                if (dot != null) Ui.Res(dot, Shape.FillProperty, on ? Theme.KAccent : Theme.KMuted);
            }
            _nonePanel.Visibility = mode == "none" ? Visibility.Visible : Visibility.Collapsed;
            _formPanel.Visibility = mode == "form-data" ? Visibility.Visible : Visibility.Collapsed;
            _urlFormPanel.Visibility = mode == "x-www-form-urlencoded" ? Visibility.Visible : Visibility.Collapsed;
            _rawPanel.Visibility = mode == "raw" ? Visibility.Visible : Visibility.Collapsed;
            _binPanel.Visibility = mode == "binary" ? Visibility.Visible : Visibility.Collapsed;
            _gqlPanel.Visibility = mode == "GraphQL" ? Visibility.Visible : Visibility.Collapsed;
            _rawLangSel.Visibility = mode == "raw" ? Visibility.Visible : Visibility.Collapsed;
            Cfg.S.Http.BodyMode = mode;
            Cfg.Save();
            if (_reqContentRow != null && _reqTab == 2)
                _reqContentRow.Height = new GridLength(mode == "none" ? 178 : 246);
            UpdateCounts();
        }

        Border BuildFormTableShell(bool url)
        {
            StackPanel host;
            TextBlock add;
            var box = BuildTableShell(
                new[] { "", "Key", url ? "" : "Type", "Value", "Description", "" }, FormCols(),
                out host, out add,
                () =>
                {
                    if (url) { AddFormRow(_urlRows, _urlFormHost, true, "", "", "Text", true); SaveUrlRows(); }
                    else { AddFormRow(_formRows, _formHost, false, "", "", "Text", true); SaveFormRows(); }
                });
            if (url) { _urlFormHost = host; _urlFormAdd = add; }
            else { _formHost = host; _formAdd = add; }
            return box;
        }

        void RebuildFormRows()
        {
            _formHost.Children.Clear();
            _formRows.Clear();
            var list = Cfg.S.Http.FormRows;
            if (list == null || list.Count == 0) { AddFormRow(_formRows, _formHost, false, "", "", "Text", true); return; }
            foreach (var p in list) AddFormRow(_formRows, _formHost, false, p.Key ?? "", ValueOf(p), p.Type ?? "Text", p.On);
        }

        void RebuildUrlRows()
        {
            _urlFormHost.Children.Clear();
            _urlRows.Clear();
            var list = Cfg.S.Http.UrlRows;
            if (list == null || list.Count == 0) { AddFormRow(_urlRows, _urlFormHost, true, "", "", "Text", true); return; }
            foreach (var p in list) AddFormRow(_urlRows, _urlFormHost, true, p.Key ?? "", p.Value ?? "", "Text", p.On);
        }

        void AddFormRow(List<FormRow> rows, StackPanel host, bool url, string key, string val, string type, bool on)
        {
            var g = new Grid();
            AddCols(g, FormCols());

            var cb = Ui.Chk("", on, null);
            cb.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(cb);

            var kt = CellInput(key, false);
            Grid.SetColumn(kt, 1);
            g.Children.Add(kt);

            var r = new FormRow { On = cb, Key = kt, HasType = !url };
            if (url)
            {
                var empty = Ui.Txt("", 11, true, false, false);
                Grid.SetColumn(empty, 2);
                g.Children.Add(empty);
            }
            else
            {
                r.Type = Ui.Combo(new[] { "Text", "File" }, string.IsNullOrEmpty(type) ? "Text" : type, 70,
                    t => { SyncFormValueCell(r); SaveFormList(_formRows, false); });
                Grid.SetColumn(r.Type, 2);
                g.Children.Add(r.Type);
            }

            r.Val = CellInput(val, false);
            Grid.SetColumn(r.Val, 3);
            g.Children.Add(r.Val);

            r.FileCell = new Grid();
            r.FileCell.ColumnDefinitions.Add(new ColumnDefinition());
            r.FileCell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            r.Path = CellInput(val, false);
            r.FileCell.Children.Add(r.Path);
            var pick = Ui.Btn("选择", false, true, (s, e) =>
            {
                var dlg = new OpenFileDialog { Title = "选择要随表单上传的文件", Filter = "所有文件 (*.*)|*.*" };
                if (dlg.ShowDialog() == true)
                {
                    r.Path.Text = dlg.FileName;
                    SaveFormList(_formRows, false);
                }
            });
            pick.Margin = new Thickness(6, 0, 0, 0);
            pick.Height = 24;
            Grid.SetColumn(pick, 1);
            r.FileCell.Children.Add(pick);
            Grid.SetColumn(r.FileCell, 3);
            g.Children.Add(r.FileCell);

            r.Desc = CellInput("", false);
            Grid.SetColumn(r.Desc, 4);
            g.Children.Add(r.Desc);

            Border border = null;
            var del = CellDel((s, e) =>
            {
                rows.Remove(r);
                if (border != null) host.Children.Remove(border);
                if (rows.Count == 0) AddFormRow(rows, host, url, "", "", "Text", true);
                if (url) SaveUrlRows(); else SaveFormRows();
                e.Handled = true;
            });
            Grid.SetColumn(del, 5);
            g.Children.Add(del);

            border = new Border { Padding = new Thickness(2, 1, 2, 1), Child = g };
            cb.Click += (s, e) => { if (url) SaveUrlRows(); else SaveFormRows(); };
            kt.TextChanged += (s, e) => { if (url) SaveUrlRows(); else SaveFormRows(); };
            r.Val.TextChanged += (s, e) => { if (url) SaveUrlRows(); else SaveFormRows(); };
            r.Path.TextChanged += (s, e) => SaveFormList(_formRows, false);
            r.Desc.TextChanged += (s, e) => { if (url) SaveUrlRows(); else SaveFormRows(); };

            rows.Add(r);
            host.Children.Add(border);
            SyncFormValueCell(r);
        }

        /// <summary>form-data 的 Value 单元格在文本 / 文件选择之间切换。</summary>
        static void SyncFormValueCell(FormRow r)
        {
            bool file = r.HasType && r.Type != null && r.Type.SelectedItem == "File";
            r.Val.Visibility = file ? Visibility.Collapsed : Visibility.Visible;
            r.FileCell.Visibility = file ? Visibility.Visible : Visibility.Collapsed;
        }

        static string ValueOf(HttpForm p)
        {
            return p.Type == "File" ? (p.Value ?? "") : (p.Value ?? "");
        }

        void SaveFormRows() { SaveFormList(_formRows, false); }
        void SaveUrlRows() { SaveFormList(_urlRows, true); }

        void SaveFormList(List<FormRow> rows, bool url)
        {
            var list = new List<HttpForm>();
            foreach (var r in rows)
            {
                bool file = r.HasType && r.Type != null && r.Type.SelectedItem == "File";
                list.Add(new HttpForm
                {
                    Key = r.Key.Text ?? "",
                    Value = file ? (r.Path.Text ?? "") : (r.Val.Text ?? ""),
                    Type = r.HasType && r.Type != null ? r.Type.SelectedItem : "Text",
                    Desc = r.Desc.Text ?? "",
                    On = r.On.IsChecked == true
                });
            }
            if (url) Cfg.S.Http.UrlRows = list; else Cfg.S.Http.FormRows = list;
            Cfg.Save();
            UpdateCounts();
        }

        Border BuildBinaryPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _binPathBox = CellInput("", false);
            _binPathBox.Height = 30;
            row.Children.Add(_binPathBox);
            var pick = Ui.Btn("选择文件", false, true, (s, e) =>
            {
                var dlg = new OpenFileDialog { Title = "选择要作为请求体发送的文件", Filter = "所有文件 (*.*)|*.*" };
                if (dlg.ShowDialog() == true)
                {
                    _binPathBox.Text = dlg.FileName;
                    Cfg.S.Http.BinaryPath = _binPathBox.Text;
                    Cfg.Save();
                    UpdateCounts();
                }
            });
            pick.Margin = new Thickness(8, 0, 0, 0);
            Grid.SetColumn(pick, 1);
            row.Children.Add(pick);
            g.Children.Add(row);
            var hint = Ui.Muted("会把整个文件按原始字节发送，Content-Type 默认 application/octet-stream", 11);
            hint.Margin = new Thickness(2, 8, 0, 0);
            Grid.SetRow(hint, 1);
            g.Children.Add(hint);

            var box = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(10), Child = g };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            _binPathBox.TextChanged += (s, e) => { Cfg.S.Http.BinaryPath = _binPathBox.Text ?? ""; Cfg.Save(); UpdateCounts(); };
            return box;
        }

        Border BuildGraphQLPanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            var l1 = Ui.Label("Query");
            Grid.SetRow(l1, 0);
            g.Children.Add(l1);
            var q = MakePlainEditor(out _gqlQueryBox);
            _gqlQueryBox.MinHeight = 70;
            _gqlQueryBox.TextChanged += (s, e) => { Cfg.S.Http.GqlQuery = _gqlQueryBox.Text ?? ""; Cfg.Save(); UpdateCounts(); };
            Grid.SetRow(q, 1);
            g.Children.Add(q);

            var l2 = Ui.Label("Variables（JSON，可留空）");
            l2.Margin = new Thickness(0, 8, 0, 4);
            Grid.SetRow(l2, 2);
            g.Children.Add(l2);
            var v = MakePlainEditor(out _gqlVarsBox);
            _gqlVarsBox.MinHeight = 60;
            _gqlVarsBox.TextChanged += (s, e) => { Cfg.S.Http.GqlVars = _gqlVarsBox.Text ?? ""; Cfg.Save(); UpdateCounts(); };
            Grid.SetRow(v, 3);
            g.Children.Add(v);

            var box = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(8), Child = g };
            Ui.Res(box, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            return box;
        }

        // ================= 响应面板 =================
        FrameworkElement BuildResponsePanel()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // tab 行
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 状态行
            g.RowDefinitions.Add(new RowDefinition());                              // 内容

            _tabRBody = Ui.Btn("响应体", true, true, (s, e) => SelectRespTab(0));
            _tabRHdr = Ui.Btn("响应头", false, true, (s, e) => SelectRespTab(1));
            _btnPretty = Ui.Btn("美化", false, true, (s, e) => TogglePretty());
            _btnPretty.Visibility = Visibility.Collapsed;
            _btnCopyResp = Ui.Btn("复制", false, true, (s, e) => CopyResponse());
            var head = Ui.Bar(Ui.Row(6, _tabRBody, _tabRHdr), Ui.Row(6, _btnPretty, _btnCopyResp));
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);

            // 状态芯片行：200 OK · 耗时 · 大小 · 类型
            var statRow = Ui.Row(0, _codeChip = BuildStatChip(), _respDetail = Ui.Muted("发送后这里显示耗时 / 大小 / 类型", 11));
            _respDetail.VerticalAlignment = VerticalAlignment.Center;
            _respDetail.Margin = new Thickness(10, 0, 0, 0);
            statRow.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(statRow, 1);
            g.Children.Add(statRow);

            var host = new Grid();
            _respPanel = MakeCodeEditor(out _respBox);
            _respBox.IsReadOnly = true;
            _respHdrPanel = MakePlainEditor(out _respHdrBox);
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
        /// <summary>普通编辑器（请求头 / 请求体 / 响应头）：边框 + 透明文本框。</summary>
        Border MakePlainEditor(out TextBox tb)
        {
            tb = BuildTextBox();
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

        /// <summary>带行号槽的代码编辑器（响应体）。</summary>
        Border MakeCodeEditor(out TextBox tb)
        {
            tb = BuildTextBox();
            var box = WrapCode(tb);
            return box;
        }

        Border WrapCode(TextBox tb)
        {
            tb.TextChanged += (s, e) => DrawGutter(tb, _respGutter);
            tb.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => DrawGutter(tb, _respGutter)));
            tb.SizeChanged += (s, e) => DrawGutter(tb, _respGutter);

            _respGutter = new Canvas { ClipToBounds = true, Background = Brushes.Transparent, Width = 40 };
            var gb = new Border { CornerRadius = new CornerRadius(8, 0, 0, 8), Child = _respGutter };
            Ui.Res(gb, Border.BackgroundProperty, Theme.KSurface2);

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(gb);
            Grid.SetColumn(tb, 1);
            g.Children.Add(tb);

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

        TextBox BuildTextBox()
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
                MinHeight = 110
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
            var ft = new FormattedText("汉Ag", CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(Ui.Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                tb.FontSize, Brushes.Black);
            return Math.Ceiling(ft.Height);
        }

        /// <summary>行号只画可见的那几十行。</summary>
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

        // ================= 发送 =================
        /// <summary>发送前从界面抓一份纯数据快照，后台线程只碰这份快照不碰控件。</summary>
        class BodySpec
        {
            public string Mode, RawText, RawLang, BinaryPath, GqlQuery, GqlVars;
            public List<HttpForm> Form, Url;
        }

        BodySpec MakeBodySpec()
        {
            SaveFormRows();
            SaveUrlRows();
            return new BodySpec
            {
                Mode = _bodyMode,
                RawText = _bdyBox.Text ?? "",
                RawLang = _rawLangSel.SelectedItem ?? "自动",
                BinaryPath = _binPathBox.Text ?? "",
                GqlQuery = _gqlQueryBox.Text ?? "",
                GqlVars = _gqlVarsBox.Text ?? "",
                Form = new List<HttpForm>(Cfg.S.Http.FormRows ?? new List<HttpForm>()),
                Url = new List<HttpForm>(Cfg.S.Http.UrlRows ?? new List<HttpForm>())
            };
        }

        static string FormQuery(List<HttpForm> rows)
        {
            var sb = new StringBuilder();
            if (rows == null) return "";
            foreach (var p in rows)
            {
                if (!p.On) continue;
                string k = (p.Key ?? "").Trim();
                if (k.Length == 0) continue;
                if (sb.Length > 0) sb.Append('&');
                sb.Append(Uri.EscapeDataString(k));
                if (!string.IsNullOrEmpty(p.Value)) sb.Append('=').Append(Uri.EscapeDataString(p.Value));
            }
            return sb.ToString();
        }

        static string BodyDisplay(BodySpec b)
        {
            if (b == null) return "";
            switch (b.Mode)
            {
                case "none": return "";
                case "form-data":
                case "x-www-form-urlencoded":
                    var rows = b.Mode == "form-data" ? b.Form : b.Url;
                    var sb = new StringBuilder();
                    if (rows != null)
                    {
                        foreach (var p in rows)
                        {
                            if (!p.On || string.IsNullOrEmpty(p.Key)) continue;
                            if (sb.Length > 0) sb.Append('\n');
                            sb.Append(p.Key).Append(": ").Append(p.Value ?? "");
                        }
                    }
                    return sb.ToString();
                case "binary": return b.BinaryPath ?? "";
                case "GraphQL": return (b.GqlQuery ?? "") + "\n" + (b.GqlVars ?? "");
                default: return b.RawText ?? "";
            }
        }

        static bool HasExplicitContentType(string headers)
        {
            if (string.IsNullOrEmpty(headers)) return false;
            foreach (var line in headers.Split('\n'))
            {
                int p = line.IndexOf(':');
                if (p > 0 && line.Substring(0, p).Trim().Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        static string RawContentType(string lang, string text)
        {
            switch (lang)
            {
                case "Text": return "text/plain;charset=utf-8";
                case "JSON": return "application/json;charset=utf-8";
                case "XML": return "text/xml;charset=utf-8";
                case "JavaScript": return "application/javascript;charset=utf-8";
                case "HTML": return "text/html;charset=utf-8";
                default:
                    return (text ?? "").TrimStart().StartsWith("<")
                        ? "text/xml;charset=utf-8"
                        : "application/x-www-form-urlencoded";
            }
        }

        static string EscapedPart(string s)
        {
            return (s ?? "").Replace("\"", "%22").Replace("\r", "").Replace("\n", " ");
        }

        static void WritePart(Stream s, string text, Encoding enc)
        {
            byte[] b = enc.GetBytes(text);
            s.Write(b, 0, b.Length);
        }

        static byte[] BuildMultipart(List<HttpForm> rows, out string contentType)
        {
            string boundary = "----CommTool" + Guid.NewGuid().ToString("N");
            contentType = "multipart/form-data; boundary=" + boundary;
            var ascii = Encoding.ASCII;
            using (var ms = new MemoryStream())
            {
                if (rows != null)
                {
                    foreach (var p in rows)
                    {
                        if (!p.On) continue;
                        string key = (p.Key ?? "").Trim();
                        if (key.Length == 0) continue;
                        bool file = p.Type == "File";
                        var sb = new StringBuilder();
                        sb.Append("--").Append(boundary).Append("\r\n");
                        sb.Append("Content-Disposition: form-data; name=\"").Append(EscapedPart(key)).Append("\"");
                        if (file) sb.Append("; filename=\"").Append(EscapedPart(System.IO.Path.GetFileName(p.Value ?? ""))).Append("\"");
                        sb.Append("\r\n");
                        if (file) sb.Append("Content-Type: application/octet-stream\r\n");
                        sb.Append("\r\n");
                        WritePart(ms, sb.ToString(), ascii);

                        if (file)
                        {
                            string path = p.Value ?? "";
                            if (!File.Exists(path)) throw new Exception("form-data 文件不存在：" + path);
                            byte[] bytes = File.ReadAllBytes(path);
                            ms.Write(bytes, 0, bytes.Length);
                        }
                        else WritePart(ms, p.Value ?? "", new UTF8Encoding(false));
                        WritePart(ms, "\r\n", ascii);
                    }
                }
                WritePart(ms, "--" + boundary + "--\r\n", ascii);
                return ms.ToArray();
            }
        }

        static string BuildGraphQL(BodySpec b)
        {
            var js = new JavaScriptSerializer();
            string vars = (b.GqlVars ?? "").Trim();
            if (vars.Length == 0) vars = "{}";
            else
            {
                try { vars = js.Serialize(js.Deserialize<object>(vars)); }
                catch { throw new Exception("GraphQL Variables 不是合法 JSON"); }
            }
            return "{\"query\":" + js.Serialize(b.GqlQuery ?? "") + ",\"variables\":" + vars + "}";
        }

        /// <summary>按 body 模式写出字节流；用户在请求头里显式给了 Content-Type 就不覆盖。</summary>
        static void WriteBody(HttpWebRequest req, BodySpec b, string headers, string method)
        {
            if (b.Mode == "none" || method == "GET")
            {
                if (method == "POST" || method == "PUT") req.ContentLength = 0;
                return;
            }

            byte[] data;
            string ct = null;
            switch (b.Mode)
            {
                case "form-data":
                    data = BuildMultipart(b.Form, out ct);
                    break;
                case "x-www-form-urlencoded":
                    data = new UTF8Encoding(false).GetBytes(FormQuery(b.Url));
                    ct = "application/x-www-form-urlencoded;charset=utf-8";
                    break;
                case "binary":
                    string path = b.BinaryPath ?? "";
                    if (path.Length == 0) throw new Exception("binary 模式还没选文件");
                    if (!File.Exists(path)) throw new Exception("文件不存在：" + path);
                    data = File.ReadAllBytes(path);
                    ct = "application/octet-stream";
                    break;
                case "GraphQL":
                    data = new UTF8Encoding(false).GetBytes(BuildGraphQL(b));
                    ct = "application/json;charset=utf-8";
                    break;
                default:
                    data = new UTF8Encoding(false).GetBytes(b.RawText ?? "");
                    ct = RawContentType(b.RawLang, b.RawText);
                    break;
            }

            // form-data 的 boundary 必须由程序自己生成，urlencoded / binary / GraphQL 同理，
            // 防止请求头表里手填的旧 Content-Type 把编码方式带偏。
            bool fixedType = b.Mode == "form-data" || b.Mode == "x-www-form-urlencoded"
                || b.Mode == "binary" || b.Mode == "GraphQL";
            if ((fixedType || !HasExplicitContentType(headers)) && !string.IsNullOrEmpty(ct)) req.ContentType = ct;
            req.ContentLength = data.Length;
            using (var rs = req.GetRequestStream()) rs.Write(data, 0, data.Length);
        }

        void Send()
        {
            if (_sending) { Toast("正在请求中…"); return; }
            string url = (_url.Text ?? "").Trim();
            if (url.Length == 0) { Toast("先填 URL"); _url.Focus(); return; }
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "http://" + url;

            string query = BuildQuery();
            if (query.Length > 0) url = url + (url.Contains("?") ? "&" : "?") + query;

            string method = _methodSel.SelectedItem;
            string headers = BuildHeaderText();
            BodySpec spec = MakeBodySpec();
            string body = BodyDisplay(spec);
            int timeout = Cfg.S.Http.Timeout > 0 ? Cfg.S.Http.Timeout : 30;

            _sending = true;
            _sendBtn.IsEnabled = false;
            SetBusy("请求中…", method + " " + url);
            SaveRequest();

            var sw = Stopwatch.StartNew();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string raw = "", respHdrs = "", statusTxt = "", contentType = "", err = "";
                bool ok = false;
                int code = 0;
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.Method = method;
                    req.Timeout = timeout * 1000;
                    req.ReadWriteTimeout = timeout * 1000;
                    req.AllowAutoRedirect = true;
                    req.KeepAlive = true;
                    ApplyHeaders(req, headers);
                    WriteBody(req, spec, headers, method);

                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        code = (int)resp.StatusCode;
                        statusTxt = (int)resp.StatusCode + " " + resp.StatusDescription;
                        respHdrs = resp.Headers.ToString();
                        contentType = resp.ContentType ?? "";
                        raw = ReadAll(resp);
                    }
                    ok = true;
                }
                catch (WebException ex)
                {
                    var resp = ex.Response as HttpWebResponse;
                    if (resp != null)
                    {
                        // 4xx/5xx 也算拿到响应，照常展示
                        code = (int)resp.StatusCode;
                        statusTxt = (int)resp.StatusCode + " " + resp.StatusDescription;
                        respHdrs = resp.Headers.ToString();
                        contentType = resp.ContentType ?? "";
                        raw = ReadAll(resp);
                        ok = true;
                    }
                    else
                    {
                        err = Describe(ex);
                    }
                }
                catch (Exception ex)
                {
                    err = Describe(ex);
                }
                sw.Stop();
                long ms = sw.ElapsedMilliseconds;

                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _sending = false;
                    _sendBtn.IsEnabled = true;
                    if (ok)
                    {
                        ShowResponse(new Resp { Code = code, Status = statusTxt, Headers = respHdrs, Body = raw, Type = contentType, Ms = ms, Url = url, Method = method });
                        AddHistory(method, url, headers, body, spec);
                    }
                    else
                    {
                        ShowError(err, method + " " + url, ms);
                    }
                }));
            });
        }

        static string ReadAll(HttpWebResponse resp)
        {
            try
            {
                using (var ms = new MemoryStream())
                {
                    using (var rs = resp.GetResponseStream()) rs.CopyTo(ms);
                    return Decode(ms.ToArray(), resp.ContentType);
                }
            }
            catch { return ""; }
        }

        /// <summary>把"Name: Value"逐行拆出来塞进请求。特殊头走属性，.NET 托管的头直接跳过。</summary>
        static void ApplyHeaders(HttpWebRequest req, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim('\r', ' ');
                if (line.Length == 0) continue;
                int p = line.IndexOf(':');
                if (p <= 0) continue;
                string name = line.Substring(0, p).Trim();
                string val = line.Substring(p + 1).Trim();
                if (name.Length == 0 || val.Length == 0) continue;
                try
                {
                    switch (name.ToLowerInvariant())
                    {
                        case "content-type": req.ContentType = val; break;
                        case "user-agent": req.UserAgent = val; break;
                        case "accept": req.Accept = val; break;
                        case "referer": req.Referer = val; break;
                        case "expect": req.Expect = val; break;
                        case "host":
                        case "content-length":
                        case "connection":
                        case "keep-alive":
                        case "transfer-encoding":
                            break;   // .NET 托管，跳过
                        default: req.Headers[name] = val; break;
                    }
                }
                catch { }
            }
        }

        /// <summary>按 Content-Type 里的 charset 或 BOM 解码，都没有时先试 UTF-8，失败再落回系统默认（GBK）。</summary>
        static string Decode(byte[] data, string contentType)
        {
            if (data == null || data.Length == 0) return "";
            string cs = null;
            if (!string.IsNullOrEmpty(contentType))
            {
                int i = contentType.IndexOf("charset=", StringComparison.OrdinalIgnoreCase);
                if (i >= 0)
                {
                    cs = contentType.Substring(i + 8).Trim();
                    int j = cs.IndexOf(';');
                    if (j >= 0) cs = cs.Substring(0, j);
                    cs = cs.Trim('"', ' ');
                }
            }
            if (string.IsNullOrEmpty(cs))
            {
                if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) cs = "utf-8";
                else if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) cs = "utf-16";
                else if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF) cs = "unicodeFFFE";
            }
            Encoding enc = null;
            if (!string.IsNullOrEmpty(cs))
            {
                try { enc = Encoding.GetEncoding(cs); } catch { }
            }
            string s;
            if (enc != null)
            {
                s = enc.GetString(data);
            }
            else
            {
                try { s = new UTF8Encoding(false, true).GetString(data); }
                catch { s = Encoding.Default.GetString(data); }
            }
            if (s.Length > 0 && s[0] == 0xFEFF) s = s.Substring(1);
            return s;
        }

        static string Describe(Exception ex)
        {
            var we = ex as WebException;
            if (we != null)
            {
                switch (we.Status)
                {
                    case WebExceptionStatus.ConnectFailure: return "连接失败：目标端口不通或服务没起";
                    case WebExceptionStatus.NameResolutionFailure: return "域名解析失败：检查地址写法";
                    case WebExceptionStatus.Timeout: return "请求超时：可在右上角把超时调大";
                    case WebExceptionStatus.TrustFailure: return "HTTPS 证书不受信任";
                    default: return we.Status + "：" + we.Message;
                }
            }
            return ex.Message;
        }

        // ================= 响应展示 =================
        class Resp
        {
            public int Code;
            public string Status, Headers, Body, Type, Url, Method;
            public long Ms;
        }

        void ShowResponse(Resp r)
        {
            if (r == null)
            {
                _respBox.Text = "";
                _respHdrBox.Text = "";
                _codeChip.Visibility = Visibility.Collapsed;
                _respDetail.Text = "发送后这里显示耗时 / 大小 / 类型";
                _btnPretty.Visibility = Visibility.Collapsed;
                _pretty = false;
                _rawBody = "";
                UpdateCounts();
                UpdateTabBadges();
                return;
            }

            _rawBody = r.Body ?? "";
            _rawType = r.Type ?? "";
            _pretty = false;
            string t = _rawBody.TrimStart();
            _btnPretty.Visibility = t.StartsWith("{") || t.StartsWith("[") || t.StartsWith("<")
                ? Visibility.Visible : Visibility.Collapsed;
            _btnPretty.Content = "美化";
            _respBox.Text = _rawBody;
            _respHdrBox.Text = r.Headers ?? "";
            SelectRespTab(0);
            DrawGutter(_respBox, _respGutter);

            bool good = r.Code >= 200 && r.Code < 400;
            string fg = good ? Theme.KOk : Theme.KWarn;
            string bg = good ? Theme.KOkSoft : Theme.KWarnSoft;
            var chipT = _codeChip.Child as TextBlock;
            _codeChip.Visibility = Visibility.Visible;
            Ui.Res(_codeChip, Border.BackgroundProperty, bg);
            if (chipT != null)
            {
                chipT.Text = r.Status;
                Ui.Res(chipT, TextBlock.ForegroundProperty, fg);
            }
            _respDetail.Text = "耗时 " + r.Ms + " ms    大小 " + SizeText(_rawBody) +
                (string.IsNullOrEmpty(r.Type) ? "" : "    类型 " + r.Type);
            UpdateCounts();
            UpdateTabBadges();
            SetStatus(good, r.Method + " " + r.Url, r.Status + " · " + r.Ms + " ms · " + SizeText(_rawBody));
        }

        void ShowError(string msg, string label, long ms)
        {
            _respBox.Text = "请求失败（" + ms + " ms）\r\n\r\n" + msg;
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
            SetStatus(false, label, msg);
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
            string t = _rawBody.TrimStart();
            try
            {
                if (t.StartsWith("{") || t.StartsWith("["))
                {
                    _respBox.Text = JsonParser.Pretty(JsonParser.Parse(_rawBody), 2);
                    _pretty = true;
                    _btnPretty.Content = "原始";
                    DrawGutter(_respBox, _respGutter);
                    return;
                }
                if (t.StartsWith("<"))
                {
                    _respBox.Text = XmlParser.Pretty(XmlParser.Parse(_rawBody), 2);
                    _pretty = true;
                    _btnPretty.Content = "原始";
                    DrawGutter(_respBox, _respGutter);
                    return;
                }
            }
            catch
            {
                Toast("内容解析不了，保持原样");
                return;
            }
            Toast("不是 JSON / XML，没法美化");
        }

        static string SizeText(string s)
        {
            if (string.IsNullOrEmpty(s)) return "0 B";
            int bytes = Encoding.UTF8.GetByteCount(s);
            if (bytes < 1024) return bytes + " B";
            return (bytes / 1024.0).ToString("F1") + " KB";
        }

        // ================= 请求区小功能 =================
        void FormatBody()
        {
            if (_bodyMode == "GraphQL")
            {
                string vars = (_gqlVarsBox.Text ?? "").Trim();
                if (vars.Length == 0) { Toast("Variables 是空的"); return; }
                try
                {
                    _gqlVarsBox.Text = JsonParser.Pretty(JsonParser.Parse(vars), 2);
                    Toast("已格式化 Variables");
                }
                catch { Toast("Variables 不是合法 JSON"); }
                return;
            }
            if (_bodyMode != "raw") { Toast("当前模式不用格式化"); return; }
            string txt = (_bdyBox.Text ?? "").Trim();
            if (txt.Length == 0) { Toast("请求体是空的"); return; }
            string t = txt.TrimStart();
            try
            {
                if (t.StartsWith("{") || t.StartsWith("["))
                {
                    _bdyBox.Text = JsonParser.Pretty(JsonParser.Parse(txt), 2);
                    Toast("已格式化（JSON）");
                    return;
                }
                if (t.StartsWith("<"))
                {
                    _bdyBox.Text = XmlParser.Pretty(XmlParser.Parse(txt), 2);
                    Toast("已格式化（XML）");
                    return;
                }
            }
            catch
            {
                Toast("请求体解析不了，保持原样");
                return;
            }
            Toast("不是 JSON / XML，没法格式化");
        }

        void CopyRequest()
        {
            if (_reqTab == 0) { Copy(BuildQuery(), "已复制参数查询串"); return; }
            if (_reqTab == 1) { Copy(BuildHeaderText(), "已复制请求头"); return; }
            Copy(BodyDisplay(MakeBodySpec()), "已复制请求体");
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
                FileName = "response.txt"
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

        // ================= 历史 =================
        void SaveRequest()
        {
            var c = Cfg.S.Http;
            c.Url = _url.Text ?? "";
            SaveHeaders();
            SaveFormRows();
            SaveUrlRows();
            c.BodyMode = _bodyMode;
            c.RawLang = _rawLangSel.SelectedItem ?? "自动";
            c.BinaryPath = _binPathBox.Text ?? "";
            c.GqlQuery = _gqlQueryBox.Text ?? "";
            c.GqlVars = _gqlVarsBox.Text ?? "";
            string b = _bdyBox.Text ?? "";
            c.Body = b.Length <= 60000 ? b : "";   // 太长不进注册表
            SaveParams();
        }

        static string Cut(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max);
        }

        void AddHistory(string method, string url, string headers, string body, BodySpec spec)
        {
            var c = Cfg.S.Http;
            if (c.History == null) c.History = new List<HttpItem>();
            string key = method + " " + url;
            bool updateFirst = key == _lastKey && c.History.Count > 0;
            var item = updateFirst ? c.History[0] : new HttpItem();
            item.Method = method;
            item.Url = url;
            item.Headers = headers;
            item.Body = Cut(body, 20000);
            item.Time = Now();
            item.HeaderRows = new List<HttpHdr>(Cfg.S.Http.HeaderRows ?? new List<HttpHdr>());
            item.FormRows = new List<HttpForm>(spec.Form ?? new List<HttpForm>());
            item.UrlRows = new List<HttpForm>(spec.Url ?? new List<HttpForm>());
            item.BodyMode = spec.Mode;
            item.RawLang = spec.RawLang;
            item.BinaryPath = spec.BinaryPath ?? "";
            item.GqlQuery = Cut(spec.GqlQuery ?? "", 20000);
            item.GqlVars = Cut(spec.GqlVars ?? "", 20000);
            if (!updateFirst) c.History.Insert(0, item);
            if (c.History.Count > 20) c.History.RemoveRange(20, c.History.Count - 20);
            _lastKey = key;
            Cfg.Save();
        }

        static string Now()
        {
            return DateTime.Now.ToString("MM-dd HH:mm:ss");
        }

        void ShowHistory()
        {
            var shell = ShellWindow.Instance;
            if (shell == null || shell.HasOverlay) return;
            var list = Cfg.S.Http.History;
            if (list == null || list.Count == 0) { Toast("还没有历史记录"); return; }

            var host = new StackPanel { MinWidth = 560 };
            for (int i = 0; i < list.Count; i++)
            {
                var item = list[i];
                var row = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 4),
                    Background = Brushes.Transparent,
                    Cursor = Cursors.Hand
                };
                var line = new TextBlock { FontFamily = Ui.Mono, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
                var m = new Run(item.Method + "  ") { FontWeight = FontWeights.Bold, FontSize = 11.5 };
                m.SetResourceReference(TextElement.ForegroundProperty, Theme.KAccent);
                line.Inlines.Add(m);
                var u = new Run(item.Url);
                u.SetResourceReference(TextElement.ForegroundProperty, Theme.KText);
                line.Inlines.Add(u);
                var t = new Run("   " + item.Time) { FontSize = 10.5 };
                t.SetResourceReference(TextElement.ForegroundProperty, Theme.KMuted);
                line.Inlines.Add(t);
                row.Child = line;

                var mi = item;
                row.MouseLeftButtonUp += (s, e) =>
                {
                    ApplyHistory(mi);
                    shell.HideOverlay();
                    e.Handled = true;
                };
                row.MouseEnter += (s2, e2) => Ui.Res(row, Border.BackgroundProperty, Theme.KHoverSoft);
                row.MouseLeave += (s2, e2) => row.Background = Brushes.Transparent;
                host.Children.Add(row);
            }

            var scroll = new ScrollViewer
            {
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = host,
                Padding = new Thickness(2)
            };
            Overlay.ShowEx("请求历史", "点击一条回填到请求区（最多保留 20 条）", scroll,
                Ui.Bar(null, Ui.BtnPri("关闭", (s, e) => shell.HideOverlay())), 640, 0, false);
        }

        void ApplyHistory(HttpItem item)
        {
            var c = Cfg.S.Http;
            _url.Text = item.Url ?? "";
            c.HeaderRows = item.HeaderRows != null && item.HeaderRows.Count > 0
                ? new List<HttpHdr>(item.HeaderRows)
                : ParseHeaderText(item.Headers ?? "");
            RebuildHeaderRows();
            c.BodyMode = string.IsNullOrEmpty(item.BodyMode) ? "raw" : item.BodyMode;
            c.RawLang = string.IsNullOrEmpty(item.RawLang) ? "自动" : item.RawLang;
            c.FormRows = item.FormRows != null && item.FormRows.Count > 0
                ? new List<HttpForm>(item.FormRows) : new List<HttpForm>();
            c.UrlRows = item.UrlRows != null && item.UrlRows.Count > 0
                ? new List<HttpForm>(item.UrlRows) : new List<HttpForm>();
            c.BinaryPath = item.BinaryPath ?? "";
            c.GqlQuery = item.GqlQuery ?? "";
            c.GqlVars = item.GqlVars ?? "";
            c.Body = item.Body ?? "";
            RebuildFormRows();
            RebuildUrlRows();
            _bdyBox.Text = item.Body ?? "";
            _binPathBox.Text = c.BinaryPath;
            _gqlQueryBox.Text = c.GqlQuery;
            _gqlVarsBox.Text = c.GqlVars;
            _rawLangSel.SelectedItem = c.RawLang;
            _methodSel.SelectedItem = string.IsNullOrEmpty(item.Method) ? "POST" : item.Method;
            c.Method = _methodSel.SelectedItem;
            SelectBodyMode(c.BodyMode);
            SaveRequest();
            UpdateTabBadges();
            UpdateCounts();
            Toast("已回填 " + item.Method + " " + item.Url);
        }

        // ================= 状态栏 / 杂项 =================
        void UpdateTabBadges()
        {
            if (_tabHdr == null) return;
            int n = 0;
            foreach (var r in _hdrRows)
                if (r.On.IsChecked == true && !string.IsNullOrEmpty((r.Key.Text ?? "").Trim())) n++;
            _tabHdr.Content = "请求头 " + n;
            _tabRHdr.Content = "响应头 " + CountLines(_respHdrBox.Text);
        }

        static int CountLines(string s)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            int n = 0;
            foreach (var l in s.Split('\n')) if (l.Trim().Length > 0) n++;
            return n;
        }

        int BodyPreviewLength()
        {
            switch (_bodyMode)
            {
                case "none": return 0;
                case "raw": return (_bdyBox.Text ?? "").Length;
                case "binary": return (_binPathBox.Text ?? "").Length;
                case "GraphQL": return (_gqlQueryBox.Text ?? "").Length + (_gqlVarsBox.Text ?? "").Length;
                case "form-data":
                case "x-www-form-urlencoded":
                    var rows = _bodyMode == "form-data" ? Cfg.S.Http.FormRows : Cfg.S.Http.UrlRows;
                    int n = 0;
                    if (rows != null)
                        foreach (var p in rows) n += (p.Key ?? "").Length + (p.Value ?? "").Length;
                    return n;
            }
            return 0;
        }

        void UpdateCounts()
        {
            if (_stCount == null || _hdrHost == null) return;
            int req = BuildHeaderText().Length + BodyPreviewLength();
            _stCount.Text = "请求 " + req + " 字符 · 响应 " + _rawBody.Length + " 字符";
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

            _stDetail = Ui.Muted("填入地址和请求体后点「发送」", 11.5);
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
