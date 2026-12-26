using System;
using System.IO;
using System.ServiceProcess;
using System.Threading;
using System.Windows.Forms;
using FolderLock.Core;
using FolderLock.Guard;
using FolderLock.Interop;
using FolderLock.UI;

namespace FolderLock
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string mode = args.Length > 0 ? (args[0] ?? String.Empty).ToLowerInvariant() : String.Empty;

            // Command-line modes must be handled before any WinForms initialization.
            if (mode == "--service")
            {
                ServiceBase.Run(new FolderLockGuardService());
                return 0;
            }
            if (mode == "--install-service" || mode == "--uninstall-service")
            {
                return GuardInstaller.Run(mode == "--install-service", HasArgument(args, "--silent"));
            }
            if (mode == "--shutdown")
            {
                try
                {
                    using (EventWaitHandle exit = EventWaitHandle.OpenExisting(GuardConfig.ExitEventName))
                    {
                        exit.Set();
                    }
                    return 0;
                }
                catch { return 1; }
            }
            if (mode == "--register-shell" || mode == "--unregister-shell")
            {
                try
                {
                    if (mode == "--register-shell") ShellIntegration.Enable();
                    else ShellIntegration.Unregister();
                    return 0;
                }
                catch { return 1; }
            }

            ShellCommand shellCommand = ShellCommand.TryParse(args);
            bool startHidden = mode == "--background" || shellCommand != null;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            string appDir = GuardConfig.AppDir;
            string dataDir = GuardConfig.DataDir;
            AppLog.Init(dataDir);

            try
            {
                if (ShellIntegration.EnsureRegistered())
                    AppLog.Info("Explorer context menu and .flock file association registered");
            }
            catch (Exception ex)
            {
                // A locked-down registry must never stop encryption from working.
                AppLog.Error("Could not register Explorer context menu", ex);
            }

            if (shellCommand != null)
            {
                try
                {
                    ShellCommandQueue.Enqueue(dataDir, shellCommand);
                }
                catch (Exception ex)
                {
                    AppLog.Error("Could not queue Explorer command", ex);
                    if (!startHidden)
                        MessageBox.Show("FolderLock 无法接收右键菜单操作：\n" + ex.Message,
                            "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
            }

            bool createdNew;
            Mutex mutex = new Mutex(true, GuardConfig.MutexName, out createdNew);
            if (!createdNew)
            {
                // A background guard already owns the mutex. A normal launch brings its UI forward;
                // a duplicate background launch simply returns quietly.
                if (!startHidden)
                {
                    for (int i = 0; i < 25; i++)
                    {
                        try
                        {
                            using (EventWaitHandle show = EventWaitHandle.OpenExisting(GuardConfig.ShowEventName))
                            {
                                show.Set();
                            }
                            break;
                        }
                        catch (WaitHandleCannotBeOpenedException) { Thread.Sleep(100); }
                        catch { break; }
                    }
                }
                mutex.Dispose();
                return 0;
            }

            EventWaitHandle showEvent = null;
            EventWaitHandle exitEvent = null;
            try
            {
                showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, GuardConfig.ShowEventName);
                exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, GuardConfig.ExitEventName);

                Application.ThreadException += delegate(object sender, ThreadExceptionEventArgs e)
                {
                    AppLog.Error("Unhandled UI exception", e.Exception);
                    MessageBox.Show("FolderLock 遇到了意外错误：\n" + e.Exception.Message,
                        "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                AppDomain.CurrentDomain.UnhandledException += delegate(object sender, UnhandledExceptionEventArgs e)
                {
                    AppLog.Error("Unhandled exception", e.ExceptionObject as Exception);
                };

                try
                {
                    VaultManager manager = new VaultManager(appDir, dataDir);
                    using (MainForm form = new MainForm(manager, showEvent, exitEvent, startHidden))
                    {
                        Application.Run(form);
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Error("Fatal startup error", ex);
                    MessageBox.Show("FolderLock 无法启动：\n" + ex.Message + "\n\n日志位置：" + Path.Combine(dataDir, "folderlock.log"),
                        "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                return 0;
            }
            finally
            {
                if (showEvent != null) showEvent.Dispose();
                if (exitEvent != null) exitEvent.Dispose();
                try { mutex.ReleaseMutex(); } catch { }
                mutex.Dispose();
            }
        }

        private static bool HasArgument(string[] args, string value)
        {
            foreach (string arg in args)
            {
                if (String.Equals(arg, value, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }
}
