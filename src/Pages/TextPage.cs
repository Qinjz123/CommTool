using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace CommTool
{
    /// <summary>文本工具：按钮行为与原 CommDemo 的 FrmTXT 保持一致。</summary>
    public class TextPage : Grid
    {
        TextBox _text;
        TextBlock _info;
        Image _img;
        TextBlock _imgHint;
        TextBlock _imgFmt;
        Border _imgBox;
        byte[] _imgBytes;

        public TextPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());

            Children.Add(BuildButtons());

            var body = BuildBody();
            body.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(body, 1);
            Children.Add(body);
        }

        FrameworkElement BuildButtons()
        {
            var rows = new StackPanel();

            rows.Children.Add(Group("编码转换", new string[] {
                "Hex→ASC", "ASC→Hex", "Ascii→Str", "Str→Ascii", "Base64 编码", "Base64 解码" }));

            var r2 = Group("进制转换", new string[] {
                "10 进制→16", "16 进制→10", "压缩", "Base64→Gzip→Base64" });
            r2.Margin = new Thickness(0, 8, 0, 0);
            rows.Children.Add(r2);

            var r3 = Group("图片与文档", new string[] {
                "Base64→图片", "图片→Base64", "HEX→图片", "Base64→PDF" });
            r3.Margin = new Thickness(0, 8, 0, 0);
            rows.Children.Add(r3);

            return Ui.Panel(rows, 12);
        }

        StackPanel Group(string title, string[] items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var lb = Ui.Label(title);
            lb.Margin = new Thickness(0, 0, 10, 0);
            lb.Width = 62;
            lb.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(lb);

            for (int i = 0; i < items.Length; i++)
            {
                var name = items[i];
                var b = Ui.Btn(name, false, true, (s, e) => Run(name));
                b.Height = 26;
                b.Padding = new Thickness(10, 0, 10, 0);
                if (i > 0) b.Margin = new Thickness(6, 0, 0, 0);
                sp.Children.Add(b);
            }
            return sp;
        }

        FrameworkElement BuildBody()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });

            // 左：文本内容
            var lh = new Grid();
            lh.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            lh.RowDefinitions.Add(new RowDefinition());
            lh.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _info = Ui.Muted("0 行 · 0 字符", 10.5);
            var head = Ui.Bar(Ui.Row(8, Ui.Txt("文本内容", 12.5, false, true, false), _info),
                Ui.Row(6,
                    Ui.Btn("复制", false, true, (s, e) => CopyText()),
                    Ui.Btn("清除", false, true, (s, e) => { _text.Text = ""; })));
            head.Margin = new Thickness(0, 0, 0, 8);
            lh.Children.Add(head);

            _text = Ui.Area(Cfg.S.Text.Content, true);
            _text.TextChanged += (s, e) =>
            {
                Cfg.S.Text.Content = _text.Text;
                int lines = _text.Text.Length == 0 ? 0 : _text.Text.Split('\n').Length;
                _info.Text = lines + " 行 · " + _text.Text.Length + " 字符";
            };
            Grid.SetRow(_text, 1);
            lh.Children.Add(_text);

            var tip = Ui.Muted("Ascii↔Str 为 <ENQ>/<CR>/<LF> 等控制字符互转；Base64 按 UTF-8；Hex 可带空格或换行", 10.5);
            tip.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(tip, 2);
            lh.Children.Add(tip);

            var left = Ui.Panel(lh, 12);
            left.Margin = new Thickness(0, 0, 10, 0);
            g.Children.Add(left);

            // 右：图片预览
            var rg = new Grid();
            rg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rg.RowDefinitions.Add(new RowDefinition());
            rg.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _imgFmt = Ui.Muted("", 10.5);
            var rhead = Ui.Bar(Ui.Txt("图片预览", 12.5, false, true, false), _imgFmt);
            rhead.Margin = new Thickness(0, 0, 0, 8);
            rg.Children.Add(rhead);

            _img = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(6) };
            _imgHint = Ui.Muted("尚未选择图片", 11);
            _imgHint.HorizontalAlignment = HorizontalAlignment.Center;
            _imgHint.VerticalAlignment = VerticalAlignment.Center;
            var grid = new Grid();
            grid.Children.Add(_img);
            grid.Children.Add(_imgHint);

            _imgBox = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Child = grid };
            Ui.Res(_imgBox, Border.BackgroundProperty, Theme.KSurface2);
            Ui.Res(_imgBox, Border.BorderBrushProperty, Theme.KLine);
            Grid.SetRow(_imgBox, 1);
            rg.Children.Add(_imgBox);

            var foot = Ui.Row(6,
                Ui.Btn("选择图片…", false, true, (s, e) => PickImage()),
                Ui.Btn("另存图片…", false, true, (s, e) => SaveImage()));
            foot.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(foot, 2);
            rg.Children.Add(foot);

            var right = Ui.Panel(rg, 12);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);

            return g;
        }

        // ---------------- 转换 ----------------
        void Run(string name)
        {
            try
            {
                switch (name)
                {
                    // 原程序：去掉空格后按字节转字符，奇数长度返回 Invalid hex string.
                    case "Hex→ASC":
                        {
                            string hex = _text.Text.Replace(" ", "").Replace("\r", "").Replace("\n", "");
                            if (hex.Length % 2 != 0) { _text.Text = "Invalid hex string."; break; }
                            var sb = new StringBuilder();
                            for (int i = 0; i < hex.Length; i += 2)
                                sb.Append((char)Convert.ToInt32(hex.Substring(i, 2), 16));
                            _text.Text = sb.ToString();
                            break;
                        }
                    // 原程序：逐字符 ToString("X2")，每个字符后跟一个空格
                    case "ASC→Hex":
                        {
                            var sb = new StringBuilder();
                            foreach (var ch in _text.Text) sb.Append(((int)ch).ToString("X2")).Append(' ');
                            _text.Text = sb.ToString();
                            break;
                        }
                    // 原程序：Ascii.AsciiToStr / StrToAscii，即 <ENQ> ↔ \u0005
                    case "Ascii→Str": _text.Text = Ascii.ToDisplay(_text.Text); break;
                    case "Str→Ascii": _text.Text = Ascii.ToRaw(_text.Text); break;
                    // 原程序：UTF8 编解码
                    case "Base64 编码": _text.Text = Convert.ToBase64String(Encoding.UTF8.GetBytes(_text.Text)); break;
                    case "Base64 解码":
                        {
                            var b = Convert.FromBase64String(Strip(_text.Text));
                            _text.Text = Encoding.UTF8.GetString(b);
                            break;
                        }
                    // 原程序：Convert.ToInt32().ToString("X2") / Convert.ToInt32(text, 16)
                    case "10 进制→16": _text.Text = Convert.ToInt32(_text.Text.Trim()).ToString("X2"); break;
                    case "16 进制→10": _text.Text = Convert.ToInt32(_text.Text.Trim(), 16).ToString(); break;
                    // 原程序没有这个按钮，做成 Base64→Gzip→Base64 的反向：文本 → Gzip → Base64
                    case "压缩": _text.Text = Convert.ToBase64String(Gzip(Encoding.UTF8.GetBytes(_text.Text))); break;
                    // 原程序：Base64 解码 → Gzip 解压 → 再 Base64 编码
                    case "Base64→Gzip→Base64":
                        {
                            var gz = Convert.FromBase64String(Strip(_text.Text));
                            _text.Text = Convert.ToBase64String(Gunzip(gz));
                            break;
                        }
                    case "Base64→图片": ShowImage(Convert.FromBase64String(Strip(_text.Text))); break;
                    case "HEX→图片": ShowImage(HexToBytes(_text.Text)); break;
                    // 原程序：把当前预览图按自身格式转 Base64，没有图直接提示
                    case "图片→Base64": ImageToBase64(); break;
                    case "Base64→PDF": SavePdf(Convert.FromBase64String(Strip(_text.Text))); break;
                }
            }
            catch (Exception ex)
            {
                Overlay.Error("失败！" + ex.Message);
            }
        }

        /// <summary>去掉 Base64 里的空白与换行，原程序 Base64=>Image 也这么做。</summary>
        static string Strip(string s)
        {
            var sb = new StringBuilder(s.Length);
            foreach (var c in s) if (!char.IsWhiteSpace(c)) sb.Append(c);
            return sb.ToString();
        }

        static byte[] HexToBytes(string s)
        {
            s = Strip(s).Replace("0x", "").Replace("0X", "").Replace("-", "");
            if (s.Length % 2 == 1) s = "0" + s;
            var b = new byte[s.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(s.Substring(i * 2, 2), 16);
            return b;
        }

        static byte[] Gzip(byte[] raw)
        {
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionMode.Compress, true)) gz.Write(raw, 0, raw.Length);
                return ms.ToArray();
            }
        }

        static byte[] Gunzip(byte[] data)
        {
            using (var input = new MemoryStream(data))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var outp = new MemoryStream())
            {
                var buf = new byte[8192];
                int n;
                while ((n = gz.Read(buf, 0, buf.Length)) > 0) outp.Write(buf, 0, n);
                return outp.ToArray();
            }
        }

        // ---------------- 图片 ----------------
        void ShowImage(byte[] data)
        {
            var bmp = LoadBmp(data);
            if (bmp == null)
            {
                _img.Source = null;
                _imgBytes = null;
                _imgFmt.Text = "";
                _imgHint.Visibility = Visibility.Visible;
                Overlay.Error("失败！这些数据不是可识别的图片");
                return;
            }
            _img.Source = bmp;
            _imgBytes = data;
            _imgFmt.Text = "图片格式：" + PicType(data);
            _imgHint.Visibility = Visibility.Collapsed;
        }

        static BitmapImage LoadBmp(byte[] data)
        {
            try
            {
                var ms = new MemoryStream(data);
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.StreamSource = ms;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch { return null; }
        }

        /// <summary>按文件头判断图片格式，和原程序 GetPicType 的取值一致。</summary>
        static string PicType(byte[] b)
        {
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "PNG";
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) return "Jpeg";
            if (b.Length > 6 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46) return "Gif";
            if (b.Length > 2 && b[0] == 0x42 && b[1] == 0x4D) return "Bmp";
            if (b.Length > 4 && b[0] == 0 && b[1] == 0 && b[2] == 1 && b[3] == 0) return "Icon";
            return "未识别";
        }

        void ImageToBase64()
        {
            if (_imgBytes == null || _img.Source == null)
            {
                Overlay.Error("图片不能为空");
                return;
            }
            _text.Text = Convert.ToBase64String(_imgBytes);
        }

        void PickImage()
        {
            var dlg = new OpenFileDialog { Filter = "图片文件|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico|所有文件|*.*" };
            if (dlg.ShowDialog() != true) return;
            try { ShowImage(File.ReadAllBytes(dlg.FileName)); }
            catch (Exception ex) { Overlay.Error(ex.Message); }
        }

        void SaveImage()
        {
            var bmp = _img.Source as BitmapSource;
            if (bmp == null) { Overlay.Error("图片不能为空"); return; }
            var dlg = new SaveFileDialog
            {
                Filter = "PNG 图片|*.png|JPEG 图片|*.jpg|BMP 图片|*.bmp|GIF 图片|*.gif",
                FileName = "preview.png"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                string ext = Path.GetExtension(dlg.FileName).ToLower();
                BitmapEncoder enc;
                if (ext == ".jpg" || ext == ".jpeg") enc = new JpegBitmapEncoder();
                else if (ext == ".bmp") enc = new BmpBitmapEncoder();
                else if (ext == ".gif") enc = new GifBitmapEncoder();
                else enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var fs = File.Create(dlg.FileName)) enc.Save(fs);
                Overlay.Error("图片保存成功！");
            }
            catch (Exception ex) { Overlay.Error(ex.Message); }
        }

        void SavePdf(byte[] data)
        {
            var dlg = new SaveFileDialog { Filter = "PDF 文件|*.pdf", FileName = "output.pdf" };
            if (dlg.ShowDialog() != true) return;
            try
            {
                File.WriteAllBytes(dlg.FileName, data);
                Overlay.Error("PDF 保存成功！");
            }
            catch (Exception ex) { Overlay.Error(ex.Message); }
        }

        void CopyText()
        {
            try { if (_text.Text.Length > 0) Clipboard.SetText(_text.Text); }
            catch { }
        }
    }
}
