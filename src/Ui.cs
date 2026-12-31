using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CommTool
{
    /// <summary>代码里建控件的快捷方式，统一字体/配色/间距。</summary>
    static class Ui
    {
        public static readonly FontFamily Sans = new FontFamily("Microsoft YaHei UI, Microsoft YaHei, Segoe UI");
        public static readonly FontFamily Mono = new FontFamily("Consolas, Courier New, Courier");

        static Style _btn, _btnPri, _btnMini, _btnMiniPri;
        public static Style BtnStyle(bool primary, bool mini)
        {
            if (mini) { if (_btnMini == null) _btnMini = Styles.Btn(false, true); if (_btnMiniPri == null) _btnMiniPri = Styles.Btn(true, true); return primary ? _btnMiniPri : _btnMini; }
            if (_btn == null) _btn = Styles.Btn(false, false);
            if (_btnPri == null) _btnPri = Styles.Btn(true, false);
            return primary ? _btnPri : _btn;
        }

        public static void Res(FrameworkElement e, DependencyProperty p, string key) { e.SetResourceReference(p, key); }

        /// <summary>圆角卡片面板。</summary>
        public static Border Panel(UIElement child, double pad)
        {
            var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(pad), BorderThickness = new Thickness(1) };
            Res(b, Border.BackgroundProperty, Theme.KSurface);
            Res(b, Border.BorderBrushProperty, Theme.KLine);
            if (child != null) b.Child = child;
            return b;
        }
        public static Border Panel(UIElement child) { return Panel(child, 12); }

        public static TextBlock Txt(string s, double size, bool muted, bool bold, bool mono)
        {
            var t = new TextBlock
            {
                Text = s,
                FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                FontFamily = mono ? Mono : Sans,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            Res(t, TextBlock.ForegroundProperty, muted ? Theme.KMuted : Theme.KText);
            return t;
        }
        public static TextBlock Txt(string s) { return Txt(s, 12, false, false, false); }
        public static TextBlock Muted(string s, double size) { var t = Txt(s, size, true, false, false); return t; }

        public static Button Btn(string text, bool primary, bool mini, RoutedEventHandler click)
        {
            var b = new Button { Content = text, Style = BtnStyle(primary, mini), Focusable = false };
            if (click != null) b.Click += click;
            return b;
        }
        public static Button Btn(string text) { return Btn(text, false, false, null); }
        public static Button Btn(string text, RoutedEventHandler click) { return Btn(text, false, false, click); }
        public static Button BtnPri(string text, RoutedEventHandler click) { return Btn(text, true, false, click); }

        public static TextBox Input(string text, double width, bool mono)
        {
            var t = new TextBox { Text = text, Style = Styles.Input(mono), VerticalContentAlignment = VerticalAlignment.Center };
            if (width > 0) t.Width = width;
            return t;
        }
        public static TextBox Input(string text) { return Input(text, 0, false); }

        public static TextBox Area(string text, bool mono)
        {
            var t = new TextBox
            {
                Text = text,
                Style = Styles.Input(mono),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = double.NaN
            };
            t.Padding = new Thickness(10, 8, 10, 8);
            return t;
        }

        public static SelectBox Combo(string[] items, string sel, double width, Action<string> changed)
        {
            var c = new SelectBox(items, sel);
            if (width > 0) c.Width = width;
            if (changed != null) c.Changed += changed;
            return c;
        }
        public static SelectBox Combo(string[] items, string sel) { return Combo(items, sel, 0, null); }

        public static CheckBox Chk(string text, bool isOn, Action<bool> changed)
        {
            var c = new CheckBox { Content = text, IsChecked = isOn, Style = Styles.Chk(), Focusable = false };
            if (changed != null) c.Checked += (s, e) => changed(true);
            if (changed != null) c.Unchecked += (s, e) => changed(false);
            return c;
        }
        public static CheckBox Chk(string text, bool isOn) { return Chk(text, isOn, null); }

        public static StackPanel Row(double gap, params FrameworkElement[] kids)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            for (int i = 0; i < kids.Length; i++)
            {
                var k = kids[i];
                if (gap > 0 && i < kids.Length - 1) k.Margin = new Thickness(k.Margin.Left, k.Margin.Top, gap, k.Margin.Bottom);
                sp.Children.Add(k);
            }
            return sp;
        }

        public static StackPanel Col(double gap, params FrameworkElement[] kids)
        {
            var sp = new StackPanel { Orientation = Orientation.Vertical };
            for (int i = 0; i < kids.Length; i++)
            {
                var k = kids[i];
                if (gap > 0 && i < kids.Length - 1) k.Margin = new Thickness(k.Margin.Left, k.Margin.Top, k.Margin.Right, gap);
                sp.Children.Add(k);
            }
            return sp;
        }

        /// <summary>左中右自动分列的一行（左内容靠左，右内容靠右）。</summary>
        public static DockPanel Bar(FrameworkElement left, FrameworkElement right)
        {
            var dp = new DockPanel { LastChildFill = false, VerticalAlignment = VerticalAlignment.Center };
            if (right != null) { DockPanel.SetDock(right, Dock.Right); dp.Children.Add(right); }
            if (left != null) dp.Children.Add(left);
            return dp;
        }

        public static Border Chip(string text)
        {
            var b = new Border
            {
                CornerRadius = new CornerRadius(8),
                Height = 26,
                Padding = new Thickness(9, 0, 9, 0),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center
            };
            Res(b, Border.BackgroundProperty, Theme.KAccentSoft);
            Res(b, Border.BorderBrushProperty, Theme.KAccentLine);
            var t = Txt(text, 11.5, false, false, true);
            Res(t, TextBlock.ForegroundProperty, Theme.KAccent);
            t.VerticalAlignment = VerticalAlignment.Center;
            b.Child = t;
            return b;
        }

        public static Ellipse Dot(bool on)
        {
            var e = new Ellipse { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
            Res(e, Shape.FillProperty, on ? Theme.KAccent : Theme.KMuted);
            return e;
        }

        /// <summary>状态灯 + 文案，返回一个可改状态的容器。</summary>
        public static StackPanel Stat(string text, bool on)
        {
            var sp = Row(0, Dot(on), Txt(text, 11.5, true, false, false));
            return sp;
        }

        public static void SetStat(StackPanel sp, bool on, string text)
        {
            var dot = sp.Children[0] as Ellipse;
            if (dot != null) Res(dot, Shape.FillProperty, on ? Theme.KAccent : Theme.KMuted);
            var t = sp.Children[1] as TextBlock;
            if (t != null && text != null) t.Text = text;
        }

        public static Border Line()
        {
            var b = new Border { Height = 1, Margin = new Thickness(0, 8, 0, 8) };
            Res(b, Border.BackgroundProperty, Theme.KLine);
            return b;
        }

        public static TextBlock Label(string s)
        {
            var t = Txt(s, 11, true, false, false);
            t.Margin = new Thickness(0, 0, 0, 4);
            return t;
        }

        /// <summary>带标题行的卡片：标题 + 右侧操作 + 主体。</summary>
        public static Border Card(string title, string sub, FrameworkElement right, UIElement body, double pad)
        {
            var g = new Grid();
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition());
            var head = Bar(Row(8, Txt(title, 12.5, false, true, false), sub == null ? null : Muted(sub, 11)), right);
            head.Margin = new Thickness(0, 0, 0, 8);
            g.Children.Add(head);
            var bd = Panel(g, pad);
            Grid.SetRow(body as FrameworkElement, 1);
            g.Children.Add(body);
            return bd;
        }
    }
}
