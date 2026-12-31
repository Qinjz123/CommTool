using System;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace CommTool
{
    /// <summary>一块网卡的完整信息（本机网络表用）。</summary>
    public class NicInfo
    {
        public string Name = "";          // Windows「连接」名：以太网 / WLAN
        public string Desc = "";
        public string Mac = "—";
        public string Dhcp = "—";
        public string Status = "";
        public bool Up, HasGateway;
        public int Rank;
        public List<string> Ips = new List<string>();
        public List<string> Masks = new List<string>();
        public List<string> Gateways = new List<string>();
        public List<string> Dns = new List<string>();
    }

    /// <summary>
    /// 本机网络信息：取网卡的地址、掩码、网关、MAC、DNS，
    /// 网卡名用 Windows 的「连接」名（以太网 / WLAN），有默认网关的排最前。
    /// </summary>
    static class NetInfo
    {
        /// <summary>all=false 时只留已连上、且有 IPv4 的网卡。</summary>
        public static List<NicInfo> Adapters(bool all)
        {
            var list = new List<NicInfo>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;

                    bool up = ni.OperationalStatus == OperationalStatus.Up;

                    IPInterfaceProperties props = null;
                    try { props = ni.GetIPProperties(); } catch { }
                    if (props == null) continue;

                    var nic = new NicInfo
                    {
                        Name = FriendlyName(ni),
                        Desc = ni.Description,
                        Up = up,
                        Status = StatusText(ni.OperationalStatus)
                    };

                    try
                    {
                        foreach (var ua in props.UnicastAddresses)
                        {
                            if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                            string s = ua.Address.ToString();
                            if (!all && s.StartsWith("169.254.")) continue;   // 没拿到 DHCP 时的自动地址
                            if (!nic.Ips.Contains(s)) nic.Ips.Add(s);
                            try
                            {
                                string mask = ua.IPv4Mask != null ? ua.IPv4Mask.ToString() : "";
                                nic.Masks.Add(mask);
                            }
                            catch { nic.Masks.Add(""); }
                        }
                    }
                    catch { }

                    if (!all && (!up || nic.Ips.Count == 0)) continue;

                    try
                    {
                        foreach (var g in props.GatewayAddresses)
                        {
                            if (g.Address == null) continue;
                            string s = g.Address.ToString();
                            if (s == "0.0.0.0" || s == "::") continue;
                            if (!nic.Gateways.Contains(s)) nic.Gateways.Add(s);
                        }
                    }
                    catch { }

                    try
                    {
                        foreach (var d in props.DnsAddresses)
                        {
                            if (d.AddressFamily != AddressFamily.InterNetwork) continue;
                            string s = d.ToString();
                            if (!nic.Dns.Contains(s)) nic.Dns.Add(s);
                        }
                    }
                    catch { }

                    try
                    {
                        byte[] mac = ni.GetPhysicalAddress().GetAddressBytes();
                        if (mac != null && mac.Length > 0)
                        {
                            var sb = new StringBuilder();
                            for (int i = 0; i < mac.Length; i++)
                            {
                                if (i > 0) sb.Append('-');
                                sb.Append(mac[i].ToString("X2"));
                            }
                            nic.Mac = sb.ToString();
                        }
                    }
                    catch { }

                    try { nic.Dhcp = props.DhcpServerAddresses.Count > 0 ? "是" : "否"; }
                    catch { nic.Dhcp = "—"; }

                    nic.HasGateway = nic.Gateways.Count > 0;
                    nic.Rank = nic.HasGateway ? -1 : RankOf(nic.Ips.Count > 0 ? nic.Ips[0] : "");
                    list.Add(nic);
                }
            }
            catch { }

            // 真正联网的（有网关）→ 192.168 → 10. → 172. → 其它
            list.Sort(delegate(NicInfo a, NicInfo b) { return a.Rank.CompareTo(b.Rank); });
            return list;
        }

        static string StatusText(OperationalStatus s)
        {
            switch (s)
            {
                case OperationalStatus.Up: return "已连接";
                case OperationalStatus.Down: return "未连接";
                case OperationalStatus.Dormant: return "休眠";
                case OperationalStatus.NotPresent: return "已拔出";
                case OperationalStatus.LowerLayerDown: return "下层断开";
                default: return "未知";
            }
        }

        /// <summary>Windows「连接」名：以太网 / WLAN；取不到退回驱动名。</summary>
        static string FriendlyName(NetworkInterface ni)
        {
            try
            {
                string path = @"SYSTEM\CurrentControlSet\Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}\"
                              + ni.Id + @"\Connection";
                using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(path))
                {
                    if (k != null)
                    {
                        string v = k.GetValue("Name") as string;
                        if (!string.IsNullOrEmpty(v)) return v;
                    }
                }
            }
            catch { }
            return string.IsNullOrEmpty(ni.Name) ? ni.Description : ni.Name;
        }

        static int RankOf(string ip)
        {
            if (ip.StartsWith("192.168.")) return 0;
            if (ip.StartsWith("10.")) return 1;
            if (ip.StartsWith("172.")) return 2;
            return 3;
        }

        /// <summary>所有网卡的 IPv4，按网卡顺序展开。</summary>
        public static List<string> IPv4()
        {
            var list = new List<string>();
            foreach (var nic in Adapters(false)) list.AddRange(nic.Ips);
            if (list.Count == 0) list.Add("未连接");
            return list;
        }

        /// <summary>首选 IPv4（在用网卡的第一个）。</summary>
        public static string FirstIPv4() { return IPv4()[0]; }

        /// <summary>全部 IPv4，用「、」连接，做 ToolTip 用。</summary>
        public static string AllIPv4()
        {
            var l = IPv4();
            return string.Join("、", l.ToArray());
        }

        /// <summary>每块网卡一行：连接名 + IPv4，多网卡全都列出来（「关于」里用）。</summary>
        public static List<string> NicList()
        {
            var rows = new List<string>();
            foreach (var nic in Adapters(false))
                rows.Add(nic.Name + "  " + string.Join("、", nic.Ips.ToArray()));
            if (rows.Count == 0) rows.Add("未连接（没有可用网卡）");
            return rows;
        }
    }
}
