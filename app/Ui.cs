// Custom-drawn controls for the settings window: theme colours, toggle switch, slider, rounded card, app icon.
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

static class Theme
{
    // MM_THEME=light/dark overrides the Windows setting (dev aid, for --shot pictures of both themes).
    public static readonly bool Dark = Environment.GetEnvironmentVariable("MM_THEME") is string mt ? mt == "dark" : Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")?.GetValue("AppsUseLightTheme") is 0;
    static Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
    // Light values from the design canvas (Mouse & Keyboard app redesign); dark values made to match.
    public static Color Bg => Dark ? C(0x1C1C1E) : C(0xF6F7F9);       // page behind the cards
    public static Color Side => Dark ? C(0x232325) : Color.White;       // sidebar
    public static Color Card => Dark ? C(0x2C2C2E) : Color.White;
    public static Color Border => Dark ? C(0x3A3A3C) : C(0xE1E3EA);     // card and sidebar edges
    public static Color Text => Dark ? C(0xF5F5F7) : C(0x1B1D24);
    public static Color Sub => Dark ? C(0x98989F) : C(0x5D6271);
    public static Color Sep => Dark ? C(0x3A3A3C) : C(0xEEF0F4);
    public static Color Track => Dark ? C(0x636366) : C(0xC3C7D1);      // switch off, slider rail
    public static Color Accent => Dark ? C(0x4D8DFF) : C(0x2F6FE4);
    public static Color AccentText => Dark ? C(0x9CC0FF) : C(0x1F55C0);
    public static Color NavOn => Dark ? C(0x1A2A45) : C(0xEAF1FD);
    public static Color Hover => Dark ? C(0x3A3A3C) : C(0xF0F2F6);
    public static Color Green => Dark ? C(0x30D158) : C(0x1F7A45);      // "in use" text and dot
    public static Color Badge => Dark ? C(0x3A3A3C) : C(0xF0F2F6);      // chips
    public static Color IconBg => Dark ? C(0x1A2A45) : C(0xEEF2FB);
    public static Color Button => Dark ? C(0x48484A) : C(0xD5D8E0);     // button border

    public static Color Blend(Color a, Color b, float t) =>
        Color.FromArgb((int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    public static GraphicsPath Round(RectangleF r, float rad)
    {
        var p = new GraphicsPath();
        float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int v, int size);
    public static void DarkTitleBar(IntPtr hwnd) { int on = Dark ? 1 : 0; DwmSetWindowAttribute(hwnd, 20, ref on, 4); }

    /// A small mouse glyph, drawn once, for the window and the tray.
    /// The app icon, built from app.ico (made by `--icon`); the tray asks for the small size so it stays sharp.
    public static Icon AppIcon(Size? size = null)
    {
        using var s = typeof(Theme).Assembly.GetManifestResourceStream("app.ico")!;
        return size is Size z ? new Icon(s, z) : new Icon(s);
    }
}

/// Line icons for the sidebar, drawn on a 24-unit grid like the mockup's SVGs.
static class Glyphs
{
    public static void Draw(Graphics g, string kind, RectangleF r, Color c)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(r.X, r.Y); g.ScaleTransform(r.Width / 24f, r.Height / 24f);
        using var pen = new Pen(c, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(c);
        PointF P(float x, float y) => new(x, y);
        switch (kind)
        {
            case "home": g.DrawPolygon(pen, new[] { P(4, 11), P(12, 4), P(20, 11), P(20, 20), P(15, 20), P(15, 14), P(9, 14), P(9, 20), P(4, 20) }); break;
            case "mouse": using (var p = Theme.Round(new RectangleF(7, 3, 10, 18), 5)) g.DrawPath(pen, p); g.DrawLine(pen, 12, 7, 12, 10); break;
            case "remap":
                using (var p = Theme.Round(new RectangleF(3, 7, 18, 11), 2)) g.DrawPath(pen, p);
                foreach (var x in new[] { 7f, 11, 15 }) g.FillEllipse(fill, x - 1, 10, 2, 2);
                g.DrawLine(pen, 8, 14.5f, 16, 14.5f); break;
            case "keytest": g.DrawLines(pen, new[] { P(5, 12), P(9, 16), P(19, 6) }); break;
            case "settings":
                g.DrawEllipse(pen, 9, 9, 6, 6);
                for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; g.DrawLine(pen, (float)(12 + 6 * Math.Cos(a)), (float)(12 + 6 * Math.Sin(a)), (float)(12 + 9 * Math.Cos(a)), (float)(12 + 9 * Math.Sin(a))); }
                break;
            case "cup":
                using (var p = new GraphicsPath())
                {
                    p.AddLine(4, 9, 16, 9); p.AddLine(16, 9, 16, 14); p.AddArc(6, 9, 10, 10, 0, 90); p.AddArc(4, 9, 10, 10, 90, 90); p.CloseFigure();
                    g.DrawPath(pen, p);
                }
                g.DrawArc(pen, 14.5f, 10, 5, 5, -90, 180);
                g.DrawBezier(pen, 8, 3, 7, 4.5f, 9, 4.5f, 8, 6); g.DrawBezier(pen, 12, 3, 11, 4.5f, 13, 4.5f, 12, 6); break;
        }
        g.Restore(state);
    }
}

/// App icon (design A, picked 2026-12-06): blue tile, a ⌘ keycap, a white Magic Mouse in front. Drawn on a 64-unit grid.
static class AppIconFile
{
    public static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
    static Color C(int rgb, int a = 255) => Color.FromArgb(a, Color.FromArgb(rgb));

