using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using FolderLock.Core;

namespace FolderLock.UI
{
    /// <summary>Displays the one-time mobile recovery ticket (QR, recovery code and actions).</summary>
    public sealed class RecoveryTicketDialog : Form
    {
        private readonly RecoveryTicket _ticket;
        private readonly CheckBox _savedBox;
        private readonly FlatButton _done;
        private readonly FlatButton _copy;
        private string _qrUrl;

        public RecoveryTicketDialog(RecoveryTicket ticket)
        {
            if (ticket == null) throw new ArgumentNullException("ticket");
            _ticket = ticket;
            _qrUrl = RecoveryPageCatalog.BuildTicketUrl(ticket.Token);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            Font = Theme.Font(9.5f, FontStyle.Regular);
            Text = "FolderLock · 保存手机找回凭证";
            DoubleBuffered = true;

            DialogHeader header = new DialogHeader();
            header.Title = "保存找回凭证";
            Controls.Add(header);

            int left = 28, contentW = 444;
            int y = header.Bottom + 14;
            string descText = "用手机浏览器扫描下方二维码，在手机中打开找回密码页面。页面在广域网上通过 HTTPS 提供，手机能上网即可，无需与电脑连接同一 Wi‑Fi 或保持电脑开机。页面中可点“保存到手机”，也可以截屏保存或加入浏览器收藏。";
            Label desc = MakeLabel(descText, 9.5f, Theme.Muted);
            int h = MeasureLabel(desc.Text, desc.Font, contentW);
            desc.Bounds = new Rectangle(left, y, contentW, h);
            Controls.Add(desc);
            y += h + 10;

            Bitmap qr = BuildQrBitmap(_qrUrl);
            Panel qrCard = new Panel();
            qrCard.BackColor = Color.White;
            qrCard.Bounds = new Rectangle((500 - 292) / 2, y, 292, 292);
            qrCard.Paint += delegate(object s, PaintEventArgs e)
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                Theme.DrawRounded(e.Graphics, new RectangleF(0.5f, 0.5f, 290.5f, 290.5f), 17f, Color.White, Theme.Primary, 1.4f);
            };
            PictureBox qrBox = new PictureBox();
            qrBox.BackColor = Color.White;
            qrBox.SizeMode = PictureBoxSizeMode.Zoom;
            qrBox.Image = qr;
            qrBox.Bounds = new Rectangle(14, 14, 264, 264);
            qrBox.AccessibleName = "找回密码二维码";
            qrCard.Controls.Add(qrBox);
            Controls.Add(qrCard);
            y += 292 + 10;

            Label codeTitle = MakeLabel("找回密码（仅显示这一次）", 9f, Theme.Muted);
            codeTitle.Bounds = new Rectangle(left, y, contentW, 22);
            codeTitle.TextAlign = ContentAlignment.MiddleCenter;
            Controls.Add(codeTitle);
            y += 22 + 4;

            Label code = new Label();
            string[] codeGroups = ticket.RecoveryCode.Split('-');
            int splitAt = Math.Min(4, codeGroups.Length);
            string codeLine1 = String.Join("-", codeGroups, 0, splitAt);
            string codeLine2 = splitAt < codeGroups.Length
                ? String.Join("-", codeGroups, splitAt, codeGroups.Length - splitAt) : "";
            code.Text = codeLine2.Length > 0 ? codeLine1 + "\n" + codeLine2 : codeLine1;
            code.Font = new Font("Consolas", 14.5f, FontStyle.Bold, GraphicsUnit.Point);
            code.ForeColor = Theme.PrimaryLight;
            code.BackColor = Theme.PrimarySoft;
            code.AutoSize = false;
            code.TextAlign = ContentAlignment.MiddleCenter;
            code.UseMnemonic = false;
            code.AccessibleName = "找回密码";
            int codeH = Math.Max(62, code.GetPreferredSize(new Size(contentW, 0)).Height + 4);
            code.Bounds = new Rectangle(left, y, contentW, codeH);
            Controls.Add(code);
            y += codeH + 8;

