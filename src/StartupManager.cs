using System;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Win11Center
{
    internal static class StartupManager
    {
        private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string AppValueName = "Win11Center";
        private const string TaskName = "Win11Center";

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

        public static void SyncStartupPathIfNeeded()
        {
            try
            {
                string currentExe = Application.ExecutablePath;
                if (string.IsNullOrEmpty(currentExe))
                {
                    return;
                }

                if (IsScheduledTaskPresent())
                {
                    if (IsElevated())
                    {
                        string taskXml = GetScheduledTaskXml();
                        string taskCmd = ExtractScheduledTaskCommandPath(taskXml);
                        bool pathChanged = !string.IsNullOrEmpty(taskCmd) &&
                            !string.Equals(taskCmd, currentExe, StringComparison.OrdinalIgnoreCase);
                        bool needsSettingsUpgrade = !string.IsNullOrEmpty(taskXml) &&
                            (taskXml.IndexOf("<DisallowStartIfOnBatteries>true</DisallowStartIfOnBatteries>", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             taskXml.IndexOf("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>", StringComparison.OrdinalIgnoreCase) < 0);
                        if (pathChanged || needsSettingsUpgrade)
                        {
                            string ignored;
                            CreateOrUpdateScheduledTask(currentExe, out ignored);
                        }
                    }
                }
                else if (IsLegacyRunKeyEnabled())
                {
                    string runCmd = GetLegacyRunKeyExePath();
                    if (!string.IsNullOrEmpty(runCmd) &&
                        !string.Equals(runCmd, currentExe, StringComparison.OrdinalIgnoreCase))
                    {
                        string ignored;
                        SetLegacyRunKeyEnabled(true, currentExe, out ignored);
                    }
                }
            }
            catch
            {
            }
        }

        public static bool IsStartupEnabled()
        {
            if (IsScheduledTaskPresent())
            {
                return true;
            }
            return IsLegacyRunKeyEnabled();
        }

        public static bool SetStartupEnabled(bool enabled, out string error)
        {
            error = string.Empty;
            if (enabled)
            {
                string exePath = Application.ExecutablePath;
                if (IsElevated())
                {
                    string taskErr;
                    if (!CreateOrUpdateScheduledTask(exePath, out taskErr))
                    {
                        error = taskErr;
                        return false;
                    }
                    // Clean up legacy Run key so Windows does not block elevated startup
                    TryDeleteLegacyRunKey();
                    return true;
                }
                return SetLegacyRunKeyEnabled(true, exePath, out error);
            }
            else
            {
                string taskErr;
                bool taskOk = DeleteScheduledTask(out taskErr);
                string runErr;
                bool runOk = SetLegacyRunKeyEnabled(false, null, out runErr);
                if (!taskOk && !runOk)
                {
                    error = taskErr + Environment.NewLine + runErr;
                    return false;
                }
                if (!taskOk)
                {
                    error = taskErr;
                    return false;
                }
                if (!runOk)
                {
                    error = runErr;
                    return false;
                }
                return true;
            }
        }

        private static bool IsLegacyRunKeyEnabled()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                    {
                        return false;
                    }
                    object val = key.GetValue(AppValueName);
                    return val != null && !string.IsNullOrEmpty(val.ToString());
                }
            }
            catch
            {
                return false;
            }
        }

        private static void TryDeleteLegacyRunKey()
        {
            string ignored;
            SetLegacyRunKeyEnabled(false, null, out ignored);
        }

        private static bool SetLegacyRunKeyEnabled(bool enabled, string exePath, out string error)
        {
            error = string.Empty;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key == null)
                    {
                        if (!enabled)
                        {
                            return true;
                        }
                        error = "无法打开开机自启注册表项。";
                        return false;
                    }

                    if (enabled)
                    {
                        key.SetValue(AppValueName, "\"" + exePath + "\" --autostart");
                    }
                    else
                    {
                        if (key.GetValue(AppValueName) != null)
                        {
                            key.DeleteValue(AppValueName, false);
                        }
                    }
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private static string GetLegacyRunKeyExePath()
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null)
                    {
                        return string.Empty;
                    }
                    object val = key.GetValue(AppValueName);
                    if (val == null)
                    {
                        return string.Empty;
                    }
                    return ExtractExePath(val.ToString());
                }
            }
            catch
            {
                return string.Empty;
            }
        }

        private static string ExtractExePath(string rawCommand)
        {
            if (string.IsNullOrEmpty(rawCommand))
            {
                return string.Empty;
            }
            string s = rawCommand.Trim();
            if (s.StartsWith("\""))
            {
                int endQuote = s.IndexOf('"', 1);
                if (endQuote > 1)
                {
                    return s.Substring(1, endQuote - 1).Trim();
                }
            }
            int spaceIdx = s.IndexOf(' ');
            return spaceIdx > 0 ? s.Substring(0, spaceIdx).Trim() : s;
        }

        private static bool IsScheduledTaskPresent()
        {
            string ignored;
            return RunSchtasks("/Query /TN \"" + TaskName + "\"", out ignored) == 0;
        }

        private static string GetScheduledTaskXml()
        {
            string xml;
            if (RunSchtasks("/Query /TN \"" + TaskName + "\" /XML", out xml) != 0 || string.IsNullOrEmpty(xml))
            {
                return string.Empty;
            }
            return xml;
        }

        private static string ExtractScheduledTaskCommandPath(string xml)
        {
            if (string.IsNullOrEmpty(xml))
            {
                return string.Empty;
            }
            const string openTag = "<Command>";
            const string closeTag = "</Command>";
            int start = xml.IndexOf(openTag, StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                return string.Empty;
            }
            start += openTag.Length;
            int end = xml.IndexOf(closeTag, start, StringComparison.OrdinalIgnoreCase);
            if (end <= start)
            {
                return string.Empty;
            }
            string rawCmd = xml.Substring(start, end - start)
                .Replace("&amp;", "&")
                .Replace("&quot;", "\"")
                .Replace("&lt;", "<")
                .Replace("&gt;", ">")
                .Replace("&apos;", "'");
            return ExtractExePath(rawCmd);
        }

        private static string GetCurrentUserPrincipalId()
        {
            try
            {
                using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                {
                    if (identity != null)
                    {
                        if (identity.User != null && !string.IsNullOrEmpty(identity.User.Value))
                        {
                            return identity.User.Value;
                        }
                        if (!string.IsNullOrEmpty(identity.Name))
                        {
                            return identity.Name;
                        }
                    }
                }
            }
            catch
            {
            }
            return Environment.UserDomainName + "\\" + Environment.UserName;
        }

        private static string BuildScheduledTaskXml(string exePath, string userId)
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

        private static bool CreateOrUpdateScheduledTask(string exePath, out string error)
        {
            string xmlPath = Path.Combine(Path.GetTempPath(), "Win11Center_Task_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                string xml = BuildScheduledTaskXml(exePath, GetCurrentUserPrincipalId());
                File.WriteAllText(xmlPath, xml, Encoding.Unicode);

                string args = "/Create /TN \"" + TaskName + "\" /XML \"" + xmlPath + "\" /F";
                string output;
                int exitCode = RunSchtasks(args, out output);
                if (exitCode == 0)
                {
                    error = string.Empty;
                    return true;
                }
                error = string.IsNullOrEmpty(output)
                    ? "创建开机自启计划任务失败（退出码 " + exitCode + "）。"
                    : output.Trim();
                return false;
            }
            catch (Exception ex)
            {
                error = "创建开机自启计划任务失败：" + ex.Message;
                return false;
            }
            finally
            {
                try
                {
                    if (File.Exists(xmlPath))
                    {
                        File.Delete(xmlPath);
                    }
                }
                catch
                {
                }
            }
        }

        private static bool DeleteScheduledTask(out string error)
        {
            error = string.Empty;
            if (!IsScheduledTaskPresent())
            {
                return true;
            }
            string output;
            int exitCode = RunSchtasks("/Delete /TN \"" + TaskName + "\" /F", out output);
            if (exitCode == 0)
            {
                return true;
            }
            if (!IsElevated())
            {
                error = "该开机自启任务由管理员创建，请先点击「以管理员身份重启」后再取消或清理。";
                return false;
            }
            error = string.IsNullOrEmpty(output)
                ? "删除开机自启计划任务失败（退出码 " + exitCode + "）。"
                : output.Trim();
            return false;
        }

        private static int RunSchtasks(string arguments, out string output)
        {
            output = string.Empty;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "schtasks.exe";
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                using (Process proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        return -1;
                    }
                    StringBuilder errBuf = new StringBuilder();
                    proc.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs e)
                    {
                        if (e.Data != null)
                        {
                            errBuf.AppendLine(e.Data);
                        }
                    };
                    proc.BeginErrorReadLine();
                    string stdOut = proc.StandardOutput.ReadToEnd();
                    proc.WaitForExit(5000);
                    string stdErr = errBuf.ToString();
                    output = !string.IsNullOrEmpty(stdOut) ? stdOut : stdErr;
                    if (proc.ExitCode != 0 && !string.IsNullOrEmpty(stdErr))
                    {
                        output = stdErr;
                    }
                    return proc.ExitCode;
                }
            }
            catch (Exception ex)
            {
                output = ex.Message;
                return -1;
            }
        }

        public static bool TryStartElevatedOnLaunch(bool openSettings)
        {
            string args = "--replace-pid=" + Process.GetCurrentProcess().Id + " --no-uac";
            if (openSettings)
            {
                args = "--settings " + args;
            }
            return StartElevatedWithArgs(args);
        }

        public static bool RestartAsAdministrator()
        {
            string args = "--settings --replace-pid=" + Process.GetCurrentProcess().Id + " --no-uac";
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