    public static Bitmap Draw(int px)
    {
        var bmp = new Bitmap(px, px, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.Clear(Color.Transparent);
        g.SmoothingMode = SmoothingMode.AntiAlias; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        g.ScaleTransform(px / 64f, px / 64f);
        var tile = new RectangleF(2, 2, 60, 60);
        using (var p = Theme.Round(tile, 14)) using (var b = new LinearGradientBrush(tile, C(0x5AC8FA), C(0x0A63E8), 90f)) g.FillPath(b, p);
        using (var p = Theme.Round(new RectangleF(9, 16, 30, 30), 6)) using (var b = new SolidBrush(Color.FromArgb(72, 255, 255, 255))) g.FillPath(b, p);
        if (px >= 24) // the ⌘ is a blur below that: the keycap alone reads as a key
        {
            using var f = new Font("Segoe UI Symbol", 17f, GraphicsUnit.Pixel);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString("⌘", f, Brushes.White, new RectangleF(9, 16, 30, 30), sf);
        }
        var mouse = new RectangleF(31, 14, 22, 38);
        using (var p = Theme.Round(mouse, 11))
        {
            using var b = new LinearGradientBrush(mouse, Color.White, Color.White, LinearGradientMode.Horizontal)
            { InterpolationColors = new ColorBlend { Colors = new[] { C(0xD3D6DC), C(0xFBFBFD), C(0xFBFBFD), C(0xCDD0D7) }, Positions = new[] { 0f, 0.25f, 0.75f, 1f } } };
            g.FillPath(b, p);
            using var edge = new Pen(C(0x0A4FB8, 64), 1f);
            g.DrawPath(edge, p);
        }
        return bmp;
    }

    /// Writes a multi-size .ico: PNG for 256 px, 32-bit bitmaps (with a mask) for the rest, as Windows expects.
    public static void Write(string path)
    {
        var images = Sizes.Select(px =>
        {
            using var bmp = Draw(px);
            using var ms = new MemoryStream();
            if (px >= 256) { bmp.Save(ms, System.Drawing.Imaging.ImageFormat.Png); return ms.ToArray(); } // Windows reads 256 px as PNG
            var w = new BinaryWriter(ms);
            int mask = (px + 31) / 32 * 4 * px; // 1-bit AND mask, rows padded to 4 bytes; all zero (alpha does the work)
            w.Write(40); w.Write(px); w.Write(px * 2); w.Write((short)1); w.Write((short)32); w.Write(0); w.Write(px * px * 4 + mask); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = px - 1; y >= 0; y--) for (int x = 0; x < px; x++) { var c = bmp.GetPixel(x, y); w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A); }
            w.Write(new byte[mask]);
            return ms.ToArray();
        }).ToList();
        using var o = new BinaryWriter(File.Create(path));
        o.Write((short)0); o.Write((short)1); o.Write((short)images.Count);
        int offset = 6 + 16 * images.Count;
        for (int i = 0; i < images.Count; i++)
        {
            int px = Sizes[i];
            o.Write((byte)(px >= 256 ? 0 : px)); o.Write((byte)(px >= 256 ? 0 : px)); o.Write((byte)0); o.Write((byte)0);
            o.Write((short)1); o.Write((short)32); o.Write(images[i].Length); o.Write(offset);
            offset += images[i].Length;
        }
        foreach (var img in images) o.Write(img);
    }
}

