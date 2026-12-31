using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace CommTool
{
    /// <summary>
    /// 托盘右键菜单。不用 WinForms 那套白底灰框的 ContextMenuStrip（和界面配色完全不搭），
    /// 改成自绘的无边框小窗：圆角、描边、阴影、悬停高亮全部走当前主题。
    /// </summary>
    static class TrayMenu
    {
        static Window _win;
        static DateTime _shownAt;

        public static void Show()
        {
            if (_win != null) { Close(); return; }

            var panel = new StackPanel();
            string hk = Cfg.S.Hotkey;
            panel.Children.Add(Item(string.IsNullOrEmpty(hk) ? "显示主界面" : "显示主界面    " + hk,
                                    () => { Close(); Tray.Restore(); }));
            panel.Children.Add(Sep());
            panel.Children.Add(Item("检查更新", () => { Close(); Tray.Restore(); UpdateUI.CheckManual(); }));
            panel.Children.Add(Item("退出", () => { Close(); Tray.Quit(); }));

            var bd = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                Margin = new Thickness(8),      // 给阴影留位置，否则边缘会被裁掉
                Child = panel
            };
            bd.SetResourceReference(Border.BackgroundProperty, Theme.KSurface);
            bd.SetResourceReference(Border.BorderBrushProperty, Theme.KLine);
            bd.SetValue(UIElement.EffectProperty, new DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 2,
                Direction = 270,
                Opacity = 0.22,
                Color = Colors.Black
            });

            var w = new Window
            {
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                Topmost = true,
                ResizeMode = ResizeMode.NoResize,
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Content = bd,
                Opacity = 0
            };
            w.Deactivated += (s, e) =>
            {
                // 刚弹出时系统会先给一次 Deactivated，别把自己关掉
                if ((DateTime.Now - _shownAt).TotalMilliseconds > 220) Close();
            };
            w.PreviewKeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };

            _win = w;
            w.Show();
            Place(w);
            w.Opacity = 1;
            _shownAt = DateTime.Now;
            w.Activate();
        }

        /// <summary>贴着鼠标左上方弹出，超屏时往里收。</summary>
        static void Place(Window w)
        {
            var p = System.Windows.Forms.Cursor.Position;   // 物理像素
            double scale = ScaleOf();
            double x = p.X / scale;
            double y = p.Y / scale;

            double left = x - w.ActualWidth + 12;
            double top = y - w.ActualHeight - 6;

            var wa = SystemParameters.WorkArea;
            if (left < wa.Left + 4) left = wa.Left + 4;
            if (top < wa.Top + 4) top = wa.Top + 4;
            if (left + w.ActualWidth > wa.Right - 4) left = wa.Right - w.ActualWidth - 4;
            if (top + w.ActualHeight > wa.Bottom - 4) top = wa.Bottom - w.ActualHeight - 4;

            w.Left = left;
            w.Top = top;
        }

        /// <summary>屏幕缩放比（125% 时鼠标坐标是物理像素，WPF 用 DIP）。</summary>
        static double ScaleOf()
        {
            var host = ShellWindow.Instance;
            if (host == null) return 1.0;
            var src = PresentationSource.FromVisual(host);
            if (src == null || src.CompositionTarget == null) return 1.0;
            return src.CompositionTarget.TransformToDevice.M11;
        }

        static FrameworkElement Item(string text, Action act)
        {
            var tb = new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            tb.SetResourceReference(TextBlock.ForegroundProperty, Theme.KText);

            var bd = new Border
            {
                MinHeight = 28,
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                Padding = new Thickness(14, 0, 28, 0),
                Child = tb,
                Cursor = Cursors.Hand
            };
            bd.MouseEnter += (s, e) =>
            {
                bd.SetResourceReference(Border.BackgroundProperty, Theme.KAccentSoft);
                tb.SetResourceReference(TextBlock.ForegroundProperty, Theme.KAccent);
            };
            bd.MouseLeave += (s, e) =>
            {
                bd.Background = Brushes.Transparent;
                tb.SetResourceReference(TextBlock.ForegroundProperty, Theme.KText);
            };
            bd.MouseLeftButtonUp += (s, e) => act();
            return bd;
        }

        static FrameworkElement Sep()
        {
            var line = new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) };
            line.SetResourceReference(Border.BackgroundProperty, Theme.KLine);
            return line;
        }

        static void Close()
        {
            if (_win == null) return;
            var w = _win;
            _win = null;
            try { w.Close(); } catch { }
        }
    }
}
