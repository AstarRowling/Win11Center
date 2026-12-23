using System;
using System.Collections.Generic;
using System.IO;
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

            HotkeyBinding binding;
            return TryParse(text, out binding) ? binding : (fallback ?? new HotkeyBinding()).Clone();
        }

        public const string ReservedF12Message = "F12 由 Windows 保留，请选择其他快捷键。";

        public static bool TryParse(string text, out HotkeyBinding binding)
        {
            binding = new HotkeyBinding();
            if (text == null) return false;
            if (text.Trim().Length == 0) return true;

            string[] tokens = text.Split('+');
            Keys key = Keys.None;
            if (tokens.Length == 1 && TryParseSpecificModifierAlias(tokens[0].Trim(), out key))
            {
                binding = new HotkeyBinding(0, key);
                return true;
            }

            uint mods = 0;
            foreach (string token in tokens)
            {
                string name = token.Trim();
                uint flag = 0;
                switch (name.ToUpperInvariant())
                {
                    case "CTRL": case "CONTROL": flag = NativeMethods.MOD_CONTROL; break;
                    case "ALT": flag = NativeMethods.MOD_ALT; break;
                    case "SHIFT": flag = NativeMethods.MOD_SHIFT; break;
                    case "WIN": case "WINDOWS": flag = NativeMethods.MOD_WIN; break;
                }
                if (flag != 0)
                {
                    if ((mods & flag) != 0) return false;
                    mods |= flag;
                    continue;
                }

                // Enum.TryParse also accepts numeric values and comma-separated flags.
                if (key != Keys.None || name.Length == 0 || !char.IsLetter(name[0]) ||
                    name.IndexOf(',') >= 0 || !Enum.TryParse<Keys>(name, true, out key) ||
                    !IsRegularHotkeyKey(key))
                {
                    return false;
                }
            }

            if (key == Keys.None ? CountModifierBits(mods) < 2 : mods == 0 && !IsStandaloneHotkeyKey(key))
                return false;
            binding = new HotkeyBinding(mods, key);
            return true;
        }

        public static bool IsRegularHotkeyKey(Keys key)
        {
            return (int)key > (int)Keys.XButton2 && (int)key < 255 &&
                key != Keys.F12 && Enum.IsDefined(typeof(Keys), key) && !IsModifierOnlyKey(key);
        }

        public static bool IsModifierChord(uint mask, int physicalKeyCount)
        {
            return physicalKeyCount >= 2 && CountModifierBits(mask) == physicalKeyCount;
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
            return (key >= Keys.F1 && key <= Keys.F24 && key != Keys.F12) ||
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

        public string ReadError;
        public string LoadWarning;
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
            copy.ReadError = ReadError;
            copy.LoadWarning = LoadWarning;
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


        private const string ActiveSlotName = "ActiveConfigSlot";
        private const string FirstRunSeenName = "FirstRunSeen";
        private const string SnapshotVersion = "1";

        public static AppConfig LoadFromRegistry(string subKeyPath)
        {
            AppConfig cfg = new AppConfig();
            try
            {
                using (RegistryKey reg = Registry.CurrentUser.OpenSubKey(subKeyPath, false))
                {
                    if (reg == null) return cfg;
                    object active = reg.GetValue(ActiveSlotName);
                    if (active != null)
                    {
                        int slot = active is int ? (int)active : -1;
                        if (slot != 0 && slot != 1)
                            throw new InvalidDataException("活动配置版本无效。");

                        if (!TryReadSnapshot(reg.GetValue("Config" + slot) as string[], out cfg))
                        {
                            if (!TryReadSnapshot(reg.GetValue("Config" + (1 - slot)) as string[], out cfg))
                                throw new InvalidDataException("无法读取配置及上一个版本。");
                            cfg.LoadWarning = "已载入上一个可用的配置版本。";
                        }
                    }
                    else
                    {
                        cfg = ReadLegacyConfig(reg);
                    }
                    if (ReadBool(reg, FirstRunSeenName, false)) cfg.ShowFirstRunBalloon = false;
                }
                return cfg;
            }
            catch (Exception ex)
            {
                return new AppConfig { ReadError = ex.Message };
            }
        }

        private static AppConfig ReadLegacyConfig(RegistryKey reg)
        {
            AppConfig cfg = new AppConfig();
            ReadHotkey(cfg, reg.GetValue("CenterHotkey") as string);
            cfg.AutoCenterEnabled = ReadBool(reg, "AutoCenterEnabled", cfg.AutoCenterEnabled);
            cfg.AutoCenterOnFocus = ReadBool(reg, "AutoCenterOnFocus", cfg.AutoCenterOnFocus);
            cfg.AutoCenterDialogs = ReadBool(reg, "AutoCenterDialogs", cfg.AutoCenterDialogs);
            cfg.RestoreMaximizedOnManual = ReadBool(reg, "RestoreMaximizedOnManual", cfg.RestoreMaximizedOnManual);
            cfg.VisualCenterBias = ReadBool(reg, "VisualCenterBias", cfg.VisualCenterBias);
            cfg.ShowFirstRunBalloon = ReadBool(reg, "ShowFirstRunBalloon", cfg.ShowFirstRunBalloon);
            cfg.MonitorMode = ParseMonitorMode(Convert.ToString(reg.GetValue("MonitorMode")));

            string excluded = reg.GetValue("ExcludedProcesses") as string;
            if (!string.IsNullOrEmpty(excluded))
            {
                foreach (string item in excluded.Split(new char[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    // Legacy values are basenames. Demo.exe previously meant Demo.exe.exe.
                    string name = item.Trim();
                    if (name.Length > 0 && !ContainsIgnoreCase(cfg.ExcludedProcesses, name + ".exe"))
                        cfg.ExcludedProcesses.Add(name + ".exe");
                }
                if (excluded.IndexOfAny(new char[] { ',', ';' }) >= 0)
                    cfg.LoadWarning = (cfg.LoadWarning ?? "") + "旧版名单使用逗号或分号分隔。若程序名包含这些字符，请重新选择。";
            }
            return cfg;
        }

        private static void ReadHotkey(AppConfig cfg, string value)
        {
            if (value == null) return;
            HotkeyBinding binding;
            if (HotkeyBinding.TryParse(value, out binding))
                cfg.CenterHotkey = binding;
            else
                cfg.LoadWarning = Array.Exists(value.Split('+'), token => string.Equals(token.Trim(), "F12", StringComparison.OrdinalIgnoreCase))
                    ? HotkeyBinding.ReservedF12Message + " 已恢复为默认快捷键。"
                    : "配置中的快捷键无效，已恢复为默认快捷键。";
        }

        private static TargetMonitorMode ParseMonitorMode(string text)
        {
            TargetMonitorMode mode;
            return text != null && text.IndexOf(',') < 0 && Enum.TryParse<TargetMonitorMode>(text, true, out mode) &&
                Enum.IsDefined(typeof(TargetMonitorMode), mode)
                ? mode : TargetMonitorMode.WindowMonitor;
        }

        private string[] CreateSnapshot()
        {
            List<string> values = new List<string> {
                SnapshotVersion, "key=" + CenterHotkey.Serialize(),
                AutoCenterEnabled.ToString(), AutoCenterOnFocus.ToString(), AutoCenterDialogs.ToString(),
                RestoreMaximizedOnManual.ToString(), VisualCenterBias.ToString(), MonitorMode.ToString(),
                ShowFirstRunBalloon.ToString()
            };
            values.AddRange(ExcludedProcesses);
            return values.ToArray();
        }

        private static bool TryReadSnapshot(string[] values, out AppConfig cfg)
        {
            cfg = new AppConfig();
            if (values == null || values.Length < 9 || values[0] != SnapshotVersion) return false;
            if (!bool.TryParse(values[2], out cfg.AutoCenterEnabled) ||
                !bool.TryParse(values[3], out cfg.AutoCenterOnFocus) ||
                !bool.TryParse(values[4], out cfg.AutoCenterDialogs) ||
                !bool.TryParse(values[5], out cfg.RestoreMaximizedOnManual) ||
                !bool.TryParse(values[6], out cfg.VisualCenterBias) ||
                !bool.TryParse(values[8], out cfg.ShowFirstRunBalloon))
                return false;

            if (!values[1].StartsWith("key=", StringComparison.Ordinal)) return false;
            ReadHotkey(cfg, values[1].Substring(4));
            cfg.MonitorMode = ParseMonitorMode(values[7]);
            for (int i = 9; i < values.Length; i++)
            {
                if (values[i].Length > 0 && !ContainsIgnoreCase(cfg.ExcludedProcesses, values[i]))
                    cfg.ExcludedProcesses.Add(values[i]);
            }
            return true;
        }

        public void Save()
        {
            SaveToRegistry(DefaultRegistryKeyPath);
        }

        public void SaveToRegistry(string subKeyPath)
        {
            if (ReadError != null) throw new InvalidOperationException("配置读取失败：" + ReadError);
            using (RegistryKey reg = Registry.CurrentUser.CreateSubKey(subKeyPath))
            {
                if (reg == null) throw new InvalidOperationException("无法打开配置注册表项。");
                object activeValue = reg.GetValue(ActiveSlotName);
                int slot = activeValue is int ? (int)activeValue : -1;
                if (activeValue != null)
                {
                    AppConfig previous;
                    if (slot != 0 && slot != 1)
                        throw new InvalidDataException("活动配置版本无效。");
                    if (!TryReadSnapshot(reg.GetValue("Config" + slot) as string[], out previous))
                    {
                        if (!TryReadSnapshot(reg.GetValue("Config" + (1 - slot)) as string[], out previous))
                            throw new InvalidDataException("无法读取配置及上一个版本。");
                        // Promote the verified fallback before staging into the damaged slot.
                        slot = 1 - slot;
                        reg.SetValue(ActiveSlotName, slot, RegistryValueKind.DWord);
                    }
                }

                int next = slot == 0 ? 1 : 0;
                string name = "Config" + next;
                string[] snapshot = CreateSnapshot();
                reg.SetValue(name, snapshot, RegistryValueKind.MultiString);
                string[] readBack = reg.GetValue(name) as string[];
                if (readBack == null || !System.Linq.Enumerable.SequenceEqual(snapshot, readBack))
                    throw new IOException("配置写入后的校验失败。");
                reg.SetValue(ActiveSlotName, next, RegistryValueKind.DWord);
            }
        }

        public static void MarkFirstRunSeen()
        {
            using (RegistryKey reg = Registry.CurrentUser.CreateSubKey(DefaultRegistryKeyPath))
            {
                if (reg != null) reg.SetValue(FirstRunSeenName, 1, RegistryValueKind.DWord);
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
            List<string> cleared = new List<string>();

            try
            {
                Registry.CurrentUser.DeleteSubKeyTree(DefaultRegistryKeyPath, false);
                cleared.Add("当前账户的注册表配置");
            }
            catch (Exception ex)
            {
                errors.Add("清理配置注册表失败：" + ex.Message);
            }

            Func<string> undoStartup;
            string startupErr = StartupManager.ApplyStartupChange(false, null, out undoStartup);
            if (startupErr.Length > 0) errors.Add(startupErr);
            else cleared.Add("当前账户的自启入口");

            // Also clean any legacy Win11Center.ini if present from earlier builds
            TryDeleteLegacyFile(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Win11Center.ini"), cleared, errors);
            string appDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Win11Center");
            TryDeleteLegacyFile(Path.Combine(appDataDir, "Win11Center.ini"), cleared, errors);
            try
            {
                if (Directory.Exists(appDataDir) &&
                    Directory.GetFiles(appDataDir).Length == 0 &&
                    Directory.GetDirectories(appDataDir).Length == 0)
                {
                    Directory.Delete(appDataDir, false);
                    cleared.Add(appDataDir);
                }
            }
            catch (Exception ex)
            {
                errors.Add("清理旧配置目录失败：" + appDataDir + "：" + ex.Message);
            }

            errorMessage = errors.Count == 0 ? "" : "已清理或不存在：" +
                (cleared.Count == 0 ? "无" : string.Join("、", cleared.ToArray())) + Environment.NewLine +
                "未完成或无法确认：" + Environment.NewLine + string.Join(Environment.NewLine, errors.ToArray());
        }

        private static void TryDeleteLegacyFile(string path, List<string> cleared, List<string> errors)
        {
            try
            {
                File.Delete(path);
                cleared.Add(path);
            }
            catch (DirectoryNotFoundException) { cleared.Add(path); }
            catch (Exception ex)
            {
                errors.Add("清理旧配置文件失败：" + path + "：" + ex.Message);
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
            if (s.Length == 0 || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return string.Empty;
            return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : s + ".exe";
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
