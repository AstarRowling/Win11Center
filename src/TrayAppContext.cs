using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Win11Center
{
    internal sealed class TrayAppContext : ApplicationContext
    {
        private sealed class ThemedMenuRenderer : ToolStripRenderer
        {
            public bool DarkMode { get; set; }

            public ThemedMenuRenderer(bool darkMode)
            {
                DarkMode = darkMode;
            }

            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                Color bg = DarkMode ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
                using (SolidBrush b = new SolidBrush(bg))
                {
                    e.Graphics.FillRectangle(b, e.AffectedBounds);
                }
            }

            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                Color border = DarkMode ? Color.FromArgb(74, 74, 74) : Color.FromArgb(212, 212, 212);
                Rectangle rect = new Rectangle(0, 0, Math.Max(0, e.AffectedBounds.Width - 1), Math.Max(0, e.AffectedBounds.Height - 1));
                using (Pen p = new Pen(border, 1f))
                {
                    e.Graphics.DrawRectangle(p, rect);
                }
            }

            protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
            {
                if (!e.Item.Selected || !e.Item.Enabled)
                {
                    return;
                }
                Color hover = DarkMode ? Color.FromArgb(64, 64, 64) : Color.FromArgb(234, 234, 234);
                Rectangle rect = new Rectangle(4, 1, Math.Max(1, e.Item.Width - 8), Math.Max(1, e.Item.Height - 2));
                Graphics g = e.Graphics;
                SmoothingMode prev = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (GraphicsPath path = CreateRoundedRect(rect, 4f))
                using (SolidBrush b = new SolidBrush(hover))
                {
                    g.FillPath(b, path);
                }
                g.SmoothingMode = prev;
            }

            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                Color sep = DarkMode ? Color.FromArgb(68, 68, 68) : Color.FromArgb(224, 224, 224);
                int y = e.Item.Height / 2;
                using (Pen p = new Pen(sep, 1f))
                {
                    e.Graphics.DrawLine(p, 10, y, Math.Max(10, e.Item.Width - 10), y);
                }
            }

            protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
            {
                e.TextColor = DarkMode ? Color.FromArgb(242, 242, 242) : Color.FromArgb(26, 26, 26);
                base.OnRenderItemText(e);
            }

            protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
            {
                Graphics g = e.Graphics;
                SmoothingMode prev = g.SmoothingMode;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Color tickColor = DarkMode ? Color.FromArgb(76, 194, 255) : Color.FromArgb(0, 103, 192);
                Rectangle r = e.ImageRectangle;
                float cx = r.Left + r.Width / 2f;
                float cy = r.Top + r.Height / 2f;
                float unit = Math.Max(1f, Math.Min(r.Width, r.Height) / 14f);
                using (Pen p = new Pen(tickColor, Math.Max(1.6f, 1.8f * unit)))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(cx - 4.2f * unit, cy + 0.2f * unit),
                        new PointF(cx - 1.2f * unit, cy + 3.4f * unit),
                        new PointF(cx + 4.6f * unit, cy - 3.2f * unit)
                    });
                }
                g.SmoothingMode = prev;
            }

            private static GraphicsPath CreateRoundedRect(Rectangle r, float radius)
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

        private AppConfig _config;

        private readonly HotkeyManager _hotkeyManager;
        private readonly AutoCenterWatcher _autoWatcher;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;
        private readonly ThemedMenuRenderer _menuRenderer;

        private ToolStripMenuItem _miToggleAuto;

        private Icon _iconActive;
        private Icon _iconPaused;
        private Font _settingsMenuFont;
        private Timer _uacNoticeTimer;
        private SettingsForm _settingsForm;
        private bool _subscribedThemeEvents;
        private bool _disposed;

        public TrayAppContext(uint showSettingsMsgId, bool openSettingsOnStart, bool uacDeclinedOnLaunch)
        {
            _config = AppConfig.Load();
            StartupManager.SyncStartupPathIfNeeded();

            _iconActive = IconFactory.CreateTrayIcon(true);
            _iconPaused = IconFactory.CreateTrayIcon(false);

            _hotkeyManager = new HotkeyManager(showSettingsMsgId);
            _hotkeyManager.CenterHotkeyPressed += OnCenterHotkeyPressed;
            _hotkeyManager.ShowSettingsRequested += OpenSettings;

            _autoWatcher = new AutoCenterWatcher(delegate { return _config; });

            _menuRenderer = new ThemedMenuRenderer(StartupManager.IsSystemDarkMode());
            _menu = BuildContextMenu();
            ApplyMenuTheme(StartupManager.IsSystemDarkMode());
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            _subscribedThemeEvents = true;

            _trayIcon = new NotifyIcon();
            _trayIcon.ContextMenuStrip = _menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate { OpenSettings(); };

            string hkErr;
            ApplyRuntimeState(out hkErr);

            if (!string.IsNullOrEmpty(hkErr))
            {
                _trayIcon.ShowBalloonTip(4000, "Win11Center 快捷键提示", hkErr, ToolTipIcon.Warning);
            }
            else if (_config.ShowFirstRunBalloon)
            {
                string tip = "已驻留系统托盘。快捷键：" + _config.CenterHotkey.ToDisplayString() +
                    " | 自动居中：" + (_config.AutoCenterEnabled ? "已开启" : "已暂停") + "（双击托盘图标可设置）";
                _trayIcon.ShowBalloonTip(3500, "Win11Center 已启动", tip, ToolTipIcon.Info);
                _config.ShowFirstRunBalloon = false;
                try { _config.Save(); } catch { }
            }

            if (openSettingsOnStart)
            {
                OpenSettings();
            }

            if (uacDeclinedOnLaunch && !StartupManager.IsElevated() && AppConfig.TryConsumeBootUacDeclinedNotice())
            {
                ScheduleFirstUacDeclinedNotice();
            }
        }

        private ContextMenuStrip BuildContextMenu()
        {
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.ShowImageMargin = true;
            menu.ShowCheckMargin = false;
            menu.Padding = new Padding(0, 4, 0, 4);
            menu.Renderer = _menuRenderer;
            menu.HandleCreated += delegate
            {
                NativeMethods.TrySetRoundedSmallCorners(menu.Handle);
            };
            menu.Opening += delegate
            {
                ApplyMenuTheme(StartupManager.IsSystemDarkMode());
                if (menu.IsHandleCreated)
                {
                    NativeMethods.TrySetRoundedSmallCorners(menu.Handle);
                }
            };

            _miToggleAuto = new ToolStripMenuItem("启用自动居中");
            _miToggleAuto.CheckOnClick = false;
            _miToggleAuto.Padding = new Padding(0, 3, 0, 3);
            _miToggleAuto.Click += delegate { OnToggleAutoCenter(); };
            menu.Items.Add(_miToggleAuto);

            ToolStripMenuItem miSettings = new ToolStripMenuItem("设置...");
            _settingsMenuFont = new Font(miSettings.Font, FontStyle.Bold);
            miSettings.Font = _settingsMenuFont;
            miSettings.Padding = new Padding(0, 3, 0, 3);
            miSettings.Click += delegate { OpenSettings(); };
            menu.Items.Add(miSettings);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");
            miExit.Padding = new Padding(0, 3, 0, 3);
            miExit.Click += delegate { RequestExitAsync(); };
            menu.Items.Add(miExit);

            return menu;
        }

        private void ApplyMenuTheme(bool darkMode)
        {
            if (_menu == null || _menu.IsDisposed)
            {
                return;
            }
            _menuRenderer.DarkMode = darkMode;
            _menu.BackColor = darkMode ? Color.FromArgb(44, 44, 44) : Color.FromArgb(249, 249, 249);
            _menu.ForeColor = darkMode ? Color.FromArgb(242, 242, 242) : Color.FromArgb(26, 26, 26);
            if (_menu.IsHandleCreated)
            {
                NativeMethods.TrySetImmersiveDarkMode(_menu.Handle, darkMode);
            }
            _menu.Invalidate(true);
        }

        private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category != UserPreferenceCategory.General || _disposed || _menu == null || _menu.IsDisposed)
            {
                return;
            }
            bool darkMode = StartupManager.IsSystemDarkMode();
            if (_menu.IsHandleCreated && _menu.InvokeRequired)
            {
                try
                {
                    _menu.BeginInvoke(new Action(delegate { ApplyMenuTheme(darkMode); }));
                }
                catch
                {
                }
            }
            else
            {
                ApplyMenuTheme(darkMode);
            }
        }

        private void ApplyRuntimeState(out string hotkeyError)
        {
            _hotkeyManager.ApplyBinding(_config.CenterHotkey, out hotkeyError);
            if (_config.AutoCenterEnabled)
            {
                _autoWatcher.Start();
            }
            else
            {
                _autoWatcher.Stop();
            }
            UpdateTrayVisuals();
        }

        private void UpdateTrayVisuals()
        {
            _trayIcon.Icon = _config.AutoCenterEnabled ? _iconActive : _iconPaused;
            _miToggleAuto.Checked = _config.AutoCenterEnabled;

            string status = _config.AutoCenterEnabled ? "自动居中: 开" : "自动居中: 关";
            string tooltip = "Win11Center | " + status + "\n快捷键: " + _config.CenterHotkey.ToDisplayString();
            // NotifyIcon.Text max length is 63 chars in WinForms
            if (tooltip.Length > 63)
            {
                tooltip = tooltip.Substring(0, 63);
            }
            _trayIcon.Text = tooltip;
        }

        private void OnCenterHotkeyPressed()
        {
            WindowCenterEngine.CenterForegroundWindow(_config);
        }

        private void ScheduleFirstUacDeclinedNotice()
        {
            if (_uacNoticeTimer != null)
            {
                _uacNoticeTimer.Stop();
                _uacNoticeTimer.Dispose();
                _uacNoticeTimer = null;
            }

            _uacNoticeTimer = new Timer();
            _uacNoticeTimer.Interval = 150;
            _uacNoticeTimer.Tick += delegate
            {
                Timer t = _uacNoticeTimer;
                _uacNoticeTimer = null;
                if (t != null)
                {
                    t.Stop();
                    t.Dispose();
                }
                if (_disposed || StartupManager.IsElevated())
                {
                    return;
                }
                NativeMethods.MessageBox(
                    IntPtr.Zero,
                    "已选择以普通权限启动 Win11Center。\n\n" +
                    "• 常规应用窗口均可正常自动或手动居中；\n" +
                    "• 任务管理器等以管理员权限运行的窗口，在普通权限下无法被居中。\n\n" +
                    "如需支持居中管理员窗口，之后随时可在托盘「设置」底部点击「以管理员身份重启」。",
                    "Win11Center 权限说明",
                    NativeMethods.MB_OK | NativeMethods.MB_ICONINFORMATION | NativeMethods.MB_TOPMOST | NativeMethods.MB_SETFOREGROUND);
            };
            _uacNoticeTimer.Start();
        }

        private void OnToggleAutoCenter()
        {
            _config.AutoCenterEnabled = !_config.AutoCenterEnabled;
            if (_config.AutoCenterEnabled)
            {
                _autoWatcher.Start();
            }
            else
            {
                _autoWatcher.Stop();
            }

            try
            {
                _config.Save();
            }
            catch
            {
            }

            UpdateTrayVisuals();
            _trayIcon.ShowBalloonTip(
                2000,
                "Win11Center",
                _config.AutoCenterEnabled ? "已开启自动居中" : "已暂停自动居中（仍可使用快捷键手动居中）",
                ToolTipIcon.Info);
        }

        private void OpenSettings()
        {
            if (_settingsForm != null && !_settingsForm.IsDisposed)
            {
                _settingsForm.WindowState = FormWindowState.Normal;
                _settingsForm.Activate();
                return;
            }

            _settingsForm = new SettingsForm(
                _config,
                OnApplyConfigFromSettings,
                delegate { _hotkeyManager.UnregisterAll(); },
                delegate
                {
                    string ignored;
                    _hotkeyManager.ApplyBinding(_config.CenterHotkey, out ignored);
                },
                delegate { RequestExitAsync(); });

            _settingsForm.FormClosed += delegate
            {
                SettingsForm closedForm = _settingsForm;
                _settingsForm = null;
                if (closedForm != null)
                {
                    Icon formIcon = closedForm.Icon;
                    if (!closedForm.IsDisposed)
                    {
                        closedForm.Dispose();
                    }
                    if (formIcon != null)
                    {
                        formIcon.Dispose();
                    }
                }
            };
            _settingsForm.Show();
            _settingsForm.Activate();
        }

        private string OnApplyConfigFromSettings(AppConfig newConfig)
        {
            string hkError;
            bool ok = _hotkeyManager.ApplyBinding(newConfig.CenterHotkey, out hkError);
            if (!ok)
            {
                // Restore previous binding so user is not left without hotkeys
                string ignored;
                _hotkeyManager.ApplyBinding(_config.CenterHotkey, out ignored);
                return hkError;
            }

            _config = newConfig.Clone();
            if (_config.AutoCenterEnabled)
            {
                _autoWatcher.Start();
            }
            else
            {
                _autoWatcher.Stop();
            }

            try
            {
                _config.Save();
            }
            catch (Exception ex)
            {
                return "配置已生效，但写入配置失败：" + ex.Message;
            }

            UpdateTrayVisuals();
            return string.Empty;
        }

        private void RequestExitAsync()
        {
            if (_disposed)
            {
                return;
            }
            Timer exitTimer = new Timer();
            exitTimer.Interval = 1;
            exitTimer.Tick += delegate
            {
                exitTimer.Stop();
                exitTimer.Dispose();
                ExitThread();
            };
            exitTimer.Start();
        }

        protected override void ExitThreadCore()
        {
            Cleanup();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Cleanup();
            }
            base.Dispose(disposing);
        }

        private void Cleanup()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;

            if (_subscribedThemeEvents)
            {
                _subscribedThemeEvents = false;
                SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            }

            SettingsForm sf = _settingsForm;
            _settingsForm = null;
            if (sf != null && !sf.IsDisposed)
            {
                sf.Close();
                if (!sf.IsDisposed)
                {
                    sf.Dispose();
                }
            }

            if (_uacNoticeTimer != null)
            {
                _uacNoticeTimer.Stop();
                _uacNoticeTimer.Dispose();
                _uacNoticeTimer = null;
            }
            WindowCenterEngine.CancelAllPendingDpiTimers();

            if (_autoWatcher != null)
            {
                _autoWatcher.Dispose();
            }
            if (_hotkeyManager != null)
            {
                _hotkeyManager.Dispose();
            }
            if (_trayIcon != null)
            {
                _trayIcon.ContextMenuStrip = null;
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            if (_menu != null && !_menu.IsDisposed)
            {
                _menu.Dispose();
            }
            if (_settingsMenuFont != null)
            {
                _settingsMenuFont.Dispose();
                _settingsMenuFont = null;
            }
            if (_iconActive != null)
            {
                _iconActive.Dispose();
                _iconActive = null;
            }
            if (_iconPaused != null)
            {
                _iconPaused.Dispose();
                _iconPaused = null;
            }
        }
    }
}
