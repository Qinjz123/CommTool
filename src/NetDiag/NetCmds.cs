using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;

namespace CommTool
{
    /// <summary>网络诊断的 8 条命令：定义 + 各自的执行 / 解析逻辑。</summary>
    static class NetCmds
    {
        public static readonly List<NetCmd> All = new List<NetCmd>
        {
            PingCmd(), PortsCmd(), NetStatCmd(), IpConfigCmd(), TraceCmd(), DnsCmd(), ArpCmd(), RouteCmd()
        };

        public static NetCmd Get(string id)
        {
            foreach (var c in All) if (c.Id == id) return c;
            return null;
        }

        // ==================== 1. Ping ====================
        static NetCmd PingCmd()
        {
            return new NetCmd
            {
                Id = "ping", Name = "Ping 连通性", Short = "ping",
                Desc = "测目标主机通不通、延迟、丢包",
                Fields = new NetField[]
                {
                    NetField.Text("host", "目标地址 / 域名", "127.0.0.1", 200),
                    NetField.Num("n", "次数", "4", 62),
                    NetField.Num("size", "包大小（字节）", "32", 82),
                    NetField.Chk("loop", "持续 ping", false)
                },
                Chips = new string[] { "127.0.0.1", "114.114.114.114", "223.5.5.5", "localhost" },
                ChipKey = "host",
                Required = "host",
                Cols = new NetCol[]
                {
                    new NetCol("序号", 48, true),
                    new NetCol("目标", 175, true),
                    new NetCol("字节", 56, true),
                    new NetCol("耗时", 110, true),
                    new NetCol("TTL", 60, true)
                },
                CmdLine = delegate(Dictionary<string, string> v)
                {
                    int n; if (!int.TryParse(Val(v, "n"), out n)) n = 4;
                    int size; if (!int.TryParse(Val(v, "size"), out size)) size = 32;
                    bool loop = Val(v, "loop") == "1";
                    return "ping -n " + (loop ? "∞" : n.ToString()) + " -l " + size + (loop ? " -t " : " ") + Val(v, "host");
                },
                Run = delegate(NetCtx c) { RunPing(c); }
            };
        }

        static readonly Regex RxPingReply = new Regex(
            @"(?:字节|bytes)\s*=\s*(\d+).*?(?:时间|time)\s*([<＜=])\s*(\d+)\s*ms.*?TTL\s*=\s*(\d+)",
            RegexOptions.IgnoreCase);
        static readonly Regex RxPingFrom = new Regex(
            @"(?:来自|Reply from)\s+\[?([0-9A-Fa-f\.\:]+)\]?", RegexOptions.IgnoreCase);

        static void RunPing(NetCtx c)
        {
            string host = c.G("host").Trim();
            int n = c.I("n", 4);
            if (n < 1) n = 4;
            if (n > 100) n = 100;
            int size = c.I("size", 32);
            if (size < 1 || size > 65000) size = 32;
            bool loop = c.B("loop");

            int sent = 0, recv = 0, min = int.MaxValue, max = 0, sum = 0, lastTtl = 0;
            string ip = "";

            string args = "-n " + (loop ? "900" : n.ToString()) + " -l " + size + " -w 3000 " + host;
            NetProc.Stream("ping.exe", args, loop ? 0 : n * 3500 + 6000, delegate { return c.Cancel; },
                delegate(string line)
                {
                    c.RawLine(line);

                    Match m = RxPingReply.Match(line);
                    if (m.Success)
                    {
                        int bytes = int.Parse(m.Groups[1].Value);
                        string cmp = m.Groups[2].Value;
                        int ms = int.Parse(m.Groups[3].Value);
                        int ttl = int.Parse(m.Groups[4].Value);

                        sent++; recv++;
                        sum += ms;
                        if (ms < min) min = ms;
                        if (ms > max) max = ms;
                        lastTtl = ttl;

                        Match fm = RxPingFrom.Match(line);
                        if (fm.Success) ip = fm.Groups[1].Value;

                        c.Add(new string[] { sent.ToString(), ip.Length > 0 ? ip : host, bytes.ToString(),
                                             (cmp == "<" || cmp == "＜" ? "<" : "") + ms + " ms", ttl.ToString() });
                        return;
                    }

                    if (line.IndexOf("请求超时") >= 0 || line.IndexOf("Request timed out") >= 0
                        || line.IndexOf("超时") >= 0)
                    {
                        sent++;
                        c.Add(new string[] { sent.ToString(), host, size.ToString(), "请求超时", "—" },
                              new string[] { "", "", "dim", "bad", "dim" });
                        return;
                    }

                    if (line.IndexOf("无法访问") >= 0 || line.IndexOf("unreachable") >= 0
                        || line.IndexOf("General failure") >= 0 || line.IndexOf("一般故障") >= 0)
                    {
                        sent++;
                        c.Add(new string[] { sent.ToString(), host, size.ToString(), "无法访问目标", "—" },
                              new string[] { "", "", "dim", "bad", "dim" });
                    }
                });

            if (sent == 0)
            {
                c.R.Badge = "无响应";
                c.R.BadgeKind = 2;
                c.R.SummaryOk = false;
                c.R.Summary = c.Cancel ? "已停止" : "没有收到任何回复";
                c.R.Detail = "目标地址或域名可能写错了，也可以看一眼「命令输出」";
                return;
            }

            string avg = recv > 0 ? (sum / recv).ToString() : "—";
            c.R.Badge = recv + " / " + sent + " 通";
            c.R.BadgeKind = recv == sent ? 1 : 2;
            c.R.Extra = "丢包 " + (100 * (sent - recv) / sent) + "%";
            c.R.Hint = sent + " 发 " + recv + " 收，平均 " + avg + " ms";

            if (c.Cancel)
            {
                c.R.SummaryOk = true;
                c.R.Summary = "已停止";
                c.R.Detail = "共发 " + sent + " 包，收到 " + recv + " 个";
                return;
            }

            if (recv == sent)
            {
                c.R.SummaryOk = true;
                c.R.Summary = "连通";
                c.R.Detail = sent + " 发 " + recv + " 收，最短 " + min + " ms / 最长 " + max
                             + " ms / 平均 " + avg + " ms，TTL " + lastTtl;
            }
            else if (recv == 0)
            {
                c.R.SummaryOk = false;
                c.R.Summary = "不通";
                c.R.Detail = sent + " 发 0 收，目标没回应（可能不在线、或防火墙拦了 ICMP）";
            }
            else
            {
                c.R.SummaryOk = false;
                c.R.Summary = "部分丢包";
                c.R.Detail = sent + " 发 " + recv + " 收，" + (100 * (sent - recv) / sent) + "% 丢失，网络不稳";
            }
        }

