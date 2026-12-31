using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CommTool
{
    /// <summary>串口 / 网口共用的「发送 + 通讯日志」终端面板。</summary>
    public class Terminal : Grid
    {
        public event Action SendNow;
        public event Action PollTick;

        public readonly TextBox Send;

        readonly ObservableCollection<LogEntry> _logs = new ObservableCollection<LogEntry>();
        readonly ListBox _list;
        readonly CheckBox _auto;
        readonly TextBox _pollMs;
        readonly TextBlock _count, _statText;
        DispatcherTimer _timer;
        int _tx, _rx, _sys;
        public bool IsPolling { get { return _timer != null; } }

        public Terminal(string sendText, string[] quickTags, string pollHint)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
            ColumnDefinitions.Add(new ColumnDefinition());

            Send = Ui.Area(sendText, true);
            _auto = Ui.Chk("自动滚动", true);
            _count = Ui.Muted("0 条", 11);
            _count.FontFamily = Ui.Mono;
            _statText = Ui.Muted("共 0 条 · 发送 0 · 接收 0 · 系统 0", 10.5);
            _list = new ListBox { ItemsSource = _logs, Style = Styles.LogList(), ItemTemplate = LogTpl() };
            _pollMs = new TextBox();
            _pollMs = Ui.Input("100", 62, true);
            _pollMs.Height = 26;

            var left = BuildSend(quickTags, pollHint);
            left.Margin = new Thickness(0, 0, 10, 0);
            Children.Add(left);

            var right = BuildLog();
            SetColumn(right, 1);
            Children.Add(right);
        }

        FrameworkElement BuildSend(string[] quickTags, string hint)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var head = Ui.Bar(Ui.Row(8, Ui.Txt("发送", 12.5, false, true, false), Ui.Muted("快捷指令 / 自定义 / 轮询", 10.5)), null);
            head.Margin = new Thickness(0, 0, 0, 10);
            g.Children.Add(head);

            var lbQuick = Ui.Label("快捷指令");
            lbQuick.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(lbQuick, 1);
            g.Children.Add(lbQuick);

            var quick = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) };
            for (int i = 0; i < quickTags.Length; i++)
            {
                var tag = quickTags[i];
                var b = Ui.Btn(tag, false, true, (s, e) => { Send.Text = tag; Send.CaretIndex = tag.Length; Send.Focus(); });
                b.FontFamily = Ui.Mono;
                b.Padding = new Thickness(7, 0, 7, 0);
                if (i < quickTags.Length - 1) b.Margin = new Thickness(0, 0, 6, 0);
                quick.Children.Add(b);
            }
            Grid.SetRow(quick, 2);
            g.Children.Add(quick);

            var lbBody = Ui.Label("自定义内容");
            lbBody.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(lbBody, 3);
            g.Children.Add(lbBody);

            Send.Margin = new Thickness(0, 0, 0, 10);
            Grid.SetRow(Send, 4);
            g.Children.Add(Send);

            var btnSend = Ui.BtnPri("发送", (s, e) => { var h = SendNow; if (h != null) h(); });
            btnSend.Height = 34;
            btnSend.HorizontalAlignment = HorizontalAlignment.Stretch;
            btnSend.Margin = new Thickness(0, 0, 0, 10);
            Grid.SetRow(btnSend, 5);
            g.Children.Add(btnSend);

            var ckPoll = Ui.Chk("启用轮询", false);
            var btnStart = Ui.Btn("开始", false, true, (s, e) => StartPoll());
            var btnStop = Ui.Btn("停止", false, true, (s, e) => StopPoll());
            var pollRow = Ui.Row(8, ckPoll, _pollMs, Ui.Muted("ms", 11), btnStart, btnStop);
            pollRow.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetRow(pollRow, 6);
            g.Children.Add(pollRow);

            var hintTxt = Ui.Txt(hint, 10.5, true, false, false);
            hintTxt.TextWrapping = TextWrapping.Wrap;
            Grid.SetRow(hintTxt, 7);
            g.Children.Add(hintTxt);

            return Ui.Panel(g, 12);
        }

        FrameworkElement BuildLog()
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var title = Ui.Txt("通讯日志", 12.5, false, true, false);
            var btnClear = Ui.Btn("清空", false, true, (s, e) => Clear());
            var head = Ui.Bar(Ui.Row(8, title, _count), Ui.Row(10, _auto, btnClear));
            head.Margin = new Thickness(0, 0, 0, 10);
            g.Children.Add(head);

            var box = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 6, 6, 6), BorderThickness = new Thickness(1) };
            Ui.Res(box, Border.BackgroundProperty, Theme.KLog);
            Ui.Res(box, Border.BorderBrushProperty, Theme.KLine);
            box.Child = _list;
            Grid.SetRow(box, 1);
            g.Children.Add(box);

            var legend = Ui.Row(12, Legend(Theme.KTx, "发送"), Legend(Theme.KRx, "接收"), Legend(Theme.KSys, "系统"));
            var bar = Ui.Bar(_statText, legend);
            bar.Margin = new Thickness(2, 8, 2, 0);
            Grid.SetRow(bar, 2);
            g.Children.Add(bar);

            return Ui.Panel(g, 12);
        }

        static FrameworkElement Legend(string key, string text)
        {
            var dot = Ui.Dot(false);
            Ui.Res(dot, Shape.FillProperty, key);
            return Ui.Row(0, dot, Ui.Muted(text, 10.5));
        }

        static DataTemplate LogTpl()
        {
            return new DataTemplate { VisualTree = new FrameworkElementFactory(typeof(LogLine)) };
        }

        public void Log(string dir, string text)
        {
            _logs.Add(new LogEntry(dir, text));
            if (dir == "TX") _tx++; else if (dir == "RX") _rx++; else _sys++;
            while (_logs.Count > 2000) _logs.RemoveAt(0);
            _count.Text = _logs.Count + " 条";
            _statText.Text = string.Format("共 {0} 条 · 发送 {1} · 接收 {2} · 系统 {3}", _logs.Count, _tx, _rx, _sys);
            if (_auto.IsChecked == true && _logs.Count > 0) _list.ScrollIntoView(_logs[_logs.Count - 1]);
        }

        public void Clear()
        {
            _logs.Clear();
            _tx = _rx = _sys = 0;
            _count.Text = "0 条";
            _statText.Text = "共 0 条 · 发送 0 · 接收 0 · 系统 0";
        }

        public void StartPoll()
        {
            int ms = 100;
            int.TryParse(_pollMs.Text, out ms);
            if (ms < 10) ms = 10;
            _pollMs.Text = ms.ToString();
            StopPoll();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            _timer.Tick += (s, e) => { var h = PollTick; if (h != null) h(); };
            _timer.Start();
            Log("SYS", "开始轮询 · " + ms + "ms");
        }

        public void StopPoll()
        {
            if (_timer != null)
            {
                _timer.Stop();
                _timer = null;
                Log("SYS", "轮询已停止");
            }
        }
    }
}