/// Rounded card with a thin border that holds a group of rows.
sealed class Card : Panel
{
    public Card() { DoubleBuffered = true; BackColor = Theme.Bg; }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Bg);
        using var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), 12 * DeviceDpi / 96f);
        using var b = new SolidBrush(Theme.Card);
        e.Graphics.FillPath(b, p);
        using var pen = new Pen(Theme.Border);
        e.Graphics.DrawPath(pen, p);
    }
}

/// Small rounded label, e.g. "Scroll 75%".
sealed class Chip : Control
{
    public Chip(string text) { Text = text; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
    public Size Natural => new(TextRenderer.MeasureText(Text, Font).Width + (int)(20 * DeviceDpi / 96f), (int)(28 * DeviceDpi / 96f));
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(BackColor);
        using var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), 6 * DeviceDpi / 96f);
        using var b = new SolidBrush(Theme.Badge);
        e.Graphics.FillPath(b, p);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, ForeColor, Theme.Badge, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
    }
}

/// Thin progress bar (battery).
sealed class Bar : Control
{
    float v;
    public float Value { get => v; set { v = Math.Clamp(value, 0, 1); Invalidate(); } }
    public Bar() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(BackColor);
        using (var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f))
        using (var b = new SolidBrush(Theme.Sep)) e.Graphics.FillPath(b, p);
        if (v > 0)
            using (var p = Theme.Round(new RectangleF(0, 0, Math.Max(Height, (Width - 1) * v), Height - 1), Height / 2f))
            using (var b = new SolidBrush(Theme.Accent)) e.Graphics.FillPath(b, p);
    }
}

/// Mouse or keyboard glyph on a tinted rounded square, as on the design's Home cards.
sealed class DeviceIcon : Control
{
    readonly bool keyboard;
    public DeviceIcon(bool keyboard) { this.keyboard = keyboard; SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true); AccessibleRole = AccessibleRole.Graphic; AccessibleName = keyboard ? "Keyboard" : "Mouse"; }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        float s = Width / 64f;
        using (var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), 14 * s))
        using (var b = new SolidBrush(Theme.IconBg)) g.FillPath(b, p);
        using var pen = new Pen(Theme.Accent, 2.2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        if (keyboard)
        {
            using var body = Theme.Round(new RectangleF(15 * s, 23 * s, 34 * s, 20 * s), 3 * s);
            g.DrawPath(pen, body);
            for (int i = 0; i < 4; i++) g.DrawLine(pen, (21 + i * 7) * s, 30 * s, (21.3f + i * 7) * s, 30 * s);
            g.DrawLine(pen, 23 * s, 37 * s, 41 * s, 37 * s);
        }
        else
        {
            using var body = Theme.Round(new RectangleF(24 * s, 15 * s, 16 * s, 34 * s), 8 * s);
            g.DrawPath(pen, body);
            g.DrawLine(pen, 32 * s, 21 * s, 32 * s, 26 * s);
        }
    }
}

