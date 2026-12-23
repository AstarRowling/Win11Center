using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Win11Center
{
    internal sealed class HotkeyBox : TextBox
    {
        private HotkeyBinding _binding = new HotkeyBinding();
        private readonly HashSet<Keys> _pendingDownMods = new HashSet<Keys>();
        private readonly HashSet<Keys> _pendingChordMods = new HashSet<Keys>();
        private bool _pendingCommittedRegular;
        private bool _darkMode;

        public event EventHandler BindingChanged;

        public HotkeyBox()
        {
            ReadOnly = true;
            ShortcutsEnabled = false;
            TextAlign = HorizontalAlignment.Center;
            BackColor = SystemColors.Window;
            ForeColor = SystemColors.WindowText;
            Cursor = Cursors.Hand;
            UpdateDisplay();
        }

        public void SetDarkMode(bool darkMode)
        {
            _darkMode = darkMode;
            BackColor = Focused ? GetFocusedBackColor() : GetNormalBackColor();
            ForeColor = SystemInformation.HighContrast && Focused ? SystemColors.HighlightText :
                _darkMode ? Color.FromArgb(240, 240, 240) : SystemColors.WindowText;
            if (IsHandleCreated)
            {
                Invalidate(true);
            }
        }

        private Color GetNormalBackColor()
        {
            return _darkMode ? Color.FromArgb(45, 45, 45) : SystemColors.Window;
        }

        private Color GetFocusedBackColor()
        {
            if (SystemInformation.HighContrast) return SystemColors.Highlight;
            return _darkMode ? Color.FromArgb(38, 64, 88) : Color.FromArgb(232, 244, 253);
        }

        public HotkeyBinding Binding
        {
            get { return _binding.Clone(); }
            set
            {
                _binding = value != null ? value.Clone() : new HotkeyBinding();
                ResetPending();
                UpdateDisplay();
            }
        }

        public void ClearBinding()
        {
            _binding = new HotkeyBinding();
            ResetPending();
            UpdateDisplay();
            if (BindingChanged != null)
            {
                BindingChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            SetDarkMode(_darkMode);
            ResetPending();
            if (_binding.IsEmpty)
            {
                Text = "请按下按键或组合键...";
            }
            SelectionLength = 0;
            HideTextCaret();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            HideTextCaret();
        }

        private void HideTextCaret()
        {
            if (IsHandleCreated)
            {
                NativeMethods.HideCaret(Handle);
            }
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            SetDarkMode(_darkMode);
            ResetPending();
            UpdateDisplay();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return (keyData & Keys.KeyCode) != Keys.Tab ||
                (keyData & (Keys.Control | Keys.Alt)) != Keys.None || IsWinKeyDown();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            Keys keyCode = keyData & Keys.KeyCode;
            bool ctrl = (keyData & Keys.Control) != 0;
            bool alt = (keyData & Keys.Alt) != 0;
            bool shift = (keyData & Keys.Shift) != 0;
            bool win = IsWinKeyDown();

            if (keyCode == Keys.Escape && !ctrl && !alt && !shift && !win)
            {
                ResetPending();
                if (Parent != null)
                {
                    Parent.SelectNextControl(this, true, true, true, true);
                }
                return true;
            }

            if (keyCode == Keys.Tab && !ctrl && !alt && !win)
            {
                ResetPending();
                return base.ProcessCmdKey(ref msg, keyData);
            }

            if ((keyCode == Keys.Back || keyCode == Keys.Delete) && !ctrl && !alt && !shift && !win)
            {
                ClearBinding();
                return true;
            }

            Keys specificKey = DecodeSpecificKey(msg.WParam, msg.LParam);
            if (HotkeyBinding.IsSpecificModifierKey(specificKey))
            {
                if (_pendingDownMods.Count == 0)
                {
                    _pendingChordMods.Clear();
                    _pendingCommittedRegular = false;
                }
                _pendingDownMods.Add(specificKey);
                _pendingChordMods.Add(specificKey);
                ShowPendingModifierPreview();
                return true;
            }

            if (HotkeyBinding.IsModifierOnlyKey(keyCode))
            {
                return true;
            }

            uint mods = 0;
            if (ctrl) mods |= NativeMethods.MOD_CONTROL;
            if (alt) mods |= NativeMethods.MOD_ALT;
            if (shift) mods |= NativeMethods.MOD_SHIFT;
            if (win) mods |= NativeMethods.MOD_WIN;

            _pendingCommittedRegular = true;
            _pendingChordMods.Clear();

            if (keyCode == Keys.F12)
            {
                Text = HotkeyBinding.ReservedF12Message;
                return true;
            }
            if (!HotkeyBinding.IsRegularHotkeyKey(keyCode)) return true;

            if (mods == 0)
            {
                if (HotkeyBinding.IsStandaloneHotkeyKey(keyCode))
                {
                    CommitBinding(new HotkeyBinding(0, keyCode));
                    return true;
                }
                Text = "请搭配修饰键，或单按修饰键 / F1-F24（F12 除外）";
                return true;
            }

            CommitBinding(new HotkeyBinding(mods, keyCode));
            return true;
        }

        protected override void WndProc(ref Message m)
        {
            if (Focused && m.Msg == NativeMethods.WM_SYSCHAR)
            {
                return;
            }

            if (Focused && (m.Msg == NativeMethods.WM_KEYUP || m.Msg == NativeMethods.WM_SYSKEYUP))
            {
                Keys specificKey = DecodeSpecificKey(m.WParam, m.LParam);
                if (HotkeyBinding.IsSpecificModifierKey(specificKey))
                {
                    _pendingDownMods.Remove(specificKey);
                    PurgeReleasedPendingMods();

                    if (_pendingDownMods.Count == 0)
                    {
                        if (!_pendingCommittedRegular && _pendingChordMods.Count > 0)
                        {
                            if (_pendingChordMods.Count == 1)
                            {
                                Keys singleMod = Keys.None;
                                foreach (Keys k in _pendingChordMods)
                                {
                                    singleMod = k;
                                    break;
                                }
                                CommitBinding(new HotkeyBinding(0, singleMod));
                            }
                            else
                            {
                                uint mask = 0;
                                foreach (Keys k in _pendingChordMods)
                                {
                                    mask |= HotkeyBinding.ModifierFlagForKey(k);
                                }
                                if (HotkeyBinding.IsModifierChord(mask, _pendingChordMods.Count))
                                {
                                    CommitBinding(new HotkeyBinding(mask, Keys.None));
                                }
                                else
                                {
                                    Text = "同类左右修饰键不能同时用于修饰键组合。";
                                }
                            }
                        }

                        _pendingChordMods.Clear();
                        _pendingCommittedRegular = false;
                    }

                    if (m.Msg == NativeMethods.WM_SYSKEYUP)
                    {
                        return;
                    }
                }
            }

            base.WndProc(ref m);

            if (m.Msg == 0x0007 || m.Msg == 0x0201 || m.Msg == 0x000F) // WM_SETFOCUS, WM_LBUTTONDOWN, WM_PAINT
            {
                HideTextCaret();
            }

            if (_darkMode && (m.Msg == 0x0085 || m.Msg == 0x000F || m.Msg == 0x0007 || m.Msg == 0x0008))
            {
                DrawDarkBorder();
            }
        }

        private void DrawDarkBorder()
        {
            if (!IsHandleCreated)
            {
                return;
            }
            IntPtr hdc = NativeMethods.GetWindowDC(Handle);
            if (hdc == IntPtr.Zero)
            {
                return;
            }
            try
            {
                using (Graphics g = Graphics.FromHdc(hdc))
                {
                    Color border = Focused ? Color.FromArgb(76, 194, 255) : Color.FromArgb(80, 80, 80);
                    Color inner = Focused ? GetFocusedBackColor() : GetNormalBackColor();
                    using (Pen outerPen = new Pen(border, 1f))
                    using (Pen innerPen = new Pen(inner, 1f))
                    {
                        g.DrawRectangle(outerPen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
                        if (Width > 3 && Height > 3)
                        {
                            g.DrawRectangle(innerPen, 1, 1, Width - 3, Height - 3);
                        }
                    }
                }
            }
            finally
            {
                NativeMethods.ReleaseDC(Handle, hdc);
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.SuppressKeyPress = true;
            e.Handled = true;
        }

        private void CommitBinding(HotkeyBinding binding)
        {
            _binding = binding;
            UpdateDisplay();
            if (BindingChanged != null)
            {
                BindingChanged(this, EventArgs.Empty);
            }
        }

        private void ShowPendingModifierPreview()
        {
            if (_pendingChordMods.Count == 1)
            {
                Keys single = Keys.None;
                foreach (Keys k in _pendingChordMods)
                {
                    single = k;
                    break;
                }
                Text = new HotkeyBinding(0, single).ToDisplayString() + "（松开确认）";
            }
            else if (_pendingChordMods.Count >= 2)
            {
                uint mask = 0;
                foreach (Keys k in _pendingChordMods)
                {
                    mask |= HotkeyBinding.ModifierFlagForKey(k);
                }
                if (HotkeyBinding.CountModifierBits(mask) >= 2)
                {
                    Text = new HotkeyBinding(mask, Keys.None).ToDisplayString() + "（松开确认）";
                }
            }
        }

        private void PurgeReleasedPendingMods()
        {
            if (_pendingDownMods.Count == 0)
            {
                return;
            }
            List<Keys> released = null;
            foreach (Keys k in _pendingDownMods)
            {
                if ((NativeMethods.GetAsyncKeyState((int)k) & 0x8000) == 0)
                {
                    if (released == null) released = new List<Keys>();
                    released.Add(k);
                }
            }
            if (released != null)
            {
                for (int i = 0; i < released.Count; i++)
                {
                    _pendingDownMods.Remove(released[i]);
                }
            }
        }

        private void ResetPending()
        {
            _pendingDownMods.Clear();
            _pendingChordMods.Clear();
            _pendingCommittedRegular = false;
        }

        private static Keys DecodeSpecificKey(IntPtr wParam, IntPtr lParam)
        {
            int vk = wParam.ToInt32() & 0xFFFF;
            long lp = lParam.ToInt64();
            bool isExtended = (lp & 0x01000000L) != 0;

            if (vk == (int)Keys.ControlKey)
            {
                return isExtended ? Keys.RControlKey : Keys.LControlKey;
            }
            if (vk == (int)Keys.Menu)
            {
                return isExtended ? Keys.RMenu : Keys.LMenu;
            }
            if (vk == (int)Keys.ShiftKey)
            {
                uint scanCode = (uint)((lp >> 16) & 0xFF);
                uint mapped = NativeMethods.MapVirtualKey(scanCode, NativeMethods.MAPVK_VSC_TO_VK_EX);
                if (mapped == (uint)Keys.RShiftKey)
                {
                    return Keys.RShiftKey;
                }
                return Keys.LShiftKey;
            }
            if (vk == (int)Keys.LWin) return Keys.LWin;
            if (vk == (int)Keys.RWin) return Keys.RWin;

            return (Keys)vk;
        }

        private static bool IsWinKeyDown()
        {
            return (NativeMethods.GetAsyncKeyState((int)Keys.LWin) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState((int)Keys.RWin) & 0x8000) != 0;
        }

        private void UpdateDisplay()
        {
            Text = _binding.ToDisplayString();
        }
    }
}
