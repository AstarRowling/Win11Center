using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Win11Center
{
    internal sealed class CenterResult
    {
        public bool Succeeded;
        public bool Skipped;
        public bool AccessDenied;
        public string Message;
        public int TargetX;
        public int TargetY;

        public static CenterResult Success(int x, int y, string msg)
        {
            CenterResult r = new CenterResult();
            r.Succeeded = true;
            r.TargetX = x;
            r.TargetY = y;
            r.Message = msg;
            return r;
        }

        public static CenterResult Skip(string reason)
        {
            CenterResult r = new CenterResult();
            r.Skipped = true;
            r.Message = reason;
            return r;
        }

        public static CenterResult Fail(string reason, bool accessDenied)
        {
            CenterResult r = new CenterResult();
            r.AccessDenied = accessDenied;
            r.Message = reason;
            return r;
        }
    }

    internal static class WindowCenterEngine
    {
        private const int AsyncCrossDpiDelayMs = 70;
        private static readonly Dictionary<IntPtr, Timer> PendingDpiTimers = new Dictionary<IntPtr, Timer>();
        private static readonly Dictionary<IntPtr, NativeMethods.POINT> LastPlacedPositions = new Dictionary<IntPtr, NativeMethods.POINT>();

        public static bool TryGetLastPlacedPosition(IntPtr hwnd, out int x, out int y)
        {
            NativeMethods.POINT pt;
            if (LastPlacedPositions.TryGetValue(hwnd, out pt))
            {
                x = pt.X;
                y = pt.Y;
                return true;
            }
            x = 0;
            y = 0;
            return false;
        }

        public static void ClearLastPlacedPosition(IntPtr hwnd)
        {
            LastPlacedPositions.Remove(hwnd);
        }

        public static void PruneDeadPlacedPositions()
        {
            if (LastPlacedPositions.Count == 0)
            {
                return;
            }
            List<IntPtr> dead = null;
            foreach (IntPtr h in LastPlacedPositions.Keys)
            {
                if (!NativeMethods.IsWindow(h))
                {
                    if (dead == null) dead = new List<IntPtr>();
                    dead.Add(h);
                }
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                {
                    LastPlacedPositions.Remove(dead[i]);
                }
            }
        }

        private static void RecordPlacedPosition(IntPtr hwnd, int x, int y)
        {
            if (LastPlacedPositions.Count >= 64 && !LastPlacedPositions.ContainsKey(hwnd))
            {
                PruneDeadPlacedPositions();
            }
            LastPlacedPositions[hwnd] = new NativeMethods.POINT { X = x, Y = y };
        }

        public static void CancelAllPendingDpiTimers()
        {
            foreach (KeyValuePair<IntPtr, Timer> pair in PendingDpiTimers)
            {
                pair.Value.Stop();
                pair.Value.Dispose();
            }
            PendingDpiTimers.Clear();
            LastPlacedPositions.Clear();
        }

        public static CenterResult CenterForegroundWindow(AppConfig config)
        {
            IntPtr hwnd = NativeMethods.GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return CenterResult.Skip("No foreground window");
            }
            return CenterWindow(hwnd, config, false);
        }

        public static CenterResult CenterWindow(IntPtr hwnd, AppConfig config, bool isAutoMode)
        {
            FilterDecision decision = WindowFilter.EvaluateWindow(hwnd, config, isAutoMode);
            if (!decision.Allowed)
            {
                return CenterResult.Skip(decision.Reason);
            }

            // Optionally restore maximized window on manual trigger
            if (!isAutoMode && NativeMethods.IsZoomed(hwnd) && config != null && config.RestoreMaximizedOnManual)
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
            }

            IntPtr hSrcMonitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
            TargetMonitorMode monitorMode = config != null ? config.MonitorMode : TargetMonitorMode.WindowMonitor;
            IntPtr hMonitor = ResolveTargetMonitor(hwnd, monitorMode);
            if (hMonitor == IntPtr.Zero)
            {
                return CenterResult.Fail("Failed to resolve target monitor", false);
            }

            NativeMethods.MONITORINFO mi = new NativeMethods.MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
            if (!NativeMethods.GetMonitorInfo(hMonitor, ref mi))
            {
                return CenterResult.Fail("GetMonitorInfo failed", false);
            }

            bool visualBias = config != null && config.VisualCenterBias;
            NativeMethods.RECT work = mi.rcWork;
            int targetX;
            int targetY;
            int visualWidth;
            int visualHeight;
            NativeMethods.RECT winRect;
            if (!TryComputeTargetForMonitor(hwnd, work, visualBias, out targetX, out targetY, out visualWidth, out visualHeight, out winRect))
            {
                return CenterResult.Fail("GetWindowRect failed", false);
            }

            // Skip redundant move if already pixel-aligned
            if (Math.Abs(winRect.Left - targetX) <= 1 && Math.Abs(winRect.Top - targetY) <= 1)
            {
                RecordPlacedPosition(hwnd, winRect.Left, winRect.Top);
                return CenterResult.Success(targetX, targetY, "Already centered");
            }

            uint flags = NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE;
            bool ok = NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, targetX, targetY, 0, 0, flags);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                bool accessDenied = (err == 5); // ERROR_ACCESS_DENIED (UIPI elevated target window)
                return CenterResult.Fail("SetWindowPos failed with Win32 error " + err, accessDenied);
            }

            RecordPlacedPosition(hwnd, targetX, targetY);
            int latestWidth = visualWidth;
            int latestHeight = visualHeight;

            // Synchronous second-pass correction if WM_DPICHANGED resized the window immediately
            int postTargetX;
            int postTargetY;
            int postWidth;
            int postHeight;
            NativeMethods.RECT postWinRect;
            if (TryComputeTargetForMonitor(hwnd, work, visualBias, out postTargetX, out postTargetY, out postWidth, out postHeight, out postWinRect))
            {
                if (Math.Abs(postWidth - visualWidth) > 2 || Math.Abs(postHeight - visualHeight) > 2)
                {
                    targetX = postTargetX;
                    targetY = postTargetY;
                    latestWidth = postWidth;
                    latestHeight = postHeight;
                    NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, targetX, targetY, 0, 0, flags);
                    RecordPlacedPosition(hwnd, targetX, targetY);
                }
            }

            // Asynchronous follow-up for apps (Electron/WinUI/WPF) that handle WM_DPICHANGED on the next frame
            if (Application.MessageLoop && hSrcMonitor != IntPtr.Zero && hSrcMonitor != hMonitor)
            {
                uint srcDpi;
                uint dstDpi;
                if (NativeMethods.TryGetMonitorDpi(hSrcMonitor, out srcDpi) &&
                    NativeMethods.TryGetMonitorDpi(hMonitor, out dstDpi) &&
                    srcDpi != dstDpi)
                {
                    ScheduleAsyncCrossDpiRecheck(hwnd, hMonitor, work, visualBias, latestWidth, latestHeight);
                }
            }

            return CenterResult.Success(targetX, targetY, "Centered");
        }

        private static bool TryComputeTargetForMonitor(
            IntPtr hwnd,
            NativeMethods.RECT work,
            bool visualBias,
            out int targetX,
            out int targetY,
            out int visualWidth,
            out int visualHeight,
            out NativeMethods.RECT winRect)
        {
            targetX = 0;
            targetY = 0;
            visualWidth = 0;
            visualHeight = 0;

            if (!NativeMethods.GetWindowRect(hwnd, out winRect))
            {
                return false;
            }

            // Use DWMWA_EXTENDED_FRAME_BOUNDS to compensate for Win11 invisible shadow / resize borders
            NativeMethods.RECT visualRect;
            if (!NativeMethods.TryGetExtendedFrameBounds(hwnd, out visualRect))
            {
                visualRect = winRect;
            }

            int leftBorder = visualRect.Left - winRect.Left;
            int topBorder = visualRect.Top - winRect.Top;
            visualWidth = visualRect.Width;
            visualHeight = visualRect.Height;

            // Guard against absurd DWM offsets on malformed windows
            if (Math.Abs(leftBorder) > 64 || Math.Abs(topBorder) > 64)
            {
                leftBorder = 0;
                topBorder = 0;
                visualWidth = winRect.Width;
                visualHeight = winRect.Height;
            }

            int desiredVisualLeft = work.Left + (work.Width - visualWidth) / 2;
            int verticalSpare = work.Height - visualHeight;
            int desiredVisualTop = work.Top + (visualBias && verticalSpare > 0 ? (verticalSpare * 42) / 100 : verticalSpare / 2);

            // Clamp so oversized windows never push their title bar above the work area
            if (visualHeight > work.Height || desiredVisualTop < work.Top)
            {
                desiredVisualTop = work.Top;
            }
            if (visualWidth > work.Width || desiredVisualLeft < work.Left)
            {
                desiredVisualLeft = work.Left;
            }

            targetX = desiredVisualLeft - leftBorder;
            targetY = desiredVisualTop - topBorder;
            return true;
        }

        private static void ScheduleAsyncCrossDpiRecheck(
            IntPtr hwnd,
            IntPtr targetMonitor,
            NativeMethods.RECT work,
            bool visualBias,
            int previousVisualWidth,
            int previousVisualHeight)
        {
            Timer existing;
            if (PendingDpiTimers.TryGetValue(hwnd, out existing))
            {
                PendingDpiTimers.Remove(hwnd);
                existing.Stop();
                existing.Dispose();
            }

            Timer t = new Timer();
            t.Interval = AsyncCrossDpiDelayMs;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                PendingDpiTimers.Remove(hwnd);

                if (!NativeMethods.IsWindow(hwnd) ||
                    !NativeMethods.IsWindowVisible(hwnd) ||
                    NativeMethods.IsIconic(hwnd) ||
                    NativeMethods.IsZoomed(hwnd))
                {
                    return;
                }

                if (NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST) != targetMonitor)
                {
                    return;
                }

                int tx;
                int ty;
                int curW;
                int curH;
                NativeMethods.RECT curWinRect;
                if (!TryComputeTargetForMonitor(hwnd, work, visualBias, out tx, out ty, out curW, out curH, out curWinRect))
                {
                    return;
                }

                if (Math.Abs(curW - previousVisualWidth) > 2 || Math.Abs(curH - previousVisualHeight) > 2)
                {
                    uint flags = NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE;
                    if (NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, tx, ty, 0, 0, flags))
                    {
                        RecordPlacedPosition(hwnd, tx, ty);
                    }
                }
            };
            PendingDpiTimers[hwnd] = t;
            t.Start();
        }

        private static IntPtr ResolveTargetMonitor(IntPtr hwnd, TargetMonitorMode mode)
        {
            if (mode == TargetMonitorMode.PrimaryMonitor)
            {
                NativeMethods.POINT zero = new NativeMethods.POINT();
                return NativeMethods.MonitorFromPoint(zero, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
            }

            if (mode == TargetMonitorMode.CursorMonitor)
            {
                NativeMethods.POINT cursor;
                if (NativeMethods.GetCursorPos(out cursor))
                {
                    IntPtr mon = NativeMethods.MonitorFromPoint(cursor, NativeMethods.MONITOR_DEFAULTTONEAREST);
                    if (mon != IntPtr.Zero)
                    {
                        return mon;
                    }
                }
            }

            return NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        }
    }
}
