using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Xml;

namespace CommTool
{
    /// <summary>一次 SOAP 调用的结果。</summary>
    public class SoapResult
    {
        public bool Ok;                 // 拿到了 HTTP 响应（4xx/5xx 也算）
        public int Code;                // HTTP 状态码
        public string Status;           // "200 OK"
        public string Body = "";        // 响应体原文
        public string Headers = "";     // 响应头
        public string Type = "";        // Content-Type
        public long Ms;                 // 耗时
        public string Err = "";         // 没拿到响应时的中文原因
        /// <summary>响应里带 SOAP Fault 时的 faultstring，给状态栏提示用。</summary>
        public string Fault = "";
    }

    /// <summary>SOAP 信封生成 + HTTP 发送（后台线程由页面自己起）。</summary>
    public static class SoapClient
    {
        /// <summary>按方法参数生成 SOAP 信封。values 是 参数名 → 值，没给的参数给空串。</summary>
        public static string BuildEnvelope(WsService svc, WsMethod m, Dictionary<string, string> values, bool soap12)
        {
            string envNs = soap12 ? "http://www.w3.org/2003/05/soap-envelope" : "http://schemas.xmlsoap.org/soap/envelope/";
            var sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n");
            sb.Append("<soap:Envelope xmlns:soap=\"").Append(envNs).Append("\"\r\n");
            sb.Append("               xmlns:xsi=\"http://www.w3.org/2001/XMLSchema-instance\"\r\n");
            sb.Append("               xmlns:xsd=\"http://www.w3.org/2001/XMLSchema\">\r\n");
            sb.Append("  <soap:Body>\r\n");
            sb.Append("    <").Append(m.Name).Append(" xmlns=\"").Append(svc.Ns).Append("\">\r\n");
            for (int i = 0; i < m.Params.Count; i++)
            {
                var p = m.Params[i];
                string v = "";
                if (values != null && values.ContainsKey(p.Name)) v = values[p.Name] ?? "";
                sb.Append("      <").Append(p.Name).Append('>');
                if (v.Length > 0)
                {
                    // 值本身就是 XML 片段（比如整段检验结果）时不转义，其余按文本转义
                    string t = v.TrimStart();
                    if (t.StartsWith("<") && LooksLikeXml(t)) sb.Append(v);
                    else sb.Append(Escape(v));
                }
                sb.Append("</").Append(p.Name).Append(">\r\n");
            }
            sb.Append("    </").Append(m.Name).Append(">\r\n");
            sb.Append("  </soap:Body>\r\n");
            sb.Append("</soap:Envelope>");
            return sb.ToString();
        }

        /// <summary>粗判一段文本是不是完整 XML（首尾标签对得上），是就当 XML 片段直接嵌入。</summary>
        static bool LooksLikeXml(string s)
        {
            try
            {
                var doc = new XmlDocument();
                doc.LoadXml(s);
                return true;
            }
            catch { return false; }
        }

