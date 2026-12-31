using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CommTool
{
    /// <summary>
    /// 时间戳工具：当前时间 / 秒·毫秒时间戳 / 时区 / 本机 IP 常显，
    /// 支持 时间戳 ↔ 时间 双向转换，常用格式和参考时间一键复制。
    /// </summary>
    public class TimestampPage : Grid
    {
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        static readonly string[] Formats = new string[]
        {
            "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm", "yyyy-MM-dd",
            "yyyy/MM/dd HH:mm:ss", "yyyy/MM/dd HH:mm", "yyyy/MM/dd",
            "yyyyMMddHHmmss", "yyyyMMddHHmm", "yyyyMMdd",
            "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ss.fff", "yyyy-MM-dd HH:mm:ss.fff"
        };

        DispatcherTimer _timer;

        // 现在
        TextBlock _clock, _day, _tz, _ip, _sec, _ms, _utc, _iso;
        // 时间戳 → 时间
        TextBox _tsIn;
        TextBlock _tsUnit, _tsLocal, _tsUtc, _tsIso, _tsHl7, _tsWeek, _tsRel;
        // 时间 → 时间戳
        TextBox _dtIn;
        TextBlock _dtSec, _dtMs, _dtUtc, _dtWeek, _dtRel;
        // 状态栏
        Ellipse _dot;
        TextBlock _stMsg, _stDetail;
        bool _ipDone;

        public TimestampPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Children.Add(BuildNow());

            var body = BuildBody();
            body.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(body, 1);
            Children.Add(body);

            var st = BuildStatus();
            st.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(st, 2);
            Children.Add(st);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            _timer.Tick += (s, e) => UpdateNow();
            Loaded += (s, e) =>
            {
                FillDemo();
                UpdateNow();
                RecalcBoth();
                _timer.Start();
            };
            Unloaded += (s, e) => _timer.Stop();
        }

        // ================= 顶部：现在 =================
        FrameworkElement BuildNow()
        {
            _clock = Ui.Txt("--:--:--", 26, false, true, true);
            _clock.Margin = new Thickness(0, 1, 0, 0);

            _day = Ui.Muted("", 11.5);
            _tz = Ui.Muted("", 11);
            _tz.FontFamily = Ui.Mono;
            _ip = Ui.Muted("", 11);
            _ip.FontFamily = Ui.Mono;
            _ip.ToolTip = "本机全部 IPv4";

            var under = Ui.Row(14, _day, _tz, _ip);
            under.Margin = new Thickness(0, 3, 0, 0);

            var left = Ui.Col(0, Ui.Muted("当前时间", 10.5), _clock, under);
            left.VerticalAlignment = VerticalAlignment.Center;

            // 右半边 2×2：秒 / 毫秒 时间戳 + UTC / ISO
            _sec = Ui.Txt("—", 12.5, false, true, true);
            _ms = Ui.Txt("—", 12.5, false, true, true);
            _utc = Ui.Txt("—", 12, false, false, true);
            _iso = Ui.Txt("—", 12, false, false, true);

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition());

            var a = Block("秒级时间戳", _sec, true);
            var b = Block("毫秒时间戳", _ms, true);
            var c = Block("UTC 时间", _utc, false);
            var d = Block("ISO 8601", _iso, false);
            Grid.SetColumn(b, 1);
            Grid.SetRow(c, 1);
            Grid.SetRow(d, 1);
            Grid.SetColumn(d, 1);
            a.Margin = new Thickness(0, 0, 14, 6);
            b.Margin = new Thickness(0, 0, 0, 6);
            c.Margin = new Thickness(0, 0, 14, 0);
            g.Children.Add(a);
            g.Children.Add(b);
            g.Children.Add(c);
            g.Children.Add(d);

            var dp = Ui.Bar(left, g);
            g.HorizontalAlignment = HorizontalAlignment.Right;
            g.VerticalAlignment = VerticalAlignment.Center;

            var box = Ui.Panel(dp, 14);
            return box;
        }

        /// <summary>带标题的小卡片（不用 Ui.Card，那里 sub 为空会踩 Row 的 null）。</summary>
        FrameworkElement Card(string title, string sub, FrameworkElement body)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());

            var head = Ui.Row(8, Ui.Txt(title, 12.5, false, true, false), Ui.Muted(sub, 11));
            head.Margin = new Thickness(0, 0, 0, 10);
            g.Children.Add(head);

            Grid.SetRow(body, 1);
            g.Children.Add(body);
            return Ui.Panel(g, 13);
        }

        /// <summary>标签在上、等宽值在下，右侧可带一个复制小按钮。</summary>
        FrameworkElement Block(string label, TextBlock val, bool copy)
        {
            var sp = new StackPanel();
            var l = Ui.Muted(label, 10);
            l.Margin = new Thickness(0, 0, 0, 2);
            sp.Children.Add(l);

            if (copy)
                sp.Children.Add(Ui.Bar(val, MiniCopy(val)));
            else
                sp.Children.Add(val);
            return sp;
        }

        Button MiniCopy(TextBlock val)
        {
            var b = Ui.Btn("复制", false, true, (s, e) => Copy(val.Text, "已复制"));
            b.Margin = new Thickness(10, 0, 0, 0);
            return b;
        }

        // ================= 中部：双向转换 =================
        FrameworkElement BuildBody()
        {
            var left = BuildTsToTime();
            var right = BuildTimeToTs();
            left.Margin = new Thickness(0, 0, 5, 0);
            right.Margin = new Thickness(5, 0, 0, 0);

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.VerticalAlignment = VerticalAlignment.Top;   // 卡片按内容高度，两张卡互相拉平成等高
            g.Children.Add(left);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        FrameworkElement BuildTsToTime()
        {
            _tsIn = Ui.Input("", 0, true);
            _tsIn.TextChanged += (s, e) => RecalcFromTs();

            _tsUnit = Ui.Txt("", 10.5, true, false, true);

            var inputRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            inputRow.ColumnDefinitions.Add(new ColumnDefinition());
            inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            inputRow.Children.Add(_tsIn);
            Grid.SetColumn(_tsUnit, 1);
            _tsUnit.Margin = new Thickness(8, 0, 0, 0);
            inputRow.Children.Add(_tsUnit);

            var host = new StackPanel();
            host.Children.Add(Ui.Label("时间戳（10 位秒 / 13 位毫秒 / 16 位微秒，贴进去自动转）"));
            host.Children.Add(inputRow);

            _tsLocal = AddLine(host, "本地时间", 72, true);
            _tsUtc = AddLine(host, "UTC 时间", 72, true);
            _tsIso = AddLine(host, "ISO 8601", 72, true);
            _tsHl7 = AddLine(host, "HL7 TS", 72, true);
            _tsWeek = AddLine(host, "星期", 72, false);
            _tsRel = AddLine(host, "相对现在", 72, false);

            var hint = Ui.Muted("粘贴时间戳即转换；负数和 19 位以上不认。", 10.5);
            hint.Margin = new Thickness(0, 10, 0, 0);
            host.Children.Add(hint);

            return Card("时间戳 → 时间", "10 位 = 秒 · 13 位 = 毫秒 · 16 位 = 微秒", host);
        }

        FrameworkElement BuildTimeToTs()
        {
            _dtIn = Ui.Input("", 0, true);
            _dtIn.TextChanged += (s, e) => RecalcFromTime();

            var host = new StackPanel();
            host.Children.Add(Ui.Label("日期时间（2026-12-03 09:30:00 / 20261203093000 等都能认）"));
            host.Children.Add(_dtIn);

            _dtSec = AddLine(host, "秒级", 72, true);
            _dtMs = AddLine(host, "毫秒级", 72, true);
            _dtUtc = AddLine(host, "UTC 时间", 72, true);
            _dtWeek = AddLine(host, "星期", 72, false);
            _dtRel = AddLine(host, "相对现在", 72, false);

            var quick = Ui.Row(6,
                Ui.Btn("现在", false, true, (s, e) => SetTime(DateTime.Now)),
                Ui.Btn("今天 0 点", false, true, (s, e) => SetTime(DateTime.Today)),
                Ui.Btn("今天 23:59:59", false, true, (s, e) => SetTime(DateTime.Today.AddDays(1).AddSeconds(-1))),
                Ui.Btn("1 小时前", false, true, (s, e) => SetTime(DateTime.Now.AddHours(-1))),
                Ui.Btn("7 天前", false, true, (s, e) => SetTime(DateTime.Now.AddDays(-7))));
            quick.Margin = new Thickness(0, 10, 0, 0);

            var ql = Ui.Muted("常用", 10.5);
            ql.Margin = new Thickness(0, 12, 0, 0);
            host.Children.Add(ql);
            host.Children.Add(quick);

            return Card("时间 → 时间戳", "从 1970-01-01 00:00:00 UTC 起算", host);
        }

        /// <summary>一行「标签：等宽值 [复制]」，返回值 TextBlock。</summary>
        TextBlock AddLine(Panel host, string label, double labelW, bool copy)
        {
            var g = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(labelW) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var l = Ui.Muted(label, 11);
            g.Children.Add(l);

            var v = Ui.Txt("—", 12, false, false, true);
            Grid.SetColumn(v, 1);
            g.Children.Add(v);

            if (copy)
            {
                var b = MiniCopy(v);
                Grid.SetColumn(b, 2);
                g.Children.Add(b);
            }

            host.Children.Add(g);
            return v;
        }

        // ================= 状态栏 =================
        FrameworkElement BuildStatus()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _dot = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(_dot, Shape.FillProperty, Theme.KMuted);
            _stMsg = Ui.Txt("就绪", 11.5, false, true, false);
            g.Children.Add(Ui.Row(0, _dot, _stMsg));

            _stDetail = Ui.Muted("时区 " + TimeZoneInfo.Local.StandardName, 10.5);
            _stDetail.ToolTip = TimeZoneInfo.Local.DisplayName;
            _stDetail.Margin = new Thickness(10, 0, 10, 0);
            Grid.SetColumn(_stDetail, 1);
            g.Children.Add(_stDetail);

            var right = Ui.Muted("本机时间全部按当前系统时区换算", 10.5);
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

        void SetStatus(bool ok, string msg, bool warn)
        {
            Ui.Res(_dot, Shape.FillProperty, warn ? Theme.KWarn : ok ? Theme.KOk : Theme.KMuted);
            Ui.Res(_stMsg, TextBlock.ForegroundProperty, warn ? Theme.KWarn : Theme.KText);
            _stMsg.Text = msg;
        }

        // ================= 现在 =================
        void UpdateNow()
        {
            var now = DateTime.Now;
            _clock.Text = now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            _day.Text = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " " + WeekName(now);

            TimeSpan off = TimeZoneInfo.Local.GetUtcOffset(now);
            _tz.Text = "时区 UTC" + (off < TimeSpan.Zero ? "-" : "+") + Math.Abs(off.Hours).ToString("00") + ":" + Math.Abs(off.Minutes).ToString("00");
            _tz.ToolTip = TimeZoneInfo.Local.DisplayName;

            // 网卡枚举比较慢，只在第一次取
            if (!_ipDone)
            {
                _ipDone = true;
                _ip.Text = NetInfo.FirstIPv4();
                _ip.ToolTip = "本机 IPv4：" + NetInfo.AllIPv4();
            }

            long ms = (long)(now.ToUniversalTime() - Epoch).TotalMilliseconds;
            _sec.Text = (ms / 1000).ToString(CultureInfo.InvariantCulture);
            _ms.Text = ms.ToString(CultureInfo.InvariantCulture);

            var utc = now.ToUniversalTime();
            _utc.Text = utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            _iso.Text = now.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
        }

        static string WeekName(DateTime t)
        {
            string[] w = new string[] { "星期日", "星期一", "星期二", "星期三", "星期四", "星期五", "星期六" };
            return w[(int)t.DayOfWeek];
        }

        // ================= 时间戳 → 时间 =================
        void RecalcFromTs()
        {
            string raw = (_tsIn.Text ?? "").Trim();
            if (raw.Length == 0) { ClearTs("—", ""); return; }

            string digits = "";
            foreach (char c in raw) if (c >= '0' && c <= '9') digits += c;

            if (digits.Length < 8)
            {
                ClearTs("—", "");
                _tsUnit.Text = "位数不对";
                SetStatus(false, "时间戳位数不够", true);
                return;
            }

            double sec;
            string unit;
            if (digits.Length <= 10) { sec = double.Parse(digits, CultureInfo.InvariantCulture); unit = "秒"; }
            else if (digits.Length <= 13) { sec = double.Parse(digits, CultureInfo.InvariantCulture) / 1000.0; unit = "毫秒"; }
            else if (digits.Length <= 16) { sec = double.Parse(digits, CultureInfo.InvariantCulture) / 1000000.0; unit = "微秒"; }
            else
            {
                ClearTs("—", "");
                _tsUnit.Text = "位数太多";
                SetStatus(false, "只支持秒 / 毫秒 / 微秒（≤16 位）", true);
                return;
            }

            if (sec < 0 || sec > 32503680000.0)   // 公元 3000 年
            {
                ClearTs("—", "");
                _tsUnit.Text = "超出范围";
                SetStatus(false, "换算出来是公元 3000 年以后了", true);
                return;
            }

            DateTime utc = Epoch.AddSeconds(sec);
            DateTime local = utc.ToLocalTime();

            _tsUnit.Text = "按" + unit;
            _tsLocal.Text = local.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            _tsUtc.Text = utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            _tsIso.Text = local.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture);
            _tsHl7.Text = local.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            _tsWeek.Text = WeekName(local);
            _tsRel.Text = Relative(local);
            SetStatus(true, "转换完成", false);
        }

        void ClearTs(string unit, string msg)
        {
            _tsUnit.Text = unit;
            _tsLocal.Text = "—";
            _tsUtc.Text = "—";
            _tsIso.Text = "—";
            _tsHl7.Text = "—";
            _tsWeek.Text = "—";
            _tsRel.Text = "—";
            if (msg.Length > 0) SetStatus(false, msg, true);
        }

        // ================= 时间 → 时间戳 =================
        void RecalcFromTime()
        {
            string raw = (_dtIn.Text ?? "").Trim();
            if (raw.Length == 0)
            {
                ClearTime();
                return;
            }

            DateTime dt;
            if (!TryParseTime(raw, out dt))
            {
                ClearTime();
                SetStatus(false, "时间格式认不出来：" + raw, true);
                return;
            }

            if (dt.Kind == DateTimeKind.Unspecified) dt = DateTime.SpecifyKind(dt, DateTimeKind.Local);
            DateTime utc = dt.ToUniversalTime();

            if (utc < Epoch || utc.Year > 3000)
            {
                ClearTime();
                SetStatus(false, "只算 1970 ~ 3000 年之间", true);
                return;
            }

            double ms = (utc - Epoch).TotalMilliseconds;
            long msL = (long)Math.Floor(ms);
            _dtSec.Text = (msL / 1000).ToString(CultureInfo.InvariantCulture);
            _dtMs.Text = msL.ToString(CultureInfo.InvariantCulture);
            _dtUtc.Text = utc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            _dtWeek.Text = WeekName(dt);
            _dtRel.Text = Relative(dt);
            SetStatus(true, "转换完成", false);
        }

        static bool TryParseTime(string s, out DateTime dt)
        {
            if (DateTime.TryParseExact(s, Formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt)) return true;
            if (DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.AllowWhiteSpaces, out dt)) return true;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out dt)) return true;

            // 只有 10 位纯数字时按 Unix 秒再试一次
            return false;
        }

        void ClearTime()
        {
            _dtSec.Text = "—";
            _dtMs.Text = "—";
            _dtUtc.Text = "—";
            _dtWeek.Text = "—";
            _dtRel.Text = "—";
        }

        void SetTime(DateTime t)
        {
            _dtIn.Text = t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            RecalcFromTime();
        }

        void FillDemo()
        {
            _tsIn.Text = ((long)(DateTime.Now.ToUniversalTime() - Epoch).TotalSeconds).ToString(CultureInfo.InvariantCulture);
            _dtIn.Text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        void RecalcBoth()
        {
            RecalcFromTs();
            RecalcFromTime();
        }

        static string Relative(DateTime t)
        {
            TimeSpan d = DateTime.Now - t;
            double a = Math.Abs(d.TotalSeconds);
            string body;
            if (a < 1) body = "刚才";
            else if (a < 60) body = (int)a + " 秒";
            else if (a < 3600) body = (int)(a / 60) + " 分钟";
            else if (a < 86400) body = (int)(a / 3600) + " 小时";
            else if (a < 86400 * 30) body = (int)(a / 86400) + " 天";
            else if (a < 86400 * 365) body = (int)(a / (86400 * 30)) + " 个月";
            else body = (int)(a / (86400 * 365)) + " 年";

            if (body == "刚才") return body;
            return d.TotalSeconds >= 0 ? body + "前" : body + "后";
        }

        // ================= 复制 =================
        void Copy(string text, string ok)
        {
            if (string.IsNullOrEmpty(text) || text == "—") { SetStatus(false, "没有可复制的内容", true); return; }
            try
            {
                Clipboard.SetText(text);
                SetStatus(true, ok, false);
            }
            catch { SetStatus(false, "复制失败，剪贴板被占用", true); }
        }
    }
}
