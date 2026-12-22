using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Win11Center
{
    internal static class Program
    {
        private const string MutexName = @"Local\Win11Center_SingleInstance_v1";
        private const string ShowSettingsMsgName = "Win11Center_ShowSettings_v1";

        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                NativeMethods.SetProcessDpiAwarenessContext(NativeMethods.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
            }
            catch
            {
                // Fallback to app.manifest DPI declaration
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool runSelfTest = false;
            bool openSettings = false;
            bool isAutostart = false;
            bool skipInitialUac = false;
            int replacePid = 0;
            string reportFile = null;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (string.Equals(args[i], "--self-test", StringComparison.OrdinalIgnoreCase))
                    {
                        runSelfTest = true;
                    }
                    else if (string.Equals(args[i], "--settings", StringComparison.OrdinalIgnoreCase))
                    {
                        openSettings = true;
                    }
                    else if (string.Equals(args[i], "--autostart", StringComparison.OrdinalIgnoreCase))
                    {
                        isAutostart = true;
                    }
                    else if (string.Equals(args[i], "--no-uac", StringComparison.OrdinalIgnoreCase))
                    {
                        skipInitialUac = true;
                    }
                    else if (args[i].StartsWith("--replace-pid=", StringComparison.OrdinalIgnoreCase))
                    {
                        int.TryParse(args[i].Substring("--replace-pid=".Length).Trim('"'), out replacePid);
                    }
                    else if (args[i].StartsWith("--report=", StringComparison.OrdinalIgnoreCase))
                    {
                        reportFile = args[i].Substring("--report=".Length).Trim('"');
                    }
                }
            }

            if (runSelfTest)
            {
                return RunSelfTest(reportFile);
            }

            if (replacePid > 0)
            {
                WaitForProcessExit(replacePid, 5000);
            }

            uint showMsgId = NativeMethods.RegisterWindowMessage(ShowSettingsMsgName);
            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                if (!createdNew)
                {
                    // Notify existing instance to bring up Settings window
                    NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, showMsgId, IntPtr.Zero, IntPtr.Zero);
                    return 0;
                }

                try
                {
                    bool uacDeclinedOnLaunch = false;
                    if (!StartupManager.IsElevated() && !isAutostart && !skipInitialUac && replacePid == 0)
                    {
                        if (StartupManager.TryStartElevatedOnLaunch(openSettings))
                        {
                            return 0;
                        }
                        uacDeclinedOnLaunch = true;
                    }

                    using (TrayAppContext ctx = new TrayAppContext(showMsgId, openSettings, uacDeclinedOnLaunch))
                    {
                        Application.Run(ctx);
                    }
                }
                finally
                {
                    mutex.ReleaseMutex();
                }
            }

            return 0;
        }

        private static void WaitForProcessExit(int pid, int timeoutMs)
        {
            if (pid <= 0 || pid == Process.GetCurrentProcess().Id)
            {
                return;
            }
            try
            {
                using (Process proc = Process.GetProcessById(pid))
                {
                    proc.WaitForExit(timeoutMs);
                }
            }
            catch
            {
                // Already exited or inaccessible
            }
        }

        private static int RunSelfTest(string reportFile)
        {
            StringBuilder log = new StringBuilder();
            int failures = 0;

            Action<string, bool, string> assert = delegate(string name, bool condition, string detail)
            {
                if (condition)
                {
                    log.AppendLine("[PASS] " + name + (string.IsNullOrEmpty(detail) ? "" : " - " + detail));
                }
                else
                {
                    failures++;
                    log.AppendLine("[FAIL] " + name + (string.IsNullOrEmpty(detail) ? "" : " - " + detail));
                }
            };

            // 1. Verify Win11 system components are strictly blocked
            assert("Block Win11 tray overflow (TopLevelWindowForOverflowXamlIsland)",
                !WindowFilter.EvaluateIdentity("explorer", "TopLevelWindowForOverflowXamlIsland", true, null).Allowed, "");
            assert("Block legacy tray overflow (NotifyIconOverflowWindow)",
                !WindowFilter.EvaluateIdentity("explorer", "NotifyIconOverflowWindow", true, null).Allowed, "");
            assert("Block taskbar (Shell_TrayWnd)",
                !WindowFilter.EvaluateIdentity("explorer", "Shell_TrayWnd", false, null).Allowed, "");
            assert("Block Win11 Search bar (SearchHost)",
                !WindowFilter.EvaluateIdentity("SearchHost", "Windows.UI.Core.CoreWindow", true, null).Allowed, "");
            assert("Block Win11 Start Menu (StartMenuExperienceHost)",
                !WindowFilter.EvaluateIdentity("StartMenuExperienceHost", "Windows.UI.Core.CoreWindow", false, null).Allowed, "");
            assert("Block Win11 Quick Settings / Notification Center (ShellExperienceHost)",
                !WindowFilter.EvaluateIdentity("ShellExperienceHost", "Windows.UI.Core.CoreWindow", true, null).Allowed, "");
            assert("Block Win11 Widgets (Widgets)",
                !WindowFilter.EvaluateIdentity("Widgets", "Xaml_WindowedPopupClass", true, null).Allowed, "");
            assert("Block Win11 Emoji / Clipboard / IME (TextInputHost)",
                !WindowFilter.EvaluateIdentity("TextInputHost", "Windows.UI.Core.CoreWindow", true, null).Allowed, "");
            assert("Block PowerToys Run launcher (PowerToys.PowerLauncher)",
                !WindowFilter.EvaluateIdentity("PowerToys.PowerLauncher", "HwndWrapper", true, null).Allowed, "");
            assert("Block uTools launcher (uTools)",
                !WindowFilter.EvaluateIdentity("uTools", "Chrome_WidgetWin_1", true, null).Allowed, "");
            assert("Block Desktop (Progman)",
                !WindowFilter.EvaluateIdentity("explorer", "Progman", false, null).Allowed, "");

            // 2. Verify legitimate apps & File Explorer ARE allowed
            assert("Allow File Explorer (explorer / CabinetWClass)",
                WindowFilter.EvaluateIdentity("explorer", "CabinetWClass", true, null).Allowed, "");
            assert("Allow File Explorer copy/move progress (explorer / OperationStatusWindow)",
                WindowFilter.EvaluateIdentity("explorer", "OperationStatusWindow", true, null).Allowed, "");
            assert("Allow Notepad (notepad / Notepad)",
                WindowFilter.EvaluateIdentity("notepad", "Notepad", true, null).Allowed, "");
            assert("Allow UWP Apps (ApplicationFrameHost / ApplicationFrameWindow)",
                WindowFilter.EvaluateIdentity("ApplicationFrameHost", "ApplicationFrameWindow", true, null).Allowed, "");

            // 3. Verify custom user exclusion list
            List<string> excluded = new List<string>();
            excluded.Add("WeChat");
            assert("Respect user excluded process (WeChat.exe)",
                !WindowFilter.EvaluateIdentity("WeChat.exe", "WeChatMainWndForPC", true, excluded).Allowed, "");

            // 3b. Verify Win11 Snap Layout detection
            NativeMethods.RECT work1080 = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1040 };
            NativeMethods.RECT leftHalf = new NativeMethods.RECT { Left = 0, Top = 0, Right = 960, Bottom = 1040 };
            NativeMethods.RECT topRightQuarter = new NativeMethods.RECT { Left = 960, Top = 0, Right = 1920, Bottom = 520 };
            NativeMethods.RECT normalWin = new NativeMethods.RECT { Left = 0, Top = 0, Right = 800, Bottom = 600 };
            assert("Snap protect detects left half split", WindowFilter.IsSnappedToWorkArea(leftHalf, work1080), "");
            assert("Snap protect detects top-right quarter split", WindowFilter.IsSnappedToWorkArea(topRightQuarter, work1080), "");
            assert("Snap protect ignores normal corner window", !WindowFilter.IsSnappedToWorkArea(normalWin, work1080), "");

            // 4. Verify hotkey serialization/parsing & registry config round-trip
            AppConfig defaultCfg = new AppConfig();
            assert("Default CenterHotkey is Left Ctrl tap",
                defaultCfg.CenterHotkey.IsSingleModifierTap && defaultCfg.CenterHotkey.Key == Keys.LControlKey,
                defaultCfg.CenterHotkey.ToDisplayString());

            HotkeyBinding parsedSingle = HotkeyBinding.Parse(new HotkeyBinding(0, Keys.LControlKey).Serialize(), null);
            assert("HotkeyBinding single modifier serialize/parse round-trip",
                parsedSingle.IsSingleModifierTap && parsedSingle.Key == Keys.LControlKey,
                parsedSingle.ToDisplayString());

            HotkeyBinding parsedModCombo = HotkeyBinding.Parse(new HotkeyBinding(NativeMethods.MOD_CONTROL | NativeMethods.MOD_WIN, Keys.None).Serialize(), null);
            assert("HotkeyBinding modifier-only combo serialize/parse round-trip",
                parsedModCombo.IsModifierCombo && parsedModCombo.Modifiers == (NativeMethods.MOD_CONTROL | NativeMethods.MOD_WIN),
                parsedModCombo.ToDisplayString());

            HotkeyBinding parsedRegular = HotkeyBinding.Parse(new HotkeyBinding(NativeMethods.MOD_WIN | NativeMethods.MOD_ALT, Keys.K).Serialize(), null);
            assert("HotkeyBinding regular combo serialize/parse round-trip",
                !parsedRegular.UsesLowLevelHook && parsedRegular.Key == Keys.K && parsedRegular.Modifiers == (NativeMethods.MOD_WIN | NativeMethods.MOD_ALT),
                parsedRegular.ToDisplayString());

            HotkeyBinding parsedStandalone = HotkeyBinding.Parse(new HotkeyBinding(0, Keys.F9).Serialize(), null);
            assert("HotkeyBinding standalone function key serialize/parse round-trip",
                parsedStandalone.IsStandaloneKey && !parsedStandalone.IsEmpty && !parsedStandalone.UsesLowLevelHook && parsedStandalone.Key == Keys.F9,
                parsedStandalone.ToDisplayString());

            string tempRegKey = @"Software\Win11Center_SelfTest_" + Guid.NewGuid().ToString("N");
            try
            {
                AppConfig cfg = new AppConfig();
                cfg.CenterHotkey = new HotkeyBinding(NativeMethods.MOD_WIN | NativeMethods.MOD_ALT, Keys.K);
                cfg.AutoCenterEnabled = false;
                cfg.AutoCenterOnFocus = true;
                cfg.VisualCenterBias = true;
                cfg.MonitorMode = TargetMonitorMode.PrimaryMonitor;
                cfg.ExcludedProcesses.Add("Discord");
                cfg.SaveToRegistry(tempRegKey);

                AppConfig loaded = AppConfig.LoadFromRegistry(tempRegKey);
                assert("Registry CenterHotkey round-trip", loaded.CenterHotkey.EqualsBinding(cfg.CenterHotkey), loaded.CenterHotkey.ToDisplayString());
                assert("Registry AutoCenterEnabled round-trip", loaded.AutoCenterEnabled == false, "");
                assert("Registry AutoCenterOnFocus round-trip", loaded.AutoCenterOnFocus == true, "");
                assert("Registry VisualCenterBias round-trip", loaded.VisualCenterBias == true, "");
                assert("Registry MonitorMode round-trip", loaded.MonitorMode == TargetMonitorMode.PrimaryMonitor, "");
                assert("Volatile boot UAC notice triggers once per session (1st)", AppConfig.TryConsumeBootUacDeclinedNotice(tempRegKey) == true, "");
                assert("Volatile boot UAC notice suppresses repeat (2nd)", AppConfig.TryConsumeBootUacDeclinedNotice(tempRegKey) == false, "");
                assert("Registry ExcludedProcesses round-trip", AppConfig.ContainsIgnoreCase(loaded.ExcludedProcesses, "discord"), "");
            }
            catch (UnauthorizedAccessException)
            {
                log.AppendLine("[SKIP] Registry config round-trip - Blocked by restricted/sandboxed token; verify in normal desktop session");
            }
            finally
            {
                AppConfig.DeleteFromRegistry(tempRegKey);
            }

            // 5. Real live Win11 window centering & DWM visual pixel alignment check
            using (Form testForm = new Form())
            {
                testForm.Text = "Win11Center Pixel Verification";
                testForm.StartPosition = FormStartPosition.Manual;
                testForm.Location = new Point(40, 40);
                testForm.Size = new Size(460, 320);
                testForm.Show();
                Application.DoEvents();
                Thread.Sleep(80);
                Application.DoEvents();

                AppConfig cfg = new AppConfig();
                cfg.MonitorMode = TargetMonitorMode.WindowMonitor;
                CenterResult res = WindowCenterEngine.CenterWindow(testForm.Handle, cfg, false);
                Application.DoEvents();
                Thread.Sleep(50);

                NativeMethods.RECT visualRect;
                bool hasDwm = NativeMethods.TryGetExtendedFrameBounds(testForm.Handle, out visualRect);
                if (!hasDwm)
                {
                    NativeMethods.GetWindowRect(testForm.Handle, out visualRect);
                }

                IntPtr hMon = NativeMethods.MonitorFromWindow(testForm.Handle, NativeMethods.MONITOR_DEFAULTTONEAREST);
                NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
                NativeMethods.GetMonitorInfo(hMon, ref mi);

                int expectedCenterX = mi.rcWork.Left + mi.rcWork.Width / 2;
                int expectedCenterY = mi.rcWork.Top + mi.rcWork.Height / 2;
                int actualCenterX = visualRect.Left + visualRect.Width / 2;
                int actualCenterY = visualRect.Top + visualRect.Height / 2;
                int errX = Math.Abs(actualCenterX - expectedCenterX);
                int errY = Math.Abs(actualCenterY - expectedCenterY);

                assert("Live window CenterWindow succeeded", res.Succeeded, res.Message);
                assert("Live window DWM visual centering accuracy <= 1px",
                    errX <= 1 && errY <= 1,
                    "errX=" + errX + "px, errY=" + errY + "px, DWM=" + hasDwm +
                    ", visual=(" + visualRect.Left + "," + visualRect.Top + "," + visualRect.Width + "x" + visualRect.Height + ")" +
                    ", work=(" + mi.rcWork.Left + "," + mi.rcWork.Top + "," + mi.rcWork.Width + "x" + mi.rcWork.Height + ")");

                testForm.Close();
            }

            // 6. Verify SettingsForm instantiation and multi-DPI icon creation
            try
            {
                using (Icon trayIc = IconFactory.CreateTrayIcon(true))
                using (Icon winIc = IconFactory.CreateWindowIcon(true))
                using (Icon winIc96 = new Icon(winIc, 96, 96))
                {
                    assert("High-DPI tray & multi-size window icon creation",
                        trayIc.Handle != IntPtr.Zero && winIc96.Width == 96 && winIc96.Height == 96,
                        "tray=" + trayIc.Width + "x" + trayIc.Height + ", win96=" + winIc96.Width + "x" + winIc96.Height);
                }

                using (SettingsForm sf = new SettingsForm(new AppConfig(), null, null, null, null))
                {
                    IntPtr h = sf.Handle;
                    assert("SettingsForm creation & Win11 DPI layout", h != IntPtr.Zero, "Handle created");
                    Icon ic = sf.Icon;
                    if (ic != null) ic.Dispose();
                }
            }
            catch (Exception ex)
            {
                assert("SettingsForm creation & Win11 DPI layout", false, ex.Message);
            }

            // 7. Verify global hotkey registration & cleanup (avoid F12 which is reserved by Windows debugger)
            using (HotkeyManager hm = new HotkeyManager(0))
            {
                string hkErr;
                HotkeyBinding testHk = new HotkeyBinding(NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_SHIFT, Keys.F9);
                bool ok = hm.ApplyBinding(testHk, out hkErr);
                if (!ok && hm.LastWin32Error == 5)
                {
                    log.AppendLine("[SKIP] RegisterHotKey & UnregisterHotKey lifecycle - Blocked by restricted/sandboxed job token (Win32Err=5); verify in normal desktop session");
                }
                else
                {
                    assert("RegisterHotKey & UnregisterHotKey lifecycle", ok, ok ? testHk.ToDisplayString() : hkErr);
                }
            }

            log.AppendLine("SUMMARY: " + (failures == 0 ? "ALL PASSED" : failures + " FAILED"));

            if (!string.IsNullOrEmpty(reportFile))
            {
                File.WriteAllText(reportFile, log.ToString(), new UTF8Encoding(false));
            }

            return failures == 0 ? 0 : 1;
        }
    }
}
