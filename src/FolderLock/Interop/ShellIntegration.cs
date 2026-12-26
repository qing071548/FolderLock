using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using FolderLock.Guard;

namespace FolderLock.Interop
{
    public enum ShellCommandKind
    {
        EncryptFolder,
        EncryptFile,
        UnlockFile
    }

    /// <summary>
    /// A command delivered from an Explorer context-menu verb to the running UI instance.
    /// Paths are base64-encoded so quotes, spaces and Unicode can never break the queue.
    /// </summary>
    public sealed class ShellCommand
    {
        public readonly ShellCommandKind Kind;
        public readonly string Path;

        public ShellCommand(ShellCommandKind kind, string path)
        {
            Kind = kind;
            Path = path ?? "";
        }

        public static ShellCommand TryParse(string[] args)
        {
            if (args == null || args.Length < 1) return null;
            string mode = (args[0] ?? "").ToLowerInvariant();
            ShellCommandKind kind;
            if (mode == "--encrypt-folder") kind = ShellCommandKind.EncryptFolder;
            else if (mode == "--encrypt-file") kind = ShellCommandKind.EncryptFile;
            else if (mode == "--unlock-file") kind = ShellCommandKind.UnlockFile;
            else return null;
            return new ShellCommand(kind, args.Length >= 2 ? args[1] : "");
        }

        public string ToLine()
        {
            return KindCode(Kind) + "|" + Convert.ToBase64String(Encoding.UTF8.GetBytes(Path ?? ""));
        }

        public static ShellCommand FromLine(string line)
        {
            if (String.IsNullOrWhiteSpace(line)) return null;
            int bar = line.IndexOf('|');
            if (bar <= 0 || bar >= line.Length - 1) return null;
            string code = line.Substring(0, bar);
            ShellCommandKind kind;
            if (code == "encrypt-folder") kind = ShellCommandKind.EncryptFolder;
            else if (code == "encrypt-file") kind = ShellCommandKind.EncryptFile;
            else if (code == "unlock-file") kind = ShellCommandKind.UnlockFile;
            else return null;
            try
            {
                byte[] bytes = Convert.FromBase64String(line.Substring(bar + 1));
                return new ShellCommand(kind, Encoding.UTF8.GetString(bytes));
            }
            catch (FormatException) { return null; }
        }

        private static string KindCode(ShellCommandKind kind)
        {
            switch (kind)
            {
                case ShellCommandKind.EncryptFolder: return "encrypt-folder";
                case ShellCommandKind.EncryptFile: return "encrypt-file";
                default: return "unlock-file";
            }
        }
    }

    /// <summary>
    /// Durable-enough local hand-off between a short-lived Explorer-launched process and the
    /// single UI instance. All access is serialized with a session-local named mutex.
    /// </summary>
    public static class ShellCommandQueue
    {
        private const string MutexName = "Local\\FolderLock.ShellCommands.v1";
        private const string QueueFileName = "shell-commands.txt";

        public static string QueuePath(string dataDir)
        {
            return System.IO.Path.Combine(dataDir, QueueFileName);
        }

        public static void Enqueue(string dataDir, ShellCommand command)
        {
            if (String.IsNullOrEmpty(dataDir)) throw new ArgumentException("dataDir");
            if (command == null) throw new ArgumentNullException("command");
            Directory.CreateDirectory(dataDir);
            using (Mutex mutex = new Mutex(false, MutexName))
            {
                bool taken = false;
                try
                {
                    try { taken = mutex.WaitOne(3000); }
                    catch (AbandonedMutexException) { taken = true; }
                    if (!taken) throw new IOException("等待 FolderLock 命令队列超时。");
                    byte[] bytes = Encoding.UTF8.GetBytes(command.ToLine() + "\n");
                    using (FileStream fs = new FileStream(QueuePath(dataDir), FileMode.Append,
                        FileAccess.Write, FileShare.Read, 4096, FileOptions.WriteThrough))
                    {
                        fs.Write(bytes, 0, bytes.Length);
                    }
                }
                finally { if (taken) mutex.ReleaseMutex(); }
            }
        }

        public static ShellCommand[] Drain(string dataDir)
        {
            if (String.IsNullOrEmpty(dataDir) || !Directory.Exists(dataDir))
                return new ShellCommand[0];
            using (Mutex mutex = new Mutex(false, MutexName))
            {
                bool taken = false;
                try
                {
                    try { taken = mutex.WaitOne(3000); }
                    catch (AbandonedMutexException) { taken = true; }
                    if (!taken) return new ShellCommand[0];
                    string file = QueuePath(dataDir);
                    if (!File.Exists(file)) return new ShellCommand[0];
                    string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                    try { File.Delete(file); } catch (IOException) { }
                    List<ShellCommand> commands = new List<ShellCommand>();
                    for (int i = 0; i < lines.Length; i++)
                    {
                        ShellCommand command = ShellCommand.FromLine(lines[i]);
                        if (command != null) commands.Add(command);
                    }
                    return commands.ToArray();
                }
                finally { if (taken) mutex.ReleaseMutex(); }
            }
        }
    }

