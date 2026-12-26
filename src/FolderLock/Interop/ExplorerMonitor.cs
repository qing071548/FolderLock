using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using FolderLock.Core;

namespace FolderLock.Interop
{
    public sealed class VaultOpenedEventArgs : EventArgs
    {
        public long Hwnd;
        public string FolderPath;
        public VaultStatus Status;
    }

    public sealed class MonitorFailureEventArgs : EventArgs
    {
        public string FolderPath;
        public string Message;
    }

    /// <summary>
    /// Watches open Explorer windows through the Shell.Application COM automation
    /// server. It (1) catches navigation into a locked or unclean protected folder,
    /// moves that window away and asks the UI for a password prompt, and
    /// (2) automatically relocks an unlocked folder once no Explorer window is
    /// inside it anymore.
    /// </summary>
    public sealed class ExplorerMonitor : IDisposable
    {
        private sealed class WindowEntry
        {
            public long Hwnd;
            public string Path;
            public WindowEntry(long hwnd, string path) { Hwnd = hwnd; Path = path; }
        }

        private sealed class SessionWatch
        {
            public DateTime FirstTrackedUtc;
            public DateTime LastInsideUtc;
            public DateTime NextAttemptUtc;
            public bool SeenInside;
        }

        private readonly VaultManager _manager;
        private readonly ManualResetEvent _stop = new ManualResetEvent(false);
        private readonly Dictionary<string, SessionWatch> _watches = new Dictionary<string, SessionWatch>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _blockedSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> _lastFailureNotice = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _silentRelock = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _silentRelockGate = new object();
        private readonly object _visibleFoldersGate = new object();
        private string[] _visibleFolders = new string[0];
        private Thread _thread;
        private volatile bool _stopping;
        private bool _disposed;

        public event EventHandler<VaultOpenedEventArgs> BlockedNavigation;
        public event EventHandler<MonitorFailureEventArgs> AutoLockFailed;

        public ExplorerMonitor(VaultManager manager)
        {
            if (manager == null) throw new ArgumentNullException("manager");
            _manager = manager;
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "FolderLock Explorer monitor";
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
        }