/// Drawn picture of the Magic Mouse or Magic Keyboard (top view) on a soft spotlight.
/// Painted at real size so it stays sharp at any DPI; the devices keep their own white/silver colours in both themes.
sealed class DeviceArt : Control
{
    readonly bool keyboard;
    public bool Spot { get; init; } = true;
    public DeviceArt(bool keyboard)
    {
        this.keyboard = keyboard;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.Graphic; AccessibleName = keyboard ? "Magic Keyboard picture" : "Magic Mouse picture";
        TabStop = false;
    }
    static Color C(int rgb, int a = 255) => Color.FromArgb(a, Color.FromArgb(rgb));

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        if (Spot && Width > 0 && Height > 0)
        {
            // the ellipse fits inside the control, so its edge is exactly the card colour: no visible box
            using var ell = new GraphicsPath(); ell.AddEllipse(0, 0, Width - 1, Height - 1);
            using var pb = new PathGradientBrush(ell) { CenterColor = Theme.Dark ? Theme.Blend(BackColor, Color.White, 0.09f) : C(0xEDF0F5), SurroundColors = new[] { BackColor } };
            g.FillPath(pb, ell);
        }
        if (keyboard) Keyboard(g); else Mouse(g);
    }

    static void Shadow(Graphics g, RectangleF r, float rad)
    {
        // a soft shadow: a stack of faint, growing shapes below the device
        float step = r.Height * 0.012f + 0.5f;
        for (int i = 8; i >= 1; i--)
        {
            var s = RectangleF.Inflate(r, i * step, i * step); s.Offset(0, r.Height * 0.04f + i * step * 0.6f);
            using var p = Theme.Round(s, rad + i * step);
            using var b = new SolidBrush(Color.FromArgb(Theme.Dark ? 16 : 9, 0, 0, 0));
            g.FillPath(b, p);
        }
    }

    void Mouse(Graphics g)
    {
        float h = Math.Min(Height * 0.72f, Width * 0.8f * 1.8f), w = h / 1.8f;
        var r = new RectangleF((Width - w) / 2, (Height - h) / 2 - Height * 0.04f, w, h); // a little high: room for the shadow
        Shadow(g, r, w / 2);
        using var body = Theme.Round(r, w / 2);
        using (var side = new LinearGradientBrush(r, Color.White, Color.White, LinearGradientMode.Horizontal))
        {
            side.InterpolationColors = new ColorBlend { Colors = new[] { C(0xCFD2D8), C(0xF7F8FA), C(0xFDFDFE), C(0xF7F8FA), C(0xCACDD4) }, Positions = new[] { 0f, 0.22f, 0.5f, 0.78f, 1f } };
            g.FillPath(side, body);
        }
        using (var shade = new LinearGradientBrush(r, Color.FromArgb(0, 0, 0, 0), Color.FromArgb(28, 0, 0, 0), LinearGradientMode.Vertical)) g.FillPath(shade, body);
        using (var hl = new GraphicsPath())
        {
            var hr = new RectangleF(r.X + w * 0.22f, r.Y + h * 0.08f, w * 0.56f, h * 0.42f);
            hl.AddEllipse(hr);
            using var hb = new PathGradientBrush(hl) { CenterColor = Color.FromArgb(150, 255, 255, 255), SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) } };
            g.FillPath(hb, hl);
        }
        using var edge = new Pen(C(0xB9BDC5), Math.Max(1f, w / 90f));
        g.DrawPath(edge, body);
    }

    // Rows in key units (15 wide): function row is short, then the five full rows; 0 = split arrow key (up over down).
    static readonly float[][] Rows =
    {
        new[] { 1.5f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5f },
        new[] { 1f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2 },
        new[] { 1.5f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1.5f },
        new[] { 1.75f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.25f },
        new[] { 2.25f, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 2.75f },
        new[] { 1f, 1, 1, 1.25f, 5.5f, 1.25f, 1, 1, 0, 1 },
    };

    void Keyboard(Graphics g)
    {
        const float pad = 0.45f, rowsH = 0.55f + 5;
        float u = Math.Min(Width * 0.86f / (15 + 2 * pad), Height * 0.8f / (rowsH + 2 * pad));
        float bw = (15 + 2 * pad) * u, bh = (rowsH + 2 * pad) * u;
        var r = new RectangleF((Width - bw) / 2, (Height - bh) / 2 - Height * 0.03f, bw, bh);
        Shadow(g, r, u * 0.6f);
        using var body = Theme.Round(r, u * 0.6f);
        using (var fill = new LinearGradientBrush(r, C(0xF2F3F5), C(0xD6D9DE), LinearGradientMode.Vertical)) g.FillPath(fill, body);
        using (var edge = new Pen(C(0xB4B8C0), Math.Max(1f, u / 30f))) g.DrawPath(edge, body);

        float gap = u * 0.13f, y = r.Y + pad * u;
        using var key = new SolidBrush(C(0xFDFDFE));
        using var keyEdge = new Pen(C(0xC5C8CF), Math.Max(1f, u / 40f));
        using var keyShade = new SolidBrush(Color.FromArgb(40, 0, 0, 0));
        void Key(float x, float top, float kw, float kh)
        {
            var k = new RectangleF(x + gap / 2, top + gap / 2, kw - gap, kh - gap);
            if (k.Width <= 0 || k.Height <= 0) return;
            var sh = k; sh.Offset(0, u * 0.05f);
            using (var sp = Theme.Round(sh, u * 0.12f)) g.FillPath(keyShade, sp);
            using var kp = Theme.Round(k, u * 0.12f);
            g.FillPath(key, kp); g.DrawPath(keyEdge, kp);
        }
        for (int row = 0; row < Rows.Length; row++)
        {
            float rh = (row == 0 ? 0.55f : 1f) * u, x = r.X + pad * u;
            foreach (var kw in Rows[row])
            {
                if (kw == 0) { Key(x, y, u, rh / 2); Key(x, y + rh / 2, u, rh / 2); x += u; } // up/down arrows share one slot
                else if (row == 5 && kw == 1 && x > r.X + 12 * u) { Key(x, y + rh / 2, u * kw, rh / 2); x += u * kw; } // left/right arrows are half height
                else { Key(x, y, u * kw, rh); x += u * kw; }
            }
            y += rh;
        }
    }
}