    /// <summary>
    /// Registers the per-user Explorer context-menu verbs and the .flock file association.
    /// HKCU registration needs no administrator rights and is refreshed on every app start.
    /// </summary>
    public static class ShellIntegration
    {
        private const string ClassesRoot = @"Software\Classes";
        private const string AppKey = @"Software\FolderLock";
        private const string FileProgId = "FolderLock.EncryptedFile";
        private const string FileProgIdDescription = "FolderLock 加密文件";
        private const string EncryptFileVerb = @"*\shell\FolderLockEncryptFile";
        private const string EncryptFolderVerb = @"Directory\shell\FolderLockEncryptFolder";
        private const string EncryptBackgroundVerb = @"Directory\Background\shell\FolderLockEncryptFolder";
        private const string OptOutValue = "ShellOptOut";

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        private static void NotifyShell()
        {
            try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); }
            catch { }
        }

        /// <summary>Creates or repairs the shell entries. Returns true when something changed.</summary>
        public static bool EnsureRegistered()
        {
            if (IsOptedOut()) return false;
            string exe = GuardConfig.ExePath;
            string icon = exe + ",0";
            bool changed = false;

            BackupFlockAssociationIfNeeded();
            changed |= EnsureVerb(EncryptFileVerb, "用 FolderLock 加密此文件", icon,
                Quote(exe) + " --encrypt-file \"%1\"", "NOT System.FileExtension:=\".flock\"");
            changed |= EnsureVerb(EncryptFolderVerb, "用 FolderLock 加密此文件夹", icon,
                Quote(exe) + " --encrypt-folder \"%1\"");
            changed |= EnsureVerb(EncryptBackgroundVerb, "用 FolderLock 加密当前文件夹", icon,
                Quote(exe) + " --encrypt-folder \"%V\"");

            changed |= EnsureFileAssociation(exe);
            if (changed) NotifyShell();
            return changed;
        }

        /// <summary>Re-enables the context-menu integration after an explicit unregistration.</summary>
        public static bool Enable()
        {
            using (RegistryKey app = Registry.CurrentUser.OpenSubKey(AppKey, true))
            {
                if (app != null) app.DeleteValue(OptOutValue, false);
            }
            return EnsureRegistered();
        }

        private static bool IsOptedOut()
        {
            using (RegistryKey app = Registry.CurrentUser.OpenSubKey(AppKey, false))
            {
                if (app == null) return false;
                object value = app.GetValue(OptOutValue, null);
                return value is int && (int)value != 0;
            }
        }

        /// <summary>Removes the shell entries while leaving encrypted data and vault records intact.</summary>
        public static void Unregister()
        {
            bool changed = false;
            changed |= DeleteTreeIfPresent(EncryptFileVerb);
            changed |= DeleteTreeIfPresent(EncryptFolderVerb);
            changed |= DeleteTreeIfPresent(EncryptBackgroundVerb);
            changed |= DeleteTreeIfPresent(FileProgId);

            using (RegistryKey flock = Registry.CurrentUser.OpenSubKey(ClassesRoot + "\\.flock", true))
            {
                if (flock != null)
                {
                    string current = flock.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                    if (String.Equals(current, FileProgId, StringComparison.OrdinalIgnoreCase))
                    {
                        using (RegistryKey backup = Registry.CurrentUser.OpenSubKey(AppKey, false))
                        {
                            bool had = backup != null && Convert.ToInt32(backup.GetValue("HadPreviousFlockProgId", 0)) != 0;
                            string previous = had && backup != null ? backup.GetValue("PreviousFlockProgId", null) as string : null;
                            if (had && !String.IsNullOrEmpty(previous)) flock.SetValue("", previous, RegistryValueKind.String);
                            else flock.DeleteValue("", false);
                        }
                        changed = true;
                    }
                }
            }
            using (RegistryKey flock = Registry.CurrentUser.OpenSubKey(ClassesRoot + "\\.flock", false))
            {
                if (flock != null && flock.ValueCount == 0 && flock.SubKeyCount == 0)
                {
                    try { Registry.CurrentUser.DeleteSubKeyTree(ClassesRoot + "\\.flock", false); changed = true; }
                    catch { }
                }
            }
            using (RegistryKey backup = Registry.CurrentUser.OpenSubKey(AppKey, true))
            {
                if (backup != null)
                {
                    backup.DeleteValue("HadPreviousFlockProgId", false);
                    backup.DeleteValue("PreviousFlockProgId", false);
                    backup.DeleteValue("FlockBackupDone", false);
                }
            }
            // Remember the explicit opt-out so a running background agent or the next
            // normal launch does not immediately put the menu back.
            using (RegistryKey app = Registry.CurrentUser.CreateSubKey(AppKey))
            {
                app.SetValue(OptOutValue, 1, RegistryValueKind.DWord);
            }
            if (changed) NotifyShell();
        }

        private static void BackupFlockAssociationIfNeeded()
        {
            using (RegistryKey app = Registry.CurrentUser.CreateSubKey(AppKey))
            {
                if (app.GetValue("FlockBackupDone", null) != null) return;
                string current = null;
                using (RegistryKey flock = Registry.CurrentUser.OpenSubKey(ClassesRoot + "\\.flock", false))
                {
                    if (flock != null)
                        current = flock.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                }
                if (!String.Equals(current, FileProgId, StringComparison.OrdinalIgnoreCase) && !String.IsNullOrEmpty(current))
                {
                    app.SetValue("HadPreviousFlockProgId", 1, RegistryValueKind.DWord);
                    app.SetValue("PreviousFlockProgId", current, RegistryValueKind.String);
                }
                else
                {
                    app.SetValue("HadPreviousFlockProgId", 0, RegistryValueKind.DWord);
                }
                app.SetValue("FlockBackupDone", 1, RegistryValueKind.DWord);
            }
        }

        private static bool EnsureVerb(string relativeKey, string label, string icon, string command, string appliesTo = null)
        {
            bool changed = false;
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(ClassesRoot + "\\" + relativeKey))
            {
                changed |= SetString(key, "", label);
                changed |= SetString(key, "Icon", icon);
                changed |= SetString(key, "MultiSelectModel", "Single");
                if (!String.IsNullOrEmpty(appliesTo)) changed |= SetString(key, "AppliesTo", appliesTo);
                using (RegistryKey cmd = key.CreateSubKey("command"))
                {
                    changed |= SetString(cmd, "", command);
                }
            }
            return changed;
        }

        private static bool EnsureFileAssociation(string exe)
        {
            bool changed = false;
            using (RegistryKey flock = Registry.CurrentUser.CreateSubKey(ClassesRoot + "\\.flock"))
            {
                changed |= SetString(flock, "", FileProgId);
            }
            using (RegistryKey prog = Registry.CurrentUser.CreateSubKey(ClassesRoot + "\\" + FileProgId))
            {
                changed |= SetString(prog, "", FileProgIdDescription);
                changed |= SetString(prog, "FriendlyTypeName", FileProgIdDescription);
                using (RegistryKey icon = prog.CreateSubKey("DefaultIcon"))
                {
                    changed |= SetString(icon, "", exe + ",0");
                }
                using (RegistryKey open = prog.CreateSubKey("shell\\open"))
                {
                    changed |= SetString(open, "", "用FolderLock解密此文件(夹)");
                    using (RegistryKey cmd = open.CreateSubKey("command"))
                    {
                        changed |= SetString(cmd, "", Quote(exe) + " --unlock-file \"%1\"");
                    }
                }
            }
            return changed;
        }

        private static bool SetString(RegistryKey key, string valueName, string value)
        {
            string current = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            if (String.Equals(current, value, StringComparison.Ordinal)) return false;
            key.SetValue(valueName, value, RegistryValueKind.String);
            return true;
        }

        private static bool DeleteTreeIfPresent(string relativeKey)
        {
            // Delete through the parent key handle. Registry.CurrentUser.DeleteSubKeyTree
            // with a deeply nested relative path did not remove the keys reliably here.
            string full = ClassesRoot + "\\" + relativeKey;
            int slash = full.LastIndexOf('\\');
            if (slash <= 0) return false;
            string parentPath = full.Substring(0, slash);
            string childName = full.Substring(slash + 1);
            using (RegistryKey parent = Registry.CurrentUser.OpenSubKey(parentPath, true))
            {
                if (parent == null) return false;
                using (RegistryKey existing = parent.OpenSubKey(childName, false))
                {
                    if (existing == null) return false;
                }
                try { parent.DeleteSubKeyTree(childName, false); return true; }
                catch { return false; }
            }
        }

        private static string Quote(string path)
        {
            return "\"" + path + "\"";
        }
    }
}
