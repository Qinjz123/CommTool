using System;
using System.Threading;
using System.Windows;

namespace CommTool
{
    /// <summary>
    /// 单实例：默认不允许开第二个。第二次启动时给已有实例发个信号，让它自己从托盘/最小化状态
    /// 恢复出来，然后新进程直接退出。设置里勾了「允许重复打开」就完全不拦。
    /// </summary>
    static class SingleInstance
    {
        const string MutexName = @"Local\CommTool.Single.8B31F2";
        const string EventName = @"Local\CommTool.Activate.8B31F2";

        static Mutex _mutex;
        static EventWaitHandle _evt;

        /// <summary>拿到互斥体返回 true（本进程是第一个）；已经被占用返回 false。</summary>
        public static bool TryAcquire()
        {
            bool created;
            _mutex = new Mutex(true, MutexName, out created);
            if (created) { Listen(); return true; }
            _mutex.Dispose();
            _mutex = null;
            return false;
        }

        /// <summary>常驻监听：别的实例点开时，把窗口拉回前台。</summary>
        static void Listen()
        {
            try
            {
                _evt = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
                var th = new Thread(() =>
                {
                    while (true)
                    {
                        try { _evt.WaitOne(); }
                        catch { return; }
                        var w = ShellWindow.Instance;
                        if (w == null) continue;
                        try
                        {
                            w.Dispatcher.BeginInvoke(new Action(() =>
                            {
                                try { Tray.Restore(); }
                                catch
                                {
                                    w.Show();
                                    w.Activate();
                                }
                            }));
                        }
                        catch { }
                    }
                }) { IsBackground = true, Name = "single-instance" };
                th.Start();
            }
            catch { }
        }

        /// <summary>通知已有实例：把界面显示出来。</summary>
        public static void WakeExisting()
        {
            try
            {
                using (var e = EventWaitHandle.OpenExisting(EventName)) e.Set();
            }
            catch { }
        }
    }
}
