using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Timer = System.Windows.Forms.Timer;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Win11Center
{
    internal sealed class CenterResult
    {
        public bool Succeeded;
        public bool Skipped;
        public bool AccessDenied;
        public bool Retryable;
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

        private const int TimeoutMs = 400;
        private const int StableMs = 45;
        private const int SettleMs = 180;
        private const int MaxRequests = 12;
        private const int MaxNativeWorkers = 4;
        private const uint MoveFlags = NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE;
        private static readonly Dictionary<IntPtr, MoveRequest> Requests = new Dictionary<IntPtr, MoveRequest>();
        private static int _nativeWorkers;
        private static long _nextSequence;

        internal struct WindowIdentity
        {
            public readonly uint Pid;
            public readonly uint Thread;

            public WindowIdentity(IntPtr hwnd)
            {
                uint pid;
                Thread = NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
                Pid = pid;
            }

            public bool Matches(IntPtr hwnd)
            {
                WindowIdentity current = new WindowIdentity(hwnd);
                return Thread != 0 && Thread == current.Thread && Pid == current.Pid;
            }
        }

        public static bool LeftButtonDown
        {
            get { return (NativeMethods.GetAsyncKeyState((int)Keys.LButton) & 0x8000) != 0; }
        }

        public static bool SamePosition(NativeMethods.RECT a, NativeMethods.RECT b)
        {
            return Math.Abs(a.Left - b.Left) <= 1 && Math.Abs(a.Top - b.Top) <= 1;
        }

        public static void Cancel(IntPtr hwnd)
        {
            MoveRequest request;
            if (Requests.TryGetValue(hwnd, out request)) request.End(null);
        }

        public static void CancelAutomaticRequests()
        {
            foreach (MoveRequest request in new List<MoveRequest>(Requests.Values))
                if (request.Automatic) request.End(null);
        }

        public static void CancelAllPendingRequests()
        {
            foreach (MoveRequest request in new List<MoveRequest>(Requests.Values)) request.End(null);
        }

        public static void RequestCenter(IntPtr hwnd, AppConfig config, bool automatic, Func<bool> stillAllowed,
            Action<CenterResult> completed)
        {
            Cancel(hwnd);
            FilterDecision decision = WindowFilter.EvaluateWindow(hwnd, config, automatic);
            if (!decision.Allowed)
            {
                CenterResult result = CenterResult.Skip(decision.Reason);
                result.Retryable = decision.Retryable;
                if (completed != null) completed(result);
                return;
            }
            if (Requests.Count >= MaxRequests)
            {
                CenterResult result = CenterResult.Skip("Too many pending window requests");
                result.Retryable = automatic;
                if (completed != null) completed(result);
                return;
            }

            MoveRequest request = new MoveRequest(hwnd, ++_nextSequence, config, automatic, stillAllowed, completed);
            Requests.Add(hwnd, request);
            request.Start();
        }

        // Used for settings preview and self-test, where the window belongs to this UI thread.
        public static CenterResult CenterWindow(IntPtr hwnd, AppConfig config, bool isAutoMode)
        {
            Cancel(hwnd);
            WindowIdentity identity = new WindowIdentity(hwnd);
            if (identity.Thread != NativeMethods.GetCurrentThreadId())
            {
                RequestCenter(hwnd, config, isAutoMode, null, null);
                return CenterResult.Skip("Move pending confirmation");
            }
            FilterDecision decision = WindowFilter.EvaluateWindow(hwnd, config, isAutoMode);
            if (!decision.Allowed) return CenterResult.Skip(decision.Reason);
            if (NativeMethods.IsZoomed(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
                if (NativeMethods.IsZoomed(hwnd)) return CenterResult.Fail("Window did not restore", false);
            }

            IntPtr monitor = ResolveTargetMonitor(hwnd, config.MonitorMode);
            NativeMethods.RECT rect, sized, work;
            int x, y, width, height;
            if (!TryGetWorkArea(monitor, out work) ||
                !TryComputeTargetForMonitor(hwnd, work, config.VisualCenterBias, out x, out y, out width, out height, out rect))
                return CenterResult.Fail("Unable to read target work area or window geometry", false);

            if (AtTarget(rect, x, y)) return CenterResult.Success(rect.Left, rect.Top, "Already centered");
            if (!NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, MoveFlags)) return MoveFailed();

            int afterWidth, afterHeight;
            if (!TryComputeTargetForMonitor(hwnd, work, config.VisualCenterBias, out x, out y, out afterWidth, out afterHeight, out sized))
                return CenterResult.Fail("Unable to verify window position", false);
            if (!AtTarget(sized, x, y) && (width != afterWidth || height != afterHeight))
            {
                if (!NativeMethods.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, MoveFlags)) return MoveFailed();
                if (!TryComputeTargetForMonitor(hwnd, work, config.VisualCenterBias, out x, out y, out afterWidth, out afterHeight, out sized))
                    return CenterResult.Fail("Unable to verify window correction", false);
            }
            return AtTarget(sized, x, y) ? CenterResult.Success(sized.Left, sized.Top, "Centered") :
                CenterResult.Fail("Window constrained or rejected its requested position", false);
        }

        private static bool AtTarget(NativeMethods.RECT rect, int x, int y)
        {
            return Math.Abs(rect.Left - x) <= 1 && Math.Abs(rect.Top - y) <= 1;
        }

        private static bool TryGetWorkArea(IntPtr monitor, out NativeMethods.RECT work)
        {
            NativeMethods.MONITORINFO info = new NativeMethods.MONITORINFO();
            info.cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO));
            bool ok = monitor != IntPtr.Zero && NativeMethods.GetMonitorInfo(monitor, ref info);
            work = info.rcWork;
            return ok;
        }

        private static CenterResult MoveFailed()
        {
            int error = Marshal.GetLastWin32Error();
            return CenterResult.Fail("SetWindowPos failed with Win32 error " + error, error == 5);
        }

        private sealed class MoveRequest
        {
            private readonly IntPtr _hwnd;
            private readonly long _sequence;
            private readonly WindowIdentity _identity;
            private readonly AppConfig _config;
            private readonly Func<bool> _stillAllowed;
            private readonly Timer _timer;
            private readonly Stopwatch _clock = Stopwatch.StartNew();
            private readonly IntPtr _monitor;
            private readonly bool _settle;
            private Action<CenterResult> _completed;
            private NativeMethods.RECT _startingRect;
            private NativeMethods.RECT _placedRect;
            private Task<CenterResult> _probe;
            private Task<CenterResult> _operation;
            private volatile bool _cancelled;
            private long _confirmedSince = -1;
            private bool _restoring;
            private bool _movePosted;
            private bool _correcting;
            private bool _settling;
            private int _requestedX, _requestedY;

            public readonly bool Automatic;

            public MoveRequest(IntPtr hwnd, long sequence, AppConfig config, bool automatic, Func<bool> stillAllowed,
                Action<CenterResult> complete)
            {
                _hwnd = hwnd;
                _sequence = sequence;
                _identity = new WindowIdentity(hwnd);
                _config = config;
                Automatic = automatic;
                _stillAllowed = stillAllowed;
                _completed = complete;
                _monitor = ResolveTargetMonitor(hwnd, config.MonitorMode);
                _settle = automatic || _monitor != NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                _timer = new Timer { Interval = 20 };
                _timer.Tick += OnTick;
            }

            public void Start()
            {
                if (!NativeMethods.GetWindowRect(_hwnd, out _startingRect))
                {
                    End(CenterResult.Fail("Unable to read starting position", false));
                    return;
                }

                if (_identity.Thread != NativeMethods.GetCurrentThreadId())
                {

                    _probe = RunNative(delegate
                    {
                        IntPtr result;
                        // Probe before dispatch so an already hung window is never given a move.
                        if (_cancelled || !_identity.Matches(_hwnd) ||
                            NativeMethods.SendMessageTimeout(_hwnd, 0, IntPtr.Zero, IntPtr.Zero,
                                0x0002 | 0x0020, 160, out result) == IntPtr.Zero)
                            return CenterResult.Fail("Window is not responding", false);
                        return null;
                    });
                }
                _timer.Start();
            }

            public void End(CenterResult result)
            {
                MoveRequest active;
                if (!Requests.TryGetValue(_hwnd, out active) || active._sequence != _sequence) return;
                _cancelled = true;
                Requests.Remove(_hwnd);
                _timer.Dispose();
                if (result != null) Report(result);
            }

            private void Report(CenterResult result)
            {
                Action<CenterResult> complete = _completed;
                _completed = null;
                if (complete != null) complete(result);
            }

            private bool IsCurrent()
            {
                MoveRequest active;
                return Requests.TryGetValue(_hwnd, out active) && active._sequence == _sequence &&
                    _identity.Matches(_hwnd) && NativeMethods.IsWindowVisible(_hwnd) &&
                    !NativeMethods.IsIconic(_hwnd) && (_stillAllowed == null || _stillAllowed());
            }

            private void OnTick(object sender, EventArgs e)
            {
                if (!IsCurrent() || ((Automatic || _settling || _correcting) && LeftButtonDown))
                {
                    End(CenterResult.Skip("Window request superseded or cancelled"));
                    return;
                }
                if (_clock.ElapsedMilliseconds > TimeoutMs)
                {
                    End(CenterResult.Fail(_restoring ? "Window did not restore" :
                        _movePosted ? "Window constrained or did not confirm its requested position" : "Window did not respond", false));
                    return;
                }

                if (!ReadNativeResult(ref _probe) || !ReadNativeResult(ref _operation)) return;

                if (_restoring && NativeMethods.IsZoomed(_hwnd)) return;

                NativeMethods.RECT work, rect;
                int x, y, width, height;
                if (!TryGetWorkArea(_monitor, out work) ||
                    !TryComputeTargetForMonitor(_hwnd, work, _config.VisualCenterBias, out x, out y, out width, out height, out rect))
                {
                    End(CenterResult.Fail("Target monitor or window geometry unavailable", false));
                    return;
                }

                if (_settling)
                {
                    if (!SamePosition(rect, _placedRect)) { End(null); return; }
                    if (_clock.ElapsedMilliseconds < SettleMs) return;
                    if (rect.Width == _placedRect.Width && rect.Height == _placedRect.Height) { End(null); return; }
                    _settling = false;
                    _correcting = true;
                    _movePosted = false;
                    _startingRect = rect;
                    _confirmedSince = -1;
                    _clock.Restart();
                }

                if (!_movePosted)
                {
                    if (!_restoring && !SamePosition(rect, _startingRect))
                    {
                        End(CenterResult.Skip("Window moved before centering"));
                        return;
                    }
                    FilterDecision decision = WindowFilter.EvaluateWindow(_hwnd, _config, Automatic);
                    if (!decision.Allowed) { End(CenterResult.Skip(decision.Reason)); return; }
                    if (NativeMethods.IsZoomed(_hwnd))
                    {
                        _restoring = true;
                        Dispatch(rect, x, y, true);
                        return;
                    }
                    _restoring = false;
                    if (AtTarget(rect, x, y))
                    {
                        Confirm(rect, "Already centered");
                        return;
                    }
                    Dispatch(rect, x, y, false);
                    return;
                }

                if (AtTarget(rect, x, y))
                {
                    if (_confirmedSince < 0) _confirmedSince = _clock.ElapsedMilliseconds;
                    if (_clock.ElapsedMilliseconds - _confirmedSince >= StableMs) Confirm(rect, "Centered");
                    return;
                }

                _confirmedSince = -1;
                // Correct an immediate size change only when the first requested position was reached.
                if (!_correcting && AtTarget(rect, _requestedX, _requestedY) && (x != _requestedX || y != _requestedY))
                {
                    if (LeftButtonDown) { End(CenterResult.Skip("Window is being dragged")); return; }
                    FilterDecision decision = WindowFilter.EvaluateWindow(_hwnd, _config, Automatic);
                    if (!decision.Allowed) { End(CenterResult.Skip(decision.Reason)); return; }
                    _correcting = true;
                    Dispatch(rect, x, y, false);
                }
            }


            private Task<CenterResult> RunNative(Func<CenterResult> action)
            {
                if (Interlocked.Increment(ref _nativeWorkers) > MaxNativeWorkers)
                {
                    Interlocked.Decrement(ref _nativeWorkers);
                    CenterResult busy = CenterResult.Skip("Window worker limit reached");
                    busy.Retryable = Automatic;
                    return Task.FromResult(busy);
                }
                return Task.Factory.StartNew(() =>
                {
                    try { return action(); }
                    finally { Interlocked.Decrement(ref _nativeWorkers); }
                });
            }

            private bool ReadNativeResult(ref Task<CenterResult> operation)
            {
                if (operation == null) return true;
                if (!operation.IsCompleted) return false;
                CenterResult error = operation.Status == TaskStatus.RanToCompletion ? operation.Result :
                    CenterResult.Fail("Window operation did not complete", false);
                operation = null;
                if (error == null) return true;
                End(error);
                return false;
            }

            private void Dispatch(NativeMethods.RECT expected, int x, int y, bool restore)
            {
                if (!restore)
                {
                    _requestedX = x;
                    _requestedY = y;
                    _movePosted = true;
                }
                Func<CenterResult> send = delegate
                {
                    NativeMethods.RECT position;
                    if (_cancelled || !_identity.Matches(_hwnd) ||
                        !NativeMethods.GetWindowRect(_hwnd, out position) || !SamePosition(position, expected) ||
                        ((Automatic || _correcting) && LeftButtonDown) || _cancelled)
                        return CenterResult.Skip("Window moved or request was cancelled");

                    if (restore)
                    {
                        return NativeMethods.ShowWindowAsync(_hwnd, NativeMethods.SW_RESTORE) ? null :
                            CenterResult.Fail("Unable to request window restore", Marshal.GetLastWin32Error() == 5);
                    }
                    return NativeMethods.SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0,
                        MoveFlags | NativeMethods.SWP_ASYNCWINDOWPOS) ? null : MoveFailed();
                };

                // A background thread has no shared WinForms input queue with the target.
                if (_identity.Thread != NativeMethods.GetCurrentThreadId()) _operation = RunNative(send);
                else
                {
                    CenterResult error = send();
                    if (error != null) End(error);
                }
            }

            private void Confirm(NativeMethods.RECT rect, string message)
            {
                CenterResult result = CenterResult.Success(rect.Left, rect.Top, message);
                if (_settle && !_correcting)
                {
                    _placedRect = rect;
                    _settling = true;
                    _clock.Restart();
                    Report(result);
                }
                else End(result);
            }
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
