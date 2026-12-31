using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Forms;
using Microsoft.Win32;

namespace CommTool
{
    /// <summary>
    /// 托盘图标 + 开机启动。托盘用 WinForms 的 NotifyIcon（系统自带，不多带任何文件）。
    /// 「关闭时进托盘」由 ShellWindow 的 Closing 判断 Cfg.S.CloseToTray 决定。
    /// </summary>
    static class Tray
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "CommTool";

        static NotifyIcon _icon;

        public static string ExePath
        {
            get
            {
                try { return Process.GetCurrentProcess().MainModule.FileName; }
                catch { return System.Reflection.Assembly.GetExecutingAssembly().Location; }
            }
        }

        // ---------------- 开机启动 ----------------
        /// <summary>直接读注册表判断，不信配置里的记录 —— 用户可能用别的工具删掉了。</summary>
        public static bool AutoStart
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                    {
                        if (k == null) return false;
                        return !string.IsNullOrEmpty(k.GetValue(RunName) as string);
                    }
                }
                catch { return false; }
            }
        }

        /// <summary>写入 / 删除 Run 项，失败返回错误信息，成功返回 null。</summary>
        public static string SetAutoStart(bool on)
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (k == null) return "打不开注册表 Run 项";
                    if (on) k.SetValue(RunName, "\"" + ExePath + "\"");
                    else if (k.GetValue(RunName) != null) k.DeleteValue(RunName);
                }
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        // ---------------- 托盘 ----------------
        public static void ShowTray(bool balloon)
        {
            if (_icon == null)
            {
                _icon = new NotifyIcon
                {
                    Text = "通讯调试工具箱 " + Tools.Ver,
                    Icon = LoadIcon(),
                    Visible = true
                };
                _icon.DoubleClick += (s, e) => Restore();
                // Win11 把图标收在 ^ 面板里时双击经常被面板吞掉，单击也认，保证一定能回来
                _icon.MouseClick += (s, e) =>
                {
                    if (e.Button == MouseButtons.Left) Restore();
                    else if (e.Button == MouseButtons.Right) TrayMenu.Show();
                };
            }
            if (balloon && _icon != null)
            {
                try
                {
                    _icon.ShowBalloonTip(2000, "已最小化到托盘",
                        "双击托盘图标打开界面。", ToolTipIcon.Info);
                }
                catch { }
            }
        }

        /// <summary>托盘气泡提示（自动检查更新发现新版且主窗口不在前台时用）。</summary>
        public static void Notify(string title, string text)
        {
            if (_icon == null) return;
            try { _icon.ShowBalloonTip(4000, title, text, ToolTipIcon.Info); }
            catch { }
        }

        public static void Restore()
        {
            var w = ShellWindow.Instance;
            if (w == null) return;
            if (!w.IsVisible) w.Show();
            if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
            w.Activate();
            w.Topmost = true;
            w.Topmost = false;
        }

        public static void Quit()
        {
            var w = ShellWindow.Instance;
            if (w == null) { Dispose(); return; }
            w.Exiting = true;   // 让 Closing 走真正退出的分支
            w.Close();
        }

        public static void Dispose()
        {
            if (_icon == null) return;
            _icon.Visible = false;
            _icon.Dispose();
            _icon = null;
        }

        /// <summary>托盘图标取 exe 自己的图标，取不到退回系统默认。</summary>
        static System.Drawing.Icon LoadIcon()
        {
            // 托盘要小尺寸，直接按当前 DPI 的小图标尺寸去 exe 里挑最合适的那一帧，
            // 比 ExtractAssociatedIcon（固定 32px 再缩小）清晰
            try
            {
                var want = System.Windows.Forms.SystemInformation.SmallIconSize;
                var ico = new System.Drawing.Icon(ExePath, want);
                if (ico != null) return ico;
            }
            catch { }
            try
            {
                var ico = System.Drawing.Icon.ExtractAssociatedIcon(ExePath);
                if (ico != null) return ico;
            }
            catch { }
            return System.Drawing.SystemIcons.Application;
        }
    }
}