        /// <summary>
        /// Returns true while any Explorer window is currently showing the folder.
        /// The snapshot is refreshed by the monitor thread on every scan.
        /// </summary>
        public bool IsFolderVisible(string folderPath)
        {
            if (String.IsNullOrWhiteSpace(folderPath)) return false;
            try
            {
                string folder = FsUtil.Normalize(folderPath);
                string[] snapshot;
                lock (_visibleFoldersGate) snapshot = _visibleFolders;
                for (int i = 0; i < snapshot.Length; i++)
                {
                    if (String.Equals(snapshot[i], folder, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Call just before relocking a folder from the UI. Explorer windows that
        /// were already showing that folder are moved out without opening another
        /// password prompt. The mark is cleared once no window is left inside.
        /// </summary>
        public void ArmSilentRelock(string folderPath)
        {
            if (String.IsNullOrEmpty(folderPath)) return;
            string folder = FsUtil.Normalize(folderPath);
            string root = _manager.MatchProtectedPath(folder);
            lock (_silentRelockGate) _silentRelock.Add(root ?? folder);
        }

        public void DisarmSilentRelock(string folderPath)
        {
            if (String.IsNullOrEmpty(folderPath)) return;
            string folder = FsUtil.Normalize(folderPath);
            string root = _manager.MatchProtectedPath(folder);
            lock (_silentRelockGate)
            {
                if (root != null) _silentRelock.Remove(root);
                _silentRelock.Remove(folder);
            }
        }

        private bool IsSilentRelockArmed(string root)
        {
            lock (_silentRelockGate) return _silentRelock.Contains(root);
        }

        private void ClearFinishedSilentRelocks(List<WindowEntry> entries)
        {
            lock (_silentRelockGate)
            {
                if (_silentRelock.Count == 0) return;
                List<string> finished = new List<string>();
                foreach (string root in _silentRelock)
                {
                    bool inside = false;
                    for (int i = 0; i < entries.Count; i++)
                    {
                        if (FsUtil.IsSameOrInside(entries[i].Path, root)) { inside = true; break; }
                    }
                    if (!inside) finished.Add(root);
                }
                foreach (string root in finished) _silentRelock.Remove(root);
            }
        }

        public void Stop(int joinMilliseconds)
        {
            _stopping = true;
            try { _stop.Set(); } catch (ObjectDisposedException) { }
            Thread t = _thread;
            if (t != null && t.IsAlive && t != Thread.CurrentThread)
            {
                try { t.Join(joinMilliseconds); } catch { }
            }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Stop(5000);
            _stop.Close();
        }

        private void Loop()
        {
            object shellObj = null;
            while (!_stopping)
            {
                try
                {
                    if (shellObj == null)
                    {
                        Type shellType = Type.GetTypeFromProgID("Shell.Application");
                        if (shellType == null) throw new InvalidOperationException("Shell.Application COM server is not available.");
                        shellObj = Activator.CreateInstance(shellType);
                    }
                    Poll(shellObj);
                }
                catch (Exception ex)
                {
                    AppLog.Error("Explorer monitor poll failed", ex);
                    ReleaseCom(shellObj);
                    shellObj = null;
                }
                if (_stopping) break;
                try { _stop.WaitOne(350); } catch (ObjectDisposedException) { break; }
            }
            ReleaseCom(shellObj);
        }

        private void Poll(object shellObject)
        {
            dynamic shell = shellObject;
            object windowsObject = null;
            try
            {
                windowsObject = shell.Windows();
                dynamic windows = windowsObject;
                int count = windows.Count;
                List<WindowEntry> entries = new List<WindowEntry>();
                HashSet<string> currentBlocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                DateTime now = DateTime.UtcNow;

                for (int i = 0; i < count; i++)
                {
                    object item = null;
                    try
                    {
                        item = windows.Item(i);
                        dynamic w = item;
                        long hwnd = 0;
                        try { hwnd = Convert.ToInt64(w.HWND); } catch { }
                        string url = null;
                        try { url = w.LocationURL as string; } catch { }
                        string local = UrlToLocalPath(url);
                        if (String.IsNullOrEmpty(local)) continue;
                        local = FsUtil.Normalize(local);
                        entries.Add(new WindowEntry(hwnd, local));

                        string root = _manager.MatchProtectedPath(local);
                        if (root == null) continue;
                        if (_manager.HasActiveSession(root)) continue;
                        VaultStatus status = _manager.GetStatus(root);
                        if (status != VaultStatus.Locked && status != VaultStatus.Unclean) continue;

                        string key = hwnd.ToString() + "|" + root.ToUpperInvariant();
                        currentBlocked.Add(key);
                        if (_blockedSeen.Contains(key)) continue;

                        bool silentRelock = IsSilentRelockArmed(root);
                        string parent = Path.GetDirectoryName(root);
                        if (String.IsNullOrEmpty(parent)) parent = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                        bool moved = TryNavigate(item, parent);
                        if (!moved && status == VaultStatus.Unclean)
                        {
                            // Never leave readable plaintext sitting in an Explorer window.
                            try { w.Quit(); } catch { }
                        }
                        if (silentRelock)
                        {
                            AppLog.Info("Moved Explorer window " + hwnd + " out after locking " + root + " (moved=" + moved + ")");
                            continue;
                        }
                        AppLog.Info("Blocked navigation into " + root + " in Explorer window " + hwnd + " (status " + status + ", moved=" + moved + ")");

                        EventHandler<VaultOpenedEventArgs> handler = BlockedNavigation;
                        if (handler != null)
                        {
                            try { handler(this, new VaultOpenedEventArgs { Hwnd = hwnd, FolderPath = root, Status = status }); }
                            catch (Exception ex) { AppLog.Error("BlockedNavigation handler failed", ex); }
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLog.Error("Skipping a Shell window while scanning", ex);
                    }
                    finally
                    {
                        ReleaseCom(item);
                    }
                }

                List<string> stale = new List<string>();
                foreach (string key in _blockedSeen) if (!currentBlocked.Contains(key)) stale.Add(key);
                foreach (string key in stale) _blockedSeen.Remove(key);

                string[] visible = new string[entries.Count];
                for (int i = 0; i < entries.Count; i++) visible[i] = entries[i].Path;
                lock (_visibleFoldersGate) _visibleFolders = visible;

                ClearFinishedSilentRelocks(entries);
                ProcessSessions(entries, now);
            }
            finally
            {
                ReleaseCom(windowsObject);
            }
        }

        private void ProcessSessions(List<WindowEntry> entries, DateTime now)
        {
            string[] paths = _manager.GetProtectedPaths();
            foreach (string root in paths)
            {
                if (_manager.GetStatus(root) != VaultStatus.Unlocked)
                {
                    _watches.Remove(root);
                    _lastFailureNotice.Remove(root);
                    continue;
                }

                SessionWatch watch;
                if (!_watches.TryGetValue(root, out watch))
                {
                    watch = new SessionWatch();
                    watch.FirstTrackedUtc = now;
                    watch.NextAttemptUtc = DateTime.MinValue;
                    _watches[root] = watch;
                }

                bool inside = false;
                for (int i = 0; i < entries.Count; i++)
                {
                    if (FsUtil.IsSameOrInside(entries[i].Path, root)) { inside = true; break; }
                }
                if (inside)
                {
                    watch.SeenInside = true;
                    watch.LastInsideUtc = now;
                    watch.NextAttemptUtc = DateTime.MinValue;
                    _lastFailureNotice.Remove(root);
                    continue;
                }

                // A freshly launched Explorer process can take several seconds
                // before ShellWindows reports its LocationURL.  Use a generous
                // first-window grace period so an opening window is not mistaken
                // for "no window inside" and relocked underneath the user.
                DateTime trigger = watch.SeenInside
                    ? watch.LastInsideUtc.AddMilliseconds(1800)
                    : watch.FirstTrackedUtc.AddMilliseconds(20000);
                if (now < trigger || now < watch.NextAttemptUtc) continue;

                try
                {
                    _manager.Relock(root);
                    _watches.Remove(root);
                    _lastFailureNotice.Remove(root);
                    AppLog.Info("Auto-relocked " + root);
                }
                catch (Exception ex)
                {
                    watch.NextAttemptUtc = now.AddSeconds(15);
                    AppLog.Error("Auto-relock failed for " + root, ex);
                    DateTime last;
                    if (!_lastFailureNotice.TryGetValue(root, out last) || now - last >= TimeSpan.FromSeconds(30))
                    {
                        _lastFailureNotice[root] = now;
                        EventHandler<MonitorFailureEventArgs> handler = AutoLockFailed;
                        if (handler != null)
                        {
                            try
                            {
                                handler(this, new MonitorFailureEventArgs
                                {
                                    FolderPath = root,
                                    Message = "无法自动锁定「" + root + "」：" + ex.Message + " 请关闭正在使用其中文件的程序，FolderLock 会继续重试。"
                                });
                            }
                            catch { }
                        }
                    }
                }
            }

            // Forget watches for folders that were removed from the vault list.
            if (_watches.Count > 0)
            {
                List<string> removed = new List<string>();
                foreach (string key in _watches.Keys)
                {
                    bool configured = false;
                    foreach (string p in paths) if (String.Equals(p, key, StringComparison.OrdinalIgnoreCase)) { configured = true; break; }
                    if (!configured) removed.Add(key);
                }
                foreach (string key in removed) { _watches.Remove(key); _lastFailureNotice.Remove(key); }
            }
        }

        private static string UrlToLocalPath(string url)
        {
            if (String.IsNullOrEmpty(url)) return null;
            try
            {
                Uri uri = new Uri(url);
                if (!uri.IsFile) return null;
                return uri.LocalPath;
            }
            catch { return null; }
        }

        private static bool TryNavigate(object windowObject, string targetFolder)
        {
            try
            {
                dynamic w = windowObject;
                string uri = new Uri(targetFolder.EndsWith("\\") ? targetFolder : targetFolder + "\\").AbsoluteUri;
                try { w.Navigate2(uri, 0); }
                catch { w.Navigate2(targetFolder, 0); }
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not move Explorer window away from protected folder", ex);
                return false;
            }
        }

        private static void ReleaseCom(object o)
        {
            if (o == null) return;
            try
            {
                if (Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o);
            }
            catch { }
        }
    }
}
