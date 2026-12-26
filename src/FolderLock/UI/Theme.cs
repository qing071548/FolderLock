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
        // Obsidian, brushed silver and champagne gold. Every surface is intentionally dark so
        // the metallic highlights feel like light falling on black glass rather than pastel UI.
        public static readonly Color Bg = Color.FromArgb(8, 10, 14);
        public static readonly Color Card = Color.FromArgb(20, 24, 32);
        public static readonly Color CardHigh = Color.FromArgb(29, 34, 44);
        public static readonly Color Primary = Color.FromArgb(226, 186, 107);
        public static readonly Color PrimaryDark = Color.FromArgb(184, 138, 66);
        public static readonly Color PrimaryLight = Color.FromArgb(249, 229, 174);
        public static readonly Color PrimarySoft = Color.FromArgb(44, 35, 21);
        public static readonly Color Text = Color.FromArgb(246, 242, 232);
        public static readonly Color Muted = Color.FromArgb(170, 174, 184);
        public static readonly Color MutedLight = Color.FromArgb(122, 128, 140);
        public static readonly Color Border = Color.FromArgb(45, 50, 61);
        public static readonly Color Soft = Color.FromArgb(17, 21, 28);
        public static readonly Color Danger = Color.FromArgb(235, 143, 133);
        public static readonly Color DangerSoft = Color.FromArgb(44, 22, 25);
        public static readonly Color Success = Color.FromArgb(120, 213, 176);
        public static readonly Color SuccessSoft = Color.FromArgb(18, 38, 31);
        public static readonly Color Warning = Color.FromArgb(231, 179, 91);
        public static readonly Color WarningSoft = Color.FromArgb(46, 35, 21);
        public static readonly Color GraySoft = Color.FromArgb(26, 30, 39);
        public static readonly Color ShadowSoft = Color.FromArgb(5, 7, 10);
        public static readonly Color ShadowFaint = Color.FromArgb(7, 9, 12);
        public static readonly Color InputBg = Color.FromArgb(232, 235, 241);
        public static readonly Color InputText = Color.FromArgb(23, 27, 34);
        public static readonly Color InputBorder = Color.FromArgb(162, 169, 181);
        public static readonly Color Silver = Color.FromArgb(197, 204, 216);

        private static readonly Color[] HeaderColors = new Color[]
        {
            Color.FromArgb(7, 9, 13),
            Color.FromArgb(20, 24, 32),
            Color.FromArgb(42, 41, 40),
            Color.FromArgb(83, 66, 38)
        };
        private static readonly float[] HeaderStops = new float[] { 0f, 0.40f, 0.76f, 1f };

        private static Bitmap _brandMark;
        private static bool _brandLoaded;
        private static readonly object BrandLock = new object();

        public static Font Font(float points, FontStyle style)
        {
            return new Font("Microsoft YaHei UI", points, style, GraphicsUnit.Point);
        }

        public static Size Measure(string text, Font font)
        {
            return TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }

        // Keep a caption on one line and never clip it: step the point size down only when the
        // unscaled layout cannot hold the measured text.
        public static Font FitFont(string text, float points, FontStyle style, int maxWidth, float minPoints)
        {
            float size = points;
            while (true)
            {
                Font f = Font(size, style);
                if (Measure(text, f).Width <= maxWidth || size <= minPoints) return f;
                f.Dispose();
                size -= 0.5f;
            }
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
        /// Shared obsidian / brushed-silver / champagne-gold header used by the main window
        /// and every dialog. The bottom corners are rounded; pageBackground shows through.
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
                    // Cool brushed-silver light from the left and a warm metallic key light
                    // at the top right. The dark base keeps labels crisp above both glows.
                    DrawRadialGlow(g, new RectangleF(w * 0.02f, -h * 0.90f, w * 0.66f, h * 2.0f),
                        Color.FromArgb(62, 170, 186, 207), Color.FromArgb(0, 170, 186, 207));
                    DrawRadialGlow(g, new RectangleF(w * 0.69f, -w * 0.38f, w * 0.52f, w * 0.52f),
                        Color.FromArgb(104, 231, 180, 94), Color.FromArgb(0, 231, 180, 94));
                    DrawRadialGlow(g, new RectangleF(w * 0.80f, -w * 0.22f, w * 0.26f, w * 0.26f),
                        Color.FromArgb(88, 255, 229, 168), Color.FromArgb(0, 255, 229, 168));
                    DrawRadialGlow(g, new RectangleF(w * 0.42f, -h * 0.95f, w * 0.44f, h * 1.35f),
                        Color.FromArgb(26, 224, 232, 245), Color.FromArgb(0, 224, 232, 245));

                    // Fine diagonal silver brushing: almost invisible, but gives the surface
                    // the directional sheen of brushed metal.
                    using (Pen strand = new Pen(Color.FromArgb(13, 231, 236, 246), 1f))
                    {
                        for (int i = 0; i < 7; i++)
                        {
                            float x = w * 0.12f + i * w * 0.055f;
                            g.DrawLine(strand, x, h * 1.15f, x + h * 0.92f, -h * 0.15f);
                        }
                    }

                    // Art-deco orbits: silver inner arc, champagne-gold outer arcs.
                    using (Pen ring = new Pen(Color.FromArgb(98, 235, 202, 139), 1.7f))
                    {
                        g.DrawEllipse(ring, w - 214f, -104f, 322f, 322f);
                    }
                    using (Pen ring = new Pen(Color.FromArgb(62, 235, 202, 139), 1.3f))
                    {
                        g.DrawEllipse(ring, w - 160f, -50f, 216f, 216f);
                    }
                    using (Pen ring = new Pen(Color.FromArgb(42, 215, 224, 237), 1.15f))
                    {
                        g.DrawEllipse(ring, w - 132f, -36f, 158f, 158f);
                    }
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(170, 246, 220, 160)))
                    {
                        g.FillEllipse(dot, w - 232f, 34f, 4.8f, 4.8f);
                        g.FillEllipse(dot, w - 66f, 108f, 3.6f, 3.6f);
                        g.FillEllipse(dot, w - 278f, 88f, 2.8f, 2.8f);
                    }
                    using (SolidBrush dot = new SolidBrush(Color.FromArgb(132, 216, 225, 238)))
                    {
                        g.FillEllipse(dot, w - 112f, 68f, 2.6f, 2.6f);
                        g.FillEllipse(dot, 114f, 32f, 3.2f, 3.2f);
                    }

                    // A hair-thin gold-to-silver thread along the lower edge.
                    using (LinearGradientBrush thread = new LinearGradientBrush(
                        new RectangleF(0f, Math.Max(0f, h - 3f), Math.Max(1f, w), 3f),
                        Color.Transparent, Color.Transparent, 0f))
                    {
                        ColorBlend tb = new ColorBlend();
                        tb.Colors = new Color[] { Color.FromArgb(0, 244, 219, 167), Color.FromArgb(174, 248, 226, 174), Color.FromArgb(0, 244, 219, 167) };
                        tb.Positions = new float[] { 0f, 0.56f, 1f };
                        thread.InterpolationColors = tb;
                        g.FillRectangle(thread, 0f, Math.Max(0f, h - 2f), w, 2f);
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
                    Color.FromArgb(48, 54, 66), Color.FromArgb(7, 9, 13), 55f))
                using (GraphicsPath path = RoundRect(new RectangleF(1, 1, size - 2, size - 2), size * 0.24f))
                {
                    g.FillPath(brush, path);
                }
                DrawLock(g, new RectangleF(size * 0.25f, size * 0.22f, size * 0.50f, size * 0.58f), PrimaryLight);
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
            b.BackColor = Color.FromArgb(248, 223, 159);
            b.ForeColor = Color.FromArgb(25, 18, 8);
            b.HoverFill = Color.FromArgb(255, 239, 190);
            b.PressFill = Color.FromArgb(206, 159, 84);
            b.NormalBorder = Color.FromArgb(255, 235, 190);
            b.HoverBorder = Color.FromArgb(255, 249, 223);
            b.GradientEnd = Color.FromArgb(205, 159, 88);
            b.HoverGradientEnd = Color.FromArgb(235, 191, 112);
            b.PressGradientEnd = Color.FromArgb(169, 120, 58);
            return b;
        }

        public static FlatButton SecondaryButton(string text)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.BackColor = Color.FromArgb(27, 32, 41);
            b.ForeColor = Theme.Silver;
            b.HoverFill = Color.FromArgb(40, 46, 58);
            b.PressFill = Color.FromArgb(19, 23, 30);
            b.NormalBorder = Theme.Border;
            b.HoverBorder = Theme.Primary;
            return b;
        }

        public static FlatButton SoftButton(string text)
        {
            FlatButton b = new FlatButton();
            b.Text = text;
            b.BackColor = Color.FromArgb(33, 29, 22);
            b.ForeColor = Theme.PrimaryLight;
            b.HoverFill = Color.FromArgb(47, 39, 26);
            b.PressFill = Color.FromArgb(29, 24, 16);
            b.NormalBorder = Color.FromArgb(89, 71, 41);
            b.HoverBorder = Theme.Primary;
            return b;
        }

        public static FlatButton DangerSecondaryButton(string text)
        {
            FlatButton b = SecondaryButton(text);
            b.ForeColor = Theme.Danger;
            b.HoverFill = Theme.DangerSoft;
            b.PressFill = Color.FromArgb(60, 26, 29);
            b.HoverBorder = Color.FromArgb(180, 105, 94);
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
                Size measured = Theme.Measure(Text, Font);
                needed = Math.Max(needed, measured.Width + 22);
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
                fill = Color.FromArgb(31, 35, 44);
                end = Color.Empty;
                border = Color.FromArgb(48, 53, 64);
                fore = Color.FromArgb(105, 112, 125);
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
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues && Enabled)
            {
                RectangleF focus = new RectangleF(3f, 3f, Width - 7f, Height - 7f);
                Color ringColor = Color.FromArgb(190, Theme.Primary);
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
            BackColor = Theme.Bg;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.DrawHeaderBackdrop(g, ClientRectangle, 22f, Theme.Bg);
            int mark = 40;
            int my = (Height - mark) / 2;
            Theme.DrawBrandMark(g, new RectangleF(24f, my, mark, mark));
            using (Font small = Theme.Font(7.5f, FontStyle.Bold))
            {
                Size tagSize = Theme.Measure("FOLDERLOCK", small);
                int titleMax = Math.Max(80, Width - 76 - tagSize.Width - 38);
                using (Font f = Theme.FitFont(Title ?? "", 14f, FontStyle.Bold, titleMax, 9f))
                {
                    Size ts = Theme.Measure(Title ?? "", f);
                    TextRenderer.DrawText(g, Title ?? "", f,
                        new Rectangle(76, Math.Max(0, (Height - ts.Height) / 2), ts.Width + 4, ts.Height + 2),
                        Color.FromArgb(249, 246, 239),
                        TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                }
                TextRenderer.DrawText(g, "FOLDERLOCK", small,
                    new Rectangle(Width - 24 - tagSize.Width - 2, Math.Max(0, (Height - tagSize.Height) / 2), tagSize.Width + 4, tagSize.Height + 2),
                    Color.FromArgb(232, 205, 151),
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            }
        }
    }
}
