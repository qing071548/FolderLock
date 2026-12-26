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
            BackColor = Theme.Bg;
            ForeColor = Color.FromArgb(55, 64, 79);
            UseMnemonic = false;
            AutoSize = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            Theme.DrawRounded(g, new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f)),
                9f, Theme.InputBg, Theme.InputBorder, 1f);
            int textWidth = Math.Max(10, Width - 28);
            using (Font fitted = Theme.FitFont(Text ?? "", Font.Size, Font.Style, textWidth, 5.5f))
            {
                TextRenderer.DrawText(g, Text ?? "", fitted, new Rectangle(14, 0, textWidth, Height), ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix |
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
            }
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
            BackColor = Theme.Bg;
            Box.BorderStyle = BorderStyle.None;
            Box.Font = Theme.Font(10.5f, FontStyle.Regular);
            Box.BackColor = Theme.InputBg;
            Box.ForeColor = Theme.InputText;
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
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            Color border = _focused ? Theme.Primary : Theme.InputBorder;
            float width = _focused ? 1.6f : 1f;
            Theme.DrawRounded(g, new RectangleF(0.8f, 0.8f, Width - 2.1f, Height - 2.1f), 11f, Theme.InputBg, border, width);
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
        private readonly FlatButton _removeButton;
        private readonly FlatButton _ok;
        private readonly FlatButton _cancel;
        private readonly Action<string, string> _attempt;
        private readonly Action<string, string> _removeAttempt;
        private readonly string _removeConfirmation;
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

        /// <summary>True when the user chose to remove folder protection from this prompt.</summary>
        public bool ProtectionRemoved { get; private set; }

        /// <summary>True when the user asked to generate a mobile recovery ticket.</summary>
        public bool SaveRecoveryToBrowser
        {
            get { return _saveRecoveryBox != null && _saveRecoveryBox.Checked; }
        }

        public PromptDialog(string title, string description, string folderPath, string passwordLabel,
            bool confirmField, bool enforceMinLength, string primaryText, string hint, Action<string, string> attempt,
            bool showRecovery = false, bool showRecoveryOption = false, string removeText = null,
            Action<string, string> removeAttempt = null, string removeConfirmation = null)
            : this(title, description, folderPath, "文件夹：", passwordLabel, confirmField, enforceMinLength, primaryText, hint, attempt,
                showRecovery, showRecoveryOption, removeText, removeAttempt, removeConfirmation)
        {
        }

        public PromptDialog(string title, string description, string itemPath, string pathPrefix, string passwordLabel,
            bool confirmField, bool enforceMinLength, string primaryText, string hint, Action<string, string> attempt,
            bool showRecovery = false, bool showRecoveryOption = false, string removeText = null,
            Action<string, string> removeAttempt = null, string removeConfirmation = null)
        {
            _attempt = attempt;
            _removeAttempt = removeAttempt;
            _removeConfirmation = removeConfirmation;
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
            BackColor = Theme.Bg;
            Font = Theme.Font(9.5f, FontStyle.Regular);
            Text = "FolderLock · " + title;
            ClientSize = new Size(removeAttempt == null ? 500 : 596, 420);
            DoubleBuffered = true;

            DialogHeader header = new DialogHeader();
            header.Title = title;
            Controls.Add(header);

            int left = 28, contentW = removeAttempt == null ? 444 : 540;
            int y = header.Bottom + 18;
            Font descFont = Theme.Font(9.5f, FontStyle.Regular);
            Size measured = TextRenderer.MeasureText(description, descFont, new Size(contentW, 200),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            int descH = Math.Max(24, measured.Height + 4);
            Label desc = new Label();
            desc.Text = description;
            desc.Font = descFont;
            desc.ForeColor = Theme.Muted;
            desc.BackColor = Theme.Bg;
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
            pwdLabel.BackColor = Theme.Bg;
            pwdLabel.AutoSize = true;
            pwdLabel.Location = new Point(left, y);
            Controls.Add(pwdLabel);
            int pwdLabelH = Math.Max(24, TextRenderer.MeasureText(pwdLabel.Text, pwdLabel.Font).Height + 2);
            y += pwdLabelH;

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
                confirmLabel.BackColor = Theme.Bg;
                confirmLabel.AutoSize = true;
                confirmLabel.Location = new Point(left, y);
                Controls.Add(confirmLabel);
                int confirmLabelH = Math.Max(24, TextRenderer.MeasureText(confirmLabel.Text, confirmLabel.Font).Height + 2);
                y += confirmLabelH;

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
            _showBox.BackColor = Theme.Bg;
            _showBox.AutoSize = true;
            _showBox.Cursor = Cursors.Hand;
            Size showSize = _showBox.GetPreferredSize(Size.Empty);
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
                _saveRecoveryBox.BackColor = Theme.Bg;
                _saveRecoveryBox.AutoSize = true;
                _saveRecoveryBox.Cursor = Cursors.Hand;
                Controls.Add(_saveRecoveryBox);
            }
            Size saveSize = _saveRecoveryBox == null ? Size.Empty : _saveRecoveryBox.GetPreferredSize(Size.Empty);
            if (_saveRecoveryBox != null && saveSize.Width + showSize.Width + 14 <= contentW)
            {
                int rowH = Math.Max(saveSize.Height, showSize.Height);
                _saveRecoveryBox.Location = new Point(left, y + (rowH - saveSize.Height) / 2);
                _showBox.Location = new Point(left + contentW - showSize.Width, y + (rowH - showSize.Height) / 2);
                y += rowH + 4;
            }
            else if (_saveRecoveryBox != null)
            {
                _saveRecoveryBox.Location = new Point(left, y);
                _showBox.Location = new Point(left + contentW - showSize.Width, y + saveSize.Height + 2);
                y += saveSize.Height + 2 + showSize.Height + 4;
            }
            else
            {
                _showBox.Location = new Point(left + contentW - showSize.Width, y);
                y += showSize.Height + 4;
            }

            _error = new Label();
            _error.AutoSize = false;
            Font errorFont = Theme.Font(9f, FontStyle.Regular);
            int hintH = Math.Max(38, TextRenderer.MeasureText(hint ?? "", errorFont, new Size(contentW, 200),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + 4);
            _error.Bounds = new Rectangle(left, y, contentW, hintH);
            _error.BackColor = Theme.Bg;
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

            if (removeAttempt != null && !String.IsNullOrWhiteSpace(removeText))
            {
                _removeButton = FlatButton.DangerSecondaryButton(removeText);
                _removeButton.Radius = 11;
                _removeButton.Font = Theme.Font(9.5f, FontStyle.Bold);
                _removeButton.Click += delegate { SubmitRemoval(); };
                Controls.Add(_removeButton);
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

            int okW = _ok.FitWidth(128);
            int cancelW = _cancel.FitWidth(88);
            int recoveryW = _recoveryButton == null ? 0 : _recoveryButton.FitWidth(96);
            int removeW = _removeButton == null ? 0 : _removeButton.FitWidth(96);
            int leftGroupW = recoveryW + removeW + (_recoveryButton != null && _removeButton != null ? 10 : 0);
            int rightGroupW = cancelW + 10 + okW;
            if (leftGroupW > 0)
            {
                int neededWidth = left + leftGroupW + 16 + rightGroupW + left;
                if (neededWidth > ClientSize.Width)
                {
                    ClientSize = new Size(neededWidth, ClientSize.Height);
                    contentW = neededWidth - left * 2;
                }
            }
            _ok.Bounds = new Rectangle(left + contentW - okW, y, okW, 40);
            _cancel.Bounds = new Rectangle(_ok.Left - 10 - cancelW, y, cancelW, 40);
            if (_recoveryButton != null)
            {
                _recoveryButton.Bounds = new Rectangle(left, y, recoveryW, 40);
            }
            if (_removeButton != null)
            {
                _removeButton.Bounds = new Rectangle(left + recoveryW + (_recoveryButton == null ? 0 : 10), y, removeW, 40);
            }

            y += 40 + 24;
            ClientSize = new Size(contentW + left * 2, y);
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

        private void SubmitRemoval()
        {
            if (_busy || _removeAttempt == null) return;
            string pwd = _pwdTextBox.Text;
            if (String.IsNullOrEmpty(pwd))
            {
                ShowError("请输入密码。", true);
                _pwdBox.FocusInput();
                return;
            }
            string confirmation = String.IsNullOrEmpty(_removeConfirmation)
                ? "移除保护后，文件夹中的内容将被解密并保持未加密状态，并且不再需要密码。\n\n此操作不可撤销，确定要移除保护吗？"
                : _removeConfirmation;
            DialogResult answer = MessageBox.Show(this, confirmation, "FolderLock", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
            if (answer != DialogResult.Yes) return;

            SetBusy(true);
            try
            {
                _removeAttempt(pwd, "");
                EnteredPassword = pwd;
                ProtectionRemoved = true;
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
                AppLog.Error("Password prompt removal failed", ex);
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
            if (_removeButton != null) _removeButton.Enabled = !busy;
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
            BackColor = Theme.Bg;
            Font = Theme.Font(9.5f, FontStyle.Regular);
            Text = "FolderLock · 恢复文件夹";
            ClientSize = new Size(520, 512);
            DoubleBuffered = true;

            DialogHeader header = new DialogHeader();
            header.Title = "需要恢复文件夹";
            Controls.Add(header);

            int left = 28, contentW = 464, right = 492;
            Font descFont = Theme.Font(9.5f, FontStyle.Regular);
            string descText = "上次没有正常锁定，这个文件夹目前仍留有可读的明文。请选择恢复方式，然后输入原密码。";
            Size descMeasure = TextRenderer.MeasureText(descText, descFont, new Size(contentW, 200),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix);
            int descH = Math.Max(24, descMeasure.Height + 4);
            int y = header.Bottom + 18;
            Label desc = new Label();
            desc.Text = descText;
            desc.Font = descFont;
            desc.ForeColor = Theme.Muted;
            desc.BackColor = Theme.Bg;
            desc.AutoSize = false;
            desc.Bounds = new Rectangle(left, y, contentW, descH);
            desc.UseMnemonic = false;
            Controls.Add(desc);
            y += descH + 12;

            PathPill pathLabel = new PathPill();
            pathLabel.Text = "文件夹：" + folderPath;
            pathLabel.Font = Theme.Font(8.5f, FontStyle.Regular);
            pathLabel.Bounds = new Rectangle(left, y, contentW, 32);
            _toolTip.SetToolTip(pathLabel, folderPath);
            Controls.Add(pathLabel);
            y += 32 + 14;

            _keep = new RadioButton();
            _keep.Text = "重新加密当前内容（保留解锁后所做的修改）";
            _keep.Font = Theme.Font(9.5f, FontStyle.Regular);
            _keep.ForeColor = Theme.Text;
            _keep.BackColor = Theme.Bg;
            _keep.AutoSize = true;
            _keep.Checked = true;
            _keep.Location = new Point(left, y);
            Controls.Add(_keep);
            y += _keep.GetPreferredSize(Size.Empty).Height + 2;

            _discard = new RadioButton();
            _discard.Text = "放弃未保存的修改，恢复上次加密的快照";
            _discard.Font = Theme.Font(9.5f, FontStyle.Regular);
            _discard.ForeColor = Theme.Text;
            _discard.BackColor = Theme.Bg;
            _discard.AutoSize = true;
            _discard.Location = new Point(left, y);
            Controls.Add(_discard);
            y += _discard.GetPreferredSize(Size.Empty).Height + 12;

            Label pwdLabel = new Label();
            pwdLabel.Text = "原密码";
            pwdLabel.Font = Theme.Font(9.5f, FontStyle.Bold);
            pwdLabel.ForeColor = Theme.Text;
            pwdLabel.BackColor = Theme.Bg;
            pwdLabel.AutoSize = true;
            pwdLabel.Location = new Point(left, y);
            Controls.Add(pwdLabel);
            y += Math.Max(24, TextRenderer.MeasureText(pwdLabel.Text, pwdLabel.Font).Height + 2);

            _pwdBox = new RoundedTextBox();
            _pwdBox.Bounds = new Rectangle(left, y, contentW, 42);
            _pwdBox.AccessibleName = "原密码";
            _pwdTextBox = _pwdBox.Box;
            _pwdTextBox.AccessibleName = "原密码";
            Controls.Add(_pwdBox);
            y += 42 + 6;

            _showBox = new CheckBox();
            _showBox.Text = "显示密码";
            _showBox.Font = Theme.Font(8.5f, FontStyle.Regular);
            _showBox.ForeColor = Theme.Muted;
            _showBox.BackColor = Theme.Bg;
            _showBox.AutoSize = true;
            _showBox.Cursor = Cursors.Hand;
            Size showSize = _showBox.GetPreferredSize(Size.Empty);
            _showBox.Location = new Point(left + contentW - showSize.Width, y);
            _showBox.CheckedChanged += delegate { _pwdBox.UseSystemPasswordChar = !_showBox.Checked; };
            Controls.Add(_showBox);
            y += showSize.Height + 6;

            _error = new Label();
            _error.AutoSize = false;
            string hint = "密码用于验证你的身份，恢复过程不会上传任何内容。";
            Font errorFont = Theme.Font(9f, FontStyle.Regular);
            int hintH = Math.Max(24, TextRenderer.MeasureText(hint, errorFont, new Size(contentW, 200),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + 4);
            _error.Bounds = new Rectangle(left, y, contentW, hintH);
            _error.BackColor = Theme.Bg;
            _error.Font = errorFont;
            _error.ForeColor = Theme.Muted;
            _error.Text = hint;
            _error.UseMnemonic = false;
            Controls.Add(_error);
            y += hintH + 8;

            _cancel = FlatButton.SecondaryButton("稍后处理");
            _cancel.Bounds = new Rectangle(left, y, 88, 40);
            _cancel.Radius = 11;
            _cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(_cancel);

            _ok = FlatButton.PrimaryButton("执行恢复");
            _ok.Bounds = new Rectangle(right - 128, y, 128, 40);
            _ok.Radius = 11;
            _ok.Click += delegate { Submit(); };
            Controls.Add(_ok);
            int okW = _ok.FitWidth(128);
            int cancelW = _cancel.FitWidth(88);
            _ok.Bounds = new Rectangle(right - okW, y, okW, 40);
            _cancel.Bounds = new Rectangle(_ok.Left - 10 - cancelW, y, cancelW, 40);
            ClientSize = new Size(520, y + 40 + 22);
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
