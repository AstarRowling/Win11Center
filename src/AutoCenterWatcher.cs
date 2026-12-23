
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace Win11Center
{
    internal sealed class AutoCenterWatcher : IDisposable
    {
        private const int DelayMs = 60;
        private const int CandidateLifetimeMs = 500;
        private const int MaxPendingCandidates = 40;

        private sealed class Candidate
        {
            public WindowCenterEngine.WindowIdentity Identity;
            public NativeMethods.RECT InitialRect;
            public IntPtr Window;
            public bool First;
            public bool Focus;
            public bool Started;
            public bool Cancelled;
            public Timer Timer;
            public readonly Stopwatch Age = Stopwatch.StartNew();
        }

        private readonly Func<AppConfig> _getConfig;
        private readonly NativeMethods.WinEventDelegate _eventProc;
        private readonly Dictionary<IntPtr, WindowCenterEngine.WindowIdentity> _seen =
            new Dictionary<IntPtr, WindowCenterEngine.WindowIdentity>();
        private readonly Dictionary<IntPtr, Candidate> _pending = new Dictionary<IntPtr, Candidate>();
        private readonly Timer _maintenance;
        private readonly uint _ownPid;
        private IntPtr _showHook;
        private IntPtr _focusHook;
        private IntPtr _destroyHook;
        private IntPtr _dragHook;
        private IntPtr _lastForeground;
        private bool _active;
        private bool _disposed;

        public event Action CapabilityChanged;
        public bool WatchesShow { get { return _showHook != IntPtr.Zero; } }
        public bool WatchesFocus { get { return _focusHook != IntPtr.Zero; } }
        public bool WatchesLifetime { get { return _destroyHook != IntPtr.Zero && _dragHook != IntPtr.Zero; } }

        public AutoCenterWatcher(Func<AppConfig> getConfig)
        {
            _getConfig = getConfig;
            _eventProc = OnWinEvent;
            using (Process self = Process.GetCurrentProcess()) _ownPid = (uint)self.Id;
            _maintenance = new Timer { Interval = 3000 };
            _maintenance.Tick += Maintain;
        }

        public void Start()
        {
            if (_disposed) return;
            if (!_active)
            {
                _active = true;
                _seen.Clear();
                NativeMethods.EnumWindows(delegate(IntPtr hwnd, IntPtr data)
                {
                    if (NativeMethods.IsWindowVisible(hwnd)) MarkSeen(hwnd);
                    return true;
                }, IntPtr.Zero);
                _lastForeground = NativeMethods.GetForegroundWindow();
            }
            RefreshHooks();
            _maintenance.Start();
        }

        public void Stop()
        {
            _active = false;
            InvalidatePolicy();
            _seen.Clear();
            RefreshHooks();
            if (!_disposed) _maintenance.Start();
        }

        public void InvalidatePolicy()
        {
            foreach (Candidate candidate in new List<Candidate>(_pending.Values)) Complete(candidate, true);
            WindowCenterEngine.CancelAutomaticRequests();
        }

        private void RefreshHooks()
        {
            bool show = WatchesShow, focus = WatchesFocus, lifetime = WatchesLifetime;
            ConfigureHook(ref _showHook, NativeMethods.EVENT_OBJECT_SHOW, _active, NativeMethods.WINEVENT_SKIPOWNPROCESS);
            ConfigureHook(ref _focusHook, NativeMethods.EVENT_SYSTEM_FOREGROUND, _active && _getConfig().AutoCenterOnFocus, 0);
            if (!focus && WatchesFocus) _lastForeground = NativeMethods.GetForegroundWindow();
            ConfigureHook(ref _destroyHook, NativeMethods.EVENT_OBJECT_DESTROY, !_disposed, 0);
            ConfigureHook(ref _dragHook, NativeMethods.EVENT_SYSTEM_MOVESIZESTART, !_disposed, 0);
            if ((show != WatchesShow || focus != WatchesFocus || lifetime != WatchesLifetime) && CapabilityChanged != null)
                CapabilityChanged();
        }

        private void ConfigureHook(ref IntPtr hook, uint eventId, bool enabled, uint flags)
        {
            if (enabled && hook == IntPtr.Zero)
                hook = NativeMethods.SetWinEventHook(eventId, eventId, IntPtr.Zero, _eventProc, 0, 0,
                    flags | NativeMethods.WINEVENT_OUTOFCONTEXT);
            if (!enabled && hook != IntPtr.Zero)
            {
                NativeMethods.UnhookWinEvent(hook);
                hook = IntPtr.Zero;
            }
        }

        private void OnWinEvent(IntPtr hook, uint eventType, IntPtr hwnd, int objectId, int childId, uint thread, uint eventTime)
        {
            if (_disposed || hwnd == IntPtr.Zero || objectId != NativeMethods.OBJID_WINDOW || childId != NativeMethods.CHILDID_SELF)
                return;
            if (eventType == NativeMethods.EVENT_OBJECT_DESTROY)
            {
                _seen.Remove(hwnd);
                CancelWindow(hwnd, false);
                if (_lastForeground == hwnd) _lastForeground = IntPtr.Zero;
                return;
            }
            if (eventType == NativeMethods.EVENT_SYSTEM_MOVESIZESTART)
            {
                CancelWindow(hwnd, true);
                return;
            }
            if (!_active || !WatchesLifetime || NativeMethods.GetAncestor(hwnd, NativeMethods.GA_ROOT) != hwnd) return;

            bool focus = eventType == NativeMethods.EVENT_SYSTEM_FOREGROUND;
            if (focus)
            {
                if (hook != _focusHook || hwnd == _lastForeground) return;
                _lastForeground = hwnd;
            }
            else if (hook != _showHook || WasSeen(hwnd)) return;

            WindowCenterEngine.WindowIdentity identity = new WindowCenterEngine.WindowIdentity(hwnd);
            if (identity.Pid == _ownPid || identity.Thread == 0) return;
            Candidate candidate;
            if (_pending.TryGetValue(hwnd, out candidate))
            {
                if (candidate.Identity.Matches(hwnd))
                {
                    candidate.First |= !focus;
                    candidate.Focus |= focus;
                    return;
                }
                Complete(candidate, true);
                WindowCenterEngine.Cancel(hwnd);
            }
            if (_pending.Count >= MaxPendingCandidates) return;

            NativeMethods.RECT initial;
            if (!NativeMethods.GetWindowRect(hwnd, out initial)) return;
            candidate = new Candidate
            {
                Window = hwnd, Identity = identity, InitialRect = initial, First = !focus, Focus = focus,
                Timer = new Timer { Interval = DelayMs }
            };
            candidate.Timer.Tick += delegate { ProcessCandidate(candidate); };
            _pending.Add(hwnd, candidate);
            candidate.Timer.Start();
        }

        public void CancelWindow(IntPtr hwnd, bool rememberFirst)
        {
            Candidate candidate;
            if (_pending.TryGetValue(hwnd, out candidate))
            {
                if (rememberFirst && candidate.Identity.Matches(hwnd)) MarkSeen(hwnd);
                Complete(candidate, true);
            }
            WindowCenterEngine.Cancel(hwnd);
        }

        private void ProcessCandidate(Candidate candidate)
        {
            IntPtr hwnd = candidate.Window;
            if (!StillAllowed(candidate) || candidate.Age.ElapsedMilliseconds > CandidateLifetimeMs)
            {
                if (candidate.First && candidate.Identity.Matches(hwnd)) MarkSeen(hwnd);
                Complete(candidate, true);
                return;
            }
            NativeMethods.RECT current;
            if (!NativeMethods.GetWindowRect(hwnd, out current) ||
                !WindowCenterEngine.SamePosition(current, candidate.InitialRect))
            {
                if (candidate.First && candidate.Identity.Matches(hwnd)) MarkSeen(hwnd);
                Complete(candidate, true);
                return;
            }
            if (WindowCenterEngine.LeftButtonDown || candidate.Started) return;

            candidate.Timer.Stop();
            candidate.Started = true;
            WindowCenterEngine.RequestCenter(hwnd, _getConfig(), true, () => StillAllowed(candidate), result =>
            {
                if (result.Retryable && candidate.Age.ElapsedMilliseconds < CandidateLifetimeMs)
                {
                    candidate.Started = false;
                    candidate.Timer.Start();
                    return;
                }
                if ((candidate.First || result.Succeeded) && candidate.Identity.Matches(hwnd)) MarkSeen(hwnd);
                Complete(candidate, false);
            });
        }

        private bool StillAllowed(Candidate candidate)
        {
            AppConfig config = _getConfig();
            return !_disposed && _active && config.AutoCenterEnabled && !candidate.Cancelled &&
                candidate.Identity.Matches(candidate.Window) &&
                (candidate.First || (candidate.Focus && config.AutoCenterOnFocus &&
                                     NativeMethods.GetForegroundWindow() == candidate.Window));
        }

        private void Complete(Candidate candidate, bool cancel)
        {
            candidate.Cancelled = cancel;
            candidate.Timer.Dispose();
            _pending.Remove(candidate.Window);
        }

        private bool WasSeen(IntPtr hwnd)
        {
            WindowCenterEngine.WindowIdentity identity;
            return _seen.TryGetValue(hwnd, out identity) && identity.Matches(hwnd);
        }

        private void MarkSeen(IntPtr hwnd)
        {
            _seen[hwnd] = new WindowCenterEngine.WindowIdentity(hwnd);
        }

        private void Maintain(object sender, EventArgs e)
        {
            RefreshHooks();
            foreach (IntPtr hwnd in new List<IntPtr>(_seen.Keys))
                if (!WasSeen(hwnd)) _seen.Remove(hwnd);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop();
            _maintenance.Dispose();
        }
    }
}