/// Thin line between rows inside a card.
sealed class Separator : Control
{
    public Separator() { BackColor = Theme.Sep; Height = 1; TabStop = false; }
}

/// iOS-style switch with a short slide animation.
sealed class Toggle : Control
{
    bool on; float pos;
    readonly System.Windows.Forms.Timer anim = new() { Interval = 15 };
    public event EventHandler? CheckedChanged;

    public Toggle(bool value, string name)
    {
        on = value; pos = value ? 1 : 0;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand; TabStop = true; AccessibleName = name; AccessibleRole = AccessibleRole.CheckButton;
        anim.Tick += (_, _) =>
        {
            float target = on ? 1 : 0;
            pos += (target - pos) * 0.35f;
            if (Math.Abs(target - pos) < 0.02f) { pos = target; anim.Stop(); }
            Invalidate();
        };
    }

    public bool Checked
    {
        get => on;
        set
        {
            if (on == value) return;
            on = value; anim.Start();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
            AccessibilityNotifyClients(AccessibleEvents.StateChange, -1);
        }
    }

    protected override void OnClick(EventArgs e) { Focus(); Checked = !Checked; base.OnClick(e); }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Space or Keys.Enter) { Checked = !Checked; e.Handled = true; }
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        var r = new RectangleF(1, 1, Width - 3, Height - 3);
        using (var track = Theme.Round(r, r.Height / 2))
        using (var b = new SolidBrush(Theme.Blend(Theme.Track, Theme.Accent, pos)))
            g.FillPath(b, track);
        float d = r.Height - 4, x = r.X + 2 + pos * (r.Width - 4 - d);
        using (var shadow = new SolidBrush(Color.FromArgb(45, 0, 0, 0))) g.FillEllipse(shadow, x, r.Y + 3, d, d);
        g.FillEllipse(Brushes.White, x, r.Y + 2, d, d);
        if (Focused && ShowFocusCues)
        {
            using var ring = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), Height / 2f);
            using var pen = new Pen(Theme.Accent, 1.5f);
            g.DrawPath(pen, ring);
        }
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new Acc(this);
    sealed class Acc(Toggle t) : ControlAccessibleObject(t)
    {
        public override AccessibleStates State => base.State | (t.Checked ? AccessibleStates.Checked : 0);
        public override string DefaultAction => "Toggle";
        public override void DoDefaultAction() => t.Checked = !t.Checked;
    }
}

/// Flat slider: accent-filled track and a white knob. Arrow keys, Page Up/Down, Home/End work.
sealed class Slider : Control
{
    readonly int min, max, step; int v;
    public event EventHandler? ValueChanged;
    public Func<int, string> Format = v => v.ToString();

