using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using FolderLock.Core;
using FolderLock.Guard;
using FolderLock.Interop;

namespace FolderLock.UI
{
    public sealed class MainForm : Form
    {
        private const string WebsiteUrl = "https://qing071548.github.io/FolderLock/";

        private readonly VaultManager _manager;
        private readonly FileVaultManager _fileVault;
        private readonly RecoveryManager _recovery;
        private readonly ExplorerMonitor _monitor;
        private readonly EventWaitHandle _showEvent;
        private readonly EventWaitHandle _exitEvent;
        private readonly NotifyIcon _tray;
        private readonly ContextMenuStrip _trayMenu;
        private readonly ToolStripMenuItem _lockAllItem;
        private readonly ToolStripMenuItem _exitItem;
        private readonly FlowLayoutPanel _list;
        private readonly EmptyStatePanel _empty;
        private readonly FlatButton _addButton;
        private readonly FlatButton _addFileButton;
        private readonly FlatButton _websiteButton;
        private readonly FlatButton _recoveryButton;
        private readonly System.Windows.Forms.Timer _shellTimer;
        private readonly ToolTip _toolTip = new ToolTip();
        private readonly Icon _appIcon;
        private readonly Icon _trayIcon;
        private readonly HashSet<string> _prompting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _recovering = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private RegisteredWaitHandle _showRegistration;
        private RegisteredWaitHandle _exitRegistration;
        private bool _exiting;
        private bool _trayHintShown;
        private bool _started;
        private bool _startupRecoveryChecked;
        private bool _layingOutCards;
        private bool _startHidden;
        private bool _backgroundMode;
        private bool _shellCommandBusy;
        private readonly Dictionary<string, FileAutoLockWatch> _fileAutoLocks =
            new Dictionary<string, FileAutoLockWatch>(StringComparer.OrdinalIgnoreCase);

        private sealed class FileAutoLockWatch
        {
            public string ContainerPath;
            public string PlaintextPath;
            public readonly List<Process> Processes = new List<Process>();
            public DateTime StartedUtc;
            public DateTime LastBusyUtc;
            public DateTime NextAttemptUtc;
            public DateTime LastFailureLogUtc;
            public DateTime CaptureUntilUtc;
            public HashSet<int> PreexistingProcessIds;
            public bool SawAliveProcess;
            public bool SawFileBusy;
        }

        public MainForm(VaultManager manager, EventWaitHandle showEvent, EventWaitHandle exitEvent, bool startHidden)
        {
            if (manager == null) throw new ArgumentNullException("manager");
            _manager = manager;
            _fileVault = new FileVaultManager(manager);
            _recovery = new RecoveryManager(manager);
            try
            {
                // Files protected by an older build did not have the UI index yet.
                // Recovery records already know those paths, so use them to backfill.
                foreach (RecoveryRecord record in _recovery.GetRecords())
                {
                    if (record != null && !record.IsFolder)
                        _fileVault.RememberEncryptedFile(record.Path);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Seeding encrypted file list failed", ex);
            }
            _showEvent = showEvent;
            _exitEvent = exitEvent;
            _startHidden = startHidden;
            _appIcon = Theme.CreateAppIcon();
            _trayIcon = Theme.CreateTrayIcon();

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = "FolderLock · 文件夹锁";
            ClientSize = new Size(640, 700);
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.5f, FontStyle.Regular);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            Icon = _appIcon;
            DoubleBuffered = true;
            try { AutoScaleDimensions = new SizeF(96F, 96F); } catch { }

            MainHeader header = new MainHeader();
            Controls.Add(header);

            Label heading = new Label();
            heading.Text = "受保护的文件和文件夹";
            heading.Font = Theme.Font(12.5f, FontStyle.Bold);
            heading.ForeColor = Theme.Text;
            heading.BackColor = Theme.Bg;
            heading.AutoSize = true;
            heading.Location = new Point(24, 162);
            Controls.Add(heading);

            _addButton = FlatButton.PrimaryButton("＋ 保护文件夹");
            _addButton.Bounds = new Rectangle(640 - 24 - 136, 154, 136, 38);
            _addButton.Radius = 11;
            _addButton.Font = Theme.Font(9.5f, FontStyle.Bold);
            _addButton.Click += delegate { OpenAddFlow(); };
            Controls.Add(_addButton);

            _addFileButton = FlatButton.SecondaryButton("＋ 加密文件");
            _addFileButton.Bounds = new Rectangle(640 - 24 - 136 - 6 - 104, 154, 104, 38);
            _addFileButton.Radius = 11;
            _addFileButton.Font = Theme.Font(9.5f, FontStyle.Bold);
        _addFileButton.Click += delegate { OpenAddFileFlow(); };
        Controls.Add(_addFileButton);

            _websiteButton = FlatButton.SoftButton("访问官网 ↗");
            _websiteButton.Bounds = new Rectangle(112, 154, 90, 38);
            _websiteButton.Radius = 11;
            _websiteButton.Font = Theme.Font(9.5f, FontStyle.Bold);
            _websiteButton.Click += delegate { OpenWebsite(); };
            Controls.Add(_websiteButton);

            _recoveryButton = FlatButton.SoftButton("找回密码");
            _recoveryButton.Bounds = new Rectangle(112, 154, 84, 38);
            _recoveryButton.Radius = 11;
            _recoveryButton.Font = Theme.Font(9.5f, FontStyle.Bold);
            _recoveryButton.Click += delegate { ShowFindPassword(this, null); };
            Controls.Add(_recoveryButton);

        _list = new FlowLayoutPanel();
            _list.Location = new Point(24, 224);
            _list.Size = new Size(592, 416);
            _list.FlowDirection = FlowDirection.TopDown;
            _list.WrapContents = false;
            _list.AutoScroll = true;
            _list.BackColor = Theme.Bg;
            _list.Margin = new Padding(0);
            _list.Padding = new Padding(0);
            _list.TabStop = false;
            _list.Resize += delegate { LayoutCards(); };
            Controls.Add(_list);

            _empty = new EmptyStatePanel();
            _empty.Location = new Point(24, 224);
            _empty.Size = new Size(592, 416);
            _empty.AddRequested += delegate { OpenAddFlow(); };
            Controls.Add(_empty);
            _empty.BringToFront();

            _trayMenu = new ContextMenuStrip();
            _trayMenu.Font = Theme.Font(9f, FontStyle.Regular);
            ToolStripMenuItem openItem = new ToolStripMenuItem("打开 FolderLock");
            openItem.Font = Theme.Font(9f, FontStyle.Bold);
            openItem.Click += delegate { ShowMain(); };
            _trayMenu.Items.Add(openItem);
            _lockAllItem = new ToolStripMenuItem("锁定全部已解锁的文件夹");
            _lockAllItem.Click += delegate { LockAllSessions(); };
            _trayMenu.Items.Add(_lockAllItem);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _exitItem = new ToolStripMenuItem("退出 FolderLock");
            _exitItem.Click += delegate { TryExit(); };
            _trayMenu.Items.Add(_exitItem);
            _trayMenu.Opening += delegate
            {
                _exitItem.Text = GuardRuntime.IsServiceRunning()
                    ? "关闭管理界面（后台守护继续保护）"
                    : "退出 FolderLock";
                bool any = false;
                foreach (string p in _manager.GetProtectedPaths())
                {
                    if (_manager.GetStatus(p) == VaultStatus.Unlocked) { any = true; break; }
                }
                _lockAllItem.Enabled = any;
            };

            _tray = new NotifyIcon();
            _tray.Icon = _trayIcon;
            _tray.Text = "FolderLock 文件夹锁";
            _tray.ContextMenuStrip = _trayMenu;
            _tray.Visible = !_startHidden;
            _tray.DoubleClick += delegate { ShowMain(); };

            _monitor = new ExplorerMonitor(_manager);
            _monitor.BlockedNavigation += OnBlockedNavigation;
            _monitor.AutoLockFailed += OnAutoLockFailed;
            _manager.Changed += OnManagerChanged;

            _shellTimer = new System.Windows.Forms.Timer();
            _shellTimer.Interval = 450;
            _shellTimer.Tick += delegate { ProcessPendingShellCommands(); ProcessFileAutoLocks(); };
            Shown += OnShownHandler;
            FormClosing += OnFormClosingHandler;
            FormClosed += OnFormClosedHandler;

            if (_showEvent != null)
            {
                _showRegistration = ThreadPool.RegisterWaitForSingleObject(_showEvent, OnShowSignal, null, Timeout.Infinite, false);
            }
            if (_exitEvent != null)
            {
                _exitRegistration = ThreadPool.RegisterWaitForSingleObject(_exitEvent, OnExitSignal, null, Timeout.Infinite, false);
            }

            if (_startHidden)
            {
                ShowInTaskbar = false;
                Opacity = 0;
            }
            Resize += delegate { LayoutContent(); };
            LayoutContent();
            RefreshList();
        }

