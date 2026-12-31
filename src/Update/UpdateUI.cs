using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CommTool
{
    /// <summary>更新相关的弹窗与流程：手动检查、启动自动检查、下载进度、重启确认。</summary>
    static class UpdateUI
    {
        static bool _checking;
        static CancellationTokenSource _cts;

        // ---------------- 手动 / 自动检查 ----------------

        /// <summary>「关于」与托盘菜单里的「检查更新」。</summary>
        public static void CheckManual()
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;
            if (_checking) return;
            _checking = true;

            var bar = new ProgressBar { IsIndeterminate = true, Height = 3, Width = 320 };
            Ui.Res(bar, ProgressBar.ForegroundProperty, Theme.KAccent);
            Ui.Res(bar, ProgressBar.BackgroundProperty, Theme.KLine);
            Ui.Res(bar, ProgressBar.BorderBrushProperty, Theme.KLine);

            var body = Ui.Col(10,
                Ui.Txt("正在检查更新…", 12.5, false, true, false),
                bar,
                Ui.Muted("正在连接 GitHub 获取最新版本信息", 11));
            Overlay.ShowEx("检查更新", "当前版本 " + Tools.Ver, body, null, 440, 0, false);

            Task.Run(() =>
            {
                UpdateInfo info = null;
                string err = null;
                try { info = UpdateChecker.Check(); }
                catch (Exception ex) { err = ex.Message; }

                UiPost(() =>
                {
                    _checking = false;
                    if (err != null) { ShowCheckError(err); return; }
                    if (info == null) { ShowLatest(); return; }
                    PromptNew(info, false);
                });
            });
        }

        /// <summary>启动后延迟几秒静默检查；有新版且没被忽略时才提示。</summary>
        public static void ScheduleStartupCheck()
        {
            Task.Run(() =>
            {
                try
                {
                    Thread.Sleep(3500);
                    if (!Cfg.S.AutoCheckUpdate) return;

                    UpdateInfo info = null;
                    try { info = UpdateChecker.Check(); }
                    catch { return; }   // 自动检查失败一律静默

                    if (info == null) return;
                    if (!string.IsNullOrEmpty(Cfg.S.SkipVersion)
                        && string.Equals(Cfg.S.SkipVersion, info.Tag, StringComparison.OrdinalIgnoreCase)) return;

                    UiPost(() => AutoPrompt(info));
                }
                catch { }
            });
        }

        /// <summary>自动检查发现新版：窗口在前台就弹提示，否则只发托盘气泡。</summary>
        static void AutoPrompt(UpdateInfo info)
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;

            if (!shell.IsVisible || shell.WindowState == WindowState.Minimized || shell.HasOverlay || !shell.IsActive)
            {
                Tray.Notify("发现新版本 " + info.Tag,
                    "右键托盘图标选「检查更新」即可升级，当前版本 " + Tools.Ver + "。");
                return;
            }
            PromptNew(info, true);
        }

        // ---------------- 结果弹窗 ----------------

        static void ShowLatest()
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;
            var body = Ui.Col(6,
                Ui.Txt("当前已是最新版本", 12.5, false, true, false),
                Wrap("当前版本 " + Tools.Ver + "，没有发现比它更新的发布版本。", 11.5));
            var foot = Ui.Bar(null, Ui.BtnPri("确定", (s, e) => shell.HideOverlay()));
            Overlay.ShowEx("检查更新", "更新检查完成", body, foot, 440, 0, false);
        }

        static void ShowCheckError(string err)
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;
            var body = Ui.Col(6,
                Ui.Txt("检查更新失败", 12.5, false, true, false),
                Wrap(err + "\n\n可以稍后重试，或打开发布页手动下载最新版本。", 11.5));
            var foot = Ui.Bar(
                Ui.Btn("打开发布页", (s, e) => OpenUrl(UpdateConfig.ReleasesPage)),
                Ui.Row(8,
                    Ui.Btn("关闭", (s, e) => shell.HideOverlay()),
                    Ui.BtnPri("重试", (s, e) => CheckManual())));
            Overlay.ShowEx("检查更新", "更新检查未完成", body, foot, 460, 0, false);
        }

        static void PromptNew(UpdateInfo info, bool fromAuto)
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;

            var body = new StackPanel();
            body.Children.Add(Ui.Row(8,
                Ui.Txt("发现新版本 " + info.Tag, 13, false, true, false),
                Ui.Chip("当前 " + Tools.Ver)));
            if (info.Size > 0)
            {
                var sz = Ui.Muted("安装包大小：" + FormatSize(info.Size), 11);
                sz.Margin = new Thickness(0, 6, 0, 0);
                body.Children.Add(sz);
            }

            var notesHost = new StackPanel();
            notesHost.Margin = new Thickness(0, 10, 0, 0);
            if (!string.IsNullOrEmpty(info.Notes)) notesHost.Children.Add(BuildNotes(info.Notes));
            else notesHost.Children.Add(Wrap("该版本未附带更新说明。", 11));
            body.Children.Add(notesHost);

            FrameworkElement left;
            if (fromAuto)
            {
                left = Ui.Btn("忽略此版本", (s, e) =>
                {
                    Cfg.S.SkipVersion = info.Tag;
                    Cfg.Save();
                    shell.HideOverlay();
                });
            }
            else
            {
                left = Ui.Btn("打开发布页", (s, e) => OpenUrl(info.PageUrl ?? UpdateConfig.ReleasesPage));
            }

            var foot = Ui.Bar(left, Ui.Row(8,
                Ui.Btn("暂不更新", (s, e) => shell.HideOverlay()),
                Ui.BtnPri("立即更新", (s, e) => StartDownload(info))));
            Overlay.ShowEx("软件更新", "新版本从 GitHub Releases 获取", body, foot, 480, 0, false);
        }

        static FrameworkElement BuildNotes(string notes)
        {
            if (notes.Length > 2000) notes = notes.Substring(0, 2000) + "\n…（完整说明见发布页）";
            var tb = new TextBox
            {
                Text = notes,
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                TextWrapping = TextWrapping.Wrap,
                AcceptsReturn = true,
                FontSize = 11.5,
                Padding = new Thickness(0),
                MaxHeight = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalContentAlignment = VerticalAlignment.Top
            };
            Ui.Res(tb, Control.ForegroundProperty, Theme.KText);
            var b = Ui.Panel(tb, 10);
            b.SetResourceReference(Border.BackgroundProperty, Theme.KSurface2);
            return b;
        }

        // ---------------- 下载与安装 ----------------

        static void StartDownload(UpdateInfo info)
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;

            string dest = UpdateInstaller.NewExePath;
            try { System.IO.Directory.CreateDirectory(UpdateInstaller.UpdateDir); }
            catch (Exception ex) { Overlay.Error("无法创建临时目录：" + ex.Message); return; }

            var bar = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Value = 0 };
            Ui.Res(bar, ProgressBar.ForegroundProperty, Theme.KAccent);
            Ui.Res(bar, ProgressBar.BackgroundProperty, Theme.KLine);
            Ui.Res(bar, ProgressBar.BorderBrushProperty, Theme.KLine);

            var stat = Ui.Muted("正在连接 GitHub…", 11);
            var pct = Ui.Txt("", 11.5, false, true, true);
            var body = Ui.Col(10, bar, Ui.Bar(stat, pct));

            // 同一时间只允许一个下载：先把上一次没结束的任务取消掉
            if (_cts != null) { try { _cts.Cancel(); } catch { } _cts = null; }
            var cts = new CancellationTokenSource();
            _cts = cts;

            var foot = Ui.Bar(null, Ui.Btn("取消", (s, e) => { try { cts.Cancel(); } catch { } }));
            // 点 × / 点遮罩 / 按 Esc 关闭弹窗时同样取消下载，否则后台还在写临时文件，重试会冲突
            Overlay.ShowEx("正在下载更新",
                info.Tag + (info.Size > 0 ? " · " + FormatSize(info.Size) : ""),
                body, foot, 460, 0, false,
                () =>
                {
                    if (_cts != cts) return;
                    _cts = null;
                    try { cts.Cancel(); } catch { }
                });

            Task.Run(() =>
            {
                string file = null;
                string err = null;
                bool canceled = false;
                try
                {
                    file = UpdateDownloader.Download(info, dest, (got, total) =>
                    {
                        int p = total > 0 ? (int)Math.Min(100, got * 100 / total) : 0;
                        UiPost(() =>
                        {
                            if (_cts != cts) return;
                            bar.Value = p;
                            pct.Text = total > 0 ? p + "%" : FormatSize(got);
                            stat.Text = total > 0 ? FormatSize(got) + " / " + FormatSize(total) : "已下载 " + FormatSize(got);
                        });
                    }, cts.Token);
                }
                catch (OperationCanceledException) { canceled = true; }
                catch (Exception ex) { err = ex.Message; }

                UiPost(() =>
                {
                    if (_cts != cts) return;
                    _cts = null;
                    if (canceled) { Overlay.Info("已取消本次更新，当前版本不受影响。"); return; }
                    if (err != null) { ShowDownloadError(info, err); return; }
                    ShowReadyToApply(info, file);
                });
            });
        }

        static void ShowDownloadError(UpdateInfo info, string err)
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;
            var body = Ui.Col(6,
                Ui.Txt("下载更新失败", 12.5, false, true, false),
                Wrap("下载 " + info.Tag + " 时出错：" + err + "\n\n当前版本不受影响，可以重试或到发布页手动下载。", 11.5));
            var foot = Ui.Bar(
                Ui.Btn("打开发布页", (s, e) => OpenUrl(UpdateConfig.ReleasesPage)),
                Ui.Row(8,
                    Ui.Btn("关闭", (s, e) => shell.HideOverlay()),
                    Ui.BtnPri("重试", (s, e) => StartDownload(info))));
            Overlay.ShowEx("下载更新", "更新未完成", body, foot, 460, 0, false);
        }

        static void ShowReadyToApply(UpdateInfo info, string file)
        {
            var shell = ShellWindow.Instance;
            if (shell == null) return;
            var body = Ui.Col(8,
                Ui.Txt("新版本 " + info.Tag + " 已下载并通过校验", 12.5, false, true, false),
                Wrap("点击「立即重启更新」后程序会退出，自动替换为新版本并重新打开。"
                   + "配置保存在注册表，不受影响。", 11.5));
            var foot = Ui.Bar(null, Ui.Row(8,
                Ui.Btn("稍后", (s, e) => shell.HideOverlay()),
                Ui.BtnPri("立即重启更新", (s, e) =>
                {
                    try { UpdateInstaller.StartApply(file); }
                    catch (Exception ex) { Overlay.Error("启动更新程序失败：" + ex.Message); }
                })));
            Overlay.ShowEx("更新已就绪", "重启程序后生效", body, foot, 460, 0, false);
        }

        // ---------------- 小工具 ----------------

        static void UiPost(Action act)
        {
            try
            {
                var app = Application.Current;
                if (app == null) return;
                app.Dispatcher.BeginInvoke(act);
            }
            catch { }
        }

        static void OpenUrl(string url)
        {
            try { Process.Start(url); } catch { }
        }

        static TextBlock Wrap(string s, double size)
        {
            var t = Ui.Muted(s, size);
            t.TextWrapping = TextWrapping.Wrap;
            t.TextTrimming = TextTrimming.None;
            t.LineHeight = size * 1.6;
            return t;
        }

        static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / 1048576.0).ToString("0.00") + " MB";
        }
    }
}