        // ==================== 2. 端口连通 ====================
        static NetCmd PortsCmd()
        {
            return new NetCmd
            {
                Id = "port", Name = "端口连通", Short = "tcp",
                Desc = "TCP 握手探测，等于 telnet ip port",
                Fields = new NetField[]
                {
                    NetField.Text("host", "目标地址", "127.0.0.1", 190),
                    NetField.Text("ports", "端口（逗号分隔）", "8090,8091,8088", 175),
                    NetField.Num("timeout", "超时（毫秒）", "2000", 92)
                },
                Chips = new string[] { "8090", "8091", "8088", "1433", "1521", "3306", "5432" },
                ChipKey = "ports", ChipAppend = true,
                Required = "host",
                Cols = new NetCol[]
                {
                    new NetCol("端口", 70, true),
                    new NetCol("状态", 120, false),
                    new NetCol("耗时", 80, true),
                    NetCol.Fill("说明", false)
                },
                CmdLine = delegate(Dictionary<string, string> v)
                {
                    string p = Val(v, "ports").Trim();
                    int i = p.IndexOfAny(new char[] { ',', '，', ' ' });
                    return "Test-NetConnection " + Val(v, "host") + " -Port " + (i > 0 ? p.Substring(0, i) : p);
                },
                Run = delegate(NetCtx c) { RunPorts(c); }
            };
        }

        static void RunPorts(NetCtx c)
        {
            string host = c.G("host").Trim();
            int timeout = c.I("timeout", 2000);
            if (timeout < 200) timeout = 200;
            if (timeout > 10000) timeout = 10000;
            List<int> ports = NetProc.Ports(c.G("ports"));

            if (ports.Count == 0)
            {
                c.R.Badge = "没有端口";
                c.R.BadgeKind = 2;
                c.R.SummaryOk = false;
                c.R.Summary = "先填要测的端口";
                c.R.Detail = "多个端口用逗号分隔，比如 8090,8091,8088";
                return;
            }

            // 先解析一次域名，写错了就不用挨个超时
            string ip = host;
            try
            {
                foreach (var a in Dns.GetHostAddresses(host))
                {
                    if (a.AddressFamily != AddressFamily.InterNetwork) continue;
                    ip = a.ToString();
                    break;
                }
            }
            catch (Exception ex)
            {
                c.R.Badge = "解析失败";
                c.R.BadgeKind = 2;
                c.R.SummaryOk = false;
                c.R.Summary = "主机名解析不了：" + host;
                c.R.Detail = ex.Message;
                return;
            }

            int open = 0, closed = 0;
            var openList = new List<string>();
            var badList = new List<string>();
            var swAll = Stopwatch.StartNew();

            foreach (int port in ports)
            {
                if (c.Cancel) break;

                string state, note;
                int ms;
                bool ok = TryConnect(ip, port, timeout, out state, out ms, out note);
                if (ok) { open++; openList.Add(port.ToString()); }
                else { closed++; badList.Add(port + " " + state); }

                c.Add(new string[] { port.ToString(), state, ms >= 0 ? ms + " ms" : "—", note },
                      new string[] { "", ok ? "ok" : "bad", "dim", "dim" });
            }

            c.R.Ms = swAll.ElapsedMilliseconds;
            c.R.Badge = open + " 通 / " + closed + " 不通";
            c.R.BadgeKind = closed == 0 ? 1 : 2;
            c.R.Extra = "共 " + ports.Count + " 个端口";
            c.R.Hint = closed == 0 ? "全部握手成功" : (open + " 个可连");

            if (c.Cancel)
            {
                c.R.Summary = "已停止";
                c.R.Detail = "测了 " + (open + closed) + " 个端口";
                return;
            }

            if (closed == 0)
            {
                c.R.SummaryOk = true;
                c.R.Summary = "全部连通";
                c.R.Detail = string.Join("、", openList.ToArray()) + " 握手成功（" + ip + "）";
            }
            else if (open == 0)
            {
                c.R.SummaryOk = false;
                c.R.Summary = "一个都连不上";
                c.R.Detail = string.Join("；", badList.ToArray()) + "。先确认目标机器通不通（Ping 一下）";
            }
            else
            {
                c.R.SummaryOk = false;
                c.R.Summary = "有端口不通";
                c.R.Detail = string.Join("、", openList.ToArray()) + " 可连；"
                             + string.Join("；", badList.ToArray());
            }
        }

