using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace CommTool
{
    /// <summary>FTP 目录里的一条文件 / 目录记录。</summary>
    public class FtpItem
    {
        public bool IsDir;
        public string Name;
        public long Size;
        public string Modified;
        public string Perms;
    }

    /// <summary>FTP 协议异常，带服务器原始响应，便于现场定位。</summary>
    public class FtpException : Exception
    {
        public string Reply;
        public FtpException(string msg, string reply) : base(msg) { Reply = reply; }
    }

    /// <summary>
    /// 轻量 FTP 客户端：自己维护控制通道（TcpClient / SslStream），
    /// 因此每条原始命令与多行响应都能回写到调试日志，也支持 PASV 返回内网 IP 时覆盖。
    /// 同步阻塞式调用，页面层放在后台线程执行，避免界面卡死。
    /// </summary>
    public class FtpClient : IDisposable
    {
        public Action<string, string> OnLine;

        public string Host = "";
        public int Port = 21;
        public string User = "";
        public string Password = "";
        public bool Passive = true;
        public bool UseSsl = false;
        public bool ImplicitSsl = false;
        public string PasvOverrideIp = "";
        public Encoding TextEncoding = new UTF8Encoding(false);
        public int TimeoutSec = 10;

        TcpClient _tcp;
        Stream _ctrl;
        StreamReader _reader;
        StreamWriter _writer;
        bool _connected;
        string _pwd = "/";

        public bool Connected { get { return _connected; } }
        public string CurrentDir { get { return _pwd; } }

        static readonly Regex RxUnix = new Regex(
            @"^(?<p>[d\-l][rwxstST\-]{9})\s+\d+\s+\S+\s+\S+\s+(?<s>\d+)\s+(?<m1>\S+)\s+(?<m2>\S+)\s+(?<m3>\S+)\s+(?<n>.+)$",
            RegexOptions.Compiled);
        static readonly Regex RxDos = new Regex(
            @"^(?<d>\d{2}-\d{2}-\d{2})\s+(?<t>\d{2}:\d{2}[AP]M)\s+(?<s><DIR>|\d+)\s+(?<n>.+)$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex RxPasv = new Regex(@"\((\d+),(\d+),(\d+),(\d+),(\d+),(\d+)\)", RegexOptions.Compiled);

        void Log(string dir, string text)
        {
            var h = OnLine;
            if (h != null) h(dir, text);
        }

        /// <summary>连接并登录；选 FTPS 时端口 990 按隐式 TLS、其余按显式 AUTH TLS。</summary>
        public void Connect()
        {
            if (_connected) Disconnect();
            if (string.IsNullOrEmpty(Host)) throw new FtpException("主机不能为空", "");
            if (Port <= 0) Port = 21;
            if (TimeoutSec < 1) TimeoutSec = 10;

            Log("SYS", "连接 " + Host + ":" + Port + (UseSsl ? (Port == 990 ? " · FTPS 隐式" : " · FTPS 显式") : " · FTP"));
            _tcp = new TcpClient();
            _tcp.ReceiveTimeout = TimeoutSec * 1000;
            _tcp.SendTimeout = TimeoutSec * 1000;
            _tcp.Connect(Host, Port);

            if (UseSsl && Port == 990)
            {
                var ssl = new SslStream(_tcp.GetStream(), false, new RemoteCertificateValidationCallback(delegate { return true; }));
                ssl.AuthenticateAsClient(Host);
                _ctrl = ssl;
            }
            else
                _ctrl = _tcp.GetStream();

            _reader = new StreamReader(_ctrl, TextEncoding, false, 1024);
            _writer = new StreamWriter(_ctrl, new UTF8Encoding(false), 1024);
            _writer.NewLine = "\r\n";
            _writer.AutoFlush = true;

            string r = ReadResponse();
            if (!Ok(r)) throw new FtpException("服务器未就绪", r);

            if (UseSsl && Port != 990)
            {
                r = Cmd("AUTH TLS", "AUTH TLS");
                if (!Ok(r)) throw new FtpException("AUTH TLS 失败", r);
                var ssl = new SslStream(_ctrl, false, new RemoteCertificateValidationCallback(delegate { return true; }));
                ssl.AuthenticateAsClient(Host);
                _ctrl = ssl;
                _reader = new StreamReader(_ctrl, TextEncoding, false, 1024);
                _writer = new StreamWriter(_ctrl, new UTF8Encoding(false), 1024);
                _writer.NewLine = "\r\n";
                _writer.AutoFlush = true;
            }

            r = Cmd("USER " + User, "USER " + User);
            if (Code(r) == 331)
                r = Cmd("PASS " + Password, "PASS ********");
            if (!Ok(r)) throw new FtpException("登录失败", r);

            try { Cmd("FEAT", "FEAT"); } catch { }
            _connected = true;
            Pwd();
            Log("SYS", "控制通道已建立 · " + (Passive ? "PASV" : "PORT") + " · " + TextEncoding.WebName);
        }

        /// <summary>发送一条控制命令并读取（多行）响应；showCmd 用于隐藏密码。</summary>
        public string Cmd(string cmd, string showCmd)
        {
            if (_writer == null) throw new FtpException("未连接 FTP 服务器", "");
            Log("TX", showCmd ?? cmd);
            _writer.Write(cmd + "\r\n");
            _writer.Flush();
            return ReadResponse();
        }

        public string SendRaw(string cmd)
        {
            cmd = (cmd ?? "").Trim();
            if (cmd.Length == 0) return "";
            string upper = cmd.ToUpperInvariant();
            if (upper == "QUIT") { Disconnect(); return ""; }
            return Cmd(cmd, cmd);
        }

        string ReadResponse()
        {
            var sb = new StringBuilder();
            while (true)
            {
                string line = _reader.ReadLine();
                if (line == null) throw new FtpException("控制连接已断开", sb.ToString());
                Log("RX", line);
                if (sb.Length > 0) sb.Append("\n");
                sb.Append(line);
                if (line.Length >= 4 && line[3] == ' ') break;
            }
            return sb.ToString();
        }

        static int Code(string reply)
        {
            int n;
            if (string.IsNullOrEmpty(reply) || !int.TryParse(reply.Substring(0, Math.Min(3, reply.Length)), out n)) return -1;
            return n;
        }
        static bool Ok(string reply) { int c = Code(reply); return c >= 200 && c < 400; }
        static void Check(string reply, string what)
        {
            if (!Ok(reply)) throw new FtpException(what + "失败：" + FirstLine(reply), reply);
        }
        static string FirstLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int i = s.IndexOf('\n');
            return i < 0 ? s : s.Substring(0, i);
        }

        public string Pwd()
        {
            string r = Cmd("PWD", "PWD");
            Check(r, "PWD");
            var m = Regex.Match(r, "\"([^\"]*)\"");
            if (m.Success) _pwd = m.Groups[1].Value;
            return _pwd;
        }

        public void Cd(string path)
        {
            string r = Cmd("CWD " + path, "CWD " + path);
            Check(r, "CWD");
            try { Pwd(); } catch { _pwd = path; }
        }

        public void Type(char mode)
        {
            string r = Cmd("TYPE " + mode, "TYPE " + mode);
            Check(r, "TYPE");
        }

        /// <summary>LIST 目录并解析 Unix / DOS 两种常见列表格式。</summary>
        public List<FtpItem> List(string path)
        {
            var items = new List<FtpItem>();
            using (var data = OpenData())
            {
                string r = Cmd("LIST " + (path ?? ""), "LIST " + (path ?? ""));
                if (Code(r) != 150 && Code(r) != 125 && Code(r) != 226)
                    throw new FtpException("LIST 失败：" + FirstLine(r), r);
                if (Code(r) != 226)
                {
                    using (var sr = new StreamReader(data.Stream, TextEncoding, false, 4096))
                    {
                        string line;
                        while ((line = sr.ReadLine()) != null) AddItem(items, line);
                    }
                }
                data.Close();
                if (Code(r) == 226) return items;
                string end = ReadResponse();
                if (Code(end) == 226 || Code(end) == 250) { }
                else if (Code(end) >= 400) throw new FtpException("LIST 传输失败：" + FirstLine(end), end);
            }
            return items;
        }

        static void AddItem(List<FtpItem> items, string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            var m = RxUnix.Match(line);
            if (m.Success)
            {
                string p = m.Groups["p"].Value;
                items.Add(new FtpItem
                {
                    IsDir = p.StartsWith("d"),
                    Perms = p,
                    Size = long.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture),
                    Modified = m.Groups["m1"].Value + " " + m.Groups["m2"].Value + " " + m.Groups["m3"].Value,
                    Name = m.Groups["n"].Value.Trim()
                });
                return;
            }
            m = RxDos.Match(line);
            if (m.Success)
            {
                string sz = m.Groups["s"].Value;
                items.Add(new FtpItem
                {
                    IsDir = sz.Equals("<DIR>", StringComparison.OrdinalIgnoreCase),
                    Size = sz.Equals("<DIR>", StringComparison.OrdinalIgnoreCase) ? 0 : long.Parse(sz, CultureInfo.InvariantCulture),
                    Modified = m.Groups["d"].Value + " " + m.Groups["t"].Value,
                    Perms = "",
                    Name = m.Groups["n"].Value.Trim()
                });
                return;
            }
            items.Add(new FtpItem { IsDir = false, Name = line.Trim(), Size = 0, Modified = "", Perms = "" });
        }

        public long Size(string name)
        {
            string r = Cmd("SIZE " + name, "SIZE " + name);
            long n;
            if (Code(r) == 213 && long.TryParse(FirstLine(r).Substring(4).Trim(), out n)) return n;
            return 0;
        }

        public void Download(string name, string localPath, Action<long, long> progress)
        {
            using (var data = OpenData())
            {
                string r = Cmd("RETR " + name, "RETR " + name);
                if (Code(r) != 150 && Code(r) != 125 && Code(r) != 226)
                    throw new FtpException("RETR 失败：" + FirstLine(r), r);
                if (Code(r) != 226)
                {
                    string dir = Path.GetDirectoryName(localPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    using (var fs = new FileStream(localPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    using (var s = data.Stream)
                    {
                        var buf = new byte[81920];
                        long done = 0;
                        int n;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            fs.Write(buf, 0, n);
                            done += n;
                            if (progress != null) progress(done, done);
                        }
                    }
                }
                data.Close();
                if (Code(r) == 226) return;
                string end = ReadResponse();
                if (Code(end) == 226 || Code(end) == 250) { }
                else if (Code(end) >= 400) throw new FtpException("RETR 传输失败：" + FirstLine(end), end);
            }
        }

        public void Upload(string localPath, string remoteName, Action<long, long> progress)
        {
            long total = new FileInfo(localPath).Length;
            using (var data = OpenData())
            {
                string r = Cmd("STOR " + remoteName, "STOR " + remoteName);
                if (Code(r) != 150 && Code(r) != 125 && Code(r) != 226)
                    throw new FtpException("STOR 失败：" + FirstLine(r), r);
                if (Code(r) != 226)
                {
                    using (var fs = new FileStream(localPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var s = data.Stream)
                    {
                        var buf = new byte[81920];
                        long done = 0;
                        int n;
                        while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                        {
                            s.Write(buf, 0, n);
                            done += n;
                            if (progress != null) progress(done, total);
                        }
                    }
                }
                data.Close();
                if (Code(r) == 226) return;
                string end = ReadResponse();
                if (Code(end) == 226 || Code(end) == 250) { }
                else if (Code(end) >= 400) throw new FtpException("STOR 传输失败：" + FirstLine(end), end);
            }
        }

        public void Delete(string name) { Check(Cmd("DELE " + name, "DELE " + name), "DELE"); }

        public void Rename(string from, string to)
        {
            Check(Cmd("RNFR " + from, "RNFR " + from), "RNFR");
            Check(Cmd("RNTO " + to, "RNTO " + to), "RNTO");
        }

        public void Mkdir(string name) { Check(Cmd("MKD " + name, "MKD " + name), "MKD"); }

        /// <summary>被动 / 主动数据通道；Dispose 负责把 socket 与监听口都收干净。</summary>
        class DataConn : IDisposable
        {
            public TcpClient Client;
            public TcpListener Listener;
            public Stream Stream;
            public bool Closed;

            public void Close()
            {
                if (Closed) return;
                Closed = true;
                try { if (Stream != null) Stream.Close(); } catch { }
                try { if (Client != null) Client.Close(); } catch { }
                try { if (Listener != null) Listener.Stop(); } catch { }
                Stream = null; Client = null; Listener = null;
            }
            public void Dispose() { Close(); }
        }

        DataConn OpenData()
        {
            var d = new DataConn();
            try
            {
                if (Passive)
                {
                    string r = Cmd("PASV", "PASV");
                    var m = RxPasv.Match(r);
                    if (!m.Success) throw new FtpException("PASV 响应无法解析：" + FirstLine(r), r);
                    string ip = string.Join(".", m.Groups[1].Value, m.Groups[2].Value, m.Groups[3].Value, m.Groups[4].Value);
                    int p = int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture) * 256
                          + int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture);
                    if (!string.IsNullOrWhiteSpace(PasvOverrideIp)) ip = PasvOverrideIp.Trim();
                    d.Client = new TcpClient();
                    d.Client.ReceiveTimeout = TimeoutSec * 1000;
                    d.Client.SendTimeout = TimeoutSec * 1000;
                    d.Client.Connect(ip, p);
                    bool overridden = !string.IsNullOrWhiteSpace(PasvOverrideIp) && PasvOverrideIp.Trim() != ip;
                    Log("SYS", "数据通道 PASV " + ip + ":" + p + (overridden ? "（已覆盖服务器返回的被动地址）" : ""));
                }
                else
                {
                    var ep = (IPEndPoint)_tcp.Client.LocalEndPoint;
                    string localIp = ep.Address.ToString();
                    if (ep.Address.AddressFamily == AddressFamily.InterNetworkV6) localIp = "127.0.0.1";
                    d.Listener = new TcpListener(IPAddress.Any, 0);
                    d.Listener.Start();
                    var lp = (IPEndPoint)d.Listener.LocalEndpoint;
                    string[] parts = localIp.Split('.');
                    string arg = string.Join(",", parts) + "," + (lp.Port / 256) + "," + (lp.Port % 256);
                    string r = Cmd("PORT " + arg, "PORT " + arg);
                    Check(r, "PORT");
                    d.Client = d.Listener.AcceptTcpClient();
                    d.Client.ReceiveTimeout = TimeoutSec * 1000;
                    d.Client.SendTimeout = TimeoutSec * 1000;
                    Log("SYS", "数据通道 PORT " + localIp + ":" + lp.Port);
                }
                d.Stream = d.Client.GetStream();
                if (UseSsl)
                {
                    var ssl = new SslStream(d.Stream, false, new RemoteCertificateValidationCallback(delegate { return true; }));
                    ssl.AuthenticateAsClient(Host);
                    d.Stream = ssl;
                }
                return d;
            }
            catch
            {
                d.Dispose();
                throw;
            }
        }

        /// <summary>主动断开；quiet 为 true 时不记 QUIT 日志（定时任务临时连接收尾）。</summary>
        public void Disconnect(bool quiet)
        {
            if (!quiet && _writer != null && _connected)
            {
                try { Log("TX", "QUIT"); _writer.Write("QUIT\r\n"); _writer.Flush(); } catch { }
                try { string r = ReadResponse(); Log("SYS", "已断开 · " + FirstLine(r)); } catch { }
            }
            try { if (_reader != null) _reader.Close(); } catch { }
            try { if (_writer != null) _writer.Close(); } catch { }
            try { if (_ctrl != null) _ctrl.Close(); } catch { }
            try { if (_tcp != null) _tcp.Close(); } catch { }
            _reader = null; _writer = null; _ctrl = null; _tcp = null;
            _connected = false;
        }
        public void Disconnect() { Disconnect(false); }

        public void Dispose() { Disconnect(true); }
    }
}
