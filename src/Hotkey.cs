using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace CommTool
{
    /// <summary>
    /// 全局「显示 / 隐藏」快捷键：注册到主窗口句柄，组合键形如 Ctrl+Alt+C。
    /// 按一次：窗口在前台就藏起来（进托盘），不在前台就叫到前面。
    /// </summary>
    static class Hotkey
    {
        const int WM_HOTKEY = 0x0312;
        const int Id = 0x434D;          // 'CM'

        const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002, MOD_SHIFT = 0x0004, MOD_WIN = 0x0008;

        [DllImport("user32.dll", SetLastError = true)]
        static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        static extern IntPtr GetForegroundWindow();

        static IntPtr _hwnd = IntPtr.Zero;
        static string _cur = "";
        static string _err;
        static DateTime _last = DateTime.MinValue;

        /// <summary>窗口句柄就绪后调用一次，顺便把配置里的快捷键注册上。</summary>
        public static void Attach(Window win)
        {
            _hwnd = new WindowInteropHelper(win).Handle;
            var src = HwndSource.FromHwnd(_hwnd);
            if (src != null) src.AddHook(WndProc);
            Apply(Cfg.S.Hotkey);
        }

        static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_HOTKEY && wParam.ToInt32() == Id)
            {
                // 按住不放会连发，限一下，免得窗口一闪一闪
                if ((DateTime.Now - _last).TotalMilliseconds > 400)
                {
                    _last = DateTime.Now;
                    Toggle();
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        /// <summary>设置 / 更换快捷键；返回错误信息，null 表示成功，空串表示清空不用。</summary>
        public static string Apply(string combo)
        {
            if (_hwnd == IntPtr.Zero) return null;      // 句柄还没好，Attach 时再注册
            UnregisterHotKey(_hwnd, Id);
            _cur = "";
            _err = null;

            if (string.IsNullOrEmpty(combo)) return null;

            uint mods, vk;
            if (!TryParse(combo, out mods, out vk)) { _err = "这个组合不认：" + combo; return _err; }
            if (mods == 0) { _err = "至少要带一个 Ctrl / Alt / Shift / Win"; return _err; }

            if (!RegisterHotKey(_hwnd, Id, mods, vk))
            {
                _err = "注册失败，可能被别的程序占用了，换一个组合";
                return _err;
            }
            _cur = combo;
            return null;
        }

        /// <summary>最近一次注册失败的原因（成功 / 未设置时为空）。</summary>
        public static string LastError { get { return _err; } }

        public static string Current { get { return _cur; } }

        // ---------------- 显示 / 隐藏 ----------------
        public static void Toggle()
        {
            var w = ShellWindow.Instance;
            if (w == null) return;

            // 窗口已经在前台（含刚点过它）就藏起来，否则叫到前面
            bool front = w.IsVisible && w.WindowState != WindowState.Minimized
                         && (w.IsActive || GetForegroundWindow() == _hwnd);
            if (front)
            {
                Tray.ShowTray(false);    // 保证托盘里有图标，能靠它找回
                w.Hide();
            }
            else
            {
                Tray.Restore();
            }
        }

        // ---------------- 组合键文本 ↔ 注册参数 ----------------
        static bool TryParse(string combo, out uint mods, out uint vk)
        {
            mods = 0; vk = 0;
            string[] parts = (combo ?? "").Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return false;

            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i].Trim();
                string lp = p.ToLowerInvariant();

                bool last = i == parts.Length - 1;
                if (lp == "ctrl" || lp == "control") { mods |= MOD_CONTROL; continue; }
                if (lp == "alt") { mods |= MOD_ALT; continue; }
                if (lp == "shift") { mods |= MOD_SHIFT; continue; }
                if (lp == "win" || lp == "windows") { mods |= MOD_WIN; continue; }

                if (!last) return false;              // 非修饰键只能出现在最后
                uint? v = Vk(p);
                if (v == null) return false;
                vk = v.Value;
            }
            return vk != 0;
        }

        static uint? Vk(string k)
        {
            if (k.Length == 1)
            {
                char c = char.ToUpperInvariant(k[0]);
                if (c >= 'A' && c <= 'Z') return (uint)c;
                if (c >= '0' && c <= '9') return (uint)c;
                if (c == '`') return 0xC0;
                if (c == '-') return 0xBD;
                if (c == '=') return 0xBB;
                if (c == '[') return 0xDB;
                if (c == ']') return 0xDD;
                if (c == ';') return 0xBA;
                if (c == '\'') return 0xDE;
                if (c == ',') return 0xBC;
                if (c == '.') return 0xBE;
                if (c == '/') return 0xBF;
                if (c == '\\') return 0xDC;
                return null;
            }

            if (k.Length >= 2 && (k[0] == 'F' || k[0] == 'f'))
            {
                int n;
                if (int.TryParse(k.Substring(1), out n) && n >= 1 && n <= 24)
                    return (uint)(0x70 + n - 1);
            }

            switch (k.ToLowerInvariant())
            {
                case "space": return 0x20;
                case "tab": return 0x09;
                case "enter": return 0x0D;
                case "back": case "backspace": return 0x08;
                case "delete": case "del": return 0x2E;
                case "insert": return 0x2D;
                case "home": return 0x24;
                case "end": return 0x23;
                case "pageup": return 0x21;
                case "pagedown": return 0x22;
                case "left": return 0x25;
                case "up": return 0x26;
                case "right": return 0x27;
                case "down": return 0x28;
            }
            return null;
        }
    }
}