        static bool TryConnect(string ip, int port, int timeoutMs, out string state, out int ms, out string note)
        {
            state = "未知";
            note = "";
            ms = -1;
            var sw = Stopwatch.StartNew();
            var tcp = new TcpClient();
            try
            {
                tcp.NoDelay = true;
                IAsyncResult ar = tcp.BeginConnect(ip, port, null, null);
                if (!ar.AsyncWaitHandle.WaitOne(timeoutMs))
                {
                    ms = timeoutMs;
                    state = "超时";
                    note = "握手没回应，可能被防火墙丢包";
                    return false;
                }
                try
                {
                    tcp.EndConnect(ar);
                }
                catch (SocketException se)
                {
                    ms = (int)sw.ElapsedMilliseconds;
                    switch (se.SocketErrorCode)
                    {
                        case SocketError.ConnectionRefused:
                            state = "连接被拒绝"; note = "端口没在监听 / 服务没起来"; break;
                        case SocketError.TimedOut:
                            state = "超时"; note = "握手超时"; break;
                        case SocketError.HostUnreachable:
                        case SocketError.NetworkUnreachable:
                            state = "网络不可达"; note = "路由不通，先查网关"; break;
                        case SocketError.HostNotFound:
                            state = "域名解析失败"; note = ""; break;
                        default:
                            state = "失败"; note = se.SocketErrorCode.ToString(); break;
                    }
                    return false;
                }

                ms = (int)sw.ElapsedMilliseconds;
                state = "握手成功";
                note = NetProc.PortHint(port);
                return true;
            }
            catch (Exception ex)
            {
                ms = (int)sw.ElapsedMilliseconds;
                state = "失败";
                note = ex.Message;
                return false;
            }
            finally
            {
                try { tcp.Close(); } catch { }
            }
        }

        // ==================== 3. 端口占用 ====================
        static NetCmd NetStatCmd()
        {
            return new NetCmd
            {
                Id = "netstat", Name = "端口占用", Short = "端口",
                Desc = "谁占着 8090 / 8091 / 8088",
                Fields = new NetField[]
                {
                    NetField.Text("filter", "只看这些端口（留空 = 全部）", "8090,8091,8088", 210),
                    NetField.Chk("listen", "只看监听中的", true)
                },
                Chips = new string[] { "8090", "8091", "8088", "1433", "1521", "全部" },
                ChipKey = "filter", ChipAppend = true,
                Cols = new NetCol[]
                {
                    new NetCol("协议", 56, true),
                    new NetCol("本地地址", 165, true),
                    new NetCol("状态", 100, false),
                    new NetCol("PID", 70, true),
                    new NetCol("进程", 150, false),
                    NetCol.Fill("路径 / 注册的 URL", true)
                },
                CmdLine = delegate(Dictionary<string, string> v)
                {
                    string f = Val(v, "filter").Trim();
                    return "netstat -ano" + (f.Length > 0 ? " | findstr \"" + f + "\"" : "");
                },
                Run = delegate(NetCtx c) { RunNetStat(c); }
            };
        }

