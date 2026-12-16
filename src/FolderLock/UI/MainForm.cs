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
        private readonly VaultManager _manager;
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
        private readonly Label _footer;
        private readonly Label _footer2;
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

        public MainForm(VaultManager manager, EventWaitHandle showEvent, EventWaitHandle exitEvent, bool startHidden)
        {
            if (manager == null) throw new ArgumentNullException("manager");
            _manager = manager;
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
            heading.Text = "受保护的文件夹";
            heading.Font = Theme.Font(12.5f, FontStyle.Bold);
            heading.ForeColor = Theme.Text;
            heading.BackColor = Theme.Bg;
            heading.AutoSize = true;
            heading.Location = new Point(24, 162);
            Controls.Add(heading);

            Label subtitle = new Label();
            subtitle.Text = "每次进入都需要密码；离开资源管理器后自动重新加密。";
            subtitle.Font = Theme.Font(9f, FontStyle.Regular);
            subtitle.ForeColor = Theme.Muted;
            subtitle.BackColor = Theme.Bg;
            subtitle.AutoSize = true;
            subtitle.Location = new Point(25, 193);
            Controls.Add(subtitle);

            _addButton = FlatButton.PrimaryButton("＋ 保护文件夹");
            _addButton.Bounds = new Rectangle(640 - 24 - 144, 154, 144, 38);
            _addButton.Radius = 11;
            _addButton.Font = Theme.Font(9.5f, FontStyle.Bold);
            _addButton.Click += delegate { OpenAddFlow(); };
            Controls.Add(_addButton);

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

            _footer = new Label();
            _footer.Text = "AES-256 加密 · 密码不保存 · 关闭管理界面后保护继续";
            _footer.Font = Theme.Font(8.5f, FontStyle.Regular);
            _footer.ForeColor = Theme.Muted;
            _footer.BackColor = Theme.Bg;
            _footer.AutoSize = false;
            _footer.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(_footer);

            _footer2 = new Label();
            _footer2.Text = "锁定全部或关闭管理界面：右键点击系统托盘中的 FolderLock 图标";
            _footer2.Font = Theme.Font(8.5f, FontStyle.Regular);
            _footer2.ForeColor = Theme.MutedLight;
            _footer2.BackColor = Theme.Bg;
            _footer2.AutoSize = false;
            _footer2.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(_footer2);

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
            LayoutContent();
            RefreshList();
        }

        private void OnShownHandler(object sender, EventArgs e)
        {
            if (_started) return;
            _started = true;
            RefreshList();
            _monitor.Start();
            try { BeginInvoke(new MethodInvoker(RunStartupRecovery)); } catch { }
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
            if (_list == null || _footer == null) return;
            int margin = 24;
            int contentWidth = Math.Max(400, ClientSize.Width - margin * 2);
            _addButton.Left = Math.Max(margin + 160, ClientSize.Width - margin - _addButton.Width);

            int footer2Top = Math.Max(652, ClientSize.Height - 48);
            _footer2.Bounds = new Rectangle(margin, footer2Top, contentWidth, 24);
            _footer.Bounds = new Rectangle(margin, footer2Top - 24, contentWidth, 24);

            int listTop = 224;
            int listHeight = Math.Max(200, footer2Top - 24 - 12 - listTop);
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
            }
            finally { _list.ResumeLayout(); }

            bool empty = paths.Length == 0;
            _list.Visible = !empty;
            _empty.Visible = empty;
            if (empty) _empty.BringToFront();
            LayoutCards();
            if (GuardRuntime.IsServiceRunning())
            {
                _footer.Text = "AES-256 加密 · 密码不保存 · 后台守护服务运行中";
                _footer2.Text = "关闭管理界面后保护继续；再次运行 FolderLock 可重新打开界面";
            }
            else
            {
                _footer.Text = "AES-256 加密 · 密码不保存 · 关闭管理界面后保护继续";
                _footer2.Text = "锁定全部或关闭管理界面：右键点击系统托盘中的 FolderLock 图标";
            }
        }

        private void OnUnlockRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card != null) UnlockAndOpen(card.FolderPath);
        }

        private void OnRelockRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card != null) LockNow(card.FolderPath);
        }

        private void OnRemoveRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card != null) RemoveFolder(card.FolderPath, card.Status);
        }

        private void OnRecoverRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card != null) ShowRecovery(card.FolderPath);
        }

        private void OnRemoveMissingRequested(object sender, EventArgs e)
        {
            VaultCard card = sender as VaultCard;
            if (card != null) RemoveMissingRecord(card.FolderPath);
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
                        delegate(string pwd, string unused) { _manager.Unlock(folder, pwd); });
                    if (prompt.ShowDialog(this) == DialogResult.OK)
                    {
                        AppLog.Info("Unlocked " + folder);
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
                    delegate(string pwd, string unused) { _manager.RemoveProtection(folder, pwd); });
                if (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    AppLog.Info("Removed protection " + folder);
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
                RefreshList();
            }
            catch (Exception ex)
            {
                AppLog.Error("Remove missing record failed for " + folder, ex);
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
                PromptDialog prompt = new PromptDialog(
                    "保护文件夹",
                    "设置密码后，文件夹的内容会立即加密；\n以后每次打开都需要输入密码。",
                    folder, "设置密码", true, true, "加密并保护",
                    "密码至少 6 个字符；密码不会被保存，请务必牢记。",
                    delegate(string pwd, string confirm) { _manager.AddVault(folder, pwd); });
                if (prompt.ShowDialog(this) == DialogResult.OK)
                {
                    AppLog.Info("Protected " + folder);
                    _tray.ShowBalloonTip(2800, "FolderLock", "已加密并保护：" + folder, ToolTipIcon.Info);
                    RefreshList();
                }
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
                        delegate(string pwd, string confirm) { _manager.RecoverOrphanLocked(folder, pwd); });
                    if (dialog.ShowDialog(this) == DialogResult.OK)
                    {
                        AppLog.Info("Re-encrypted orphaned plaintext folder " + folder);
                        _tray.ShowBalloonTip(2600, "FolderLock", "已重新加密并锁定：" + folder, ToolTipIcon.Info);
                        RefreshList();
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
                UseWaitCursor = false;
                Cursor = Cursors.Default;
                RefreshList();
                if (failures.Count > 0)
                {
                    ShowMain();
                    MessageBox.Show(this, "以下文件夹未能重新锁定：\n\n" + String.Join("\n", failures.ToArray()) +
                        "\n\n请关闭正在使用其中文件的程序后重试。", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                else
                {
                    _tray.ShowBalloonTip(2200, "FolderLock", any ? "已锁定全部已解锁的文件夹。" : "当前没有已解锁的文件夹。", ToolTipIcon.Info);
                }
            }
            catch (Exception ex)
            {
                AppLog.Error("Lock all sessions failed", ex);
                UseWaitCursor = false;
                Cursor = Cursors.Default;
                MessageBox.Show(this, "锁定全部文件夹时出错：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            if (unlocked.Count > 0)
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
                UseWaitCursor = false;
                Cursor = Cursors.Default;
                if (failures.Count > 0)
                {
                    ShowMain();
                    MessageBox.Show(this, "退出前无法重新锁定以下文件夹：\n\n" + String.Join("\n", failures.ToArray()) +
                        "\n\n请关闭正在使用这些文件夹内文件的程序，然后重试退出。", "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
            try { _monitor.Dispose(); } catch (Exception ex) { AppLog.Error("Stopping monitor failed", ex); }
            try { _manager.Dispose(); } catch (Exception ex) { AppLog.Error("Disposing manager failed", ex); }
            _toolTip.Dispose();
            try { _tray.Visible = false; _tray.Dispose(); } catch { }
            _trayMenu.Dispose();
            _appIcon.Dispose();
            _trayIcon.Dispose();
        }
    }
}
