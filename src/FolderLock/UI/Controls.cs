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

            Theme.DrawBrandMark(g, new RectangleF(24f, 34f, 64f, 64f));

            using (Font f = Theme.Font(22.5f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, "FolderLock", f, new Rectangle(103, 29, 330, 44), Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            using (Font f = Theme.Font(9.5f, FontStyle.Regular))
            {
                TextRenderer.DrawText(g, "文件夹锁 · 用密码守护你的私密文件夹", f, new Rectangle(104, 72, 410, 24),
                    Color.FromArgb(231, 234, 255), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }

            RectangleF badge = new RectangleF(Width - 24 - 126, 34, 126, 30);
            Theme.DrawRounded(g, badge, 15f, Color.FromArgb(42, 255, 255, 255), Color.FromArgb(54, 255, 255, 255), 1f);
            using (Font f = Theme.Font(8.5f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, "AES-256 加密", f, Rectangle.Round(badge), Color.White,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            using (Font f = Theme.Font(8f, FontStyle.Regular))
            {
                TextRenderer.DrawText(g, "内容加密 · 不依赖系统权限", f, new Rectangle(Width - 24 - 220, 72, 220, 22),
                    Color.FromArgb(222, 227, 255), TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }

    public sealed class VaultCard : Control
    {
        private readonly string _path;
        private readonly VaultStatus _status;
        private FlatButton _primaryButton;
        private FlatButton _secondaryButton;

        public event EventHandler UnlockRequested;
        public event EventHandler RelockRequested;
        public event EventHandler RemoveRequested;
        public event EventHandler RecoverRequested;
        public event EventHandler RemoveMissingRequested;

        public string FolderPath { get { return _path; } }
        public VaultStatus Status { get { return _status; } }

        public VaultCard(string path, VaultStatus status)
        {
            _path = path;
            _status = status;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                     ControlStyles.SupportsTransparentBackColor, true);
            // Button corners are erased with Parent.BackColor. The painted card is white,
            // so the card's BackColor metadata is white even though OnPaint clears with Theme.Bg.
            BackColor = Color.White;
            Width = 572;
            Height = 108;
            Margin = new Padding(0, 0, 0, 12);

            FlatButton primary = null;
            FlatButton secondary = null;
            if (status == VaultStatus.Locked)
            {
                primary = FlatButton.PrimaryButton("解锁并打开");
                secondary = FlatButton.DangerSecondaryButton("移除保护");
                primary.Click += delegate { RaiseEvent(UnlockRequested); };
                secondary.Click += delegate { RaiseEvent(RemoveRequested); };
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
                primary = FlatButton.PrimaryButton("恢复文件夹");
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

        private static string StatusText(VaultStatus status)
        {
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
            Theme.DrawRounded(g, card, 18f, Color.White, Theme.Border, 1f);

            Color tone = Theme.StatusColor(_status);
            Color soft = Theme.StatusSoftColor(_status);

            // Icon tile with a quiet inner highlight.
            RectangleF tile = new RectangleF(18f, 26f, 52f, 52f);
            Theme.FillRounded(g, tile, 16f, soft);
            using (Pen shine = new Pen(Color.FromArgb(65, Color.White), 1f))
            using (GraphicsPath tilePath = Theme.RoundRect(tile, 16f))
            {
                g.DrawPath(shine, tilePath);
            }
            Theme.FillRounded(g, new RectangleF(39.5f, 28.5f, 9f, 9f), 4.5f,
                _status == VaultStatus.Unlocked ? Color.FromArgb(170, Theme.Success) : Color.FromArgb(60, Color.White));
            Theme.DrawLock(g, new RectangleF(33.5f, 35f, 21f, 26f), tone, soft);

            using (Font pathFont = Theme.Font(10.5f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, _path, pathFont, new Rectangle(84, 15, Width - 104, 28), Theme.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }

            using (Font statusFont = Theme.Font(8.75f, FontStyle.Bold))
            {
                string statusText = StatusText(_status);
                int statusRight = Width - 20;
                if (_primaryButton != null) statusRight = Math.Min(statusRight, _primaryButton.Left - 10);
                if (_secondaryButton != null) statusRight = Math.Min(statusRight, _secondaryButton.Left - 10);
                int available = Math.Max(70, statusRight - 84);
                Size measured = TextRenderer.MeasureText(statusText, statusFont, new Size(int.MaxValue, 24), TextFormatFlags.NoPrefix);
                int pillWidth = Math.Min(available, measured.Width + 34);
                RectangleF pill = new RectangleF(84f, 54f, pillWidth, 25f);
                Theme.FillRounded(g, pill, 12.5f, soft);
                using (SolidBrush dot = new SolidBrush(tone))
                {
                    g.FillEllipse(dot, 84f + 11f - 3f, 54f + 12.5f - 3f, 6f, 6f);
                }
                TextRenderer.DrawText(g, statusText, statusFont, new Rectangle(84 + 23, 54, Math.Max(20, pillWidth - 30), 25), tone,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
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
            // As with VaultCard, child buttons erase their rounded corners with Parent.BackColor,
            // which must match the white card painted inside this control.
            BackColor = Color.White;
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
                _button.Location = new Point((Width - _button.Width) / 2, 278 + TopOffset());
            }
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
            Theme.DrawRounded(g, card, 20f, Color.White, Theme.Border, 1f);

            int cx = Width / 2;
            int dy = TopOffset();

            // Soft aurora halo behind the product mark.
            Theme.DrawRadialGlow(g, new RectangleF(cx - 126, 14 + dy, 252, 170),
                Color.FromArgb(64, 99, 91, 246), Color.FromArgb(0, 99, 91, 246));
            Theme.DrawRadialGlow(g, new RectangleF(cx + 22, 22 + dy, 120, 120),
                Color.FromArgb(44, 185, 99, 246), Color.FromArgb(0, 185, 99, 246));

            using (SolidBrush dotA = new SolidBrush(Color.FromArgb(110, Theme.Primary)))
            using (SolidBrush dotB = new SolidBrush(Color.FromArgb(90, Theme.Success)))
            using (SolidBrush dotC = new SolidBrush(Color.FromArgb(80, Theme.Warning)))
            {
                g.FillEllipse(dotA, cx - 83, 53 + dy, 6, 6);
                g.FillEllipse(dotB, cx + 72, 44 + dy, 5, 5);
                g.FillEllipse(dotC, cx + 91, 84 + dy, 4, 4);
            }

            Theme.DrawBrandMark(g, new RectangleF(cx - 58, 30 + dy, 116, 116));

            using (Font title = Theme.Font(13.5f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, "还没有受保护的文件夹", title, new Rectangle(0, 172 + dy, Width, 30), Theme.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            using (Font sub = Theme.Font(9.5f, FontStyle.Regular))
            {
                TextRenderer.DrawText(g, "选择一个文件夹并设置密码。FolderLock 会先加密其中的内容，", sub,
                    new Rectangle(24, 207 + dy, Width - 48, 24), Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, "再把它变成需要密码才能打开的文件夹。", sub,
                    new Rectangle(24, 231 + dy, Width - 48, 24), Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            using (Font note = Theme.Font(8.5f, FontStyle.Regular))
            {
                TextRenderer.DrawText(g, "密码不会被保存，也不会要求管理员权限。", note,
                    new Rectangle(0, 334 + dy, Width, 22), Theme.MutedLight,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }
}