        static void RunNetStat(NetCtx c)
        {
            List<int> filter = NetProc.Ports(c.G("filter"));
            bool listenOnly = c.B("listen");

            // proto / local / remote / state / pid
            var found = new List<string[]>();

            NetProc.Stream("netstat.exe", "-ano", 25000, delegate { return c.Cancel; },
                delegate(string line)
                {
                    c.RawLine(line);
                    string[] t = NetProc.Split(line);
                    if (t.Length < 4) return;

                    string proto = t[0].ToUpperInvariant();
                    if (proto != "TCP" && proto != "UDP") return;

                    string local = t[1], remote = t[2], state = "", pid = "";
                    if (t.Length >= 5) { state = t[3]; pid = t[4]; }
                    else { pid = t[3]; }

                    int port = NetProc.PortOf(local);
                    if (filter.Count > 0 && !filter.Contains(port)) return;
                    if (listenOnly && proto == "TCP")
                    {
                        string st = state.ToUpperInvariant();
                        if (st.IndexOf("LISTEN") < 0 && state.IndexOf("侦听") < 0) return;
                    }
                    found.Add(new string[] { proto, local, remote, state, pid });
                });

            if (found.Count == 0)
            {
                c.R.Badge = "0 条";
                c.R.BadgeKind = 0;
                c.R.SummaryOk = true;
                c.R.Summary = filter.Count > 0 ? "这些端口没有进程在监听" : "没有查到监听端口";
                c.R.Detail = filter.Count > 0 ? "说明端口空着，服务可能没起来" : "看「命令输出」里 netstat 的原始结果";
                return;
            }

            // 按端口排序
            found.Sort(delegate(string[] a, string[] b)
            {
                int pa = NetProc.PortOf(a[1]), pb = NetProc.PortOf(b[1]);
                if (pa != pb) return pa.CompareTo(pb);
                return string.Compare(a[4], b[4], StringComparison.Ordinal);
            });

            // PID 4 是 System：HttpListener / IIS 把 URL 注册给内核驱动 http.sys，
            // 套接字就挂在 System 名下，netstat 拿不到宿主。查一次 URL 注册表才有线索。
            Dictionary<int, List<string>> httpMap = null;
            foreach (string[] e in found)
                if (e[4] == "4") { httpMap = HttpSys.Map(); break; }

            var groups = new Dictionary<string, List<string>>();   // 进程名(PID) → 端口
            int listen = 0, httpPorts = 0;

            foreach (string[] e in found)
            {
                int pid;
                int.TryParse(e[4], out pid);
                string[] info = pid > 0 ? NetProc.ProcInfo(pid) : new string[] { "—", "—" };
                string name = info[0], path = info[1];
                bool listenThis = false;
                string state = e[3].Length > 0 ? e[3] : "—";
                if (state.IndexOf("LISTEN", StringComparison.OrdinalIgnoreCase) >= 0) { listen++; listenThis = true; }

                int port = NetProc.PortOf(e[1]);
                bool isHttp = false;

                if (pid == 4 && httpMap != null)
                {
                    List<string> urls;
                    if (httpMap.TryGetValue(port, out urls) && urls.Count > 0)
                    {
                        name = "http.sys";
                        path = HttpSys.Join(urls);
                        isHttp = true;
                        httpPorts++;
                    }
                    else
                    {
                        name = "System 内核";
                        path = "内核驱动占用（不是 http.sys，看不到宿主程序）";
                    }
                }

                var row = new NetRow(
                    new string[] { e[0], e[1], state, e[4], name, path },
                    new string[] { "dim", "", listenThis ? "ok" : "dim", "dim", isHttp ? "ok" : "", "dim" });

                row.Tip = isHttp
                    ? name + "（PID 4，内核态）\r\n注册的 URL：" + path
                      + "\r\n\r\nhttp.sys 由内核托管，由某个 .NET HttpListener / IIS 应用注册，"
                      + "Windows 不提供宿主进程号；按端口和 URL 前缀判断是哪套程序即可。"
                    : (pid == 4
                        ? name + "（PID 4）\r\n" + path
                        : info[0] + "（PID " + e[4] + "）\r\n" + info[1]);
                c.Add(row);

                string key = isHttp ? "http.sys" : info[0] + "(" + e[4] + ")";
                List<string> plist;
                if (!groups.TryGetValue(key, out plist)) { plist = new List<string>(); groups[key] = plist; }
                string ps = port.ToString();
                if (!plist.Contains(ps)) plist.Add(ps);
            }

            c.R.Badge = found.Count + " 条命中";
            c.R.BadgeKind = 1;
            c.R.Extra = "监听 " + listen + " 条";
            c.R.Hint = groups.Count + " 个进程" + (httpPorts > 0 ? " · " + httpPorts + " 条 http.sys" : "");

            var parts = new List<string>();
            foreach (var kv in groups)
            {
                if (kv.Key == "http.sys")
                    parts.Add(string.Join("、", kv.Value.ToArray()) + " 由 http.sys 托管（HttpListener / IIS）");
                else
                    parts.Add(string.Join("、", kv.Value.ToArray()) + " 被 " + kv.Key + " 占着");
                if (parts.Count >= 3) break;
            }
            c.R.SummaryOk = true;
            c.R.Summary = "查到占用";
            c.R.Detail = string.Join("；", parts.ToArray());
        }