    public Slider(int min, int max, int step, int value, string name)
    {
        this.min = min; this.max = max; this.step = step; v = Math.Clamp(value, min, max);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand; TabStop = true; AccessibleName = name; AccessibleRole = AccessibleRole.Slider;
    }

    public int Value
    {
        get => v;
        set
        {
            value = Math.Clamp(min + (int)Math.Round((value - min) / (double)step) * step, min, max);
            if (v == value) return;
            v = value; Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
            AccessibilityNotifyClients(AccessibleEvents.ValueChange, -1);
        }
    }

    float Knob => Height * 0.7f;
    float Left0 => Knob / 2 + 1;
    float Span => Width - Knob - 2;

    void SetFromX(int x) => Value = min + (int)Math.Round((x - Left0) / Span * (max - min));
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); if (e.Button == MouseButtons.Left) SetFromX(e.X); base.OnMouseDown(e); }
    protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) SetFromX(e.X); base.OnMouseMove(e); }
    protected override bool IsInputKey(Keys k) => k is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(k);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int big = Math.Max(step, (max - min) / 10);
        switch (e.KeyCode)
        {
            case Keys.Left or Keys.Down: Value = v - step; break;
            case Keys.Right or Keys.Up: Value = v + step; break;
            case Keys.PageDown: Value = v - big; break;
            case Keys.PageUp: Value = v + big; break;
            case Keys.Home: Value = min; break;
            case Keys.End: Value = max; break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(BackColor);
        float th = Math.Max(4, Height * 0.16f), cy = Height / 2f;
        float kx = Left0 + (v - min) / (float)(max - min) * Span;
        using (var track = Theme.Round(new RectangleF(Left0, cy - th / 2, Span, th), th / 2))
        using (var b = new SolidBrush(Theme.Track)) g.FillPath(b, track);
        if (kx > Left0)
            using (var fill = Theme.Round(new RectangleF(Left0, cy - th / 2, kx - Left0, th), th / 2))
            using (var b = new SolidBrush(Theme.Accent)) g.FillPath(b, fill);
        float d = Knob;
        using (var shadow = new SolidBrush(Color.FromArgb(50, 0, 0, 0))) g.FillEllipse(shadow, kx - d / 2, cy - d / 2 + 1.5f, d, d);
        g.FillEllipse(Brushes.White, kx - d / 2, cy - d / 2, d, d);
        using (var edge = new Pen(Focused && ShowFocusCues ? Theme.Accent : Color.FromArgb(40, 0, 0, 0), Focused && ShowFocusCues ? 2f : 1f))
            g.DrawEllipse(edge, kx - d / 2, cy - d / 2, d, d);
    }

    protected override AccessibleObject CreateAccessibilityInstance() => new Acc(this);
    sealed class Acc(Slider s) : ControlAccessibleObject(s)
    {
        public override string? Value { get => s.Format(s.v); set { } }
    }
}

/// "Buy me a coffee" in the sidebar: a warm outlined button with a cup icon (sidebar design A).
sealed class CoffeeButton : Control
{
    bool hover;
    static Color Warm => Theme.Dark ? Color.FromArgb(0xF3, 0xB8, 0x66) : Color.FromArgb(0x8A, 0x4F, 0x00);
    static Color Edge => Theme.Dark ? Color.FromArgb(0xC9, 0x89, 0x3A) : Color.FromArgb(0xB8, 0x74, 0x1A);
    public CoffeeButton()
    {
        Text = "Buy me a coffee"; AccessibleName = "Buy me a coffee (opens a web page)"; AccessibleRole = AccessibleRole.PushButton;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true; Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Enter or Keys.Space) { OnClick(e); e.Handled = true; } base.OnKeyDown(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Side);
        float s = DeviceDpi / 96f;
        using (var p = Theme.Round(new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), 8 * s))
        {
            if (hover) using (var b = new SolidBrush(Color.FromArgb(28, Edge))) g.FillPath(b, p);
            using var pen = new Pen(Focused && ShowFocusCues ? Theme.Accent : Edge, (Focused && ShowFocusCues ? 2f : 1f) * s);
            g.DrawPath(pen, p);
        }
        var f = Fonts.RowB;
        int tw = TextRenderer.MeasureText(g, Text, f).Width, iw = (int)(18 * s), gap = (int)(6 * s);
        int x = (Width - iw - gap - tw) / 2;
        Glyphs.Draw(g, "cup", new RectangleF(x, (Height - iw) / 2f, iw, iw), Warm);
        TextRenderer.DrawText(g, Text, f, new Rectangle(x + iw + gap, 0, tw + 4, Height), Warm, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
}

