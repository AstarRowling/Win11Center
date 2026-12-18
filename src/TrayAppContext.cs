using System;
using System.Drawing;
using System.Windows.Forms;

namespace Win11Center
{
    internal sealed class TrayAppContext : ApplicationContext
    {
        private AppConfig _config;

        private readonly HotkeyManager _hotkeyManager;
        private readonly AutoCenterWatcher _autoWatcher;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _menu;

        private ToolStripMenuItem _miToggleAuto;

        private Icon _iconActive;
        private Icon _iconPaused;
        private Font _settingsMenuFont;
        private Timer _uacNoticeTimer;
        private SettingsForm _settingsForm;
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

            _menu = BuildContextMenu();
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

            _miToggleAuto = new ToolStripMenuItem("启用自动居中");
            _miToggleAuto.CheckOnClick = false;
            _miToggleAuto.Click += delegate { OnToggleAutoCenter(); };
            menu.Items.Add(_miToggleAuto);

            ToolStripMenuItem miSettings = new ToolStripMenuItem("设置...");
            _settingsMenuFont = new Font(miSettings.Font, FontStyle.Bold);
            miSettings.Font = _settingsMenuFont;
            miSettings.Click += delegate { OpenSettings(); };
            menu.Items.Add(miSettings);

            menu.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem miExit = new ToolStripMenuItem("退出");
            miExit.Click += delegate { RequestExitAsync(); };
            menu.Items.Add(miExit);

            return menu;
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
