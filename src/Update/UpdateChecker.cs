using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Web.Script.Serialization;

namespace CommTool
{
    /// <summary>
    /// 更新检查：优先走 GitHub Releases API（拿到版本、更新说明、资产与校验值）；
    /// API 被限流或不可达时退回 releases/latest 的 302 跳转拿 tag，再按固定地址拼下载链接。
    /// </summary>
    static class UpdateChecker
    {
        const int TimeoutMs = 10000;

        public static Version CurrentVersion
        {
            get { return Assembly.GetExecutingAssembly().GetName().Version; }
        }

        /// <summary>请求 GitHub 时带的 User-Agent（GitHub 强制要求）</summary>
        public static string UserAgent
        {
            get
            {
                var v = CurrentVersion;
                return "CommTool/" + v.Major + "." + v.Minor + "." + Math.Max(v.Build, 0);
            }
        }

        /// <summary>医院内网老机器可能只开了 TLS1.0，GitHub 要求 TLS1.2，全部打开避免握手失败。</summary>
        public static void EnsureTls()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)192 | (SecurityProtocolType)768 | (SecurityProtocolType)3072;
            }
            catch { }
        }

        /// <summary>
        /// 检查是否有新版本。已是最新返回 null，有新版本返回版本信息；失败抛异常（Message 为中文提示）。
        /// </summary>
        public static UpdateInfo Check()
        {
            EnsureTls();
            Exception first = null;
            try
            {
                UpdateInfo info = CheckViaApi();
                if (info != null && string.IsNullOrEmpty(info.Sha256)) info.Sha256 = TryFetchShaFromRedirect(info.Tag);
                return info;
            }
            catch (Exception ex) { first = ex; }

            try
            {
                return CheckViaRedirect();
            }
            catch
            {
                throw Friendly(first);
            }
        }

        /// <summary>GitHub Releases API 路径。</summary>
        static UpdateInfo CheckViaApi()
        {
            string json = HttpGetText(UpdateConfig.ApiLatest);
            Dictionary<string, object> d;
            try { d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json); }
            catch { throw new Exception("无法解析 GitHub 返回的更新信息。"); }
            if (d == null) throw new Exception("GitHub 返回的更新信息为空。");

            string tag = Str(d, "tag_name");
            Version ver;
            if (!TryParseTag(tag, out ver)) throw new Exception("发布标签格式无法识别：" + (tag ?? "(空)"));
            if (!IsNewer(ver)) return null;

            Dictionary<string, object> exeAsset = null;
            Dictionary<string, object> shaAsset = null;
            object[] assets = d.ContainsKey("assets") ? d["assets"] as object[] : null;
            if (assets != null)
            {
                foreach (object a in assets)
                {
                    var ad = a as Dictionary<string, object>;
                    if (ad == null) continue;
                    string name = Str(ad, "name");
                    if (string.Equals(name, UpdateConfig.AssetName, StringComparison.OrdinalIgnoreCase)) exeAsset = ad;
                    else if (string.Equals(name, UpdateConfig.ShaAssetName, StringComparison.OrdinalIgnoreCase)) shaAsset = ad;
                }
            }
            if (exeAsset == null)
                throw new Exception("最新版本 " + tag + " 没有找到 " + UpdateConfig.AssetName + " 附件，无法自动更新。");

            var info = new UpdateInfo
            {
                Tag = tag,
                Version = ver,
                Notes = (Str(d, "body") ?? "").Trim(),
                DownloadUrl = Str(exeAsset, "browser_download_url"),
                Size = Long(exeAsset, "size"),
                PageUrl = Str(d, "html_url") ?? UpdateConfig.ReleasesPage
            };
            if (string.IsNullOrEmpty(info.DownloadUrl)) throw new Exception("发布附件缺少下载地址。");

            // 新版 API 直接在资产上返回 digest（sha256:xxx）；没有就找同名 .sha256 附件
            string digest = Str(exeAsset, "digest");
            if (!string.IsNullOrEmpty(digest) && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                info.Sha256 = digest.Substring(7).Trim();
            if (string.IsNullOrEmpty(info.Sha256) && shaAsset != null)
                info.Sha256 = TryFetchSha(Str(shaAsset, "browser_download_url"));
            return info;
        }

        /// <summary>降级路径：跟随 releases/latest 的跳转从地址里取 tag，不消耗 API 配额。</summary>
        static UpdateInfo CheckViaRedirect()
        {
            var req = (HttpWebRequest)WebRequest.Create(UpdateConfig.ReleasesLatest);
            req.UserAgent = UserAgent;
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = TimeoutMs;
            req.AllowAutoRedirect = true;

            string finalUrl;
            using (var resp = (HttpWebResponse)req.GetResponse())
                finalUrl = resp.ResponseUri != null ? resp.ResponseUri.ToString() : "";

            const string marker = "/releases/tag/";
            int i = finalUrl.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (i < 0) throw new Exception("未找到发布信息（仓库还没有 Release）。");
            string tag = Uri.UnescapeDataString(finalUrl.Substring(i + marker.Length)).Trim('/');
            int q = tag.IndexOfAny(new[] { '?', '#' });
            if (q >= 0) tag = tag.Substring(0, q);

            Version ver;
            if (!TryParseTag(tag, out ver) || !IsNewer(ver)) return null;

            return new UpdateInfo
            {
                Tag = tag,
                Version = ver,
                Notes = "",
                Size = 0,
                Sha256 = TryFetchSha(UpdateConfig.DownloadUrl(tag, UpdateConfig.ShaAssetName)),
                DownloadUrl = UpdateConfig.DownloadUrl(tag, UpdateConfig.AssetName),
                PageUrl = UpdateConfig.ReleasesPage
            };
        }

        /// <summary>API 没给校验值时，去发布资产里找 .sha256 文件。</summary>
        static string TryFetchShaFromRedirect(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return null;
            return TryFetchSha(UpdateConfig.DownloadUrl(tag, UpdateConfig.ShaAssetName));
        }

        static string TryFetchSha(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            try
            {
                string text = HttpGetText(url).Trim();
                int sp = text.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                if (sp > 0) text = text.Substring(0, sp);    // 兼容 sha256sum 的「hash  文件名」格式
                if (text.Length == 64) return text;
            }
            catch { }
            return null;
        }

        static string HttpGetText(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UserAgent;
            req.Accept = "application/vnd.github+json";
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = TimeoutMs;
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        /// <summary>把网络异常翻译成可读的中文提示。</summary>
        public static Exception Friendly(Exception ex)
        {
            var we = ex as WebException;
            if (we != null)
            {
                var resp = we.Response as HttpWebResponse;
                if (resp != null)
                {
                    int code = (int)resp.StatusCode;
                    if (resp.StatusCode == HttpStatusCode.NotFound)
                        return new Exception("未找到发布信息（仓库或 Release 不存在），请确认仓库地址正确。");
                    if (code == 403 || code == 429)
                        return new Exception("GitHub 接口访问受限（" + code + "），请稍后再试。");
                    return new Exception("GitHub 返回错误（" + code + " " + resp.StatusDescription + "）。");
                }
                if (we.Status == WebExceptionStatus.Timeout)
                    return new Exception("连接 GitHub 超时，请检查网络后重试。");
                if (we.Status == WebExceptionStatus.NameResolutionFailure || we.Status == WebExceptionStatus.ProxyNameResolutionFailure)
                    return new Exception("无法解析 GitHub 域名，请检查网络或代理设置。");
                if (we.Status == WebExceptionStatus.TrustFailure)
                    return new Exception("TLS 握手失败（系统可能缺少 TLS1.2 支持），请安装系统补丁后重试。");
                if (we.Status == WebExceptionStatus.ConnectFailure)
                    return new Exception("无法连接 GitHub，请检查网络或代理设置。");
                return new Exception("网络请求失败：" + we.Message);
            }
            if (ex == null) return new Exception("未知错误");
            return ex;
        }

        /// <summary>解析发布标签，如 v1.0.1 / 1.0.1 / v1.0.1-beta → Version。</summary>
        public static bool TryParseTag(string tag, out Version ver)
        {
            ver = null;
            if (string.IsNullOrEmpty(tag)) return false;
            string s = tag.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut >= 0) s = s.Substring(0, cut);
            return Version.TryParse(s, out ver);
        }

        public static bool IsNewer(Version v)
        {
            if (v == null) return false;
            return Norm(v) > Norm(CurrentVersion);
        }

        static Version Norm(Version v)
        {
            return new Version(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return null;
            return Convert.ToString(v);
        }

        static long Long(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return 0;
            try { return Convert.ToInt64(v); } catch { return 0; }
        }
    }
}