        static string Escape(string s)
        {
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        /// <summary>同步发送（调用方放后台线程）。soap12 时走 application/soap+xml，不带 SOAPAction 头。</summary>
        public static SoapResult Send(string url, string action, string envelope, bool soap12, int timeoutSec, string extraHeaders)
        {
            var r = new SoapResult();
            var sw = Stopwatch.StartNew();
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "POST";
                req.Timeout = timeoutSec * 1000;
                req.ReadWriteTimeout = timeoutSec * 1000;
                req.ContentType = soap12 ? "application/soap+xml; charset=utf-8" : "text/xml; charset=utf-8";
                if (!soap12 && !string.IsNullOrEmpty(action))
                {
                    // SOAPAction 两边要带引号，没带的补上
                    action = action.Trim();
                    if (!action.StartsWith("\"")) action = "\"" + action + "\"";
                    req.Headers["SOAPAction"] = action;
                }
                ApplyExtraHeaders(req, extraHeaders);

                byte[] data = new UTF8Encoding(false).GetBytes(envelope);
                req.ContentLength = data.Length;
                using (var rs = req.GetRequestStream()) rs.Write(data, 0, data.Length);

                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    Fill(r, resp);
                }
                r.Ok = true;
            }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                if (resp != null)
                {
                    Fill(r, resp);
                    r.Ok = true;
                }
                else
                {
                    r.Err = Describe(ex);
                }
            }
            catch (Exception ex)
            {
                r.Err = ex.Message;
            }
            sw.Stop();
            r.Ms = sw.ElapsedMilliseconds;
            if (r.Body != null)
            {
                // 200 也可能包着 SOAP Fault，抠出 faultstring 给状态栏
                string t = r.Body.TrimStart();
                if (t.StartsWith("<") && (t.IndexOf(":Fault>", StringComparison.Ordinal) >= 0 || t.IndexOf("<Fault>", StringComparison.Ordinal) >= 0))
                {
                    try
                    {
                        var doc = new XmlDocument();
                        doc.LoadXml(r.Body);
                        string xp = "//*[local-name()='Fault']/*[local-name()='faultstring']";
                        var n = doc.SelectSingleNode(xp);
                        if (n != null) r.Fault = n.InnerText;
                    }
                    catch { }
                }
            }
            return r;
        }

        static void Fill(SoapResult r, HttpWebResponse resp)
        {
            r.Code = (int)resp.StatusCode;
            r.Status = (int)resp.StatusCode + " " + resp.StatusDescription;
            r.Headers = resp.Headers.ToString();
            r.Type = resp.ContentType ?? "";
            try
            {
                using (var ms = new MemoryStream())
                {
                    using (var rs = resp.GetResponseStream()) rs.CopyTo(ms);
                    r.Body = Decode(ms.ToArray(), r.Type);
                }
            }
            catch { }
        }

        static void ApplyExtraHeaders(HttpWebRequest req, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim('\r', ' ');
                if (line.Length == 0) continue;
                int p = line.IndexOf(':');
                if (p <= 0) continue;
                string name = line.Substring(0, p).Trim();
                string val = line.Substring(p + 1).Trim();
                if (name.Length == 0 || val.Length == 0) continue;
                try
                {
                    switch (name.ToLowerInvariant())
                    {
                        case "content-type":
                        case "soapaction":
                        case "content-length":
                        case "host":
                        case "connection":
                        case "expect":
                        case "transfer-encoding":
                            break;   // 已托管，不重复给
                        case "user-agent": req.UserAgent = val; break;
                        case "accept": req.Accept = val; break;
                        default: req.Headers[name] = val; break;
                    }
                }
                catch { }
            }
        }

        static string Describe(Exception ex)
        {
            var we = ex as WebException;
            if (we != null)
            {
                switch (we.Status)
                {
                    case WebExceptionStatus.ConnectFailure: return "连接失败：目标端口不通或服务没起";
                    case WebExceptionStatus.NameResolutionFailure: return "域名解析失败：检查地址写法";
                    case WebExceptionStatus.Timeout: return "调用超时：可在右上角把超时调大";
                    case WebExceptionStatus.TrustFailure: return "HTTPS 证书不受信任";
                    default: return we.Status + "：" + we.Message;
                }
            }
            return ex.Message;
        }

        /// <summary>和 HTTP 工具同一套解码：charset → BOM → UTF-8 → 系统默认（GBK）。</summary>
        static string Decode(byte[] data, string contentType)
        {
            if (data == null || data.Length == 0) return "";
            string cs = null;
            if (!string.IsNullOrEmpty(contentType))
            {
                int i = contentType.IndexOf("charset=", StringComparison.OrdinalIgnoreCase);
                if (i >= 0)
                {
                    cs = contentType.Substring(i + 8).Trim();
                    int j = cs.IndexOf(';');
                    if (j >= 0) cs = cs.Substring(0, j);
                    cs = cs.Trim('"', ' ');
                }
            }
            if (string.IsNullOrEmpty(cs))
            {
                if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) cs = "utf-8";
                else if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE) cs = "utf-16";
            }
            Encoding enc = null;
            if (!string.IsNullOrEmpty(cs))
            {
                try { enc = Encoding.GetEncoding(cs); } catch { }
            }
            string s;
            if (enc != null) s = enc.GetString(data);
            else
            {
                try { s = new UTF8Encoding(false, true).GetString(data); }
                catch { s = Encoding.Default.GetString(data); }
            }
            if (s.Length > 0 && s[0] == 0xFEFF) s = s.Substring(1);
            return s;
        }
    }
}
