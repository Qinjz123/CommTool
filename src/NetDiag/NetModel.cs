using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace CommTool
{
    /// <summary>参数区的一个输入项：文本框 / 数字 / 勾选 / 下拉。</summary>
    public class NetField
    {
        public string Key, Label, Kind, Default, ChkText;
        public double Width;
        public string[] Opts;

        public static NetField Text(string key, string label, string def, double w)
        {
            return new NetField { Key = key, Label = label, Kind = "text", Default = def, Width = w };
        }
        public static NetField Num(string key, string label, string def, double w)
        {
            return new NetField { Key = key, Label = label, Kind = "num", Default = def, Width = w };
        }
        public static NetField Chk(string key, string text, bool on)
        {
            return new NetField { Key = key, Label = "", Kind = "chk", ChkText = text, Default = on ? "1" : "0" };
        }
        public static NetField Sel(string key, string label, string[] opts, string def, double w)
        {
            return new NetField { Key = key, Label = label, Kind = "sel", Opts = opts, Default = def, Width = w };
        }
    }

    /// <summary>结果表的一列。Star=true 时占满剩余宽度。</summary>
    public class NetCol
    {
        public string Header;
        public double Width;
        public bool Mono;
        public bool Star;

        public NetCol(string header, double width, bool mono)
        {
            Header = header; Width = width; Mono = mono;
        }
        public static NetCol Fill(string header, bool mono)
        {
            return new NetCol(header, 0, mono) { Star = true };
        }
    }

    /// <summary>结果表一行：Cells 是每格文字，Styles 是每格样式（空 / ok / bad / dim）。</summary>
    public class NetRow
    {
        // 必须是属性：表格单元格用 Binding("Cells[0]") 取值，字段绑不上
        public string[] Cells { get; set; }
        public string[] Styles { get; set; }
        public string Tip { get; set; }

        public NetRow(string[] cells)
        {
            Cells = cells; Styles = new string[0];
        }
        public NetRow(string[] cells, string[] styles)
        {
            Cells = cells; Styles = styles == null ? new string[0] : styles;
        }
    }

    /// <summary>一次执行的结果：徽标 / 额外指标 / 表行 / 状态栏结论。</summary>
    public class NetResult
    {
        public string Badge = "";
        public int BadgeKind;            // 0 中性 1 成功 2 警示
        public long Ms;
        public string Extra = "";
        public string Hint = "";
        public string Summary = "";
        public string Detail = "";
        public bool SummaryOk = true;
        public List<NetRow> Rows = new List<NetRow>();
    }

    /// <summary>执行上下文：参数取值、取消标记、边跑边吐行 / 吐原始输出。</summary>
    public class NetCtx
    {
        public Dictionary<string, string> V = new Dictionary<string, string>();
        public NetResult R = new NetResult();
        public volatile bool Cancel;

        /// <summary>加一行到结果表（后台线程调用，页面负责切回 UI 线程）。</summary>
        public Action<NetRow> Row;
        /// <summary>追加一行原始输出（命令输出页）。</summary>
        public Action<string> Raw;

        public string G(string k)
        {
            string v;
            return V.TryGetValue(k, out v) && v != null ? v : "";
        }
        public int I(string k, int def)
        {
            int n;
            return int.TryParse(G(k), out n) ? n : def;
        }
        public bool B(string k)
        {
            string v = G(k);
            return v == "1" || v == "true";
        }

        public void Add(NetRow r)
        {
            R.Rows.Add(r);
            if (Row != null) Row(r);
        }
        public void Add(string[] cells) { Add(new NetRow(cells, null)); }
        public void Add(string[] cells, string[] styles) { Add(new NetRow(cells, styles)); }
        public void RawLine(string s) { if (Raw != null) Raw(s); }
    }

    /// <summary>一条网络诊断命令。</summary>
    public class NetCmd
    {
        public string Id = "", Name = "", Short = "", Desc = "";
        public NetField[] Fields = new NetField[0];
        public string[] Chips = new string[0];
        public NetCol[] Cols = new NetCol[0];
        /// <summary>点常用 chip 时填到哪个参数</summary>
        public string ChipKey;
        /// <summary>chip 是追加 / 取消（端口列表用）还是直接替换</summary>
        public bool ChipAppend;
        /// <summary>必填参数（空表示不用填也能跑）</summary>
        public string Required;
        public Func<Dictionary<string, string>, string> CmdLine;
        public Action<NetCtx> Run;
    }

    /// <summary>跑控制台程序并逐行回调输出；取消 / 超时就杀进程。</summary>
    static class NetProc
    {
        static Encoding _enc;

        /// <summary>中文系统控制台是 GBK(936)，不指定的话中文输出会变乱码。</summary>
        public static Encoding Enc()
        {
            if (_enc == null)
            {
                try { _enc = Encoding.GetEncoding(936); }
                catch { _enc = Encoding.Default; }
            }
            return _enc;
        }

        /// <summary>返回退出码；output 逐行回调（在读取线程上）。超时 &lt;=0 表示不限时。</summary>
        public static int Stream(string exe, string args, int timeoutMs, Func<bool> cancel, Action<string> onLine)
        {
            var psi = new ProcessStartInfo(exe, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Enc();
            psi.StandardErrorEncoding = Enc();
            psi.WindowStyle = ProcessWindowStyle.Hidden;

            int exit = -1;
            try
            {
                using (var p = new Process())
                {
                    p.StartInfo = psi;
                    p.OutputDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null && onLine != null) onLine(e.Data);
                    };
                    p.ErrorDataReceived += delegate(object s, DataReceivedEventArgs e)
                    {
                        if (e.Data != null && onLine != null) onLine(e.Data);
                    };
                    p.Start();
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();

                    int waited = 0;
                    while (!p.HasExited)
                    {
                        if (cancel != null && cancel())
                        {
                            try { p.Kill(); } catch { }
                            break;
                        }
                        if (timeoutMs > 0 && waited >= timeoutMs)
                        {
                            try { p.Kill(); } catch { }
                            break;
                        }
                        Thread.Sleep(40);
                        waited += 40;
                    }
                    // 无参 WaitForExit 会等异步输出读完，不然 kill 之后还可能漏最后几行
                    try { p.WaitForExit(); } catch { }
                    try { exit = p.ExitCode; } catch { }
                }
            }
            catch (Exception ex)
            {
                if (onLine != null) onLine("[启动失败] " + ex.Message);
            }
            return exit;
        }

        /// <summary>按空白切分一行（netstat / arp / route 都是列对齐的空格表）。</summary>
        public static string[] Split(string s)
        {
            return s.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>把 "8090,8091 8088" 拆成端口号列表。</summary>
        public static List<int> Ports(string s)
        {
            var list = new List<int>();
            if (string.IsNullOrEmpty(s)) return list;
            string[] parts = s.Split(new char[] { ',', '，', ';', '；', ' ', '\t', '、' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string one in parts)
            {
                int p;
                if (!int.TryParse(one, out p)) continue;
                if (p < 1 || p > 65535) continue;
                if (!list.Contains(p)) list.Add(p);
            }
            return list;
        }

        /// <summary>从 "0.0.0.0:8090" 里取端口。</summary>
        public static int PortOf(string addr)
        {
            if (string.IsNullOrEmpty(addr)) return 0;
            int i = addr.LastIndexOf(':');
            if (i < 0) return 0;
            int p;
            return int.TryParse(addr.Substring(i + 1), out p) ? p : 0;
        }

        static readonly Dictionary<int, string[]> ProcCache = new Dictionary<int, string[]>();

        /// <summary>PID → [进程名, 完整路径]；受保护的进程拿不到路径，给「—」。</summary>
        public static string[] ProcInfo(int pid)
        {
            string[] info;
            if (ProcCache.TryGetValue(pid, out info)) return info;

            string name = "—", path = "—";
            try
            {
                using (var p = Process.GetProcessById(pid))
                {
                    string n = p.ProcessName;
                    // System / Idle 这类系统进程本来就没有 .exe
                    bool sys = n == "System" || n == "Idle" || n == "Registry" || n == "Memory Compression";
                    name = sys ? n : n + ".exe";
                    if (sys) path = "系统进程（内核 / http.sys 等）";
                    else
                    {
                        try { path = p.MainModule.FileName; } catch { path = "—（权限不足）"; }
                    }
                }
            }
            catch { name = "—"; path = "—"; }

            info = new string[] { name, path };
            ProcCache[pid] = info;
            return info;
        }

        /// <summary>常见端口的用途，写在「说明」列里。</summary>
        public static string PortHint(int port)
        {
            switch (port)
            {
                case 1433: return "SQL Server";
                case 1521: return "Oracle";
                case 3306: return "MySQL";
                case 5432: return "PostgreSQL";
                case 6379: return "Redis";
                case 8088: return "Labcom Java 后台";
                case 8090: return "实施工具（DLL 同步）";
                case 8091: return "LabFlow";
                case 80: return "HTTP";
                case 443: return "HTTPS";
                case 21: return "FTP";
                case 22: return "SSH";
                case 445: return "共享 / SMB";
                case 3389: return "远程桌面";
                case 5678: return "LIS 接口（常见）";
                default: return "";
            }
        }
    }
}
