using System;
using System.Windows;
using System.Windows.Threading;

namespace CommTool
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            // 更新器模式：由旧进程拉起，等它退出后替换 exe 并重启，不进入主界面
            if (args != null && args.Length >= 4 && args[0] == "--apply-update")
            {
                int rc = UpdateInstaller.RunUpdater(args[1], args[2], args[3]);
                Environment.Exit(rc);
                return;
            }

            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Show(e.ExceptionObject as Exception);

            var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
            app.DispatcherUnhandledException += (s, e) => { e.Handled = true; Show(e.Exception); };

            // 滚动条走主题化的细滑块（默认系统那条在深色下是白槽）
            app.Resources[typeof(System.Windows.Controls.Primitives.ScrollBar)] = Styles.Scroll();

            Cfg.Load();
            // 清理上次更新留下的 .old / .new / updater.exe
            UpdateInstaller.CleanupLeftovers();

            // 默认不允许开第二个：第二次启动只把已有窗口叫回前台
            if (!Cfg.S.AllowMulti && !SingleInstance.TryAcquire())
            {
                SingleInstance.WakeExisting();
                return;
            }

            Theme.Apply(Cfg.S.Dark);

            var w = new ShellWindow();
            app.MainWindow = w;
            w.Show();

            // 启动后静默检查更新（受设置项 AutoCheckUpdate 控制，失败不打扰）
            UpdateUI.ScheduleStartupCheck();

            // 调试/快捷启动：--tab=comm 直接打开某工具，--cfg=comm 顺带打开它的设置
            if (args != null && args.Length > 0 && args[0].StartsWith("--tab="))
            {
                string tab = args[0].Substring(6);
                w.ShowTool(tab);
                if (args.Length > 1 && args[1].StartsWith("--cfg="))
                {
                    var c = w.CurrentPage as IConfigurable;
                    if (c != null) c.OpenConfig();
                }
            }

            app.Run();
        }

        /// <summary>
        /// 第三方库（Oracle / Npgsql / MySql / SQLite）与通讯主程序共用，不内嵌：
        /// 运行时去程序目录（含 Lib、bin 等子目录）找同名 dll 加载。
        /// </summary>
        static System.Reflection.Assembly Resolve(object sender, ResolveEventArgs e)
        {
            try
            {
                var name = new System.Reflection.AssemblyName(e.Name).Name;
                string p = DbDriver.Find(name + ".dll");
                if (p == null) return null;
                return System.Reflection.Assembly.LoadFrom(p);
            }
            catch { return null; }
        }

        static void Show(Exception ex)
        {
            if (ex == null) return;
            try
            {
                MessageBox.Show(ex.Message + "\r\n\r\n" + ex.StackTrace, "调试工具 - 错误",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { }
        }
    }
}
