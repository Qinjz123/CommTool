using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CommTool
{
    public class HomePage : Grid
    {
        public HomePage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var banner = BuildBanner();
            banner.Margin = new Thickness(0, 0, 0, 10);
            Children.Add(banner);

            var grid = BuildGrid();
            Grid.SetRow(grid, 1);
            Children.Add(grid);

            var foot = Ui.Bar(null, Ui.Muted("左侧选择工具，中间以标签页打开，可同时开多个", 10.5));
            foot.Margin = new Thickness(2, 8, 2, 0);
            Grid.SetRow(foot, 2);
            Children.Add(foot);
        }

        FrameworkElement BuildBanner()
        {
            var title = Ui.Txt("通讯调试工具箱", 16, false, true, false);
            var sub = Ui.Muted("串口 / 网口 / 数据库 / 文本 / Excel / 文件搜索，一个 exe 搞定，配置自动记住。", 11.5);
            var chip = Ui.Chip(Tools.All.Count + " 个工具 · " + Tools.Ver);
            var left = Ui.Col(5, title, sub);
            var dp = Ui.Bar(left, chip);
            return Ui.Panel(dp, 14);
        }

        FrameworkElement BuildGrid()
        {
            var g = new Grid();
            int cols = 3;
            int rows = (Tools.All.Count + cols - 1) / cols;
            for (int i = 0; i < cols; i++) g.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < rows; i++) g.RowDefinitions.Add(new RowDefinition());

            for (int i = 0; i < Tools.All.Count; i++)
            {
                var card = MakeCard(Tools.All[i]);
                int r = i / cols, c = i % cols;
                card.Margin = new Thickness(c == 0 ? 0 : 5, r == 0 ? 0 : 5, c == cols - 1 ? 0 : 5, 0);
                Grid.SetRow(card, r);
                Grid.SetColumn(card, c);
                g.Children.Add(card);
            }
            return g;
        }

        FrameworkElement MakeCard(ToolDef t)
        {
            var icon = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Center };
            Ui.Res(icon, Border.BackgroundProperty, Theme.KAccentSoft);
            icon.Child = Icons.Make(t.Id, 18, 1.55, Theme.KAccent);

            var name = Ui.Txt(t.Name, 12.5, false, true, false);
            var head = Ui.Row(9, icon, name);

            var desc = Ui.Txt(t.Desc, 11, true, false, false);
            desc.TextWrapping = TextWrapping.Wrap;
            desc.TextTrimming = TextTrimming.None;
            desc.Margin = new Thickness(0, 8, 0, 0);

            var col = new StackPanel();
            col.Children.Add(head);
            col.Children.Add(desc);

            var b = Ui.Panel(col, 12);
            b.Cursor = Cursors.Hand;
            b.MouseEnter += (s, e) => Ui.Res(b, Border.BorderBrushProperty, Theme.KAccentLine);
            b.MouseLeave += (s, e) => Ui.Res(b, Border.BorderBrushProperty, Theme.KLine);
            b.MouseLeftButtonUp += (s, e) => { if (ShellWindow.Instance != null) ShellWindow.Instance.ShowTool(t.Id); };
            return b;
        }
    }
}
