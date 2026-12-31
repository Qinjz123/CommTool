using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CommTool
{
    /// <summary>页面内的遮罩式设置弹窗（不弹独立窗口，避免多窗口晃动）。</summary>
    static class Overlay
    {
        public static void Show(string title, string sub, FrameworkElement body, Action onSave, Action onReset)
        {
            var cancel = Ui.Btn("取消", (a, b) => ShellWindow.Instance.HideOverlay());
            var save = Ui.BtnPri("保存", (a, b) => { if (onSave != null) onSave(); ShellWindow.Instance.HideOverlay(); });
            save.Margin = new Thickness(8, 0, 0, 0);
            FrameworkElement left = null;
            if (onReset != null) left = Ui.Btn("恢复默认", (a, b) =>
            {
                // 恢复默认会直接写注册表，必须二次确认，避免盲点误触清掉现场配置
                var q = new TextBlock
                {
                    Text = "将把本页设置恢复为默认值并立即保存，之前的配置会先自动留一份备份，确定继续？",
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap
                };
                Ui.Res(q, TextBlock.ForegroundProperty, Theme.KText);
                var foot = Ui.Bar(
                    Ui.Btn("取消", (x, y) => Show(title, sub, body, onSave, onReset)),
                    Ui.BtnPri("确定恢复", (x, y) => { if (onReset != null) onReset(); ShellWindow.Instance.HideOverlay(); }));
                ShowEx("恢复默认", "这个操作不能撤销", q, foot, 460, 0, false);
            });

            ShowEx(title, sub, body, Ui.Bar(left, Ui.Row(0, cancel, save)), 540, 0, true);
        }

        /// <summary>
        /// 通用弹窗：宽度固定、高度可选（0 = 由内容决定）。bodyScroll = false 时内容自己滚、
        /// 弹窗整体高度固定 —— 底部按钮永远在可见位置。
        /// </summary>
        public static void ShowEx(string title, string sub, FrameworkElement body, FrameworkElement foot, double width, double height, bool bodyScroll, Action onClose = null)
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;

            var head = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 14) };
            var close = Ui.Btn("×", (a, b) => shell.HideOverlay());
            close.Style = Ui.BtnStyle(false, true);
            DockPanel.SetDock(close, Dock.Right);
            head.Children.Add(close);
            head.Children.Add(Ui.Col(2, Ui.Txt(title, 13, false, true, false), Ui.Muted(sub, 10.5)));

            var inner = new Grid();
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.RowDefinitions.Add(new RowDefinition());
            if (foot != null) inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.Children.Add(head);

            if (bodyScroll)
            {
                var sv = new ScrollViewer
                {
                    Content = body,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    MaxHeight = 400
                };
                Grid.SetRow(sv, 1);
                inner.Children.Add(sv);
            }
            else
            {
                Grid.SetRow(body, 1);
                inner.Children.Add(body);
            }

            if (foot != null)
            {
                foot.Margin = new Thickness(0, 14, 0, 0);
                Grid.SetRow(foot, 2);
                inner.Children.Add(foot);
            }

            var card = new Border { Width = width, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(18) };
            if (height > 0) card.Height = height;
            Ui.Res(card, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(card, Border.BorderBrushProperty, Theme.KLine);
            card.Child = inner;
            shell.ShowOverlay(card, onClose);
        }

        /// <summary>自绘提示框，替掉系统的 MessageBox（浅色 Win32 灰框在深色界面里太跳）。</summary>
        public static void Message(string title, string body, bool warn)
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;
            if (!shell.Dispatcher.CheckAccess())
            {
                shell.Dispatcher.BeginInvoke(new Action(() => Message(title, body, warn)));
                return;
            }

            // 左侧图标：圆角方块 + 感叹号
            var ico = new Border
            {
                Width = 38, Height = 38, CornerRadius = new CornerRadius(10),
                VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 14, 0)
            };
            Ui.Res(ico, Border.BackgroundProperty, warn ? Theme.KWarnSoft : Theme.KAccentSoft);
            var mark = Ui.Txt(warn ? "!" : "i", 17, false, true, false);
            mark.HorizontalAlignment = HorizontalAlignment.Center;
            mark.VerticalAlignment = VerticalAlignment.Center;
            Ui.Res(mark, TextBlock.ForegroundProperty, warn ? Theme.KWarn : Theme.KAccent);
            ico.Child = mark;

            var tb = new TextBox
            {
                Text = body ?? "",
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                FontSize = 11.5,
                Padding = new Thickness(0),
                MaxHeight = 190,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top
            };
            Ui.Res(tb, Control.ForegroundProperty, warn ? Theme.KText : Theme.KMuted);
            ScrollViewer.SetVerticalScrollBarVisibility(tb, ScrollBarVisibility.Auto);

            var txt = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(ico, Dock.Left);
            txt.Children.Add(ico);
            txt.Children.Add(Ui.Col(6, Ui.Txt(title, 12.5, false, true, false), tb));

            var foot = Ui.Bar(null, Ui.BtnPri("确定", (a, b) => shell.HideOverlay()));

            var inner = new Grid();
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            inner.Children.Add(txt);
            foot.Margin = new Thickness(0, 18, 0, 0);
            Grid.SetRow(foot, 1);
            inner.Children.Add(foot);

            var card = new Border { Width = 470, CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(18) };
            Ui.Res(card, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(card, Border.BorderBrushProperty, Theme.KLine);
            card.Child = inner;
            shell.ShowOverlay(card);
        }

        public static void Error(string msg) { Message("出错了", msg, true); }
        public static void Info(string msg) { Message("提示", msg, false); }

        public static TextBlock Sec(string text)
        {
            var t = Ui.Txt(text, 11, true, false, false);
            t.Margin = new Thickness(0, 14, 0, 8);
            return t;
        }

        /// <summary>多列表单：标签在上、控件在下，列宽均分。</summary>
        public static Grid Form(int cols, string[] labels, FrameworkElement[] ctrls)
        {
            var g = new Grid();
            for (int i = 0; i < cols; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            int rows = (labels.Length + cols - 1) / cols;
            for (int r = 0; r < rows; r++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (int i = 0; i < labels.Length; i++)
            {
                int r = i / cols, c = i % cols;
                var cell = Ui.Col(4, Ui.Label(labels[i]), ctrls[i]);
                cell.Margin = new Thickness(c == 0 ? 0 : 8, r == 0 ? 0 : 10, c == cols - 1 ? 0 : 8, 0);
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                g.Children.Add(cell);
            }
            return g;
        }
    }
}
