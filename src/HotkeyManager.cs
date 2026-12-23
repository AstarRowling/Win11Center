using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Win11Center
{
    internal sealed class HotkeyManager : IDisposable
    {
        public const string MessageHostCaption = "Win11Center_MessageHost";
        public const int HotkeyIdCenter = 1001;

        private const int WM_APP_HOOK_TRIGGER = NativeMethods.WM_APP + 1;
        private const int WM_APP_RESET_HOOK_STATE = NativeMethods.WM_APP + 2;
        private const int WM_APP_RESUME_DISPATCH = NativeMethods.WM_APP + 3;
        private const long MaxSingleTapDurationMs = 400;
        private const long MaxModifierComboDurationMs = 600;

        private sealed class MessageWindow : NativeWindow, IDisposable
        {
            private readonly Action<int, bool> _onHotkey;
            private readonly Action<IntPtr> _onRawInput;
            private readonly uint _showSettingsMsg;
            private readonly Action _onShowSettings;
            private readonly Action<bool> _onResetHookState;
            private readonly Action<int> _onResumeDispatch;

            public MessageWindow(
                Action<int, bool> onHotkey,
                Action<IntPtr> onRawInput,
                uint showSettingsMsg,
                Action onShowSettings,
                Action<bool> onResetHookState, Action<int> onResumeDispatch, string userSuffix)
            {
                _onHotkey = onHotkey;
                _onRawInput = onRawInput;
                _showSettingsMsg = showSettingsMsg;
                _onShowSettings = onShowSettings;
                _onResetHookState = onResetHookState;
                _onResumeDispatch = onResumeDispatch;

                CreateParams cp = new CreateParams();
                cp.Caption = MessageHostCaption + userSuffix;
                CreateHandle(cp);
                NativeMethods.TryAllowWindowMessage(Handle, _showSettingsMsg);
            }

            protected override void WndProc(ref Message m)
            {
                if (m.Msg == NativeMethods.WM_HOTKEY || m.Msg == WM_APP_HOOK_TRIGGER)
                {
                    int id = m.WParam.ToInt32();
                    if (_onHotkey != null)
                    {
                        _onHotkey(id, m.Msg == WM_APP_HOOK_TRIGGER);
                    }
                }
                else if (m.Msg == NativeMethods.WM_INPUT)
                {
                    if (_onRawInput != null)
                    {
                        _onRawInput(m.LParam);
                    }
                }
                else if (m.Msg == WM_APP_RESET_HOOK_STATE)
                {
                    if (_onResetHookState != null)
                    {
                        _onResetHookState(m.WParam != IntPtr.Zero);
                    }
                }
                else if (m.Msg == WM_APP_RESUME_DISPATCH)
                {
                    _onResumeDispatch(m.WParam.ToInt32());
                }
                else if (_showSettingsMsg != 0 && (uint)m.Msg == _showSettingsMsg)
                {
                    if (_onShowSettings != null)
                    {
                        _onShowSettings();
                        m.Result = new IntPtr(1);
                        return;
                    }
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero)
                {
                    DestroyHandle();
                }
            }
        }

        private readonly MessageWindow _window;
        private readonly HashSet<int> _registeredIds = new HashSet<int>();
        private readonly NativeMethods.LowLevelKeyboardProc _kbdProc;

        private IntPtr _kbdHook = IntPtr.Zero;
        private bool _rawMouseRegistered;
        private HotkeyBinding _hookCenterBinding;

        private readonly HashSet<Keys> _pressedMods = new HashSet<Keys>();
        private readonly HashSet<Keys> _chordMods = new HashSet<Keys>();
        private bool _chordInvalidated;
        private long _chordStartTimestamp;
        private int _bindingGeneration = HotkeyIdCenter;
        private bool _dispatchPaused;
        private int _dispatchCycle;
        private int _pendingHookTriggerId;
        private Timer _recoveryTimer;
        private int _recoveryAttempts;
        private bool _pendingHookTriggerCanceled;
        private bool _subscribedSystemEvents;
        private bool _disposed;

        public event Action<string> BindingStatusChanged;
        public event Action CenterHotkeyPressed;
        public event Action ShowSettingsRequested;

        public HotkeyManager(uint showSettingsMessageId, string userSuffix = "")
        {
            _kbdProc = KeyboardHookCallback;
            _window = new MessageWindow(OnHotkey, OnRawInput, showSettingsMessageId, OnShowSettings, OnResetHookState, OnResumeDispatch, userSuffix);
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            _subscribedSystemEvents = true;
        }

        public int LastWin32Error { get; private set; }

        public bool IsActive { get { return _registeredIds.Count > 0 || (_kbdHook != IntPtr.Zero && _rawMouseRegistered); } }

        public void PauseDispatch(bool paused)
        {
            _dispatchPaused = true;
            int cycle = unchecked(++_dispatchCycle);
            _pendingHookTriggerId = 0;
            _pressedMods.Clear();
            _chordMods.Clear();
            _chordInvalidated = false;
            // Resume after any hotkey messages already queued while the form was open.
            if (!paused && !NativeMethods.PostMessage(_window.Handle, WM_APP_RESUME_DISPATCH, new IntPtr(cycle), IntPtr.Zero))
                _dispatchPaused = false;
        }

        private void OnResumeDispatch(int cycle)
        {
            if (!_disposed && cycle == _dispatchCycle) _dispatchPaused = false;
        }

        public bool ApplyBinding(HotkeyBinding centerBinding, out string errorMessage)
        {
            errorMessage = string.Empty;
            LastWin32Error = 0;
            UnregisterAll();

            List<string> errors = new List<string>();
            bool needHook = false;

            if (centerBinding != null && !centerBinding.IsEmpty)
            {
                if (centerBinding.UsesLowLevelHook)
                {
                    _hookCenterBinding = centerBinding.Clone();
                    needHook = true;
                }
                else
                {
                    int err;
                    if (!RegisterSingle(_bindingGeneration, centerBinding, out err))
                    {
                        LastWin32Error = err;
                        errors.Add(FormatRegisterError("居中快捷键", centerBinding, err));
                    }
                }
            }

            if (needHook)
            {
                int hookErr;
                if (!InstallKeyboardHook(out hookErr))
                {
                    LastWin32Error = hookErr;
                    errors.Add("全局键盘监听注册失败（系统错误码 " + hookErr + "），请尝试更换为常规组合键（如 Alt + G）。");
                }
                else
                {
                    if (!RegisterMouseRawInput())
                    {
                        LastWin32Error = Marshal.GetLastWin32Error();
                        errors.Add("鼠标输入监听注册失败（系统错误码 " + LastWin32Error + "），已停用修饰键快捷键。");
                    }
                }
            }

            if (errors.Count > 0)
            {
                errorMessage = string.Join(Environment.NewLine, errors.ToArray());
                UnregisterAll();
                return false;
            }

            return true;
        }

        private static string FormatRegisterError(string label, HotkeyBinding binding, int err)
        {
            if (err == 1409)
            {
                return label + " (" + binding.ToDisplayString() + ") 已被系统或其他程序占用，请更换组合键。";
            }
            return label + " (" + binding.ToDisplayString() + ") 注册失败（系统错误码 " + err + "），请更换其他组合键。";
        }

        private bool RegisterSingle(int id, HotkeyBinding binding, out int win32Error)
        {
            win32Error = 0;
            uint mods = binding.Modifiers | NativeMethods.MOD_NOREPEAT;
            uint vk = (uint)(binding.Key & Keys.KeyCode);
            bool ok = NativeMethods.RegisterHotKey(_window.Handle, id, mods, vk);
            if (ok)
            {
                _registeredIds.Add(id);
            }
            else
            {
                win32Error = Marshal.GetLastWin32Error();
            }
            return ok;
        }

        private bool InstallKeyboardHook(out int win32Error)
        {
            win32Error = 0;
            if (_kbdHook != IntPtr.Zero)
            {
                return true;
            }

            IntPtr hMod = NativeMethods.GetModuleHandle(null);
            _kbdHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _kbdProc, hMod, 0);
            if (_kbdHook == IntPtr.Zero)
            {
                win32Error = Marshal.GetLastWin32Error();
                return false;
            }
            return true;
        }

        private void UninstallKeyboardHook()
        {
            if (_kbdHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_kbdHook);
                _kbdHook = IntPtr.Zero;
            }
        }

        private bool RegisterMouseRawInput()
        {
            if (_rawMouseRegistered) return true;
            if (_window.Handle == IntPtr.Zero) return false;

            NativeMethods.RAWINPUTDEVICE[] rid = new NativeMethods.RAWINPUTDEVICE[1];
            rid[0].usUsagePage = 0x01; // Generic Desktop Controls
            rid[0].usUsage = 0x02;     // Mouse
            rid[0].dwFlags = NativeMethods.RIDEV_INPUTSINK;
            rid[0].hwndTarget = _window.Handle;

            _rawMouseRegistered = NativeMethods.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTDEVICE)));
            return _rawMouseRegistered;
        }

        private void UnregisterMouseRawInput()
        {
            if (!_rawMouseRegistered)
            {
                return;
            }

            NativeMethods.RAWINPUTDEVICE[] rid = new NativeMethods.RAWINPUTDEVICE[1];
            rid[0].usUsagePage = 0x01;
            rid[0].usUsage = 0x02;
            rid[0].dwFlags = NativeMethods.RIDEV_REMOVE;
            rid[0].hwndTarget = IntPtr.Zero;

            NativeMethods.RegisterRawInputDevices(rid, 1, (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTDEVICE)));
            _rawMouseRegistered = false;
        }

        private void OnRawInput(IntPtr hRawInput)
        {
            if (_pressedMods.Count == 0 && _pendingHookTriggerId == 0)
            {
                return;
            }

            NativeMethods.RAWINPUT_MOUSE data = new NativeMethods.RAWINPUT_MOUSE();
            uint size = (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUT_MOUSE));
            uint headerSize = (uint)Marshal.SizeOf(typeof(NativeMethods.RAWINPUTHEADER));
            uint res = NativeMethods.GetRawInputData(hRawInput, NativeMethods.RID_INPUT, ref data, ref size, headerSize);
            if (res != unchecked((uint)-1) && data.header.dwType == NativeMethods.RIM_TYPEMOUSE)
            {
                // Any mouse button press/release or vertical/horizontal wheel cancels modifier tap
                if (data.mouse.usButtonFlags != 0)
                {
                    _chordInvalidated = true;
                    if (_pendingHookTriggerId != 0)
                    {
                        _pendingHookTriggerCanceled = true;
                    }
                }
            }
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                int msg = wParam.ToInt32();
                bool isDown = msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN;
                bool isUp = msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP;

                if (isDown || isUp)
                {
                    NativeMethods.KBDLLHOOKSTRUCT kb =
                        (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));

                    if ((kb.flags & NativeMethods.LLKHF_INJECTED) == 0)
                    {
                        Keys modKey;
                        bool isMod = TryMapSpecificModifierVk(kb.vkCode, out modKey);

                        if (isDown)
                        {
                            HandleHookKeyDown(isMod, modKey);
                        }
                        else if (isMod)
                        {
                            HandleHookModifierUp(modKey);
                        }
                    }
                }
            }

            return NativeMethods.CallNextHookEx(_kbdHook, nCode, wParam, lParam);
        }

        private void HandleHookKeyDown(bool isMod, Keys modKey)
        {
            PurgeStalePressedModifiers(isMod ? modKey : Keys.None);

            if (isMod)
            {
                if (_pressedMods.Count == 0)
                {
                    _chordMods.Clear();
                    _chordInvalidated = IsAnyMouseButtonDown();
                    _chordStartTimestamp = Stopwatch.GetTimestamp();
                }
                _pressedMods.Add(modKey);
                _chordMods.Add(modKey);
            }
            else if (_pressedMods.Count > 0)
            {
                _chordInvalidated = true;
            }
        }

        private void HandleHookModifierUp(Keys modKey)
        {
            _pressedMods.Remove(modKey);
            PurgeStalePressedModifiers(Keys.None);

            if (_pressedMods.Count > 0)
            {
                return;
            }

            if (!_chordInvalidated && _chordMods.Count > 0 && !IsAnyMouseButtonDown())
            {
                long elapsedMs = (Stopwatch.GetTimestamp() - _chordStartTimestamp) * 1000L / Stopwatch.Frequency;

                if (_chordMods.Count == 1)
                {
                    if (elapsedMs <= MaxSingleTapDurationMs)
                    {
                        Keys tapped = Keys.None;
                        foreach (Keys k in _chordMods)
                        {
                            tapped = k;
                            break;
                        }
                        CheckAndDispatchSingleTap(tapped);
                    }
                }
                else if (elapsedMs <= MaxModifierComboDurationMs)
                {
                    uint mask = 0;
                    foreach (Keys k in _chordMods)
                    {
                        mask |= HotkeyBinding.ModifierFlagForKey(k);
                    }
                    if (HotkeyBinding.IsModifierChord(mask, _chordMods.Count))
                    {
                        CheckAndDispatchModifierCombo(mask);
                    }
                }
            }

            _chordMods.Clear();
            _chordInvalidated = false;
        }

        private void CheckAndDispatchSingleTap(Keys tappedMod)
        {
            if (_hookCenterBinding != null &&
                _hookCenterBinding.IsSingleModifierTap &&
                _hookCenterBinding.Key == tappedMod)
            {
                PostDeferredHookTrigger(_bindingGeneration);
            }
        }

        private void CheckAndDispatchModifierCombo(uint modMask)
        {
            if (_hookCenterBinding != null &&
                _hookCenterBinding.IsModifierCombo &&
                _hookCenterBinding.Modifiers == modMask)
            {
                PostDeferredHookTrigger(_bindingGeneration);
            }
        }

        private void PostDeferredHookTrigger(int id)
        {
            if (_dispatchPaused || !IsActive || _pendingHookTriggerId != 0) return;
            _pendingHookTriggerId = id;
            _pendingHookTriggerCanceled = false;
            if (!NativeMethods.PostMessage(_window.Handle, WM_APP_HOOK_TRIGGER, new IntPtr(id), IntPtr.Zero))
                _pendingHookTriggerId = 0;
        }

        private void PurgeStalePressedModifiers(Keys excludeKey)
        {
            if (_pressedMods.Count == 0)
            {
                return;
            }

            List<Keys> stale = null;
            foreach (Keys k in _pressedMods)
            {
                if (k == excludeKey)
                {
                    continue;
                }
                if ((NativeMethods.GetAsyncKeyState((int)k) & 0x8000) == 0)
                {
                    if (stale == null) stale = new List<Keys>();
                    stale.Add(k);
                }
            }
            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    _pressedMods.Remove(stale[i]);
                }
                if (_pressedMods.Count == 0)
                {
                    _chordMods.Clear();
                    _chordInvalidated = false;
                }
            }
        }

        private static bool IsAnyMouseButtonDown()
        {
            return (NativeMethods.GetAsyncKeyState((int)Keys.LButton) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState((int)Keys.RButton) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState((int)Keys.MButton) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState((int)Keys.XButton1) & 0x8000) != 0 ||
                   (NativeMethods.GetAsyncKeyState((int)Keys.XButton2) & 0x8000) != 0;
        }

        private static bool TryMapSpecificModifierVk(uint vkCode, out Keys key)
        {
            switch (vkCode)
            {
                case 0xA2: key = Keys.LControlKey; return true;
                case 0xA3: key = Keys.RControlKey; return true;
                case 0xA4: key = Keys.LMenu; return true;
                case 0xA5: key = Keys.RMenu; return true;
                case 0xA0: key = Keys.LShiftKey; return true;
                case 0xA1: key = Keys.RShiftKey; return true;
                case 0x5B: key = Keys.LWin; return true;
                case 0x5C: key = Keys.RWin; return true;
                default: key = Keys.None; return false;
            }
        }

        public void UnregisterAll()
        {
            StopRecovery();
            AdvanceGeneration();
            foreach (int id in _registeredIds)
            {
                NativeMethods.UnregisterHotKey(_window.Handle, id);
            }
            _registeredIds.Clear();

            UninstallKeyboardHook();
            UnregisterMouseRawInput();
            _hookCenterBinding = null;
            _pressedMods.Clear();
            _chordMods.Clear();
            _chordInvalidated = false;
            _pendingHookTriggerId = 0;
            _pendingHookTriggerCanceled = false;
        }


        private void AdvanceGeneration()
        {
            _bindingGeneration = _bindingGeneration == 0xBFFF ? HotkeyIdCenter : _bindingGeneration + 1;
        }

        private void OnHotkey(int id, bool fromHook)
        {
            if (_disposed || _dispatchPaused || id != _bindingGeneration) return;
            if (fromHook)
            {
                if (_pendingHookTriggerId != id || !IsActive) return;
                bool canceled = _pendingHookTriggerCanceled;
                _pendingHookTriggerId = 0;
                _pendingHookTriggerCanceled = false;
                if (canceled) return;
            }
            else if (!_registeredIds.Contains(id))
            {
                return;
            }

            if (CenterHotkeyPressed != null) CenterHotkeyPressed();
        }

        private void OnShowSettings()
        {
            if (ShowSettingsRequested != null)
            {
                ShowSettingsRequested();
            }
        }

        private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
        {
            if (_disposed || _window.Handle == IntPtr.Zero)
            {
                return;
            }
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.SessionUnlock)
            {
                bool reinstall = (e.Reason == SessionSwitchReason.SessionUnlock);
                NativeMethods.PostMessage(_window.Handle, WM_APP_RESET_HOOK_STATE, new IntPtr(reinstall ? 1 : 0), IntPtr.Zero);
            }
        }

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (_disposed || _window.Handle == IntPtr.Zero)
            {
                return;
            }
            if (e.Mode == PowerModes.Suspend || e.Mode == PowerModes.Resume)
            {
                bool reinstall = (e.Mode == PowerModes.Resume);
                NativeMethods.PostMessage(_window.Handle, WM_APP_RESET_HOOK_STATE, new IntPtr(reinstall ? 1 : 0), IntPtr.Zero);
            }
        }

        private void OnResetHookState(bool reinstallHook)
        {
            if (_disposed)
            {
                return;
            }
            _pressedMods.Clear();
            _chordMods.Clear();
            _chordInvalidated = false;
            _pendingHookTriggerId = 0;
            _pendingHookTriggerCanceled = false;


            if (_hookCenterBinding == null) return;
            AdvanceGeneration();
            StopRecovery();
            UninstallKeyboardHook();
            UnregisterMouseRawInput();
            if (!reinstallHook) return;
            _recoveryAttempts = 0;
            RecoverHook(null, EventArgs.Empty);
        }

        private void RecoverHook(object sender, EventArgs e)
        {
            int error;
            if (InstallKeyboardHook(out error) && RegisterMouseRawInput())
            {
                StopRecovery();
                if (BindingStatusChanged != null) BindingStatusChanged("");
                return;
            }

            UninstallKeyboardHook();
            UnregisterMouseRawInput();
            _recoveryAttempts++;
            if (_recoveryAttempts == 1 && BindingStatusChanged != null)
                BindingStatusChanged("恢复快捷键监听失败，正在重试。");
            if (_recoveryAttempts >= 3)
            {
                StopRecovery();
                if (BindingStatusChanged != null) BindingStatusChanged("恢复快捷键监听失败，修饰键快捷键已停用。");
            }
            else if (_recoveryTimer == null)
            {
                _recoveryTimer = new Timer { Interval = 750 };
                _recoveryTimer.Tick += RecoverHook;
                _recoveryTimer.Start();
            }
        }

        private void StopRecovery()
        {
            if (_recoveryTimer == null) return;
            _recoveryTimer.Dispose();
            _recoveryTimer = null;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
            if (_subscribedSystemEvents)
            {
                _subscribedSystemEvents = false;
                SystemEvents.SessionSwitch -= OnSessionSwitch;
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            }
            UnregisterAll();
            _window.Dispose();
        }
    }
}
