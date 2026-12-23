using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace FolderLock.UI
{
    internal static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(244, 245, 252);
        public static readonly Color Card = Color.White;
        public static readonly Color Primary = Color.FromArgb(84, 84, 245);
        public static readonly Color PrimaryDark = Color.FromArgb(67, 63, 213);
        public static readonly Color PrimaryLight = Color.FromArgb(137, 108, 255);
        public static readonly Color PrimarySoft = Color.FromArgb(238, 240, 255);
        public static readonly Color Text = Color.FromArgb(27, 31, 58);
        public static readonly Color Muted = Color.FromArgb(101, 108, 144);
        public static readonly Color MutedLight = Color.FromArgb(147, 154, 184);
        public static readonly Color Border = Color.FromArgb(228, 231, 245);
        public static readonly Color Soft = Color.FromArgb(247, 248, 253);
        public static readonly Color Danger = Color.FromArgb(217, 74, 98);
        public static readonly Color DangerSoft = Color.FromArgb(255, 241, 244);
        public static readonly Color Success = Color.FromArgb(15, 152, 118);
        public static readonly Color SuccessSoft = Color.FromArgb(231, 249, 243);
        public static readonly Color Warning = Color.FromArgb(203, 126, 22);
        public static readonly Color WarningSoft = Color.FromArgb(255, 246, 232);
        public static readonly Color GraySoft = Color.FromArgb(242, 244, 250);
        public static readonly Color ShadowSoft = Color.FromArgb(235, 237, 248);
        public static readonly Color ShadowFaint = Color.FromArgb(243, 244, 251);

        private static readonly Color[] HeaderColors = new Color[]
        {
            Color.FromArgb(63, 86, 246),
            Color.FromArgb(102, 66, 244),
            Color.FromArgb(162, 58, 238)
        };
        private static readonly float[] HeaderStops = new float[] { 0f, 0.52f, 1f };

        private static Bitmap _brandMark;
        private static bool _brandLoaded;
        private static readonly object BrandLock = new object();

        public static Font Font(float points, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", points, style, GraphicsUnit.Point);
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            GraphicsPath path = new GraphicsPath();
            if (radius <= 0f)
            {
                path.AddRectangle(r);
                return path;
            }
            float d = radius * 2f;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            path.AddArc(r.X, r.Y, d, d, 180f, 90f);
            path.AddArc(r.Right - d, r.Y, d, d, 270f, 90f);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddArc(r.X, r.Bottom - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static void FillRounded(Graphics g, RectangleF r, float radius, Color color)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            using (GraphicsPath path = RoundRect(r, radius))
            using (SolidBrush brush = new SolidBrush(color))
            {
                g.FillPath(brush, path);
            }
        }

        public static void DrawRounded(Graphics g, RectangleF r, float radius, Color fill, Color border, float borderWidth)
        {
            if (r.Width <= 0f || r.Height <= 0f) return;
            using (GraphicsPath path = RoundRect(r, radius))
            {
                if (fill.A > 0)
                {
                    using (SolidBrush brush = new SolidBrush(fill)) g.FillPath(brush, path);
                }
                if (border.A > 0 && borderWidth > 0)
                {
                    using (Pen pen = new Pen(border, borderWidth)) g.DrawPath(pen, path);
                }
            }
        }

        public static void DrawGradient(Graphics g, Rectangle rect, Color from, Color to)
        {
            using (LinearGradientBrush brush = new LinearGradientBrush(rect, from, to, 12f))
            {
                g.FillRectangle(brush, rect);
            }
        }

        /// <summary>Draws a soft radial light. The outer colour should be transparent.</summary>
        public static void DrawRadialGlow(Graphics g, RectangleF ellipse, Color inner, Color outer)
        {
            if (ellipse.Width <= 0f || ellipse.Height <= 0f) return;
            using (GraphicsPath path = new GraphicsPath())
            {
                path.AddEllipse(ellipse);
                using (PathGradientBrush brush = new PathGradientBrush(path))
                {
                    brush.CenterPoint = new PointF(ellipse.X + ellipse.Width * 0.5f, ellipse.Y + ellipse.Height * 0.5f);
                    brush.CenterColor = inner;
                    brush.SurroundColors = new Color[] { outer };
                    g.FillEllipse(brush, ellipse);
                }
            }
        }

        private static GraphicsPath BottomRoundedRect(RectangleF r, float radius)
        {
            float d = Math.Min(radius * 2f, Math.Min(r.Width, r.Height));
            GraphicsPath path = new GraphicsPath();
            path.AddLine(r.Left, r.Top, r.Right, r.Top);
            path.AddLine(r.Right, r.Top, r.Right, r.Bottom - d);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0f, 90f);
            path.AddLine(r.Right - d, r.Bottom, r.Left + d, r.Bottom);
            path.AddArc(r.Left, r.Bottom - d, d, d, 90f, 90f);
            path.AddLine(r.Left, r.Bottom - d, r.Left, r.Top);
            path.CloseFigure();
            return path;
        }

        /// <summary>
        /// Shared aurora header used by the main window and every dialog.
        /// The bottom corners are rounded; pageBackground shows through beneath them.
        /// </summary>
        public static void DrawHeaderBackdrop(Graphics g, Rectangle rect, float cornerRadius, Color pageBackground)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(pageBackground);
            RectangleF r = new RectangleF(0f, 0f, rect.Width, rect.Height);
            RectangleF brushRect = new RectangleF(-12f, -12f, rect.Width + 24f, rect.Height + 24f);
            using (GraphicsPath path = BottomRoundedRect(r, cornerRadius))
            {
                using (LinearGradientBrush brush = new LinearGradientBrush(brushRect, HeaderColors[0], HeaderColors[2], 10f))
                {
                    ColorBlend blend = new ColorBlend();
                    blend.Colors = HeaderColors;
                    blend.Positions = HeaderStops;
                    brush.InterpolationColors = blend;
                    g.FillPath(brush, path);
                }

                GraphicsState state = g.Save();
                try
                {
                    g.SetClip(path, CombineMode.Intersect);
                    float w = rect.Width;
                    float h = rect.Height;
                    DrawRadialGlow(g, new RectangleF(w * 0.50f, -w * 0.62f, w * 0.70f, w * 0.70f),
                        Color.FromArgb(56, 156, 192, 255), Color.FromArgb(0, 156, 192, 255));
                    DrawRadialGlow(g, new RectangleF(w * 0.72f, h * 0.18f, w * 0.48f, w * 0.48f),
                        Color.FromArgb(44, 255, 128, 236), Color.FromArgb(0, 255, 128, 236));
                    DrawRadialGlow(g, new RectangleF(w * 0.02f, h * 0.32f, w * 0.44f, h * 1.30f),
                        Color.FromArgb(24, 116, 228, 255), Color.FromArgb(0, 116, 228, 255));

                    using (Pen ring = new Pen(Color.FromArgb(28, 255, 255, 255), 1.4f))
                    {
                        g.DrawEllipse(ring, w - 176f, -70f, 228f, 228f);
                    }
                    using (Pen ring = new Pen(Color.FromArgb(22, 255, 255, 255), 1.2f))
                    {
                        g.DrawEllipse(ring, w - 118f, -10f, 122f, 122f);
                    }
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(90, 255, 255, 255)))
                    {
                        g.FillEllipse(dot, w - 210f, 38f, 4.5f, 4.5f);
                        g.FillEllipse(dot, w - 242f, 96f, 3f, 3f);
                        g.FillEllipse(dot, w - 52f, 106f, 3.6f, 3.6f);
                    }
                }
                finally { g.Restore(state); }
            }
        }

        /// <summary>Draws the product mark (a padlock on a white folder) from the embedded PNG.</summary>
        public static void DrawBrandMark(Graphics g, RectangleF rect)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            Bitmap mark = GetBrandMark();
            if (mark == null)
            {
                FillRounded(g, rect, rect.Width * 0.24f, Primary);
                DrawLock(g, new RectangleF(rect.X + rect.Width * 0.22f, rect.Y + rect.Height * 0.22f,
                    rect.Width * 0.56f, rect.Height * 0.60f), Color.White);
                return;
            }
            GraphicsState state = g.Save();
            try
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(mark, rect);
            }
            finally { g.Restore(state); }
        }

        private static Bitmap GetBrandMark()
        {
            if (_brandLoaded) return _brandMark;
            lock (BrandLock)
            {
                if (!_brandLoaded)
                {
                    try
                    {
                        using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("FolderLock.Resources.BrandMark.png"))
                        {
                            if (stream != null)
                            {
                                using (Image img = Image.FromStream(stream))
                                {
                                    _brandMark = new Bitmap(img);
                                }
                            }
                        }
                    }
                    catch { _brandMark = null; }
                    _brandLoaded = true;
                }
            }
            return _brandMark;
        }

        /// <summary>Vector padlock glyph used throughout the interface.</summary>
        public static void DrawLock(Graphics g, RectangleF r, Color color)
        {
            DrawLock(g, r, color, Color.Transparent);
        }

        public static void DrawLock(Graphics g, RectangleF r, Color color, Color holeColor)
        {
            float w = r.Width, h = r.Height;
            float x = r.X, y = r.Y;
            float stroke = Math.Max(1.6f, w * 0.105f);
            using (Pen pen = new Pen(color, stroke))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                float shackleW = w * 0.50f;
                float shackleH = h * 0.56f;
                float sx = x + (w - shackleW) / 2f;
                float sy = y + h * 0.04f;
                g.DrawArc(pen, sx, sy, shackleW, shackleH, 180f, 180f);
                g.DrawLine(pen, sx, sy + shackleH / 2f, sx, sy + shackleH * 0.82f);
                g.DrawLine(pen, sx + shackleW, sy + shackleH / 2f, sx + shackleW, sy + shackleH * 0.82f);
            }
            RectangleF body = new RectangleF(x + w * 0.12f, y + h * 0.43f, w * 0.76f, h * 0.50f);
            FillRounded(g, body, w * 0.14f, color);
            if (holeColor.A > 0)
            {
                float kr = Math.Max(0.8f, w * 0.075f);
                using (SolidBrush hole = new SolidBrush(holeColor))
                {
                    g.FillEllipse(hole, x + w * 0.5f - kr, y + h * 0.63f - kr, kr * 2f, kr * 2f);
                }
                FillRounded(g, new RectangleF(x + w * 0.5f - w * 0.035f, y + h * 0.65f, w * 0.07f, h * 0.17f),
                    w * 0.032f, holeColor);
            }
        }

        public static Color StatusColor(Core.VaultStatus status)
        {
            switch (status)
            {
                case Core.VaultStatus.Locked: return Primary;
                case Core.VaultStatus.Unlocked: return Success;
                case Core.VaultStatus.Unclean: return Warning;
                default: return Muted;
            }
        }

        public static Color StatusSoftColor(Core.VaultStatus status)
        {
            switch (status)
            {
                case Core.VaultStatus.Locked: return PrimarySoft;
                case Core.VaultStatus.Unlocked: return SuccessSoft;
                case Core.VaultStatus.Unclean: return WarningSoft;
                default: return GraySoft;
            }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool DestroyIcon(IntPtr handle);

        public static Icon CreateAppIcon()
        {
            return LoadEmbeddedIcon(32);
        }

        public static Icon CreateTrayIcon()
        {
            Size small = SystemInformation.SmallIconSize;
            int edge = Math.Max(16, Math.Min(64, Math.Max(small.Width, small.Height)));
            return LoadEmbeddedIcon(edge);
        }

        private static Icon LoadEmbeddedIcon(int edge)
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("FolderLock.Resources.FolderLock.ico"))
                {
                    if (stream != null) return new Icon(stream, edge, edge);
                }
            }
            catch { }
            return CreateFallbackIcon(edge);
        }

        private static Icon CreateFallbackIcon(int edge)
        {
            int size = Math.Max(16, Math.Min(256, edge));
            using (Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                using (LinearGradientBrush brush = new LinearGradientBrush(new Rectangle(0, 0, size, size),
                    Color.FromArgb(65, 89, 247), Color.FromArgb(160, 58, 238), 60f))
                using (GraphicsPath path = RoundRect(new RectangleF(1, 1, size - 2, size - 2), size * 0.24f))
                {
                    g.FillPath(brush, path);
                }
                DrawLock(g, new RectangleF(size * 0.25f, size * 0.22f, size * 0.50f, size * 0.58f), Color.White);
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon temp = Icon.FromHandle(h))
                    {
                        return (Icon)temp.Clone();
                    }
                }
                finally { DestroyIcon(h); }
            }
        }
    }

    /// <summary>Owner-drawn rounded button with gradient, hover and pressed feedback.</summary>
    public sealed class FlatButton : Button
    {
        public int Radius = 11;
        public Color HoverFill;
        public Color PressFill;
        public Color NormalBorder = Color.Transparent;
        public Color HoverBorder = Color.Transparent;
        public Color GradientEnd = Color.Empty;
        public Color HoverGradientEnd = Color.Empty;
        public Color PressGradientEnd = Color.Empty;
        private bool _hover;
        private bool _press;

        public FlatButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Font = Theme.Font(9.5f, FontStyle.Bold);
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        public static FlatButton PrimaryButton(string text)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.BackColor = Theme.Primary;
            b.ForeColor = Color.White;
            b.HoverFill = Theme.PrimaryDark;
            b.PressFill = Color.FromArgb(53, 48, 176);
            b.NormalBorder = Color.Transparent;
            b.HoverBorder = Color.Transparent;
            b.GradientEnd = Theme.PrimaryLight;
            b.HoverGradientEnd = Color.FromArgb(112, 82, 238);
            b.PressGradientEnd = Color.FromArgb(85, 62, 207);
            return b;
        }

        public static FlatButton SecondaryButton(string text)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.BackColor = Color.White;
            b.ForeColor = Theme.Text;
            b.HoverFill = Theme.Soft;
            b.PressFill = Theme.GraySoft;
            b.NormalBorder = Theme.Border;
            b.HoverBorder = Color.FromArgb(204, 210, 234);
            return b;
        }

        public static FlatButton SoftButton(string text)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.BackColor = Theme.PrimarySoft;
            b.ForeColor = Theme.PrimaryDark;
            b.HoverFill = Color.FromArgb(227, 231, 255);
            b.PressFill = Color.FromArgb(216, 221, 255);
            b.NormalBorder = Color.FromArgb(218, 224, 255);
            b.HoverBorder = Color.FromArgb(190, 199, 250);
            return b;
        }

        public static FlatButton DangerSecondaryButton(string text)
        {
            FlatButton b = SecondaryButton(text);
            b.ForeColor = Theme.Danger;
            b.HoverFill = Theme.DangerSoft;
            b.PressFill = Color.FromArgb(255, 228, 233);
            b.HoverBorder = Color.FromArgb(247, 202, 211);
            return b;
        }

        /// <summary>
        /// Scale the button to the current font/DPI so its full caption is painted.
        /// The button uses point-sized text: on high-DPI displays the glyphs grow even
        /// when a caller supplied a fixed 96-DPI pixel width. Never shrink below minimumWidth.
        /// </summary>
        public int FitWidth(int minimumWidth)
        {
            int needed = minimumWidth;
            if (!string.IsNullOrEmpty(Text))
            {
                Size measured = TextRenderer.MeasureText(Text, Font, new Size(int.MaxValue, int.MaxValue),
                    TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
                needed = Math.Max(needed, measured.Width + 16);
            }
            if (Width != needed) Width = needed;
            return needed;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _press = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs mevent) { _press = true; Invalidate(); base.OnMouseDown(mevent); }
        protected override void OnMouseUp(MouseEventArgs mevent) { _press = false; Invalidate(); base.OnMouseUp(mevent); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent != null ? Parent.BackColor : Theme.Bg);
            Color fill, end, border, fore;
            if (!Enabled)
            {
                fill = Color.FromArgb(222, 225, 240);
                end = Color.Empty;
                border = fill;
                fore = Color.FromArgb(132, 139, 170);
            }
            else
            {
                fill = _press ? PressFill : (_hover ? HoverFill : BackColor);
                end = _press ? PressGradientEnd : (_hover ? HoverGradientEnd : GradientEnd);
                border = _hover ? HoverBorder : NormalBorder;
                fore = ForeColor;
            }
            RectangleF rect = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1.5f), Math.Max(1f, Height - 1.5f));
            if (end != Color.Empty)
            {
                using (GraphicsPath path = Theme.RoundRect(rect, Radius))
                {
                    using (LinearGradientBrush brush = new LinearGradientBrush(new RectangleF(0f, 0f, Width, Height), fill, end, 0f))
                    {
                        g.FillPath(brush, path);
                    }
                    if (border.A > 0)
                    {
                        using (Pen pen = new Pen(border, 1f)) g.DrawPath(pen, path);
                    }
                }
            }
            else
            {
                Theme.DrawRounded(g, rect, Radius, fill, border, 1f);
            }
            TextRenderer.DrawText(g, Text, Font, new Rectangle(4, 0, Width - 8, Height), fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            if (Focused && ShowFocusCues && Enabled)
            {
                RectangleF focus = new RectangleF(3f, 3f, Width - 7f, Height - 7f);
                Color ringColor = ForeColor == Color.White ? Color.FromArgb(190, Color.White) : Color.FromArgb(140, Theme.Primary);
                using (Pen pen = new Pen(ringColor, 1f))
                using (GraphicsPath path = Theme.RoundRect(focus, Math.Max(1, Radius - 3)))
                {
                    pen.DashStyle = DashStyle.Dot;
                    g.DrawPath(pen, path);
                }
            }
        }
    }

    /// <summary>Gradient dialog header with the product mark and title.</summary>
    public sealed class DialogHeader : Panel
    {
        public string Title = "";

        public DialogHeader()
        {
            Dock = DockStyle.Top;
            Height = 84;
            BackColor = Color.White;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.DrawHeaderBackdrop(g, ClientRectangle, 22f, Color.White);
            int mark = 40;
            int my = (Height - mark) / 2;
            Theme.DrawBrandMark(g, new RectangleF(24f, my, mark, mark));
            using (Font f = Theme.Font(14f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, Title, f, new Rectangle(76, 0, Width - 196, Height), Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
            using (Font small = Theme.Font(7.5f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, "FOLDERLOCK", small, new Rectangle(0, 0, Width - 24, Height),
                    Color.FromArgb(170, 255, 255, 255),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
        }
    }
}
