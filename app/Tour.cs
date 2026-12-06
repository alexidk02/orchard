// Guided tour (spec docs/superpowers/specs/2026-12-06-guided-tour-design.md): plays once on first show,
// again from Settings. Each step opens a page, dims a picture of the window and lights up one part.
using System.Drawing.Drawing2D;

/// Page: the page to open first (null = stay). Target: the part to light up (null = no spotlight, bubble centered).
record TourStep(string? Page, string? Target, string Title, string Text);

static class Tour
{
    public static readonly string[] Targets = { "page", "nav:mouse", "nav:remap", "nav:keytest", "nav:settings", "status", "coffee" };

    public static readonly TourStep[] Steps =
    {
        new("home", null, "Welcome to Mouse & Keyboard", "A quick tour so you know where everything is. It takes under a minute. Use Next, or the arrow keys."),
        new("home", null, "It lives in the tray", "Look for the app's icon near the clock, bottom right (it may be under the ^ arrow). Closing this window keeps the app running. Click the icon for quick switches, or to quit."),
        new("home", "page", "Home", "Your Magic Mouse and Magic Keyboard, which one is in use, and the keyboard battery. Switch between the Cards and Desk layouts at the top right."),
        new("mouse", "nav:mouse", "Magic Mouse", "Its own pointer speed, scroll speed, reverse scrolling, and Ctrl + click for a middle click. Your other mice keep their own settings."),
        new("remap", "nav:remap", "Remap keys", "Drag one key onto another to swap them, for example option and command to get the PC order. Ctrl + Alt + K turns all key changes off and on, from anywhere."),
        new("keytest", "nav:keytest", "Key test", "Press keys to check that Windows gets every one of them. There is a small typing test at the bottom too."),
        new("home", "status", "Always in view", "The keyboard battery, and whether your key changes are on. If they say Paused, press Ctrl + Alt + K."),
        new("settings", "nav:settings", "Settings", "Start with Windows, the low battery warning, and this tour again if you ever need it."),
        new(null, "coffee", "That's it!", "The app is free. If it helps you, you can buy me a coffee here. Thanks for using it!"),
    };
}

/// Covers the whole window while the tour runs; clicks never reach the app underneath.
sealed class TourOverlay : Control
{
    readonly MainForm m;
    readonly Panel bubble = new() { BackColor = Theme.Card };
    readonly Label count = new() { AutoSize = true, Font = Fonts.Small, ForeColor = Theme.Sub, BackColor = Theme.Card, UseMnemonic = false };
    readonly Label title = new() { AutoSize = true, Font = Fonts.H2, ForeColor = Theme.Text, BackColor = Theme.Card, UseMnemonic = false };
    readonly Label text = new() { AutoSize = true, Font = Fonts.Hint, ForeColor = Theme.Sub, BackColor = Theme.Card, UseMnemonic = false };
    readonly Button skip, back, next;
    Bitmap? shot;
    Rectangle? hole;
    int step;
    public int Step => step;

    int S(float v) => (int)Math.Round(v * m.DeviceDpi / 96f);

    public TourOverlay(MainForm m)
    {
        this.m = m;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        AccessibleRole = AccessibleRole.Dialog; AccessibleName = "Tour of the app";
        skip = Btn("Skip tour", false, m.EndTour);
        back = Btn("Back", false, () => Show(step - 1));
        next = Btn("Next", true, Next);
        bubble.Controls.AddRange(new Control[] { count, title, text, skip, back, next });
        Controls.Add(bubble);
    }

    Button Btn(string t, bool primary, Action click)
    {
        var b = new Button
        {
            Text = t, FlatStyle = FlatStyle.Flat, AutoSize = true, MinimumSize = new Size(S(76), S(34)), Font = Fonts.Hint, Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false, UseMnemonic = false,
            BackColor = primary ? Theme.Accent : Theme.Card, ForeColor = primary ? Color.White : Theme.Text,
        };
        b.FlatAppearance.BorderColor = primary ? Theme.Accent : Theme.Button;
        b.FlatAppearance.MouseOverBackColor = primary ? Theme.Blend(Theme.Accent, Color.White, 0.15f) : Theme.Hover;
        b.Click += (_, _) => click();
        return b;
    }