            Label hint = MakeLabel("这串找回密码不会上传，也不会保存在软件里。以后在主界面或密码输入框点“找回密码”，输入它就能重设新密码；找回成功后会生成一份新的找回密码，旧凭证随即失效。", 8.5f, Theme.Muted);
            h = MeasureLabel(hint.Text, hint.Font, contentW);
            hint.Bounds = new Rectangle(left, y, contentW, h);
            Controls.Add(hint);
            y += h + 8;

            _savedBox = new CheckBox();
            _savedBox.Text = "我已截屏保存，或已收藏到手机";
            _savedBox.Font = Theme.Font(9.5f, FontStyle.Bold);
            _savedBox.ForeColor = Theme.Text;
            _savedBox.BackColor = Theme.Bg;
            _savedBox.AutoSize = true;
            _savedBox.Cursor = Cursors.Hand;
            _savedBox.Location = new Point(left, y);
            _savedBox.CheckedChanged += delegate { _done.Enabled = _savedBox.Checked; };
            Controls.Add(_savedBox);
            y += _savedBox.GetPreferredSize(Size.Empty).Height + 6;

            FlatButton open = FlatButton.SoftButton("打开凭证页面");
            open.Bounds = new Rectangle(left, y, 132, 40);
            open.Radius = 11;
            open.Font = Theme.Font(9.5f, FontStyle.Bold);
            open.Click += delegate { OpenTicket(); };
            Controls.Add(open);

            _copy = FlatButton.SecondaryButton("复制找回密码");
            _copy.Bounds = new Rectangle(left + 140, y, 132, 40);
            _copy.Radius = 11;
            _copy.Font = Theme.Font(9.5f, FontStyle.Bold);
            _copy.Click += delegate
            {
                try
                {
                    Clipboard.SetText(_ticket.RecoveryCode);
                    _copy.Text = "已复制 ✓";
                }
                catch (Exception ex) { MessageBox.Show(this, "复制失败：" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            };
            Controls.Add(_copy);

            _done = FlatButton.PrimaryButton("完成");
            _done.Bounds = new Rectangle(left + contentW - 88, y, 88, 40);
            _done.Radius = 11;
            _done.Font = Theme.Font(9.5f, FontStyle.Bold);
            _done.Enabled = false;
            _done.Click += delegate
            {
                if (!_savedBox.Checked) return;
                DialogResult = DialogResult.OK;
                Close();
            };
            Controls.Add(_done);

            int openW = open.FitWidth(132);
            int copyW = _copy.FitWidth(132);
            int doneW = _done.FitWidth(88);
            open.Bounds = new Rectangle(left, y, openW, 40);
            _copy.Bounds = new Rectangle(open.Right + 8, y, copyW, 40);
            _done.Bounds = new Rectangle(left + contentW - doneW, y, doneW, 40);
            if (_copy.Right + 8 > _done.Left)
            {
                _copy.Bounds = new Rectangle(left, y + 48, copyW, 40);
                _done.Bounds = new Rectangle(left + contentW - doneW, y + 48, doneW, 40);
                y += 48;
            }
            y += 40 + 22;

            ClientSize = new Size(500, y);
            AcceptButton = _done;
            CancelButton = null;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing && !_savedBox.Checked && DialogResult != DialogResult.OK)
            {
                DialogResult answer = MessageBox.Show(this,
                    "还没有确认已保存找回密码。\n关闭后这串找回密码不会再次显示，确定要关闭吗？",
                    "FolderLock", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes) { e.Cancel = true; return; }
            }
            base.OnFormClosing(e);
        }

