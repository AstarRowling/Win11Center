using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Win11Center
{
    internal sealed class AutoCenterWatcher : IDisposable
    {
        private const int DefaultDelayMs = 60;
        private const int SizeSettleDelayMs = 180;
        private const int DragCheckIntervalMs = 50;
        private const int MaxDragWaitAttempts = 8;

        private readonly Func<AppConfig> _getConfig;
        private readonly NativeMethods.WinEventDelegate _eventProc;
        private readonly HashSet<IntPtr> _seenWindows = new HashSet<IntPtr>();
        private readonly Dictionary<IntPtr, Timer> _pendingTimers = new Dictionary<IntPtr, Timer>();
        private readonly Dictionary<IntPtr, Timer> _settleTimers = new Dictionary<IntPtr, Timer>();
        private readonly Timer _cleanupTimer;

        private IntPtr _showHookHandle = IntPtr.Zero;
        private IntPtr _foregroundHookHandle = IntPtr.Zero;
        private IntPtr _lastForegroundHwnd = IntPtr.Zero;
        private bool _disposed;

        public bool IsRunning
        {
            get { return _showHookHandle != IntPtr.Zero || _foregroundHookHandle != IntPtr.Zero; }
        }

        public AutoCenterWatcher(Func<AppConfig> getConfig)
        {
            _getConfig = getConfig;
            _eventProc = new NativeMethods.WinEventDelegate(OnWinEvent);

            _cleanupTimer = new Timer();
            _cleanupTimer.Interval = 30000;
            _cleanupTimer.Tick += OnCleanupTick;
        }

        public void Start()
        {
            if (_disposed || IsRunning)
            {
                return;
            }

            // Snapshot already-open windows so enabling auto-center does not yank existing windows around
            SnapshotExistingWindows();
            _lastForegroundHwnd = NativeMethods.GetForegroundWindow();

            _showHookHandle = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_OBJECT_SHOW,
                NativeMethods.EVENT_OBJECT_SHOW,
                IntPtr.Zero,
                _eventProc,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            _foregroundHookHandle = NativeMethods.SetWinEventHook(
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                NativeMethods.EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero,
                _eventProc,
                0,
                0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);

            if (IsRunning)
            {
                _cleanupTimer.Start();
            }
        }

        public void Stop()
        {
            _cleanupTimer.Stop();
            ClearPendingTimers();

            if (_showHookHandle != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_showHookHandle);
                _showHookHandle = IntPtr.Zero;
            }

            if (_foregroundHookHandle != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(_foregroundHookHandle);
                _foregroundHookHandle = IntPtr.Zero;
            }

            _lastForegroundHwnd = IntPtr.Zero;
        }

        private void SnapshotExistingWindows()
        {
            _seenWindows.Clear();
            NativeMethods.EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
            {
                if (NativeMethods.IsWindowVisible(hWnd))
                {
                    _seenWindows.Add(hWnd);
                }
                return true;
            }, IntPtr.Zero);
        }

        private void OnWinEvent(
            IntPtr hWinEventHook,
            uint eventType,
            IntPtr hwnd,
            int idObject,
            int idChild,
            uint dwEventThread,
            uint dwmsEventTime)
        {
            if (_disposed || hwnd == IntPtr.Zero)
            {
                return;
            }

            if (idObject != NativeMethods.OBJID_WINDOW || idChild != NativeMethods.CHILDID_SELF)
            {
                return;
            }

            AppConfig cfg = _getConfig();
            if (cfg == null || !cfg.AutoCenterEnabled)
            {
                return;
            }

            // Must be top-level root window
            if (NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT) != hwnd)
            {
                return;
            }

            // Fast pre-filter on child style before scheduling delay timer
            uint style = NativeMethods.GetWindowLongUnsigned(hwnd, NativeMethods.GWL_STYLE);
            if ((style & NativeMethods.WS_CHILD) != 0)
            {
                return;
            }

            bool isFocusEvent = (eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND);
            if (isFocusEvent)
            {
                if (!cfg.AutoCenterOnFocus)
                {
                    _lastForegroundHwnd = hwnd;
                    return;
                }

                if (hwnd == _lastForegroundHwnd)
                {
                    return;
                }
                _lastForegroundHwnd = hwnd;

                ScheduleFocusCenter(hwnd);
                return;
            }

            // EVENT_OBJECT_SHOW: only handle first appearance of a new window
            if (_seenWindows.Contains(hwnd) || _pendingTimers.ContainsKey(hwnd))
            {
                return;
            }

            ScheduleNewWindowCenter(hwnd);
        }

        private void ScheduleNewWindowCenter(IntPtr hwnd)
        {
            CancelPendingTimer(hwnd);

            Timer t = new Timer();
            t.Interval = DefaultDelayMs;
            IntPtr targetHwnd = hwnd;
            t.Tick += delegate(object sender, EventArgs e)
            {
                t.Stop();
                t.Dispose();
                _pendingTimers.Remove(targetHwnd);
                ProcessNewWindowCandidate(targetHwnd);
            };
            _pendingTimers[hwnd] = t;
            t.Start();
        }

        private void ScheduleFocusCenter(IntPtr hwnd)
        {
            CancelPendingTimer(hwnd);

            NativeMethods.RECT initialRect;
            bool hasInitialRect = NativeMethods.GetWindowRect(hwnd, out initialRect);
            int dragWaitAttempts = 0;

            Timer t = new Timer();
            t.Interval = DefaultDelayMs;
            IntPtr targetHwnd = hwnd;
            t.Tick += delegate(object sender, EventArgs e)
            {
                if (_disposed || !NativeMethods.IsWindow(targetHwnd))
                {
                    CancelPendingTimer(targetHwnd);
                    return;
                }

                // Abort if focus already moved away to another window
                if (NativeMethods.GetForegroundWindow() != targetHwnd)
                {
                    CancelPendingTimer(targetHwnd);
                    return;
                }

                // If user is holding left mouse button (e.g. clicking titlebar to drag an unfocused window),
                // wait briefly and cancel if the window moves so we never yank it away mid-drag.
                bool leftBtnDown = (NativeMethods.GetAsyncKeyState((int)Keys.LButton) & 0x8000) != 0;
                if (leftBtnDown)
                {
                    NativeMethods.RECT curRect;
                    if (hasInitialRect && NativeMethods.GetWindowRect(targetHwnd, out curRect))
                    {
                        if (Math.Abs(curRect.Left - initialRect.Left) > 3 || Math.Abs(curRect.Top - initialRect.Top) > 3)
                        {
                            CancelPendingTimer(targetHwnd);
                            return;
                        }
                    }

                    dragWaitAttempts++;
                    if (dragWaitAttempts >= MaxDragWaitAttempts)
                    {
                        CancelPendingTimer(targetHwnd);
                        return;
                    }

                    t.Interval = DragCheckIntervalMs;
                    return;
                }

                CancelPendingTimer(targetHwnd);

                // Even if mouse was just released, cancel if user dragged the window to a new position
                NativeMethods.RECT finalRect;
                if (hasInitialRect && NativeMethods.GetWindowRect(targetHwnd, out finalRect))
                {
                    if (Math.Abs(finalRect.Left - initialRect.Left) > 3 || Math.Abs(finalRect.Top - initialRect.Top) > 3)
                    {
                        return;
                    }
                }

                ProcessFocusCandidate(targetHwnd);
            };
            _pendingTimers[hwnd] = t;
            t.Start();
        }

        private void ProcessNewWindowCandidate(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            {
                return;
            }

            AppConfig cfg = _getConfig();
            if (cfg == null || !cfg.AutoCenterEnabled)
            {
                return;
            }

            if (_seenWindows.Contains(hwnd))
            {
                return;
            }

            CenterResult result = WindowCenterEngine.CenterWindow(hwnd, cfg, true);
            if (result.Succeeded)
            {
                _seenWindows.Add(hwnd);
                ScheduleSizeSettleRecheck(hwnd, result.TargetX, result.TargetY);
            }
            else if (NativeMethods.IsWindowVisible(hwnd) && !NativeMethods.IsWindowCloaked(hwnd))
            {
                // If it was maximized, remember it so we don't keep retrying on show events
                if (NativeMethods.IsZoomed(hwnd))
                {
                    _seenWindows.Add(hwnd);
                }
            }
        }

        private void ProcessFocusCandidate(IntPtr hwnd)
        {
            if (_disposed || hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            {
                return;
            }

            AppConfig cfg = _getConfig();
            if (cfg == null || !cfg.AutoCenterEnabled || !cfg.AutoCenterOnFocus)
            {
                return;
            }

            CenterResult result = WindowCenterEngine.CenterWindow(hwnd, cfg, true);
            if (result.Succeeded)
            {
                _seenWindows.Add(hwnd);
            }
        }

        private void ScheduleSizeSettleRecheck(IntPtr hwnd, int placedX, int placedY)
        {
            CancelSettleTimer(hwnd);

            NativeMethods.RECT placedVisual;
            if (!NativeMethods.TryGetExtendedFrameBounds(hwnd, out placedVisual))
            {
                if (!NativeMethods.GetWindowRect(hwnd, out placedVisual))
                {
                    return;
                }
            }

            int initialW = placedVisual.Width;
            int initialH = placedVisual.Height;

            Timer t = new Timer();
            t.Interval = SizeSettleDelayMs;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                _settleTimers.Remove(hwnd);

                if (_disposed || !NativeMethods.IsWindow(hwnd) || !NativeMethods.IsWindowVisible(hwnd) ||
                    NativeMethods.IsIconic(hwnd) || NativeMethods.IsZoomed(hwnd))
                {
                    return;
                }

                // Never yank if user is currently dragging or already moved the window
                if ((NativeMethods.GetAsyncKeyState((int)Keys.LButton) & 0x8000) != 0)
                {
                    return;
                }

                AppConfig cfg = _getConfig();
                if (cfg == null || !cfg.AutoCenterEnabled)
                {
                    return;
                }

                NativeMethods.RECT curWin;
                if (!NativeMethods.GetWindowRect(hwnd, out curWin))
                {
                    return;
                }

                int expectedX = placedX;
                int expectedY = placedY;
                int latestX;
                int latestY;
                if (WindowCenterEngine.TryGetLastPlacedPosition(hwnd, out latestX, out latestY))
                {
                    expectedX = latestX;
                    expectedY = latestY;
                }

                if (Math.Abs(curWin.Left - expectedX) > 4 || Math.Abs(curWin.Top - expectedY) > 4)
                {
                    return;
                }

                NativeMethods.RECT curVisual;
                if (!NativeMethods.TryGetExtendedFrameBounds(hwnd, out curVisual))
                {
                    curVisual = curWin;
                }

                if (Math.Abs(curVisual.Width - initialW) > 4 || Math.Abs(curVisual.Height - initialH) > 4)
                {
                    WindowCenterEngine.CenterWindow(hwnd, cfg, true);
                }
            };
            _settleTimers[hwnd] = t;
            t.Start();
        }

        private void CancelSettleTimer(IntPtr hwnd)
        {
            Timer existing;
            if (_settleTimers.TryGetValue(hwnd, out existing))
            {
                _settleTimers.Remove(hwnd);
                existing.Stop();
                existing.Dispose();
            }
        }

        private void OnCleanupTick(object sender, EventArgs e)
        {
            WindowCenterEngine.PruneDeadPlacedPositions();
            if (_seenWindows.Count == 0)
            {
                return;
            }

            List<IntPtr> dead = new List<IntPtr>();
            foreach (IntPtr h in _seenWindows)
            {
                if (!NativeMethods.IsWindow(h))
                {
                    dead.Add(h);
                }
            }
            for (int i = 0; i < dead.Count; i++)
            {
                _seenWindows.Remove(dead[i]);
                WindowCenterEngine.ClearLastPlacedPosition(dead[i]);
            }
        }

        private void CancelPendingTimer(IntPtr hwnd)
        {
            Timer existing;
            if (_pendingTimers.TryGetValue(hwnd, out existing))
            {
                _pendingTimers.Remove(hwnd);
                existing.Stop();
                existing.Dispose();
            }
        }

        private void ClearPendingTimers()
        {
            foreach (KeyValuePair<IntPtr, Timer> pair in _pendingTimers)
            {
                pair.Value.Stop();
                pair.Value.Dispose();
            }
            _pendingTimers.Clear();

            foreach (KeyValuePair<IntPtr, Timer> pair in _settleTimers)
            {
                pair.Value.Stop();
                pair.Value.Dispose();
            }
            _settleTimers.Clear();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            Stop();
            _cleanupTimer.Dispose();
        }
    }
}
