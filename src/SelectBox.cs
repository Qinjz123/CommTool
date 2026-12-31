using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CommTool
{
    /// <summary>轻量下拉选择框：不用 ComboBox 的模板机制，避免布局递归。</summary>
    public class SelectBox : Grid
    {
        readonly List<string> _items = new List<string>();
        readonly TextBlock _text;
        readonly StackPanel _opts;
        readonly Popup _popup;
        readonly Border _box;
        int _index = -1;

        public event Action<string> Changed;

        public SelectBox(string[] items, string sel)
        {
            Height = 30;
            _box = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(11, 0, 26, 0),
                Cursor = Cursors.Hand
            };
            Ui.Res(_box, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(_box, Border.BorderBrushProperty, Theme.KLine);

            _text = Ui.Txt("", 12, false, false, false);
            _box.Child = _text;

            var arrow = new Path
            {
                Data = Geometry.Parse("M 0 0 L 4 4 L 8 0"),
                StrokeThickness = 1.4,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                IsHitTestVisible = false
            };
            Ui.Res(arrow, Shape.StrokeProperty, Theme.KMuted);

            _opts = new StackPanel();
            var pop = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 0) };
            Ui.Res(pop, Border.BackgroundProperty, Theme.KSurface);
            Ui.Res(pop, Border.BorderBrushProperty, Theme.KLine);
            pop.Child = new ScrollViewer { Content = _opts, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

            _popup = new Popup
            {
                PlacementTarget = _box,
                Placement = PlacementMode.Bottom,
                AllowsTransparency = true,
                StaysOpen = false,
                Child = pop
            };

            Children.Add(_box);
            Children.Add(arrow);
            Children.Add(_popup);

            foreach (var i in items) _items.Add(i);
            SelectedItem = sel;

            _box.MouseLeftButtonUp += (s, e) => Toggle();
        }

        public string SelectedItem
        {
            get { return _index >= 0 && _index < _items.Count ? _items[_index] : null; }
            set
            {
                int i = _items.IndexOf(value);
                if (i < 0) i = _items.Count > 0 ? 0 : -1;
                _index = i;
                _text.Text = i >= 0 ? _items[i] : "";
            }
        }

        public int SelectedIndex
        {
            get { return _index; }
            set
            {
                if (value < 0 || value >= _items.Count) return;
                _index = value;
                _text.Text = _items[value];
            }
        }

        public void ClearItems()
        {
            _items.Clear();
            _index = -1;
            _text.Text = "";
        }

        public void AddItem(string s) { _items.Add(s); }

        void Toggle()
        {
            if (_popup.IsOpen) { _popup.IsOpen = false; return; }
            Rebuild();
            var child = _popup.Child as FrameworkElement;
            if (child != null) child.Width = Math.Max(ActualWidth, 120);
            _popup.IsOpen = true;
        }

        void Rebuild()
        {
            _opts.Children.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                int idx = i;
                var t = Ui.Txt(_items[i], 12, false, false, false);
                if (i == _index) Ui.Res(t, TextBlock.ForegroundProperty, Theme.KAccent);
                var row = new Border
                {
                    Height = 28,
                    Padding = new Thickness(11, 0, 11, 0),
                    CornerRadius = new CornerRadius(6),
                    Child = t,
                    Cursor = Cursors.Hand,
                    Background = Brushes.Transparent
                };
                row.MouseEnter += (s, e) => Ui.Res(row, Border.BackgroundProperty, Theme.KAccentSoft);
                row.MouseLeave += (s, e) => row.Background = Brushes.Transparent;
                row.MouseLeftButtonUp += (s, e) => Select(idx);
                _opts.Children.Add(row);
            }
        }

        void Select(int i)
        {
            if (i < 0 || i >= _items.Count) return;
            _index = i;
            _text.Text = _items[i];
            _popup.IsOpen = false;
            var h = Changed;
            if (h != null) h(_items[i]);
        }
    }
}
