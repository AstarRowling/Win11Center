using System;
using System.Collections.Generic;

namespace Win11Center
{
    internal sealed class FilterDecision
    {
        public bool Allowed;
        public string Reason;
        public bool Retryable;

        public static FilterDecision Allow()
        {
            FilterDecision d = new FilterDecision();
            d.Allowed = true;
            d.Reason = "OK";
            return d;
        }

        public static FilterDecision Deny(string reason, bool retryable = false)
        {
            FilterDecision d = new FilterDecision();
            d.Allowed = false;
            d.Reason = reason;
            d.Retryable = retryable;
            return d;
        }
    }

    internal static class WindowFilter
    {
        // System shell processes whose windows should never be centered
        private static readonly HashSet<string> BlockedProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "SearchHost.exe",
            "SearchApp.exe",
            "SearchUI.exe",
            "StartMenuExperienceHost.exe",
            "ShellExperienceHost.exe",
            "ShellHost.exe",
            "Widgets.exe",
            "WidgetService.exe",
            "TextInputHost.exe",
            "WindowsInputExperience.exe",
            "ctfmon.exe",
            "TabTip.exe",
            "ScreenClippingHost.exe",
            "LockApp.exe",
            "PeopleExperienceHost.exe",
            "SystemSettingsBroker.exe",
            "CrossDeviceResume.exe",
            // Quick launchers & floating command palettes with their own positioning
            "PowerToys.PowerLauncher.exe",
            "PowerToys.CommandPalette.exe",
            "Flow.Launcher.exe",
            "uTools.exe",
            "Listary.exe",
            "Wox.exe"
        };

