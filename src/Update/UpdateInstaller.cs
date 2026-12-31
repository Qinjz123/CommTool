using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;

namespace CommTool
{
    /// <summary>
    /// 自替换更新：把当前 exe 复制一份到临时目录当更新器（--apply-update），
    /// 原进程退出后由更新器等它结束 → 替换 exe → 启动新版；失败则回滚，不动原文件。
    /// 单文件程序走这套不用写临时 bat/vbs，也不会闪黑窗。
    /// </summary>
    static class UpdateInstaller
    {
        public static string UpdateDir
        {
            get { return Path.Combine(Path.GetTempPath(), "CommTool_update"); }
        }

        /// <summary>新版程序下载到此路径，校验通过后才允许替换。</summary>
        public static string NewExePath
        {
            get { return Path.Combine(UpdateDir, UpdateConfig.AssetName); }
        }

        /// <summary>正常启动时清理上次更新留下的残留（.old / .new / updater.exe）。</summary>
        public static void CleanupLeftovers()
        {
            try
            {
                string exe = Tray.ExePath;
                TryDelete(exe + ".old");
                TryDelete(exe + ".new");
            }
            catch { }
            try { TryDelete(Path.Combine(UpdateDir, "updater.exe")); } catch { }
            try
            {
                if (Directory.Exists(UpdateDir))
                    foreach (string f in Directory.GetFiles(UpdateDir, "*.part")) TryDelete(f);
            }
            catch { }
        }

        /// <summary>
        /// 由界面在用户确认后调用：拉起更新器并退出本进程。
        /// 拉起后不返回（当前进程随窗口关闭退出）。
        /// </summary>
        public static void StartApply(string newExePath)
        {
            string oldExe = Tray.ExePath;
            if (!File.Exists(newExePath)) throw new Exception("找不到已下载的新版本文件，请重新下载。");

            Directory.CreateDirectory(UpdateDir);
            string updater = Path.Combine(UpdateDir, "updater.exe");
            TryDelete(updater);
            File.Copy(oldExe, updater, true);

            int pid = Process.GetCurrentProcess().Id;
            var psi = new ProcessStartInfo(updater, "--apply-update \"" + oldExe + "\" \"" + newExePath + "\" " + pid);
            psi.UseShellExecute = false;
            psi.WorkingDirectory = UpdateDir;
            Process.Start(psi);

            // 走正常退出流程：保存配置、释放单实例互斥体、托盘点掉
            Tray.Quit();
        }

        /// <summary>
        /// 更新器模式入口（--apply-update 旧exe 新exe 旧进程PID），返回进程退出码。
        /// 此时还没有 WPF Application，只用 MessageBox 报错。
        /// </summary>
        public static int RunUpdater(string oldExe, string newExe, string pidText)
        {
            int pid;
            int.TryParse(pidText, out pid);
            WaitExit(pid);

            string bak = oldExe + ".old";
            string staging = oldExe + ".new";

            try
            {
                if (!File.Exists(newExe)) throw new Exception("找不到已下载的新版本文件（可能被清理），请重新检查更新。");
                TryDelete(bak);
                TryDelete(staging);
                // 先复制到目标目录再改名：下载目录可能在另一个盘，File.Move 跨盘会失败
                File.Copy(newExe, staging, true);

                bool movedOld = false;
                try
                {
                    if (File.Exists(oldExe)) { File.Move(oldExe, bak); movedOld = true; }
                    File.Move(staging, oldExe);
                }
                catch
                {
                    // 半途失败：把原名恢复回去
                    if (movedOld && !File.Exists(oldExe) && File.Exists(bak))
                    {
                        try { File.Move(bak, oldExe); } catch { }
                    }
                    TryDelete(staging);
                    throw;
                }
            }
            catch (UnauthorizedAccessException)
            {
                Fail("没有权限替换 " + oldExe + "。\r\n请把程序放到有写入权限的目录，或以管理员身份运行后再更新。");
                return 1;
            }
            catch (Exception ex)
            {
                Fail("替换程序文件失败：" + ex.Message + "\r\n\r\n原程序未被改动，可稍后重试或手动下载新版本覆盖。");
                return 1;
            }

            try
            {
                var psi = new ProcessStartInfo(oldExe);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(oldExe);
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                // 新版起不来：回滚到原版本，别让用户两头空
                try
                {
                    if (File.Exists(bak))
                    {
                        TryDelete(oldExe);
                        File.Move(bak, oldExe);
                    }
                }
                catch { }
                Fail("新版本启动失败，已恢复原版本：" + ex.Message);
                return 1;
            }

            // 等新版跑起来后再清残留；删不掉的留给新版启动时清理
            Thread.Sleep(1500);
            TryDelete(bak);
            TryDelete(newExe);
            return 0;
        }

        static void WaitExit(int pid)
        {
            if (pid > 0)
            {
                try
                {
                    var p = Process.GetProcessById(pid);
                    p.WaitForExit(15000);
                }
                catch (ArgumentException) { }   // 进程已经退出
                catch { }
            }
            else
            {
                Thread.Sleep(500);
            }
            // 进程刚退出时文件句柄可能还没完全释放
            Thread.Sleep(400);
        }

        static void Fail(string msg)
        {
            try { MessageBox.Show(msg, "CommTool 更新", MessageBoxButton.OK, MessageBoxImage.Warning); }
            catch { }
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
