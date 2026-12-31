using System;
using System.Collections.Generic;

namespace CommTool
{
    /// <summary>
    /// http.sys 反向查询：.NET HttpListener / IIS 都是把 URL 注册给内核驱动 http.sys，
    /// 套接字归 System(PID 4)，netstat 看不到真实宿主进程。这里跑
    /// `netsh http show servicestate` 把「端口 → 已注册的 URL 前缀」抠出来，
    /// 至少能让人看出这个端口是哪个应用注册的。
    /// </summary>
    static class HttpSys
    {
        static Dictionary<int, List<string>> _map;
        static DateTime _at = DateTime.MinValue;

        /// <summary>端口 → URL 前缀列表。整页只查一次，5 分钟内复用。</summary>
        public static Dictionary<int, List<string>> Map()
        {
            if (_map != null && (DateTime.UtcNow - _at).TotalMinutes < 5) return _map;

            var map = new Dictionary<int, List<string>>();
            try
            {
                NetProc.Stream("netsh.exe", "http show servicestate", 15000, null,
                    delegate(string line)
                    {
                        string s = line.Trim();
                        int i = s.IndexOf("HTTP://", StringComparison.OrdinalIgnoreCase);
                        if (i != 0) return;                       // 只要整行以 HTTP:// 开头的 URL 前缀

                        int port = PortFromUrl(s);
                        if (port <= 0) return;

                        List<string> list;
                        if (!map.TryGetValue(port, out list)) { list = new List<string>(); map[port] = list; }
                        string norm = Clean(s);
                        if (!list.Contains(norm)) list.Add(norm);
                    });
            }
            catch { }

            _map = map;
            _at = DateTime.UtcNow;
            return map;
        }

        /// <summary>
        /// 从 "HTTP://LOCALHOST:8091/" 取端口，没写端口按 80。
        /// 也要容得下 netsh 打出来的畸形串 "HTTP://127.0.0.1:8091:127.0.0.1/"。
        /// </summary>
        static int PortFromUrl(string url)
        {
            int i = url.IndexOf("://", StringComparison.Ordinal);
            if (i < 0) return 0;

            string rest = url.Substring(i + 3);
            int slash = rest.IndexOf('/');
            string host = slash >= 0 ? rest.Substring(0, slash) : rest;

            int colon = host.IndexOf(':');
            if (colon < 0) return 80;

            string p = host.Substring(colon + 1);
            int next = p.IndexOf(':');
            if (next >= 0) p = p.Substring(0, next);

            int port;
            return int.TryParse(p, out port) ? port : 0;
        }

        /// <summary>把这些 URL 前缀压成一句，太长只留前两条。</summary>
        public static string Join(List<string> urls)
        {
            if (urls == null || urls.Count == 0) return "";
            var a = new List<string>();
            foreach (string one in urls) a.Add(Short(one));
            if (a.Count <= 2) return string.Join("  ·  ", a.ToArray());
            return string.Join("  ·  ", new string[] { a[0], a[1] }) + "  等 " + a.Count + " 条";
        }

        /// <summary>去掉 http:// 前缀并把 "+" / "*" 统一写成 "*"，省出列宽。</summary>
        static string Short(string url)
        {
            string s = url;
            if (s.StartsWith("HTTP://", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7);
            if (s.StartsWith("+:") || s.StartsWith("*:")) s = "*" + s.Substring(1);
            return s;
        }

        /// <summary>
        /// netsh 在中文系统上会把 http://127.0.0.1:8091/ 打成
        /// http://127.0.0.1:8091:127.0.0.1/，多出来的一段要切掉。
        /// </summary>
        static string Clean(string url)
        {
            string s = url.TrimEnd('/');
            int i = s.IndexOf("://", StringComparison.Ordinal);
            if (i < 0) return s;

            string head = s.Substring(0, i + 3);
            string host = s.Substring(i + 3);
            if (host.StartsWith("[")) return s;                    // IPv6，别动

            string[] seg = host.Split(':');
            if (seg.Length <= 2) return s;
            return head + seg[0] + ":" + seg[1];
        }
    }
}
