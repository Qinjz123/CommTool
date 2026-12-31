using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace CommTool
{
    /// <summary>
    /// 右键菜单。不用 MenuItem 自带的系统模板（那套灰底边框在深浅两套配色里都很突兀），
    /// 整个模板自己画：圆角、描边、悬停高亮全部取自当前主题。
    /// 菜单是一次性对象，弹出即取当前配色，不跟 DynamicResource 走。
    /// </summary>
    static class MenuKit
    {
        public static ContextMenu Build(params string[] items)
        {
            var cm = new ContextMenu
            {
                Style = MenuStyle(),
                Placement = PlacementMode.MousePoint,
                HasDropShadow = false
            };
            foreach (var s in items) cm.Items.Add(new MenuItem { Header = s, Style = ItemStyle() });
            return cm;
        }

        // ---------------- 外框 ----------------
        static Style MenuStyle()
        {
            var st = new Style(typeof(ContextMenu));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, Ui.Sans));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Theme.B(Theme.KSurface)));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, Theme.B(Theme.KLine)));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1)));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(3)));
            st.Setters.Add(new Setter(Control.TemplateProperty, MenuTpl()));
            return st;
        }

        static ControlTemplate MenuTpl()
        {
            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            // 留出阴影的位置，否则弹窗边缘会把阴影裁掉
            bd.SetValue(FrameworkElement.MarginProperty, new Thickness(6));
            bd.SetValue(UIElement.EffectProperty, new DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 1,
                Direction = 270,
                Opacity = 0.18,
                Color = Colors.Black
            });

            var sp = new FrameworkElementFactory(typeof(StackPanel));
            sp.SetValue(Panel.IsItemsHostProperty, true);
            sp.SetValue(StackPanel.OrientationProperty, Orientation.Vertical);
            bd.AppendChild(sp);

            return new ControlTemplate(typeof(ContextMenu)) { VisualTree = bd };
        }

        // ---------------- 菜单项 ----------------
        static Style ItemStyle()
        {
            var st = new Style(typeof(MenuItem));
            st.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 26.0));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(14, 0, 24, 0)));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Theme.B(Theme.KText)));
            st.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            st.Setters.Add(new Setter(Control.TemplateProperty, ItemTpl()));
            return st;
        }

        static ControlTemplate ItemTpl()
        {
            var bd = new FrameworkElementFactory(typeof(Border), "b");
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            bd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            bd.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            bd.SetValue(FrameworkElement.MinHeightProperty, 26.0);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            cp.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            bd.AppendChild(cp);

            var tpl = new ControlTemplate(typeof(MenuItem)) { VisualTree = bd };
            // IsHighlighted 是 MenuItem 自己的“鼠标在其上”状态，比 IsMouseOver 可靠
            var hov = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
            hov.Setters.Add(new Setter(Border.BackgroundProperty, Theme.B(Theme.KAccentSoft), "b"));
            hov.Setters.Add(new Setter(Control.ForegroundProperty, Theme.B(Theme.KAccent)));
            var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.45, "b"));
            tpl.Triggers.Add(hov); tpl.Triggers.Add(dis);
            return tpl;
        }
    }
}