        // ==================== 4. 本机网络 ====================
        static NetCmd IpConfigCmd()
        {
            return new NetCmd
            {
                Id = "ipconfig", Name = "本机网络", Short = "ip",
                Desc = "网卡地址、网关、DNS、MAC",
                Fields = new NetField[]
                {
                    NetField.Chk("all", "含未连接 / 全部虚拟网卡", false)
                },
                Cols = new NetCol[]
                {
                    new NetCol("适配器", 165, false),
                    new NetCol("IPv4", 175, true),
                    new NetCol("子网掩码", 135, true),
                    new NetCol("默认网关", 135, true),
                    new NetCol("MAC", 140, true),
                    new NetCol("DHCP", 56, false),
                    NetCol.Fill("状态", false)
                },
                CmdLine = delegate { return "ipconfig /all"; },
                Run = delegate(NetCtx c) { RunIpConfig(c); }
            };
        }

        static void RunIpConfig(NetCtx c)
        {
            bool all = c.B("all");

            // 原始输出照原样抓一份（命令输出页看的就是这个）
            NetProc.Stream("ipconfig.exe", "/all", 15000, delegate { return c.Cancel; },
                delegate(string line) { c.RawLine(line); });

            List<NicInfo> nics = NetInfo.Adapters(all);
            if (nics.Count == 0)
            {
                c.R.Badge = "0 块";
                c.R.SummaryOk = false;
                c.R.Summary = "没有可用的网卡";
                c.R.Detail = "网线 / 无线都没连上？";
                return;
            }

            string firstDns = "";
            foreach (var nic in nics)
            {
                if (firstDns.Length == 0 && nic.Dns.Count > 0) firstDns = nic.Dns[0];

                bool on = nic.HasGateway && nic.Ips.Count > 0;
                string[] cells = new string[]
                {
                    nic.Name,
                    nic.Ips.Count > 0 ? string.Join("、", nic.Ips.ToArray()) : "—",
                    nic.Masks.Count > 0 ? string.Join("、", nic.Masks.ToArray()) : "—",
                    nic.Gateways.Count > 0 ? string.Join("、", nic.Gateways.ToArray()) : "—",
                    nic.Mac,
                    nic.Dhcp,
                    nic.Status
                };
                string[] styles = new string[]
                {
                    on ? "ok" : "",
                    nic.Ips.Count > 0 ? (on ? "ok" : "") : "dim",
                    "dim", nic.Gateways.Count > 0 ? "" : "dim", "dim", "dim", "dim"
                };
                var row = new NetRow(cells, styles);
                row.Tip = nic.Desc + (nic.Dns.Count > 0 ? "\r\nDNS：" + string.Join("、", nic.Dns.ToArray()) : "");
                c.Add(row);
            }

            NicInfo main = nics[0];
            c.R.Badge = nics.Count + " 块网卡";
            c.R.BadgeKind = 1;
            c.R.Extra = firstDns.Length > 0 ? "DNS " + firstDns : "没拿到 DNS";
            c.R.Hint = "在用网卡排最前";
            c.R.SummaryOk = true;
            c.R.Summary = main.Ips.Count > 0 ? "在用 " + main.Name + "  " + main.Ips[0] : "只有未连接的网卡";
            c.R.Detail = (main.Gateways.Count > 0 ? "网关 " + main.Gateways[0] : "没有默认网关")
                         + (nics.Count > 1 ? "；另有 " + (nics.Count - 1) + " 块网卡" : "");
        }

        // ==================== 5. 路由追踪 ====================
        static NetCmd TraceCmd()
        {
            return new NetCmd
            {
                Id = "tracert", Name = "路由追踪", Short = "tracert",
                Desc = "逐跳看数据包走到哪断了",
                Fields = new NetField[]
                {
                    NetField.Text("host", "目标地址", "127.0.0.1", 200),
                    NetField.Num("h", "最大跳数", "30", 78),
                    NetField.Chk("d", "不解析主机名（快）", true)
                },
                Chips = new string[] { "127.0.0.1", "114.114.114.114", "223.5.5.5" },
                ChipKey = "host",
                Required = "host",
                Cols = new NetCol[]
                {
                    new NetCol("跳", 48, true),
                    new NetCol("第 1 次", 85, true),
                    new NetCol("第 2 次", 85, true),
                    new NetCol("第 3 次", 85, true),
                    NetCol.Fill("地址", true)
                },
                CmdLine = delegate(Dictionary<string, string> v)
                {
                    int h; if (!int.TryParse(Val(v, "h"), out h)) h = 30;
                    return "tracert -h " + h + (Val(v, "d") == "1" ? " -d " : " ") + Val(v, "host");
                },
                Run = delegate(NetCtx c) { RunTrace(c); }
            };
        }

        static readonly Regex RxTimeTok = new Regex(@"\*|<?\d+\s*(?:ms|毫秒)");