/// The app's button: a rounded, softly filled pill instead of the square WinForms box.
/// Primary = solid accent (main action); Selected = chosen option in a group; Quiet = no fill until hovered (× and menu rows).
sealed class PillButton : Button
{
    bool hover, down, selected;
    public bool Primary { get; init; }
    public bool Quiet { get; init; }
    public bool Selected { get => selected; set { selected = value; AccessibleDescription = value ? "selected" : null; Invalidate(); } }

    public PillButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; UseVisualStyleBackColor = false; UseMnemonic = false; Cursor = Cursors.Hand;
        ForeColor = Theme.Text;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent is Card ? Theme.Card : Parent?.BackColor ?? Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using var path = Theme.Round(r, Math.Min(8 * s, r.Height / 2));

        Color fill, text;
        if (!Enabled) { fill = Quiet ? Color.Transparent : Color.FromArgb(110, Theme.Badge); text = Color.FromArgb(120, Theme.Sub); }
        else if (Primary) { fill = down ? Theme.Blend(Theme.Accent, Color.Black, 0.12f) : hover ? Theme.Blend(Theme.Accent, Color.White, 0.12f) : Theme.Accent; text = Color.White; }
        else if (Selected) { fill = Theme.NavOn; text = Theme.AccentText; }
        else
        {
            var rest = Quiet ? Color.Transparent : Theme.Badge;
            fill = down ? Theme.Blend(Theme.Badge, Theme.Text, 0.14f) : hover ? Theme.Blend(Theme.Badge, Theme.Text, 0.07f) : rest;
            text = ForeColor;
        }
        if (fill.A > 0) using (var b = new SolidBrush(fill)) g.FillPath(b, path);
        if (Selected && Enabled) using (var p = new Pen(Color.FromArgb(110, Theme.Accent), s)) g.DrawPath(p, path);
        if (Focused && ShowFocusCues) { using var p = new Pen(Theme.Accent, 2 * s); using var ring = Theme.Round(RectangleF.Inflate(r, -s, -s), Math.Min(7 * s, r.Height / 2)); g.DrawPath(p, ring); }

        var box = new Rectangle(Padding.Left, 0, Width - Padding.Horizontal, Height);
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis
            | (TextAlign == ContentAlignment.MiddleLeft ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, Text, Font, box, text, flags);
    }
}

/// Cross-fade over the page area while a new page is built underneath, so a switch never shows half-drawn controls.
sealed class FadeLayer : Control
{
    public const int Ms = 180;
    readonly Bitmap from;
    Bitmap? to;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 15 };
    readonly Stopwatch clock = new();
    float t;

    /// Ease-out: fast at first, gentle at the end. t and the result are 0..1.
    public static float Ease(float t) { t = Math.Clamp(t, 0, 1); return 1 - (1 - t) * (1 - t); }

    public FadeLayer(Bitmap from)
    {
        this.from = from; TabStop = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        SetStyle(ControlStyles.Selectable, false);
    }

    public void Run(Bitmap after, Action done)
    {
        to = after; clock.Start();
        timer.Tick += (_, _) => { t = clock.ElapsedMilliseconds / (float)Ms; if (t >= 1) { timer.Stop(); done(); } else Invalidate(); };
        timer.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        if (to == null) { g.DrawImageUnscaled(from, 0, 0); return; }
        g.DrawImageUnscaled(to, 0, 0);
        using var ia = new System.Drawing.Imaging.ImageAttributes();
        ia.SetColorMatrix(new System.Drawing.Imaging.ColorMatrix { Matrix33 = 1 - Ease(t) });
        g.DrawImage(from, new Rectangle(0, 0, from.Width, from.Height), 0, 0, from.Width, from.Height, GraphicsUnit.Pixel, ia);
    }

    protected override void Dispose(bool disposing) { if (disposing) { timer.Dispose(); from.Dispose(); to?.Dispose(); } base.Dispose(disposing); }
}
