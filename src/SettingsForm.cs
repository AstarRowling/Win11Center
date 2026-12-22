using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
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
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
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
            Invalidate(true);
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
            ClientSize = new Size(560, 626);
            BackColor = Color.FromArgb(249, 249, 249);
            Icon = IconFactory.CreateWindowIcon(_workingConfig.AutoCenterEnabled);

            int pad = 16;
            int fullW = ClientSize.Width - pad * 2;
            int rightBtnW = 136;
            int rightBtnX = fullW - 14 - rightBtnW;
            int y = 14;

            // --- Group 1: Hotkey ---
            ThemedGroupBox grpHotkeys = new ThemedGroupBox();
            grpHotkeys.Text = "全局快捷键（点击输入框按下按键或组合键，Backspace 清空）";
            grpHotkeys.Location = new Point(pad, y);
            grpHotkeys.Size = new Size(fullW, 66);
            Controls.Add(grpHotkeys);

            Label lblCenterHk = new Label();
            lblCenterHk.Text = "居中当前窗口：";
            lblCenterHk.AutoSize = true;
            lblCenterHk.Location = new Point(14, 30);
            grpHotkeys.Controls.Add(lblCenterHk);

            _centerHotkeyBox = new HotkeyBox();
            _centerHotkeyBox.Location = new Point(145, 26);
            _centerHotkeyBox.Size = new Size(rightBtnX - 8 - 145, 25);
            grpHotkeys.Controls.Add(_centerHotkeyBox);

            Button btnResetCenterHk = new Button();
            btnResetCenterHk.Text = "恢复默认";
            btnResetCenterHk.Location = new Point(rightBtnX, 25);
            btnResetCenterHk.Size = new Size(rightBtnW, 27);
            btnResetCenterHk.Click += delegate
            {
                _centerHotkeyBox.Binding = AppConfig.CreateDefaultCenterHotkey();
            };
            grpHotkeys.Controls.Add(btnResetCenterHk);

            y += grpHotkeys.Height + 10;

            // --- Group 2: Auto Center & Behavior ---
            ThemedGroupBox grpBehavior = new ThemedGroupBox();
            grpBehavior.Text = "自动居中与行为";
            grpBehavior.Location = new Point(pad, y);
            grpBehavior.Size = new Size(fullW, 288);
            Controls.Add(grpBehavior);

            _chkAutoCenter = new CheckBox();
            _chkAutoCenter.Text = "启用自动居中（新打开的窗口首次显示时自动居中）";
            _chkAutoCenter.AutoSize = true;
            _chkAutoCenter.Location = new Point(14, 26);
            _chkAutoCenter.CheckedChanged += delegate { UpdateAutoCenterControlsState(); };
            grpBehavior.Controls.Add(_chkAutoCenter);

            _chkAutoOnFocus = new CheckBox();
            _chkAutoOnFocus.Text = "每次切换/聚焦到窗口时也自动居中（拖动窗口时不会打断）";
            _chkAutoOnFocus.AutoSize = true;
            _chkAutoOnFocus.Location = new Point(34, 54);
            grpBehavior.Controls.Add(_chkAutoOnFocus);

            _chkAutoDialogs = new CheckBox();
            _chkAutoDialogs.Text = "自动居中时也包含软件附带的弹窗对话框（默认关闭以防误触）";
            _chkAutoDialogs.AutoSize = true;
            _chkAutoDialogs.Location = new Point(34, 82);
            grpBehavior.Controls.Add(_chkAutoDialogs);

            _chkRestoreMax = new CheckBox();
            _chkRestoreMax.Text = "手动按快捷键时，先退出最大化（还原成普通窗口）再居中";
            _chkRestoreMax.AutoSize = true;
            _chkRestoreMax.Location = new Point(14, 110);
            grpBehavior.Controls.Add(_chkRestoreMax);

            _chkVisualBias = new CheckBox();
            _chkVisualBias.Text = "垂直位置略偏上（视觉重心居中，适合大屏/带鱼屏）";
            _chkVisualBias.AutoSize = true;
            _chkVisualBias.Location = new Point(14, 138);
            grpBehavior.Controls.Add(_chkVisualBias);

            Label lblMon = new Label();
            lblMon.Text = "目标显示器：";
            lblMon.AutoSize = true;
            lblMon.Location = new Point(14, 171);
            grpBehavior.Controls.Add(lblMon);

            _cmbMonitorMode = new ComboBox();
            _cmbMonitorMode.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbMonitorMode.Location = new Point(124, 167);
            _cmbMonitorMode.Size = new Size(210, 25);
            _cmbMonitorMode.Items.Add("窗口当前所在的显示器");
            _cmbMonitorMode.Items.Add("始终居中到主显示器");
            _cmbMonitorMode.Items.Add("鼠标指针所在的显示器");
            grpBehavior.Controls.Add(_cmbMonitorMode);

            _chkStartup = new CheckBox();
            _chkStartup.Text = "开机自动启动";
            _chkStartup.AutoSize = true;
            _chkStartup.Location = new Point(356, 170);
            grpBehavior.Controls.Add(_chkStartup);

            Label lblBuiltInBlock = new Label();
            lblBuiltInBlock.Text =
                "已内置自动屏蔽（以下界面不会被居中）：\n" +
                "• 系统界面：任务栏、开始菜单、搜索栏、桌面、小组件、输入法/表情/剪贴板，\n" +
                "  以及右下角通知中心、快捷设置和托盘隐藏图标弹窗\n" +
                "• 特殊窗口：最小化/最大化、贴靠分屏（自动模式）、全屏游戏/视频及右键小浮层";
            lblBuiltInBlock.ForeColor = Color.FromArgb(95, 95, 95);
            lblBuiltInBlock.Tag = "muted";
            _mutedSmallFont = new Font("Segoe UI", 8.5f, FontStyle.Regular);
            lblBuiltInBlock.Font = _mutedSmallFont;
            lblBuiltInBlock.Location = new Point(14, 202);
            lblBuiltInBlock.Size = new Size(fullW - 28, 78);
            grpBehavior.Controls.Add(lblBuiltInBlock);

            y += grpBehavior.Height + 10;

            // --- Group 3: Excluded Processes ---
            ThemedGroupBox grpExclude = new ThemedGroupBox();
            grpExclude.Text = "自定义排除进程（不参与自动/手动居中，填写进程名如 WeChat）";
            grpExclude.Location = new Point(pad, y);
            grpExclude.Size = new Size(fullW, 148);
            Controls.Add(grpExclude);

            _lstExcluded = new ListBox();
            _lstExcluded.Location = new Point(14, 24);
            _lstExcluded.Size = new Size(rightBtnX - 8 - 14, 76);
            _lstExcluded.SelectionMode = SelectionMode.MultiExtended;
            _lstExcluded.KeyDown += OnExcludedListKeyDown;
            grpExclude.Controls.Add(_lstExcluded);

            Button btnPickWindow = new Button();
            btnPickWindow.Text = "从运行窗口选择";
            btnPickWindow.Location = new Point(rightBtnX, 24);
            btnPickWindow.Size = new Size(rightBtnW, 30);
            btnPickWindow.Click += OnPickRunningProcess;
            grpExclude.Controls.Add(btnPickWindow);

            Button btnRemoveExclude = new Button();
            btnRemoveExclude.Text = "移除选中";
            btnRemoveExclude.Location = new Point(rightBtnX, 62);
            btnRemoveExclude.Size = new Size(rightBtnW, 30);
            btnRemoveExclude.Click += OnRemoveExcludedProcess;
            grpExclude.Controls.Add(btnRemoveExclude);

            _txtProcessName = new TextBox();
            _txtProcessName.Location = new Point(14, 110);
            _txtProcessName.Size = new Size(rightBtnX - 8 - 14, 25);
            grpExclude.Controls.Add(_txtProcessName);

            Button btnAddExclude = new Button();
            btnAddExclude.Text = "添加进程";
            btnAddExclude.Location = new Point(rightBtnX, 109);
            btnAddExclude.Size = new Size(rightBtnW, 27);
            btnAddExclude.Click += OnAddExcludedProcess;
            grpExclude.Controls.Add(btnAddExclude);

            y += grpExclude.Height + 10;

            // --- Footer Status + Action Buttons ---
            bool elevated = StartupManager.IsElevated();
            _lblStatus = new Label();
            _lblStatus.AutoSize = true;
            _lblStatus.ForeColor = Color.FromArgb(80, 80, 80);
            _lblStatus.Tag = "muted";
            _lblStatus.Location = new Point(pad, y + 2);
            _lblStatus.Text = elevated
                ? "当前权限：管理员（可居中任务管理器等高权限窗口）"
                : "当前权限：普通权限（可居中普通窗口，高权限窗口需点下方按钮提权）";
            Controls.Add(_lblStatus);

            y += 28;

            _toolTip = new ToolTip();

            int leftBtnX = pad;
            Button btnTestCenter = new Button();
            btnTestCenter.Text = "测试居中本窗口";
            btnTestCenter.Location = new Point(leftBtnX, y);
            btnTestCenter.Size = new Size(118, 32);
            btnTestCenter.Click += OnTestCenterSelf;
            Controls.Add(btnTestCenter);
            leftBtnX += 118 + 6;

            if (!elevated)
            {
                Button btnElevate = new Button();
                btnElevate.Text = "以管理员身份重启";
                btnElevate.Location = new Point(leftBtnX, y);
                btnElevate.Size = new Size(128, 32);
                btnElevate.Click += OnRestartElevated;
                Controls.Add(btnElevate);
                _toolTip.SetToolTip(btnElevate, "以管理员身份重启 Win11Center，以支持居中任务管理器等高权限窗口");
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
            _toolTip.SetToolTip(btnClean, "删除所有注册表配置项、取消开机自启并退出程序");

            Button btnCancel = new Button();
            btnCancel.Text = "取消";
            btnCancel.Location = new Point(ClientSize.Width - pad - 68, y);
            btnCancel.Size = new Size(68, 32);
            btnCancel.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            Controls.Add(btnCancel);

            Button btnSave = new Button();
            btnSave.Text = "保存并应用";
            btnSave.Location = new Point(btnCancel.Left - 6 - 92, y);
            btnSave.Size = new Size(92, 32);
            btnSave.Click += OnSaveClick;
            Controls.Add(btnSave);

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

                TextBox txtSearch = new TextBox();
                txtSearch.Location = new Point(88, 12);
                txtSearch.Size = new Size(340, 25);
                picker.Controls.Add(txtSearch);

                ListBox lb = new ListBox();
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
                if (_isDarkMode)
                {
                    picker.HandleCreated += delegate { NativeMethods.TrySetImmersiveDarkMode(picker.Handle, true); };
                }

                lb.DoubleClick += delegate
                {
                    if (lb.SelectedIndex >= 0)
                    {
                        picker.DialogResult = DialogResult.OK;
                        picker.Close();
                    }
                };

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

            DialogResult = DialogResult.OK;
            Close();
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

                if (child is TextBox || child is ListBox)
                {
                    child.BackColor = bgInput;
                    child.ForeColor = fgInput;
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
