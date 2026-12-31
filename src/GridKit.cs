using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;

namespace CommTool
{
    /// <summary>
    /// 结果表格的统一构造 + 「记住上次的列宽和排序」。
    /// 记忆存在 Cfg.S.Ui 里（键形如 files.sort、files.w.0），跟其他配置一起落注册表。
    /// </summary>
    static class GridKit
    {
        static DispatcherTimer _saveTimer;

        public static DataGrid Make()
        {
            return new DataGrid
            {
                Style = Styles.Grid(),
                AutoGenerateColumns = false,
                FontFamily = Ui.Sans,
                RowHeight = 26,
                ColumnHeaderHeight = 28,
                CanUserResizeColumns = true,
                CanUserSortColumns = true,
                SelectionMode = DataGridSelectionMode.Single
            };
        }

        /// <summary>系统图标 + 文字的列（文件名之类）。</summary>
        public static DataGridColumn IconText(string header, string textPath, string sortBy,
            double width, double minWidth)
        {
            var stack = new FrameworkElementFactory(typeof(StackPanel));
            stack.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

            var img = new FrameworkElementFactory(typeof(Image));
            img.SetValue(Image.WidthProperty, 16.0);
            img.SetValue(Image.HeightProperty, 16.0);
            img.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
            img.SetValue(Image.SourceProperty, new Binding("Icon"));
            stack.AppendChild(img);

            var tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetValue(TextBlock.TextProperty, new Binding(textPath));
            tb.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            tb.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            stack.AppendChild(tb);

            return new DataGridTemplateColumn
            {
                Header = header,
                Width = new DataGridLength(width),
                MinWidth = minWidth,
                SortMemberPath = sortBy,
                CellTemplate = new DataTemplate { VisualTree = stack }
            };
        }

        public static DataGridColumn Text(string header, string path, DataGridLength width,
            TextAlignment align, string sortBy = null, double minWidth = 60, Thickness? cellMargin = null)
        {
            var st = new Style(typeof(TextBlock));
            st.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, align));
            st.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            if (cellMargin.HasValue)
                st.Setters.Add(new Setter(FrameworkElement.MarginProperty, cellMargin.Value));

            return new DataGridTextColumn
            {
                Header = header,
                Binding = new Binding(path),
                ElementStyle = st,
                SortMemberPath = sortBy ?? path,
                Width = width,
                MinWidth = minWidth
            };
        }

        // ---------------- 记忆 ----------------
        /// <summary>列都加好之后调用：先恢复上次的列宽与排序，再挂上变化监听。</summary>
        public static void Track(DataGrid grid, string key)
        {
            for (int i = 0; i < grid.Columns.Count; i++)
            {
                var saved = Get(key + ".w." + i);
                double px;
                if (saved != null && double.TryParse(saved, out px) && px >= grid.Columns[i].MinWidth)
                    grid.Columns[i].Width = new DataGridLength(px);
            }

            var sort = Get(key + ".sort");
            if (!string.IsNullOrEmpty(sort))
            {
                var parts = sort.Split('|');
                if (parts.Length == 2 && (parts[1] == "Asc" || parts[1] == "Desc"))
                {
                    var dir = parts[1] == "Asc" ? ListSortDirection.Ascending : ListSortDirection.Descending;
                    foreach (var c in grid.Columns)
                    {
                        if (c.SortMemberPath != parts[0]) continue;
                        c.SortDirection = dir;
                        break;
                    }
                    var view = CollectionViewSource.GetDefaultView(grid.ItemsSource);
                    if (view != null && view.CanSort)
                    {
                        using (view.DeferRefresh())
                        {
                            view.SortDescriptions.Clear();
                            view.SortDescriptions.Add(new SortDescription(parts[0], dir));
                        }
                    }
                }
            }

            // 点列头排序：事件触发时 SortDirection 还没变，等一拍再读
            grid.Sorting += (s, e) =>
            {
                var col = e.Column;
                grid.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (col.SortDirection == null) { Set(key + ".sort", null); return; }
                    Set(key + ".sort", col.SortMemberPath + "|"
                        + (col.SortDirection == ListSortDirection.Ascending ? "Asc" : "Desc"));
                }));
            };

            for (int i = 0; i < grid.Columns.Count; i++)
            {
                var col = grid.Columns[i];
                int idx = i;
                DependencyPropertyDescriptor
                    .FromProperty(DataGridColumn.WidthProperty, typeof(DataGridColumn))
                    .AddValueChanged(col, (s, e) =>
                    {
                        // star 列还没被拖过，保持自适应，不记
                        if (col.Width.UnitType != DataGridLengthUnitType.Pixel) { Set(key + ".w." + idx, null); return; }
                        Set(key + ".w." + idx, ((int)Math.Round(col.Width.DisplayValue)).ToString());
                    });
            }
        }

        static string Get(string k)
        {
            string v;
            return Cfg.S.Ui.TryGetValue(k, out v) ? v : null;
        }

        /// <summary>改完延迟落盘，拖列宽时不会每像素写一次注册表。</summary>
        static void Set(string k, string v)
        {
            if (v == null) { if (!Cfg.S.Ui.ContainsKey(k)) return; Cfg.S.Ui.Remove(k); }
            else if (Cfg.S.Ui.ContainsKey(k) && Cfg.S.Ui[k] == v) return;
            else Cfg.S.Ui[k] = v;

            if (_saveTimer == null)
            {
                _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); Cfg.Save(); };
            }
            _saveTimer.Stop();
            _saveTimer.Start();
        }
    }
}
