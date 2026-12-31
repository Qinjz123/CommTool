using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CommTool
{
    public class NetPage : Grid, IClosable, IConfigurable
    {
        Terminal _term;
        StackPanel _stat;
        TextBlock _statInfo;
        Border _chip;
        Button _btnOpen, _btnClose;
        readonly Button[] _tabs = new Button[3];

        TcpListener _listener;
        TcpClient _client;
        UdpClient _udp;
        readonly List<TcpClient> _clients = new List<TcpClient>();
        volatile bool _running;

        static readonly string[] Types = new string[] { "TCP 服务端", "TCP 客户端", "UDP" };

        public NetPage()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition());

            Children.Add(BuildTabs());

            var bar = BuildBar();
            bar.Margin = new Thickness(0, 8, 0, 0);
            Grid.SetRow(bar, 1);
            Children.Add(bar);

            _term = new Terminal(Cfg.S.Net.SendText,
                new string[] { "<ACK>", "<ENQ>", "<EOT>", "<STX><ACK><ETX>" },
                "字符集选 HEX 时按十六进制显示收到的字节；TCP 服务端发送会广播给所有已连接客户端");
            _term.SendNow += Send;
            _term.PollTick += Send;
            _term.Send.TextChanged += (s, e) => Cfg.S.Net.SendText = _term.Send.Text;
            _term.Margin = new Thickness(0, 10, 0, 0);
            Grid.SetRow(_term, 2);
            Children.Add(_term);
        }

        FrameworkElement BuildTabs()
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            for (int i = 0; i < Types.Length; i++)
            {
                var t = Types[i];
                var b = Ui.Btn(t, Cfg.S.Net.Type == t, true, (s, e) => SetType(t));
                b.Height = 26;
                b.Padding = new Thickness(12, 0, 12, 0);
                if (i > 0) b.Margin = new Thickness(6, 0, 0, 0);
                _tabs[i] = b;
                sp.Children.Add(b);
            }
            return sp;
        }

        void SetType(string t)
        {
            if (Cfg.S.Net.Type == t) return;
            if (_running) Stop(false);
            Cfg.S.Net.Type = t;
            Cfg.Save();
            for (int i = 0; i < Types.Length; i++)
                _tabs[i].Style = Ui.BtnStyle(Types[i] == t, true);
            RefreshSum();
            _term.Log("SYS", "连接类型切换为 " + t);
        }

        FrameworkElement BuildBar()
        {
            _chip = Ui.Chip(Sum());
            _chip.Cursor = Cursors.Hand;
            _chip.ToolTip = "点击修改网口设置";
            _chip.MouseLeftButtonUp += (s, e) => OpenSettings();

            _statInfo = Ui.Muted(CharsetInfo(), 11.5);
            _statInfo.FontFamily = Ui.Mono;
            _stat = Ui.Stat("未连接", false);

            var btnSet = Ui.Btn("设置", (s, e) => OpenSettings());
            var btnPing = Ui.Btn("Ping", (s, e) => DoPing());
            var btnClear = Ui.Btn("清空日志", (s, e) => _term.Clear());
            _btnClose = Ui.Btn("关闭", (s, e) => Stop(true));
            _btnClose.IsEnabled = false;
            _btnOpen = Ui.BtnPri("开启", (s, e) => { if (_running) Stop(true); else Start(); });

            var dp = Ui.Bar(Ui.Row(10, _chip, _statInfo, _stat), Ui.Row(6, btnSet, btnPing, btnClear, _btnClose, _btnOpen));
            return Ui.Panel(dp, 7);
        }

        string Sum()
        {
            var c = Cfg.S.Net;
            if (c.Type == "TCP 服务端") return c.Type + " · 监听端口 " + c.Port;
            return c.Type + " · " + c.Ip + ":" + c.Port;
        }

        string CharsetInfo()
        {
            var c = Cfg.S.Net;
            return "字符集 " + c.Charset + " · 超时 " + c.Timeout + "ms";
        }

        void RefreshSum()
        {
            var t = _chip.Child as TextBlock;
            if (t != null) t.Text = Sum();
            _statInfo.Text = CharsetInfo();
        }

        void UpdateStat()
        {
            int n;
            lock (_clients) n = _clients.Count;
            if (_running)
            {
                string s = Cfg.S.Net.Type == "TCP 服务端" ? "监听中 · " + n + " 个客户端" : "已连接";
                Ui.SetStat(_stat, true, s);
            }
            else Ui.SetStat(_stat, false, "未连接");
        }

        // ---------------- 启停 ----------------
        void Start()
        {
            var c = Cfg.S.Net;
            try
            {
                if (c.Type == "TCP 服务端")
                {
                    _listener = new TcpListener(IPAddress.Any, c.Port);
                    _listener.Start();
                    _running = true;
                    var t = new Thread(AcceptLoop) { IsBackground = true };
                    t.Start();
                    _term.Log("SYS", "启动服务监听，端口 " + c.Port);
                }
                else if (c.Type == "TCP 客户端")
                {
                    var cli = new TcpClient();
                    _running = true;
                    var t = new Thread(() =>
                    {
                        try
                        {
                            cli.Connect(ParseIp(c.Ip), c.Port);
                            _client = cli;
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                _term.Log("SYS", "已连接 " + c.Ip + ":" + c.Port);
                                UpdateStat();
                            }));
                            RecvLoop(cli, c.Ip + ":" + c.Port);
                        }
                        catch (Exception ex)
                        {
                            Dispatcher.BeginInvoke(new Action(() => _term.Log("SYS", "连接失败：" + ex.Message)));
                            _running = false;
                        }
                    }) { IsBackground = true };
                    t.Start();
                }
                else
                {
                    _udp = new UdpClient(c.Port);
                    _running = true;
                    var t = new Thread(UdpLoop) { IsBackground = true };
                    t.Start();
                    _term.Log("SYS", "UDP 已绑定端口 " + c.Port);
                }

                _btnOpen.Content = "停止";
                _btnOpen.Style = Ui.BtnStyle(false, false);
                _btnClose.IsEnabled = true;
                UpdateStat();
            }
            catch (Exception ex)
            {
                _running = false;
                _term.Log("SYS", "启动失败：" + ex.Message);
                UpdateStat();
            }
        }

        void Stop(bool log)
        {
            bool had = _running;
            _running = false;
            try { if (_listener != null) _listener.Stop(); } catch { }
            _listener = null;
            lock (_clients)
            {
                foreach (var c in _clients) { try { c.Close(); } catch { } }
                _clients.Clear();
            }
            try { if (_client != null) _client.Close(); } catch { }
            _client = null;
            try { if (_udp != null) _udp.Close(); } catch { }
            _udp = null;
            if (_term.IsPolling) _term.StopPoll();
            if (log && had) _term.Log("SYS", "已停止");
            _btnOpen.Content = "开启";
            _btnOpen.Style = Ui.BtnStyle(true, false);
            _btnClose.IsEnabled = false;
            UpdateStat();
        }

        void AcceptLoop()
        {
            while (_running)
            {
                try
                {
                    var c = _listener.AcceptTcpClient();
                    lock (_clients) _clients.Add(c);
                    string ip = "客户端";
                    try { ip = ((IPEndPoint)c.Client.RemoteEndPoint).ToString(); } catch { }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        _term.Log("SYS", "客户端接入 " + ip);
                        UpdateStat();
                    }));
                    var t = new Thread(() => RecvLoop(c, ip)) { IsBackground = true };
                    t.Start();
                }
                catch { if (!_running) break; }
            }
        }

        void RecvLoop(TcpClient c, string who)
        {
            var buf = new byte[8192];
            try
            {
                var st = c.GetStream();
                while (_running && c.Connected)
                {
                    int n = st.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    var s = Charsets.Show(buf, n, Cfg.S.Net.Charset);
                    Dispatcher.BeginInvoke(new Action(() => _term.Log("RX", s)));
                }
            }
            catch { }
            Dispatcher.BeginInvoke(new Action(() =>
            {
                lock (_clients) _clients.Remove(c);
                _term.Log("SYS", who + " 已断开");
                UpdateStat();
            }));
        }

        void UdpLoop()
        {
            var ep = new IPEndPoint(IPAddress.Any, 0);
            while (_running)
            {
                try
                {
                    var data = _udp.Receive(ref ep);
                    var s = Charsets.Show(data, data.Length, Cfg.S.Net.Charset);
                    Dispatcher.BeginInvoke(new Action(() => _term.Log("RX", s)));
                }
                catch { if (!_running) break; }
            }
        }

        // ---------------- 发送 ----------------
        void Send()
        {
            var c = Cfg.S.Net;
            var text = _term.Send.Text;
            if (text.Length == 0) return;
            // 发送前把可见标记（<ENQ>）还原成真实控制字符，日志仍按标记显示
            var raw = Ascii.ToRaw(text);
            var bytes = Enc().GetBytes(raw);
            var show = Ascii.ToDisplay(raw);
            try
            {
                if (c.Type == "TCP 服务端")
                {
                    int n = 0;
                    lock (_clients)
                    {
                        foreach (var cl in _clients)
                        {
                            try { cl.GetStream().Write(bytes, 0, bytes.Length); n++; }
                            catch { }
                        }
                    }
                    if (n > 0) _term.Log("TX", show);
                    else _term.Log("SYS", "还没有客户端接入，无法发送");
                }
                else if (c.Type == "TCP 客户端")
                {
                    if (_client == null || !_client.Connected) { _term.Log("SYS", "未连接服务器，无法发送"); return; }
                    _client.GetStream().Write(bytes, 0, bytes.Length);
                    _term.Log("TX", show);
                }
                else
                {
                    if (_udp == null) { _term.Log("SYS", "UDP 未启动，无法发送"); return; }
                    _udp.Send(bytes, bytes.Length, new IPEndPoint(ParseIp(c.Ip), c.Port));
                    _term.Log("TX", show);
                }
            }
            catch (Exception ex)
            {
                _term.Log("SYS", "发送失败：" + ex.Message);
            }
        }

        void DoPing()
        {
            var ip = Cfg.S.Net.Ip;
            _term.Log("SYS", "Ping " + ip + " …");
            try
            {
                var p = new Ping();
                p.PingCompleted += (s, e) =>
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (e.Error != null) _term.Log("SYS", "Ping 失败：" + e.Error.Message);
                        else if (e.Reply == null || e.Reply.Status != IPStatus.Success) _term.Log("SYS", "Ping 不通 · " + (e.Reply == null ? "无响应" : e.Reply.Status.ToString()));
                        else _term.Log("SYS", "Ping 通 · " + e.Reply.RoundtripTime + "ms · " + e.Reply.Address);
                    }));
                };
                p.SendAsync(ip, 3000, null);
            }
            catch (Exception ex)
            {
                _term.Log("SYS", "Ping 失败：" + ex.Message);
            }
        }

        // ---------------- 设置 ----------------
        void OpenSettings()
        {
            var c = Cfg.S.Net;
            var cbType = Ui.Combo(Types, c.Type);
            var tbIp = Ui.Input(c.Ip, 0, true);
            var tbPort = Ui.Input(c.Port.ToString(), 0, true);
            var cbCharset = Ui.Combo(Charsets.Names, Charsets.Norm(c.Charset));
            var tbTimeout = Ui.Input(c.Timeout.ToString(), 0, true);
            var ckKeep = Ui.Chk("启用 TCP 心跳 (KeepAlive)", c.KeepAlive);
            var ckReconn = Ui.Chk("客户端断开后自动重连", c.AutoReconnect);

            var ipRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            foreach (var ip in LocalIps())
            {
                var chip = Ui.Chip(ip);
                chip.Cursor = Cursors.Hand;
                chip.Margin = new Thickness(0, 0, 6, 0);
                chip.MouseLeftButtonUp += (s, e) => tbIp.Text = ip;
                ipRow.Children.Add(chip);
            }
            var btnRefresh = Ui.Btn("刷新当前电脑 IP", false, true, null);
            btnRefresh.Margin = new Thickness(6, 0, 0, 0);

            var body = Ui.Col(0,
                Overlay.Sec("连接类型与参数默认值"),
                Overlay.Form(3,
                    new string[] { "连接类型", "IP（客户端 / UDP 目标）", "端口" },
                    new FrameworkElement[] { cbType, tbIp, tbPort }),
                Overlay.Form(3,
                    new string[] { "字符集", "超时 (ms)", "" },
                    new FrameworkElement[] { cbCharset, tbTimeout, new Border() }),
                Overlay.Sec("本机地址（点击填入上方 IP）"),
                ipRow,
                Overlay.Sec("连接选项"),
                Ui.Col(8, ckKeep, ckReconn));

            Overlay.Show("网口调试设置", "保存后缓存到本机注册表，下次打开自动加载", body, () =>
            {
                c.Type = Str(cbType);
                c.Ip = tbIp.Text.Trim();
                int d; if (int.TryParse(tbPort.Text, out d)) c.Port = d;
                c.Charset = Str(cbCharset);
                if (int.TryParse(tbTimeout.Text, out d)) c.Timeout = d;
                c.KeepAlive = ckKeep.IsChecked == true;
                c.AutoReconnect = ckReconn.IsChecked == true;
                Cfg.Save();
                for (int i = 0; i < Types.Length; i++) _tabs[i].Style = Ui.BtnStyle(Types[i] == c.Type, true);
                RefreshSum();
                _term.Log("SYS", "网口设置已更新 · " + Sum());
            }, () =>
            {
                Cfg.S.Net = new NetCfg();
                Cfg.Save();
                RefreshSum();
            });
        }

        static string Str(SelectBox c) { return c.SelectedItem == null ? "" : c.SelectedItem.ToString(); }

        static IPAddress ParseIp(string s)
        {
            IPAddress a;
            if (!string.IsNullOrEmpty(s) && IPAddress.TryParse(s, out a)) return a;
            return IPAddress.Any;
        }

        static string[] LocalIps()
        {
            try
            {
                var list = new List<string>();
                foreach (var ip in Dns.GetHostAddresses(Dns.GetHostName()))
                    if (ip.AddressFamily == AddressFamily.InterNetwork) list.Add(ip.ToString());
                if (list.Count == 0) list.Add("127.0.0.1");
                return list.ToArray();
            }
            catch { return new string[] { "127.0.0.1" }; }
        }

        Encoding Enc()
        {
            return Charsets.Of(Cfg.S.Net.Charset);
        }

        public void OpenConfig() { OpenSettings(); }

        public void OnClose()
        {
            Stop(false);
        }
    }
}
