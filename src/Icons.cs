using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CommTool
{
    /// <summary>
    /// 工具图标，统一 24×24 视框的线性描边风格（比原来在方块里塞一个汉字干净）。
    /// 描边色用 DynamicResource，跟随主题和选中态。
    /// </summary>
    static class Icons
    {
        public static string Data(string id)
        {
            switch (id)
            {
                // 串口：插头（两根针 + 身体 + 线）
                case "comm":
                    return "M9 3v4 M15 3v4 M6 7h12v5a6 6 0 0 1-12 0z M12 18v3";
                // 网口：地球
                case "net":
                    return "M3 12a9 9 0 1 0 18 0a9 9 0 1 0-18 0 M3 12h18 M12 3c3.2 3.1 3.2 14.9 0 18 M12 3c-3.2 3.1-3.2 14.9 0 18";
                // 文本：文档 + 折角 + 两行字
                case "text":
                    return "M7 3h6l5 5v13H7z M13 3v5h5 M10 13h5 M10 17h4";
                // 数据库：圆柱
                case "db":
                    return "M4 6c0-1.7 3.6-3 8-3s8 1.3 8 3-3.6 3-8 3-8-1.3-8-3z M4 6v12c0 1.7 3.6 3 8 3s8-1.3 8-3V6 M4 12c0 1.7 3.6 3 8 3s8-1.3 8-3";
                // Excel：表格
                case "excel":
                    return "M4 5h16v14H4z M4 10h16 M4 14.5h16 M9.5 5v14 M14.5 5v14";
                // 内容搜索：放大镜里两行字
                case "search":
                    return "M4 10.5a6.5 6.5 0 1 0 13 0a6.5 6.5 0 1 0-13 0 M15.4 15.4L20 20 M8 8.5h5 M8 11.5h3.5";
                // 文件搜索：文件夹
                case "files":
                    return "M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z";
                // JSON：一对大括号 + 中间两个点
                case "json":
                    return "M9 3c-2 0-2.2 1.6-2.2 3.4S6 9.6 4.6 10v4c1.4.4 2.2 1 2.2 3.6S7 21 9 21"
                         + " M15 3c2 0 2.2 1.6 2.2 3.4S18 9.6 19.4 10v4c-1.4.4-2.2 1-2.2 3.6S17 21 15 21"
                         + " M10.4 10.6v1 M13.6 10.6v1";
                // XML：一对尖括号 + 中间斜杠（</>）
                case "xml":
                    return "M8 4L3 12l5 8 M16 4l5 8-5 8 M14.5 4l-5 16";
                // HTTP：纸飞机（发送）
                case "http":
                    return "M21 3.5L10.5 14 M21 3.5l-6.5 17-3.5-7-7-3.5z";
                // WebService：地球（圆 + 经纬线）
                case "ws":
                    return "M12 3a9 9 0 1 0 0.01 0 M3 12h18 M12 3c-4 2.6-4 15.4 0 18 M12 3c4 2.6 4 15.4 0 18";
                // 网络诊断：信号弧（三道弧 + 圆点）
                case "netdiag":
                    return "M4.6 19.4a1 1 0 1 0 2 0a1 1 0 1 0-2 0 M7.4 16.6a6.5 6.5 0 0 1 9.2 0"
                         + " M4.2 13.4a11.2 11.2 0 0 1 15.6 0 M1 10.2a16 16 0 0 1 22 0";
                // 图片转文字：四角取景框 + 中间两行字
                case "ocr":
                    return "M4 8.5V6a2 2 0 0 1 2-2h2.5 M15.5 4H18a2 2 0 0 1 2 2v2.5"
                         + " M20 15.5V18a2 2 0 0 1-2 2h-2.5 M8.5 20H6a2 2 0 0 1-2-2v-2.5"
                         + " M8.5 9.5h7 M8.5 13.5h4.5";
                // 图片工具：相框 + 太阳 + 山
                case "img":
                    return "M4 5h16v14H4z M8 10.2a1.4 1.4 0 1 0 2.8 0a1.4 1.4 0 1 0-2.8 0"
                         + " M4 16l4.5-4 3.5 3 3-2.5 5 4.5";
                // PDF：文档折角 + 中间 A 字（PDF 的典型标识）
                case "pdf":
                    return "M7 3h6l5 5v13H7z M13 3v5h5 M9.5 17.2l2.5-5.8 2.5 5.8 M10.3 15.3h3.4";
                // FTP：服务器机架 + 上下传输箭头
                case "ftp":
                    return "M4 4h16v6H4z M4 14h16v6H4z M7 7h2 M7 17h2 M11 12.5h5 M13.5 10l-2.5 2.5 2.5 2.5";
                // 时间戳：钟表（圆 + 时针对上、分针朝右下）
                case "time":
                    return "M12 3a9 9 0 1 0 0.01 0 M12 7.6V12l3.3 2.1";
                default:
                    return "M4 4h16v16H4z";
            }
        }

        /// <summary>size 是显示边长；strokeKey 是主题键（Theme.KMuted / KAccent / KAccentText）。</summary>
        public static Path Make(string id, double size, double thickness, string strokeKey)
        {
            var p = new Path
            {
                Data = Geometry.Parse(Data(id)),
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = null,
                Stretch = Stretch.Uniform,
                Width = size,
                Height = size,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Ui.Res(p, Shape.StrokeProperty, strokeKey);
            return p;
        }

        // ---- 应用标识：和 exe 图标同一套造型（圆角方块 + 循环双箭头），矢量绘制 ----

        // 32×32 设计网格里箭头本体的外接范围，用于居中缩放（与 tools/MakeIcon.cs 一致）
        const double MinX = 1.9, MaxX = 27.9, MinY = 8.6, MaxY = 23.6;
        const double Cx = (MinX + MaxX) / 2, Cy = (MinY + MaxY) / 2;

        static readonly Color LogoTop = Color.FromRgb(0x47, 0x47, 0x7F);
        static readonly Color LogoBottom = Color.FromRgb(0x16, 0x16, 0x2E);
        static readonly Color LogoInk = Color.FromRgb(0xA9, 0xB4, 0xFF);

        /// <summary>标题栏左上角的应用图标；size 是边长，小尺寸自动加粗箭头。</summary>
        public static FrameworkElement AppLogo(double size)
        {
            // 标题栏尺寸不大，但用「大图」那套造型（箭头靠头部相接）比小图标那套更完整
            bool small = false;
            double g = size < 32 ? 1.18 : 1.14;
            double s = (small ? 0.88 : 0.82) * size / (MaxX - MinX);

            // 多个子图形要叠在一起（箭杆压住横线），必须用 Nonzero，否则重叠处会被挖空
            var geo = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var one in Arrows(g, small)) geo.Children.Add(one);

            var m = Matrix.Identity;
            m.Translate(-Cx, -Cy);
            m.Scale(s, s);
            m.Translate(size / 2, size / 2);
            geo.Transform = new MatrixTransform(m);

            var ink = new SolidColorBrush(LogoInk);
            ink.Freeze();

            var box = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(size * 0.19),
                Background = new LinearGradientBrush(LogoTop, LogoBottom, new Point(0.08, 0), new Point(0.92, 1)),
                Child = new Path { Data = geo, Fill = ink }
            };
            box.HorizontalAlignment = HorizontalAlignment.Center;
            box.VerticalAlignment = VerticalAlignment.Center;
            return box;
        }

        // 两个箭头：左下向上 + 顶部横线折下成向下箭头
        static List<Geometry> Arrows(double g, bool small)
        {
            var list = new List<Geometry>();

            double stem = 4.5 * g;
            double cap = (small ? 3.8 : 4.4) * g;
            double headHalf = 5.7 * (1 + (g - 1) * 0.1);

            double upX = small ? 7.0 : 7.6, upTop = small ? 8.4 : 8.6;
            double upBase = small ? 15.1 : 15.4, upFoot = small ? 23.2 : 23.4;
            double dnX = small ? 23.0 : 22.2, dnBase = small ? 17.6 : 17.2, dnTip = small ? 24.2 : 23.6;
            double barX0 = small ? 15.4 : 12.7, vX = dnX;

            list.Add(Tri(upX, upTop, upBase, headHalf, true));
            list.Add(new RectangleGeometry(new Rect(upX - stem / 2, upBase - 0.4, stem, upFoot - upBase + 0.4)));

            list.Add(new RectangleGeometry(new Rect(barX0, upTop + 0.05, vX + stem / 2 - barX0, cap)));
            list.Add(new RectangleGeometry(new Rect(vX - stem / 2, upTop + 0.05, stem, dnBase - upTop - 0.05)));
            list.Add(Tri(dnX, dnTip, dnBase, headHalf, false));

            return list;
        }

        static Geometry Tri(double cx, double apex, double bas, double half, bool up)
        {
            var fig = new PathFigure { StartPoint = new Point(cx, apex), IsClosed = true, IsFilled = true };
            fig.Segments.Add(new LineSegment(new Point(cx + half, bas), true));
            fig.Segments.Add(new LineSegment(new Point(cx - half, bas), true));
            var pg = new PathGeometry();
            pg.Figures.Add(fig);
            return pg;
        }
    }
}