        // Window class names belonging to Windows 10/11 shell, taskbar, tray overflow, popups, IME, tooltips
        private static readonly HashSet<string> BlockedClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Shell_TrayWnd",
            "Shell_SecondaryTrayWnd",
            "NotifyIconOverflowWindow",
            "TopLevelWindowForOverflowXamlIsland",
            "Progman",
            "WorkerW",
            "Windows.UI.Core.CoreWindow",
            "Xaml_WindowedPopupClass",
            "PopupHost",
            "EdgeUiInputTopWndClass",
            "NativeHWNDHost",
            "TaskListThumbnailWnd",
            "TaskSwitcherWnd",
            "MultitaskingViewFrame",
            "ForegroundStaging",
            "ImmersiveLauncher",
            "ApplicationManager_ImmersiveShellWindow",
            "IME",
            "MSCTFIME UI",
            "tooltips_class32",
            "#32768",
            "SysShadow",
            "Ghost",
            "DV2ControlHost",
            "MsgrIMEWindowClass",
            "SysPager",
            "ToolbarWindow32",
            "TrayNotifyWnd",
            "ControlCenterWindow",
            "Windows.UI.Input.InputSite.WindowClass",
            "Windows.UI.Composition.DesktopWindowContentBridge"
        };

        // Pure name/class check (exposed for unit testing & fast filtering)
        public static FilterDecision EvaluateIdentity(string processName, string className, bool isAutoMode, List<string> userExcludedProcesses)
        {
            string proc = processName ?? string.Empty;
            string cls = className != null ? className.Trim() : string.Empty;

            if (cls.Length > 0)
            {
                if (BlockedClasses.Contains(cls))
                {
                    return FilterDecision.Deny("Blocked system class: " + cls);
                }

                // Catch future Win11 XAML overflow / popup variants
                if (cls.IndexOf("OverflowXamlIsland", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cls.IndexOf("Xaml_WindowedPopup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    cls.IndexOf("Tooltip", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return FilterDecision.Deny("Blocked Win11 XAML/popup class: " + cls);
                }
            }

            if (proc.Length == 0) return FilterDecision.Deny("Unknown process identity", isAutoMode);

            if (BlockedProcesses.Contains(proc))
            {
                return FilterDecision.Deny("Blocked system shell process: " + proc);
            }

            // Explorer.exe owns both File Explorer (CabinetWClass) and taskbar/tray/desktop components.
            // Use a strict allowlist for explorer.exe so tray overflow / taskbar popups can never leak through.
            if (string.Equals(proc, "explorer.exe", StringComparison.OrdinalIgnoreCase))
            {
                bool isFileExplorer = string.Equals(cls, "CabinetWClass", StringComparison.OrdinalIgnoreCase);
                bool isOperationStatus = string.Equals(cls, "OperationStatusWindow", StringComparison.OrdinalIgnoreCase);
                bool isStandardExplorerDialog = !isAutoMode && string.Equals(cls, "#32770", StringComparison.OrdinalIgnoreCase);
                if (!isFileExplorer && !isOperationStatus && !isStandardExplorerDialog)
                {
                    return FilterDecision.Deny("Blocked non-FileExplorer shell window from explorer.exe (" + cls + ")");
                }
            }

            if (userExcludedProcesses != null && AppConfig.ContainsIgnoreCase(userExcludedProcesses, proc))
            {
                return FilterDecision.Deny("Excluded by user rule: " + proc);
            }

            return FilterDecision.Allow();
        }

        public static FilterDecision EvaluateWindow(IntPtr hwnd, AppConfig config, bool isAutoMode)
        {
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            {
                return FilterDecision.Deny("Invalid window handle");
            }

            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                return FilterDecision.Deny("Window is not visible");
            }

            if (NativeMethods.IsIconic(hwnd))
            {
                return FilterDecision.Deny("Window is minimized");
            }

            if (NativeMethods.IsWindowCloaked(hwnd))
            {
                return FilterDecision.Deny("Window is DWM cloaked");
            }

            IntPtr root = NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT);
            if (root != hwnd)
            {
                return FilterDecision.Deny("Not a root top-level window");
            }

            uint style = NativeMethods.GetWindowLongUnsigned(hwnd, NativeMethods.GWL_STYLE);
            uint exStyle = NativeMethods.GetWindowLongUnsigned(hwnd, NativeMethods.GWL_EXSTYLE);

            if ((style & NativeMethods.WS_CHILD) != 0)
            {
                return FilterDecision.Deny("Child window");
            }

            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 && (exStyle & NativeMethods.WS_EX_APPWINDOW) == 0)
            {
                return FilterDecision.Deny("Tool window");
            }

            if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0)
            {
                return FilterDecision.Deny("Non-activatable overlay");
            }

            if ((exStyle & NativeMethods.WS_EX_TRANSPARENT) != 0 && (exStyle & NativeMethods.WS_EX_LAYERED) != 0)
            {
                return FilterDecision.Deny("Click-through overlay");
            }

            string className = NativeMethods.GetClassNameText(hwnd);
            string processName = NativeMethods.GetProcessNameFromWindow(hwnd);
            FilterDecision idDecision = EvaluateIdentity(
                processName,
                className,
                isAutoMode,
                config != null ? config.ExcludedProcesses : null);
            if (!idDecision.Allowed)
            {
                return idDecision;
            }

            // Maximized handling
            if (NativeMethods.IsZoomed(hwnd))
            {
                if (isAutoMode || config == null || !config.RestoreMaximizedOnManual)
                {
                    return FilterDecision.Deny("Window is maximized");
                }
            }

            // Owner / popup filtering for auto mode
            if (isAutoMode)
            {
                IntPtr owner = NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER);
                bool isOperationStatus = string.Equals(className, "OperationStatusWindow", StringComparison.OrdinalIgnoreCase);
                if (owner != IntPtr.Zero && !isOperationStatus && (config == null || !config.AutoCenterDialogs))
                {
                    return FilterDecision.Deny("Owned dialog/popup skipped in auto mode");
                }

                // Pure borderless popup (menus, flyouts, tray popups, notification cards)
                bool isBorderlessPopup =
                    (style & NativeMethods.WS_POPUP) != 0 &&
                    (style & NativeMethods.WS_CAPTION) == 0 &&
                    (style & NativeMethods.WS_THICKFRAME) == 0 &&
                    (style & NativeMethods.WS_SYSMENU) == 0 &&
                    (exStyle & NativeMethods.WS_EX_APPWINDOW) == 0;

                if (isBorderlessPopup)
                {
                    return FilterDecision.Deny("Borderless popup flyout");
                }

                // Auto mode requires a window title for generic popups to avoid invisible helper frames
                // (standard app windows almost always have a title or thickframe/appwindow style)
                string title = NativeMethods.GetWindowTitleText(hwnd);
                bool hasStandardChrome = (style & NativeMethods.WS_CAPTION) != 0 || (style & NativeMethods.WS_THICKFRAME) != 0;
                if (title.Length == 0 && !hasStandardChrome)
                {
                    return FilterDecision.Deny("Untitled non-standard window");
                }
            }

            // Geometry checks
            NativeMethods.RECT bounds;
            if (!NativeMethods.TryGetExtendedFrameBounds(hwnd, out bounds))
            {
                if (!NativeMethods.GetWindowRect(hwnd, out bounds))
                {
                    return FilterDecision.Deny("Failed to query window rect", isAutoMode);
                }
            }

            if (bounds.Width < 120 || bounds.Height < 80)
            {
                return FilterDecision.Deny("Window too small (" + bounds.Width + "x" + bounds.Height + ")", isAutoMode);
            }

            // Fullscreen check (games / borderless fullscreen videos)
            if (IsFullscreenWindow(hwnd, bounds, style))
            {
                return FilterDecision.Deny("Fullscreen window");
            }

            // Protect Win11 Snap Layout / split-screen windows during auto-centering
            if (isAutoMode && IsSnappedWindow(hwnd, bounds))
            {
                return FilterDecision.Deny("Snapped split-screen window skipped in auto mode");
            }

            return FilterDecision.Allow();
        }

        private static bool IsSnappedWindow(IntPtr hwnd, NativeMethods.RECT visualBounds)
        {
            IntPtr hMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (hMon == IntPtr.Zero)
            {
                return false;
            }

            NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
            if (!NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                return false;
            }

            if (IsSnappedToWorkArea(visualBounds, mi.rcWork)) return true;

            // Nonstandard splits need a complementary visible neighbor. Geometry alone
            // cannot distinguish an isolated ordinary full-height window from a snapped one.
            const int edgeTolerance = 12;
            bool possibleColumn = Math.Abs(visualBounds.Top - mi.rcWork.Top) <= edgeTolerance &&
                Math.Abs(visualBounds.Bottom - mi.rcWork.Bottom) <= edgeTolerance;
            bool possibleRow = Math.Abs(visualBounds.Left - mi.rcWork.Left) <= edgeTolerance &&
                Math.Abs(visualBounds.Right - mi.rcWork.Right) <= edgeTolerance;
            if (!possibleColumn && !possibleRow) return false;
            bool adjacent = false;
            NativeMethods.EnumWindows(delegate(IntPtr other, IntPtr data)
            {
                NativeMethods.RECT bounds;
                if (other != hwnd && NativeMethods.IsWindowVisible(other) && !NativeMethods.IsIconic(other) &&
                    !NativeMethods.IsZoomed(other) && !NativeMethods.IsWindowCloaked(other) &&
                    NativeMethods.GetWindow(other, NativeMethods.GW_OWNER) == IntPtr.Zero &&
                    NativeMethods.MonitorFromWindow(other, NativeMethods.MONITOR_DEFAULTTONEAREST) == hMon &&
                    NativeMethods.TryGetExtendedFrameBounds(other, out bounds) &&
                    IsAdjacentSplit(visualBounds, bounds, mi.rcWork))
                {
                    adjacent = true;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
            return adjacent;
        }

        public static bool IsSnappedToWorkArea(NativeMethods.RECT visualBounds, NativeMethods.RECT work)
        {
            if (work.Width <= 0 || work.Height <= 0)
            {
                return false;
            }

            const int edgeTol = 12;
            const int sizeTol = 20;

            bool nearLeft = Math.Abs(visualBounds.Left - work.Left) <= edgeTol;
            bool nearRight = Math.Abs(visualBounds.Right - work.Right) <= edgeTol;
            bool nearTop = Math.Abs(visualBounds.Top - work.Top) <= edgeTol;
            bool nearBottom = Math.Abs(visualBounds.Bottom - work.Bottom) <= edgeTol;

            // Vertical split / docked column (e.g. Left/Right half, 1/3, 2/3)
            if (nearTop && nearBottom && (nearLeft || nearRight) && IsNearSnapWidthFraction(visualBounds.Width, work.Width, sizeTol))
            {
                return true;
            }

            // Horizontal split (Top/Bottom half)
            if (nearLeft && nearRight && (nearTop || nearBottom) && IsNearHalf(visualBounds.Height, work.Height, sizeTol))
            {
                return true;
            }

            // Quarter or 1/3+half corner snaps
            if ((nearLeft || nearRight) && (nearTop || nearBottom) &&
                IsNearHalf(visualBounds.Height, work.Height, sizeTol) &&
                IsNearSnapWidthFraction(visualBounds.Width, work.Width, sizeTol))
            {
                return true;
            }

            return false;
        }


        internal static bool IsAdjacentSplit(NativeMethods.RECT a, NativeMethods.RECT b, NativeMethods.RECT work)
        {
            const int tolerance = 12;
            bool columns = Math.Abs(a.Top - work.Top) <= tolerance && Math.Abs(a.Bottom - work.Bottom) <= tolerance &&
                Math.Abs(b.Top - work.Top) <= tolerance && Math.Abs(b.Bottom - work.Bottom) <= tolerance &&
                a.Width >= 120 && b.Width >= 120 &&
                (Math.Abs(a.Right - b.Left) <= tolerance || Math.Abs(b.Right - a.Left) <= tolerance);
            bool rows = Math.Abs(a.Left - work.Left) <= tolerance && Math.Abs(a.Right - work.Right) <= tolerance &&
                Math.Abs(b.Left - work.Left) <= tolerance && Math.Abs(b.Right - work.Right) <= tolerance &&
                a.Height >= 80 && b.Height >= 80 &&
                Math.Abs(Math.Min(a.Top, b.Top) - work.Top) <= tolerance &&
                Math.Abs(Math.Max(a.Bottom, b.Bottom) - work.Bottom) <= tolerance &&
                (Math.Abs(a.Bottom - b.Top) <= tolerance || Math.Abs(b.Bottom - a.Top) <= tolerance);
            return columns || rows;
        }

        private static bool IsNearHalf(int actual, int total, int tol)
        {
            return Math.Abs(actual - total / 2) <= tol;
        }

        private static bool IsNearSnapWidthFraction(int actual, int total, int tol)
        {
            return Math.Abs(actual - total / 2) <= tol ||
                   Math.Abs(actual - total / 3) <= tol ||
                   Math.Abs(actual - (total * 2) / 3) <= tol;
        }

        private static bool IsFullscreenWindow(IntPtr hwnd, NativeMethods.RECT visualBounds, uint style)
        {
            IntPtr hMon = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            if (hMon == IntPtr.Zero)
            {
                return false;
            }

            NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
            mi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
            if (!NativeMethods.GetMonitorInfo(hMon, ref mi))
            {
                return false;
            }

            const int tolerance = 2;
            bool coversMonitor =
                visualBounds.Left <= mi.rcMonitor.Left + tolerance &&
                visualBounds.Top <= mi.rcMonitor.Top + tolerance &&
                visualBounds.Right >= mi.rcMonitor.Right - tolerance &&
                visualBounds.Bottom >= mi.rcMonitor.Bottom - tolerance;

            if (!coversMonitor)
            {
                return false;
            }

            // Fullscreen apps usually have no caption or are not just maximized standard windows
            return (style & NativeMethods.WS_CAPTION) != NativeMethods.WS_CAPTION &&
                (style & NativeMethods.WS_THICKFRAME) == 0;
        }
    }
}
