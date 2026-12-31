using System;
using System.IO.Ports;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CommTool
{
    public class CommPage : Grid, IClosable, IConfigurable
    {
        SerialPort _sp;
        Terminal _term;
        StackPanel _stat;
        TextBlock _statInfo;
        Border _chip;
        Button _btnOpen, _btnClose;

        public CommPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());

            Children.Add(BuildBar());

            _term = new Terminal(Cfg.S.Comm.SendText,
                new string[] { "<ACK>", "<ENQ>", "<EOT>", "<STX><ACK><ETX>" },
                "字符集选 HEX 时按十六进制显示收到的字节；勾选即自动轮询发送");
            _term.SendNow += Send;
            _term.PollTick += Send;
            _term.Send.TextChanged += (s, e) => Cfg.S.Comm.SendText = _term.Send.Text;
            _term.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(_term, 1);
            Children.Add(_term);
        }

        FrameworkElement BuildBar()
        {
            _chip = Ui.Chip(Sum());
            _chip.Cursor = Cursors.Hand;
            _chip.ToolTip = "点击修改串口设置";
            _chip.MouseLeftButtonUp += (s, e) => OpenSettings();

            _statInfo = Ui.Muted(ProtocolInfo(), 11.5);
            _statInfo.FontFamily = Ui.Mono;
            _stat = Ui.Stat("未连接", false);

            var btnSet = Ui.Btn("设置", (s, e) => OpenSettings());
            var btnClear = Ui.Btn("清空日志", (s, e) => _term.Clear());
            _btnClose = Ui.Btn("关闭", (s, e) => ClosePort());
            _btnClose.IsEnabled = false;
            _btnOpen = Ui.BtnPri("打开串口", (s, e) => TogglePort());

            var dp = Ui.Bar(Ui.Row(10, _chip, _statInfo, _stat), Ui.Row(6, btnSet, btnClear, _btnClose, _btnOpen));
            return Ui.Panel(dp, 7);
        }

        string Sum()
        {
            var c = Cfg.S.Comm;
            return string.Format("{0} · {1},{2},{3},{4}", c.Port, c.Baud, ParityCode(c.Parity), c.DataBits, c.StopBits);
        }

        string ProtocolInfo()
        {
            var c = Cfg.S.Comm;
            return "协议 " + c.Protocol + " · 字符集 " + c.Charset;
        }

        void RefreshSum()
        {
            var t = _chip.Child as TextBlock;
            if (t != null) t.Text = Sum();
            if (_statInfo != null) _statInfo.Text = ProtocolInfo();
        }

        void TogglePort()
        {
            if (_sp != null && _sp.IsOpen) ClosePort();
            else OpenPort();
        }

        void OpenPort()
        {
            var c = Cfg.S.Comm;
            try
            {
                var sp = new SerialPort(c.Port, c.Baud, ParityOf(c.Parity), c.DataBits, StopOf(c.StopBits));
                sp.Encoding = Charsets.Of(c.Charset);
                sp.DtrEnable = c.DtrEnable;
                sp.RtsEnable = c.RtsEnable;
                sp.DiscardNull = c.DiscardNull;
                sp.ReadTimeout = c.ReadTimeout;
                sp.WriteTimeout = c.SendTimeout;
                sp.DataReceived += OnData;
                sp.Open();
                _sp = sp;
                _term.Log("SYS", c.Port + " 已打开 · " + Sum());
                Ui.SetStat(_stat, true, "已连接");
                _btnOpen.Content = "关闭串口";
                _btnOpen.Style = Ui.BtnStyle(false, false);
                _btnClose.IsEnabled = true;
            }
            catch (Exception ex)
            {
                _sp = null;
                _term.Log("SYS", "打开失败：" + ex.Message);
                Ui.SetStat(_stat, false, "未连接");
            }
        }

        void ClosePort()
        {
            _term.StopPoll();
            bool had = _sp != null;
            try
            {
                if (_sp != null)
                {
                    _sp.DataReceived -= OnData;
                    if (_sp.IsOpen) _sp.Close();
                    _sp.Dispose();
                }
            }
            catch { }
            _sp = null;
            if (had) _term.Log("SYS", "串口已关闭");
            Ui.SetStat(_stat, false, "未连接");
            _btnOpen.Content = "打开串口";
            _btnOpen.Style = Ui.BtnStyle(true, false);
            _btnClose.IsEnabled = false;
        }

        void Send()
        {
            if (_sp == null || !_sp.IsOpen) { _term.Log("SYS", "串口未打开，无法发送"); return; }
            var text = _term.Send.Text;
            if (text.Length == 0) return;
            // 发送前把可见标记（<ENQ>）还原成真实控制字符，日志仍按标记显示
            var raw = Ascii.ToRaw(text);
            try
            {
                _sp.Write(raw);
                _term.Log("TX", Ascii.ToDisplay(raw));
            }
            catch (Exception ex)
            {
                _term.Log("SYS", "发送失败：" + ex.Message);
            }
        }

        void OnData(object sender, SerialDataReceivedEventArgs e)
        {
            try
            {
                var sp = _sp;
                if (sp == null || !sp.IsOpen) return;
                int n = sp.BytesToRead;
                if (n <= 0) return;
                var buf = new byte[n];
                int read = sp.Read(buf, 0, n);
                // 字符集选 HEX 时按十六进制显示，其余按所选编码解码，
                // CR/LF 等不可见字符统一转成 <CR><LF> 之类的标记，与原程序一致
                string show = Charsets.Show(buf, read, Cfg.S.Comm.Charset);
                Dispatcher.BeginInvoke(new Action(() => _term.Log("RX", show)));
            }
            catch { }
        }

        // ---------------- 设置 ----------------
        void OpenSettings()
        {
            var c = Cfg.S.Comm;
            var ports = PortNames();
            if (ports.Length == 0 || Array.IndexOf(ports, c.Port) < 0)
            {
                var list = new string[ports.Length + 1];
                list[0] = c.Port;
                Array.Copy(ports, 0, list, 1, ports.Length);
                ports = list;
            }

            var cbPort = Ui.Combo(ports, c.Port);
            var cbBaud = Ui.Combo(new string[] { "2400", "4800", "9600", "19200", "38400", "57600", "115200" }, c.Baud.ToString());
            var cbParity = Ui.Combo(new string[] { "无", "奇", "偶", "标记", "空格" }, c.Parity);
            var cbData = Ui.Combo(new string[] { "8", "7", "6", "5" }, c.DataBits.ToString());
            var cbStop = Ui.Combo(new string[] { "1", "1.5", "2" }, c.StopBits);
            var cbProto = Ui.Combo(new string[] { "None", "ASTM", "HL7" }, c.Protocol);
            var cbCharset = Ui.Combo(Charsets.Names, Charsets.Norm(c.Charset));
            var tbSendTo = Ui.Input(c.SendTimeout.ToString(), 0, true);
            var tbReadTo = Ui.Input(c.ReadTimeout.ToString(), 0, true);

            var ckDtr = Ui.Chk("DtrEnable", c.DtrEnable);
            var ckNull = Ui.Chk("DiscardNull", c.DiscardNull);
            var ckRts = Ui.Chk("RtsEnable", c.RtsEnable);
            var ckAuto = Ui.Chk("自动枚举电脑上所有串口列表", c.AutoEnumPort);

            var body = Ui.Col(0,
                Overlay.Sec("连接参数默认值（打开串口时自动套用）"),
                Overlay.Form(3,
                    new string[] { "串口号", "波特率", "校验位", "数据位", "停止位", "协议" },
                    new FrameworkElement[] { cbPort, cbBaud, cbParity, cbData, cbStop, cbProto }),
                Overlay.Sec("串口参数"),
                Overlay.Form(3,
                    new string[] { "字符集", "发送超时 (ms)", "接收超时 (ms)" },
                    new FrameworkElement[] { cbCharset, tbSendTo, tbReadTo }),
                Overlay.Sec("打开选项"),
                Ui.Col(8, ckDtr, ckNull, ckRts, ckAuto));

            Overlay.Show("串口调试设置", "保存后缓存到本机注册表，下次打开自动加载", body, () =>
            {
                c.Port = Str(cbPort);
                int d; if (int.TryParse(Str(cbBaud), out d)) c.Baud = d;
                c.Parity = Str(cbParity);
                if (int.TryParse(Str(cbData), out d)) c.DataBits = d;
                c.StopBits = Str(cbStop);
                c.Protocol = Str(cbProto);
                c.Charset = Str(cbCharset);
                if (int.TryParse(tbSendTo.Text, out d)) c.SendTimeout = d;
                if (int.TryParse(tbReadTo.Text, out d)) c.ReadTimeout = d;
                c.DtrEnable = ckDtr.IsChecked == true;
                c.DiscardNull = ckNull.IsChecked == true;
                c.RtsEnable = ckRts.IsChecked == true;
                c.AutoEnumPort = ckAuto.IsChecked == true;
                Cfg.Save();
                RefreshSum();
                _term.Log("SYS", "串口设置已更新 · " + Sum());
            }, () =>
            {
                Cfg.S.Comm = new CommCfg();
                Cfg.Save();
                RefreshSum();
            });
        }

        static string Str(SelectBox c) { return c.SelectedItem == null ? "" : c.SelectedItem.ToString(); }

        static string[] PortNames()
        {
            try { var n = SerialPort.GetPortNames(); Array.Sort(n); return n; }
            catch { return new string[0]; }
        }

        static string ParityCode(string s)
        {
            switch (s) { case "奇": return "O"; case "偶": return "E"; case "标记": return "M"; case "空格": return "S"; default: return "N"; }
        }

        static Parity ParityOf(string s)
        {
            switch (s) { case "奇": return Parity.Odd; case "偶": return Parity.Even; case "标记": return Parity.Mark; case "空格": return Parity.Space; default: return Parity.None; }
        }

        static StopBits StopOf(string s)
        {
            if (s == "2") return StopBits.Two;
            if (s == "1.5") return StopBits.OnePointFive;
            return StopBits.One;
        }

        public void OpenConfig() { OpenSettings(); }

        public void OnClose()
        {
            try { _term.StopPoll(); } catch { }
            try
            {
                if (_sp != null)
                {
                    _sp.DataReceived -= OnData;
                    if (_sp.IsOpen) _sp.Close();
                    _sp.Dispose();
                }
            }
            catch { }
            _sp = null;
        }
    }
}