        private void OpenTicket()
        {
            try
            {
                Process.Start(new ProcessStartInfo { FileName = _qrUrl, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "无法打开凭证页面：\n" + ex.Message, "FolderLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static Bitmap BuildQrBitmap(string text)
        {
            bool[,] m = QrCode.EncodeText(text);
            int n = m.GetLength(0);
            int quiet = 4;
            int total = n + quiet * 2;
            int scale = Math.Max(2, 280 / total);
            int px = total * scale;
            Bitmap bmp = new Bitmap(px, px, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.White);
                g.FillRectangle(Brushes.Black, 0, 0, 0, 0);
                for (int y = 0; y < n; y++)
                    for (int x = 0; x < n; x++)
                        if (m[y, x])
                            g.FillRectangle(Brushes.Black, (x + quiet) * scale, (y + quiet) * scale, scale, scale);
            }
            return bmp;
        }

        private static Label MakeLabel(string text, float size, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.Font(size, FontStyle.Regular);
            l.ForeColor = color;
            l.BackColor = Theme.Bg;
            l.AutoSize = false;
            l.UseMnemonic = false;
            return l;
        }

        internal static int MeasureLabel(string text, Font font, int width)
        {
            return TextRenderer.MeasureText(text, font, new Size(width, 300),
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height + 4;
        }
    }

    /// <summary>Restore access: pick a saved mobile recovery ticket, enter its code and set a new password.</summary>
    public sealed class FindPasswordDialog : Form
    {
        private readonly RecoveryManager _recovery;
        private readonly List<RecoveryRecord> _records = new List<RecoveryRecord>();
        private readonly ComboBox _recordCombo;
        private readonly Label _recordPath;
        private readonly RoundedTextBox _codeBox;
        private readonly RoundedTextBox _newBox;
        private readonly RoundedTextBox _confirmBox;
        private readonly CheckBox _showBox;
        private readonly Label _error;
        private readonly FlatButton _ok;
        private readonly FlatButton _cancel;
        private readonly string _hintText;
        private bool _busy;

        public FindPasswordDialog(RecoveryManager recovery, string filterPath)
        {
            if (recovery == null) throw new ArgumentNullException("recovery");
            _recovery = recovery;
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ShowIcon = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Bg;
            Font = Theme.Font(9.5f, FontStyle.Regular);
            Text = "FolderLock · 找回密码";
            DoubleBuffered = true;

            DialogHeader header = new DialogHeader();
            header.Title = "找回密码";
            Controls.Add(header);

            int left = 28, contentW = 444;
            int y = header.Bottom + 18;
            if (!String.IsNullOrEmpty(filterPath))
            {
                foreach (RecoveryRecord r in recovery.GetRecords())
                    if (SamePath(r.Path, filterPath)) _records.Add(r);
            }
            else
            {
                _records.AddRange(recovery.GetRecords());
            }

            if (_records.Count == 0)
            {
                string msg = !String.IsNullOrEmpty(filterPath)
                    ? "这个对象还没有保存手机找回凭证。\n\n下次设置密码（保护文件夹或加密文件）时，请勾选“保存手机找回凭证（可选）”。加密完成后会弹出二维码，用手机扫码打开页面并保存找回密码即可。\n\n如果之前保存过凭证，也可以回到主界面点击“找回密码”重新查找。"
                    : "还没有保存任何手机找回凭证。\n\n下一次保护文件夹或加密文件时，请勾选“保存手机找回凭证（可选）”。加密完成后会弹出二维码，用手机扫码打开页面并保存找回密码。";
                Label empty = new Label();
                empty.Text = msg;
                empty.Font = Theme.Font(10f, FontStyle.Regular);
                empty.ForeColor = Theme.Text;
                empty.BackColor = Theme.Bg;
                empty.AutoSize = false;
                empty.UseMnemonic = false;
                int eh = RecoveryTicketDialog.MeasureLabel(msg, empty.Font, contentW);
                empty.Bounds = new Rectangle(left, y, contentW, eh);
                Controls.Add(empty);
                y += eh + 18;
                FlatButton close = FlatButton.PrimaryButton("知道了");
                int closeW = close.FitWidth(120);
                close.Bounds = new Rectangle(left + contentW - closeW, y, closeW, 40);
                close.Radius = 11;
                close.DialogResult = DialogResult.Cancel;
                Controls.Add(close);
                y += 40 + 22;
                ClientSize = new Size(500, y);
                AcceptButton = close;
                CancelButton = close;
                return;
            }

            string descText = "选择要找回的对象，输入手机找回密码页面显示的找回密码，然后设置一个新密码。\n找回成功后会生成新的手机找回凭证，旧的找回密码立即失效。";
            Label desc = MakeBody(descText, 9.5f, Theme.Muted);
            desc.Bounds = new Rectangle(left, y, contentW, RecoveryTicketDialog.MeasureLabel(descText, desc.Font, contentW));
            Controls.Add(desc);
            y += desc.Height + 12;

            Label choiceLabel = MakeBody("选择要找回的对象", 9.5f, Theme.Text);
            choiceLabel.Font = Theme.Font(9.5f, FontStyle.Bold);
            int choiceLabelH = Math.Max(22, TextRenderer.MeasureText(choiceLabel.Text, choiceLabel.Font).Height + 2);
            choiceLabel.Bounds = new Rectangle(left, y, contentW, choiceLabelH);
            Controls.Add(choiceLabel);
            y += choiceLabelH + 2;
            _recordCombo = new ComboBox();
            _recordCombo.DropDownStyle = ComboBoxStyle.DropDownList;
            _recordCombo.Font = Theme.Font(9.5f, FontStyle.Regular);
            _recordCombo.ForeColor = Theme.InputText;
            _recordCombo.BackColor = Theme.InputBg;
            int comboH = Math.Max(30, _recordCombo.PreferredHeight);
            _recordCombo.Bounds = new Rectangle(left, y, contentW, comboH);
            _recordCombo.AccessibleName = "要找回的对象";
            int selected = 0;
            for (int i = 0; i < _records.Count; i++)
            {
                _recordCombo.Items.Add(new RecordChoice(_records[i]));
                if (!String.IsNullOrEmpty(filterPath) && SamePath(_records[i].Path, filterPath)) selected = i;
            }
            _recordCombo.SelectedIndex = selected;
            int dropW = contentW;
            if (_recordCombo.Items.Count > 0)
                dropW = Math.Max(contentW, TextRenderer.MeasureText(_recordCombo.Items[selected].ToString(), _recordCombo.Font).Width + 30);
            _recordCombo.DropDownWidth = dropW;
            Controls.Add(_recordCombo);
            y += comboH + 5;

            _recordPath = MakeBody("", 8f, Theme.MutedLight);
            int pathH = 20;
            foreach (RecoveryRecord r in _records)
                pathH = Math.Max(pathH, RecoveryTicketDialog.MeasureLabel("完整路径：" + r.Path, _recordPath.Font, contentW));
            _recordPath.Bounds = new Rectangle(left, y, contentW, pathH);
            Controls.Add(_recordPath);
            _recordCombo.SelectedIndexChanged += delegate { UpdateRecordPath(); };
            UpdateRecordPath();
            y += pathH + 12;

            Label codeLabel = MakeBody("找回密码", 9.5f, Theme.Text);
            codeLabel.Font = Theme.Font(9.5f, FontStyle.Bold);
            int labelH = Math.Max(22, TextRenderer.MeasureText(codeLabel.Text, codeLabel.Font).Height + 2);
            codeLabel.Bounds = new Rectangle(left, y, contentW, labelH);
            Controls.Add(codeLabel);
            y += labelH + 2;
            _codeBox = new RoundedTextBox();
            _codeBox.Bounds = new Rectangle(left, y, contentW, 42);
            _codeBox.UseSystemPasswordChar = false;
            _codeBox.Box.AccessibleName = "找回密码";
            _codeBox.Box.Font = Theme.Font(10f, FontStyle.Regular);
            Controls.Add(_codeBox);
            y += 42 + 4;
            Label codeHint = MakeBody("找回密码共 26 位，可含连字符；请到手机找回密码页面查看。", 8.5f, Theme.MutedLight);
            int codeHintH = Math.Max(20, RecoveryTicketDialog.MeasureLabel(codeHint.Text, codeHint.Font, contentW));
            codeHint.Bounds = new Rectangle(left, y, contentW, codeHintH);
            Controls.Add(codeHint);
            y += codeHintH + 10;

            Label newLabel = MakeBody("新密码", 9.5f, Theme.Text);
            newLabel.Font = Theme.Font(9.5f, FontStyle.Bold);
            int newLabelH = Math.Max(22, TextRenderer.MeasureText(newLabel.Text, newLabel.Font).Height + 2);
            newLabel.Bounds = new Rectangle(left, y, contentW, newLabelH);
            Controls.Add(newLabel);
            y += newLabelH + 2;
            _newBox = new RoundedTextBox();
            _newBox.Bounds = new Rectangle(left, y, contentW, 42);
            _newBox.AccessibleName = "新密码";
            _newBox.Box.AccessibleName = "新密码";
            Controls.Add(_newBox);
            y += 42 + 10;

            Label confirmLabel = MakeBody("确认新密码", 9.5f, Theme.Text);
            confirmLabel.Font = Theme.Font(9.5f, FontStyle.Bold);
            int confirmLabelH = Math.Max(22, TextRenderer.MeasureText(confirmLabel.Text, confirmLabel.Font).Height + 2);
            confirmLabel.Bounds = new Rectangle(left, y, contentW, confirmLabelH);
            Controls.Add(confirmLabel);
            y += confirmLabelH + 2;
            _confirmBox = new RoundedTextBox();
            _confirmBox.Bounds = new Rectangle(left, y, contentW, 42);
            _confirmBox.AccessibleName = "确认新密码";
            _confirmBox.Box.AccessibleName = "确认新密码";
            Controls.Add(_confirmBox);
            y += 42 + 8;

            _showBox = new CheckBox();
            _showBox.Text = "显示新密码";
            _showBox.Font = Theme.Font(8.5f, FontStyle.Regular);
            _showBox.ForeColor = Theme.Muted;
            _showBox.BackColor = Theme.Bg;
            _showBox.AutoSize = true;
            _showBox.Cursor = Cursors.Hand;
            Size ss = _showBox.GetPreferredSize(Size.Empty);
            _showBox.Location = new Point(left + contentW - ss.Width, y);
            _showBox.CheckedChanged += delegate
            {
                bool hidden = !_showBox.Checked;
                _newBox.UseSystemPasswordChar = hidden;
                _confirmBox.UseSystemPasswordChar = hidden;
            };
            Controls.Add(_showBox);
            y += ss.Height + 6;

            _hintText = "新密码至少 6 个字符。重设成功后请用新密码解锁，并保存新的手机找回凭证。";
            _error = MakeBody(_hintText, 9f, Theme.Muted);
            _error.Bounds = new Rectangle(left, y, contentW, RecoveryTicketDialog.MeasureLabel(_hintText, _error.Font, contentW));
            Controls.Add(_error);
            y += _error.Height + 6;

            _cancel = FlatButton.SecondaryButton("取消");
            _cancel.Bounds = new Rectangle(left + contentW - 128 - 10 - 88, y, 88, 40);
            _cancel.Radius = 11;
            _cancel.DialogResult = DialogResult.Cancel;
            Controls.Add(_cancel);

            _ok = FlatButton.PrimaryButton("重设密码");
            _ok.Bounds = new Rectangle(left + contentW - 128, y, 128, 40);
            _ok.Radius = 11;
            _ok.Click += delegate { Submit(); };
            Controls.Add(_ok);
            int okW = _ok.FitWidth(128);
            int cancelW = _cancel.FitWidth(88);
            _ok.Bounds = new Rectangle(left + contentW - okW, y, okW, 40);
            _cancel.Bounds = new Rectangle(_ok.Left - 10 - cancelW, y, cancelW, 40);
            y += 40 + 24;
            ClientSize = new Size(500, y);
            AcceptButton = _ok;
            CancelButton = _cancel;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_codeBox != null) _codeBox.FocusInput();
            else if (AcceptButton is Control) ((Control)AcceptButton).Focus();
        }

        private void Submit()
        {
            if (_busy) return;
            RecordChoice choice = _recordCombo.SelectedItem as RecordChoice;
            if (choice == null) { ShowError("请选择要找回的对象。", true); return; }
            string typed = _codeBox.TextValue;
            string normalized = RecoveryManager.NormalizeCode(typed);
            if (normalized.Length != 26)
            {
                ShowError("请输入完整的 26 位找回密码，可包含连字符。", true);
                _codeBox.FocusInput(); return;
            }
            string np = _newBox.TextValue;
            string nc = _confirmBox.TextValue;
            if (String.IsNullOrEmpty(np))
            {
                ShowError("请输入新密码。", true);
                _newBox.FocusInput(); return;
            }
            if (np.Length < VaultManager.MinPasswordLength)
            {
                ShowError("新密码至少需要 " + VaultManager.MinPasswordLength + " 个字符。", true);
                _newBox.FocusInput(); _newBox.Box.SelectAll(); return;
            }
            if (!String.Equals(np, nc, StringComparison.Ordinal))
            {
                ShowError("两次输入的新密码不一致，请重新输入。", true);
                _confirmBox.FocusInput(); _confirmBox.Box.SelectAll(); return;
            }

            RecoveryTicket ticket = null;
            SetBusy(true);
            try
            {
                ticket = _recovery.ResetPassword(choice.Record, normalized, np);
            }
            catch (VaultWrongPasswordException)
            {
                ShowError("找回密码不正确，请检查手机找回密码页面中的找回密码后重试。", true);
                _codeBox.FocusInput(); _codeBox.Box.SelectAll();
            }
            catch (VaultOperationException ex) { ShowError(ex.Message, true); }
            catch (VaultCorruptedException ex) { ShowError(ex.Message, true); }
            catch (UnauthorizedAccessException ex) { ShowError("没有访问权限或文件被占用：" + ex.Message, true); }
            catch (IOException ex) { ShowError("读写文件失败：" + ex.Message, true); }
            catch (Exception ex)
            {
                AppLog.Error("Password recovery failed", ex);
                ShowError("操作失败：" + ex.Message, true);
            }
            finally { SetBusy(false); }

            if (ticket != null)
            {
                using (RecoveryTicketDialog td = new RecoveryTicketDialog(ticket))
                {
                    td.ShowDialog(this);
                }
                DialogResult = DialogResult.OK;
                Close();
            }
        }

        private void ShowError(string text, bool danger)
        {
            _error.ForeColor = danger ? Theme.Danger : Theme.Muted;
            _error.Text = text;
        }

        private void UpdateRecordPath()
        {
            RecordChoice choice = _recordCombo.SelectedItem as RecordChoice;
            _recordPath.Text = choice == null ? "" : "完整路径：" + choice.Record.Path;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            UseWaitCursor = busy;
            _recordCombo.Enabled = !busy;
            _codeBox.Enabled = !busy;
            _newBox.Enabled = !busy;
            _confirmBox.Enabled = !busy;
            _showBox.Enabled = !busy;
            _ok.Enabled = !busy;
            _cancel.Enabled = !busy;
            _ok.Text = busy ? "处理中…" : "重设密码";
            if (busy) { _error.ForeColor = Theme.Muted; _error.Text = "正在验证并重设密码，请稍候…"; }
            else if (_error.ForeColor == Theme.Muted && _error.Text == "正在验证并重设密码，请稍候…") _error.Text = _hintText;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            Refresh();
            Application.DoEvents();
        }

        private static Label MakeBody(string text, float size, Color color)
        {
            Label l = new Label();
            l.Text = text;
            l.Font = Theme.Font(size, FontStyle.Regular);
            l.ForeColor = color;
            l.BackColor = Theme.Bg;
            l.AutoSize = false;
            l.UseMnemonic = false;
            return l;
        }

        private static bool SamePath(string a, string b)
        {
            if (a == null || b == null) return false;
            return String.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        private sealed class RecordChoice
        {
            public readonly RecoveryRecord Record;
            public RecordChoice(RecoveryRecord record) { Record = record; }
            public override string ToString()
            {
                string kind = Record.IsFolder ? "文件夹" : "加密文件";
                string trimmed = (Record.Path ?? "").TrimEnd('\\', '/');
                int slash = trimmed.LastIndexOfAny(new char[] { '\\', '/' });
                string leaf = slash >= 0 ? trimmed.Substring(slash + 1) : trimmed;
                return kind + " · " + leaf;
            }
        }
    }
}
