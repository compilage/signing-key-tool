// The app's visual style: colors, fonts and a few custom-drawn controls.
// All sizes are written for 100% display scaling and converted with Ui.S().
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SigningKeyTool
{
    public static class Ui
    {
        public static readonly Color Background = Color.FromArgb(244, 246, 250);
        public static readonly Color Surface = Color.White;
        public static readonly Color Border = Color.FromArgb(221, 227, 236);
        public static readonly Color InputBorder = Color.FromArgb(176, 186, 201);
        public static readonly Color Ink = Color.FromArgb(27, 36, 54);
        public static readonly Color Muted = Color.FromArgb(91, 102, 120);
        public static readonly Color Accent = Color.FromArgb(31, 98, 190);
        public static readonly Color AccentDark = Color.FromArgb(24, 78, 153);
        public static readonly Color Sidebar = Color.FromArgb(20, 33, 61);
        public static readonly Color SidebarActive = Color.FromArgb(42, 60, 98);
        public static readonly Color SidebarInk = Color.FromArgb(205, 214, 229);
        public static readonly Color Good = Color.FromArgb(16, 124, 16);
        public static readonly Color Warning = Color.FromArgb(157, 93, 0);
        public static readonly Color Bad = Color.FromArgb(196, 43, 28);

        private static readonly float Factor = ReadScale();

        private static float ReadScale()
        {
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return g.DpiX / 96f;
        }

        public static int S(int size) { return (int)Math.Round(size * Factor); }
        public static Padding Pad(int left, int top, int right, int bottom) { return new Padding(S(left), S(top), S(right), S(bottom)); }
        public static Font Text(float size) { return new Font("Segoe UI", size); }
        public static Font Bold(float size) { return new Font("Segoe UI Semibold", size); }
        public static Font Glyph(float size) { return new Font("Segoe MDL2 Assets", size); }

        /// <summary>Mixes a color with white; 0 is white, 1 is the color itself.</summary>
        public static Color Tint(Color c, float amount)
        {
            return Color.FromArgb((int)(255 - (255 - c.R) * amount), (int)(255 - (255 - c.G) * amount), (int)(255 - (255 - c.B) * amount));
        }

        public static void FillRound(Graphics g, Rectangle r, int radius, Color fill, Color border, float borderWidth)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            r = new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1);
            int d = Math.Min(S(radius) * 2, Math.Min(r.Width, r.Height));
            using (var path = new GraphicsPath())
            using (var brush = new SolidBrush(fill))
            using (var pen = new Pen(border, borderWidth))
            {
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                g.FillPath(brush, path);
                g.DrawPath(pen, path);
            }
        }

        public static void DrawGlyph(Graphics g, string glyph, float size, Color color, Rectangle area)
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            using (Font font = Glyph(size))
            using (var brush = new SolidBrush(color))
            using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(glyph, font, brush, area, format);
        }

        /// <summary>A rounded, lightly tinted square with an icon in it.</summary>
        public static void DrawTile(Graphics g, Rectangle area, string glyph, Color color)
        {
            FillRound(g, area, 8, Tint(color, 0.12f), Tint(color, 0.12f), 1);
            DrawGlyph(g, glyph, 14, color, area);
        }
    }

    /// <summary>Icons from the "Segoe MDL2 Assets" font that ships with Windows.</summary>
    public static class Glyphs
    {
        public const string Home = "\uE80F", Key = "\uE8D7", Check = "\uE930", Lock = "\uE72E", Rename = "\uE8AC",
            Edit = "\uE70F", Folder = "\uEC50", Info = "\uE946", Warning = "\uE7BA", Error = "\uE783";
    }

    /// <summary>A white rounded panel that lays its content out in a grid.</summary>
    public class Card : TableLayoutPanel
    {
        public Card()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Ui.Surface;
            AutoSize = true;
            Dock = DockStyle.Fill;
            Padding = Ui.Pad(18, 14, 18, 14);
            Margin = Ui.Pad(0, 0, 0, 14);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent == null ? Ui.Background : Parent.BackColor);
            Ui.FillRound(e.Graphics, ClientRectangle, 8, BackColor, Ui.Border, 1);
        }
    }

    /// <summary>Shared behavior of the custom-drawn buttons. They stay real buttons for keyboard and screen readers.</summary>
    public abstract class DrawnButton : Button
    {
        protected bool Hovered { get; private set; }
        protected bool ShowsFocus { get { return Focused && ShowFocusCues; } }

        protected DrawnButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { Hovered = true; base.OnMouseEnter(e); Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { Hovered = false; base.OnMouseLeave(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            Draw(e.Graphics);
        }

        protected abstract void Draw(Graphics g);
    }

    public class FlatButton : DrawnButton
    {
        private bool primary;

        public bool Primary { get { return primary; } set { primary = value; Invalidate(); } }

        public FlatButton()
        {
            Font = Ui.Bold(9.5f);
            Size = new Size(Ui.S(132), Ui.S(32));
        }

        protected override void Draw(Graphics g)
        {
            Color fill = Primary ? (Hovered ? Ui.AccentDark : Ui.Accent) : (Hovered ? Ui.Tint(Ui.Accent, 0.08f) : Ui.Surface);
            Color ink = Primary ? Color.White : Ui.Accent;
            Color border = Primary ? fill : Ui.InputBorder;
            if (!Enabled) { fill = Ui.Background; ink = Ui.Muted; border = Ui.Border; }
            Ui.FillRound(g, ClientRectangle, 5, fill, border, 1);
            if (ShowsFocus) Ui.FillRound(g, Rectangle.Inflate(ClientRectangle, -Ui.S(3), -Ui.S(3)), 3, fill, ink, 1);
            TextRenderer.DrawText(g, Text, Font, ClientRectangle, ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix));
        }
    }

    /// <summary>One entry in the sidebar.</summary>
    public class NavButton : DrawnButton
    {
        private readonly string glyph;
        private bool selected;

        public bool Selected { get { return selected; } set { selected = value; Invalidate(); } }

        public NavButton(string glyph, string text)
        {
            this.glyph = glyph;
            Text = text;
            Font = Ui.Text(10);
            Dock = DockStyle.Top;
            Height = Ui.S(42);
        }

        protected override void Draw(Graphics g)
        {
            Color ink = Selected || Hovered ? Color.White : Ui.SidebarInk;
            var area = new Rectangle(Ui.S(10), Ui.S(2), Width - Ui.S(20), Height - Ui.S(4));
            if (Selected || Hovered || ShowsFocus)
                Ui.FillRound(g, area, 6, Selected ? Ui.SidebarActive : Ui.Sidebar, ShowsFocus ? Color.White : Ui.SidebarActive, 1);
            Ui.DrawGlyph(g, glyph, 11, ink, new Rectangle(area.X + Ui.S(6), area.Y, Ui.S(30), area.Height));
            TextRenderer.DrawText(g, Text, Font, new Rectangle(area.X + Ui.S(42), area.Y, area.Width - Ui.S(42), area.Height), ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>A large quick action on the dashboard: icon, title and one line of explanation.</summary>
    public class ActionCard : DrawnButton
    {
        private readonly string glyph;
        private readonly string description;

        public ActionCard(string glyph, string title, string description)
        {
            this.glyph = glyph;
            this.description = description;
            Text = title;
            AccessibleDescription = description;
            Font = Ui.Bold(10.5f);
            Dock = DockStyle.Fill;
            Height = Ui.S(84);
            Margin = Padding.Empty;
        }

        protected override void Draw(Graphics g)
        {
            bool active = Enabled && (Hovered || ShowsFocus);
            Color accent = Enabled ? Ui.Accent : Ui.InputBorder;
            Ui.FillRound(g, ClientRectangle, 8, Ui.Surface, active ? Ui.Accent : Ui.Border, 1);
            int tile = Ui.S(44), left = Ui.S(16), textLeft = left + tile + Ui.S(14), top = (Height - Ui.S(46)) / 2;
            Ui.DrawTile(g, new Rectangle(left, (Height - tile) / 2, tile, tile), glyph, accent);
            int width = Width - textLeft - Ui.S(12);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(textLeft, top, width, Ui.S(24)), Enabled ? Ui.Ink : Ui.Muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            using (Font small = Ui.Text(9))
                TextRenderer.DrawText(g, description, small, new Rectangle(textLeft, top + Ui.S(24), width, Ui.S(22)), Ui.Muted,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    public class GlyphTile : Control
    {
        private readonly string glyph;

        public GlyphTile(string glyph)
        {
            this.glyph = glyph;
            DoubleBuffered = true;
            Size = new Size(Ui.S(48), Ui.S(48));
            Margin = Ui.Pad(0, 0, 14, 0);
        }

        protected override void OnPaint(PaintEventArgs e) { Ui.DrawTile(e.Graphics, ClientRectangle, glyph, Ui.Accent); }
    }

    /// <summary>A small colored pill that shows a status.</summary>
    public class Badge : Label
    {
        public Badge()
        {
            DoubleBuffered = true;
            AutoSize = true;
            Font = Ui.Bold(9);
            Padding = Ui.Pad(10, 4, 10, 4);
            Anchor = AnchorStyles.Right;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            Color fill = Ui.Tint(ForeColor, 0.12f);
            Ui.FillRound(e.Graphics, ClientRectangle, 20, fill, fill, 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>Gives a text box or drop-down a rounded border that lights up while it has the focus.</summary>
    public class InputFrame : Panel
    {
        private readonly Control input;

        public InputFrame(Control input)
        {
            this.input = input;
            DoubleBuffered = true;
            ResizeRedraw = true;
            Height = Ui.S(32);
            Dock = DockStyle.Fill;
            Margin = Ui.Pad(0, 3, 0, 3);
            input.Font = Ui.Text(10);
            input.BackColor = Ui.Surface;
            var box = input as TextBox;
            if (box != null) box.BorderStyle = BorderStyle.None;
            if (box != null && box.ReadOnly) box.BackColor = Ui.Background;
            BackColor = input.BackColor;
            Controls.Add(input);
            input.Enter += delegate { Invalidate(); };
            input.Leave += delegate { Invalidate(); };
            Click += delegate { input.Focus(); };
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int side = input is ComboBox ? Ui.S(4) : Ui.S(10);
            input.SetBounds(side, (Height - input.Height) / 2, Width - 2 * side, input.Height);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Parent.BackColor);
            Ui.FillRound(e.Graphics, ClientRectangle, 5, BackColor, input.ContainsFocus ? Ui.Accent : Ui.InputBorder, 1);
        }
    }
}
