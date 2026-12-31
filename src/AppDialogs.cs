using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CommTool
{
    /// <summary>侧栏底部的「设置」「关于」两个全局弹窗。</summary>
    static class AppDialogs
    {
        // ---------------- 设置 ----------------
        public static void OpenSettings()
        {
            var shell = ShellWindow.Instance;
            if (shell == null || shell.HasOverlay) return;

            Button bDark = Ui.Btn("深色", false, true, null);
            Button bLight = Ui.Btn("浅色", false, true, null);
            Action sync = () =>
            {
                bDark.Style = Ui.BtnStyle(Theme.IsDark, true);
                bLight.Style = Ui.BtnStyle(!Theme.IsDark, true);
            };
            bDark.Click += (s, e) => { if (!Theme.IsDark) Theme.Toggle(); sync(); };
            bLight.Click += (s, e) => { if (Theme.IsDark) Theme.Toggle(); sync(); };
            sync();

            var body = new StackPanel();
            body.Children.Add(Ui.Col(6,
                Ui.Txt("主题", 12, false, true, false),
                Wrap("深色适合长时间盯日志，浅色适合白天。切换后立即生效，下次打开保持。", 10.5),
                Ui.Row(8, bDark, bLight)));

            body.Children.Add(Ui.Line());

            Button bTray = Ui.Btn("最小化到托盘", false, true, null);
            Button bQuit = Ui.Btn("直接关闭", false, true, null);
            Action syncClose = () =>
            {
                bTray.Style = Ui.BtnStyle(Cfg.S.CloseToTray, true);
                bQuit.Style = Ui.BtnStyle(!Cfg.S.CloseToTray, true);
            };
            bTray.Click += (s, e) => { Cfg.S.CloseToTray = true; Cfg.Save(); syncClose(); };
            bQuit.Click += (s, e) => { Cfg.S.CloseToTray = false; Cfg.Save(); syncClose(); };
            syncClose();

            var auto = Ui.Chk("开机自动启动（登录 Windows 后自动运行本程序）", Tray.AutoStart, on =>
            {
                var err = Tray.SetAutoStart(on);
                if (err != null) Overlay.Error("设置开机启动失败：" + err);
            });

            var multi = Ui.Chk("允许重复打开（同时开多个窗口）", Cfg.S.AllowMulti, on =>
            {
                Cfg.S.AllowMulti = on;
                Cfg.Save();
                // 从多开改回单开时，本进程要立刻把互斥体拿回来，否则下一个实例抢到锁、两个同时跑
                if (!on) SingleInstance.TryAcquire();
            });

            var hk = new HotkeyBox(Cfg.S.Hotkey);
            var hkErr = Ui.Muted(Hotkey.LastError == null ? "" : "注册失败：" + Hotkey.LastError, 10.5);
            Ui.Res(hkErr, TextBlock.ForegroundProperty, Theme.KWarn);
            hk.Changed += c =>
            {
                Cfg.S.Hotkey = c;
                Cfg.Save();
                string err = Hotkey.Apply(c);
                hkErr.Text = err == null ? (string.IsNullOrEmpty(c) ? "已关闭快捷键。" : "") : "注册失败：" + err;
            };

            body.Children.Add(Ui.Col(6,
                Ui.Txt("启动与关闭", 12, false, true, false),
                auto,
                multi,
                Ui.Row(8, bTray, bQuit),
                Wrap("点 × 时的行为：最小化到托盘后程序还在后台跑，双击托盘图标可以回来；"
                   + "直接关闭就退出程序。托盘图标的右键菜单里也有「退出」。\n"
                   + "默认不允许重复打开：第二次双击 exe 只会把已经开着的窗口叫到前面。", 10.5),
                Ui.Row(8, Ui.Muted("显示 / 隐藏快捷键", 11), hk),
                hkErr,
                Wrap("点进框里按下组合键（必须带 Ctrl / Alt / Shift / Win）；Esc 取消，Backspace 清空。"
                   + "窗口在前台时按下就藏到托盘，不在前台时按下叫回前面。", 10.5)));

            body.Children.Add(Ui.Line());

            body.Children.Add(Ui.Col(6,
                Ui.Txt("配置存储", 12, false, true, false),
                Wrap("串口、网口、数据库、文件搜索的参数和主题都存在注册表 HKCU\\Software\\CommTool 里，"
                   + "程序目录不生成任何文件，拷走 exe 即可带走程序本身。", 10.5),
                Ui.Row(8,
                    Ui.Btn("恢复默认设置", (s, e) => AskReset()),
                    Ui.Btn("恢复上次配置", (s, e) =>
                    {
                        if (!Cfg.RestorePrev()) { Overlay.Info("没有找到上一次的配置备份。"); return; }
                        Theme.Apply(true);
                        Hotkey.Apply(Cfg.S.Hotkey);
                        shell.HideOverlay();
                        Overlay.Info("已恢复上一次配置。");
                    }))));

            body.Children.Add(Ui.Line());

            body.Children.Add(Ui.Col(6,
                Ui.Txt("更新", 12, false, true, false),
                Ui.Chk("启动时自动检查更新（发现新版本时提示）", Cfg.S.AutoCheckUpdate, on =>
                {
                    Cfg.S.AutoCheckUpdate = on;
                    Cfg.Save();
                }),
                Wrap("新版本从 GitHub Releases 获取，自动替换本程序 exe，配置保存在注册表不受影响。", 10.5)));

            var foot = Ui.Bar(null, Ui.BtnPri("确定", (s, e) => shell.HideOverlay()));
            Overlay.ShowEx("设置", "全局设置，改完立即生效", body, foot, 480, 0, false);
        }

        static void AskReset()
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;
            var body = Wrap("串口、网口、数据库、文件搜索、文本工具里的内容都会清空，主题回到深色。"
                          + "恢复后重新打开对应工具的设置就能看到默认参数。", 11.5);
            var foot = Ui.Bar(Ui.Btn("取消", (s, e) => OpenSettings()),
                              Ui.BtnPri("确定恢复", (s, e) =>
                              {
                                  Cfg.Reset();
                                  Theme.Apply(true);
                                  Hotkey.Apply(Cfg.S.Hotkey);
                                  shell.HideOverlay();
                                  Overlay.Info("已恢复默认设置。");
                              }));
            Overlay.ShowEx("恢复默认设置", "这个操作不能撤销", body, foot, 460, 0, false);
        }

        // ---------------- 关于 ----------------
        public static void About()
        {
            var shell = ShellWindow.Instance;
            if (shell == null || shell.HasOverlay) return;

            var logo = new Border { Width = 40, Height = 40, CornerRadius = new CornerRadius(11) };
            Ui.Res(logo, Border.BackgroundProperty, Theme.KAccent);
            var lg = Ui.Txt("调", 18, false, true, false);
            Ui.Res(lg, TextBlock.ForegroundProperty, Theme.KAccentText);
            lg.HorizontalAlignment = HorizontalAlignment.Center;
            lg.VerticalAlignment = VerticalAlignment.Center;
            lg.TextAlignment = TextAlignment.Center;
            logo.Child = lg;

            var head = Ui.Row(12, logo, Ui.Col(4,
                Ui.Txt("通讯调试工具箱", 14, false, true, false),
                Ui.Muted("CommTool · " + Tools.Ver, 11)));

            var body = new StackPanel();
            body.Children.Add(head);
            body.Children.Add(Gap(Wrap("串口 / 网口 / 数据库 / 文本 / Excel / 文件搜索，一个 exe 搞定，"
                                      + "配置自动记住，不在程序目录留任何文件。", 11), 14));
            body.Children.Add(Ui.Line());

            var info = new StackPanel();
            info.Children.Add(Row("版本", Tools.Ver));
            info.Children.Add(Row("作者", Tools.Author));
            info.Children.Add(Row("工具数量", Tools.All.Count + " 个"));
            info.Children.Add(Row("运行环境", ".NET Framework 4.5（系统自带，无需安装）"));
            info.Children.Add(Row("本机 IP", string.Join("\n", NetInfo.NicList().ToArray()), true));
            info.Children.Add(Row("配置位置", @"HKCU\Software\CommTool"));
            info.Children.Add(Row("程序位置", Tray.ExePath));
            body.Children.Add(info);

            var foot = Ui.Bar(null, Ui.Row(8,
                Ui.Btn("检查更新", (s, e) => UpdateUI.CheckManual()),
                Ui.BtnPri("确定", (s, e) => shell.HideOverlay())));
            Overlay.ShowEx("关于", "版本信息与运行环境", body, foot, 500, 0, false);
        }

        static FrameworkElement Row(string key, string val) { return Row(key, val, false); }

        static FrameworkElement Row(string key, string val, bool mono)
        {
            var k = Ui.Muted(key, 11);
            k.Width = 66;
            var v = Ui.Txt(val, 11.5, false, false, mono);
            v.TextWrapping = TextWrapping.Wrap;
            var r = Ui.Row(0, k, v);
            r.Margin = new Thickness(0, 0, 0, 7);
            return r;
        }

        static TextBlock Wrap(string s, double size)
        {
            var t = Ui.Muted(s, size);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            t.LineHeight = size * 1.6;
            return t;
        }

        static FrameworkElement Gap(FrameworkElement e, double top)
        {
            e.Margin = new Thickness(0, top, 0, 0);
            return e;
        }
    }
}