        static void RunTrace(NetCtx c)
        {
            string host = c.G("host").Trim();
            int hops = c.I("h", 30);
            if (hops < 1) hops = 30;
            if (hops > 64) hops = 64;
            bool noDns = c.B("d");

            string args = "-h " + hops + (noDns ? " -d " : " ") + "-w 1500 " + host;
            int rows = 0, bad = 0;
            string lastAddr = "";

            NetProc.Stream("tracert.exe", args, 240000, delegate { return c.Cancel; },
                delegate(string line)
                {
                    c.RawLine(line);

                    Match m = Regex.Match(line, @"^\s*(\d+)\s+(\S.*)$");
                    if (!m.Success) return;

                    string hop = m.Groups[1].Value;
                    string rest = m.Groups[2].Value.Trim();

                    var times = new List<string>();
                    int lastEnd = 0;
                    foreach (Match tm in RxTimeTok.Matches(rest))
                    {
                        if (times.Count >= 3) break;
                        times.Add(tm.Value.Replace(" ", "").Replace("毫秒", "ms"));
                        lastEnd = tm.Index + tm.Length;
                    }
                    if (times.Count == 0) return;
                    while (times.Count < 3) times.Add("*");

                    string addr = lastEnd < rest.Length ? rest.Substring(lastEnd).Trim() : "";
                    addr = addr.TrimEnd('。', '.');
                    bool dead = times[0] == "*" && times[1] == "*" && times[2] == "*";
                    if (addr.Length == 0) addr = dead ? "请求超时" : "—";
                    if (dead) bad++;
                    if (!dead) lastAddr = addr;

                    string st = dead ? "bad" : "";
                    c.Add(new string[] { hop, times[0], times[1], times[2], addr },
                          new string[] { "dim", st, st, st, st });
                    rows++;
                });

            c.R.Badge = rows + " 跳";
            c.R.BadgeKind = 1;
            c.R.Extra = bad > 0 ? "超时 " + bad + " 跳" : "无超时跳";
            c.R.Hint = "第 1 列是跳数，后面三次探测";

            if (rows == 0)
            {
                c.R.Badge = "无结果";
                c.R.BadgeKind = 2;
                c.R.SummaryOk = false;
                c.R.Summary = c.Cancel ? "已停止" : "没有拿到任何一跳";
                c.R.Detail = "域名解析不了或者 tracert 不可用，看「命令输出」";
                return;
            }

            c.R.SummaryOk = lastAddr.Length > 0;
            c.R.Summary = c.R.SummaryOk ? "追踪完成" : "没到目标";
            c.R.Detail = "共 " + rows + " 跳" + (lastAddr.Length > 0 ? "，最后到达 " + lastAddr : "")
                         + (bad > 0 ? "；有 " + bad + " 跳不回 ICMP（不一定影响连通）" : "");
        }

        // ==================== 6. DNS ====================
        static NetCmd DnsCmd()
        {
            return new NetCmd
            {
                Id = "dns", Name = "DNS 解析", Short = "nslookup",
                Desc = "域名解析到哪个 IP / 反查",
                Fields = new NetField[]
                {
                    NetField.Text("name", "名称 / IP", "", 200),
                    NetField.Sel("type", "类型", new string[] { "A", "AAAA", "CNAME", "MX" }, "A", 90),
                    NetField.Text("server", "DNS 服务器（留空 = 本机）", "", 165)
                },
                Chips = new string[] { "localhost", "www.baidu.com" },
                ChipKey = "name",
                Required = "name",
                Cols = new NetCol[]
                {
                    new NetCol("名称", 210, true),
                    new NetCol("类型", 70, false),
                    NetCol.Fill("记录", true)
                },
                CmdLine = delegate(Dictionary<string, string> v)
                {
                    string srv = Val(v, "server").Trim();
                    return "nslookup -type=" + Val(v, "type") + " " + Val(v, "name")
                           + (srv.Length > 0 ? " " + srv : "");
                },
                Run = delegate(NetCtx c) { RunDns(c); }
            };
        }

        static readonly Regex RxIpOnly = new Regex(@"^\d{1,3}(\.\d{1,3}){3}$");

