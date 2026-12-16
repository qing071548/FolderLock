using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace FolderLock.Guard
{
    internal static class GuardConfig
    {
        public const string ServiceName = "FolderLockGuard";
        public const string DisplayName = "FolderLock 后台守护";
        public const string Description = "守护 FolderLock 的后台保护进程；在它退出或被结束后自动重新启动，使受保护文件夹继续在访问时要求密码。";
        public const string MutexName = "Local\\FolderLock.SingleInstance.v1";
        public const string ShowEventName = "Local\\FolderLock.ShowWindow.v1";
        public const string ExitEventName = "Local\\FolderLock.ExitForUninstall.v1";

        public static string ExePath { get { return Assembly.GetExecutingAssembly().Location; } }
        public static string AppDir { get { return Path.GetDirectoryName(ExePath); } }
        public static string DataDir { get { return Path.Combine(AppDir, "data"); } }
    }

    internal static class GuardRuntime
    {
        public static bool IsServiceRunning()
        {
            try
            {
                using (ServiceController sc = new ServiceController(GuardConfig.ServiceName))
                {
                    ServiceControllerStatus status = sc.Status;
                    return status == ServiceControllerStatus.Running || status == ServiceControllerStatus.StartPending;
                }
            }
            catch { return false; }
        }
    }

    public sealed class FolderLockGuardService : ServiceBase
    {
        private const uint MAXIMUM_ALLOWED = 0x02000000;
        private const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        private const uint CREATE_NEW_PROCESS_GROUP = 0x00000200;
        private static readonly TimeSpan SpawnDelay = TimeSpan.FromMilliseconds(1200);

        private ManualResetEvent _stop;
        private Thread _worker;
        private DateTime _absentSinceUtc = DateTime.MinValue;
        private DateTime _lastFailureLogUtc = DateTime.MinValue;

        public FolderLockGuardService()
        {
            ServiceName = GuardConfig.ServiceName;
            CanStop = true;
            CanShutdown = true;
            AutoLog = true;
        }

        protected override void OnStart(string[] args)
        {
            AppLog.Init(GuardConfig.DataDir);
            AppLog.Info("Guard service started");
            _absentSinceUtc = DateTime.MinValue;
            _stop = new ManualResetEvent(false);
            _worker = new Thread(WatchdogLoop);
            _worker.IsBackground = true;
            _worker.Name = "FolderLock guard watchdog";
            _worker.Start();
        }

        protected override void OnStop()
        {
            AppLog.Info("Guard service stop requested (background agent keeps running)");
            SignalStop();
        }

        protected override void OnShutdown()
        {
            SignalStop();
            base.OnShutdown();
        }

        private void SignalStop()
        {
            try { if (_stop != null) _stop.Set(); } catch { }
        }

        private void WatchdogLoop()
        {
            while (!_stop.WaitOne(500))
            {
                try
                {
                    if (HasInteractiveAgent())
                    {
                        _absentSinceUtc = DateTime.MinValue;
                        continue;
                    }

                    DateTime now = DateTime.UtcNow;
                    if (_absentSinceUtc == DateTime.MinValue)
                    {
                        _absentSinceUtc = now;
                        continue;
                    }
                    if (now - _absentSinceUtc < SpawnDelay) continue;

                    _absentSinceUtc = now;
                    if (LaunchAgent()) AppLog.Info("Guard restarted the background agent");
                }
                catch (Exception ex)
                {
                    LogFailure("Guard watchdog error: " + ex.Message, ex);
                    _absentSinceUtc = DateTime.UtcNow;
                }
            }
        }

        private static bool HasInteractiveAgent()
        {
            int self = Process.GetCurrentProcess().Id;
            Process[] processes;
            try { processes = Process.GetProcessesByName("FolderLock"); }
            catch { return false; }
            try
            {
                foreach (Process p in processes)
                {
                    try
                    {
                        if (p.Id != self && p.SessionId != 0) return true;
                    }
                    catch { }
                }
                return false;
            }
            finally
            {
                foreach (Process p in processes) { try { p.Dispose(); } catch { } }
            }
        }

        private bool LaunchAgent()
        {
            int sessionId = WTSGetActiveConsoleSessionId();
            if (sessionId < 0) return false;

            IntPtr userToken = IntPtr.Zero;
            IntPtr primaryToken = IntPtr.Zero;
            IntPtr environment = IntPtr.Zero;
            try
            {
                if (!WTSQueryUserToken(sessionId, out userToken))
                {
                    int error = Marshal.GetLastWin32Error();
                    if (error != 1008) LogFailure("WTSQueryUserToken failed, error " + error, null);
                    return false;
                }
                if (!DuplicateTokenEx(userToken, MAXIMUM_ALLOWED, IntPtr.Zero,
                        2, 1, out primaryToken))
                {
                    LogFailure("DuplicateTokenEx failed, error " + Marshal.GetLastWin32Error(), null);
                    return false;
                }
                if (!CreateEnvironmentBlock(out environment, primaryToken, false))
                {
                    LogFailure("CreateEnvironmentBlock failed, error " + Marshal.GetLastWin32Error(), null);
                    return false;
                }

                string exe = GuardConfig.ExePath;
                StringBuilder command = new StringBuilder("\"" + exe + "\" --background");
                STARTUPINFO startup = new STARTUPINFO();
                startup.cb = Marshal.SizeOf(typeof(STARTUPINFO));
                startup.lpDesktop = "winsta0\\default";
                PROCESS_INFORMATION info;
                bool ok = CreateProcessAsUserW(primaryToken, exe, command, IntPtr.Zero, IntPtr.Zero,
                    false, CREATE_UNICODE_ENVIRONMENT | CREATE_NEW_PROCESS_GROUP, environment,
                    GuardConfig.AppDir, ref startup, out info);
                if (!ok)
                {
                    LogFailure("CreateProcessAsUser failed, error " + Marshal.GetLastWin32Error(), null);
                    return false;
                }
                try { CloseHandle(info.hThread); } catch { }
                try { CloseHandle(info.hProcess); } catch { }
                return true;
            }
            catch (Exception ex)
            {
                LogFailure("Failed to launch background agent", ex);
                return false;
            }
            finally
            {
                if (environment != IntPtr.Zero) { try { DestroyEnvironmentBlock(environment); } catch { } }
                if (primaryToken != IntPtr.Zero) { try { CloseHandle(primaryToken); } catch { } }
                if (userToken != IntPtr.Zero) { try { CloseHandle(userToken); } catch { } }
            }
        }

        private void LogFailure(string message, Exception ex)
        {
            DateTime now = DateTime.UtcNow;
            if ((now - _lastFailureLogUtc).TotalSeconds < 60) return;
            _lastFailureLogUtc = now;
            AppLog.Error(message, ex);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX;
            public int dwY;
            public int dwXSize;
            public int dwYSize;
            public int dwXCountChars;
            public int dwYCountChars;
            public int dwFillAttribute;
            public int dwFlags;
            public short wShowWindow;
            public short cbReserved2;
            public IntPtr lpReserved2;
            public IntPtr hStdInput;
            public IntPtr hStdOutput;
            public IntPtr hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct PROCESS_INFORMATION
        {
            public IntPtr hProcess;
            public IntPtr hThread;
            public int dwProcessId;
            public int dwThreadId;
        }

        [DllImport("kernel32.dll")]
        private static extern int WTSGetActiveConsoleSessionId();
        [DllImport("wtsapi32.dll", SetLastError = true)]
        private static extern bool WTSQueryUserToken(int sessionId, out IntPtr phToken);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool DuplicateTokenEx(IntPtr hExistingToken, uint dwDesiredAccess,
            IntPtr lpTokenAttributes, int impersonationLevel, int tokenType, out IntPtr phNewToken);
        [DllImport("userenv.dll", SetLastError = true)]
        private static extern bool CreateEnvironmentBlock(out IntPtr lpEnvironment, IntPtr hToken, bool bInherit);
        [DllImport("userenv.dll")]
        private static extern bool DestroyEnvironmentBlock(IntPtr lpEnvironment);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool CreateProcessAsUserW(IntPtr hToken, string lpApplicationName,
            StringBuilder lpCommandLine, IntPtr lpProcessAttributes, IntPtr lpThreadAttributes,
            bool bInheritHandles, uint dwCreationFlags, IntPtr lpEnvironment, string lpCurrentDirectory,
            ref STARTUPINFO lpStartupInfo, out PROCESS_INFORMATION lpProcessInformation);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);
    }

    internal static class GuardInstaller
    {
        private const string SetupLogName = "guard-setup.log";

        public static int Run(bool install, bool silent)
        {
            AppLog.Init(GuardConfig.DataDir);
            StringBuilder journal = new StringBuilder();
            journal.AppendLine("==== " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + (install ? " install" : " uninstall") + " ====");
            bool success = false;
            string message;
            try
            {
                if (!IsAdministrator())
                {
                    message = "需要管理员权限才能安装或卸载后台守护。\n请以管理员身份运行相应脚本，或右键 FolderLock.exe 选择“以管理员身份运行”。";
                }
                else if (install)
                {
                    message = InstallCore(journal);
                    success = true;
                }
                else
                {
                    message = UninstallCore(journal);
                    success = true;
                }
            }
            catch (Exception ex)
            {
                message = "操作失败：\n" + ex.Message;
                journal.AppendLine("EXCEPTION: " + ex);
            }

            try
            {
                Directory.CreateDirectory(GuardConfig.DataDir);
                File.AppendAllText(Path.Combine(GuardConfig.DataDir, SetupLogName), journal.ToString(), Encoding.UTF8);
            }
            catch { }

            if (!silent)
            {
                MessageBox.Show(message, "FolderLock 后台守护", MessageBoxButtons.OK,
                    success ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            return success ? 0 : 1;
        }

        private static bool IsAdministrator()
        {
            try
            {
                System.Security.Principal.WindowsIdentity identity = System.Security.Principal.WindowsIdentity.GetCurrent();
                System.Security.Principal.WindowsPrincipal principal = new System.Security.Principal.WindowsPrincipal(identity);
                return principal.IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        private static string InstallCore(StringBuilder journal)
        {
            string name = GuardConfig.ServiceName;
            string exe = GuardConfig.ExePath;
            string binPath = "binPath= \"\\\"" + exe + "\\\" --service\"";
            string display = "DisplayName= \"" + GuardConfig.DisplayName + "\"";

            // If an older installation exists, stop it first so the binary path can be refreshed.
            ServiceController existing = TryGetService(name);
            if (existing != null)
            {
                using (existing)
                {
                    try
                    {
                        existing.Refresh();
                        if (existing.Status != ServiceControllerStatus.Stopped)
                        {
                            existing.Stop();
                            existing.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10));
                        }
                    }
                    catch (Exception ex) { journal.AppendLine("Stopping existing service: " + ex.Message); }
                }
            }

            int create = Sc("create " + name + " " + binPath + " start= auto " + display, journal);
            if (create != 0)
            {
                // 1073 = service already exists; in that case update it instead.
                if (create != 1073)
                    throw new InvalidOperationException("创建系统服务失败（sc.exe 退出码 " + create + "）。请确认当前账户有管理员权限。");
                int config = Sc("config " + name + " " + binPath + " start= auto " + display, journal);
                if (config != 0)
                    throw new InvalidOperationException("更新系统服务配置失败（sc.exe 退出码 " + config + "）。");
            }

            Sc("description " + name + " \"" + GuardConfig.Description + "\"", journal);
            Sc("failure " + name + " reset= 86400 actions= restart/1000/restart/5000/restart/15000", journal);
            Sc("failureflag " + name + " 1", journal);
            Sc("start " + name, journal);

            ServiceControllerStatus status = ServiceControllerStatus.Stopped;
            for (int i = 0; i < 20; i++)
            {
                ServiceController sc = TryGetService(name);
                if (sc != null)
                {
                    using (sc)
                    {
                        try
                        {
                            sc.Refresh();
                            status = sc.Status;
                            if (status == ServiceControllerStatus.Running) break;
                        }
                        catch { }
                    }
                }
                Thread.Sleep(250);
            }
            if (status != ServiceControllerStatus.Running)
                throw new InvalidOperationException("系统服务未能启动（当前状态：" + status + "）。请查看 data\\folderlock.log 与 data\\guard-setup.log。");

            journal.AppendLine("Service installed and running from: " + exe);
            return "后台守护已安装并启动。\n\n" +
                   "服务名：FolderLockGuard\n" +
                   "程序位置：" + exe + "\n\n" +
                   "现在即使关闭管理窗口、从托盘退出或结束后台进程，保护也会由服务自动恢复。\n" +
                   "说明：拥有管理员权限的人仍可停用或替换服务，无法做到“除重装系统外不可关闭”。\n" +
                   "如需彻底卸载，请以管理员身份运行同目录的 uninstall-service.bat。";
        }

        private static string UninstallCore(StringBuilder journal)
        {
            string name = GuardConfig.ServiceName;
            ServiceController sc = TryGetService(name);
            bool existed = sc != null;
            if (sc != null)
            {
                using (sc)
                {
                    try
                    {
                        sc.Refresh();
                        if (sc.Status != ServiceControllerStatus.Stopped)
                        {
                            sc.Stop();
                            try { sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(10)); }
                            catch (System.TimeoutException)
                            {
                                throw new InvalidOperationException("无法停止后台守护服务。请稍后重试，或在“服务”管理器中确认服务状态。");
                            }
                        }
                    }
                    catch (InvalidOperationException) { throw; }
                    catch (Exception ex) { throw new InvalidOperationException("停止后台守护服务失败：" + ex.Message); }
                }
            }

            // Ask the interactive background guard to lock everything and exit cleanly.
            try
            {
                using (EventWaitHandle exitEvent = EventWaitHandle.OpenExisting(GuardConfig.ExitEventName))
                {
                    exitEvent.Set();
                }
            }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (Exception ex) { journal.AppendLine("Opening exit event: " + ex.Message); }

            int self = Process.GetCurrentProcess().Id;
            DateTime deadline = DateTime.UtcNow.AddSeconds(15);
            List<int> remaining = new List<int>();
            while (DateTime.UtcNow < deadline)
            {
                remaining.Clear();
                Process[] processes = Process.GetProcessesByName("FolderLock");
                try
                {
                    foreach (Process p in processes)
                    {
                        try
                        {
                            if (p.Id != self && p.SessionId != 0) remaining.Add(p.Id);
                        }
                        catch { }
                    }
                }
                finally
                {
                    foreach (Process p in processes) { try { p.Dispose(); } catch { } }
                }
                if (remaining.Count == 0) break;
                Thread.Sleep(300);
            }
            if (remaining.Count > 0)
            {
                // Restore the watchdog and leave the running instance alone.
                if (existed) Sc("start " + name, journal);
                throw new InvalidOperationException(
                    "仍有一个 FolderLock 进程没有退出（可能正显示密码框，或仍有已解锁文件夹被程序占用）。\n" +
                    "后台守护服务已恢复运行。请关闭所有 FolderLock 窗口和占用文件的程序后重试卸载。");
            }

            if (existed)
            {
                int delete = Sc("delete " + name, journal);
                if (delete != 0)
                    throw new InvalidOperationException("删除系统服务失败（sc.exe 退出码 " + delete + "）。");
            }
            journal.AppendLine("Service uninstalled");
            return existed
                ? "后台守护已卸载。\n\n现在退出 FolderLock 后，密码弹窗与后台保护不会再自动运行；已经加密的文件夹和容器仍然保留，密码也仍然有效。再次运行 install-service.bat 可恢复守护，运行 FolderLock.exe 仍可手动解锁。"
                : "后台守护当前没有安装；已请求正在运行的后台保护进程正常退出。";
        }

        private static ServiceController TryGetService(string name)
        {
            try
            {
                ServiceController sc = new ServiceController(name);
                try { sc.Refresh(); return sc; }
                catch (InvalidOperationException) { sc.Dispose(); return null; }
                catch (Win32Exception ex)
                {
                    sc.Dispose();
                    if (ex.NativeErrorCode == 1060) return null;
                    return null;
                }
            }
            catch { return null; }
        }

        private static int Sc(string arguments, StringBuilder journal)
        {
            string scExe = Path.Combine(Environment.SystemDirectory, "sc.exe");
            ProcessStartInfo info = new ProcessStartInfo(scExe, arguments);
            info.UseShellExecute = false;
            info.CreateNoWindow = true;
            info.RedirectStandardOutput = true;
            info.RedirectStandardError = true;
            using (Process p = Process.Start(info))
            {
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(20000))
                {
                    try { p.Kill(); } catch { }
                    journal.AppendLine("sc " + arguments + " => TIMEOUT");
                    return -1;
                }
                int code = p.ExitCode;
                journal.AppendLine("sc " + arguments + " => " + code);
                if (!String.IsNullOrWhiteSpace(stdout)) journal.AppendLine(stdout.Trim());
                if (!String.IsNullOrWhiteSpace(stderr)) journal.AppendLine(stderr.Trim());
                return code;
            }
        }
    }
}
