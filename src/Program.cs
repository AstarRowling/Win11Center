using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Win11Center
{
    internal static class Program
    {
        private const string MutexName = @"Local\Win11Center_SingleInstance_v1";
        private const string SettingsMessageName = "Win11Center_ShowSettings_v2";
        private const string SettingsRequestName = @"Local\Win11Center_SettingsRequest_v2";

        [STAThread]
        private static int Main(string[] args)
        {
            if (args != null && args.Length == 1 && args[0] == "--query-startup-tasks")
                return StartupManager.WriteTaskQueryResult();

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
            bool strictSelfTest = false;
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
                    else if (string.Equals(args[i], "--strict", StringComparison.OrdinalIgnoreCase))
                    {
                        strictSelfTest = true;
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
                    else if (args[i].StartsWith("--origin-sid=", StringComparison.OrdinalIgnoreCase))
                    {
                        StartupManager.OriginalUserSid = args[i].Substring("--origin-sid=".Length);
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
                return RunSelfTest(reportFile, strictSelfTest);
            }

            string userSuffix = "_" + StartupManager.CurrentUserSid;
            uint showMessage = NativeMethods.RegisterWindowMessage(SettingsMessageName + userSuffix);
            EventWaitHandle request = null;
            Mutex mutex = null;
            try
            {
                request = new EventWaitHandle(false, EventResetMode.AutoReset, SettingsRequestName + userSuffix);
                mutex = new Mutex(false, MutexName + userSuffix);
            }
            catch (UnauthorizedAccessException)
            {
                if (request != null) request.Dispose();
                if (mutex != null) mutex.Dispose();
                // An elevated instance can restrict the named objects. Its message window
                // acknowledges only this registered settings request across integrity levels.
                if (isAutostart || NotifyElevatedInstance(showMessage, userSuffix)) return 0;
                MessageBox.Show("Win11Center 未能回应打开设置的请求。", "Win11Center", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }

            using (request)
            using (mutex)
            {
                if (replacePid > 0 && !WaitForProcessExit(replacePid, 5000))
                {
                    MessageBox.Show("原 Win11Center 实例仍在运行，未能完成重启。", "Win11Center",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 1;
                }

                bool acquired;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired)
                {
                    if (!isAutostart) request.Set();
                    return 0;
                }

                try
                {
                    bool uacDeclinedOnLaunch = false;
                    if (!StartupManager.IsElevated() && !isAutostart && !skipInitialUac && replacePid == 0)
                    {
                        if (StartupManager.TryStartElevatedOnLaunch(openSettings)) return 0;
                        uacDeclinedOnLaunch = true;
                    }

                    using (TrayAppContext ctx = new TrayAppContext(request, showMessage, userSuffix, openSettings, uacDeclinedOnLaunch))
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

        private static bool NotifyElevatedInstance(uint message, string userSuffix)
        {
            if (message == 0) return false;
            Stopwatch deadline = Stopwatch.StartNew();
            while (deadline.ElapsedMilliseconds < 5000)
            {
                IntPtr hwnd = NativeMethods.FindWindow(null, HotkeyManager.MessageHostCaption + userSuffix);
                if (hwnd != IntPtr.Zero)
                {
                    IntPtr reply;
                    if (NativeMethods.SendMessageTimeout(hwnd, message, IntPtr.Zero, IntPtr.Zero,
                        0x0002 | 0x0020, 175, out reply) != IntPtr.Zero && reply == new IntPtr(1))
                        return true;
                }
                Thread.Sleep(100);
            }
            return false;
        }

        private static bool WaitForProcessExit(int pid, int timeoutMs)
        {
            if (pid == Process.GetCurrentProcess().Id) return false;
            try
            {
                using (Process proc = Process.GetProcessById(pid)) return proc.WaitForExit(timeoutMs);
            }
            catch (ArgumentException) { return true; }
            catch (InvalidOperationException) { return false; }
            catch (System.ComponentModel.Win32Exception) { return false; }
        }

        private static int RunSelfTest(string reportFile, bool strict)
        {
            StringBuilder log = new StringBuilder();
            int failures = 0;
            int passed = 0;
            int skipped = 0;
            Action<string, string> skip = delegate(string name, string reason)
            {
                skipped++;
                log.AppendLine("[SKIP] " + name + " - " + reason);
            };

            Action<string, bool, string> assert = delegate(string name, bool condition, string detail)
            {
                if (condition)
                {
                    passed++;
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
                !WindowFilter.EvaluateIdentity("explorer.exe", "TopLevelWindowForOverflowXamlIsland", true, null).Allowed, "");
            assert("Block legacy tray overflow (NotifyIconOverflowWindow)",
                !WindowFilter.EvaluateIdentity("explorer.exe", "NotifyIconOverflowWindow", true, null).Allowed, "");
            assert("Block taskbar (Shell_TrayWnd)",
                !WindowFilter.EvaluateIdentity("explorer.exe", "Shell_TrayWnd", false, null).Allowed, "");
            assert("Block Win11 Search bar (SearchHost)",
                !WindowFilter.EvaluateIdentity("SearchHost.exe", "Windows.UI.Core.CoreWindow", true, null).Allowed, "");
            assert("Block Win11 Start Menu (StartMenuExperienceHost)",
                !WindowFilter.EvaluateIdentity("StartMenuExperienceHost.exe", "Windows.UI.Core.CoreWindow", false, null).Allowed, "");
            assert("Block Win11 Quick Settings / Notification Center (ShellExperienceHost)",
                !WindowFilter.EvaluateIdentity("ShellExperienceHost.exe", "Windows.UI.Core.CoreWindow", true, null).Allowed, "");
            assert("Block Win11 Widgets (Widgets)",
                !WindowFilter.EvaluateIdentity("Widgets.exe", "Xaml_WindowedPopupClass", true, null).Allowed, "");
            assert("Block Win11 Emoji / Clipboard / IME (TextInputHost)",
                !WindowFilter.EvaluateIdentity("TextInputHost.exe", "Windows.UI.Core.CoreWindow", true, null).Allowed, "");
            assert("Block PowerToys Run launcher (PowerToys.PowerLauncher)",
                !WindowFilter.EvaluateIdentity("PowerToys.PowerLauncher.exe", "HwndWrapper", true, null).Allowed, "");
            assert("Block uTools launcher (uTools)",
                !WindowFilter.EvaluateIdentity("uTools.exe", "Chrome_WidgetWin_1", true, null).Allowed, "");
            assert("Block Desktop (Progman)",
                !WindowFilter.EvaluateIdentity("explorer.exe", "Progman", false, null).Allowed, "");

            // 2. Verify legitimate apps & File Explorer ARE allowed
            assert("Allow File Explorer (explorer / CabinetWClass)",
                WindowFilter.EvaluateIdentity("explorer.exe", "CabinetWClass", true, null).Allowed, "");
            assert("Allow File Explorer copy/move progress (explorer / OperationStatusWindow)",
                WindowFilter.EvaluateIdentity("explorer.exe", "OperationStatusWindow", true, null).Allowed, "");
            assert("Allow Notepad (notepad / Notepad)",
                WindowFilter.EvaluateIdentity("notepad.exe", "Notepad", true, null).Allowed, "");
            assert("Allow UWP Apps (ApplicationFrameHost / ApplicationFrameWindow)",
                WindowFilter.EvaluateIdentity("ApplicationFrameHost.exe", "ApplicationFrameWindow", true, null).Allowed, "");

            // 3. Verify custom user exclusion list
            List<string> excluded = new List<string>();
            excluded.Add("WeChat.exe");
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
                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(tempRegKey))
                {
                    key.SetValue("MonitorMode", "99");
                    key.SetValue("ExcludedProcesses", "first,second;third");
                    key.SetValue("CenterHotkey", "Ctrl+A+B");
                }
                AppConfig legacy = AppConfig.LoadFromRegistry(tempRegKey);
                assert("Legacy invalid monitor value falls back independently",
                    legacy.MonitorMode == TargetMonitorMode.WindowMonitor && legacy.ReadError == null, legacy.ReadError);
                assert("Legacy exclusion values migrate and invalid hotkeys warn",
                    legacy.ExcludedProcesses.SequenceEqual(new string[] { "first.exe", "second.exe", "third.exe" }) &&
                    legacy.CenterHotkey.EqualsBinding(AppConfig.CreateDefaultCenterHotkey()) &&
                    !string.IsNullOrEmpty(legacy.LoadWarning), "");

                AppConfig cfg = new AppConfig();
                cfg.CenterHotkey = new HotkeyBinding(NativeMethods.MOD_WIN | NativeMethods.MOD_ALT, Keys.K);
                cfg.AutoCenterEnabled = false;
                cfg.AutoCenterOnFocus = true;
                cfg.VisualCenterBias = true;
                cfg.MonitorMode = TargetMonitorMode.PrimaryMonitor;
                cfg.ExcludedProcesses.AddRange(new string[] { "Discord.exe", "A,B;C.exe", "Demo.exe.exe", "Demo  (beta).exe" });
                cfg.SaveToRegistry(tempRegKey);

                AppConfig loaded = AppConfig.LoadFromRegistry(tempRegKey);
                assert("Registry CenterHotkey round-trip", loaded.CenterHotkey.EqualsBinding(cfg.CenterHotkey), loaded.CenterHotkey.ToDisplayString());
                assert("Registry AutoCenterEnabled round-trip", loaded.AutoCenterEnabled == false, "");
                assert("Registry AutoCenterOnFocus round-trip", loaded.AutoCenterOnFocus == true, "");
                assert("Registry VisualCenterBias round-trip", loaded.VisualCenterBias == true, "");
                assert("Registry MonitorMode round-trip", loaded.MonitorMode == TargetMonitorMode.PrimaryMonitor, "");
                assert("Volatile boot UAC notice triggers once per session (1st)", AppConfig.TryConsumeBootUacDeclinedNotice(tempRegKey) == true, "");
                assert("Volatile boot UAC notice suppresses repeat (2nd)", AppConfig.TryConsumeBootUacDeclinedNotice(tempRegKey) == false, "");
                assert("Registry ExcludedProcesses round-trip", loaded.ExcludedProcesses.SequenceEqual(cfg.ExcludedProcesses, StringComparer.Ordinal), "");

                cfg.CenterHotkey = new HotkeyBinding();
                cfg.AutoCenterEnabled = true;
                cfg.SaveToRegistry(tempRegKey);
                AppConfig updated = AppConfig.LoadFromRegistry(tempRegKey);
                assert("Snapshot preserves explicit hotkey unbinding", updated.ReadError == null && updated.CenterHotkey.IsEmpty && updated.AutoCenterEnabled, updated.ReadError);

                using (Microsoft.Win32.RegistryKey key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(tempRegKey, true))
                {
                    int active = (int)key.GetValue("ActiveConfigSlot");
                    string inactiveName = "Config" + (1 - active);
                    string[] previous = (string[])key.GetValue(inactiveName);
                    key.SetValue(inactiveName, new string[] { "staging" }, Microsoft.Win32.RegistryValueKind.MultiString);
                    AppConfig activeAfterInterruptedStage = AppConfig.LoadFromRegistry(tempRegKey);
                    assert("An interrupted inactive write leaves the current snapshot readable",
                        activeAfterInterruptedStage.ReadError == null && activeAfterInterruptedStage.CenterHotkey.IsEmpty &&
                        activeAfterInterruptedStage.AutoCenterEnabled, activeAfterInterruptedStage.ReadError);
                    key.SetValue(inactiveName, previous, Microsoft.Win32.RegistryValueKind.MultiString);
                    key.SetValue("Config" + active, new string[] { "malformed" }, Microsoft.Win32.RegistryValueKind.MultiString);
                    AppConfig recovered = AppConfig.LoadFromRegistry(tempRegKey);
                    assert("Invalid active snapshot recovers the previous complete version",
                        recovered.ReadError == null && recovered.LoadWarning != null && !recovered.AutoCenterEnabled &&
                        recovered.CenterHotkey.EqualsBinding(loaded.CenterHotkey) &&
                        recovered.ExcludedProcesses.SequenceEqual(loaded.ExcludedProcesses), recovered.ReadError);
                }
            }
            catch (UnauthorizedAccessException ex)
            {
                skip("Registry config round-trip and snapshot recovery", ex.Message);
            }
            catch (System.Security.SecurityException ex)
            {
                skip("Registry config round-trip and snapshot recovery", ex.Message);
            }
            catch (Exception ex)
            {
                assert("Registry config round-trip and snapshot recovery", false, ex.Message);
            }
            finally
            {
                AppConfig.DeleteFromRegistry(tempRegKey);
            }


            HotkeyBinding parsed;
            assert("Malformed and reserved hotkeys are rejected",
                !HotkeyBinding.TryParse("Ctrl+A+B", out parsed) && !HotkeyBinding.TryParse("Ctrl+999", out parsed) &&
                !HotkeyBinding.TryParse("Ctrl+1", out parsed) && !HotkeyBinding.TryParse("F12", out parsed), "");
            assert("Ctrl+D1 and explicit unbinding are accepted",
                HotkeyBinding.TryParse("Ctrl+D1", out parsed) && parsed.Key == Keys.D1 &&
                HotkeyBinding.TryParse("", out parsed) && parsed.IsEmpty, "");
            assert("Modifier chord requires distinct modifier types",
                HotkeyBinding.IsModifierChord(NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, 2) &&
                !HotkeyBinding.IsModifierChord(NativeMethods.MOD_CONTROL | NativeMethods.MOD_SHIFT, 3), "");
            assert("Full process filenames distinguish double extensions",
                !WindowFilter.EvaluateIdentity("Demo.exe", "Sample", true, new List<string> { "Demo.exe" }).Allowed &&
                 WindowFilter.EvaluateIdentity("Demo.exe.exe", "Sample", true, new List<string> { "Demo.exe" }).Allowed, "");
            assert("Unknown Explorer process identity is retryable and cannot auto-center",
                WindowFilter.EvaluateIdentity("", "CabinetWClass", true, null).Retryable &&
                !WindowFilter.EvaluateIdentity("", "CabinetWClass", false, null).Allowed, "");
            string taskPath = @"C:我的应用 & My AppsA&lt;BWin11Center.exe";
            assert("Task XML command round-trips spaces and literal entities",
                StartupManager.ExtractScheduledTaskCommandPath(StartupManager.BuildScheduledTaskXml(taskPath, "S-1-5-21-1")) == taskPath, "");
            NativeMethods.RECT middle = new NativeMethods.RECT { Left = 620, Top = 0, Right = 1280, Bottom = 1040 };
            NativeMethods.RECT left = new NativeMethods.RECT { Left = 0, Top = 0, Right = 620, Bottom = 1040 };
            NativeMethods.RECT upper = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 700 };
            NativeMethods.RECT lower = new NativeMethods.RECT { Left = 0, Top = 700, Right = 1920, Bottom = 1040 };
            NativeMethods.RECT narrow = new NativeMethods.RECT { Left = 0, Top = 0, Right = 311, Bottom = 1040 };
            assert("Adjacent nonstandard split layouts are protected",
                WindowFilter.IsAdjacentSplit(middle, left, work1080) && WindowFilter.IsAdjacentSplit(upper, lower, work1080), "");
            assert("An isolated narrow window does not look snapped",
                !WindowFilter.IsSnappedToWorkArea(narrow, work1080), "");

            // 5. Real live Win11 window centering & DWM visual pixel alignment check

            using (Form testForm = new Form())
            {
                try
                {
                    testForm.Text = "Win11Center Pixel Verification";
                    testForm.StartPosition = FormStartPosition.Manual;
                    testForm.Size = new Size(460, 320);
                    testForm.Show();
                    NativeMethods.ShowWindow(testForm.Handle, NativeMethods.SW_SHOWNOACTIVATE);
                    bool visible = PumpUntil(() => NativeMethods.IsWindowVisible(testForm.Handle), 500);
                    IntPtr hwnd = testForm.Handle;
                    Rectangle work = Screen.FromHandle(hwnd).WorkingArea;
                    testForm.Location = new Point(work.Left + 20, work.Top + 25);
                    NativeMethods.RECT original;
                    if (!visible)
                    {
                        skip("Live window movement and idempotency", "The desktop did not allow the test window to become visible.");
                    }
                    else if (!NativeMethods.GetWindowRect(hwnd, out original) ||
                         Math.Abs(original.Left + original.Width / 2 - (work.Left + work.Width / 2)) < 20 ||
                         Math.Abs(original.Top + original.Height / 2 - (work.Top + work.Height / 2)) < 20)
                    {
                        skip("Live window movement and idempotency", "Could not establish a starting position away from center.");
                    }
                    else
                    {
                        AppConfig cfg = new AppConfig();
                        CenterResult result = null;
                        WindowCenterEngine.RequestCenter(hwnd, cfg, false, null, value => result = value);
                        bool confirmed = PumpUntil(() => result != null, 1000);
                        NativeMethods.RECT final;
                        bool measured = NativeMethods.GetWindowRect(hwnd, out final);
                        bool hasDwm = NativeMethods.TryGetExtendedFrameBounds(hwnd, out final);
                        if (!hasDwm) measured = NativeMethods.GetWindowRect(hwnd, out final);
                        string detail = "start=(" + original.Left + "," + original.Top + "), visual end=(" +
                            final.Left + "," + final.Top + "), DWM=" + hasDwm;
                        assert("Live move confirmed from an off-center position", confirmed && result.Succeeded &&
                            result.Message == "Centered" && measured &&
                            (Math.Abs(final.Left - original.Left) > 10 || Math.Abs(final.Top - original.Top) > 10),
                            detail + (result == null ? "" : " - " + result.Message));

                        int errX = Math.Abs(final.Left + final.Width / 2 - (work.Left + work.Width / 2));
                        int errY = Math.Abs(final.Top + final.Height / 2 - (work.Top + work.Height / 2));
                        assert("Live window visual centering accuracy <= 1px", measured && errX <= 1 && errY <= 1,
                            "errX=" + errX + "px, errY=" + errY + "px, " + detail);

                        NativeMethods.RECT before, after;
                        bool readBefore = NativeMethods.GetWindowRect(hwnd, out before);
                        CenterResult again = WindowCenterEngine.CenterWindow(hwnd, cfg, false);
                        bool readAfter = NativeMethods.GetWindowRect(hwnd, out after);
                        assert("Already-centered window is unchanged", again.Succeeded && again.Message == "Already centered" &&
                            readBefore && readAfter && before.Left == after.Left && before.Top == after.Top, again.Message);

                        testForm.Location = new Point(work.Left + 45, work.Top + 50);
                        CenterResult stale = null;
                        CenterResult latest = null;
                        WindowCenterEngine.RequestCenter(hwnd, cfg, true, null, value => stale = value);
                        AppConfig bias = cfg.Clone();
                        bias.VisualCenterBias = true;
                        WindowCenterEngine.RequestCenter(hwnd, bias, false, null, value => latest = value);
                        assert("New manual request supersedes queued automatic work",
                            PumpUntil(() => latest != null, 1000) && latest.Succeeded && stale == null, "");
                    }
                }
                catch (Exception ex)
                {
                    assert("Live window verification", false, ex.Message);
                }
                finally
                {
                    WindowCenterEngine.CancelAllPendingRequests();
                }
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

                using (SettingsForm sf = new SettingsForm(new AppConfig(), null, null, null))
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
                    skip("RegisterHotKey & UnregisterHotKey lifecycle", "Access denied (Win32 error 5).");
                }
                else
                {
                    assert("RegisterHotKey & UnregisterHotKey lifecycle", ok, ok ? testHk.ToDisplayString() : hkErr);
                }
            }

            log.AppendLine("SUMMARY: Passed=" + passed + ", Failed=" + failures + ", Skipped groups=" + skipped +
                (failures != 0 ? " (FAILED)" : skipped != 0 ? " (INCOMPLETE)" : " (ALL PASSED)"));

            if (!string.IsNullOrEmpty(reportFile))
            {
                File.WriteAllText(reportFile, log.ToString(), new UTF8Encoding(false));
            }

            return failures > 0 ? 1 : strict && skipped > 0 ? 2 : 0;
        }

        private static bool PumpUntil(Func<bool> condition, int timeoutMs)
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            while (!condition() && stopwatch.ElapsedMilliseconds < timeoutMs)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            return condition();
        }
    }
}