        static void RunDns(NetCtx c)
        {
            string name = c.G("name").Trim();
            string type = c.G("type").Trim();
            if (type.Length == 0) type = "A";
            string server = c.G("server").Trim();

            // 输入是 IP 就直接反查
            IPAddress ipAddr;
            if (IPAddress.TryParse(name, out ipAddr))
            {
                NetProc.Stream("nslookup.exe", name + (server.Length > 0 ? " " + server : ""), 15000,
                    delegate { return c.Cancel; }, delegate(string line) { c.RawLine(line); });

                var names = new List<string>();
                try
                {
                    IPHostEntry he = Dns.GetHostEntry(ipAddr);
                    if (!string.IsNullOrEmpty(he.HostName)) names.Add(he.HostName);
                    foreach (string a in he.Aliases) if (!names.Contains(a)) names.Add(a);
                }
                catch (Exception ex)
                {
                    c.R.Badge = "反查失败";
                    c.R.BadgeKind = 2;
                    c.R.SummaryOk = false;
                    c.R.Summary = "反查不到主机名";
                    c.R.Detail = ex.Message;
                    return;
                }

                foreach (string n in names) c.Add(new string[] { name, "PTR", n }, new string[] { "dim", "", "" });
                c.R.Badge = names.Count + " 条";
                c.R.BadgeKind = 1;
                c.R.SummaryOk = true;
                c.R.Summary = "反查成功";
                c.R.Detail = name + " → " + names[0];
                return;
            }

            bool inAnswer = false, listMode = false;
            string curName = name, err = "";
            int count = 0;

            NetProc.Stream("nslookup.exe",
                "-type=" + type + " " + name + (server.Length > 0 ? " " + server : ""),
                15000, delegate { return c.Cancel; },
                delegate(string line)
                {
                    c.RawLine(line);
                    string s = line.Trim();
                    if (s.Length == 0) { listMode = false; return; }

                    if (s.StartsWith("***"))
                    {
                        err = s.TrimStart('*').Trim();
                        return;
                    }

                    if (s.StartsWith("名称:") || s.StartsWith("名称：") || s.StartsWith("Name:"))
                    {
                        inAnswer = true;
                        curName = AfterColon(s);
                        listMode = false;
                        return;
                    }

                    if (s.StartsWith("Address:") || s.StartsWith("Addresses:") || s.StartsWith("地址:"))
                    {
                        if (!inAnswer) return;        // 这是 DNS 服务器自己的地址
                        string v = AfterColon(s);
                        string[] parts = v.Split(new char[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        foreach (string one in parts)
                        {
                            if (!RxIpOnly.IsMatch(one) && one.IndexOf(':') < 0) continue;
                            c.Add(new string[] { curName, one.IndexOf(':') >= 0 ? "AAAA" : type, one });
                            count++;
                        }
                        listMode = v.EndsWith(":") || v.Length == 0;
                        return;
                    }

                    if (inAnswer && listMode && (RxIpOnly.IsMatch(s) || s.IndexOf(':') > 0))
                    {
                        c.Add(new string[] { curName, RxIpOnly.IsMatch(s) ? type : "AAAA", s });
                        count++;
                        return;
                    }

                    Match mc = Regex.Match(s, @"canonical name\s*=\s*(\S+)", RegexOptions.IgnoreCase);
                    if (inAnswer && mc.Success)
                    {
                        c.Add(new string[] { curName, "CNAME", mc.Groups[1].Value });
                        count++;
                        return;
                    }

                    Match mm = Regex.Match(s, @"MX preference\s*=\s*(\d+),\s*mail exchanger\s*=\s*(\S+)",
                        RegexOptions.IgnoreCase);
                    if (inAnswer && mm.Success)
                    {
                        c.Add(new string[] { curName, "MX", mm.Groups[2].Value + "（优先级 " + mm.Groups[1].Value + "）" });
                        count++;
                    }
                });

            if (count == 0)
            {
                c.R.Badge = err.Length > 0 ? "解析失败" : "无记录";
                c.R.BadgeKind = 2;
                c.R.SummaryOk = false;
                c.R.Summary = err.Length > 0 ? "解析失败" : "没有解析到记录";
                c.R.Detail = err.Length > 0 ? err : "换一个类型试试，或者看「命令输出」里的原始应答";
                return;
            }

            c.R.Badge = "解析成功";
            c.R.BadgeKind = 1;
            c.R.Extra = "应答 " + count + " 条";
            c.R.Hint = name;
            c.R.SummaryOk = true;
            c.R.Summary = "解析成功";
            c.R.Detail = name + " → " + c.R.Rows[0].Cells[2];
        }

        static string AfterColon(string s)
        {
            int i = s.IndexOf(':');
            if (i < 0) i = s.IndexOf('：');
            return i < 0 ? s : s.Substring(i + 1).Trim();
        }

        // ==================== 7. ARP ====================
        static NetCmd ArpCmd()
        {
            return new NetCmd
            {
                Id = "arp", Name = "ARP 邻居表", Short = "arp",
                Desc = "同网段 IP 与 MAC 对应关系",
                Fields = new NetField[]
                {
                    NetField.Text("filter", "过滤 IP（留空 = 全部）", "", 200)
                },
                Cols = new NetCol[]
                {
                    new NetCol("IP 地址", 165, true),
                    new NetCol("MAC 地址", 175, true),
                    new NetCol("类型", 80, false),
                    NetCol.Fill("所属接口", true)
                },
                CmdLine = delegate(Dictionary<string, string> v)
                {
                    string f = Val(v, "filter").Trim();
                    return "arp -a" + (f.Length > 0 ? " " + f : "");
                },
                Run = delegate(NetCtx c) { RunArp(c); }
            };
        }

        static void RunArp(NetCtx c)
        {
            string filter = c.G("filter").Trim();
            string iface = "";
            int count = 0;

            NetProc.Stream("arp.exe", "-a" + (filter.Length > 0 ? " " + filter : ""), 15000,
                delegate { return c.Cancel; },
                delegate(string line)
                {
                    c.RawLine(line);
                    string s = line.Trim();

                    Match im = Regex.Match(s, @"^(?:接口|Interface):\s*(\S+)", RegexOptions.IgnoreCase);
                    if (im.Success) { iface = im.Groups[1].Value; return; }

                    string[] t = NetProc.Split(s);
                    if (t.Length < 3) return;
                    if (!RxIpOnly.IsMatch(t[0])) return;
                    if (filter.Length > 0 && t[0].IndexOf(filter, StringComparison.Ordinal) < 0) return;

                    c.Add(new string[] { t[0], t[1].ToUpperInvariant(), t[2], iface },
                          new string[] { "", "dim", "dim", "dim" });
                    count++;
                });

            c.R.Badge = count + " 条";
            c.R.BadgeKind = count > 0 ? 1 : 0;
            c.R.Extra = iface.Length > 0 ? "接口 " + iface : "";
            c.R.SummaryOk = true;
            c.R.Summary = count > 0 ? "已读取" : "没有 ARP 记录";
            c.R.Detail = count > 0
                ? count + " 条同网段记录（IP ↔ MAC）；换了设备没更新可以 arp -d 清一下"
                : "本机没跟同网段设备通信过，或者过滤条件太窄";
        }

        // ==================== 8. 路由表 ====================
        static NetCmd RouteCmd()
        {
            return new NetCmd
            {
                Id = "route", Name = "路由表", Short = "route",
                Desc = "看默认网关和专线路由",
                Fields = new NetField[]
                {
                    NetField.Chk("def", "只看默认路由", false)
                },
                Cols = new NetCol[]
                {
                    new NetCol("目的网络", 165, true),
                    new NetCol("掩码", 155, true),
                    new NetCol("网关", 150, true),
                    new NetCol("接口", 150, true),
                    NetCol.Fill("跃点", false)
                },
                CmdLine = delegate { return "route print -4"; },
                Run = delegate(NetCtx c) { RunRoute(c); }
            };
        }

        static void RunRoute(NetCtx c)
        {
            bool onlyDef = c.B("def");
            var lines = new List<string>();

            NetProc.Stream("route.exe", "print -4", 15000, delegate { return c.Cancel; },
                delegate(string line)
                {
                    c.RawLine(line);
                    lock (lines) lines.Add(line);
                });

            bool inActive = false;
            int count = 0;
            string defGw = "";

            foreach (string raw in lines)
            {
                string s = raw.Trim();
                if (s.Length == 0) continue;

                if (s.IndexOf("活动路由", StringComparison.Ordinal) >= 0
                    || s.IndexOf("Active Routes", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    inActive = true;
                    continue;
                }
                if (!inActive) continue;
                if (s.StartsWith("====")) { if (count > 0) break; else continue; }

                string[] t = NetProc.Split(s);
                if (t.Length < 5) continue;
                if (!RxIpOnly.IsMatch(t[0])) continue;

                string gw = t[2] == "On-link" ? "在链路上" : t[2];
                if (t[0] == "0.0.0.0" && t[1] == "0.0.0.0" && RxIpOnly.IsMatch(gw)) defGw = gw;

                if (onlyDef && !(t[0] == "0.0.0.0" && t[1] == "0.0.0.0")) continue;

                bool isDef = t[0] == "0.0.0.0" && t[1] == "0.0.0.0";
                c.Add(new string[] { t[0], t[1], gw, t[3], t[4] },
                      new string[] { isDef ? "ok" : "", "dim", gw == "在链路上" ? "dim" : "", "dim", "dim" });
                count++;
            }

            if (count == 0)
            {
                c.R.Badge = "0 条";
                c.R.BadgeKind = 2;
                c.R.SummaryOk = false;
                c.R.Summary = "没读到路由";
                c.R.Detail = "看「命令输出」里的 route print 原始结果";
                return;
            }

            c.R.Badge = count + " 条";
            c.R.BadgeKind = 1;
            c.R.Extra = defGw.Length > 0 ? "默认网关 " + defGw : "没有默认网关";
            c.R.SummaryOk = true;
            c.R.Summary = "已读取";
            c.R.Detail = defGw.Length > 0
                ? "默认路由指向 " + defGw + "；共 " + count + " 条 IPv4 路由"
                : "没有默认路由，外网访问会不通";
        }

        // ==================== 工具 ====================
        static string Val(Dictionary<string, string> v, string k)
        {
            string s;
            return v.TryGetValue(k, out s) && s != null ? s : "";
        }
    }
}
