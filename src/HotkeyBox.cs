using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CommTool
{
    /// <summary>
    /// 快捷键录入框：点进去进入「等按键」状态，按下带修饰键的组合就记下来；
    /// Esc 取消、Backspace/Delete 清空。写法和 Hotkey 里解析的一致（Ctrl+Alt+C）。
    /// </summary>
    class HotkeyBox : TextBox
    {
        public event Action<string> Changed;

        string _combo;
        bool _cap;
        string _msg;          // 录入过程中的提示（"按下组合键…" / "要带 Ctrl…"）
        bool _warn;

        public string Combo { get { return _combo; } }

        public HotkeyBox(string combo)
        {
            _combo = combo ?? "";
            Style = Styles.Input(true);
            IsReadOnly = true;
            Width = 210;
            Cursor = Cursors.Hand;
            VerticalContentAlignment = VerticalAlignment.Center;
            ToolTip = "点进去按组合键（必须带 Ctrl / Alt / Shift / Win）；Esc 取消，Backspace 清空";
            ShowCombo();
        }

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            _cap = true;
            _msg = "按下组合键…";
            _warn = false;
            Render();
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            _cap = false;
            _msg = null;
            _warn = false;
            ShowCombo();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (!_cap) { base.OnPreviewKeyDown(e); return; }

            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;

            if (key == Key.Escape) { Keyboard.ClearFocus(); return; }
            if (key == Key.Back || key == Key.Delete) { SetCombo(""); Keyboard.ClearFocus(); return; }

            // 只按了修饰键，先给个反馈，等主键
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftAlt || key == Key.RightAlt
                || key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin)
            {
                _msg = Mods(Keyboard.Modifiers) + "…";
                _warn = false;
                Render();
                return;
            }

            ModifierKeys m = Keyboard.Modifiers;
            if ((m & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Shift | ModifierKeys.Windows)) == 0)
            {
                _msg = "要带 Ctrl / Alt / Shift";
                _warn = true;
                Render();
                return;
            }

            string name = KeyName(key);
            if (name == null)
            {
                _msg = "这个键不支持";
                _warn = true;
                Render();
                return;
            }

            SetCombo(Mods(m) + name);
            Keyboard.ClearFocus();
        }

        void SetCombo(string c)
        {
            _combo = c ?? "";
            if (Changed != null) Changed(_combo);
        }

        void ShowCombo()
        {
            _msg = string.IsNullOrEmpty(_combo) ? "点这里设置" : _combo;
            _warn = false;
            Render();
        }

        void Render()
        {
            Text = _msg ?? "";
            Ui.Res(this, Control.ForegroundProperty,
                   _warn ? Theme.KWarn : string.IsNullOrEmpty(_combo) && !_cap ? Theme.KMuted : Theme.KText);
        }

        static string Mods(ModifierKeys m)
        {
            string s = "";
            if ((m & ModifierKeys.Control) != 0) s += "Ctrl+";
            if ((m & ModifierKeys.Alt) != 0) s += "Alt+";
            if ((m & ModifierKeys.Shift) != 0) s += "Shift+";
            if ((m & ModifierKeys.Windows) != 0) s += "Win+";
            return s;
        }

        /// <summary>键名要和 Hotkey 的解析对得上。</summary>
        static string KeyName(Key k)
        {
            if (k >= Key.A && k <= Key.Z) return ((char)('A' + (k - Key.A))).ToString();
            if (k >= Key.D0 && k <= Key.D9) return ((char)('0' + (k - Key.D0))).ToString();
            if (k >= Key.NumPad0 && k <= Key.NumPad9) return ((char)('0' + (k - Key.NumPad0))).ToString();
            if (k >= Key.F1 && k <= Key.F24) return "F" + (k - Key.F1 + 1);

            switch (k)
            {
                case Key.Oem3: return "`";
                case Key.OemMinus: return "-";
                case Key.OemPlus: return "=";
                case Key.OemOpenBrackets: return "[";
                case Key.OemCloseBrackets: return "]";
                case Key.OemSemicolon: return ";";
                case Key.OemQuotes: return "'";
                case Key.OemComma: return ",";
                case Key.OemPeriod: return ".";
                case Key.OemQuestion: return "/";
                case Key.OemPipe: return "\\";
                case Key.Space: return "Space";
                case Key.Tab: return "Tab";
                case Key.Enter: return "Enter";
                case Key.Back: return "Back";
                case Key.Delete: return "Delete";
                case Key.Insert: return "Insert";
                case Key.Home: return "Home";
                case Key.End: return "End";
                case Key.PageUp: return "PageUp";
                case Key.PageDown: return "PageDown";
                case Key.Left: return "Left";
                case Key.Up: return "Up";
                case Key.Right: return "Right";
                case Key.Down: return "Down";
            }
            return null;
        }
    }
}
