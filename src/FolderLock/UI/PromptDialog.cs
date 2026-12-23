using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using FolderLock.Core;

namespace FolderLock.UI
{
    /// <summary>Rounded, softly tinted path label used inside prompts.</summary>
    internal sealed class PathPill : Label
    {
        public PathPill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            ForeColor = Theme.Muted;
            UseMnemonic = false;
            AutoSize = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            Theme.DrawRounded(g, new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f)),
                9f, Theme.Soft, Color.FromArgb(235, 237, 248), 1f);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(14, 0, Math.Max(10, Width - 28), Height), ForeColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>A rounded, bordered text field host with an inner borderless TextBox.</summary>
    internal sealed class RoundedTextBox : Panel
    {
        public readonly TextBox Box = new TextBox();
        private bool _focused;

        public RoundedTextBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Theme.Font(10.5f, FontStyle.Regular);
            Box.BackColor = Color.White;
            Box.ForeColor = Theme.Text;
            Box.UseSystemPasswordChar = true;
            Box.Enter += delegate { _focused = true; Invalidate(); };
            Box.Leave += delegate { _focused = false; Invalidate(); };
            Controls.Add(Box);
            Cursor = Cursors.IBeam;
            Click += delegate { Box.Focus(); };
            Box.Click += delegate { };
            Resize += delegate { LayoutBox(); };
        }

        public string TextValue
        {
            get { return Box.Text; }
            set { Box.Text = value; }
        }

        public bool UseSystemPasswordChar
        {
            get { return Box.UseSystemPasswordChar; }
            set { Box.UseSystemPasswordChar = value; }
        }

        public void FocusInput()
        {
            Box.Focus();
        }

        private void LayoutBox()
        {
            int y = (Height - Box.Height) / 2;
            if (y < 0) y = 0;
            Box.Location = new Point(14, y);
            Box.Width = Math.Max(20, Width - 28);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Color.White);
            Color border = _focused ? Theme.Primary : Theme.Border;
            float width = _focused ? 1.6f : 1f;
            Theme.DrawRounded(g, new RectangleF(0.8f, 0.8f, Width - 2.1f, Height - 2.1f), 11f, Color.White, border, width);
        }
    }

    /// <summary>
    /// Shared password prompt. The attempt callback performs the real operation;
    /// exceptions are shown inline so a wrong password can be retried immediately.
    /// </summary>
    public sealed class PromptDialog : Form
    {
        private readonly TextBox _pwdTextBox;
        private readonly TextBox _confirmTextBox;
        private readonly RoundedTextBox _pwdBox;
        private readonly RoundedTextBox _confirmBox;
        private readonly Label _error;
        private readonly CheckBox _showBox;
        private readonly CheckBox _saveRecoveryBox;
        private readonly FlatButton _recoveryButton;
        private readonly FlatButton _ok;
        private readonly FlatButton _cancel;
        private readonly Action<string, string> _attempt;
        private readonly bool _confirmField;
        private readonly bool _enforceMinLength;
        private readonly string _primaryText;
        private readonly string _hint;
        private readonly ToolTip _toolTip = new ToolTip();
        private bool _busy;

        /// <summary>Raised when the user clicks "找回密码" inside a password prompt.</summary>
        public event EventHandler RecoveryRequested;

        /// <summary>The password that was accepted by the last successful submit.</summary>
        public string EnteredPassword { get; private set; }

        /// <summary>True when the user asked to generate a mobile recovery ticket.</summary>
        public bool SaveRecoveryToBrowser
        {
            get { return _saveRecoveryBox != null && _saveRecoveryBox.Checked; }
        }

        public PromptDialog(string title, string description, string folderPath, string passwordLabel,
            bool confirmField, bool enforceMinLength, string primaryText, string hint, Action<string, string> attempt,
            bool showRecovery = false, bool showRecoveryOption = false)
            : this(title, description, folderPath, "文件夹：", passwordLabel, confirmField, enforceMinLength, primaryText, hint, attempt,
                showRecovery, showRecoveryOption)
        {
        }

        public PromptDialog(string title, string description, string itemPath, string pathPrefix, string passwordLabel,
            bool confirmField, bool enforceMinLength, string primaryText, string hint, Action<string, string> attempt,
            bool showRecovery = false, bool showRecoveryOption = false)
        {
            _attempt = attempt;
            _confirmField = confirmField;
            _enforceMinLength = enforceMinLength;
            _primaryText = primaryText;
            _hint = hint;

            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = Theme.Font(9.5f, FontStyle.Regular);
            Text = "FolderLock · " + title;
            ClientSize = new Size(500, 420);
            DoubleBuffered = true;

            DialogHeader header = new DialogHeader();
            header.Title = title;
            Controls.Add(header);

            int left = 28, contentW = 444;
            int y = header.Bottom + 18;
            Font descFont = Theme.Font(9.5f, FontStyle.Regular);
            Size measured = TextRenderer.MeasureText(description, descFont, new Size(contentW, 200),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            int descH = Math.Max(24, measured.Height + 4);
            Label desc = new Label();
            desc.Text = description;
            desc.Font = descFont;
            desc.ForeColor = Theme.Muted;
            desc.BackColor = Color.White;
            desc.AutoSize = false;
            desc.Bounds = new Rectangle(left, y, contentW, descH);
            desc.UseMnemonic = false;
            Controls.Add(desc);
            y += descH + 12;

            PathPill pathLabel = new PathPill();
            pathLabel.Text = (pathPrefix ?? "") + itemPath;
            pathLabel.Font = Theme.Font(8.5f, FontStyle.Regular);
            pathLabel.Bounds = new Rectangle(left, y, contentW, 32);
            _toolTip.SetToolTip(pathLabel, itemPath);
            Controls.Add(pathLabel);
            y += 32 + 18;

            Label pwdLabel = new Label();
            pwdLabel.Text = passwordLabel;
            pwdLabel.Font = Theme.Font(9.5f, FontStyle.Bold);
            pwdLabel.ForeColor = Theme.Text;
            pwdLabel.BackColor = Color.White;
            pwdLabel.AutoSize = true;
            pwdLabel.Location = new Point(left, y);
            Controls.Add(pwdLabel);
            y += 24;

            _pwdBox = new RoundedTextBox();
            _pwdBox.Bounds = new Rectangle(left, y, contentW, 42);
            _pwdBox.AccessibleName = passwordLabel;
            _pwdTextBox = _pwdBox.Box;
            _pwdTextBox.AccessibleName = passwordLabel;
            Controls.Add(_pwdBox);
            y += 42 + 16;

            if (confirmField)
            {
                Label confirmLabel = new Label();
                confirmLabel.Text = "确认密码";
                confirmLabel.Font = Theme.Font(9.5f, FontStyle.Bold);
                confirmLabel.ForeColor = Theme.Text;
                confirmLabel.BackColor = Color.White;
                confirmLabel.AutoSize = true;
                confirmLabel.Location = new Point(left, y);
                Controls.Add(confirmLabel);
                y += 24;

                _confirmBox = new RoundedTextBox();
                _confirmBox.Bounds = new Rectangle(left, y, contentW, 42);
                _confirmBox.AccessibleName = "确认密码";
                _confirmTextBox = _confirmBox.Box;
                _confirmTextBox.AccessibleName = "确认密码";
                Controls.Add(_confirmBox);
                y += 42 + 10;
            }

            _showBox = new CheckBox();
            _showBox.Text = "显示密码";
            _showBox.Font = Theme.Font(8.5f, FontStyle.Regular);
            _showBox.ForeColor = Theme.Muted;
            _showBox.BackColor = Color.White;
            _showBox.AutoSize = true;
            _showBox.Cursor = Cursors.Hand;
            Size showSize = _showBox.GetPreferredSize(Size.Empty);
            _showBox.Location = new Point(left + contentW - showSize.Width, y);
            _showBox.CheckedChanged += delegate
            {
                bool hidden = !_showBox.Checked;
                _pwdBox.UseSystemPasswordChar = hidden;
                if (_confirmBox != null) _confirmBox.UseSystemPasswordChar = hidden;
            };
            Controls.Add(_showBox);

            if (showRecoveryOption)
            {
                _saveRecoveryBox = new CheckBox();
                _saveRecoveryBox.Text = "保存手机找回凭证（可选）";
                _saveRecoveryBox.Font = Theme.Font(8.5f, FontStyle.Regular);
                _saveRecoveryBox.ForeColor = Theme.Muted;
                _saveRecoveryBox.BackColor = Color.White;
                _saveRecoveryBox.AutoSize = true;
                _saveRecoveryBox.Cursor = Cursors.Hand;
                _saveRecoveryBox.Location = new Point(left, y);
                Controls.Add(_saveRecoveryBox);
            }
            y += 28;

            _error = new Label();
            _error.AutoSize = false;
            Font errorFont = Theme.Font(9f, FontStyle.Regular);
            int hintH = Math.Max(38, TextRenderer.MeasureText(hint ?? "", errorFont, new Size(contentW, 200),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + 4);
            _error.Bounds = new Rectangle(left, y, contentW, hintH);
            _error.BackColor = Color.White;
            _error.Font = errorFont;
            _error.ForeColor = Theme.Muted;
            _error.Text = hint ?? "";
            _error.UseMnemonic = false;
            Controls.Add(_error);
            y += hintH + 6;

            if (showRecovery)
            {
                _recoveryButton = FlatButton.SoftButton("找回密码");
                _recoveryButton.Bounds = new Rectangle(left, y, 96, 40);
                _recoveryButton.Radius = 11;
                _recoveryButton.Font = Theme.Font(9.5f, FontStyle.Bold);
                _recoveryButton.Click += delegate
                {
                    EventHandler handler = RecoveryRequested;
                    if (handler != null) handler(this, EventArgs.Empty);
                };
                Controls.Add(_recoveryButton);
            }

            _cancel = FlatButton.SecondaryButton("取消");
            _cancel.Bounds = new Rectangle(left + contentW - 128 - 10 - 88, y, 88, 40);
            _cancel.Radius = 11;
            _cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(_cancel);

            _ok = FlatButton.PrimaryButton(primaryText);
            _ok.Bounds = new Rectangle(left + contentW - 128, y, 128, 40);
            _ok.Radius = 11;
            _ok.Click += delegate { Submit(); };
            Controls.Add(_ok);

            y += 40 + 24;
            ClientSize = new Size(500, y);
            AcceptButton = _ok;
            CancelButton = _cancel;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _pwdBox.FocusInput();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _toolTip.Dispose();
        }

        private void Submit()
        {
            if (_busy) return;
            string pwd = _pwdTextBox.Text;
            string confirm = _confirmTextBox == null ? "" : _confirmTextBox.Text;
            if (String.IsNullOrEmpty(pwd))
            {
                ShowError("请输入密码。", true);
                _pwdBox.FocusInput();
                return;
            }
            if (_confirmField && !String.Equals(pwd, confirm, StringComparison.Ordinal))
            {
                ShowError("两次输入的密码不一致，请重新输入。", true);
                _confirmBox.FocusInput();
                _confirmBox.Box.SelectAll();
                return;
            }
            if (_enforceMinLength && pwd.Length < VaultManager.MinPasswordLength)
            {
                ShowError("密码至少需要 " + VaultManager.MinPasswordLength + " 个字符。", true);
                _pwdBox.FocusInput();
                _pwdBox.Box.SelectAll();
                return;
            }

            SetBusy(true);
            try
            {
                _attempt(pwd, confirm);
                EnteredPassword = pwd;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (VaultWrongPasswordException)
            {
                ShowError("密码错误，请重试。", true);
                _pwdBox.FocusInput();
                _pwdBox.Box.SelectAll();
            }
            catch (VaultOperationException ex) { ShowError(ex.Message, true); _pwdBox.FocusInput(); }
            catch (VaultCorruptedException ex) { ShowError(ex.Message, true); _pwdBox.FocusInput(); }
            catch (UnauthorizedAccessException ex) { ShowError("没有访问权限或文件被占用：" + ex.Message, true); }
            catch (IOException ex) { ShowError("读写文件失败：" + ex.Message, true); }
            catch (Exception ex)
            {
                AppLog.Error("Password prompt action failed", ex);
                ShowError("操作失败：" + ex.Message, true);
            }
            finally
            {
                if (!IsDisposed) SetBusy(false);
            }
        }

        private void ShowError(string message, bool danger)
        {
            _error.ForeColor = danger ? Theme.Danger : Theme.Muted;
            _error.Text = message;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            UseWaitCursor = busy;
            _ok.Enabled = !busy;
            _cancel.Enabled = !busy;
            _showBox.Enabled = !busy;
            if (_recoveryButton != null) _recoveryButton.Enabled = !busy;
            if (_saveRecoveryBox != null) _saveRecoveryBox.Enabled = !busy;
            _ok.Text = busy ? "处理中…" : _primaryText;
            if (busy) { _error.ForeColor = Theme.Muted; _error.Text = "正在处理，请稍候…"; }
            else if (_error.ForeColor == Theme.Muted && _error.Text == "正在处理，请稍候…")
            {
                _error.Text = _hint ?? "";
            }
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            Refresh();
            Application.DoEvents();
        }
    }

    /// <summary>Crash recovery choice for an unclean folder that still has a snapshot.</summary>
    public sealed class RecoveryChoiceDialog : Form
    {
        private readonly RadioButton _keep;
        private readonly RadioButton _discard;
        private readonly RoundedTextBox _pwdBox;
        private readonly TextBox _pwdTextBox;
        private readonly CheckBox _showBox;
        private readonly Label _error;
        private readonly FlatButton _ok;
        private readonly FlatButton _cancel;
        private readonly Action<string, bool> _attempt;
        private readonly ToolTip _toolTip = new ToolTip();
        private bool _busy;

        public RecoveryChoiceDialog(string folderPath, Action<string, bool> attempt)
        {
            _attempt = attempt;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.White;
            Font = Theme.Font(9.5f, FontStyle.Regular);
            Text = "FolderLock · 恢复文件夹";
            ClientSize = new Size(520, 512);
            DoubleBuffered = true;

            DialogHeader header = new DialogHeader();
            header.Title = "需要恢复文件夹";
            Controls.Add(header);

            int left = 28, contentW = 464, right = 492;
            Label desc = new Label();
            desc.Text = "上次没有正常锁定，这个文件夹目前仍留有可读的明文。请选择恢复方式，然后输入原密码。";
            desc.Font = Theme.Font(9.5f, FontStyle.Regular);
            desc.ForeColor = Theme.Muted;
            desc.BackColor = Color.White;
            desc.AutoSize = false;
            desc.Bounds = new Rectangle(left, 102, contentW, 48);
            desc.UseMnemonic = false;
            Controls.Add(desc);

            PathPill pathLabel = new PathPill();
            pathLabel.Text = "文件夹：" + folderPath;
            pathLabel.Font = Theme.Font(8.5f, FontStyle.Regular);
            pathLabel.Bounds = new Rectangle(left, 160, contentW, 32);
            _toolTip.SetToolTip(pathLabel, folderPath);
            Controls.Add(pathLabel);

            _keep = new RadioButton();
            _keep.Text = "重新加密当前内容（保留解锁后所做的修改）";
            _keep.Font = Theme.Font(9.5f, FontStyle.Regular);
            _keep.ForeColor = Theme.Text;
            _keep.BackColor = Color.White;
            _keep.AutoSize = true;
            _keep.Checked = true;
            _keep.Location = new Point(left, 210);
            Controls.Add(_keep);

            _discard = new RadioButton();
            _discard.Text = "放弃未保存的修改，恢复上次加密的快照";
            _discard.Font = Theme.Font(9.5f, FontStyle.Regular);
            _discard.ForeColor = Theme.Text;
            _discard.BackColor = Color.White;
            _discard.AutoSize = true;
            _discard.Location = new Point(left, 244);
            Controls.Add(_discard);

            Label pwdLabel = new Label();
            pwdLabel.Text = "原密码";
            pwdLabel.Font = Theme.Font(9.5f, FontStyle.Bold);
            pwdLabel.ForeColor = Theme.Text;
            pwdLabel.BackColor = Color.White;
            pwdLabel.AutoSize = true;
            pwdLabel.Location = new Point(left, 290);
            Controls.Add(pwdLabel);

            _pwdBox = new RoundedTextBox();
            _pwdBox.Bounds = new Rectangle(left, 314, contentW, 42);
            _pwdBox.AccessibleName = "原密码";
            _pwdTextBox = _pwdBox.Box;
            _pwdTextBox.AccessibleName = "原密码";
            Controls.Add(_pwdBox);

            _showBox = new CheckBox();
            _showBox.Text = "显示密码";
            _showBox.Font = Theme.Font(8.5f, FontStyle.Regular);
            _showBox.ForeColor = Theme.Muted;
            _showBox.BackColor = Color.White;
            _showBox.AutoSize = true;
            _showBox.Cursor = Cursors.Hand;
            Size showSize = _showBox.GetPreferredSize(Size.Empty);
            _showBox.Location = new Point(left + contentW - showSize.Width, 362);
            _showBox.CheckedChanged += delegate { _pwdBox.UseSystemPasswordChar = !_showBox.Checked; };
            Controls.Add(_showBox);

            _error = new Label();
            _error.AutoSize = false;
            _error.Bounds = new Rectangle(left, 394, contentW, 38);
            _error.BackColor = Color.White;
            _error.Font = Theme.Font(9f, FontStyle.Regular);
            _error.ForeColor = Theme.Muted;
            _error.Text = "密码用于验证你的身份，恢复过程不会上传任何内容。";
            _error.UseMnemonic = false;
            Controls.Add(_error);

            _cancel = FlatButton.SecondaryButton("稍后处理");
            _cancel.Bounds = new Rectangle(right - 128 - 10 - 88, 440, 88, 40);
            _cancel.Radius = 11;
            _cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(_cancel);

            _ok = FlatButton.PrimaryButton("执行恢复");
            _ok.Bounds = new Rectangle(right - 128, 440, 128, 40);
            _ok.Radius = 11;
            _ok.Click += delegate { Submit(); };
            Controls.Add(_ok);
            AcceptButton = _ok;
            CancelButton = _cancel;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _pwdBox.FocusInput();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            _toolTip.Dispose();
        }

        private void Submit()
        {
            if (_busy) return;
            string pwd = _pwdTextBox.Text;
            if (String.IsNullOrEmpty(pwd))
            {
                ShowError("请输入原密码。");
                _pwdBox.FocusInput();
                return;
            }
            SetBusy(true);
            try
            {
                _attempt(pwd, _keep.Checked);
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (VaultWrongPasswordException)
            {
                ShowError("密码错误，请重试。");
                _pwdBox.FocusInput();
                _pwdBox.Box.SelectAll();
            }
            catch (VaultOperationException ex) { ShowError(ex.Message); }
            catch (VaultCorruptedException ex) { ShowError(ex.Message); }
            catch (UnauthorizedAccessException ex) { ShowError("没有访问权限或文件被占用：" + ex.Message); }
            catch (IOException ex) { ShowError("读写文件失败：" + ex.Message); }
            catch (Exception ex)
            {
                AppLog.Error("Recovery dialog action failed", ex);
                ShowError("操作失败：" + ex.Message);
            }
            finally
            {
                if (!IsDisposed) SetBusy(false);
            }
        }

        private void ShowError(string message)
        {
            _error.ForeColor = Theme.Danger;
            _error.Text = message;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            UseWaitCursor = busy;
            _ok.Enabled = !busy;
            _cancel.Enabled = !busy;
            _keep.Enabled = !busy;
            _discard.Enabled = !busy;
            _showBox.Enabled = !busy;
            _ok.Text = busy ? "处理中…" : "执行恢复";
            if (busy)
            {
                _error.ForeColor = Theme.Muted;
                _error.Text = "正在处理，请稍候…";
            }
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            Refresh();
            Application.DoEvents();
        }
    }
}
