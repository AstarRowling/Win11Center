using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Win11Center
{
    internal sealed class SettingsForm : Form
    {
        private sealed class ThemedGroupBox : GroupBox
        {
            public bool DarkMode { get; set; }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (!DarkMode)
                {
                    base.OnPaint(e);
                    return;
                }

                e.Graphics.Clear(BackColor);
                Size textSize = TextRenderer.MeasureText(e.Graphics, Text, Font);
                int borderTop = Math.Max(6, textSize.Height / 2);
                Rectangle box = new Rectangle(0, borderTop, Math.Max(1, Width - 1), Math.Max(1, Height - borderTop - 1));

                using (Pen borderPen = new Pen(Color.FromArgb(72, 72, 72), 1f))
                {
                    e.Graphics.DrawRectangle(borderPen, box);
                }

                if (!string.IsNullOrEmpty(Text))
                {
                    Rectangle textRect = new Rectangle(10, 0, Math.Min(Width - 16, textSize.Width + 4), textSize.Height);
                    using (SolidBrush bgBrush = new SolidBrush(BackColor))
                    {
                        e.Graphics.FillRectangle(bgBrush, textRect);
                    }
                    TextRenderer.DrawText(e.Graphics, Text, Font, new Point(10, 0), ForeColor, BackColor);
                }
            }
        }

        private sealed class ThemedCheckBox : CheckBox
        {
            private bool _hovered;
            private bool _pressed;

            public bool DarkMode { get; set; }

            protected override void OnMouseEnter(EventArgs e)
            {
                base.OnMouseEnter(e);
                _hovered = true;
                if (DarkMode) Invalidate();
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                base.OnMouseLeave(e);
                _hovered = false;
                _pressed = false;
                if (DarkMode) Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs mevent)
            {
                base.OnMouseDown(mevent);
                if (mevent.Button == MouseButtons.Left)
                {
                    _pressed = true;
                    if (DarkMode) Invalidate();
                }
            }

            protected override void OnMouseUp(MouseEventArgs mevent)
            {
                base.OnMouseUp(mevent);
                if (_pressed)
                {
                    _pressed = false;
                    if (DarkMode) Invalidate();
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                if (!DarkMode)
                {
                    base.OnPaint(e);
                    return;
                }

                Graphics g = e.Graphics;
                g.Clear(BackColor);
                SmoothingMode prevSmooth = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;

                int boxSize = Math.Max(13, (int)Math.Round(Font.Height * 0.80));
                int boxTop = Math.Max(0, (Height - boxSize) / 2);
                Rectangle boxRect = new Rectangle(0, boxTop, boxSize, boxSize);

                bool isChecked = Checked;
                bool isEnabled = Enabled;

                Color fillColor;
                Color borderColor;
                if (isChecked)
                {
                    if (!isEnabled)
                    {
                        fillColor = Color.FromArgb(72, 72, 72);
                        borderColor = Color.FromArgb(88, 88, 88);
                    }
                    else if (_pressed)
                    {
                        fillColor = Color.FromArgb(62, 166, 224);
                        borderColor = fillColor;
                    }
                    else if (_hovered)
                    {
                        fillColor = Color.FromArgb(96, 206, 255);
                        borderColor = fillColor;
                    }
                    else
                    {
                        fillColor = Color.FromArgb(76, 194, 255);
                        borderColor = fillColor;
                    }
                }
                else
                {
                    if (!isEnabled)
                    {
                        fillColor = Color.FromArgb(38, 38, 38);
                        borderColor = Color.FromArgb(86, 86, 86);
                    }
                    else if (_pressed)
                    {
                        fillColor = Color.FromArgb(58, 58, 58);
                        borderColor = Color.FromArgb(165, 165, 165);
                    }
                    else if (_hovered)
                    {
                        fillColor = Color.FromArgb(52, 52, 52);
                        borderColor = Color.FromArgb(180, 180, 180);
                    }
                    else
                    {
                        fillColor = Color.FromArgb(40, 40, 40);
                        borderColor = Color.FromArgb(145, 145, 145);
                    }
                }

                using (GraphicsPath boxPath = CreateRoundedRectPath(boxRect, 3f))
                using (SolidBrush fillBrush = new SolidBrush(fillColor))
                using (Pen borderPen = new Pen(borderColor, 1f))
                {
                    g.FillPath(fillBrush, boxPath);
                    g.DrawPath(borderPen, boxPath);
                }

                if (isChecked)
                {
                    Color checkColor = isEnabled ? Color.FromArgb(20, 20, 20) : Color.FromArgb(135, 135, 135);
                    float u = boxSize / 14f;
                    using (Pen checkPen = new Pen(checkColor, Math.Max(1.6f, 1.8f * u)))
                    {
                        checkPen.StartCap = LineCap.Round;
                        checkPen.EndCap = LineCap.Round;
                        checkPen.LineJoin = LineJoin.Round;
                        g.DrawLines(checkPen, new PointF[]
                        {
                            new PointF(boxRect.Left + 3.2f * u, boxRect.Top + 7.2f * u),
                            new PointF(boxRect.Left + 5.8f * u, boxRect.Top + 10.0f * u),
                            new PointF(boxRect.Left + 10.8f * u, boxRect.Top + 4.2f * u)
                        });
                    }
                }

                g.SmoothingMode = prevSmooth;

                int textLeft = boxRect.Right + Math.Max(4, (int)Math.Round(Font.Height * 0.25));
                Rectangle textRect = new Rectangle(textLeft, 0, Math.Max(1, Width - textLeft), Height);
                Color textColor = isEnabled ? ForeColor : Color.FromArgb(130, 130, 130);
                TextRenderer.DrawText(
                    g,
                    Text,
                    Font,
                    textRect,
                    textColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);

                if (Focused && ShowFocusCues)
                {
                    Rectangle focusRect = new Rectangle(textLeft - 2, Math.Max(0, boxTop - 1), Math.Max(1, Width - textLeft + 1), Math.Min(Height, boxSize + 2));
                    ControlPaint.DrawFocusRectangle(g, focusRect, ForeColor, BackColor);
                }
            }

            public override Size GetPreferredSize(Size proposedSize)
            {
                Size s = base.GetPreferredSize(proposedSize);
                int boxSize = Math.Max(13, (int)Math.Round(Font.Height * 0.80));
                int gap = Math.Max(4, (int)Math.Round(Font.Height * 0.25));
                Size textSize = TextRenderer.MeasureText(
                    Text,
                    Font,
                    new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                int neededW = boxSize + gap + textSize.Width + 6;
                int neededH = Math.Max(boxSize + 2, textSize.Height + 2);
                return new Size(Math.Max(s.Width, neededW), Math.Max(s.Height, neededH));
            }

            private static GraphicsPath CreateRoundedRectPath(Rectangle r, float radius)
            {
                float d = radius * 2f;
                GraphicsPath path = new GraphicsPath();
                path.AddArc(r.Left, r.Top, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
        }

        private sealed class ThemedComboBox : ComboBox
        {
            private bool _darkMode;

            public bool DarkMode
            {
                get { return _darkMode; }
                set
                {
                    if (_darkMode == value)
                    {
                        return;
                    }
                    _darkMode = value;
                    DrawMode = _darkMode ? DrawMode.OwnerDrawFixed : DrawMode.Normal;
                    FlatStyle = _darkMode ? FlatStyle.Flat : FlatStyle.Standard;
                    if (IsHandleCreated)
                    {
                        Invalidate(true);
                    }
                }
            }

            protected override void OnDrawItem(DrawItemEventArgs e)
            {
                if (!_darkMode)
                {
                    base.OnDrawItem(e);
                    return;
                }

                bool isEditBox = (e.State & DrawItemState.ComboBoxEdit) != 0;
                bool isSelected = (e.State & DrawItemState.Selected) != 0 && !isEditBox;
                Color bg = isSelected ? Color.FromArgb(66, 66, 66) : Color.FromArgb(45, 45, 45);
                Color fg = Color.FromArgb(240, 240, 240);

                using (SolidBrush bgBrush = new SolidBrush(bg))
                {
                    e.Graphics.FillRectangle(bgBrush, e.Bounds);
                }

                if (e.Index >= 0 && e.Index < Items.Count)
                {
                    string text = GetItemText(Items[e.Index]);
                    Rectangle textRect = new Rectangle(
                        e.Bounds.X + 4,
                        e.Bounds.Y,
                        Math.Max(1, e.Bounds.Width - 6),
                        e.Bounds.Height);
                    TextRenderer.DrawText(
                        e.Graphics,
                        text,
                        Font,
                        textRect,
                        fg,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
                }
            }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (_darkMode && (m.Msg == 0x000F || m.Msg == 0x0085 || m.Msg == 0x0007 || m.Msg == 0x0008))
                {
                    DrawDarkChrome();
                }
            }

            private void DrawDarkChrome()
            {
                if (!IsHandleCreated)
                {
                    return;
                }
                using (Graphics g = Graphics.FromHwnd(Handle))
                {
                    Color bg = Color.FromArgb(45, 45, 45);
                    Color border = Focused ? Color.FromArgb(76, 194, 255) : Color.FromArgb(80, 80, 80);
                    Color arrowColor = Color.FromArgb(215, 215, 215);

                    int btnW = SystemInformation.VerticalScrollBarWidth;
                    Rectangle arrowBox = new Rectangle(Math.Max(1, Width - btnW - 1), 1, Math.Max(1, btnW), Math.Max(1, Height - 2));
                    using (SolidBrush bgBrush = new SolidBrush(bg))
                    {
                        g.FillRectangle(bgBrush, arrowBox);
                    }

                    // Cover any light inner border left by ComboBox
                    using (Pen innerPen = new Pen(bg, 1f))
                    {
                        g.DrawRectangle(innerPen, 1, 1, Math.Max(0, Width - 3), Math.Max(0, Height - 3));
                    }
                    using (Pen borderPen = new Pen(border, 1f))
                    {
                        g.DrawRectangle(borderPen, 0, 0, Math.Max(0, Width - 1), Math.Max(0, Height - 1));
                    }

                    // Draw subtle chevron arrow
                    SmoothingMode prev = g.SmoothingMode;
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    float cx = arrowBox.Left + arrowBox.Width / 2f;
                    float cy = arrowBox.Top + arrowBox.Height / 2f;
                    float sz = Math.Max(3.2f, Math.Min(arrowBox.Width, arrowBox.Height) * 0.20f);
                    using (Pen arrowPen = new Pen(arrowColor, 1.4f))
                    {
                        arrowPen.StartCap = LineCap.Round;
                        arrowPen.EndCap = LineCap.Round;
                        arrowPen.LineJoin = LineJoin.Round;
                        g.DrawLines(arrowPen, new PointF[]
                        {
                            new PointF(cx - sz, cy - sz * 0.45f),
                            new PointF(cx, cy + sz * 0.55f),
                            new PointF(cx + sz, cy - sz * 0.45f)
                        });
                    }
                    g.SmoothingMode = prev;
                }
            }
        }

        private sealed class ThemedTextBox : TextBox
        {
            public bool DarkMode { get; set; }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (DarkMode && (m.Msg == 0x0085 || m.Msg == 0x000F || m.Msg == 0x0007 || m.Msg == 0x0008))
                {
                    DrawControlDarkBorder(Handle, Width, Height, Focused ? Color.FromArgb(76, 194, 255) : Color.FromArgb(80, 80, 80), BackColor);
                }
            }
        }

        private sealed class ThemedListBox : ListBox
        {
            public bool DarkMode { get; set; }

            protected override void WndProc(ref Message m)
            {
                base.WndProc(ref m);
                if (DarkMode && (m.Msg == 0x0085 || m.Msg == 0x000F))
                {
                    DrawControlDarkBorder(Handle, Width, Height, Color.FromArgb(80, 80, 80), BackColor);
                }
            }
        }

        private static void DrawControlDarkBorder(IntPtr hwnd, int width, int height, Color borderColor, Color innerColor)
        {
            if (hwnd == IntPtr.Zero || width <= 1 || height <= 1)
            {
                return;
            }
            IntPtr hdc = NativeMethods.GetWindowDC(hwnd);
            if (hdc == IntPtr.Zero)
            {
                return;
            }
            try
            {
                using (Graphics g = Graphics.FromHdc(hdc))
                using (Pen outerPen = new Pen(borderColor, 1f))
                using (Pen innerPen = new Pen(innerColor, 1f))
                {
                    g.DrawRectangle(outerPen, 0, 0, width - 1, height - 1);
                    if (width > 3 && height > 3)
                    {
                        g.DrawRectangle(innerPen, 1, 1, width - 3, height - 3);
                    }
                }
            }
            finally
            {
                NativeMethods.ReleaseDC(hwnd, hdc);
            }
        }

        private readonly AppConfig _workingConfig;
        private readonly Func<AppConfig, string> _onApplyConfig;
        private readonly Action _onSuspendHotkeys;
        private readonly Action _onResumeHotkeys;
        private readonly Action _onCleanAndExit;
        private bool _isDarkMode;
        private bool _suppressResumeOnClose;
        private bool _subscribedThemeEvents;
        private ToolTip _toolTip;
        private Font _formFont;
        private Font _mutedSmallFont;

        private HotkeyBox _centerHotkeyBox;
        private CheckBox _chkAutoCenter;
        private CheckBox _chkAutoOnFocus;
        private CheckBox _chkAutoDialogs;
        private CheckBox _chkRestoreMax;
        private CheckBox _chkVisualBias;
        private ComboBox _cmbMonitorMode;
        private CheckBox _chkStartup;

        private ListBox _lstExcluded;
        private TextBox _txtProcessName;
        private Label _lblStatus;
        private Control _hoveredDisabledControl;
        private Form _activePicker;

        public SettingsForm(
            AppConfig currentConfig,
            Func<AppConfig, string> onApplyConfig,
            Action onSuspendHotkeys,
            Action onResumeHotkeys,
            Action onCleanAndExit)
        {
            _workingConfig = currentConfig.Clone();
            _onApplyConfig = onApplyConfig;
            _onSuspendHotkeys = onSuspendHotkeys;
            _onResumeHotkeys = onResumeHotkeys;
            _onCleanAndExit = onCleanAndExit;
            _isDarkMode = StartupManager.IsWindowsDarkMode();

            InitializeComponent();
            ApplyTheme(this, _isDarkMode);
            LoadValuesToUi();
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _subscribedThemeEvents = true;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeMethods.TrySetImmersiveDarkMode(Handle, _isDarkMode);
            ApplyNativeControlThemes(this, _isDarkMode);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyNativeControlThemes(this, _isDarkMode);
            // Do not auto-focus the hotkey input box on open so no cursor blinks unexpectedly
            ActiveControl = null;
            if (_onSuspendHotkeys != null)
            {
                _onSuspendHotkeys();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            if (!_suppressResumeOnClose && _onResumeHotkeys != null)
            {
                _onResumeHotkeys();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_subscribedThemeEvents)
                {
                    _subscribedThemeEvents = false;
                    SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                }
                if (_toolTip != null)
                {
                    _toolTip.Dispose();
                    _toolTip = null;
                }
            }
            base.Dispose(disposing);
            if (disposing)
            {
                if (_mutedSmallFont != null)
                {
                    _mutedSmallFont.Dispose();
                    _mutedSmallFont = null;
                }
                if (_formFont != null)
                {
                    _formFont.Dispose();
                    _formFont = null;
                }
            }
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General || IsDisposed)
            {
                return;
            }
            bool nowDark = StartupManager.IsWindowsDarkMode();
            if (nowDark == _isDarkMode)
            {
                return;
            }
            if (InvokeRequired)
            {
                try
                {
                    BeginInvoke(new Action(delegate { ApplyLiveThemeChange(nowDark); }));
                }
                catch
                {
                }
            }
            else
            {
                ApplyLiveThemeChange(nowDark);
            }
        }

        private void ApplyLiveThemeChange(bool dark)
        {
            if (IsDisposed)
            {
                return;
            }
            _isDarkMode = dark;
            if (IsHandleCreated)
            {
                NativeMethods.TrySetImmersiveDarkMode(Handle, dark);
            }
            ApplyTheme(this, dark);
            ApplyNativeControlThemes(this, dark);
            Invalidate(true);

            if (_activePicker != null && !_activePicker.IsDisposed)
            {
                if (_activePicker.IsHandleCreated)
                {
                    NativeMethods.TrySetImmersiveDarkMode(_activePicker.Handle, dark);
                }
                ApplyTheme(_activePicker, dark);
                ApplyNativeControlThemes(_activePicker, dark);
                _activePicker.Invalidate(true);
            }
        }

        private void InitializeComponent()
        {
            SuspendLayout();
            Text = "Win11Center 设置";
            _formFont = new Font("Segoe UI", 9.5f, FontStyle.Regular);
            Font = _formFont;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 604);
            BackColor = Color.FromArgb(249, 249, 249);
            Icon = IconFactory.CreateWindowIcon(_workingConfig.AutoCenterEnabled);

            _toolTip = new ToolTip();
            _toolTip.InitialDelay = 350;
            _toolTip.ReshowDelay = 120;
            _toolTip.AutoPopDelay = 20000;
            _toolTip.ShowAlways = true;
            _toolTip.OwnerDraw = true;
            _toolTip.Popup += OnToolTipPopup;
            _toolTip.Draw += OnToolTipDraw;

            int pad = 16;
            int fullW = ClientSize.Width - pad * 2;
            int rightBtnW = 136;
            int rightBtnX = fullW - 14 - rightBtnW;
            int y = 14;

            // --- Group 1: Hotkey ---
            ThemedGroupBox grpHotkeys = new ThemedGroupBox();
            grpHotkeys.Text = "全局快捷键（点击输入框录制）";
            grpHotkeys.Location = new Point(pad, y);
            grpHotkeys.Size = new Size(fullW, 66);
            Controls.Add(grpHotkeys);

            string centerHotkeyTip =
                "点击输入框后直接按下想要的按键即可录制，按 Backspace / Delete 清空，按 Esc 退出录制。\n" +
                "支持的快捷键类型：\n" +
                "• 单击修饰键（默认左 Ctrl，自动忽略长按、组合键及 Ctrl+鼠标/滚轮操作）\n" +
                "• 纯修饰键组合（如 Ctrl + Win）\n" +
                "• 常规组合键（如 Alt + G、Ctrl + Shift + C）\n" +
                "• 独立功能键（F1~F24、Pause、ScrollLock）";

            Label lblCenterHk = new Label();
            lblCenterHk.Text = "居中当前窗口：";
            lblCenterHk.AutoSize = true;
            lblCenterHk.Location = new Point(14, 30);
            grpHotkeys.Controls.Add(lblCenterHk);
            _toolTip.SetToolTip(lblCenterHk, centerHotkeyTip);

            _centerHotkeyBox = new HotkeyBox();
            _centerHotkeyBox.Location = new Point(145, 26);
            _centerHotkeyBox.Size = new Size(rightBtnX - 8 - 145, 25);
            grpHotkeys.Controls.Add(_centerHotkeyBox);
            _toolTip.SetToolTip(_centerHotkeyBox, centerHotkeyTip);

            Button btnResetCenterHk = new Button();
            btnResetCenterHk.Text = "恢复默认";
            btnResetCenterHk.Location = new Point(rightBtnX, 25);
            btnResetCenterHk.Size = new Size(rightBtnW, 27);
            btnResetCenterHk.Click += delegate
            {
                _centerHotkeyBox.Binding = AppConfig.CreateDefaultCenterHotkey();
            };
            grpHotkeys.Controls.Add(btnResetCenterHk);
            _toolTip.SetToolTip(btnResetCenterHk, "将居中快捷键恢复为默认的「左 Ctrl」（单击触发）。");

            y += grpHotkeys.Height + 10;

            // --- Group 2: Auto Center & Behavior ---
            ThemedGroupBox grpBehavior = new ThemedGroupBox();
            grpBehavior.Text = "自动居中与行为";
            grpBehavior.Location = new Point(pad, y);
            grpBehavior.Size = new Size(fullW, 266);
            Controls.Add(grpBehavior);

            _chkAutoCenter = new ThemedCheckBox();
            _chkAutoCenter.Text = "启用自动居中";
            _chkAutoCenter.AutoSize = true;
            _chkAutoCenter.Location = new Point(14, 26);
            _chkAutoCenter.CheckedChanged += delegate { UpdateAutoCenterControlsState(); };
            grpBehavior.Controls.Add(_chkAutoCenter);
            _toolTip.SetToolTip(
                _chkAutoCenter,
                "新打开的窗口首次显示时自动居中到目标显示器。\n" +
                "• 每个窗口仅自动居中一次，手动拖走后不会反复拉回；\n" +
                "• 若窗口打开后因加载内容而改变尺寸，会自动进行一次位置补正；\n" +
                "• 自动保护 Win11 贴靠分屏（Snap）、最大化与全屏窗口，不会误拉偏。");

            _chkAutoOnFocus = new ThemedCheckBox();
            _chkAutoOnFocus.Text = "切换或聚焦窗口时自动居中";
            _chkAutoOnFocus.AutoSize = true;
            _chkAutoOnFocus.Location = new Point(34, 54);
            grpBehavior.Controls.Add(_chkAutoOnFocus);
            _toolTip.SetToolTip(
                _chkAutoOnFocus,
                "每次通过点击任务栏、Alt + Tab 或鼠标点击切换到其他窗口时，自动将其居中。\n" +
                "• 按住鼠标左键拖动窗口标题栏时会自动避让并取消居中，不会打断拖动；\n" +
                "• 仅在「启用自动居中」开启时生效。");

            _chkAutoDialogs = new ThemedCheckBox();
            _chkAutoDialogs.Text = "自动居中软件弹窗对话框";
            _chkAutoDialogs.AutoSize = true;
            _chkAutoDialogs.Location = new Point(34, 82);
            grpBehavior.Controls.Add(_chkAutoDialogs);
            _toolTip.SetToolTip(
                _chkAutoDialogs,
                "自动居中模式下，是否同时处理软件附带的从属弹窗（如设置窗、另存为、确认框等）。\n" +
                "• 默认关闭，以避免部分软件的自定义悬浮面板或定位弹窗被拉偏；\n" +
                "• 文件资源管理器的复制/移动进度窗不受此项限制，始终参与自动居中；\n" +
                "• 仅在「启用自动居中」开启时生效。");

            _chkRestoreMax = new ThemedCheckBox();
            _chkRestoreMax.Text = "最大化窗口按快捷键时先还原再居中";
            _chkRestoreMax.AutoSize = true;
            _chkRestoreMax.Location = new Point(14, 110);
            grpBehavior.Controls.Add(_chkRestoreMax);
            _toolTip.SetToolTip(
                _chkRestoreMax,
                "控制当前窗口处于最大化状态时，手动按下居中快捷键的行为：\n" +
                "• 关闭（默认）：直接跳过最大化窗口，保持其最大化状态不变；\n" +
                "• 开启：先取消最大化（还原为普通窗口大小），再立刻居中到目标显示器。\n" +
                "注意：此项仅对手动快捷键生效，自动居中模式始终跳过最大化窗口。");

            _chkVisualBias = new ThemedCheckBox();
            _chkVisualBias.Text = "垂直位置略偏上（视觉重心）";
            _chkVisualBias.AutoSize = true;
            _chkVisualBias.Location = new Point(14, 138);
            grpBehavior.Controls.Add(_chkVisualBias);
            _toolTip.SetToolTip(
                _chkVisualBias,
                "调整窗口在屏幕垂直方向的居中比例：\n" +
                "• 关闭（默认）：严格几何居中，上下留白各占 50%；\n" +
                "• 开启：按视觉重心略微上移（顶部留白 42%、底部留白 58%），适合大屏或带鱼屏。");

            string monitorModeTip =
                "决定将窗口居中到哪块屏幕的工作区（已自动排除任务栏区域）：\n" +
                "• 窗口当前所在的显示器：在窗口原本所在的屏幕上就地居中；\n" +
                "• 始终居中到主显示器：将任意屏幕上的窗口都拉回主显示器居中；\n" +
                "• 鼠标指针所在的显示器：居中到当前鼠标光标所在的屏幕，适合多屏快速归位。\n" +
                "跨不同缩放比例（DPI）的显示器移动时会自动进行二次位置校准。";

            Label lblMon = new Label();
            lblMon.Text = "目标显示器：";
            lblMon.AutoSize = true;
            lblMon.Location = new Point(14, 171);
            grpBehavior.Controls.Add(lblMon);
            _toolTip.SetToolTip(lblMon, monitorModeTip);

            _cmbMonitorMode = new ThemedComboBox();
            _cmbMonitorMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbMonitorMode.Location = new Point(124, 167);
            _cmbMonitorMode.Size = new Size(210, 25);
            _cmbMonitorMode.Items.Add("窗口当前所在的显示器");
            _cmbMonitorMode.Items.Add("始终居中到主显示器");
            _cmbMonitorMode.Items.Add("鼠标指针所在的显示器");
            grpBehavior.Controls.Add(_cmbMonitorMode);
            _toolTip.SetToolTip(_cmbMonitorMode, monitorModeTip);

            _chkStartup = new ThemedCheckBox();
            _chkStartup.Text = "开机自动启动";
            _chkStartup.AutoSize = true;
            _chkStartup.Location = new Point(356, 170);
            grpBehavior.Controls.Add(_chkStartup);
            _toolTip.SetToolTip(
                _chkStartup,
                "随 Windows 登录自动在后台静默启动：\n" +
                "• 管理员权限下开启：创建系统计划任务，开机免 UAC 弹窗直接以管理员身份启动；\n" +
                "• 普通权限下开启：写入当前用户注册表启动项（HKCU\\...\\Run）。\n" +
                "移动 Win11Center.exe 位置后重新运行，会自动同步更新自启路径。");

            Label lblBuiltInBlock = new Label();
            lblBuiltInBlock.Text =
                "已内置屏蔽：任务栏、开始菜单、通知与托盘弹窗等系统界面、全屏应用及自动分屏。\n" +
                "提示：将鼠标悬停在任意选项或此处，可查看详细说明。";
            lblBuiltInBlock.ForeColor = Color.FromArgb(95, 95, 95);
            lblBuiltInBlock.Tag = "muted";
            _mutedSmallFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            lblBuiltInBlock.Font = _mutedSmallFont;
            lblBuiltInBlock.Location = new Point(14, 202);
            lblBuiltInBlock.Size = new Size(fullW - 28, 56);
            grpBehavior.Controls.Add(lblBuiltInBlock);
            _toolTip.SetToolTip(
                lblBuiltInBlock,
                "以下窗口已被内置规则自动屏蔽，不会被误居中：\n" +
                "• 系统壳层界面：任务栏、桌面、开始菜单、搜索栏、通知中心、快捷设置、\n" +
                "  托盘隐藏图标折叠窗、小组件、输入法/表情/剪贴板、截图工具栏等；\n" +
                "• explorer.exe 白名单：仅放行文件资源管理器窗口与复制/移动进度窗；\n" +
                "• 常见悬浮启动器：PowerToys Run / Command Palette、Flow Launcher、uTools、Listary、Wox；\n" +
                "• 特殊状态窗口：最小化窗口、最大化窗口（除非上方开启手动还原）、\n" +
                "  自动模式下的 Win11 贴靠分屏窗口、全屏游戏/视频、右键菜单与无边框小浮层。");

            // Allow tooltips to display even when auto-center sub-options are disabled
            grpBehavior.MouseMove += delegate(object sender, MouseEventArgs me)
            {
                if (_toolTip == null)
                {
                    return;
                }
                Control child = grpBehavior.GetChildAtPoint(me.Location, GetChildAtPointSkip.Invisible);
                if (child != null && !child.Enabled)
                {
                    if (_hoveredDisabledControl != child)
                    {
                        _hoveredDisabledControl = child;
                        string tip = _toolTip.GetToolTip(child);
                        if (!string.IsNullOrEmpty(tip))
                        {
                            _toolTip.Show(tip, grpBehavior, me.X + 16, me.Y + 18, 20000);
                        }
                    }
                }
                else if (_hoveredDisabledControl != null)
                {
                    _hoveredDisabledControl = null;
                    _toolTip.Hide(grpBehavior);
                }
            };
            grpBehavior.MouseLeave += delegate
            {
                if (_hoveredDisabledControl != null)
                {
                    _hoveredDisabledControl = null;
                    if (_toolTip != null)
                    {
                        _toolTip.Hide(grpBehavior);
                    }
                }
            };

            y += grpBehavior.Height + 10;

            // --- Group 3: Excluded Processes ---
            ThemedGroupBox grpExclude = new ThemedGroupBox();
            grpExclude.Text = "自定义排除进程（如 WeChat）";
            grpExclude.Location = new Point(pad, y);
            grpExclude.Size = new Size(fullW, 148);
            Controls.Add(grpExclude);

            _lstExcluded = new ThemedListBox();
            _lstExcluded.Location = new Point(14, 24);
            _lstExcluded.Size = new Size(rightBtnX - 8 - 14, 76);
            _lstExcluded.SelectionMode = SelectionMode.MultiExtended;
            _lstExcluded.KeyDown += OnExcludedListKeyDown;
            grpExclude.Controls.Add(_lstExcluded);
            _toolTip.SetToolTip(
                _lstExcluded,
                "列表中的进程将完全跳过自动居中与手动快捷键居中。\n" +
                "• 支持 Ctrl / Shift 多选；\n" +
                "• 按 Delete 或 Backspace 键可快速移除选中项。");

            Button btnPickWindow = new Button();
            btnPickWindow.Text = "从运行窗口选择";
            btnPickWindow.Location = new Point(rightBtnX, 24);
            btnPickWindow.Size = new Size(rightBtnW, 30);
            btnPickWindow.Click += OnPickRunningProcess;
            grpExclude.Controls.Add(btnPickWindow);
            _toolTip.SetToolTip(btnPickWindow, "扫描当前运行中的可居中应用窗口，支持搜索过滤与 Ctrl/Shift 多选，快速加入排除名单。");

            Button btnRemoveExclude = new Button();
            btnRemoveExclude.Text = "移除选中";
            btnRemoveExclude.Location = new Point(rightBtnX, 62);
            btnRemoveExclude.Size = new Size(rightBtnW, 30);
            btnRemoveExclude.Click += OnRemoveExcludedProcess;
            grpExclude.Controls.Add(btnRemoveExclude);
            _toolTip.SetToolTip(btnRemoveExclude, "将左侧列表中当前选中的进程移出排除名单（也可直接按 Delete 键）。");

            _txtProcessName = new ThemedTextBox();
            _txtProcessName.Location = new Point(14, 110);
            _txtProcessName.Size = new Size(rightBtnX - 8 - 14, 25);
            grpExclude.Controls.Add(_txtProcessName);
            _toolTip.SetToolTip(
                _txtProcessName,
                "输入要排除的进程名（不区分大小写，可省略 .exe 后缀，如 WeChat）。\n" +
                "支持用逗号或分号一次输入多个进程名，按回车可直接添加。");

            Button btnAddExclude = new Button();
            btnAddExclude.Text = "添加进程";
            btnAddExclude.Location = new Point(rightBtnX, 109);
            btnAddExclude.Size = new Size(rightBtnW, 27);
            btnAddExclude.Click += OnAddExcludedProcess;
            grpExclude.Controls.Add(btnAddExclude);
            _toolTip.SetToolTip(btnAddExclude, "将左侧输入框中的进程名添加到排除列表（在输入框内直接按回车同样有效）。");

            y += grpExclude.Height + 10;

            // --- Footer Status + Action Buttons ---
            bool elevated = StartupManager.IsElevated();
            _lblStatus = new Label();
            _lblStatus.AutoSize = true;
            _lblStatus.ForeColor = Color.FromArgb(80, 80, 80);
            _lblStatus.Tag = "muted";
            _lblStatus.Location = new Point(pad, y + 2);
            _lblStatus.Text = elevated
                ? "当前权限：管理员（可居中高权限窗口）"
                : "当前权限：普通权限（无法居中管理员窗口）";
            Controls.Add(_lblStatus);
            _toolTip.SetToolTip(
                _lblStatus,
                elevated
                    ? "当前以管理员权限运行，可以居中任务管理器、设备管理器、管理员终端等高权限窗口，\n且开启「开机自动启动」时会创建免 UAC 计划任务。"
                    : "受 Windows UIPI 安全机制限制，普通权限下无法移动以管理员身份运行的窗口（如任务管理器）。\n如需支持，可点击下方「以管理员身份重启」进行提权。");

            y += 28;

            int leftBtnX = pad;
            Button btnTestCenter = new Button();
            btnTestCenter.Text = "测试居中本窗口";
            btnTestCenter.Location = new Point(leftBtnX, y);
            btnTestCenter.Size = new Size(118, 32);
            btnTestCenter.Click += OnTestCenterSelf;
            Controls.Add(btnTestCenter);
            _toolTip.SetToolTip(btnTestCenter, "立即按当前界面上的配置（无需先保存）对本设置窗口执行一次视觉居中，用于预览效果。");
            leftBtnX += 118 + 6;

            if (!elevated)
            {
                Button btnElevate = new Button();
                btnElevate.Text = "以管理员身份重启";
                btnElevate.Location = new Point(leftBtnX, y);
                btnElevate.Size = new Size(128, 32);
                btnElevate.Click += OnRestartElevated;
                Controls.Add(btnElevate);
                _toolTip.SetToolTip(btnElevate, "通过 UAC 提权以管理员身份重启 Win11Center，以支持居中任务管理器等高权限窗口，\n并支持免 UAC 计划任务开机自启。");
                leftBtnX += 128 + 6;
            }

            Button btnClean = new Button();
            btnClean.Text = "清理痕迹";
            btnClean.ForeColor = Color.FromArgb(180, 45, 45);
            btnClean.Tag = "danger";
            btnClean.Location = new Point(leftBtnX, y);
            btnClean.Size = new Size(78, 32);
            btnClean.Click += OnCleanAndExitClick;
            Controls.Add(btnClean);
            _toolTip.SetToolTip(btnClean, "删除注册表配置项（HKCU\\Software\\Win11Center）、取消开机自启并退出程序；\n退出后直接删除 Win11Center.exe 即可彻底卸载，不留残留。");

            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(ClientSize.Width - pad - 68, y);
            btnCancel.Size = new Size(68, 32);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnCancel);
            _toolTip.SetToolTip(btnCancel, "放弃本次未保存的修改并关闭设置窗口（快捷键将恢复为修改前的绑定）。");

            Button btnSave = new Button();
            btnSave.Text = "保存并应用";
            btnSave.Location = new Point(btnCancel.Left - 6 - 92, y);
            btnSave.Size = new Size(92, 32);
            btnSave.Click += OnSaveClick;
            Controls.Add(btnSave);
            _toolTip.SetToolTip(btnSave, "立即生效并保存所有设置到当前用户注册表（不生成磁盘配置文件），随后关闭设置窗口。");

            AcceptButton = btnSave;
            CancelButton = btnCancel;
            // Set AutoScaleMode after all 96-DPI positions and sizes are computed to prevent compounding scale factors
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ResumeLayout(false);
            PerformLayout();
        }

        private void LoadValuesToUi()
        {
            _centerHotkeyBox.Binding = _workingConfig.CenterHotkey;
            _chkAutoCenter.Checked = _workingConfig.AutoCenterEnabled;
            _chkAutoOnFocus.Checked = _workingConfig.AutoCenterOnFocus;
            _chkAutoDialogs.Checked = _workingConfig.AutoCenterDialogs;
            _chkRestoreMax.Checked = _workingConfig.RestoreMaximizedOnManual;
            _chkVisualBias.Checked = _workingConfig.VisualCenterBias;
            _cmbMonitorMode.SelectedIndex = (int)_workingConfig.MonitorMode;
            _chkStartup.Checked = StartupManager.IsStartupEnabled();

            _lstExcluded.Items.Clear();
            for (int i = 0; i < _workingConfig.ExcludedProcesses.Count; i++)
            {
                _lstExcluded.Items.Add(_workingConfig.ExcludedProcesses[i]);
            }

            UpdateAutoCenterControlsState();
        }

        private void UpdateAutoCenterControlsState()
        {
            bool enabled = _chkAutoCenter.Checked;
            _chkAutoOnFocus.Enabled = enabled;
            _chkAutoDialogs.Enabled = enabled;
            if (enabled)
            {
                _hoveredDisabledControl = null;
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_txtProcessName != null && _txtProcessName.Focused && keyData == Keys.Return)
            {
                OnAddExcludedProcess(this, EventArgs.Empty);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void OnExcludedListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete || e.KeyCode == Keys.Back)
            {
                OnRemoveExcludedProcess(this, EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void AddExcludedProcessName(string rawName)
        {
            string name = AppConfig.NormalizeProcessName(rawName);
            if (name.Length > 0 && !AppConfig.ContainsIgnoreCase(_workingConfig.ExcludedProcesses, name))
            {
                _workingConfig.ExcludedProcesses.Add(name);
                _lstExcluded.Items.Add(name);
            }
        }

        private void OnAddExcludedProcess(object sender, EventArgs e)
        {
            string text = _txtProcessName.Text;
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            string[] items = text.Split(new char[] { ',', '，', ';', '；' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < items.Length; i++)
            {
                AddExcludedProcessName(items[i]);
            }
            _txtProcessName.Clear();
        }

        private void OnRemoveExcludedProcess(object sender, EventArgs e)
        {
            if (_lstExcluded.SelectedIndices.Count == 0)
            {
                return;
            }

            List<int> indices = new List<int>();
            for (int i = 0; i < _lstExcluded.SelectedIndices.Count; i++)
            {
                indices.Add(_lstExcluded.SelectedIndices[i]);
            }
            indices.Sort();

            for (int idx = indices.Count - 1; idx >= 0; idx--)
            {
                int removeAt = indices[idx];
                string selected = _lstExcluded.Items[removeAt] as string;
                _lstExcluded.Items.RemoveAt(removeAt);
                if (!string.IsNullOrEmpty(selected))
                {
                    for (int i = _workingConfig.ExcludedProcesses.Count - 1; i >= 0; i--)
                    {
                        if (string.Equals(_workingConfig.ExcludedProcesses[i], selected, StringComparison.OrdinalIgnoreCase))
                        {
                            _workingConfig.ExcludedProcesses.RemoveAt(i);
                        }
                    }
                }
            }
        }

        private void OnPickRunningProcess(object sender, EventArgs e)
        {
            List<string> candidates = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint selfPid = (uint)Process.GetCurrentProcess().Id;

            NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (!NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsWindowCloaked(hWnd))
                {
                    return true;
                }
                uint pid;
                NativeMethods.GetWindowThreadProcessId(hWnd, out pid);
                if (pid == selfPid)
                {
                    return true;
                }
                string proc = AppConfig.NormalizeProcessName(NativeMethods.GetProcessNameFromWindow(hWnd));
                string title = NativeMethods.GetWindowTitleText(hWnd);
                if (proc.Length > 0 && title.Length > 0 && !seen.Contains(proc))
                {
                    // Skip system shell processes and already-excluded processes
                    FilterDecision idCheck = WindowFilter.EvaluateIdentity(
                        proc,
                        NativeMethods.GetClassNameText(hWnd),
                        false,
                        _workingConfig.ExcludedProcesses);
                    if (idCheck.Allowed)
                    {
                        seen.Add(proc);
                        candidates.Add(proc + "  (" + title + ")");
                    }
                }
                return true;
            }, IntPtr.Zero);

            candidates.Sort(StringComparer.OrdinalIgnoreCase);

            if (candidates.Count == 0)
            {
                MessageBox.Show(this, "未找到可添加的新窗口进程（或均已在排除列表中）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using (Form picker = new Form())
            {
                picker.SuspendLayout();
                picker.Text = "选择要排除的窗口进程（支持 Ctrl / Shift 多选）";
                picker.Font = Font;
                picker.FormBorderStyle = FormBorderStyle.FixedDialog;
                picker.StartPosition = FormStartPosition.CenterParent;
                picker.MaximizeBox = false;
                picker.MinimizeBox = false;
                picker.ClientSize = new Size(440, 360);

                Label lblSearch = new Label();
                lblSearch.Text = "搜索过滤：";
                lblSearch.AutoSize = true;
                lblSearch.Location = new Point(12, 15);
                picker.Controls.Add(lblSearch);

                TextBox txtSearch = new ThemedTextBox();
                txtSearch.Location = new Point(88, 12);
                txtSearch.Size = new Size(340, 25);
                picker.Controls.Add(txtSearch);

                ListBox lb = new ThemedListBox();
                lb.Location = new Point(12, 44);
                lb.Size = new Size(416, 260);
                lb.SelectionMode = SelectionMode.MultiExtended;
                for (int i = 0; i < candidates.Count; i++)
                {
                    lb.Items.Add(candidates[i]);
                }
                picker.Controls.Add(lb);

                txtSearch.TextChanged += delegate
                {
                    string query = txtSearch.Text != null ? txtSearch.Text.Trim() : string.Empty;
                    lb.BeginUpdate();
                    lb.Items.Clear();
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (query.Length == 0 || candidates[i].IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            lb.Items.Add(candidates[i]);
                        }
                    }
                    lb.EndUpdate();
                };

                Button okBtn = new Button();
                okBtn.Text = "添加";
                okBtn.DialogResult = DialogResult.OK;
                okBtn.Location = new Point(256, 316);
                okBtn.Size = new Size(80, 30);
                picker.Controls.Add(okBtn);

                Button cancelBtn = new Button();
                cancelBtn.Text = "取消";
                cancelBtn.DialogResult = DialogResult.Cancel;
                cancelBtn.Location = new Point(348, 316);
                cancelBtn.Size = new Size(80, 30);
                picker.Controls.Add(cancelBtn);

                picker.AcceptButton = okBtn;
                picker.CancelButton = cancelBtn;
                picker.AutoScaleDimensions = new SizeF(96F, 96F);
                picker.AutoScaleMode = AutoScaleMode.Dpi;
                picker.ResumeLayout(false);
                picker.PerformLayout();
                ApplyTheme(picker, _isDarkMode);
                picker.HandleCreated += delegate
                {
                    NativeMethods.TrySetImmersiveDarkMode(picker.Handle, _isDarkMode);
                };
                picker.Shown += delegate
                {
                    ApplyNativeControlThemes(picker, _isDarkMode);
                };

                lb.DoubleClick += delegate
                {
                    if (lb.SelectedIndex >= 0)
                    {
                        picker.DialogResult = DialogResult.OK;
                        picker.Close();
                    }
                };

                _activePicker = picker;
                try
                {
                    if (picker.ShowDialog(this) == DialogResult.OK && lb.SelectedItems.Count > 0)
                    {
                        for (int i = 0; i < lb.SelectedItems.Count; i++)
                        {
                            string item = lb.SelectedItems[i].ToString();
                            int sep = item.IndexOf("  (");
                            string procName = sep > 0 ? item.Substring(0, sep) : item;
                            AddExcludedProcessName(procName);
                        }
                    }
                }
                finally
                {
                    _activePicker = null;
                }
            }
        }

        private void OnTestCenterSelf(object sender, EventArgs e)
        {
            AppConfig previewCfg = CollectUiConfig();
            CenterResult res = WindowCenterEngine.CenterWindow(Handle, previewCfg, false);
            if (res.Succeeded)
            {
                _lblStatus.Text = "自测成功：已精准视觉居中至 (" + res.TargetX + ", " + res.TargetY + ")";
            }
            else
            {
                _lblStatus.Text = "自测跳过/失败：" + res.Message;
            }
        }

        private void OnRestartElevated(object sender, EventArgs e)
        {
            if (StartupManager.RestartAsAdministrator())
            {
                _suppressResumeOnClose = true;
                Application.Exit();
            }
        }

        private void OnCleanAndExitClick(object sender, EventArgs e)
        {
            DialogResult dr = MessageBox.Show(
                this,
                "将删除本程序的所有注册表配置项、取消开机自启，并清理可能存在的旧版配置文件，然后退出程序。\n\n退出后直接删除 Win11Center.exe 即可彻底卸载，不留任何残留。\n\n确定要清理并退出吗？",
                "清理配置与痕迹",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2);

            if (dr != DialogResult.Yes)
            {
                return;
            }

            string err;
            AppConfig.CleanAllTraces(out err);
            if (!string.IsNullOrEmpty(err))
            {
                MessageBox.Show(this, err, "清理提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            _suppressResumeOnClose = true;
            DialogResult = DialogResult.Abort;
            Close();

            if (_onCleanAndExit != null)
            {
                _onCleanAndExit();
            }
        }

        private AppConfig CollectUiConfig()
        {
            AppConfig cfg = _workingConfig.Clone();
            cfg.CenterHotkey = _centerHotkeyBox.Binding;
            cfg.AutoCenterEnabled = _chkAutoCenter.Checked;
            cfg.AutoCenterOnFocus = _chkAutoOnFocus.Checked;
            cfg.AutoCenterDialogs = _chkAutoDialogs.Checked;
            cfg.RestoreMaximizedOnManual = _chkRestoreMax.Checked;
            cfg.VisualCenterBias = _chkVisualBias.Checked;
            cfg.MonitorMode = (TargetMonitorMode)Math.Max(0, _cmbMonitorMode.SelectedIndex);
            return cfg;
        }

        private void OnSaveClick(object sender, EventArgs e)
        {
            AppConfig newCfg = CollectUiConfig();

            string startupErr;
            if (!StartupManager.SetStartupEnabled(_chkStartup.Checked, out startupErr))
            {
                MessageBox.Show(this, "更新开机自启失败：" + startupErr, "错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            if (_onApplyConfig != null)
            {
                string err = _onApplyConfig(newCfg);
                if (!string.IsNullOrEmpty(err))
                {
                    MessageBox.Show(this, err, "快捷键冲突或配置警告", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
            }

            _suppressResumeOnClose = true;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void OnToolTipPopup(object sender, PopupEventArgs e)
        {
            if (_toolTip == null || e.AssociatedControl == null)
            {
                return;
            }
            string text = _toolTip.GetToolTip(e.AssociatedControl);
            if (string.IsNullOrEmpty(text) && _hoveredDisabledControl != null)
            {
                text = _toolTip.GetToolTip(_hoveredDisabledControl);
            }
            if (string.IsNullOrEmpty(text))
            {
                return;
            }
            Font tipFont = _formFont ?? Font;
            Size textSize = TextRenderer.MeasureText(
                text,
                tipFont,
                new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top);
            e.ToolTipSize = new Size(textSize.Width + 18, textSize.Height + 12);
        }

        private void OnToolTipDraw(object sender, DrawToolTipEventArgs e)
        {
            Color bg = _isDarkMode ? Color.FromArgb(43, 43, 43) : Color.FromArgb(255, 255, 255);
            Color border = _isDarkMode ? Color.FromArgb(84, 84, 84) : Color.FromArgb(204, 204, 204);
            Color fg = _isDarkMode ? Color.FromArgb(240, 240, 240) : Color.FromArgb(30, 30, 30);

            using (SolidBrush bgBrush = new SolidBrush(bg))
            {
                e.Graphics.FillRectangle(bgBrush, e.Bounds);
            }
            Rectangle borderRect = new Rectangle(
                e.Bounds.X,
                e.Bounds.Y,
                Math.Max(0, e.Bounds.Width - 1),
                Math.Max(0, e.Bounds.Height - 1));
            using (Pen borderPen = new Pen(border, 1f))
            {
                e.Graphics.DrawRectangle(borderPen, borderRect);
            }

            Font tipFont = _formFont ?? Font;
            Rectangle textRect = new Rectangle(
                e.Bounds.X + 9,
                e.Bounds.Y + 6,
                Math.Max(1, e.Bounds.Width - 18),
                Math.Max(1, e.Bounds.Height - 12));
            TextRenderer.DrawText(
                e.Graphics,
                e.ToolTipText,
                tipFont,
                textRect,
                fg,
                TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top);
        }

        private static void ApplyNativeControlThemes(Control root, bool darkMode)
        {
            if (root == null)
            {
                return;
            }
            foreach (Control child in root.Controls)
            {
                if (child is ListBox || child is TextBox)
                {
                    if (child.IsHandleCreated)
                    {
                        NativeMethods.TrySetDarkControlTheme(child.Handle, darkMode);
                    }
                }
                if (child.HasChildren)
                {
                    ApplyNativeControlThemes(child, darkMode);
                }
            }
        }

        private static void ApplyTheme(Control root, bool darkMode)
        {
            if (root == null)
            {
                return;
            }

            Color bgMain = darkMode ? Color.FromArgb(32, 32, 32) : Color.FromArgb(249, 249, 249);
            Color bgInput = darkMode ? Color.FromArgb(45, 45, 45) : SystemColors.Window;
            Color bgButton = darkMode ? Color.FromArgb(52, 52, 52) : SystemColors.Control;
            Color bgButtonHover = darkMode ? Color.FromArgb(66, 66, 66) : SystemColors.ControlLight;
            Color bgButtonDown = darkMode ? Color.FromArgb(42, 42, 42) : SystemColors.ControlDark;
            Color borderSubtle = darkMode ? Color.FromArgb(80, 80, 80) : Color.FromArgb(190, 190, 190);
            Color fgMain = darkMode ? Color.FromArgb(240, 240, 240) : SystemColors.ControlText;
            Color fgInput = darkMode ? Color.FromArgb(240, 240, 240) : SystemColors.WindowText;
            Color fgMuted = darkMode ? Color.FromArgb(170, 170, 170) : Color.FromArgb(90, 90, 90);
            Color fgDanger = darkMode ? Color.FromArgb(255, 120, 120) : Color.FromArgb(180, 45, 45);

            ThemedGroupBox tgb = root as ThemedGroupBox;
            if (tgb != null)
            {
                tgb.DarkMode = darkMode;
                tgb.BackColor = bgMain;
                tgb.ForeColor = fgMain;
            }
            else if (root is Form || root is GroupBox)
            {
                root.BackColor = bgMain;
                root.ForeColor = fgMain;
            }

            foreach (Control child in root.Controls)
            {
                string tag = child.Tag as string;

                HotkeyBox hb = child as HotkeyBox;
                if (hb != null)
                {
                    hb.SetDarkMode(darkMode);
                    continue;
                }

                Button btn = child as Button;
                if (btn != null)
                {
                    if (darkMode)
                    {
                        btn.FlatStyle = FlatStyle.Flat;
                        btn.FlatAppearance.BorderColor = borderSubtle;
                        btn.FlatAppearance.MouseOverBackColor = bgButtonHover;
                        btn.FlatAppearance.MouseDownBackColor = bgButtonDown;
                        btn.BackColor = bgButton;
                    }
                    else
                    {
                        btn.FlatStyle = FlatStyle.Standard;
                        btn.UseVisualStyleBackColor = true;
                    }
                    btn.ForeColor = string.Equals(tag, "danger", StringComparison.Ordinal) ? fgDanger : fgMain;
                    continue;
                }

                ThemedTextBox ttb = child as ThemedTextBox;
                if (ttb != null)
                {
                    ttb.DarkMode = darkMode;
                    ttb.BackColor = bgInput;
                    ttb.ForeColor = fgInput;
                    continue;
                }

                ThemedListBox tlb = child as ThemedListBox;
                if (tlb != null)
                {
                    tlb.DarkMode = darkMode;
                    tlb.BackColor = bgInput;
                    tlb.ForeColor = fgInput;
                    continue;
                }

                if (child is TextBox || child is ListBox)
                {
                    child.BackColor = bgInput;
                    child.ForeColor = fgInput;
                    continue;
                }

                ThemedComboBox tcmb = child as ThemedComboBox;
                if (tcmb != null)
                {
                    tcmb.DarkMode = darkMode;
                    tcmb.BackColor = bgInput;
                    tcmb.ForeColor = fgInput;
                    continue;
                }

                ComboBox cmb = child as ComboBox;
                if (cmb != null)
                {
                    cmb.FlatStyle = darkMode ? FlatStyle.Flat : FlatStyle.Standard;
                    cmb.BackColor = bgInput;
                    cmb.ForeColor = fgInput;
                    continue;
                }

                ThemedCheckBox tcb = child as ThemedCheckBox;
                if (tcb != null)
                {
                    tcb.DarkMode = darkMode;
                    tcb.BackColor = bgMain;
                    tcb.ForeColor = fgMain;
                    continue;
                }

                if (child is Label || child is CheckBox)
                {
                    child.BackColor = bgMain;
                    child.ForeColor = string.Equals(tag, "muted", StringComparison.Ordinal) ? fgMuted : fgMain;
                }

                if (child.HasChildren)
                {
                    ApplyTheme(child, darkMode);
                }
            }
        }
    }
}
