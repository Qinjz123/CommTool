using System;
using System.IO;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace CommTool
{
    /// <summary>下载新版安装包并校验（大小、SHA256、文件版本），校验不通过绝不留用。</summary>
    static class UpdateDownloader
    {
        /// <summary>
        /// 下载到 destPath。progress(已下载, 总大小) 在后台线程回调，总大小未知时为 0；
        /// 取消时抛 OperationCanceledException。全部校验通过后返回 destPath。
        /// </summary>
        public static string Download(UpdateInfo info, string destPath, Action<long, long> progress, CancellationToken ct)
        {
            UpdateChecker.EnsureTls();

            string dir = Path.GetDirectoryName(destPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);

            // 每次下载用独立的临时文件名，避免上一次没退干净的下载还占着同名文件
            string part = destPath + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
            TryDelete(destPath);

            DateTime lastPost = DateTime.MinValue;
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(info.DownloadUrl);
                req.UserAgent = UpdateChecker.UserAgent;
                req.Timeout = 15000;
                req.ReadWriteTimeout = 30000;

                using (var resp = (HttpWebResponse)req.GetResponse())
                using (Stream rs = resp.GetResponseStream())
                using (var fs = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    long total = resp.ContentLength > 0 ? resp.ContentLength : info.Size;
                    byte[] buf = new byte[64 * 1024];
                    long got = 0;
                    int n;
                    while ((n = rs.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        fs.Write(buf, 0, n);
                        got += n;
                        if (progress != null)
                        {
                            // 回调太密时按时间节流，避免 UI 线程被刷爆
                            DateTime now = DateTime.UtcNow;
                            if ((now - lastPost).TotalMilliseconds >= 60 || (total > 0 && got >= total))
                            {
                                lastPost = now;
                                progress(got, total);
                            }
                        }
                    }
                    if (progress != null) progress(got, total);

                    if (info.Size > 0 && got != info.Size)
                        throw new Exception("下载不完整（应为 " + info.Size + " 字节，实际 " + got + " 字节）。");
                }
            }
            catch (OperationCanceledException)
            {
                TryDelete(part);
                throw;
            }
            catch (Exception ex)
            {
                TryDelete(part);
                if (ex is WebException) throw UpdateChecker.Friendly(ex);
                throw;
            }

            // 校验 SHA256
            if (!string.IsNullOrEmpty(info.Sha256))
            {
                string sha = Sha256File(part);
                if (!string.Equals(sha, info.Sha256, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(part);
                    throw new Exception("安装包校验失败（SHA256 不匹配），已放弃更新。");
                }
            }

            // 校验确实是比当前更新的程序文件
            Version fv = null;
            try { fv = AssemblyName.GetAssemblyName(part).Version; }
            catch { }
            if (fv == null)
            {
                TryDelete(part);
                throw new Exception("下载的文件不是有效的程序文件。");
            }
            if (!UpdateChecker.IsNewer(fv))
            {
                TryDelete(part);
                throw new Exception("下载的文件版本（" + fv + "）并不比当前版本新。");
            }

            // 用覆盖复制而不是 Move：若另一个下载任务刚好先一步落盘，也不会因目标已存在而失败
            try { File.Copy(part, destPath, true); }
            finally { TryDelete(part); }
            return destPath;
        }

        public static string Sha256File(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
            {
                byte[] h = sha.ComputeHash(fs);
                var sb = new StringBuilder(h.Length * 2);
                foreach (byte b in h) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
