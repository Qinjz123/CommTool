using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CommTool
{
    /// <summary>纯代码构建的控件模板，不依赖任何 XAML 资源文件。</summary>
    static class Styles
    {
        public static DynamicResourceExtension Dyn(string key) { return new DynamicResourceExtension(key); }

        static FrameworkElementFactory Bd(string name, object bg, object border, double radius, object pad)
        {
            var b = new FrameworkElementFactory(typeof(Border), name);
            b.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
            b.SetValue(Border.SnapsToDevicePixelsProperty, true);
            if (bg != null) b.SetValue(Border.BackgroundProperty, bg);
            if (border != null) b.SetValue(Border.BorderBrushProperty, border);
            if (border != null) b.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            if (pad != null) b.SetValue(Border.PaddingProperty, pad);
            return b;
        }

        // ---------------- Button ----------------
        public static Style Btn(bool primary, bool mini)
        {
            var st = new Style(typeof(Button));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, Ui.Sans));
            st.Setters.Add(new Setter(Control.FontSizeProperty, mini ? 11.0 : 12.0));
            st.Setters.Add(new Setter(Control.HeightProperty, mini ? 24.0 : 30.0));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(mini ? 9 : 14, 0, mini ? 9 : 14, 0)));
            st.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(primary ? Theme.KAccentText : Theme.KText)));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Dyn(primary ? Theme.KAccent : Theme.KSurface)));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, Dyn(primary ? Theme.KAccent : Theme.KLine)));
            // 主色按钮不描边：边框和背景同色时，圆角处那 1px 描边会和底色抗锯齿叠出一圈发白的亮边
            // （四个角看着像有白边）。描边只留给白底按钮用。
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(primary ? 0 : 1)));
            st.Setters.Add(new Setter(Control.SnapsToDevicePixelsProperty, true));
            st.Setters.Add(new Setter(Control.TemplateProperty, BtnTpl()));

            var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            dis.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KMuted)));
            st.Triggers.Add(dis);
            return st;
        }

        static ControlTemplate BtnTpl()
        {
            var g = new FrameworkElementFactory(typeof(Grid));
            var bd = Bd("bd", new TemplateBindingExtension(Control.BackgroundProperty),
                new TemplateBindingExtension(Control.BorderBrushProperty), 8,
                new TemplateBindingExtension(Control.PaddingProperty));
            // 边框要不要画由 Style 的 BorderThickness 决定（主色按钮为 0）
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            g.AppendChild(bd);

            var hl = Bd("hl", Dyn(Theme.KHover), null, 8, default(Thickness));
            hl.SetValue(UIElement.OpacityProperty, 0.0);
            hl.SetValue(UIElement.IsHitTestVisibleProperty, false);
            g.AppendChild(hl);

            var tpl = new ControlTemplate(typeof(Button)) { VisualTree = g };
            var hov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hov.Setters.Add(new Setter(UIElement.OpacityProperty, 0.13, "hl"));
            var pre = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
            pre.Setters.Add(new Setter(UIElement.OpacityProperty, 0.24, "hl"));
            var dis = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            dis.Setters.Add(new Setter(UIElement.OpacityProperty, 0.0, "hl"));
            tpl.Triggers.Add(hov); tpl.Triggers.Add(pre); tpl.Triggers.Add(dis);
            return tpl;
        }

        // ---------------- TextBox ----------------
        public static Style Input(bool mono)
        {
            var st = new Style(typeof(TextBox));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, mono ? Ui.Mono : Ui.Sans));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            st.Setters.Add(new Setter(Control.HeightProperty, 30.0));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 0, 10, 0)));
            st.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KText)));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Dyn(Theme.KSurface)));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, Dyn(Theme.KLine)));
            st.Setters.Add(new Setter(TextBox.CaretBrushProperty, Dyn(Theme.KAccent)));
            st.Setters.Add(new Setter(TextBoxBase.SelectionBrushProperty, Dyn(Theme.KAccent)));
            st.Setters.Add(new Setter(TextBoxBase.SelectionOpacityProperty, 0.25));
            st.Setters.Add(new Setter(Control.TemplateProperty, InputTpl()));
            var foc = new Trigger { Property = UIElement.IsKeyboardFocusWithinProperty, Value = true };
            foc.Setters.Add(new Setter(Control.BorderBrushProperty, Dyn(Theme.KAccentLine)));
            st.Triggers.Add(foc);
            return st;
        }

        static ControlTemplate InputTpl()
        {
            var bd = Bd("bd", new TemplateBindingExtension(Control.BackgroundProperty),
                new TemplateBindingExtension(Control.BorderBrushProperty), 8,
                new TemplateBindingExtension(Control.PaddingProperty));
            var sv = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            sv.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
            sv.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
            bd.AppendChild(sv);
            return new ControlTemplate(typeof(TextBox)) { VisualTree = bd };
        }

        // ---------------- ComboBox ----------------
        public static Style Combo()
        {
            var st = new Style(typeof(ComboBox));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, Ui.Sans));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            st.Setters.Add(new Setter(Control.HeightProperty, 30.0));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KText)));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Dyn(Theme.KSurface)));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, Dyn(Theme.KLine)));
            st.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            st.Setters.Add(new Setter(Control.TemplateProperty, ComboTpl()));
            st.Setters.Add(new Setter(ComboBox.ItemContainerStyleProperty, ComboItem()));
            return st;
        }

        static ControlTemplate ComboTpl()
        {
            var g = new FrameworkElementFactory(typeof(Grid));
            var bd = Bd("bd", new TemplateBindingExtension(Control.BackgroundProperty),
                new TemplateBindingExtension(Control.BorderBrushProperty), 8, default(Thickness));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(11, 0, 24, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(UIElement.IsHitTestVisibleProperty, false);
            cp.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemProperty));
            cp.SetValue(ContentPresenter.ContentTemplateProperty, new TemplateBindingExtension(ComboBox.SelectionBoxItemTemplateProperty));
            bd.AppendChild(cp);

            var arrow = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 10, 0));
            arrow.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 0 0 L 4 4 L 8 0"));
            arrow.SetValue(System.Windows.Shapes.Path.StrokeProperty, Dyn(Theme.KMuted));
            arrow.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.4);
            arrow.SetValue(UIElement.IsHitTestVisibleProperty, false);
            bd.AppendChild(arrow);
            g.AppendChild(bd);

            var tgl = new FrameworkElementFactory(typeof(ToggleButton), "toggle");
            tgl.SetValue(UIElement.FocusableProperty, false);
            tgl.SetValue(Control.CursorProperty, System.Windows.Input.Cursors.Hand);
            var tglTpl = new ControlTemplate(typeof(ToggleButton));
            tglTpl.VisualTree = new FrameworkElementFactory(typeof(Border)) { Name = "t" };
            ((FrameworkElementFactory)tglTpl.VisualTree).SetValue(Border.BackgroundProperty, Brushes.Transparent);
            tgl.SetValue(Control.TemplateProperty, tglTpl);
            tgl.SetValue(ToggleButton.IsCheckedProperty, new Binding("IsDropDownOpen")
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.TemplatedParent),
                Mode = BindingMode.TwoWay
            });
            g.AppendChild(tgl);

            var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup");
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetValue(Popup.AllowsTransparencyProperty, true);
            popup.SetValue(Popup.PopupAnimationProperty, PopupAnimation.Fade);
            popup.SetValue(Popup.IsOpenProperty, new TemplateBindingExtension(ComboBox.IsDropDownOpenProperty));

            var pbd = Bd("pbd", Dyn(Theme.KSurface), Dyn(Theme.KLine), 8, new Thickness(4));
            pbd.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 4, 0, 0));
            var sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.SetValue(ScrollViewer.MaxHeightProperty, 240.0);
            sv.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            var ip = new FrameworkElementFactory(typeof(ItemsPresenter));
            sv.AppendChild(ip);
            pbd.AppendChild(sv);
            popup.AppendChild(pbd);
            g.AppendChild(popup);
            return new ControlTemplate(typeof(ComboBox)) { VisualTree = g };
        }

        static Style ComboItem()
        {
            var st = new Style(typeof(ComboBoxItem));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KText)));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(11, 0, 11, 0)));
            st.Setters.Add(new Setter(Control.HeightProperty, 28.0));
            st.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            st.Setters.Add(new Setter(Control.TemplateProperty, ComboItemTpl()));
            var hov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hov.Setters.Add(new Setter(Control.BackgroundProperty, Dyn(Theme.KAccentSoft)));
            var sel = new Trigger { Property = Selector.IsSelectedProperty, Value = true };
            sel.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KAccent)));
            st.Triggers.Add(hov); st.Triggers.Add(sel);
            return st;
        }

        static ControlTemplate ComboItemTpl()
        {
            var bd = Bd("ib", new TemplateBindingExtension(Control.BackgroundProperty), null, 6, new Thickness(0));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter), "cp");
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            return new ControlTemplate(typeof(ComboBoxItem)) { VisualTree = bd };
        }

        // ---------------- CheckBox ----------------
        public static Style Chk()
        {
            var st = new Style(typeof(CheckBox));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, Ui.Sans));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KText)));
            st.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            st.Setters.Add(new Setter(Control.TemplateProperty, ChkTpl()));
            return st;
        }

        static ControlTemplate ChkTpl()
        {
            var g = new FrameworkElementFactory(typeof(StackPanel));
            g.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            var box = Bd("box", Dyn(Theme.KSurface), Dyn(Theme.KLine), 4, default(Thickness));
            box.SetValue(FrameworkElement.WidthProperty, 16.0);
            box.SetValue(FrameworkElement.HeightProperty, 16.0);
            box.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var tick = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path), "tick");
            tick.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 3.2 8 L 6.4 11.2 L 12.4 4.6"));
            tick.SetValue(System.Windows.Shapes.Path.StrokeProperty, Dyn(Theme.KAccentText));
            tick.SetValue(System.Windows.Shapes.Path.StrokeThicknessProperty, 1.8);
            tick.SetValue(System.Windows.Shapes.Path.StrokeStartLineCapProperty, PenLineCap.Round);
            tick.SetValue(System.Windows.Shapes.Path.StrokeEndLineCapProperty, PenLineCap.Round);
            tick.SetValue(UIElement.VisibilityProperty, Visibility.Hidden);
            box.AppendChild(tick);
            g.AppendChild(box);
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.MarginProperty, new Thickness(7, 0, 0, 0));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            g.AppendChild(cp);

            var tpl = new ControlTemplate(typeof(CheckBox)) { VisualTree = g };
            var on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            on.Setters.Add(new Setter(Border.BackgroundProperty, Dyn(Theme.KAccent), "box"));
            on.Setters.Add(new Setter(Border.BorderBrushProperty, Dyn(Theme.KAccent), "box"));
            on.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "tick"));
            tpl.Triggers.Add(on);
            var hov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hov.Setters.Add(new Setter(Border.BorderBrushProperty, Dyn(Theme.KAccentLine), "box"));
            tpl.Triggers.Add(hov);
            return tpl;
        }

        // ---------------- List (日志) ----------------
        public static Style LogList()
        {
            var st = new Style(typeof(ListBox));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            st.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
            st.Setters.Add(new Setter(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto));
            st.Setters.Add(new Setter(VirtualizingPanel.IsVirtualizingProperty, true));
            st.Setters.Add(new Setter(VirtualizingPanel.VirtualizationModeProperty, VirtualizationMode.Recycling));
            st.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty, LogItem()));
            return st;
        }

        static Style LogItem()
        {
            var st = new Style(typeof(ListBoxItem));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            st.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            var bd = Bd("ib", Brushes.Transparent, null, 0, new Thickness(0));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            bd.AppendChild(cp);
            st.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = bd }));
            return st;
        }


        // ---------------- 可选列表（表名 / 视图名） ----------------
        /// <summary>可点选的普通列表：悬停变色、选中留底色，与日志列表区分开。</summary>
        public static Style PickList()
        {
            var st = new Style(typeof(ListBox));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            st.Setters.Add(new Setter(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled));
            st.Setters.Add(new Setter(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto));
            st.Setters.Add(new Setter(VirtualizingPanel.IsVirtualizingProperty, true));
            st.Setters.Add(new Setter(ItemsControl.ItemContainerStyleProperty, PickItem()));
            return st;
        }

        static Style PickItem()
        {
            var st = new Style(typeof(ListBoxItem));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 4, 8, 4)));
            st.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 1, 0, 1)));
            st.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            st.Setters.Add(new Setter(Control.CursorProperty, System.Windows.Input.Cursors.Hand));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KText)));
            st.Setters.Add(new Setter(Control.TemplateProperty, PickItemTpl()));
            // 选中：主色浅底 + 主色文字，一眼能看出点的是哪条
            var sel = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            sel.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KAccent)));
            st.Triggers.Add(sel);
            return st;
        }

        static ControlTemplate PickItemTpl()
        {
            var bd = Bd("b", Brushes.Transparent, null, 6, new TemplateBindingExtension(Control.PaddingProperty));
            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            var tpl = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = bd };

            var hov = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hov.Setters.Add(new Setter(Border.BackgroundProperty, Dyn(Theme.KHoverSoft), "b"));
            // 放在悬停之后，选中态优先
            var sel = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            sel.Setters.Add(new Setter(Border.BackgroundProperty, Dyn(Theme.KAccentSoft), "b"));
            tpl.Triggers.Add(hov); tpl.Triggers.Add(sel);
            return tpl;
        }

        // ---------------- DataGrid（查询结果） ----------------
        public static Style Grid()
        {
            var st = new Style(typeof(DataGrid));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Dyn(Theme.KLog)));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KText)));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, Ui.Mono));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 11.5));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            st.Setters.Add(new Setter(DataGrid.GridLinesVisibilityProperty, DataGridGridLinesVisibility.None));
            st.Setters.Add(new Setter(DataGrid.HeadersVisibilityProperty, DataGridHeadersVisibility.Column));
            st.Setters.Add(new Setter(DataGrid.RowHeaderWidthProperty, 0.0));
            st.Setters.Add(new Setter(DataGrid.AutoGenerateColumnsProperty, true));
            st.Setters.Add(new Setter(DataGrid.CanUserAddRowsProperty, false));
            st.Setters.Add(new Setter(DataGrid.CanUserDeleteRowsProperty, false));
            st.Setters.Add(new Setter(DataGrid.CanUserResizeRowsProperty, false));
            st.Setters.Add(new Setter(DataGrid.IsReadOnlyProperty, true));
            st.Setters.Add(new Setter(DataGrid.RowHeightProperty, 24.0));
            st.Setters.Add(new Setter(DataGrid.ColumnHeaderHeightProperty, 28.0));
            st.Setters.Add(new Setter(DataGrid.RowBackgroundProperty, Brushes.Transparent));
            st.Setters.Add(new Setter(DataGrid.AlternatingRowBackgroundProperty, Dyn(Theme.KSurface2)));
            st.Setters.Add(new Setter(DataGrid.ColumnHeaderStyleProperty, GridHeader()));
            st.Setters.Add(new Setter(DataGrid.CellStyleProperty, GridCell()));
            return st;
        }

        static Style GridHeader()
        {
            var st = new Style(typeof(DataGridColumnHeader));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Dyn(Theme.KSurface2)));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KMuted)));
            st.Setters.Add(new Setter(Control.FontSizeProperty, 11.0));
            st.Setters.Add(new Setter(Control.FontFamilyProperty, Ui.Sans));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 0, 16, 0)));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 0, 1)));
            st.Setters.Add(new Setter(Control.BorderBrushProperty, Dyn(Theme.KLine)));
            st.Setters.Add(new Setter(Control.HeightProperty, 28.0));
            st.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Left));
            st.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            // 列头之间那根系统灰竖线在深色主题下很扎眼，去掉，靠列头底色区分
            st.Setters.Add(new Setter(DataGridColumnHeader.SeparatorVisibilityProperty, Visibility.Collapsed));
            st.Setters.Add(new Setter(Control.TemplateProperty, GridHeaderTpl()));
            return st;
        }

        /// <summary>
        /// 列头模板：文字 + 排序箭头 + 右侧列宽拖拽手柄。
        /// 必须自己画模板，否则排序状态（箭头）在深色主题下看不见；
        /// 手柄要命名为 PART_RightHeaderGripper，DataGrid 才会接管列宽拖动。
        /// </summary>
        static ControlTemplate GridHeaderTpl()
        {
            var g = new FrameworkElementFactory(typeof(Grid));

            var bd = new FrameworkElementFactory(typeof(Border));
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            g.AppendChild(bd);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
            cp.SetValue(ContentPresenter.ContentSourceProperty, "Content");
            cp.SetValue(ContentPresenter.RecognizesAccessKeyProperty, true);
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty,
                new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            g.AppendChild(cp);

            var arrow = new FrameworkElementFactory(typeof(Path), "arrow");
            arrow.SetValue(Path.FillProperty, Dyn(Theme.KMuted));
            arrow.SetValue(FrameworkElement.WidthProperty, 8.0);
            arrow.SetValue(FrameworkElement.HeightProperty, 5.0);
            arrow.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            arrow.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            arrow.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 5, 0));
            arrow.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
            g.AppendChild(arrow);

            var grip = new FrameworkElementFactory(typeof(Thumb), "PART_RightHeaderGripper");
            grip.SetValue(FrameworkElement.WidthProperty, 6.0);
            grip.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            grip.SetValue(FrameworkElement.CursorProperty, System.Windows.Input.Cursors.SizeWE);
            grip.SetValue(Control.BackgroundProperty, Brushes.Transparent);
            // 系统默认 Thumb 模板会画一条边，这里给个纯透明的空模板，只要命中区不影响外观
            var gripTpl = new ControlTemplate(typeof(Thumb));
            var gripBd = new FrameworkElementFactory(typeof(Border));
            gripBd.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            gripTpl.VisualTree = gripBd;
            grip.SetValue(Control.TemplateProperty, gripTpl);
            g.AppendChild(grip);

            var tpl = new ControlTemplate(typeof(DataGridColumnHeader)) { VisualTree = g };

            var asc = new Trigger
            {
                Property = DataGridColumnHeader.SortDirectionProperty,
                Value = System.ComponentModel.ListSortDirection.Ascending
            };
            asc.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "arrow"));
            asc.Setters.Add(new Setter(Path.DataProperty, Geometry.Parse("M0,5 L8,5 L4,0 Z"), "arrow"));
            tpl.Triggers.Add(asc);

            var desc = new Trigger
            {
                Property = DataGridColumnHeader.SortDirectionProperty,
                Value = System.ComponentModel.ListSortDirection.Descending
            };
            desc.Setters.Add(new Setter(UIElement.VisibilityProperty, Visibility.Visible, "arrow"));
            desc.Setters.Add(new Setter(Path.DataProperty, Geometry.Parse("M0,0 L8,0 L4,5 Z"), "arrow"));
            tpl.Triggers.Add(desc);

            return tpl;
        }

        public static Style GridCell()
        {
            var st = new Style(typeof(DataGridCell));
            st.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            st.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            st.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 0, 8, 0)));
            st.Setters.Add(new Setter(Control.VerticalContentAlignmentProperty, VerticalAlignment.Center));
            // 内容铺满整格，列里的 TextBlock 才能靠 TextAlignment 右对齐
            st.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            st.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KText)));
            var sel = new Trigger { Property = DataGridCell.IsSelectedProperty, Value = true };
            sel.Setters.Add(new Setter(Control.BackgroundProperty, Dyn(Theme.KAccentSoft)));
            sel.Setters.Add(new Setter(Control.ForegroundProperty, Dyn(Theme.KText)));
            st.Triggers.Add(sel);
            return st;
        }

        // ---------------- ScrollBar ----------------
        /// <summary>细轨 + 圆角滑块；注册到全局资源后所有 ScrollViewer/TextBox 都走它。</summary>
        public static Style Scroll()
        {
            var st = new Style(typeof(ScrollBar));
            st.Setters.Add(new Setter(ScrollBar.TemplateProperty, ScrollTpl(true)));
            st.Setters.Add(new Setter(FrameworkElement.WidthProperty, 10.0));
            var h = new Trigger { Property = ScrollBar.OrientationProperty, Value = Orientation.Horizontal };
            h.Setters.Add(new Setter(ScrollBar.TemplateProperty, ScrollTpl(false)));
            h.Setters.Add(new Setter(FrameworkElement.WidthProperty, double.NaN));
            h.Setters.Add(new Setter(FrameworkElement.HeightProperty, 10.0));
            st.Triggers.Add(h);
            return st;
        }

        /// <summary>
        /// Track 的三个子元素（ DecreaseRepeatButton / Thumb / IncreaseRepeatButton ）不是依赖属性，
        /// 用 FrameworkElementFactory 塞不进去，这里用 XAML 字符串解析出模板。
        /// </summary>
        static ControlTemplate ScrollTpl(bool vertical)
        {
            string dec = vertical ? "PageUpCommand" : "PageLeftCommand";
            string inc = vertical ? "PageDownCommand" : "PageRightCommand";
            string rev = vertical ? "True" : "False";
            string orient = vertical ? "Vertical" : "Horizontal";
            string xaml =
                "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" " +
                "TargetType=\"{x:Type ScrollBar}\">" +
                  "<Grid SnapsToDevicePixels=\"True\">" +
                    "<Track x:Name=\"PART_Track\" Orientation=\"" + orient + "\" IsDirectionReversed=\"" + rev + "\">" +
                      "<Track.DecreaseRepeatButton>" +
                        "<RepeatButton Command=\"{x:Static ScrollBar." + dec + "}\" Focusable=\"False\">" +
                          "<RepeatButton.Template><ControlTemplate TargetType=\"{x:Type RepeatButton}\"><Border/></ControlTemplate></RepeatButton.Template>" +
                        "</RepeatButton>" +
                      "</Track.DecreaseRepeatButton>" +
                      "<Track.Thumb>" +
                        "<Thumb Focusable=\"False\">" +
                          "<Thumb.Template>" +
                            "<ControlTemplate TargetType=\"{x:Type Thumb}\">" +
                              "<Border x:Name=\"b\" Background=\"{DynamicResource " + Theme.KScroll + "}\" " +
                                      "CornerRadius=\"4\" Margin=\"2\" SnapsToDevicePixels=\"True\"/>" +
                              "<ControlTemplate.Triggers>" +
                                "<Trigger Property=\"IsMouseOver\" Value=\"True\">" +
                                  "<Setter TargetName=\"b\" Property=\"Background\" Value=\"{DynamicResource " + Theme.KScrollHover + "}\"/>" +
                                "</Trigger>" +
                              "</ControlTemplate.Triggers>" +
                            "</ControlTemplate>" +
                          "</Thumb.Template>" +
                        "</Thumb>" +
                      "</Track.Thumb>" +
                      "<Track.IncreaseRepeatButton>" +
                        "<RepeatButton Command=\"{x:Static ScrollBar." + inc + "}\" Focusable=\"False\">" +
                          "<RepeatButton.Template><ControlTemplate TargetType=\"{x:Type RepeatButton}\"><Border/></ControlTemplate></RepeatButton.Template>" +
                        "</RepeatButton>" +
                      "</Track.IncreaseRepeatButton>" +
                    "</Track>" +
                  "</Grid>" +
                "</ControlTemplate>";
            return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        // ---------------- Slider ----------------
        /// <summary>细轨 + 圆点滑块，配色跟随主题（默认系统样式在深色下是白槽）。</summary>
        public static Style Slider()
        {
            var st = new Style(typeof(Slider));
            st.Setters.Add(new Setter(Control.TemplateProperty, SliderTpl()));
            st.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            return st;
        }

        static ControlTemplate SliderTpl()
        {
            string xaml =
                "<ControlTemplate xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" " +
                "xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\" TargetType=\"{x:Type Slider}\">" +
                  "<Grid Height=\"16\" VerticalAlignment=\"Center\">" +
                    "<Border Height=\"4\" CornerRadius=\"2\" VerticalAlignment=\"Center\" Background=\"{DynamicResource " + Theme.KLine + "}\"/>" +
                    "<Track x:Name=\"PART_Track\">" +
                      "<Track.DecreaseRepeatButton>" +
                        "<RepeatButton Command=\"{x:Static Slider.DecreaseLarge}\" Focusable=\"False\">" +
                          "<RepeatButton.Template><ControlTemplate TargetType=\"{x:Type RepeatButton}\">" +
                            "<Border Height=\"4\" VerticalAlignment=\"Center\" CornerRadius=\"2\" Background=\"{DynamicResource " + Theme.KAccent + "}\"/>" +
                          "</ControlTemplate></RepeatButton.Template>" +
                        "</RepeatButton>" +
                      "</Track.DecreaseRepeatButton>" +
                      "<Track.IncreaseRepeatButton>" +
                        "<RepeatButton Command=\"{x:Static Slider.IncreaseLarge}\" Focusable=\"False\">" +
                          "<RepeatButton.Template><ControlTemplate TargetType=\"{x:Type RepeatButton}\">" +
                            "<Border Height=\"4\" VerticalAlignment=\"Center\" Background=\"Transparent\"/>" +
                          "</ControlTemplate></RepeatButton.Template>" +
                        "</RepeatButton>" +
                      "</Track.IncreaseRepeatButton>" +
                      "<Track.Thumb>" +
                        "<Thumb Width=\"14\" Height=\"14\" Focusable=\"False\">" +
                          "<Thumb.Template><ControlTemplate TargetType=\"{x:Type Thumb}\">" +
                            "<Ellipse Width=\"14\" Height=\"14\" Fill=\"{DynamicResource " + Theme.KAccent + "}\" Stroke=\"{DynamicResource " + Theme.KSurface + "}\" StrokeThickness=\"2\"/>" +
                          "</ControlTemplate></Thumb.Template>" +
                        "</Thumb>" +
                      "</Track.Thumb>" +
                    "</Track>" +
                  "</Grid>" +
                "</ControlTemplate>";
            return (ControlTemplate)System.Windows.Markup.XamlReader.Parse(xaml);
        }

        // ---------------- TextBlock 便捷 ----------------
        public static Style Label()
        {
            var st = new Style(typeof(TextBlock));
            st.Setters.Add(new Setter(TextBlock.FontFamilyProperty, Ui.Sans));
            st.Setters.Add(new Setter(TextBlock.FontSizeProperty, 11.0));
            st.Setters.Add(new Setter(TextBlock.ForegroundProperty, Dyn(Theme.KMuted)));
            st.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(0, 0, 0, 4)));
            return st;
        }
    }
}