    void Next() { if (step == Tour.Steps.Length - 1) m.EndTour(); else Show(step + 1); }

    public void Show(int n)
    {
        step = Math.Clamp(n, 0, Tour.Steps.Length - 1);
        var st = Tour.Steps[step];
        if (st.Page != null) m.Go(st.Page);
        hole = st.Target == null ? null : m.TargetRect(st.Target);
        shot?.Dispose(); shot = m.Snapshot();

        bool last = step == Tour.Steps.Length - 1;
        count.Text = $"Step {step + 1} of {Tour.Steps.Length}";
        title.Text = st.Title; text.Text = st.Text;
        back.Visible = step > 0; skip.Visible = !last;
        next.Text = last ? "Done" : "Next";
        next.AccessibleDescription = st.Title + ". " + st.Text;
        LayoutBubble();
        Invalidate();
        BeginInvoke(() => next.Focus()); // after any page that grabs focus when it opens (Key test)
    }

    void LayoutBubble()
    {
        int pad = S(20), w = S(360);
        text.MaximumSize = new Size(w - 2 * pad, 0);
        count.Location = new Point(pad, pad);
        title.Location = new Point(pad, count.Bottom + S(4));
        text.Location = new Point(pad, title.Bottom + S(6));
        int by = text.Bottom + S(16);
        next.Location = new Point(w - pad - next.PreferredSize.Width, by);
        back.Location = new Point(next.Left - S(8) - back.PreferredSize.Width, by);
        skip.Location = new Point(pad, by);
        bubble.Size = new Size(w, by + next.PreferredSize.Height + pad);

        var c = ClientRectangle; var b = bubble.Size; int edge = S(16);
        Point at;
        if (hole is not Rectangle h) at = new Point((c.Width - b.Width) / 2, (c.Height - b.Height) / 2);
        else if (h.Width > c.Width / 2) at = new Point(h.Right - b.Width - S(32), h.Bottom - b.Height - S(32)); // a whole page: bubble in its corner
        else at = new Point(h.Right + S(18), h.Top + h.Height / 2 - S(44));                                   // a small part: bubble beside it
        at.Y = Math.Clamp(at.Y, edge, Math.Max(edge, c.Height - b.Height - edge));
        bubble.Location = at;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        if (shot != null) g.DrawImageUnscaled(shot, 0, 0);
        using var dim = new Region(ClientRectangle);
        GraphicsPath? spot = null;
        if (hole is Rectangle h)
        {
            var r = RectangleF.Inflate(h, S(4), S(4));
            spot = Theme.Round(r, S(10));
            dim.Exclude(spot);
        }
        using (var b = new SolidBrush(Color.FromArgb(160, 0, 0, 0))) g.FillRegion(b, dim);
        if (spot != null)
        {
            using (var p = new Pen(Theme.Accent, S(2))) g.DrawPath(p, spot);
            spot.Dispose();
            if (hole is Rectangle hh && bubble.Left > hh.Right) // arrow from the bubble to the part
            {
                int y = Math.Clamp(hh.Top + hh.Height / 2, bubble.Top + S(18), bubble.Bottom - S(18));
                var tri = new[] { new Point(bubble.Left + 1, y - S(9)), new Point(bubble.Left - S(10), y), new Point(bubble.Left + 1, y + S(9)) };
                using var cb = new SolidBrush(Theme.Card); g.FillPolygon(cb, tri);
            }
        }
        using (var bp = new Pen(Theme.Border)) g.DrawRectangle(bp, Rectangle.Inflate(bubble.Bounds, 1, 1));
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys)
    {
        switch (keys)
        {
            case Keys.Right: Next(); return true;
            case Keys.Left: if (step > 0) Show(step - 1); return true;
            case Keys.Escape: m.EndTour(); return true;
        }
        return base.ProcessCmdKey(ref msg, keys);
    }

    protected override void Dispose(bool disposing) { if (disposing) shot?.Dispose(); base.Dispose(disposing); }
}
