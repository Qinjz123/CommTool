using System;

namespace CommTool
{
    /// <summary>
    /// 更新源配置：仓库地址写在这里，换仓库只改 Owner / Repo 两处。
    /// 发版时在 GitHub Releases 上传固定名字的资产即可，客户端按名字查找。
    /// </summary>
    static class UpdateConfig
    {
        public const string Owner = "Qinjz123";
        public const string Repo = "CommTool";

        /// <summary>Release 里上传的程序文件名（固定）</summary>
        public const string AssetName = "CommTool.exe";
        /// <summary>校验文件：一行 SHA256，可选；API 返回 digest 时优先用 digest</summary>
        public const string ShaAssetName = AssetName + ".sha256";

        public static string ApiLatest
        {
            get { return "https://api.github.com/repos/" + Owner + "/" + Repo + "/releases/latest"; }
        }

        /// <summary>不带 API 的发布页，用于走重定向拿 tag 的降级检查</summary>
        public static string ReleasesLatest
        {
            get { return "https://github.com/" + Owner + "/" + Repo + "/releases/latest"; }
        }

        /// <summary>所有发布列表页，检查失败或手动下载时打开</summary>
        public static string ReleasesPage
        {
            get { return "https://github.com/" + Owner + "/" + Repo + "/releases"; }
        }

        public static string DownloadUrl(string tag, string asset)
        {
            return "https://github.com/" + Owner + "/" + Repo + "/releases/download/" + tag + "/" + asset;
        }
    }

    /// <summary>一次检查得到的版本信息。</summary>
    public class UpdateInfo
    {
        /// <summary>发布标签，如 v1.0.1</summary>
        public string Tag { get; set; }
        /// <summary>解析后的版本号</summary>
        public Version Version { get; set; }
        /// <summary>更新说明（Release 正文）</summary>
        public string Notes { get; set; }
        public string DownloadUrl { get; set; }
        /// <summary>安装包字节数，0 表示未知</summary>
        public long Size { get; set; }
        /// <summary>SHA256（小写十六进制），可能为空（发布时未提供校验值时）</summary>
        public string Sha256 { get; set; }
        /// <summary>发布页地址</summary>
        public string PageUrl { get; set; }
    }
}
