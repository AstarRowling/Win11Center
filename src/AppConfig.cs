using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Win11Center
{
    internal enum TargetMonitorMode
    {
        WindowMonitor = 0,
        PrimaryMonitor = 1,
        CursorMonitor = 2
    }

    internal sealed class HotkeyBinding
    {
        public uint Modifiers;
        public Keys Key;

        public HotkeyBinding()
        {
            Modifiers = 0;
            Key = Keys.None;
        }

        public HotkeyBinding(uint modifiers, Keys key)
        {
            Modifiers = modifiers;
            Key = key;
        }

        public bool IsSingleModifierTap
        {
            get { return Modifiers == 0 && IsSpecificModifierKey(Key); }
        }

        public bool IsStandaloneKey
        {
            get { return Modifiers == 0 && IsStandaloneHotkeyKey(Key); }
        }

        public bool IsModifierCombo
        {
            get { return Key == Keys.None && CountModifierBits(Modifiers) >= 2; }
        }

        public bool UsesLowLevelHook
        {
            get { return IsSingleModifierTap || IsModifierCombo; }
        }

        public bool IsEmpty
        {
            get { return !UsesLowLevelHook && !IsStandaloneKey && (Key == Keys.None || Modifiers == 0); }
        }

        public HotkeyBinding Clone()
        {
            return new HotkeyBinding(Modifiers, Key);
        }

        public bool EqualsBinding(HotkeyBinding other)
        {
            if (other == null)
            {
                return false;
            }
            return Modifiers == other.Modifiers && Key == other.Key;
        }

        public string ToDisplayString()
        {
            if (IsEmpty)
            {
                return "未绑定";
            }

            if (IsSingleModifierTap)
            {
                return FormatKeyName(Key);
            }

            List<string> parts = new List<string>();
            if ((Modifiers & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((Modifiers & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
            if ((Modifiers & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
            if ((Modifiers & NativeMethods.MOD_WIN) != 0) parts.Add("Win");
            if (Key != Keys.None)
            {
                parts.Add(FormatKeyName(Key));
            }
            return string.Join(" + ", parts.ToArray());
        }

        public string Serialize()
        {
            if (IsEmpty)
            {
                return string.Empty;
            }

            if (IsSingleModifierTap)
            {
                return Key.ToString();
            }

            List<string> parts = new List<string>();
            if ((Modifiers & NativeMethods.MOD_CONTROL) != 0) parts.Add("Ctrl");
            if ((Modifiers & NativeMethods.MOD_ALT) != 0) parts.Add("Alt");
            if ((Modifiers & NativeMethods.MOD_SHIFT) != 0) parts.Add("Shift");
            if ((Modifiers & NativeMethods.MOD_WIN) != 0) parts.Add("Win");
            if (Key != Keys.None)
            {
                parts.Add(Key.ToString());
            }
            return string.Join("+", parts.ToArray());
        }

        public static HotkeyBinding Parse(string text, HotkeyBinding fallback)
        {
            if (text == null)
            {
                return fallback != null ? fallback.Clone() : new HotkeyBinding();
            }

            string trimmed = text.Trim();
            if (trimmed.Length == 0)
            {
                return new HotkeyBinding();
            }

            string[] tokens = trimmed.Split(new char[] { '+' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 1)
            {
                Keys singleMod;
                if (TryParseSpecificModifierAlias(tokens[0].Trim(), out singleMod))
                {
                    return new HotkeyBinding(0, singleMod);
                }
            }

            uint mods = 0;
            Keys key = Keys.None;
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i].Trim();
                if (string.Equals(t, "Ctrl", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(t, "Control", StringComparison.OrdinalIgnoreCase))
                {
                    mods |= NativeMethods.MOD_CONTROL;
                }
                else if (string.Equals(t, "Alt", StringComparison.OrdinalIgnoreCase))
                {
                    mods |= NativeMethods.MOD_ALT;
                }
                else if (string.Equals(t, "Shift", StringComparison.OrdinalIgnoreCase))
                {
                    mods |= NativeMethods.MOD_SHIFT;
                }
                else if (string.Equals(t, "Win", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(t, "Windows", StringComparison.OrdinalIgnoreCase))
                {
                    mods |= NativeMethods.MOD_WIN;
                }
                else
                {
                    try
                    {
                        key = (Keys)Enum.Parse(typeof(Keys), t, true);
                    }
                    catch
                    {
                        return fallback != null ? fallback.Clone() : new HotkeyBinding();
                    }
                }
            }

            if (key == Keys.None && CountModifierBits(mods) >= 2)
            {
                return new HotkeyBinding(mods, Keys.None);
            }

            if (mods == 0 && IsStandaloneHotkeyKey(key))
            {
                return new HotkeyBinding(0, key);
            }

            if (mods == 0 || key == Keys.None || IsModifierOnlyKey(key))
            {
                return fallback != null ? fallback.Clone() : new HotkeyBinding();
            }

            return new HotkeyBinding(mods, key);
        }

        public static bool IsSpecificModifierKey(Keys key)
        {
            return key == Keys.LControlKey || key == Keys.RControlKey ||
                   key == Keys.LMenu || key == Keys.RMenu ||
                   key == Keys.LShiftKey || key == Keys.RShiftKey ||
                   key == Keys.LWin || key == Keys.RWin;
        }

        public static bool IsStandaloneHotkeyKey(Keys key)
        {
            return (key >= Keys.F1 && key <= Keys.F24) ||
                   key == Keys.Pause ||
                   key == Keys.Scroll;
        }

        public static uint ModifierFlagForKey(Keys key)
        {
            if (key == Keys.LControlKey || key == Keys.RControlKey || key == Keys.ControlKey) return NativeMethods.MOD_CONTROL;
            if (key == Keys.LMenu || key == Keys.RMenu || key == Keys.Menu) return NativeMethods.MOD_ALT;
            if (key == Keys.LShiftKey || key == Keys.RShiftKey || key == Keys.ShiftKey) return NativeMethods.MOD_SHIFT;
            if (key == Keys.LWin || key == Keys.RWin) return NativeMethods.MOD_WIN;
            return 0;
        }

        public static int CountModifierBits(uint mods)
        {
            int c = 0;
            if ((mods & NativeMethods.MOD_CONTROL) != 0) c++;
            if ((mods & NativeMethods.MOD_ALT) != 0) c++;
            if ((mods & NativeMethods.MOD_SHIFT) != 0) c++;
            if ((mods & NativeMethods.MOD_WIN) != 0) c++;
            return c;
        }

        private static bool TryParseSpecificModifierAlias(string token, out Keys key)
        {
            key = Keys.None;
            if (string.Equals(token, "LControlKey", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "LCtrl", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "LeftCtrl", StringComparison.OrdinalIgnoreCase))
            {
                key = Keys.LControlKey;
                return true;
            }
            if (string.Equals(token, "RControlKey", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "RCtrl", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "RightCtrl", StringComparison.OrdinalIgnoreCase))
            {
                key = Keys.RControlKey;
                return true;
            }
            if (string.Equals(token, "LMenu", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "LAlt", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "LeftAlt", StringComparison.OrdinalIgnoreCase))
            {
                key = Keys.LMenu;
                return true;
            }
            if (string.Equals(token, "RMenu", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "RAlt", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "RightAlt", StringComparison.OrdinalIgnoreCase))
            {
                key = Keys.RMenu;
                return true;
            }
            if (string.Equals(token, "LShiftKey", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "LShift", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "LeftShift", StringComparison.OrdinalIgnoreCase))
            {
                key = Keys.LShiftKey;
                return true;
            }
            if (string.Equals(token, "RShiftKey", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "RShift", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "RightShift", StringComparison.OrdinalIgnoreCase))
            {
                key = Keys.RShiftKey;
                return true;
            }
            if (string.Equals(token, "LWin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "LeftWin", StringComparison.OrdinalIgnoreCase))
            {
                key = Keys.LWin;
                return true;
            }
            if (string.Equals(token, "RWin", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(token, "RightWin", StringComparison.OrdinalIgnoreCase))
            {
                key = Keys.RWin;
                return true;
            }
            return false;
        }

        public static bool IsModifierOnlyKey(Keys key)
        {
            return key == Keys.ControlKey || key == Keys.LControlKey || key == Keys.RControlKey ||
                   key == Keys.Menu || key == Keys.LMenu || key == Keys.RMenu ||
                   key == Keys.ShiftKey || key == Keys.LShiftKey || key == Keys.RShiftKey ||
                   key == Keys.LWin || key == Keys.RWin || key == Keys.None;
        }

        private static string FormatKeyName(Keys key)
        {
            if (key >= Keys.D0 && key <= Keys.D9)
            {
                return ((char)('0' + (key - Keys.D0))).ToString();
            }
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9)
            {
                return "Num" + (key - Keys.NumPad0).ToString();
            }
            switch (key)
            {
                case Keys.LControlKey: return "左 Ctrl";
                case Keys.RControlKey: return "右 Ctrl";
                case Keys.LMenu: return "左 Alt";
                case Keys.RMenu: return "右 Alt";
                case Keys.LShiftKey: return "左 Shift";
                case Keys.RShiftKey: return "右 Shift";
                case Keys.LWin: return "左 Win";
                case Keys.RWin: return "右 Win";
                case Keys.Oemtilde: return "`";
                case Keys.OemMinus: return "-";
                case Keys.Oemplus: return "=";
                case Keys.OemOpenBrackets: return "[";
                case Keys.OemCloseBrackets: return "]";
                case Keys.OemPipe: return "\\";
                case Keys.OemSemicolon: return ";";
                case Keys.OemQuotes: return "'";
                case Keys.Oemcomma: return ",";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                case Keys.Space: return "Space";
                case Keys.Return: return "Enter";
                case Keys.Scroll: return "ScrollLock";
                default: return key.ToString();
            }
        }
    }

    internal sealed class AppConfig
    {
        public const string DefaultRegistryKeyPath = @"Software\Win11Center";

        public HotkeyBinding CenterHotkey;
        public bool AutoCenterEnabled;
        public bool AutoCenterOnFocus;
        public bool AutoCenterDialogs;
        public bool RestoreMaximizedOnManual;
        public bool VisualCenterBias;
        public TargetMonitorMode MonitorMode;
        public bool ShowFirstRunBalloon;
        public List<string> ExcludedProcesses;

        public static HotkeyBinding CreateDefaultCenterHotkey()
        {
            return new HotkeyBinding(0, Keys.LControlKey);
        }

        public AppConfig()
        {
            CenterHotkey = CreateDefaultCenterHotkey();
            AutoCenterEnabled = true;
            AutoCenterOnFocus = false;
            AutoCenterDialogs = false;
            RestoreMaximizedOnManual = false;
            VisualCenterBias = false;
            MonitorMode = TargetMonitorMode.WindowMonitor;
            ShowFirstRunBalloon = true;
            ExcludedProcesses = new List<string>();
        }

        public AppConfig Clone()
        {
            AppConfig copy = new AppConfig();
            copy.CenterHotkey = CenterHotkey.Clone();
            copy.AutoCenterEnabled = AutoCenterEnabled;
            copy.AutoCenterOnFocus = AutoCenterOnFocus;
            copy.AutoCenterDialogs = AutoCenterDialogs;
            copy.RestoreMaximizedOnManual = RestoreMaximizedOnManual;
            copy.VisualCenterBias = VisualCenterBias;
            copy.MonitorMode = MonitorMode;
            copy.ShowFirstRunBalloon = ShowFirstRunBalloon;
            copy.ExcludedProcesses = new List<string>(ExcludedProcesses);
            return copy;
        }

        public static AppConfig Load()
        {
            return LoadFromRegistry(DefaultRegistryKeyPath);
        }

        public static AppConfig LoadFromRegistry(string subKeyPath)
        {
            AppConfig cfg = new AppConfig();
            if (string.IsNullOrEmpty(subKeyPath))
            {
                return cfg;
            }

            try
            {
                using (RegistryKey reg = Registry.CurrentUser.OpenSubKey(subKeyPath, false))
                {
                    if (reg == null)
                    {
                        return cfg;
                    }

                    object centerVal = reg.GetValue("CenterHotkey");
                    if (centerVal != null)
                    {
                        cfg.CenterHotkey = HotkeyBinding.Parse(centerVal.ToString(), cfg.CenterHotkey);
                    }

                    cfg.AutoCenterEnabled = ReadBool(reg, "AutoCenterEnabled", cfg.AutoCenterEnabled);
                    cfg.AutoCenterOnFocus = ReadBool(reg, "AutoCenterOnFocus", cfg.AutoCenterOnFocus);
                    cfg.AutoCenterDialogs = ReadBool(reg, "AutoCenterDialogs", cfg.AutoCenterDialogs);
                    cfg.RestoreMaximizedOnManual = ReadBool(reg, "RestoreMaximizedOnManual", cfg.RestoreMaximizedOnManual);
                    cfg.VisualCenterBias = ReadBool(reg, "VisualCenterBias", cfg.VisualCenterBias);
                    cfg.ShowFirstRunBalloon = ReadBool(reg, "ShowFirstRunBalloon", cfg.ShowFirstRunBalloon);

                    object monVal = reg.GetValue("MonitorMode");
                    if (monVal != null)
                    {
                        try
                        {
                            cfg.MonitorMode = (TargetMonitorMode)Enum.Parse(typeof(TargetMonitorMode), monVal.ToString(), true);
                        }
                        catch
                        {
                        }
                    }

                    object exclVal = reg.GetValue("ExcludedProcesses");
                    if (exclVal != null)
                    {
                        cfg.ExcludedProcesses.Clear();
                        string[] items = exclVal.ToString().Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                        for (int j = 0; j < items.Length; j++)
                        {
                            string normalized = NormalizeProcessName(items[j]);
                            if (normalized.Length > 0 && !ContainsIgnoreCase(cfg.ExcludedProcesses, normalized))
                            {
                                cfg.ExcludedProcesses.Add(normalized);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Return defaults on read failure
            }

            return cfg;
        }

        public void Save()
        {
            SaveToRegistry(DefaultRegistryKeyPath);
        }

        public void SaveToRegistry(string subKeyPath)
        {
            using (RegistryKey reg = Registry.CurrentUser.CreateSubKey(subKeyPath))
            {
                if (reg == null)
                {
                    throw new InvalidOperationException("无法创建或打开配置注册表项。");
                }

                reg.SetValue("CenterHotkey", CenterHotkey.Serialize(), RegistryValueKind.String);
                reg.SetValue("AutoCenterEnabled", AutoCenterEnabled ? 1 : 0, RegistryValueKind.DWord);
                reg.SetValue("AutoCenterOnFocus", AutoCenterOnFocus ? 1 : 0, RegistryValueKind.DWord);
                reg.SetValue("AutoCenterDialogs", AutoCenterDialogs ? 1 : 0, RegistryValueKind.DWord);
                reg.SetValue("RestoreMaximizedOnManual", RestoreMaximizedOnManual ? 1 : 0, RegistryValueKind.DWord);
                reg.SetValue("VisualCenterBias", VisualCenterBias ? 1 : 0, RegistryValueKind.DWord);
                reg.SetValue("MonitorMode", MonitorMode.ToString(), RegistryValueKind.String);
                reg.SetValue("ShowFirstRunBalloon", ShowFirstRunBalloon ? 1 : 0, RegistryValueKind.DWord);
                reg.SetValue("ExcludedProcesses", string.Join(",", ExcludedProcesses.ToArray()), RegistryValueKind.String);
            }
        }

        private const string BootStateSubKeyName = "BootState";
        private const string UacDeclinedNoticedValueName = "UacDeclinedNoticed";

        public static bool TryConsumeBootUacDeclinedNotice()
        {
            return TryConsumeBootUacDeclinedNotice(DefaultRegistryKeyPath);
        }

        public static bool TryConsumeBootUacDeclinedNotice(string baseKeyPath)
        {
            if (string.IsNullOrEmpty(baseKeyPath))
            {
                return true;
            }
            try
            {
                using (RegistryKey parent = Registry.CurrentUser.CreateSubKey(baseKeyPath))
                {
                    if (parent == null)
                    {
                        return true;
                    }
                    // Volatile subkey lives only in memory and resets automatically on logoff/reboot
                    using (RegistryKey bootState = parent.CreateSubKey(
                        BootStateSubKeyName,
                        RegistryKeyPermissionCheck.ReadWriteSubTree,
                        RegistryOptions.Volatile))
                    {
                        if (bootState == null)
                        {
                            return true;
                        }
                        if (ReadBool(bootState, UacDeclinedNoticedValueName, false))
                        {
                            return false;
                        }
                        bootState.SetValue(UacDeclinedNoticedValueName, 1, RegistryValueKind.DWord);
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }
        }

        public static void DeleteFromRegistry(string subKeyPath)
        {
            if (string.IsNullOrEmpty(subKeyPath))
            {
                return;
            }
            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(subKeyPath, false);
            }
            catch
            {
            }
        }

        public static void CleanAllTraces(out string errorMessage)
        {
            List<string> errors = new List<string>();

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(DefaultRegistryKeyPath, false);
            }
            catch (Exception ex)
            {
                errors.Add("清理配置注册表失败：" + ex.Message);
            }

            string startupErr;
            if (!StartupManager.SetStartupEnabled(false, out startupErr))
            {
                errors.Add("取消开机自启失败：" + startupErr);
            }

            // Also clean any legacy Win11Center.ini if present from earlier builds
            TryDeleteLegacyFile(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Win11Center.ini"));
            string appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Win11Center");
            TryDeleteLegacyFile(Path.Combine(appDataDir, "Win11Center.ini"));
            try
            {
                if (Directory.Exists(appDataDir) &&
                    Directory.GetFiles(appDataDir).Length == 0 &&
                    Directory.GetDirectories(appDataDir).Length == 0)
                {
                    Directory.Delete(appDataDir, false);
                }
            }
            catch
            {
            }

            errorMessage = errors.Count > 0 ? string.Join(Environment.NewLine, errors.ToArray()) : string.Empty;
        }

        private static void TryDeleteLegacyFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch
            {
            }
        }

        private static bool ReadBool(RegistryKey reg, string name, bool defaultVal)
        {
            object val = reg.GetValue(name);
            if (val == null) return defaultVal;
            if (val is int) return ((int)val) != 0;
            bool parsed;
            if (bool.TryParse(val.ToString(), out parsed)) return parsed;
            return defaultVal;
        }

        public static string NormalizeProcessName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }
            string s = name.Trim();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 4);
            }
            return s.Trim();
        }

        public static bool ContainsIgnoreCase(List<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
