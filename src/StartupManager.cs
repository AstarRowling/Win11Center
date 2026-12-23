using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Xml;
using System.Runtime.InteropServices;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Win11Center
{
    internal static class StartupManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppValueName = "Win11Center";
        private const string TaskName = "Win11Center";
        private static readonly object ChangeLock = new object();

        public static bool IsElevated()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    WindowsPrincipal principal = new WindowsPrincipal(identity);
                    return principal.IsInRole(WindowsBuiltInRole.Administrator);
                }
            }
            catch
            {
                return false;
            }
        }


        private const string TaskNamespace = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        private const int FileNotFound = unchecked((int)0x80070002);

        internal sealed class StartupState
        {
            public object RunValue;
            public RegistryValueKind RunKind;
            public string TaskXml;
            public string LegacyTaskXml;
            public string Error;
            public bool AccountsDiffer;
            public string SessionAccount;

            public bool Enabled
            {
                get { return RunValue != null || TaskEnabled(TaskXml) || TaskEnabled(LegacyTaskXml); }
            }

            public bool HasDisabledTask
            {
                get { return (TaskXml != null && !TaskEnabled(TaskXml)) || (LegacyTaskXml != null && !TaskEnabled(LegacyTaskXml)); }
            }

            public string Description
            {
                get
                {
                    string accounts = "运行账户：" + RunningAccount + " | 登录账户：" + (SessionAccount ?? "未确认");
                    if (Error != null) return accounts + " | 自启状态未知：" + Error;
                    return accounts +
                        " | Run：" + (RunValue == null ? "不存在" : "已配置") +
                        " | 计划任务：" + DescribeTask(TaskXml) +
                        (LegacyTaskXml == null ? "" : " | 旧任务：" + DescribeTask(LegacyTaskXml)) +
                        (AccountsDiffer ? " | 运行账户与登录或发起提升的账户不同" : "");
                }
            }
        }

        public static string RunningAccount
        {
            get { using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) return identity.Name; }
        }

        public static string CurrentUserSid
        {
            get
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent()) return identity.User.Value;
            }
        }


        public static string OriginalUserSid { private get; set; }

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode)]
        private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass,
            out IntPtr buffer, out int bytes);

        [DllImport("wtsapi32.dll")]
        private static extern void WTSFreeMemory(IntPtr buffer);

        private static string ReadSessionField(int infoClass)
        {
            IntPtr buffer;
            int bytes;
            if (!WTSQuerySessionInformation(IntPtr.Zero, -1, infoClass, out buffer, out bytes)) return null;
            try { return bytes > 2 ? Marshal.PtrToStringUni(buffer) : null; }
            finally { WTSFreeMemory(buffer); }
        }

        private static string ReadSessionAccount()
        {
            const int WTSUserName = 5;
            const int WTSDomainName = 7;
            string userName = ReadSessionField(WTSUserName);
            if (string.IsNullOrEmpty(userName)) return null;
            string domain = ReadSessionField(WTSDomainName);
            return string.IsNullOrEmpty(domain) ? userName : domain + @"\" + userName;
        }

        private static string UserTaskName { get { return TaskName + "_" + CurrentUserSid; } }

        private static XmlNode ReadTaskNode(string xml, string xpath)
        {
            if (string.IsNullOrEmpty(xml)) return null;
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            using (XmlReader reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                doc.Load(reader);
            XmlNamespaceManager ns = new XmlNamespaceManager(doc.NameTable);
            ns.AddNamespace("t", TaskNamespace);
            return doc.SelectSingleNode(xpath, ns);
        }

        private static string TaskText(string xml, string xpath)
        {
            XmlNode node = ReadTaskNode(xml, xpath);
            return node == null ? "" : node.InnerText;
        }

        internal static string ExtractScheduledTaskCommandPath(string xml)
        {
            return TaskText(xml, "/t:Task/t:Actions/t:Exec/t:Command");
        }

        private static bool TaskEnabled(string xml)
        {
            return xml != null && ReadTaskNode(xml, "/t:Task/t:Triggers/t:LogonTrigger[not(t:Enabled='false' or t:Enabled='0')]") != null &&
                ReadTaskNode(xml, "/t:Task/t:Settings/t:Enabled[.='false' or .='0']") == null;
        }

        private static string DescribeTask(string xml)
        {
            return xml == null ? "不存在" : (TaskEnabled(xml) ? "已启用" : "已停用");
        }

        private static string ExtractRunPath(object value)
        {
            string command = Convert.ToString(value).Trim();
            int end = command.StartsWith("\"", StringComparison.Ordinal) ? command.IndexOf('"', 1) : command.IndexOf(' ');
            if (end > 0) return command[0] == '"' ? command.Substring(1, end - 1) : command.Substring(0, end);
            return command;
        }

        private static string QueryTask(dynamic folder, string name)
        {
            object task = null;
            try
            {
                task = folder.GetTask(name);
                return (string)((dynamic)task).Xml;
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (COMException ex)
            {
                if (ex.ErrorCode == FileNotFound) return null;
                throw;
            }
            finally
            {
                if (task != null && Marshal.IsComObject(task)) Marshal.FinalReleaseComObject(task);
            }
        }

        private static bool IsCurrentUser(string identity)
        {
            if (string.Equals(identity, CurrentUserSid, StringComparison.OrdinalIgnoreCase)) return true;
            if (string.IsNullOrEmpty(identity)) return false;
            try
            {
                return new NTAccount(identity).Translate(typeof(SecurityIdentifier)).Value == CurrentUserSid;
            }
            catch (IdentityNotMappedException) { return false; }
        }

        public static StartupState QueryStartup()
        {
            StartupState state = new StartupState();

            try
            {
                state.SessionAccount = ReadSessionAccount();
                state.AccountsDiffer = (OriginalUserSid != null && OriginalUserSid != CurrentUserSid) ||
                    (state.SessionAccount != null && !IsCurrentUser(state.SessionAccount));
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath))
                {
                    if (key != null)
                    {
                        state.RunValue = key.GetValue(AppValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        if (state.RunValue != null) state.RunKind = key.GetValueKind(AppValueName);
                    }
                }

                string output = RunBounded(Application.ExecutablePath, "--query-startup-tasks", "查询计划任务");
                string[] lines = output.TrimEnd('\r', '\n').Split('\n');
                if (lines.Length != 2 || !lines[0].StartsWith("task=") || !lines[1].StartsWith("legacy="))
                    throw new InvalidDataException("计划任务查询返回了无效结果。");
                state.TaskXml = DecodeTask(lines[0].Substring(5).Trim());
                state.LegacyTaskXml = DecodeTask(lines[1].Substring(7).Trim());
            }
            catch (Exception ex)
            {
                state.Error = ex.Message;
            }
            return state;
        }

        private static string DecodeTask(string encoded)
        {
            return encoded.Length == 0 ? null : Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
        }

        public static int WriteTaskQueryResult()
        {
            object service = null;
            object folder = null;
            try
            {
                service = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
                ((dynamic)service).Connect();
                folder = ((dynamic)service).GetFolder(@"\");
                string task = QueryTask(folder, UserTaskName);
                string legacy = QueryTask(folder, TaskName);
                bool ownLegacy = IsCurrentUser(TaskText(legacy, "/t:Task/t:Principals/t:Principal/t:UserId")) &&
                    IsCurrentUser(TaskText(legacy, "/t:Task/t:Triggers/t:LogonTrigger/t:UserId"));
                Console.WriteLine("task=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(task ?? "")));
                Console.WriteLine("legacy=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(ownLegacy ? legacy : "")));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
            finally
            {
                if (folder != null && Marshal.IsComObject(folder)) Marshal.FinalReleaseComObject(folder);
                if (service != null && Marshal.IsComObject(service)) Marshal.FinalReleaseComObject(service);
            }
        }

        public static Task<StartupState> QueryStartupAsync()
        {
            return Task.Factory.StartNew<StartupState>(QueryStartup);
        }

        private static bool SameState(StartupState a, StartupState b)
        {
            return b.Error == null && System.Collections.StructuralComparisons.StructuralEqualityComparer.Equals(a.RunValue, b.RunValue) &&
                (a.RunValue == null || a.RunKind == b.RunKind) &&
                a.TaskXml == b.TaskXml && a.LegacyTaskXml == b.LegacyTaskXml;
        }

        private static bool IsManagedLocation(string executable)
        {
            // The installer/administrator must protect the installation and its parent directories.
            if (!string.Equals(Path.GetDirectoryName(executable),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Win11Center"),
                StringComparison.OrdinalIgnoreCase)) return false;
            for (string path = executable; path != null; path = Path.GetDirectoryName(path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }

        public static string SyncStartupPathIfNeeded()
        {
            lock (ChangeLock) return SyncStartupPath();
        }

        private static string SyncStartupPath()
        {
            StartupState before = QueryStartup();
            if (before.Error != null || before.AccountsDiffer || (before.SessionAccount == null && IsElevated())) return null;
            string executable = Application.ExecutablePath;
            List<Action> undo = new List<Action>();
            try
            {
                string xml = before.TaskXml ?? before.LegacyTaskXml;
                if (xml != null && IsElevated() && IsManagedLocation(executable) &&
                    (before.TaskXml == null || !string.Equals(ExtractScheduledTaskCommandPath(xml), executable, StringComparison.OrdinalIgnoreCase)))
                {
                    // Migrate only an owned, enabled legacy definition. Leave disabled entries intact.
                    if (!TaskEnabled(xml)) return null;
                    ChangeTask(UserTaskName, before.TaskXml, BuildScheduledTaskXml(executable, CurrentUserSid), undo);
                    if (!TaskEnabled(RequireState().TaskXml)) throw new InvalidOperationException("新计划任务未启用。");
                    ChangeTask(TaskName, before.LegacyTaskXml, null, undo);
                    if (before.RunValue != null) ChangeRun(before, null, undo);
                    StartupState after = RequireState();
                    if (after.LegacyTaskXml != null || after.RunValue != null ||
                        !string.Equals(ExtractScheduledTaskCommandPath(after.TaskXml), executable, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("自启路径迁移校验失败。");
                }
                else if (before.RunValue is string && xml == null &&
                    !string.Equals(ExtractRunPath(before.RunValue), executable, StringComparison.OrdinalIgnoreCase))
                {
                    ChangeRun(before, RunCommand(executable), undo);
                    if (!Equals(RequireState().RunValue, RunCommand(executable)))
                        throw new InvalidOperationException("自启路径校验失败。");
                }
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message + Restore(before, undo);
            }
        }

        private static StartupState RequireState()
        {
            StartupState state = QueryStartup();
            if (state.Error != null) throw new InvalidOperationException(state.Error);
            return state;
        }

        public static string ApplyStartupChange(bool enabled, StartupState expected, out Func<string> rollback)
        {
            lock (ChangeLock) return ApplyStartupChangeLocked(enabled, expected, out rollback);
        }

        private static string ApplyStartupChangeLocked(bool enabled, StartupState expected, out Func<string> rollback)
        {
            rollback = null;
            List<Action> undo = new List<Action>();
            StartupState before = null;
            try
            {
                before = RequireState();
                if (expected != null && !SameState(expected, before))
                    throw new InvalidOperationException("自启状态已变化，请重新打开设置确认。");

                bool useTask = enabled && IsElevated() && IsManagedLocation(Application.ExecutablePath);
                if (useTask)
                {
                    ChangeTask(UserTaskName, before.TaskXml, BuildScheduledTaskXml(Application.ExecutablePath, CurrentUserSid), undo);
                    if (!TaskEnabled(RequireState().TaskXml)) throw new InvalidOperationException("新计划任务未启用。");
                }
                else if (enabled)
                {
                    ChangeRun(before, RunCommand(Application.ExecutablePath), undo);
                }

                if (!useTask && before.TaskXml != null) ChangeTask(UserTaskName, before.TaskXml, null, undo);
                if (before.LegacyTaskXml != null) ChangeTask(TaskName, before.LegacyTaskXml, null, undo);
                if ((useTask || !enabled) && before.RunValue != null) ChangeRun(before, null, undo);

                StartupState after = RequireState();
                if (after.LegacyTaskXml != null ||
                    (useTask && (!TaskEnabled(after.TaskXml) || after.RunValue != null)) ||
                    (!useTask && (after.TaskXml != null || !Equals(after.RunValue, enabled ? RunCommand(Application.ExecutablePath) : null))))
                    throw new InvalidOperationException("自启状态与请求不一致。");

                rollback = delegate { lock (ChangeLock) return Restore(before, undo); };
                return "";
            }
            catch (Exception ex)
            {
                return "更新开机自启失败：" + ex.Message + (undo.Count == 0 ? "" : Restore(before, undo));
            }
        }

        private static string Restore(StartupState before, List<Action> undo)
        {
            List<string> errors = new List<string>();
            for (int i = undo.Count - 1; i >= 0; i--)
            {
                try { undo[i](); }
                catch (Exception ex) { errors.Add(ex.Message); }
            }
            StartupState after = QueryStartup();
            if (!SameState(before, after)) errors.Add("自启恢复状态：" + after.Description);
            return errors.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, errors.ToArray());
        }

        private static string RunCommand(string executable)
        {
            // Elevated portable launches still create a normal, non-UAC Run entry.
            return "\"" + executable + "\" --autostart";
        }

        private static void ChangeRun(StartupState before, string value, List<Action> undo)
        {
            if (Equals(before.RunValue, value)) return;
            undo.Add(delegate { WriteRun(before.RunValue, before.RunKind); });
            WriteRun(value, RegistryValueKind.String);
        }

        private static void WriteRun(object value, RegistryValueKind kind)
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
            {
                if (key == null) throw new InvalidOperationException("无法打开开机自启注册表项。");
                if (value == null) key.DeleteValue(AppValueName, false);
                else key.SetValue(AppValueName, value, kind);
            }
        }

        private static void ChangeTask(string name, string before, string after, List<Action> undo)
        {
            if (before == after) return;
            undo.Add(delegate
            {
                // A failed command may have already completed. Read back before compensating.
                StartupState state = RequireState();
                string current = name == TaskName ? state.LegacyTaskXml : state.TaskXml;
                if (current != before) WriteTask(name, before);
            });
            WriteTask(name, after);
        }

        internal static string BuildScheduledTaskXml(string exePath, string userId)
        {
            string escapedExe = SecurityElement.Escape(exePath);
            string escapedUser = SecurityElement.Escape(userId);
            return
                "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" +
                "<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n" +
                "  <Triggers>\r\n" +
                "    <LogonTrigger>\r\n" +
                "      <Enabled>true</Enabled>\r\n" +
                "      <UserId>" + escapedUser + "</UserId>\r\n" +
                "    </LogonTrigger>\r\n" +
                "  </Triggers>\r\n" +
                "  <Principals>\r\n" +
                "    <Principal id=\"Author\">\r\n" +
                "      <UserId>" + escapedUser + "</UserId>\r\n" +
                "      <LogonType>InteractiveToken</LogonType>\r\n" +
                "      <RunLevel>HighestAvailable</RunLevel>\r\n" +
                "    </Principal>\r\n" +
                "  </Principals>\r\n" +
                "  <Settings>\r\n" +
                "    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n" +
                "    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n" +
                "    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n" +
                "    <AllowHardTerminate>true</AllowHardTerminate>\r\n" +
                "    <StartWhenAvailable>false</StartWhenAvailable>\r\n" +
                "    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n" +
                "    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n" +
                "    <Enabled>true</Enabled>\r\n" +
                "    <Hidden>false</Hidden>\r\n" +
                "    <RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n" +
                "    <WakeToRun>false</WakeToRun>\r\n" +
                "    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n" +
                "    <Priority>7</Priority>\r\n" +
                "  </Settings>\r\n" +
                "  <Actions Context=\"Author\">\r\n" +
                "    <Exec>\r\n" +
                "      <Command>" + escapedExe + "</Command>\r\n" +
                "      <Arguments>--autostart</Arguments>\r\n" +
                "    </Exec>\r\n" +
                "  </Actions>\r\n" +
                "</Task>\r\n";
        }


        private static void WriteTask(string name, string xml)
        {
            if (xml == null)
            {
                RunSchtasks(name, "/Delete /TN \"" + name + "\" /F");
                return;
            }

            string xmlPath = Path.Combine(Path.GetTempPath(), "Win11Center_Task_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                using (FileStream file = new FileStream(xmlPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read))
                {
                    byte[] bom = Encoding.Unicode.GetPreamble();
                    byte[] bytes = Encoding.Unicode.GetBytes(xml);
                    file.Write(bom, 0, bom.Length);
                    file.Write(bytes, 0, bytes.Length);
                    file.Flush();
                    RunSchtasks(name, "/Create /TN \"" + name + "\" /XML \"" + xmlPath + "\" /F");
                }
            }
            finally
            {
                File.Delete(xmlPath);
            }
        }

        private static void RunSchtasks(string name, string arguments)
        {
            RunBounded(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), arguments, name);
        }

        internal static string RunBounded(string executable, string arguments, string operation)
        {
            Stopwatch deadline = Stopwatch.StartNew();
            ProcessStartInfo info = new ProcessStartInfo(executable, arguments);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            using (Process process = Process.Start(info))
            {
                if (process == null) throw new InvalidOperationException("无法启动任务计划程序命令。");
                Task<string> stdout = process.StandardOutput.ReadToEndAsync();
                Task<string> stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(Math.Max(0, 5000 - (int)deadline.ElapsedMilliseconds)) ||
                    !Task.WaitAll(new Task[] { stdout, stderr }, Math.Max(0, 5000 - (int)deadline.ElapsedMilliseconds)))
                {
                    if (!process.HasExited)
                    {
                        try { process.Kill(); }
                        catch (InvalidOperationException) { }
                        process.WaitForExit(250);
                    }
                    throw new TimeoutException("计划任务操作超时：" + operation);
                }
                if (process.ExitCode != 0)
                    throw new InvalidOperationException(operation + "（" + process.ExitCode + "）：" +
                        (string.IsNullOrWhiteSpace(stderr.Result) ? stdout.Result.Trim() : stderr.Result.Trim()));
                return stdout.Result;
            }
        }

        public static bool TryStartElevatedOnLaunch(bool openSettings)
        {
            string args = "--replace-pid=" + Process.GetCurrentProcess().Id + " --no-uac --origin-sid=" + CurrentUserSid;
            if (openSettings)
            {
                args = "--settings " + args;
            }
            return StartElevatedWithArgs(args);
        }

        public static bool RestartAsAdministrator()
        {
            string args = "--settings --replace-pid=" + Process.GetCurrentProcess().Id + " --no-uac --origin-sid=" + CurrentUserSid;
            return StartElevatedWithArgs(args);
        }

        private static bool StartElevatedWithArgs(string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = Application.ExecutablePath;
                psi.Arguments = arguments;
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool IsWindowsDarkMode()
        {
            return ReadPersonalizeDarkModeValue("AppsUseLightTheme", false);
        }

        public static bool IsSystemDarkMode()
        {
            return ReadPersonalizeDarkModeValue("SystemUsesLightTheme", IsWindowsDarkMode());
        }

        private static bool ReadPersonalizeDarkModeValue(string valueName, bool fallback)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue(valueName);
                        if (val is int)
                        {
                            return ((int)val) == 0;
                        }
                    }
                }
            }
            catch
            {
            }
            return fallback;
        }
    }
}