        private void OnShownHandler(object sender, EventArgs e)
        {
            if (_started) return;
            _started = true;
            RefreshList();
            _monitor.Start();
            _shellTimer.Start();
            try
            {
                BeginInvoke(new MethodInvoker(delegate
                {
                    RunStartupRecovery();
                    ProcessPendingShellCommands();
                }));
            }
            catch { }
            if (_startHidden)
            {
                _startHidden = false;
                _backgroundMode = true;
                try { BeginInvoke(new MethodInvoker(ApplyBackgroundMode)); } catch { }
            }
        }

        private void OnManagerChanged(object sender, EventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new MethodInvoker(RefreshList)); } catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
        }

        private void LayoutContent()
        {
            if (_list == null) return;
            int margin = 24;
            int contentWidth = Math.Max(400, ClientSize.Width - margin * 2);
            const int buttonGap = 6;
            // Point-sized captions grow with display DPI. Fit each button to its real
            // text before laying the top row out from right to left, otherwise Windows
            // paints an ellipsis even though the button was wide enough at 96 DPI.
            _addButton.FitWidth(136);
            _addFileButton.FitWidth(104);
            _websiteButton.FitWidth(90);
            _recoveryButton.FitWidth(84);
            _addButton.Left = ClientSize.Width - margin - _addButton.Width;
            _addFileButton.Left = _addButton.Left - _addFileButton.Width - buttonGap;
            _websiteButton.Left = _addFileButton.Left - _websiteButton.Width - buttonGap;
            _recoveryButton.Left = _websiteButton.Left - _recoveryButton.Width - buttonGap;

            int listTop = 208;
            int listHeight = Math.Max(200, ClientSize.Height - margin - 12 - listTop);
            _list.Bounds = new Rectangle(margin, listTop, contentWidth, listHeight);
            _empty.Bounds = _list.Bounds;
            LayoutCards();
        }

        private void LayoutCards()
        {
            if (_layingOutCards || _list == null) return;
            _layingOutCards = true;
            try
            {
                int cardWidth = _list.ClientSize.Width - 2;
                if (cardWidth < 380) return;
                foreach (Control control in _list.Controls)
                {
                    VaultCard card = control as VaultCard;
                    if (card != null && card.Width != cardWidth) card.Width = cardWidth;
                }
            }
            finally { _layingOutCards = false; }
        }

        private void RefreshList()
        {
            if (IsDisposed) return;
            string[] paths = _manager.GetProtectedPaths();
            List<string> files = new List<string>(_fileVault.GetEncryptedFilePaths());
            foreach (string trackedFile in _fileVault.GetUnlockedFilePaths())
            {
                bool known = false;
                foreach (string existing in files)
                {
                    if (String.Equals(existing, trackedFile, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
                }
                if (!known) files.Add(trackedFile);
            }
            _list.SuspendLayout();
            try
            {
                while (_list.Controls.Count > 0)
                {
                    Control old = _list.Controls[0];
                    _list.Controls.RemoveAt(0);
                    old.Dispose();
                }
                foreach (string path in paths)
                {
                    VaultStatus status = _manager.GetStatus(path);
                    VaultCard card = new VaultCard(path, status);
                    card.UnlockRequested += OnUnlockRequested;
                    card.RelockRequested += OnRelockRequested;
                    card.RemoveRequested += OnRemoveRequested;
                    card.RecoverRequested += OnRecoverRequested;
                    card.RemoveMissingRequested += OnRemoveMissingRequested;
                    _toolTip.SetToolTip(card, path);
                    _list.Controls.Add(card);
                }
                foreach (string file in files)
                {
                    VaultStatus status;
                    if (!FsUtil.PathExists(file)) status = VaultStatus.Missing;
                    else if (_fileVault.HasActiveSession(file)) status = VaultStatus.Unlocked;
                    else if (_fileVault.HasPendingUnlockRecord(file)) status = VaultStatus.Unclean;
                    else status = VaultStatus.Locked;
                    VaultCard card = new VaultCard(file, status, true);
                    card.UnlockRequested += OnUnlockRequested;
                    card.RelockRequested += OnRelockRequested;
                    card.RemoveRequested += OnRemoveRequested;
                    card.RecoverRequested += OnRecoverRequested;
                    card.RemoveMissingRequested += OnRemoveMissingRequested;
                    _toolTip.SetToolTip(card, file);
                    _list.Controls.Add(card);
                }
            }
            finally { _list.ResumeLayout(); }

            bool empty = paths.Length == 0 && files.Count == 0;
            _list.Visible = !empty;
            _empty.Visible = empty;
            if (empty) _empty.BringToFront();
            LayoutCards();
        }

        private void OnUnlockRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card == null) return;
            if (card.IsFile) UnlockFileContainer(card.FolderPath);
            else UnlockAndOpen(card.FolderPath);
        }

        private void OnRelockRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card == null) return;
            if (card.IsFile) LockFileNow(card.FolderPath);
            else LockNow(card.FolderPath);
        }

        private void OnRemoveRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card == null) return;
            if (card.IsFile) RemoveFileProtection(card.FolderPath);
            else RemoveFolder(card.FolderPath, card.Status);
        }

        private void OnRecoverRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card == null) return;
            if (card.IsFile) RecoverFileProtection(card.FolderPath);
            else ShowRecovery(card.FolderPath);
        }

        private void OnRemoveMissingRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card == null) return;
            if (card.IsFile) RemoveMissingFileRecord(card.FolderPath);
            else RemoveMissingRecord(card.FolderPath);
        }

        private void UnlockAndOpen(string folder)
        {
            if (_prompting.Contains(folder)) return;
            _prompting.Add(folder);
            try
            {
                VaultStatus status = _manager.GetStatus(folder);
                if (status == VaultStatus.Missing)
                {
                    MessageBox.Show(this, "这个受保护的文件夹已经不存在了。\n\n" + folder, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (status == VaultStatus.Unclean)
                {
                    ShowRecovery(folder);
                    return;
                }
                if (status == VaultStatus.Locked)
                {
                    PromptDialog prompt = new PromptDialog(
                        "解锁文件夹",
                        "这个文件夹已加密。输入正确密码后会解密并自动打开；\n离开资源管理器后，它会自动重新锁定。",
                        folder, "密码", false, false, "解锁并打开", "",
                        delegate(string pwd, string unused) { _manager.Unlock(folder, pwd); },
                        showRecovery: true,
                        removeText: "移除保护",
                        removeAttempt: delegate(string pwd, string unused) { _manager.RemoveProtection(folder, pwd); },
                        removeConfirmation: "移除保护后，文件夹中的内容将被解密并保持未加密状态，并且不再需要密码。\n\n此操作不可撤销，确定要移除保护吗？");
                    prompt.RecoveryRequested += delegate { ShowFindPassword(prompt, folder); };
                    if (prompt.ShowDialog(this) == DialogResult.OK)
                    {
                        if (prompt.ProtectionRemoved)
                        {
                            AppLog.Info("Removed protection " + folder);
                            _recovery.RemoveForPath(folder);
                            try { _tray.ShowBalloonTip(2600, "FolderLock", "已移除保护，文件夹现在可以自由访问。", ToolTipIcon.Info); } catch { }
                        }
                        else
                        {
                            AppLog.Info("Unlocked " + folder);
                        }
                        RefreshList();
                        LaunchFolder(folder);
                    }
                }
                else if (status == VaultStatus.Unlocked)
                {
                    LaunchFolder(folder);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Unlock and open failed for " + folder, ex);
                MessageBox.Show(this, "无法打开文件夹：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { _prompting.Remove(folder); }
        }

        private void LaunchFolder(string folder)
        {
            try
            {
                Process.Start("explorer.exe", "\"" + folder + "\"");
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not launch Explorer for " + folder, ex);
                MessageBox.Show(this, "文件夹已经解锁，但无法自动打开资源管理器。\n\n" + ex.Message + "\n\n可以手动打开该文件夹，FolderLock 会自动允许访问。",
                    "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void LockNow(string folder)
        {
            try
            {
                if (_manager.GetStatus(folder) != VaultStatus.Unlocked) return;
                UseWaitCursor = true;
                Cursor = Cursors.WaitCursor;
                Refresh();
                _monitor.ArmSilentRelock(folder);
                _manager.Relock(folder);
                _tray.ShowBalloonTip(2200, "FolderLock", "已重新锁定：" + folder, ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                _monitor.DisarmSilentRelock(folder);
                AppLog.Error("Manual relock failed for " + folder, ex);
                MessageBox.Show(this, "无法重新锁定文件夹。请关闭正在使用其中文件的程序后重试。\n\n" + folder + "\n\n" + ex.Message,
                    "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                UseWaitCursor = false;
                Cursor = Cursors.Default;
                RefreshList();
            }
        }

        private void LockFileNow(string container)
        {
            try
            {
                if (!_fileVault.HasActiveSession(container)) return;
                UseWaitCursor = true;
                Cursor = Cursors.WaitCursor;
                Refresh();
                _fileVault.RelockFile(container);
                ForgetFileAutoLock(container);
                _tray.ShowBalloonTip(2200, "FolderLock", "已重新锁定文件：" + container, ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                AppLog.Error("Manual file relock failed for " + container, ex);
                MessageBox.Show(this, "无法重新锁定文件。请先关闭正在使用该文件的程序后重试。\n\n" + container +
                    "\n\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally
            {
                UseWaitCursor = false;
                Cursor = Cursors.Default;
                RefreshList();
            }
        }

        private void RemoveFileProtection(string container)
        {
            try
            {
                PromptDialog prompt = new PromptDialog(
                    "移除文件保护",
                    "移除保护后，文件会保持未加密状态，并且不再需要密码。\n请输入密码确认移除保护。",
                    container, "密码", false, false, "确认移除",
                    "此操作不可撤销，文件之后将不受 FolderLock 保护。",
                    delegate(string pwd, string unused) { _fileVault.RemoveFileProtection(container, pwd); },
                    showRecovery: true);
                prompt.RecoveryRequested += delegate { ShowFindPassword(prompt, container); };
                if (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    AppLog.Info("Removed file protection " + container);
                    ForgetFileAutoLock(container);
                    _recovery.RemoveForPath(container);
                    _tray.ShowBalloonTip(2200, "FolderLock", "已移除文件保护，原文件现在可以自由使用。", ToolTipIcon.Info);
                    RefreshList();
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Remove file protection failed for " + container, ex);
                MessageBox.Show(this, "无法移除文件保护：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RecoverFileProtection(string container)
        {
            if (_prompting.Contains(container)) return;
            _prompting.Add(container);
            try
            {
                PromptDialog prompt = new PromptDialog(
                    "恢复文件保护",
                    "上次没有正常退出，这个文件的临时明文仍未重新锁定。\n请输入原密码，把当前内容重新加密为一个新的 .flock 容器。",
                    container, "文件：", "密码", false, false, "恢复保护", "",
                    delegate(string pwd, string unused) { _fileVault.RecoverUncleanFile(container, pwd); },
                    showRecovery: true);
                prompt.RecoveryRequested += delegate { ShowFindPassword(prompt, container); };
                if (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    AppLog.Info("Re-locked uncleaned file " + container);
                    ForgetFileAutoLock(container);
                    _tray.ShowBalloonTip(2600, "FolderLock", "已重新锁定文件：" + container, ToolTipIcon.Info);
                    RefreshList();
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Recover file protection failed for " + container, ex);
                MessageBox.Show(this, "恢复文件保护失败：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { _prompting.Remove(container); }
        }

        private void RemoveFolder(string folder, VaultStatus status)
        {
            if (status == VaultStatus.Unclean) { ShowRecovery(folder); return; }
            if (status == VaultStatus.Missing) { RemoveMissingRecord(folder); return; }
            try
            {
                string message = status == VaultStatus.Unlocked
                    ? "移除保护后，文件夹里的内容会保持未加密状态，并且不再需要密码。\n请输入密码确认移除保护。"
                    : "移除保护后，文件夹中的内容将被解密并保持未加密状态，并且不再需要密码。\n请输入密码确认移除保护。";
                PromptDialog prompt = new PromptDialog(
                    "移除文件夹保护", message, folder, "密码", false, false, "确认移除",
                    "此操作不可撤销，文件夹之后将不受 FolderLock 保护。",
                    delegate(string pwd, string unused) { _manager.RemoveProtection(folder, pwd); },
                    showRecovery: true);
                prompt.RecoveryRequested += delegate { ShowFindPassword(prompt, folder); };
                if (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    AppLog.Info("Removed protection " + folder);
                    _recovery.RemoveForPath(folder);
                    _tray.ShowBalloonTip(2200, "FolderLock", "已移除保护，文件夹现在可以自由访问。", ToolTipIcon.Info);
                    RefreshList();
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Remove protection failed for " + folder, ex);
                MessageBox.Show(this, "无法移除保护：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RemoveMissingRecord(string folder)
        {
            DialogResult answer = MessageBox.Show(this,
                "这个文件夹已经不存在：\n" + folder + "\n\n是否从 FolderLock 的受保护列表中移除这条记录？",
                "FolderLock", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
            try
            {
                _manager.RemoveMissingPath(folder);
                _recovery.RemoveForPath(folder);
                RefreshList();
            }
            catch (Exception ex)
            {
                AppLog.Error("Remove missing record failed for " + folder, ex);
                MessageBox.Show(this, "无法移除记录：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void RemoveMissingFileRecord(string container)
        {
            DialogResult answer = MessageBox.Show(this,
                "这个加密文件已经不存在：\n" + container + "\n\n是否从 FolderLock 的受保护列表中移除这条记录？",
                "FolderLock", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;
            try
            {
                _fileVault.ForgetEncryptedFile(container);
                ForgetFileAutoLock(container);
                _recovery.RemoveForPath(container);
                RefreshList();
            }
            catch (Exception ex)
            {
                AppLog.Error("Remove missing encrypted file record failed for " + container, ex);
                MessageBox.Show(this, "无法移除记录：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenAddFlow()
        {
            using (FolderBrowserDialog picker = new FolderBrowserDialog())
            {
                picker.Description = "选择要设置密码保护的文件夹";
                picker.ShowNewFolderButton = false;
                try
                {
                    string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    if (Directory.Exists(docs)) picker.SelectedPath = docs;
                }
                catch { }
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                string folder = FsUtil.Normalize(picker.SelectedPath);
                ProtectFolder(folder);
            }
        }

        private void ProtectFolder(string folder)
        {
            try
            {
                PromptDialog prompt = new PromptDialog(
                    "保护文件夹",
                    "设置密码后，文件夹的内容会立即加密；\n以后每次打开都需要输入密码。",
                    folder, "设置密码", true, true, "加密并保护",
                    "密码至少 6 个字符；密码不会被保存，请务必牢记。",
                    delegate(string pwd, string confirm) { _manager.AddVault(folder, pwd); },
                    showRecoveryOption: true);
                if (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    AppLog.Info("Protected " + folder);
                    _tray.ShowBalloonTip(2800, "FolderLock", "已加密并保护：" + folder, ToolTipIcon.Info);
                    RefreshList();
                    if (prompt.SaveRecoveryToBrowser) CreateAndShowRecoveryTicket(RecoveryManager.KindFolder, folder, prompt.EnteredPassword);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Protect folder failed for " + folder, ex);
                MessageBox.Show(this, "无法保护文件夹：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenAddFileFlow()
        {
            using (OpenFileDialog picker = new OpenFileDialog())
            {
                picker.Title = "选择要加密的文件";
                picker.Filter = "所有文件 (*.*)|*.*";
                picker.CheckFileExists = true;
                picker.Multiselect = false;
                try
                {
                    string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                    if (Directory.Exists(docs)) picker.InitialDirectory = docs;
                }
                catch { }
                if (picker.ShowDialog(this) != DialogResult.OK) return;
                string file;
                try { file = FsUtil.Normalize(picker.FileName); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "无法读取所选文件：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                if (FileVaultManager.IsContainerPath(file)) UnlockFileContainer(file);
                else ProtectFile(file);
            }
        }

        private void OpenWebsite()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = WebsiteUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                AppLog.Error("Opening website failed", ex);
                MessageBox.Show(this, "无法打开官网：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void ShowFindPassword(IWin32Window owner, string filterPath)
        {
            try
            {
                using (FindPasswordDialog dialog = new FindPasswordDialog(_recovery, filterPath))
                {
                    if (dialog.ShowDialog(owner) == DialogResult.OK)
                    {
                        AppLog.Info("Password reset for " + (String.IsNullOrEmpty(filterPath) ? "selected object" : filterPath));
                        RefreshList();
                        MessageBox.Show(owner,
                            "密码已重设。请使用新密码解锁，并保存刚刚显示的手机找回凭证。",
                            "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Find password dialog failed", ex);
                MessageBox.Show(owner, "打开找回密码时出错：\n" + ex.Message,
                    "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void CreateAndShowRecoveryTicket(string kind, string path, string password)
        {
            try
            {
                RecoveryTicket ticket = _recovery.CreateRecord(kind, path, password);
                if (ticket == null) return;
                using (RecoveryTicketDialog dialog = new RecoveryTicketDialog(ticket))
                {
                    dialog.ShowDialog(this);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not create mobile recovery ticket for " + path, ex);
                MessageBox.Show(this,
                    "对象已经加密，但手机找回凭证生成失败：\n" + ex.Message +
                    "\n\n你仍可使用刚才设置的密码解锁。可以稍后在“找回密码”中查看说明。",
                    "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ProtectFile(string file)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(file))
                    throw new VaultOperationException("文件路径为空。");
                string norm = FsUtil.Normalize(file);
                if (FileVaultManager.IsContainerPath(norm))
                {
                    UnlockFileContainer(norm);
                    return;
                }
                if (FsUtil.DirectoryExists(norm))
                    throw new VaultOperationException("请选择一个文件，而不是文件夹。");
                if (!File.Exists(FsUtil.Long(norm)))
                    throw new VaultOperationException("文件不存在： " + norm);
                PromptDialog prompt = new PromptDialog(
                    "加密文件",
                    "设置密码后，这个文件会被加密为旁边的 .flock 容器；\n原文件会被移除，之后只有输入密码才能恢复。",
                    norm, "文件：", "设置密码", true, true, "加密并保护",
                    "密码至少 6 个字符；密码不会被保存，请务必牢记。",
                    delegate(string pwd, string confirm) { _fileVault.EncryptFile(norm, pwd); },
                    showRecoveryOption: true);
                if (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    string container = FileVaultManager.ContainerPathFor(norm);
                    AppLog.Info("Encrypted file " + norm + " -> " + container);
                    try { _tray.ShowBalloonTip(2800, "FolderLock", "文件已加密：" + container, ToolTipIcon.Info); } catch { }
                    MessageBox.Show(this,
                        "文件已加密。\n\n原文件已被移除，并创建了加密容器：\n" + container +
                        "\n\n以后双击 .flock 文件，或在资源管理器中右键选择“用 FolderLock 解密并打开”，输入密码即可恢复原文件。",
                        "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    RefreshList();
                    if (prompt.SaveRecoveryToBrowser) CreateAndShowRecoveryTicket(RecoveryManager.KindFile, container, prompt.EnteredPassword);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Encrypt file flow failed for " + file, ex);
                MessageBox.Show(this, "无法加密文件：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void UnlockFileContainer(string container)
        {
            try
            {
                if (String.IsNullOrWhiteSpace(container))
                    throw new VaultOperationException("加密文件路径为空。");
                string norm = FsUtil.Normalize(container);
                if (!FileVaultManager.IsContainerPath(norm))
                    throw new VaultOperationException("这不是 FolderLock 加密文件（扩展名必须是 .flock）。");
                if (!File.Exists(FsUtil.Long(norm)))
                    throw new VaultOperationException("加密文件不存在： " + norm);
                if (_fileVault.HasActiveSession(norm))
                {
                    string existingPlain = _fileVault.GetPlaintextPath(norm);
                    if (!String.IsNullOrEmpty(existingPlain) && File.Exists(FsUtil.Long(existingPlain)))
                    {
                        OpenDecryptedFile(norm, existingPlain);
                        return;
                    }
                }
                string restoredPath = null;
                PromptDialog prompt = new PromptDialog(
                    "解锁文件",
                    "这个文件已加密。输入正确密码后会临时恢复原文件并打开；\n文件仍受保护，关闭正在使用它的程序后会自动重新锁定。",
                    norm, "文件：", "密码", false, false, "解锁并打开", "",
                    delegate(string pwd, string confirm) { restoredPath = _fileVault.UnlockFile(norm, pwd); },
                    showRecovery: true,
                    removeText: "移除保护",
                    removeAttempt: delegate(string pwd, string unused) { restoredPath = _fileVault.RemoveFileProtection(norm, pwd); },
                    removeConfirmation: "移除保护后，文件会被解密并保持未加密状态，并且不再需要密码。\n\n此操作不可撤销，确定要移除保护吗？");
                prompt.RecoveryRequested += delegate { ShowFindPassword(prompt, norm); };
                if (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    if (prompt.ProtectionRemoved)
                    {
                        AppLog.Info("Removed file protection " + norm);
                        _recovery.RemoveForPath(norm);
                        _tray.ShowBalloonTip(2600, "FolderLock", "已移除文件保护，原文件现在可以自由使用。", ToolTipIcon.Info);
                    }
                    else
                    {
                    AppLog.Info("Decrypted file temporarily " + norm + " -> " + restoredPath);
                    }
                    RefreshList();
                    if (!String.IsNullOrEmpty(restoredPath)) OpenDecryptedFile(prompt.ProtectionRemoved ? null : norm, restoredPath);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Decrypt file flow failed for " + container, ex);
                MessageBox.Show(this, "无法解密文件：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void OpenDecryptedFile(string container, string restoredPath)
        {
            Process started = null;
            HashSet<int> existingProcessIds = null;
            try { existingProcessIds = SnapshotProcessIds(); } catch { }
            try
            {
                ProcessStartInfo info = new ProcessStartInfo();
                info.FileName = restoredPath;
                info.UseShellExecute = true;
                started = Process.Start(info);
            }
            catch (Exception ex)
            {
                AppLog.Error("Could not open decrypted file " + restoredPath, ex);
                MessageBox.Show(this, "文件已经解密并恢复到原位置，但无法自动打开：\n\n" + restoredPath +
                    "\n\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (!String.IsNullOrEmpty(container))
            {
                try { RegisterFileAutoLock(container, restoredPath, started, existingProcessIds); }
                catch (Exception ex) { AppLog.Error("Registering file auto-relock failed for " + container, ex); }
            }
        }

        private static HashSet<int> SnapshotProcessIds()
        {
            HashSet<int> ids = new HashSet<int>();
            Process[] all = Process.GetProcesses();
            for (int i = 0; i < all.Length; i++)
            {
                try { ids.Add(all[i].Id); } catch { }
                try { all[i].Dispose(); } catch { }
            }
            return ids;
        }

        private void RegisterFileAutoLock(string container, string restoredPath, Process process, HashSet<int> existingProcessIds)
        {
            if (String.IsNullOrWhiteSpace(container) || !_fileVault.HasActiveSession(container)) return;
            string norm = FsUtil.Normalize(container);
            DateTime now = DateTime.UtcNow;
            FileAutoLockWatch watch;
            if (!_fileAutoLocks.TryGetValue(norm, out watch))
            {
                watch = new FileAutoLockWatch();
                watch.ContainerPath = norm;
                watch.StartedUtc = now;
                watch.LastBusyUtc = now;
                _fileAutoLocks[norm] = watch;
            }
            watch.PlaintextPath = restoredPath;
            if (process != null) watch.Processes.Add(process);
            watch.PreexistingProcessIds = existingProcessIds;
            watch.CaptureUntilUtc = now.AddMilliseconds(4000);
            AppLog.Info("Tracking auto-relock for decrypted file " + norm + " (startedProcess=" + (process != null) + ")");
        }

        private void ForgetFileAutoLock(string container)
        {
            if (String.IsNullOrWhiteSpace(container)) return;
            string norm;
            try { norm = FsUtil.Normalize(container); }
            catch { return; }
            FileAutoLockWatch watch;
            if (!_fileAutoLocks.TryGetValue(norm, out watch)) return;
            _fileAutoLocks.Remove(norm);
            watch.PreexistingProcessIds = null;
            for (int i = 0; i < watch.Processes.Count; i++)
            {
                try { watch.Processes[i].Dispose(); } catch { }
            }
        }

        private void ForgetAllFileAutoLocks()
        {
            foreach (FileAutoLockWatch watch in new List<FileAutoLockWatch>(_fileAutoLocks.Values))
            {
                watch.PreexistingProcessIds = null;
                for (int i = 0; i < watch.Processes.Count; i++)
                {
                    try { watch.Processes[i].Dispose(); } catch { }
                }
            }
            _fileAutoLocks.Clear();
        }

        /// <summary>
        /// Called from the shell timer. A decrypted file is left alone while the
        /// program that opened it is alive or the file is still held open. Once
        /// that use has ended, the .flock container is restored automatically.
        /// If no editor process could be observed, wait until Explorer leaves the
        /// folder and the short launch grace has elapsed.
        /// </summary>
        private void ProcessFileAutoLocks()
        {
            if (IsDisposed || _fileAutoLocks.Count == 0) return;
            DateTime now = DateTime.UtcNow;
            List<FileAutoLockWatch> snapshot = new List<FileAutoLockWatch>(_fileAutoLocks.Values);
            for (int i = 0; i < snapshot.Count; i++)
            {
                FileAutoLockWatch watch = snapshot[i];
                try
                {
                    if (!_fileVault.HasActiveSession(watch.ContainerPath))
                    {
                        ForgetFileAutoLock(watch.ContainerPath);
                        continue;
                    }
                    if (watch.PreexistingProcessIds != null) CaptureNewProcesses(watch, now);
                    bool alive = false;
                    for (int p = 0; p < watch.Processes.Count; p++)
                    {
                        try
                        {
                            if (!watch.Processes[p].HasExited) { alive = true; break; }
                        }
                        catch { }
                    }
                    if (alive)
                    {
                        watch.SawAliveProcess = true;
                        watch.LastBusyUtc = now;
                        continue;
                    }

                    bool busy = false;
                    try { busy = IsFileBusy(watch.PlaintextPath); }
                    catch { busy = true; }
                    if (busy)
                    {
                        watch.SawFileBusy = true;
                        watch.LastBusyUtc = now;
                        continue;
                    }
                    if (now - watch.LastBusyUtc < TimeSpan.FromMilliseconds(1200)) continue;
                    if (now < watch.NextAttemptUtc) continue;

                    if (!watch.SawAliveProcess && !watch.SawFileBusy)
                    {
                        string dir = null;
                        try { dir = Path.GetDirectoryName(watch.PlaintextPath); } catch { }
                        bool explorerStillVisible = _monitor.IsFolderVisible(dir);
                        if (explorerStillVisible || now - watch.StartedUtc < TimeSpan.FromMilliseconds(3000)) continue;
                    }

                    try
                    {
                        _fileVault.RelockFile(watch.ContainerPath);
                        AppLog.Info("Auto-relocked decrypted file " + watch.ContainerPath);
                        ForgetFileAutoLock(watch.ContainerPath);
                        try { _tray.ShowBalloonTip(2200, "FolderLock", "已自动重新锁定文件：" + watch.ContainerPath, ToolTipIcon.Info); } catch { }
                        RefreshList();
                    }
                    catch (Exception ex)
                    {
                        watch.NextAttemptUtc = now.AddMilliseconds(900);
                        if (now - watch.LastFailureLogUtc >= TimeSpan.FromSeconds(10))
                        {
                            watch.LastFailureLogUtc = now;
                            AppLog.Error("Auto-relock failed for " + watch.ContainerPath, ex);
                        }
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Error("File auto-relock check failed", ex);
                }
            }
        }

        private static bool IsFileBusy(string path)
        {
            if (String.IsNullOrEmpty(path)) return false;
            try
            {
                if (!File.Exists(FsUtil.Long(path))) return false;
                using (FileStream stream = new FileStream(FsUtil.Long(path), FileMode.Open, FileAccess.Read, FileShare.None))
                {
                    stream.Close();
                }
                return false;
            }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return true; }
        }

        /// <summary>
        /// ShellExecute can return null for packaged desktop editors even though
        /// they create a new process (and a window) moments later. Capture those
        /// new processes for a few seconds so closing that editor still triggers
        /// the automatic relock.
        /// </summary>
        private static void CaptureNewProcesses(FileAutoLockWatch watch, DateTime now)
        {
            if (now > watch.CaptureUntilUtc)
            {
                watch.PreexistingProcessIds = null;
                return;
            }
            Process[] all = Process.GetProcesses();
            for (int i = 0; i < all.Length; i++)
            {
                Process candidate = all[i];
                bool keep = false;
                try
                {
                    int id = candidate.Id;
                    if (watch.PreexistingProcessIds.Contains(id)) continue;
                    bool alreadyTracked = false;
                    for (int j = 0; j < watch.Processes.Count; j++)
                    {
                        try { if (watch.Processes[j].Id == id) { alreadyTracked = true; break; } }
                        catch { }
                    }
                    if (alreadyTracked) continue;
                    string name = candidate.ProcessName;
                    if (String.IsNullOrEmpty(name) || String.Equals(name, "FolderLock", StringComparison.OrdinalIgnoreCase)) continue;
                    string title = "";
                    try { title = candidate.MainWindowTitle ?? ""; } catch { }
                    string fileName = null;
                    try { fileName = Path.GetFileName(watch.PlaintextPath); } catch { }
                    bool titleMatch = !String.IsNullOrEmpty(fileName) && !String.IsNullOrEmpty(title) &&
                        title.IndexOf(fileName, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool shell = String.Equals(name, "explorer", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "ShellExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "SearchHost", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "RuntimeBroker", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "TextInputHost", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "conhost", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "dllhost", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "sihost", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "taskhostw", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "Widgets", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "WidgetService", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "smartscreen", StringComparison.OrdinalIgnoreCase) ||
                        String.Equals(name, "SecurityHealthSystray", StringComparison.OrdinalIgnoreCase);
                    if (shell && !titleMatch) continue;
                    if (watch.Processes.Count > 0 && !titleMatch)
                    {
                        bool sameName = false;
                        for (int j = 0; j < watch.Processes.Count; j++)
                        {
                            try
                            {
                                if (String.Equals(watch.Processes[j].ProcessName, name, StringComparison.OrdinalIgnoreCase)) { sameName = true; break; }
                            }
                            catch { }
                        }
                        if (!sameName) continue;
                    }
                    watch.Processes.Add(candidate);
                    keep = true;
                }
                catch { }
                finally { if (!keep) { try { candidate.Dispose(); } catch { } } }
            }
        }

        private void ProcessPendingShellCommands()
        {
            if (IsDisposed || !IsHandleCreated || _shellCommandBusy) return;
            _shellCommandBusy = true;
            try
            {
                while (!IsDisposed)
                {
                    ShellCommand[] commands;
                    try { commands = ShellCommandQueue.Drain(_manager.DataDirectory); }
                    catch (Exception ex)
                    {
                        AppLog.Error("Could not read queued Explorer commands", ex);
                        break;
                    }
                    if (commands == null || commands.Length == 0) break;
                    foreach (ShellCommand command in commands)
                    {
                        if (IsDisposed) return;
                        try { HandleShellCommand(command); }
                        catch (Exception ex)
                        {
                            AppLog.Error("Explorer command failed", ex);
                            MessageBox.Show(this, "无法完成右键菜单操作：\n" + ex.Message,
                                "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        }
                    }
                }
            }
            finally { _shellCommandBusy = false; }
        }

        private void HandleShellCommand(ShellCommand command)
        {
            if (command == null) return;
            string raw = command.Path ?? "";
            if (command.Kind == ShellCommandKind.EncryptFolder)
            {
                if (String.IsNullOrWhiteSpace(raw))
                {
                    MessageBox.Show(this, "右键菜单没有提供文件夹路径。", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                string folder;
                try { folder = FsUtil.Normalize(raw); }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "文件夹路径无效：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (!Directory.Exists(FsUtil.Long(folder)))
                {
                    MessageBox.Show(this, "这个文件夹已经不存在：\n" + folder, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                if (_manager.MatchProtectedPath(folder) != null || _manager.GetStatus(folder) != VaultStatus.NotConfigured)
                {
                    MessageBox.Show(this, "这个文件夹已经受到 FolderLock 保护，无需重复加密：\n" + folder,
                        "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                ProtectFolder(folder);
                return;
            }

            if (String.IsNullOrWhiteSpace(raw))
            {
                MessageBox.Show(this, "右键菜单没有提供文件路径。", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string file;
            try { file = FsUtil.Normalize(raw); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "文件路径无效：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (!File.Exists(FsUtil.Long(file)))
            {
                MessageBox.Show(this, "这个文件已经不存在：\n" + file, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (command.Kind == ShellCommandKind.UnlockFile || FileVaultManager.IsContainerPath(file))
            {
                if (!FileVaultManager.IsContainerPath(file))
                {
                    MessageBox.Show(this, "这个文件不是 FolderLock 加密文件（扩展名必须是 .flock）。", "FolderLock",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                UnlockFileContainer(file);
            }
            else
            {
                ProtectFile(file);
            }
        }

        private void ShowRecovery(string folder)
        {
            if (_recovering.Contains(folder)) return;
            _recovering.Add(folder);
            try
            {
                if (_manager.GetStatus(folder) != VaultStatus.Unclean) return;
                bool hasContainer;
                try { hasContainer = File.Exists(FsUtil.Long(Path.Combine(folder, VaultManager.ContainerName))); }
                catch { hasContainer = true; }
                if (hasContainer)
                {
                    RecoveryChoiceDialog dialog = new RecoveryChoiceDialog(folder,
                        delegate(string pwd, bool keepChanges) { _manager.RecoverUnclean(folder, pwd, keepChanges); });
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        AppLog.Info("Recovered unclean folder " + folder);
                        _tray.ShowBalloonTip(2600, "FolderLock", "已恢复并重新锁定：" + folder, ToolTipIcon.Info);
                        RefreshList();
                    }
                }
                else
                {
                    PromptDialog dialog = new PromptDialog(
                        "重新加密文件夹",
                        "上次 FolderLock 没有正常退出，加密快照也已不存在，文件夹里目前仍有未加密的内容。请设置一个新密码，把当前内容重新加密。",
                        folder, "设置新密码", true, true, "重新加密并锁定",
                        "密码至少 6 个字符；密码不会被保存，请务必牢记。",
                        delegate(string pwd, string confirm) { _manager.RecoverOrphanLocked(folder, pwd); },
                        showRecoveryOption: true);
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        AppLog.Info("Re-encrypted orphaned plaintext folder " + folder);
                        _tray.ShowBalloonTip(2600, "FolderLock", "已重新加密并锁定：" + folder, ToolTipIcon.Info);
                        RefreshList();
                        if (dialog.SaveRecoveryToBrowser) CreateAndShowRecoveryTicket(RecoveryManager.KindFolder, folder, dialog.EnteredPassword);
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Recovery dialog failed for " + folder, ex);
                MessageBox.Show(this, "恢复文件夹时出错：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally { _recovering.Remove(folder); }
        }

        private void RunStartupRecovery()
        {
            if (_startupRecoveryChecked || IsDisposed) return;
            _startupRecoveryChecked = true;
            bool any = false;
            foreach (string path in _manager.GetProtectedPaths())
            {
                if (_manager.GetStatus(path) == VaultStatus.Unclean)
                {
                    any = true;
                    ShowRecovery(path);
                }
            }
            foreach (string file in _fileVault.GetPendingUnlockFilePaths())
            {
                any = true;
                RecoverFileProtection(file);
            }
            if (any) RefreshList();
        }

        private void HandleBlockedNavigation(VaultOpenedEventArgs e)
        {
            if (IsDisposed) return;
            if (e.Status == VaultStatus.Unclean) ShowRecovery(e.FolderPath);
            else UnlockAndOpen(e.FolderPath);
        }

        private void OnBlockedNavigation(object sender, VaultOpenedEventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<VaultOpenedEventArgs>(HandleBlockedNavigation), e); }
            catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
        }

        private void HandleAutoLockFailed(MonitorFailureEventArgs e)
        {
            if (IsDisposed) return;
            AppLog.Error("Auto-lock failed: " + e.FolderPath, null);
            _tray.ShowBalloonTip(4500, "FolderLock · 自动锁定失败", e.Message, ToolTipIcon.Warning);
        }

        private void OnAutoLockFailed(object sender, MonitorFailureEventArgs e)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<MonitorFailureEventArgs>(HandleAutoLockFailed), e); }
            catch (ObjectDisposedException) { } catch (InvalidOperationException) { }
        }

        private void LockAllSessions()
        {
            try
            {
                UseWaitCursor = true;
                Cursor = Cursors.WaitCursor;
                bool any = false;
                List<string> failures = new List<string>();
                foreach (string path in _manager.GetProtectedPaths())
                {
                    if (_manager.GetStatus(path) != VaultStatus.Unlocked) continue;
                    any = true;
                    _monitor.ArmSilentRelock(path);
                    try { _manager.Relock(path); }
                    catch (Exception ex)
                    {
                        _monitor.DisarmSilentRelock(path);
                        failures.Add("• " + path + "：" + ex.Message);
                    }
                }
                foreach (string file in _fileVault.GetUnlockedFilePaths())
                {
                    if (!_fileVault.HasActiveSession(file)) continue;
                    any = true;
                    try { _fileVault.RelockFile(file); ForgetFileAutoLock(file); }
                    catch (Exception ex)
                    {
                        AppLog.Error("Lock all files failed for " + file, ex);
                        failures.Add("• " + file + "：" + ex.Message);
                    }
                }
                UseWaitCursor = false;
                Cursor = Cursors.Default;
                RefreshList();
                if (failures.Count > 0)
                {
                    ShowMain();
                    MessageBox.Show(this, "以下受保护对象未能重新锁定：\n\n" + String.Join("\n", failures.ToArray()) +
                        "\n\n请关闭正在使用它们的程序后重试。", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                {
                    _tray.ShowBalloonTip(2200, "FolderLock", any ? "已锁定全部已解锁的文件夹和文件。" : "当前没有已解锁的文件夹或文件。", ToolTipIcon.Info);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Lock all sessions failed", ex);
                UseWaitCursor = false;
                Cursor = Cursors.Default;
                MessageBox.Show(this, "锁定全部对象时出错：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        public void ShowMain()
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new MethodInvoker(ShowMain)); } catch { }
                return;
            }
            _startHidden = false;
            _backgroundMode = false;
            Opacity = 1;
            ShowInTaskbar = true;
            try { _tray.Visible = true; } catch { }
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            ProcessPendingShellCommands();
        }

        private void ApplyBackgroundMode()
        {
            if (IsDisposed || !_backgroundMode) return;
            // Hide before changing ShowInTaskbar. Toggling ShowInTaskbar on a visible form
            // recreates its window handle, which can leave the window visible again (or
            // make Hide see a transient Visible=false and skip hiding altogether).
            if (Visible) Hide();
            Opacity = 1;
            ShowInTaskbar = false;
            try { _tray.Visible = false; } catch { }
            AppLog.Info("Main window hidden; background guard remains active");
        }

        private void OnShowSignal(object state, bool timedOut)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new MethodInvoker(ShowMain)); } catch { }
        }

        private void OnExitSignal(object state, bool timedOut)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new MethodInvoker(TryExit)); } catch { }
        }

        private void TryExit()
        {
            if (_exiting) return;
            string[] paths = _manager.GetProtectedPaths();
            List<string> unlocked = new List<string>();
            foreach (string p in paths) if (_manager.GetStatus(p) == VaultStatus.Unlocked) unlocked.Add(p);
            List<string> unlockedFiles = new List<string>();
            foreach (string f in _fileVault.GetUnlockedFilePaths())
            {
                if (_fileVault.HasActiveSession(f)) unlockedFiles.Add(f);
            }
            if (unlocked.Count > 0 || unlockedFiles.Count > 0)
            {
                UseWaitCursor = true;
                Cursor = Cursors.WaitCursor;
                List<string> failures = new List<string>();
                foreach (string p in unlocked)
                {
                    _monitor.ArmSilentRelock(p);
                    try { _manager.Relock(p); }
                    catch (Exception ex)
                    {
                        _monitor.DisarmSilentRelock(p);
                        AppLog.Error("Exit relock failed for " + p, ex);
                        failures.Add("• " + p + "：" + ex.Message);
                    }
                }
                foreach (string f in unlockedFiles)
                {
                    try { _fileVault.RelockFile(f); ForgetFileAutoLock(f); }
                    catch (Exception ex)
                    {
                        AppLog.Error("Exit file relock failed for " + f, ex);
                        failures.Add("• " + f + "：" + ex.Message);
                    }
                }
                UseWaitCursor = false;
                Cursor = Cursors.Default;
                if (failures.Count > 0)
                {
                    ShowMain();
                    MessageBox.Show(this, "退出前无法重新锁定以下受保护对象：\n\n" + String.Join("\n", failures.ToArray()) +
                        "\n\n请关闭正在使用这些对象的程序，然后重试退出。", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    RefreshList();
                    return;
                }
            }
            if (GuardRuntime.IsServiceRunning())
            {
                _backgroundMode = true;
                AppLog.Info("Exit requested; switching to background guard mode");
                try
                {
                    _tray.ShowBalloonTip(3500, "FolderLock 后台守护运行中",
                        "管理界面已关闭，后台仍在保护你的文件夹。再次运行 FolderLock 可重新打开此界面。", ToolTipIcon.Info);
                }
                catch { }
                ApplyBackgroundMode();
                return;
            }
            _exiting = true;
            Close();
        }

        private void OnFormClosingHandler(object sender, FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !_exiting)
            {
                e.Cancel = true;
                List<string> remainingFiles = new List<string>();
                foreach (string file in _fileVault.GetUnlockedFilePaths())
                {
                    if (!_fileVault.HasActiveSession(file)) continue;
                    try { _fileVault.RelockFile(file); ForgetFileAutoLock(file); }
                    catch (Exception ex)
                    {
                        AppLog.Error("Window-close file relock failed for " + file, ex);
                        remainingFiles.Add(file);
                    }
                }
                if (remainingFiles.Count > 0)
                {
                    ShowMain();
                    RefreshList();
                    MessageBox.Show(this, "关闭管理界面前无法自动重新锁定以下文件：\n\n" +
                        String.Join("\n", remainingFiles.ToArray()) +
                        "\n\n请关闭正在使用这些文件的程序，然后在主界面点击“立即锁定”或稍后重试关闭。",
                        "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                RefreshList();
                Hide();
                if (!_trayHintShown)
                {
                    _trayHintShown = true;
                    _tray.ShowBalloonTip(3200, "FolderLock 仍在保护你的文件夹",
                        "窗口已最小化到系统托盘。右键点击托盘图标可锁定全部或退出程序。", ToolTipIcon.Info);
                }
                return;
            }
            if (!_exiting && (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing))
            {
                foreach (string p in _manager.GetProtectedPaths())
                {
                    try { if (_manager.GetStatus(p) == VaultStatus.Unlocked) _manager.Relock(p); }
                    catch (Exception ex) { AppLog.Error("Shutdown relock failed for " + p, ex); }
                }
                foreach (string file in _fileVault.GetUnlockedFilePaths())
                {
                    if (!_fileVault.HasActiveSession(file)) continue;
                    try { _fileVault.RelockFile(file); ForgetFileAutoLock(file); }
                    catch (Exception ex) { AppLog.Error("Shutdown file relock failed for " + file, ex); }
                }
                _exiting = true;
            }
        }

        private void OnFormClosedHandler(object sender, FormClosedEventArgs e)
        {
            if (_exitRegistration != null)
            {
                try { _exitRegistration.Unregister(null); } catch { }
                _exitRegistration = null;
            }
            if (_showRegistration != null)
            {
                try { _showRegistration.Unregister(null); } catch { }
                _showRegistration = null;
            }
            _manager.Changed -= OnManagerChanged;
            try { _shellTimer.Stop(); _shellTimer.Dispose(); } catch { }
            try { _monitor.Dispose(); } catch (Exception ex) { AppLog.Error("Stopping monitor failed", ex); }
            ForgetAllFileAutoLocks();
            try { _fileVault.DisposeSessions(); } catch (Exception ex) { AppLog.Error("Disposing file sessions failed", ex); }
            try { _manager.Dispose(); } catch (Exception ex) { AppLog.Error("Disposing manager failed", ex); }
            _toolTip.Dispose();
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            _trayMenu.Dispose();
            _appIcon.Dispose();
            _trayIcon.Dispose();
        }
    }
}
