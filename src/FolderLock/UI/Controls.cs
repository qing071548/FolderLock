using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using FolderLock.Core;

namespace FolderLock.UI
{
    internal sealed class MainHeader : Panel
    {
        public MainHeader()
        {
            Dock = DockStyle.Top;
            Height = 142;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.DrawHeaderBackdrop(g, ClientRectangle, 28f, Theme.Bg);

            Theme.DrawBrandMark(g, new RectangleF(24f, (Height - 64f) / 2f, 64f, 64f));

            string title = "FolderLock";
            string badgeText = "AES-256 加密";

            using (Font f = Theme.FitFont(title, 22.5f, FontStyle.Bold, Math.Max(190, Width - 420), 14f))
            {
                Size titleSize = Theme.Measure(title, f);
                int titleTop = Math.Max(4, (Height - titleSize.Height) / 2);
                TextRenderer.DrawText(g, title, f,
                    new Rectangle(103, titleTop, titleSize.Width + 6, titleSize.Height + 2),
                    Color.FromArgb(249, 247, 240),
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }

            using (Font bf = Theme.FitFont(badgeText, 8.5f, FontStyle.Bold, Math.Max(90, Width - 480), 7f))
            {
                Size badgeSize = Theme.Measure(badgeText, bf);
                int badgeWidth = Math.Max(126, badgeSize.Width + 34);
                int badgeHeight = Math.Max(30, badgeSize.Height + 6);
                int rightTop = Math.Max(4, (Height - badgeHeight) / 2);
                RectangleF badge = new RectangleF(Width - 24 - badgeWidth, rightTop, badgeWidth, badgeHeight);
                Theme.DrawRounded(g, badge, badgeHeight / 2f, Color.FromArgb(24, 233, 193, 123), Color.FromArgb(112, 229, 196, 132), 1f);
                TextRenderer.DrawText(g, badgeText, bf, Rectangle.Round(badge), Theme.PrimaryLight,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }
    }

    public sealed class VaultCard : Control
    {
        private readonly string _path;
        private readonly VaultStatus _status;
        private readonly bool _isFile;
        private FlatButton _primaryButton;
        private FlatButton _secondaryButton;

        public event EventHandler UnlockRequested;
        public event EventHandler RelockRequested;
        public event EventHandler RemoveRequested;
        public event EventHandler RecoverRequested;
        public event EventHandler RemoveMissingRequested;

        public string FolderPath { get { return _path; } }
        public VaultStatus Status { get { return _status; } }
        public bool IsFile { get { return _isFile; } }

        public VaultCard(string path, VaultStatus status, bool isFile = false)
        {
            _path = path;
            _status = status;
            _isFile = isFile;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            // Child buttons erase their rounded corners with Parent.BackColor, so this must
            // match the dark card face painted below.
            BackColor = Theme.Card;
            Width = 572;
            Height = 108;
            Margin = new Padding(0, 0, 0, 12);

            FlatButton primary = null;
            FlatButton secondary = null;
            if (status == VaultStatus.Locked)
            {
                primary = FlatButton.PrimaryButton(isFile ? "解密并打开" : "解锁并打开");
                primary.Click += delegate { RaiseEvent(UnlockRequested); };
                if (!isFile)
                {
                    secondary = FlatButton.DangerSecondaryButton("移除保护");
                    secondary.Click += delegate { RaiseEvent(RemoveRequested); };
                }
            }
            else if (status == VaultStatus.Unlocked)
            {
                primary = FlatButton.PrimaryButton("立即锁定");
                secondary = FlatButton.DangerSecondaryButton("移除保护");
                primary.Click += delegate { RaiseEvent(RelockRequested); };
                secondary.Click += delegate { RaiseEvent(RemoveRequested); };
            }
            else if (status == VaultStatus.Unclean)
            {
                primary = FlatButton.PrimaryButton(isFile ? "恢复文件保护" : "恢复文件夹");
                primary.Click += delegate { RaiseEvent(RecoverRequested); };
            }
            else if (status == VaultStatus.Missing)
            {
                secondary = FlatButton.SecondaryButton("移除记录");
                secondary.Click += delegate { RaiseEvent(RemoveMissingRequested); };
            }

            FlatButton[] buttons = new FlatButton[] { primary, secondary };
            _primaryButton = primary;
            _secondaryButton = secondary;
            foreach (FlatButton b in buttons)
            {
                if (b == null) continue;
                b.Font = Theme.Font(8.5f, FontStyle.Bold);
                b.Radius = 10;
                b.Height = 34;
                b.Top = 42;
                b.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                Controls.Add(b);
            }
            PositionButtons();
            Resize += delegate { PositionButtons(); };

            AccessibleName = StatusText(status) + "：" + path;
        }

        private void PositionButtons()
        {
            int right = Width - 18;
            if (_primaryButton != null)
            {
                _primaryButton.FitWidth(_status == VaultStatus.Unlocked ? 98 : 116);
                _primaryButton.Left = right - _primaryButton.Width;
                right = _primaryButton.Left - 8;
            }
            if (_secondaryButton != null)
            {
                _secondaryButton.FitWidth(_status == VaultStatus.Missing ? 100 : 88);
                _secondaryButton.Left = right - _secondaryButton.Width;
            }
        }

        private void RaiseEvent(EventHandler handler)
        {
            if (handler != null) handler(this, EventArgs.Empty);
        }

        private string StatusText(VaultStatus status)
        {
            if (_isFile)
            {
                switch (status)
                {
                    case VaultStatus.Locked: return "已加密文件 · 需要密码才能解密";
                    case VaultStatus.Unlocked: return "已解锁 · 用完请立即锁定";
                    case VaultStatus.Unclean: return "需要恢复 · 文件仍是明文";
                    case VaultStatus.Missing: return "加密文件已不存在";
                    default: return "未保护";
                }
            }
            switch (status)
            {
                case VaultStatus.Locked: return "已加密 · 需要密码才能进入";
                case VaultStatus.Unlocked: return "已解锁 · 离开资源管理器后自动锁定";
                case VaultStatus.Unclean: return "需要恢复 · 上次未正常锁定";
                case VaultStatus.Missing: return "路径已不存在";
                default: return "未保护";
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);

            RectangleF card = new RectangleF(0.5f, 0.5f, Width - 2.5f, Height - 8f);
            Theme.FillRounded(g, new RectangleF(1f, 4.5f, Width - 3.5f, Height - 7f), 18f, Theme.ShadowFaint);
            Theme.FillRounded(g, new RectangleF(0.75f, 3f, Width - 3f, Height - 7f), 18f, Theme.ShadowSoft);
            Theme.DrawRounded(g, card, 18f, Theme.Card, Theme.Border, 1f);
            Theme.FillRounded(g, new RectangleF(1f, 27f, 3f, Height - 55f), 1.5f, Theme.Primary);

            Color tone = Theme.StatusColor(_status);
            Color soft = Theme.StatusSoftColor(_status);

            // Icon tile with a metallic rim and a quiet inner highlight.
            RectangleF tile = new RectangleF(18f, 26f, 52f, 52f);
            Theme.DrawRounded(g, tile, 16f, soft, Color.FromArgb(118, tone), 1f);
            Theme.FillRounded(g, new RectangleF(39.5f, 28.5f, 9f, 9f), 4.5f,
                _status == VaultStatus.Unlocked ? Color.FromArgb(200, Theme.Success) : Color.FromArgb(185, tone));
            Theme.DrawLock(g, new RectangleF(33.5f, 35f, 21f, 26f), tone, soft);

            int pathRight = Width - 24;
            if (_primaryButton != null) pathRight = Math.Min(pathRight, _primaryButton.Left - 10);
            if (_secondaryButton != null) pathRight = Math.Min(pathRight, _secondaryButton.Left - 10);
            int pathWidth = Math.Max(150, pathRight - 84);
            using (Font pathFont = Theme.FitFont(_path, 10.5f, FontStyle.Bold, pathWidth, 7f))
            {
                Size pathSize = Theme.Measure(_path, pathFont);
                TextRenderer.DrawText(g, _path, pathFont,
                    new Rectangle(84, 14, pathWidth, Math.Max(28, pathSize.Height + 2)), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }

            using (Font statusFont = Theme.Font(8.75f, FontStyle.Bold))
            {
                string statusText = StatusText(_status);
                int statusRight = Width - 20;
                if (_primaryButton != null) statusRight = Math.Min(statusRight, _primaryButton.Left - 10);
                if (_secondaryButton != null) statusRight = Math.Min(statusRight, _secondaryButton.Left - 10);
                int available = Math.Max(70, statusRight - 84);
                using (Font fitted = Theme.FitFont(statusText, 8.75f, FontStyle.Bold, Math.Max(60, available - 34), 6.5f))
                {
                    Size measured = Theme.Measure(statusText, fitted);
                    int pillWidth = Math.Min(available, measured.Width + 34);
                    int pillHeight = Math.Max(25, measured.Height + 4);
                    RectangleF pill = new RectangleF(84f, 52f, pillWidth, pillHeight);
                    Theme.FillRounded(g, pill, pillHeight / 2f, soft);
                    using (SolidBrush dot = new SolidBrush(tone))
                    {
                        g.FillEllipse(dot, 84f + 11f - 3f, pill.Y + pillHeight / 2f - 3f, 6f, 6f);
                    }
                    TextRenderer.DrawText(g, statusText, fitted,
                        new Rectangle(84 + 23, (int)pill.Y, Math.Max(24, pillWidth - 30), pillHeight), tone,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                }
            }
        }
    }

    public sealed class EmptyStatePanel : Control
    {
        private const int ContentHeight = 400;
        private readonly FlatButton _button;
        public event EventHandler AddRequested;

        public EmptyStatePanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            // As with VaultCard, child buttons erase their rounded corners with
            // Parent.BackColor, which must match the card face painted below.
            BackColor = Theme.Card;
            Width = 592;
            Height = 416;
            _button = FlatButton.PrimaryButton("选择文件夹并设置密码");
            _button.Font = Theme.Font(10f, FontStyle.Bold);
            _button.Size = new Size(236, 44);
            _button.Radius = 13;
            _button.Click += delegate { if (AddRequested != null) AddRequested(this, EventArgs.Empty); };
            Controls.Add(_button);
            PositionButton();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            PositionButton();
        }

        private void PositionButton()
        {
            if (_button != null)
            {
                _button.FitWidth(236);
                _button.Location = new Point((Width - _button.Width) / 2, GetButtonTop(TopOffset()));
            }
        }

        private int GetTitleHeight()
        {
            using (Font f = Theme.Font(13.5f, FontStyle.Bold))
                return Theme.Measure("还没有受保护的文件和文件夹", f).Height;
        }

        private int GetSubHeight()
        {
            using (Font f = Theme.Font(9.5f, FontStyle.Regular))
                return Theme.Measure("选择一个文件夹并设置密码。FolderLock 会先加密其中的内容，", f).Height;
        }

        private int GetNoteHeight()
        {
            using (Font f = Theme.Font(8.5f, FontStyle.Regular))
                return Theme.Measure("密码不会被保存，也不会要求管理员权限。", f).Height;
        }

        private int GetSubTop(int dy)
        {
            return 172 + dy + GetTitleHeight() + 6;
        }

        private int GetButtonTop(int dy)
        {
            int subTop = GetSubTop(dy);
            return subTop + (GetSubHeight() + 2) * 2 + 14;
        }

        private int TopOffset()
        {
            return Math.Max(0, (Height - ContentHeight) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);

            RectangleF card = new RectangleF(0.5f, 0.5f, Width - 2.5f, Height - 8f);
            Theme.FillRounded(g, new RectangleF(1f, 4.5f, Width - 3.5f, Height - 7f), 20f, Theme.ShadowFaint);
            Theme.FillRounded(g, new RectangleF(0.75f, 3f, Width - 3f, Height - 7f), 20f, Theme.ShadowSoft);
            Theme.DrawRounded(g, card, 20f, Theme.Card, Theme.Border, 1f);

            int cx = Width / 2;
            int dy = TopOffset();

            // Champagne key light and a cool silver counter-glow behind the product mark.
            Theme.DrawRadialGlow(g, new RectangleF(cx - 126, 14 + dy, 252, 170),
                Color.FromArgb(58, 226, 184, 104), Color.FromArgb(0, 226, 184, 104));
            Theme.DrawRadialGlow(g, new RectangleF(cx + 22, 22 + dy, 120, 120),
                Color.FromArgb(34, 187, 202, 223), Color.FromArgb(0, 187, 202, 223));

            using (Pen orbit = new Pen(Color.FromArgb(60, Theme.Primary), 1.3f))
            using (Pen orbit2 = new Pen(Color.FromArgb(40, Theme.Silver), 1.1f))
            {
                g.DrawEllipse(orbit, cx - 86, 50 + dy, 172, 116);
                g.DrawEllipse(orbit2, cx - 104, 36 + dy, 208, 142);
            }
            using (SolidBrush dotA = new SolidBrush(Color.FromArgb(200, Theme.Primary)))
            using (SolidBrush dotB = new SolidBrush(Color.FromArgb(150, Theme.Silver)))
            using (SolidBrush dotC = new SolidBrush(Color.FromArgb(170, Theme.PrimaryLight)))
            {
                g.FillEllipse(dotA, cx - 83, 53 + dy, 6, 6);
                g.FillEllipse(dotB, cx + 72, 44 + dy, 5, 5);
                g.FillEllipse(dotC, cx + 91, 84 + dy, 4, 4);
            }

            Theme.DrawBrandMark(g, new RectangleF(cx - 58, 30 + dy, 116, 116));

            string emptyTitle = "还没有受保护的文件和文件夹";
            using (Font title = Theme.FitFont(emptyTitle, 13.5f, FontStyle.Bold, Math.Max(220, Width - 24), 9f))
            {
                Size ts = Theme.Measure(emptyTitle, title);
                TextRenderer.DrawText(g, emptyTitle, title, new Rectangle(0, 172 + dy, Width, ts.Height + 2), Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
            using (Font sub = Theme.Font(9.5f, FontStyle.Regular))
            {
                int subTop = GetSubTop(dy);
                int subHeight = GetSubHeight();
                TextRenderer.DrawText(g, "选择一个文件夹并设置密码。FolderLock 会先加密其中的内容，", sub,
                    new Rectangle(24, subTop, Width - 48, subHeight + 2), Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, "再把它变成需要密码才能打开的文件夹。", sub,
                    new Rectangle(24, subTop + subHeight + 2, Width - 48, subHeight + 2), Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
            using (Font note = Theme.Font(8.5f, FontStyle.Regular))
            {
                int noteTop = GetButtonTop(dy) + _button.Height + 12;
                TextRenderer.DrawText(g, "密码不会被保存，也不会要求管理员权限。", note,
                    new Rectangle(0, noteTop, Width, GetNoteHeight() + 2), Theme.MutedLight,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }
    }
}
