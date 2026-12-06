// The main window, laid out like the design canvas "Mouse & Keyboard app redesign":
// a sidebar (Home, Magic Mouse, Remap keys, Key test, Settings) and one page at a time beside it.
using System.Diagnostics;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

static class Fonts
{
    public static readonly Font H1 = new("Segoe UI", 19.5f, FontStyle.Bold), Lead = new("Segoe UI", 10.5f), H2 = new("Segoe UI Semibold", 11.25f),
        Row = new("Segoe UI", 10.5f), RowB = new("Segoe UI Semibold", 10.5f), Hint = new("Segoe UI", 9.75f), Small = new("Segoe UI", 9f),
        Big = new("Segoe UI", 18f, FontStyle.Bold), Device = new("Segoe UI Semibold", 13.5f), Cap = new("Segoe UI Semibold", 8.6f), Key = new("Consolas", 9f);
}

sealed class MainForm : Form
{
    public const string AppName = "Orchard";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public readonly Engine E;
    public readonly KeyboardBattery Battery;
    readonly Panel side = new(), host = new() { AutoScroll = true };
    readonly Dictionary<string, NavItem> nav = new();
    readonly Label batt = new() { AutoSize = true }, keysState = new() { AutoSize = true };
    /// Where "Buy me a coffee" goes. Empty until the user has a donation page.
    public static readonly string DonateUrl = "";
    public static void OpenDonate()
    {
        if (DonateUrl == "") { MessageBox.Show("Donations aren't set up yet. Thanks for wanting to help!", AppName); return; }
        Process.Start(new ProcessStartInfo { FileName = DonateUrl, UseShellExecute = true });
    }
    readonly NotifyIcon tray;
    Page? page;
    Control statusBox = null!, coffeeButton = null!;
    TourOverlay? tour;
    DateTime? warned; // last low-battery warning; cleared once the level is back above the limit
    readonly System.Windows.Forms.Timer remindTimer = new() { Interval = 5 * 60 * 1000 }; // reminders (the keyboard reports only on change)
    bool quitting;

    int S(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    bool narrow;
    public int ContentWidth => S(1360 - 232) - (narrow ? SystemInformation.VerticalScrollBarWidth : 0);

    public MainForm(Engine engine, KeyboardBattery battery)
    {
        E = engine; Battery = battery;
        Text = AppName; Icon = Theme.AppIcon();
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Bg; ForeColor = Theme.Text; Font = Fonts.Row;
        ClientSize = new Size(S(1360), Math.Min(S(840), Screen.FromPoint(Cursor.Position).WorkingArea.Height - S(60)));

        side.Dock = DockStyle.Left; side.Width = S(232); side.BackColor = Theme.Side;
        side.Paint += (_, a) => { using var p = new Pen(Theme.Border); a.Graphics.DrawLine(p, side.Width - 1, 0, side.Width - 1, side.Height); };
        host.Dock = DockStyle.Fill; host.BackColor = Theme.Bg;
        Controls.Add(host); Controls.Add(side);

        // app icon and name
        var logo = new PictureBox { Image = AppIconFile.Draw(S(38)), Size = new Size(S(38), S(38)), Location = new Point(S(18), S(18)), BackColor = Theme.Side };
        side.Controls.Add(logo);
        side.Controls.Add(new Label { Text = AppName, Font = new Font("Segoe UI Semibold", 11.25f), ForeColor = Theme.Text, BackColor = Theme.Side, AutoSize = true, UseMnemonic = false, Location = new Point(S(64), S(26)) });

        int y = S(74);
        void Item(string id, string text) { var n = new NavItem(text, id) { Location = new Point(S(12), y), Size = new Size(S(208), S(38)) }; n.Click += (_, _) => Go(id); side.Controls.Add(n); nav[id] = n; y += S(40); }
        void Head(string text) { side.Controls.Add(new Label { Text = text.ToUpperInvariant(), Font = Fonts.Cap, ForeColor = Theme.Sub, AutoSize = true, Location = new Point(S(22), y + S(14)) }); y += S(40); }
        Item("home", "Home");
        Item("mouse", "Magic Mouse");
        Head("Magic Keyboard");
        Item("remap", "Remap keys");
        Item("keytest", "Key test");
        Head("App");
        Item("settings", "Settings");

        // bottom: keyboard battery ring + key changes, and the donate button under it
        var coffee = new CoffeeButton { Size = new Size(S(208), S(40)), Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        coffee.Location = new Point(S(12), ClientSize.Height - coffee.Height - S(16));
        coffee.Click += (_, _) => OpenDonate();
        var box = new Panel { Size = new Size(S(208), S(64)), BackColor = Theme.Bg, Anchor = AnchorStyles.Bottom | AnchorStyles.Left };
        box.Location = new Point(S(12), coffee.Top - box.Height - S(10));
        box.Paint += (_, a) => { a.Graphics.SmoothingMode = SmoothingMode.AntiAlias; a.Graphics.Clear(Theme.Side); using var p = Theme.Round(new RectangleF(0, 0, box.Width - 1, box.Height - 1), S(10)); using var b = new SolidBrush(Theme.Bg); a.Graphics.FillPath(b, p); };
        box.Controls.Add(new Label { Text = "Keyboard battery", Font = Fonts.Hint, AutoSize = true, BackColor = Theme.Bg, Location = new Point(S(10), S(10)) });
        box.Controls.Add(new Label { Text = "Key changes", Font = Fonts.Hint, ForeColor = Theme.Sub, AutoSize = true, BackColor = Theme.Bg, Location = new Point(S(10), S(34)) });
        batt.Font = new Font("Segoe UI Semibold", 9.75f); batt.BackColor = keysState.BackColor = Theme.Bg; keysState.Font = Fonts.Hint; keysState.ForeColor = Theme.Sub;
        box.Controls.Add(batt); box.Controls.Add(keysState);
        side.Controls.Add(box); side.Controls.Add(coffee);
        statusBox = box; coffeeButton = coffee;

        // Engine and battery news: refresh the sidebar and the page.
        E.ActiveChanged += _ => Changed();                      // UI thread
        E.KeyboardActiveChanged += _ => Changed();              // UI thread
        Battery.Changed += () => { if (IsHandleCreated) BeginInvoke(Changed); }; // battery thread
        E.KeyChangesToggled += () => { if (IsHandleCreated) BeginInvoke(() => { E.S.Save(); Changed(); }); }; // hook thread (Ctrl+Alt+K)

        tray = new NotifyIcon { Icon = Theme.AppIcon(SystemInformation.SmallIconSize), Text = AppName, Visible = true };
        tray.MouseUp += (_, a) => { if (a.Button is MouseButtons.Left or MouseButtons.Right) new TrayPopup(this).Show(); };
        tray.DoubleClick += (_, _) => ShowMe();

        remindTimer.Tick += (_, _) => CheckBattery(); remindTimer.Start();
        Go("home");
        Changed();
    }

    /// Off for --shot pictures, which must never catch a half-finished fade.
    public static bool Animate = true;
    FadeLayer? fading;

    /// Opens a page. Switching to another page (or fade: true, like Cards/Desk) cross-fades; a refresh of the same page doesn't.
    public void Go(string id, bool fade = false)
    {
        var old = page;
        if (fading != null) { Controls.Remove(fading); fading.Dispose(); fading = null; } // a quick second click: start from what is there now
        FadeLayer? layer = null;
        if (Animate && old != null && (fade || old.Id != id) && Visible && WindowState != FormWindowState.Minimized && tour == null)
        {
            layer = new FadeLayer(HostShot()) { Bounds = host.Bounds };
            Controls.Add(layer); layer.BringToFront(); layer.Update(); // covers the page while the new one is built
        }
        Page Make() => id switch
        {
            "mouse" => new MousePage(this),
            "remap" => new RemapPage(this),
            "keytest" => new KeyTestPage(this),
            "settings" => new SettingsPage(this),
            _ => new HomePage(this),
        };
        narrow = false;
        page = Make();
        if (page.Height > host.ClientSize.Height) { page.Dispose(); narrow = true; page = Make(); } // taller than the window: leave room for the scrollbar, so no sideways one appears
        page.Id = id;
        host.SuspendLayout();
        host.Controls.Add(page);
        if (old != null) { host.Controls.Remove(old); old.Dispose(); }
        host.ResumeLayout();
        foreach (var (k, n) in nav) n.Selected = k == id;
        if (layer != null)
        {
            fading = layer;
            layer.Run(HostShot(), () => { if (fading == layer) fading = null; Controls.Remove(layer); layer.Dispose(); });
        }
        UpdateTesting();
    }

    /// Something changed outside the page (mouse or keyboard switch, battery, Ctrl+Alt+K): refresh what shows it.
    public void Changed()
    {
        batt.Text = Battery.Percent is int p ? $"{p}%" : "—";
        batt.Location = new Point(S(198) - batt.PreferredWidth, S(10));
        keysState.Text = !E.S.KeyChangesEnabled ? "Paused" : E.S.Rules.Count == 0 ? "None yet" : "On";
        keysState.Location = new Point(S(198) - keysState.PreferredWidth, S(34));
        page?.Changed();
        CheckBattery();
    }

    public void Save() { E.S.Save(); E.Reapply(); Changed(); }

    void CheckBattery()
    {
        var s = E.S; var p = Battery.Percent;
        if (p is int v && v > s.BatteryWarnAt) warned = null;
        if (!BatteryAlert.Due(p, s.BatteryWarnAt, s.BatteryWarn, warned, DateTime.Now, s.BatteryRemindHours)) return;
        warned = DateTime.Now;
        tray.ShowBalloonTip(10000, "Magic Keyboard battery low", $"{p}% left. Charge it soon.", ToolTipIcon.Warning);
    }

    public static bool StartsWithWindows => Registry.CurrentUser.OpenSubKey(RunKey)?.GetValue("Orchard") != null;
    public static void SetStartWithWindows(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue("Orchard", $"\"{Application.ExecutablePath}\" --hidden"); else k.DeleteValue("Orchard", false);
    }
    /// Before the rename the entry was "MagicMouseApp" and pointed at MagicMouseApp.exe: swap it for the new one.
    public static void CarryOverStartup()
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (k.GetValue("MagicMouseApp") == null) return;
        k.DeleteValue("MagicMouseApp", false);
        SetStartWithWindows(true);
    }
    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
    public static void OpenSettingsFolder()
    {
        Directory.CreateDirectory(Settings.Dir);
        Process.Start(new ProcessStartInfo { FileName = Settings.Dir, UseShellExecute = true });
    }

    // Key changes rest only while the key test page is open AND this window is in front, so they can never stay off by accident.
    void UpdateTesting() => E.Testing = page is KeyTestPage && ContainsFocus && Visible;
    protected override void OnActivated(EventArgs a) { base.OnActivated(a); UpdateTesting(); }
    protected override void OnDeactivate(EventArgs a) { base.OnDeactivate(a); E.Testing = false; }

    public void ShowMe(string? id = null)
    {
        if (id != null) Go(id);
        Show(); WindowState = FormWindowState.Normal; Activate();
        UpdateTesting();
    }
    public void Quit() { quitting = true; Close(); }

    // Guided tour (Tour.cs): starts the first time the window really shows (not the invisible --hidden start).
    protected override void OnVisibleChanged(EventArgs a)
    {
        base.OnVisibleChanged(a);
        if (Visible && Opacity >= 1 && !E.S.TutorialSeen && tour == null) BeginInvoke(StartTour);
    }
    public void StartTour()
    {
        if (tour != null) return;
        tour = new TourOverlay(this) { Bounds = ClientRectangle, Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right };
        Controls.Add(tour); tour.BringToFront();
        if (!Visible) ShowMe();
        tour.Show(0);
    }
    /// Skip or Done: the tour counts as seen and never starts by itself again.
    public void EndTour()
    {
        if (tour == null) return;
        Controls.Remove(tour); tour.Dispose(); tour = null;
        E.S.TutorialSeen = true; E.S.Save();
        Go("home");
    }
    public TourOverlay? CurrentTour => tour;
    /// Where a tour target is, in window client coordinates.
    public Rectangle TargetRect(string target)
    {
        Rectangle Of(Control c) => RectangleToClient(c.RectangleToScreen(c.ClientRectangle));
        return target switch
        {
            "page" => host.Bounds,
            "status" => Of(statusBox),
            "coffee" => Of(coffeeButton),
            _ when target.StartsWith("nav:") && nav.TryGetValue(target[4..], out var n) => Of(n),
            _ => throw new ArgumentException("unknown tour target " + target),
        };
    }
    /// A picture of the window as it is now (sidebar and page), for the tour to dim.
    Bitmap HostShot()
    {
        var b = new Bitmap(Math.Max(1, host.Width), Math.Max(1, host.Height));
        host.DrawToBitmap(b, new Rectangle(Point.Empty, host.Size));
        return b;
    }
    public Bitmap Snapshot()
    {
        var b = new Bitmap(Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height)); // minimized windows have no size
        side.DrawToBitmap(b, side.Bounds);
        host.DrawToBitmap(b, host.Bounds);
        return b;
    }

    protected override void OnHandleCreated(EventArgs a) { base.OnHandleCreated(a); Theme.DarkTitleBar(Handle); }
    protected override void OnFormClosing(FormClosingEventArgs a)
    {
        // The X hides the window; Quit in the tray popup really exits.
        if (!quitting && a.CloseReason == CloseReason.UserClosing) { a.Cancel = true; Hide(); E.Testing = false; if (page is KeyTestPage) Go("home"); return; }
        tray.Visible = false;
        base.OnFormClosing(a);
    }
}

/// One entry in the sidebar.
sealed class NavItem : Control
{
    bool on, hover;
    public bool Selected { get => on; set { on = value; Invalidate(); AccessibilityNotifyClients(AccessibleEvents.StateChange, -1); } }
    readonly string icon;
    public NavItem(string text, string icon)
    {
        Text = text; this.icon = icon; AccessibleName = text; AccessibleRole = AccessibleRole.PageTab;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true; Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode is Keys.Enter or Keys.Space) { OnClick(e); e.Handled = true; } base.OnKeyDown(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Theme.Side);
        float s = DeviceDpi / 96f;
        using (var p = Theme.Round(new RectangleF(0, 0, Width - 1, Height - 1), 8 * s))
        {
            if (on || hover) using (var b = new SolidBrush(on ? Theme.NavOn : Theme.Hover)) g.FillPath(b, p);
            if (Focused && ShowFocusCues) using (var pen = new Pen(Theme.Accent, 2f)) g.DrawPath(pen, p);
        }
        var fg = on ? Theme.AccentText : Theme.Text;
        Glyphs.Draw(g, icon, new RectangleF(12 * s, (Height - 18 * s) / 2, 18 * s, 18 * s), fg);
        TextRenderer.DrawText(g, Text, on ? Fonts.RowB : Fonts.Row, new Rectangle((int)(40 * s), 0, Width, Height), fg, TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
    }
    protected override AccessibleObject CreateAccessibilityInstance() => new Acc(this);
    sealed class Acc(NavItem n) : ControlAccessibleObject(n)
    {
        public override AccessibleStates State => base.State | (n.on ? AccessibleStates.Selected : 0);
        public override string DefaultAction => "Open";
        public override void DoDefaultAction() => n.OnClick(EventArgs.Empty);
    }
}

/// A page: builds its controls at a fixed width in 96-dpi pixels scaled to the screen.
abstract class Page : Panel
{
    protected readonly MainForm M;
    protected Engine E => M.E;
    protected Settings St => M.E.S;
    public string Id = "";
    protected int S(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    protected int W => M.ContentWidth;          // page width
    protected int X0 => S(32);
    protected int Inner => W - 2 * S(32);
    protected int Half => (Inner - S(20)) / 2;

    protected Page(MainForm m) { M = m; BackColor = Theme.Bg; Location = Point.Empty; Width = m.ContentWidth; }
    /// Something changed outside the page; default: rebuild it (cheap, and every value is read fresh).
    public virtual void Changed() => M.Go(Id);
    protected void FitHeight() => Height = Controls.Cast<Control>().Select(c => c.Bottom).DefaultIfEmpty(0).Max() + S(28);

    protected static Color BgOf(Control parent) => parent is Card ? Theme.Card : Theme.Bg;
    protected Label L(Control parent, string text, Font f, Color c, int x, int y, int maxW = 0)
    {
        var l = new Label { Text = text, Font = f, ForeColor = c, BackColor = BgOf(parent), AutoSize = true, Location = new Point(x, y), UseMnemonic = false };
        if (maxW > 0) l.MaximumSize = new Size(maxW, 0);
        parent.Controls.Add(l); return l;
    }
    /// Page title and the line under it; returns where the content starts.
    protected int Header(string title, string sub)
    {
        L(this, title, Fonts.H1, Theme.Text, X0 - S(3), S(24));
        L(this, sub, Fonts.Lead, Theme.Sub, X0, S(64), Inner - S(200));
        return S(108);
    }
    protected Card NewCard(int x, int y, int w, string? title = null)
    {
        var c = new Card { Location = new Point(x, y), Width = w, Height = S(60) };
        Controls.Add(c);
        if (title != null) L(c, title, Fonts.H2, Theme.Text, S(20), S(16));
        return c;
    }
    protected int CardTop(Card c) => c.Controls.Count > 0 ? S(50) : S(8);
    protected void Sep(Card c, int top) => c.Controls.Add(new Separator { Location = new Point(S(22), top), Width = c.Width - S(44) });

    protected int ToggleRow(Card c, int top, string title, string? hint, bool value, Action<bool> set, bool line = true)
    {
        int h = S(hint == null ? 52 : 66);
        var t = new Toggle(value, title) { Size = new Size(S(44), S(26)), BackColor = Theme.Card };
        t.Location = new Point(c.Width - S(22) - t.Width, top + (h - t.Height) / 2);
        t.CheckedChanged += (_, _) => set(t.Checked);
        c.Controls.Add(t);
        var tl = L(c, title, Fonts.Row, Theme.Text, S(22), top + S(hint == null ? 15 : 12), c.Width - S(110));
        if (hint != null) L(c, hint, Fonts.Hint, Theme.Sub, S(22), top + S(36), c.Width - S(110));
        tl.Click += (_, _) => t.Checked = !t.Checked; // the label toggles too, like a checkbox
        if (line) Sep(c, top + h);
        return top + h;
    }

    protected int SliderRow(Card c, int top, string title, int min, int max, int step, int value, Func<int, string> fmt, string lo, string hi, Action<int> set, bool line = true)
    {
        L(c, title, Fonts.Row, Theme.Text, S(22), top + S(12));
        var val = L(c, fmt(value), Fonts.RowB, Theme.AccentText, 0, top + S(12));
        void Place() => val.Left = c.Width - S(22) - val.PreferredWidth;
        Place();
        var sl = new Slider(min, max, step, value, title) { Format = fmt, BackColor = Theme.Card, Location = new Point(S(16), top + S(40)), Size = new Size(c.Width - S(32), S(26)) };
        sl.ValueChanged += (_, _) => { val.Text = fmt(sl.Value); Place(); set(sl.Value); };
        c.Controls.Add(sl);
        L(c, lo, Fonts.Small, Theme.Sub, S(22), top + S(68));
        var h = L(c, hi, Fonts.Small, Theme.Sub, 0, top + S(68)); h.Left = c.Width - S(22) - h.PreferredWidth;
        if (line) Sep(c, top + S(96));
        return top + S(96);
    }

    public PillButton Btn(string text, Action click)
    {
        var b = new PillButton { Text = text, AutoSize = true, MinimumSize = new Size(0, S(36)), Padding = new Padding(S(12), 0, S(12), 0), Font = Fonts.Hint };
        b.Click += (_, _) => click();
        return b;
    }

    /// A row with a title, a hint and a button on the right (Home "Good to know", Settings).
    protected int ButtonRow(Card c, int top, string title, string hint, Button? b, bool line = true)
    {
        int right = b == null ? S(22) : S(36) + b.PreferredSize.Width;
        var t = L(c, title, Fonts.Row, Theme.Text, S(22), top + S(12), c.Width - S(22) - right);
        var h = L(c, hint, Fonts.Hint, Theme.Sub, S(22), t.Bottom + S(2), c.Width - S(22) - right);
        int bottom = h.Bottom + S(12);
        if (b != null) { b.Location = new Point(c.Width - S(22) - b.PreferredSize.Width, top + (bottom - top - b.PreferredSize.Height) / 2); c.Controls.Add(b); }
        if (line) Sep(c, bottom);
        return bottom;
    }
}

sealed class HomePage : Page
{
    int? Pct => M.Battery.Percent;
    string MouseState => E.MagicActive ? "In use · Bluetooth" : "Not in use right now";
    Color MouseColor => E.MagicActive ? Theme.Green : Theme.Sub;
    string KeyboardState => E.KeyboardActive ? "In use · Bluetooth" : Pct != null ? "Connected · Bluetooth" : "Not connected";
    Color KeyboardColor => Pct != null || E.KeyboardActive ? Theme.Green : Theme.Sub;
    string KeySummary
    {
        get
        {
            var rules = St.Rules;
            return rules.Count == 0 ? "No key changes yet."
                : $"{(rules.Count == 1 ? "1 key change" : $"{rules.Count} key changes")}{(St.KeyChangesEnabled ? "" : " (paused)")}: {string.Join(", ", rules.Take(2).Select(RemapText.Title))}{(rules.Count > 2 ? ", …" : "")}";
        }
    }
    string MouseSummary => $"Speed {St.PointerSpeed} · Scroll {St.ScrollPercent}% · Precision {(St.EnhancePrecision ? "on" : "off")}{" · " + ClickShortcuts.Summary(St.CtrlClickMiddle, St.ClickRules)}";

    public HomePage(MainForm m) : base(m)
    {
        int y = Header("Devices", "Your Apple mouse and keyboard, set up for Windows. Changes apply right away.");
        LayoutSwitch();
        if (HomeLayouts.IsDesk(St.HomeLayout)) Desk(y); else Cards(y);
        FitHeight();
    }

    /// "Cards | Desk" at the top right; the choice is saved and the page rebuilt.
    void LayoutSwitch()
    {
        bool desk = HomeLayouts.IsDesk(St.HomeLayout);
        var picks = new[] { ("cards", "Cards"), ("desk", "Desk") }.Select(p =>
        {
            var b = Btn(p.Item2, () => { if (St.HomeLayout == p.Item1) return; St.HomeLayout = p.Item1; St.Save(); M.Go("home", fade: true); }); // not M.Save: that rebuilds the page at once, without the fade
            bool on = (p.Item1 == "desk") == desk;
            b.Selected = on;
            b.AccessibleName = p.Item2 + " layout";
            return b;
        }).ToList();
        int x = X0 + Inner;
        for (int i = picks.Count - 1; i >= 0; i--) { x -= picks[i].PreferredSize.Width; picks[i].Location = new Point(x, S(34)); Controls.Add(picks[i]); x -= S(6); }
        L(this, "Layout", Fonts.Small, Theme.Sub, 0, S(44)).Left = x - S(6) - TextRenderer.MeasureText("Layout", Fonts.Small).Width;
    }

    /// Battery under a picture: label, percent and bar for the keyboard; the mouse can't report it.
    int BatteryBlock(Control c, int x, int y, int w, bool keyboard)
    {
        if (!keyboard) { L(c, "Battery not available", Fonts.Hint, Theme.Sub, x, y); return y + S(24); }
        L(c, "Battery", Fonts.Hint, Theme.Sub, x, y);
        var pl = L(c, Pct is int p ? $"{p}%" : "—", Fonts.RowB, Theme.Text, 0, y - S(2)); pl.Left = x + w - pl.PreferredWidth;
        c.Controls.Add(new Bar { Value = (Pct ?? 0) / 100f, BackColor = BgOf(c), Location = new Point(x, y + S(26)), Size = new Size(w, S(8)) });
        return y + S(40);
    }

    int Chips(Card c, int y, IEnumerable<string> texts)
    {
        int cx = S(22);
        foreach (var t in texts)
        {
            var chip = new Chip(t) { Font = Fonts.Hint, ForeColor = Theme.Text, BackColor = Theme.Card, Location = new Point(cx, y) };
            chip.Size = chip.Natural; c.Controls.Add(chip); cx += chip.Width + S(8);
        }
        return y + S(28);
    }

    void Buttons(Card c, int y, params Button[] bs)
    {
        int x = S(22);
        foreach (var b in bs) { b.Location = new Point(x, y); c.Controls.Add(b); x += b.PreferredSize.Width + S(8); }
    }

    /// Layout A: one showcase card per device, quick switches in a slim row below.
    void Cards(int y)
    {
        int artH = S(200);
        Card Device(int x, bool keyboard, string name, string state, Color stateColor)
        {
            var c = NewCard(x, y, Half);
            c.Controls.Add(new DeviceArt(keyboard) { BackColor = Theme.Card, Location = new Point(S(10), S(10)), Size = new Size(c.Width - S(20), artH) });
            int ty = artH + S(22);
            L(c, name, Fonts.Device, Theme.Text, S(20), ty);
            var st = L(c, "●  " + state, Fonts.Hint, stateColor, 0, ty + S(6)); st.Left = c.Width - S(22) - st.PreferredWidth;
            BatteryBlock(c, S(22), ty + S(42), c.Width - S(44), keyboard);
            return c;
        }
        int infoY = artH + S(106);
        var mc = Device(X0, false, "Magic Mouse", MouseState, MouseColor);
        Chips(mc, infoY, new[] { $"Speed {St.PointerSpeed}", $"Scroll {St.ScrollPercent}%", ClickShortcuts.Summary(St.CtrlClickMiddle, St.ClickRules) });
        Buttons(mc, infoY + S(46), Btn("Mouse settings", () => M.Go("mouse")));

        var kc = Device(X0 + Half + S(20), true, "Magic Keyboard", KeyboardState, KeyboardColor);
        L(kc, KeySummary, Fonts.Hint, Theme.Sub, S(22), infoY + S(4), kc.Width - S(44)).AutoEllipsis = true;
        Buttons(kc, infoY + S(46), Btn("Remap keys", () => M.Go("remap")), Btn("Key test", () => M.Go("keytest")));
        mc.Height = kc.Height = infoY + S(102);

        var q = NewCard(X0, mc.Bottom + S(20), Inner);
        L(q, "Quick switches", Fonts.H2, Theme.Text, S(22), S(20));
        int qx = S(200);
        foreach (var (title, value, set) in Switches())
        {
            var t = new Toggle(value, title) { Size = new Size(S(44), S(26)), BackColor = Theme.Card, Location = new Point(qx, S(17)) };
            t.CheckedChanged += (_, _) => set(t.Checked);
            q.Controls.Add(t);
            var tl = L(q, title, Fonts.Row, Theme.Text, qx + S(54), S(20));
            tl.Click += (_, _) => t.Checked = !t.Checked;
            qx = tl.Left + tl.PreferredWidth + S(48);
        }
        q.Height = S(60);
    }

    (string, bool, Action<bool>)[] Switches() => new (string, bool, Action<bool>)[]
    {
        ("Key changes", St.KeyChangesEnabled, v => { St.KeyChangesEnabled = v; M.Save(); }),
        ("Reverse scrolling", St.InvertScroll, v => { St.InvertScroll = v; M.Save(); }),
        ("Click shortcuts", St.CtrlClickMiddle, v => { St.CtrlClickMiddle = v; M.Save(); }),
    };

    /// Layout B: both devices on one wide "desk" banner, summaries and switches in three cards below.
    void Desk(int y)
    {
        var d = NewCard(X0, y, Inner);
        int artH = S(210), gap = S(40);
        int kw = Math.Min(S(560), (Inner - S(60) - gap) * 3 / 4), mw = S(170);
        int x0 = (d.Width - kw - gap - mw) / 2;
        d.Controls.Add(new DeviceArt(true) { BackColor = Theme.Card, Location = new Point(x0, S(14)), Size = new Size(kw, artH) });
        d.Controls.Add(new DeviceArt(false) { BackColor = Theme.Card, Location = new Point(x0 + kw + gap, S(14)), Size = new Size(mw, artH) });
        void Under(int x, int w, bool keyboard, string name, string state, Color color)
        {
            int ty = artH + S(24), bw = Math.Min(w, S(260));
            int bx = x + (w - bw) / 2;
            var n = L(d, name, Fonts.Device, Theme.Text, 0, ty); n.Left = x + (w - n.PreferredWidth) / 2;
            int by = BatteryBlock(d, bx, ty + S(38), bw, keyboard);
            if (!keyboard) { var na = d.Controls[^1]; na.Left = x + (w - na.Width) / 2; }
            var s = L(d, "●  " + state, Fonts.Hint, color, 0, by + S(4)); s.Left = x + (w - s.PreferredWidth) / 2;
        }
        Under(x0, kw, true, "Magic Keyboard", KeyboardState, KeyboardColor);
        Under(x0 + kw + gap, mw, false, "Magic Mouse", MouseState, MouseColor);
        d.Height = artH + S(156);

        int cw = (Inner - S(40)) / 3, top = d.Bottom + S(20);
        var mc = NewCard(X0, top, cw, "Mouse");
        var ml = L(mc, MouseSummary, Fonts.Hint, Theme.Sub, S(22), CardTop(mc), cw - S(44));
        Buttons(mc, ml.Bottom + S(16), Btn("Mouse settings", () => M.Go("mouse")));

        var kc = NewCard(X0 + cw + S(20), top, cw, "Keyboard");
        var kl = L(kc, KeySummary, Fonts.Hint, Theme.Sub, S(22), CardTop(kc), cw - S(44));
        Buttons(kc, kl.Bottom + S(16), Btn("Remap keys", () => M.Go("remap")), Btn("Key test", () => M.Go("keytest")));

        var q = NewCard(X0 + 2 * (cw + S(20)), top, Inner - 2 * (cw + S(20)), "Quick switches");
        int qy = CardTop(q);
        var sw = Switches();
        for (int i = 0; i < sw.Length; i++) qy = ToggleRow(q, qy, sw[i].Item1, null, sw[i].Item2, sw[i].Item3, line: i < sw.Length - 1);
        mc.Height = kc.Height = q.Height = Math.Max(qy, Math.Max(ml.Bottom, kl.Bottom) + S(70)) + S(8);
    }
}

sealed class MousePage : Page
{
    public MousePage(MainForm m) : base(m)
    {
        int y = Header("Magic Mouse", "Pointer, scrolling and clicks. Changes apply right away.");
        var st = L(this, E.MagicActive ? "●  Magic Mouse is the mouse in use" : "●  Move the Magic Mouse to use its speed", Fonts.Hint, E.MagicActive ? Theme.Green : Theme.Sub, 0, S(70));
        st.Left = X0 + Inner - st.PreferredWidth;
        var s = St;
        static string Speed(int v) => v == 10 ? "10 · default" : v.ToString();

        var a = NewCard(X0, y, Half, "Pointer: Magic Mouse");
        int ay = SliderRow(a, CardTop(a), "Speed", 1, 20, 1, s.PointerSpeed, Speed, "Slow", "Fast", v => { s.PointerSpeed = v; Save(); });
        ay = ToggleRow(a, ay, "Enhance pointer precision", "Moves farther when you move faster", s.EnhancePrecision, v => { s.EnhancePrecision = v; Save(); }, line: false);

        var b = NewCard(X0 + Half + S(20), y, Half, "Pointer: other mice");
        int by = SliderRow(b, CardTop(b), "Speed", 1, 20, 1, s.OtherSpeed ?? 10, Speed, "Slow", "Fast", v => { s.OtherSpeed = v; Save(); });
        by = ToggleRow(b, by, "Enhance pointer precision", "Moves farther when you move faster", s.OtherPrecision ?? true, v => { s.OtherPrecision = v; Save(); }, line: false);
        a.Height = b.Height = Math.Max(ay, by) + S(8);
        y = a.Bottom + S(20);

        var c = NewCard(X0, y, Half, "Scrolling");
        int cy = SliderRow(c, CardTop(c), "Speed", 25, 400, 25, s.ScrollPercent, v => $"{v}%", "Slower", "Faster", v => { s.ScrollPercent = v; Save(); });
        cy = ToggleRow(c, cy, "Reverse direction", "Content moves the other way, like a Mac", s.InvertScroll, v => { s.InvertScroll = v; Save(); }, line: false);

        var d = NewCard(X0 + Half + S(20), y, Half, "Buttons");
        int dy = ToggleRow(d, CardTop(d), "Swap left and right click", "For left hands. Only the Magic Mouse; other mice stay as they are", s.SwapButtons, v => { s.SwapButtons = v; Save(); });
        dy = ToggleRow(d, dy, "Click shortcuts", "Hold keys and click to do more (list below)", s.CtrlClickMiddle, v => { s.CtrlClickMiddle = v; Save(); }, line: false);
        c.Height = d.Height = Math.Max(cy, dy) + S(8);
        y = c.Bottom + S(20);

        var e = NewCard(X0, y, Inner, "Click shortcuts");
        var add = Btn("+ Add shortcut", () => Edit(null));
        add.Location = new Point(e.Width - S(22) - add.PreferredSize.Width, S(10)); e.Controls.Add(add);
        int ey = CardTop(e);
        if (s.ClickRules.Count == 0)
            ey = L(e, "No shortcuts yet. Add one, like Ctrl + click for a middle click.", Fonts.Hint, Theme.Sub, S(22), ey + S(8)).Bottom + S(16);
        foreach (var r in s.ClickRules)
        {
            var rule = r;
            var t = L(e, ClickShortcuts.Describe(r), Fonts.RowB, r.Enabled ? Theme.Text : Theme.Sub, S(22), ey + S(15));
            var arrow = L(e, "→", Fonts.Row, Theme.Sub, Math.Max(S(300), t.Right + S(16)), ey + S(15));
            var act = L(e, ClickShortcuts.ActionText(r), Fonts.Row, r.Enabled ? Theme.AccentText : Theme.Sub, arrow.Right + S(16), ey + S(15));
            var x = new PillButton { Quiet = true, Text = "×", Font = new Font("Segoe UI", 13f), ForeColor = Theme.Sub, Size = new Size(S(34), S(34)), AccessibleName = "Remove: " + ClickShortcuts.Describe(r) };
            x.Location = new Point(e.Width - S(22) - x.Width, ey + S(9));
            x.Click += (_, _) => { s.ClickRules = s.ClickRules.Where(q => q != rule).ToList(); Save(); M.Go("mouse"); };
            var edit = Btn("Edit", () => Edit(rule));
            edit.Location = new Point(x.Left - S(10) - edit.PreferredSize.Width, ey + S(8));
            var on = new Toggle(r.Enabled, (r.Enabled ? "Turn off: " : "Turn on: ") + ClickShortcuts.Describe(r)) { Size = new Size(S(44), S(26)), BackColor = Theme.Card };
            on.Location = new Point(edit.Left - S(18) - on.Width, ey + S(13));
            on.CheckedChanged += (_, _) => { rule.Enabled = on.Checked; Save(); BeginInvoke(() => M.Go("mouse")); };
            foreach (var l in new[] { t, arrow, act }) { l.Cursor = Cursors.Hand; l.Click += (_, _) => Edit(rule); }
            e.Controls.AddRange(new Control[] { x, edit, on });
            ey += S(52);
            Sep(e, ey);
        }
        L(e, "Only on the Magic Mouse. Ctrl + Alt + K pauses these together with the key changes. Clicking the middle of the mouse itself would need a driver, so a shortcut stands in.", Fonts.Hint, Theme.Sub, S(22), ey + S(14), e.Width - S(44));
        e.Height = e.Controls.Cast<Control>().Max(k => k.Bottom) + S(18);
        L(this, "Your Windows mouse settings come back when you quit the app.", Fonts.Small, Theme.Sub, X0, e.Bottom + S(16));
        FitHeight();
    }

    void Edit(ClickRule? rule)
    {
        using var dlg = new ShortcutDialog(rule);
        if (dlg.ShowDialog(M) != DialogResult.OK) return;
        var list = St.ClickRules.ToList(); // a new list: the hook thread may be reading the old one
        int i = rule == null ? -1 : list.IndexOf(rule);
        if (i >= 0) list[i] = dlg.Rule; else list.Add(dlg.Rule);
        St.ClickRules = list; Save(); M.Go("mouse");
    }
    // Sliders save without rebuilding the page (a rebuild would drop the drag).
    void Save() { E.S.Save(); E.Reapply(); }
    public override void Changed() { if (!ContainsFocus || !Controls.OfType<Card>().Any(c => c.ContainsFocus && c.Controls.OfType<Slider>().Any(s => s.Focused))) base.Changed(); }
}

sealed class KeyTestPage : Page
{
    readonly KeyboardView kb = new() { Seen = new(), TabStop = false };
    readonly Label count, left, last, code;
    readonly Bar bar = new();
    static readonly string[] Testable = KeyLayout.Rows.SelectMany(r => r).Select(k => k.Id).Where(KeyLayout.Pickable).ToArray();

    public KeyTestPage(MainForm m) : base(m)
    {
        int y = Header("Key test", "Press every key on the Magic Keyboard once. Keys turn green when the app sees them. Key changes rest while this page is open.");
        var again = Btn("Start again", () => { kb.Seen!.Clear(); last!.Text = "—"; code!.Text = "Press any key"; Show(); box.Focus(); });
        again.Location = new Point(X0 + Inner - again.PreferredSize.Width, S(30)); Controls.Add(again);

        var nat = kb.Natural;
        var c = NewCard(X0, y, nat.Width + S(44));
        count = L(c, "", new Font("Segoe UI", 15f, FontStyle.Bold), Theme.Text, S(20), S(18));
        left = L(c, "", Fonts.Hint, Theme.Sub, 0, S(24));
        bar.BackColor = Theme.Card; bar.Location = new Point(S(22), S(58)); bar.Size = new Size(c.Width - S(44), S(8)); c.Controls.Add(bar);
        kb.BackColor = Theme.Card; kb.Location = new Point(S(22), S(82)); kb.Size = nat; c.Controls.Add(kb);
        int lx = S(22), ly = kb.Bottom + S(16);
        foreach (var (state, text) in new[] { (KeyState.Seen, "Seen"), (KeyState.Normal, "Not pressed yet"), (KeyState.Disabled, "Windows can't see it") })
        {
            var sw = new Panel { Location = new Point(lx, ly + S(2)), Size = new Size(S(14), S(14)), BackColor = KeyPalette.For(Theme.Dark, state).Back, BorderStyle = BorderStyle.FixedSingle };
            c.Controls.Add(sw);
            var l = L(c, text, Fonts.Small, Theme.Sub, lx + S(20), ly);
            lx = l.Right + S(18);
        }
        c.Height = ly + S(36);

        int rx = c.Right + S(20), rw = X0 + Inner - rx;
        var r1 = NewCard(rx, y, rw, "Last key received");
        last = L(r1, "—", new Font("Segoe UI", 16f, FontStyle.Bold), Theme.Text, S(20), S(48));
        code = L(r1, "Press any key", Fonts.Key, Theme.Sub, S(22), S(86));
        r1.Height = S(122);
        var r2 = NewCard(rx, r1.Bottom + S(20), rw, "fn and ⏏");
        var t2 = L(r2, "These two send nothing Windows can see, so no app can use them. They stay grey, and they can't be remapped.", Fonts.Hint, Theme.Sub, S(22), S(48), rw - S(44));
        r2.Height = t2.Bottom + S(18);
        var r3 = NewCard(rx, r2.Bottom + S(20), rw, "Battery");
        var t3 = L(r3, M.Battery.Percent is int p ? $"The keyboard reports {p}%." : "No battery reading yet. Is the keyboard on?", Fonts.Hint, Theme.Sub, S(22), S(48), rw - S(44));
        r3.Height = t3.Bottom + S(18);
        TypingCard(Math.Max(c.Bottom, r3.Bottom) + S(20));

        Show();
        FitHeight();
        E.MagicKeyDown += OnKey;
        HandleCreated += (_, _) => BeginInvoke(() => box.Focus());
    }

    // Typing test: random words, the timer starts on the first letter.
    readonly TypingBox box = new();
    readonly System.Windows.Forms.Timer clock = new() { Interval = 100 };
    Label stats = null!;
    DateTime? started;
    static int seconds = 30; // kept while the app runs, not saved

    void TypingCard(int y)
    {
        var t = NewCard(X0, y, Inner, "Typing test");
        stats = L(t, "", Fonts.RowB, Theme.AccentText, S(150), S(18));

        int bx = t.Width - S(22);
        var restart = Btn("Restart", Restart); bx -= restart.PreferredSize.Width; restart.Location = new Point(bx, S(12)); t.Controls.Add(restart);
        bx -= S(16);
        var picks = new List<Button>();
        void Mark() { foreach (var b in picks) { bool on = (int)b.Tag! == seconds; ((PillButton)b).Selected = on; } }
        foreach (var s in new[] { 60, 30, 15 })
        {
            var b = Btn($"{s} s", () => { seconds = s; Mark(); Restart(); });
            b.Tag = s; bx -= b.PreferredSize.Width; b.Location = new Point(bx, S(12)); t.Controls.Add(b); picks.Add(b); bx -= S(6);
        }
        Mark();

        box.BackColor = Theme.Card; box.Location = new Point(S(22), S(62)); box.Size = new Size(t.Width - S(44), S(130));
        box.KeyPress += (_, e) => { e.Handled = true; Typed(e.KeyChar); };
        box.Restart += Restart;
        t.Controls.Add(box);
        t.Height = box.Bottom + S(18);
        clock.Tick += (_, _) => Tick();
        ShowStats();
    }

    void Typed(char ch)
    {
        if (box.Result != null) return;
        if (ch == '\b') box.Run.Back();
        else if (ch == ' ' || char.IsLetter(ch))
        {
            if (started == null) { started = DateTime.Now; clock.Start(); }
            box.Run.Type(ch);
        }
        else return;
        box.Invalidate(); ShowStats();
    }

    double Elapsed => started is DateTime s ? Math.Min((DateTime.Now - s).TotalSeconds, seconds) : 0;

    void Tick()
    {
        if (Elapsed >= seconds)
        {
            clock.Stop();
            box.Result = ((int)Math.Round(box.Run.Wpm(seconds)), box.Run.Accuracy, seconds);
            box.Invalidate();
        }
        ShowStats();
    }

    void ShowStats()
    {
        stats.Text = box.Result != null ? "Done"
            : started == null ? $"{seconds} s · starts when you type"
            : $"{Math.Ceiling(seconds - Elapsed)} s left  ·  {Math.Round(box.Run.Wpm(Math.Max(Elapsed, 1)))} wpm  ·  {box.Run.Accuracy}%";
    }

    void Restart()
    {
        clock.Stop(); started = null;
        box.Run = new(); box.Result = null;
        box.Invalidate(); ShowStats(); box.Focus();
    }

    void OnKey(int vk, int scan, bool e0)
    {
        if (KeyIds.FromRaw(vk, scan, e0) is not string id) return;
        kb.Seen!.Add(id);
        last.Text = KeyLayout.KeyName(id);
        code.Text = $"vk 0x{vk:X2} · scan 0x{scan:X2}{(e0 ? " E0" : "")}";
        Show();
    }

    new void Show()
    {
        int n = Testable.Count(kb.Seen!.Contains), rest = Testable.Length - n;
        count.Text = rest == 0 ? $"All {Testable.Length} keys seen" : $"{n} of {Testable.Length} keys seen";
        left.Text = rest == 0 ? "Every key works." : rest <= 12 ? "Still to press: " + string.Join(", ", Testable.Where(id => !kb.Seen.Contains(id)).Select(KeyLayout.KeyName)) : "Keep going";
        left.MaximumSize = new Size(S(420), 0);
        left.Left = Parent?.Width > 0 || true ? count.Parent!.Width - S(22) - left.PreferredWidth : 0;
        bar.Value = n / (float)Testable.Length;
        kb.Invalidate();
    }

    public override void Changed() { } // the test keeps its own state
    protected override void Dispose(bool disposing) { if (disposing) { E.MagicKeyDown -= OnKey; clock.Dispose(); } base.Dispose(disposing); }
}

sealed class SettingsPage : Page
{
    public SettingsPage(MainForm m) : base(m)
    {
        int y = Header("Settings", "How the app starts and looks.");
        var a = NewCard(X0, y, Half, "Starting up");
        int ay = ToggleRow(a, CardTop(a), "Start with Windows", "So your keys and mouse work from sign-in, in the tray", MainForm.StartsWithWindows, MainForm.SetStartWithWindows);
        ay = ButtonRow(a, ay, "Closing the window", "Keeps the app running in the tray. Quit from the tray icon.", null, line: false);

        var b = NewCard(X0 + Half + S(20), y, Half, "Shortcut");
        int by = CardTop(b);
        var t = L(b, "Pause all key changes", Fonts.Row, Theme.Text, S(22), by + S(12));
        L(b, "Press again to turn them back on. Works from any keyboard, also with this window closed.", Fonts.Hint, Theme.Sub, S(22), t.Bottom + S(2), b.Width - S(200));
        int kx = b.Width - S(22);
        foreach (var k in new[] { "K", "Alt", "Ctrl" })
        {
            var chip = new Chip(k) { Font = Fonts.Key, ForeColor = Theme.Text, BackColor = Theme.Card };
            chip.Size = chip.Natural; kx -= chip.Width; chip.Location = new Point(kx, by + S(18)); b.Controls.Add(chip); kx -= S(6);
        }
        by += S(84);
        a.Height = b.Height = Math.Max(ay, by) + S(8);
        y = a.Bottom + S(20);

        var c = NewCard(X0, y, Half, "Look");
        int cy = CardTop(c);
        L(c, "Light or dark", Fonts.Row, Theme.Text, S(22), cy + S(12));
        L(c, "Follows your Windows setting", Fonts.Hint, Theme.Sub, S(22), cy + S(36));
        var like = new Chip("Like Windows") { Font = Fonts.Hint, ForeColor = Theme.Text, BackColor = Theme.Card }; like.Size = like.Natural;
        like.Location = new Point(c.Width - S(22) - like.Width, cy + S(18)); c.Controls.Add(like);
        cy += S(70);

        var d = NewCard(X0 + Half + S(20), y, Half, "Limits");
        var lim = L(d, "Key changes don't work on the sign-in screen or Ctrl+Alt+Del. In apps that run as administrator (like Task Manager) they work only if this app does too; keys held into one are let go when you come back.", Fonts.Hint, Theme.Sub, S(22), CardTop(d) + S(8), d.Width - S(44));
        int dy = lim.Bottom + S(16);
        c.Height = d.Height = Math.Max(cy, dy) + S(8);
        y = c.Bottom + S(20);

        var w = NewCard(X0, y, Half, "Low battery warning");
        var s = St;
        int wy = ToggleRow(w, CardTop(w), "Warn me when the keyboard runs low", "A notification from the tray icon", s.BatteryWarn, v => { s.BatteryWarn = v; M.Save(); });
        wy = SliderRow(w, wy, "Warn me at", 5, 50, 5, s.BatteryWarnAt, v => $"{v}%", "5%", "50%", v => { s.BatteryWarnAt = v; M.Save(); });
        L(w, "Remind me again", Fonts.Row, Theme.Text, S(22), wy + S(12));
        var choices = new (int h, string text)[] { (1, "Every hour"), (4, "Every 4 hours"), (24, "Once a day"), (0, "Only once") };
        var picks = new List<Button>();
        void Mark() { foreach (var b in picks) { bool on = (int)b.Tag! == s.BatteryRemindHours; ((PillButton)b).Selected = on; } }
        int bx = S(22);
        foreach (var (h, text) in choices)
        {
            var pick = Btn(text, () => { s.BatteryRemindHours = h; M.Save(); Mark(); });
            pick.Tag = h; pick.Location = new Point(bx, wy + S(40)); w.Controls.Add(pick); picks.Add(pick); bx += pick.PreferredSize.Width + S(6);
        }
        Mark();
        w.Height = wy + S(94);

        var e = NewCard(X0 + Half + S(20), y, Half, "About");
        int aboutY = ButtonRow(e, CardTop(e), MainForm.AppName, "Free and open source (MIT licence). Nothing you type or click is recorded or sent anywhere. Settings stay in your AppData folder.", Btn("Open settings folder", MainForm.OpenSettingsFolder));
        aboutY = ButtonRow(e, aboutY, "Tour of the app", "Shows where everything is, like the first time.", Btn("Show the tutorial again", M.StartTour));
        L(e, "Not made by or affiliated with Apple. Magic Mouse and Magic Keyboard are trademarks of Apple Inc.", Fonts.Small, Theme.Sub, S(22), aboutY + S(12), e.Width - S(44));
        e.Height = w.Height;
        y = w.Bottom + S(20);

        var f = NewCard(X0, y, Inner, "Help make it better");
        var idea = Btn("Suggest an idea", () => MainForm.OpenUrl(Feedback.IdeaUrl));
        var bug = Btn("Report a bug", () => MainForm.OpenUrl(Feedback.BugUrl(Application.ProductVersion.Split('+')[0], Environment.OSVersion.Version.ToString())));
        int fy = CardTop(f);
        idea.Location = new Point(f.Width - S(22) - idea.PreferredSize.Width, fy + S(10));
        bug.Location = new Point(idea.Left - S(8) - bug.PreferredSize.Width, fy + S(10));
        var ft = L(f, "Found something broken, or missing a feature?", Fonts.Row, Theme.Text, S(22), fy + S(6));
        L(f, "Opens a short form on GitHub (a free account is needed). Reports are public, so leave out anything private.", Fonts.Hint, Theme.Sub, S(22), ft.Bottom + S(2), bug.Left - S(44));
        f.Controls.AddRange(new Control[] { bug, idea });
        f.Height = f.Controls.Cast<Control>().Max(k => k.Bottom) + S(20);
        FitHeight();
    }
    public override void Changed() { }
}

/// The tray popup (design: Tray popup): battery, two switches, and Open / Remap keys / Quit.
sealed class TrayPopup : Form
{
    readonly MainForm m;
    int S(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ClassStyle |= 0x20000; return p; } } // CS_DROPSHADOW

    public TrayPopup(MainForm main)
    {
        m = main;
        FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual; KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Card; ForeColor = Theme.Text; Font = Fonts.Row; Text = MainForm.AppName;
        int w = S(352), y = S(14), pad = S(20);
        Label L(string t, Font f, Color c, int x, int top) { var l = new Label { Text = t, Font = f, ForeColor = c, AutoSize = true, Location = new Point(x, top), BackColor = Theme.Card, UseMnemonic = false }; Controls.Add(l); return l; }
        void Line(int top) => Controls.Add(new Separator { Location = new Point(S(14), top), Width = w - S(28) });
        void Right(Label l) => l.Left = w - pad - l.PreferredWidth;

        L(MainForm.AppName, Fonts.RowB, Theme.Text, pad, y); y += S(36);
        L("Magic Mouse", Fonts.Hint, Theme.Text, pad, y);
        Right(L(m.E.MagicActive ? "In use" : "Not in use", Fonts.Hint, m.E.MagicActive ? Theme.Green : Theme.Sub, 0, y)); y += S(28);
        L("Magic Keyboard", Fonts.Hint, Theme.Text, pad, y);
        Right(L(m.Battery.Percent is int p ? $"{p}%" : "—", new Font("Segoe UI Semibold", 9.75f), Theme.Text, 0, y)); y += S(24);
        Controls.Add(new Bar { Value = (m.Battery.Percent ?? 0) / 100f, BackColor = Theme.Card, Location = new Point(pad, y), Size = new Size(w - 2 * pad, S(6)) });
        y += S(20); Line(y); y += S(4);

        int Switch(string title, string hint, bool value, Action<bool> set)
        {
            L(title, Fonts.Row, Theme.Text, pad, y + S(8)); L(hint, Fonts.Small, Theme.Sub, pad, y + S(30));
            var t = new Toggle(value, title) { Size = new Size(S(44), S(26)), BackColor = Theme.Card, Location = new Point(w - pad - S(44), y + S(14)) };
            t.CheckedChanged += (_, _) => set(t.Checked); Controls.Add(t);
            return y + S(56);
        }
        var s = m.E.S;
        y = Switch("Key changes", "Ctrl + Alt + K", s.KeyChangesEnabled, v => { s.KeyChangesEnabled = v; m.Save(); });
        y = Switch("Reverse scrolling", "Magic Mouse", s.InvertScroll, v => { s.InvertScroll = v; m.Save(); });
        Line(y); y += S(6);

        void Action(string text, System.Action run)
        {
            var b = new PillButton { Quiet = true, Text = text, TextAlign = ContentAlignment.MiddleLeft, Location = new Point(S(8), y), Size = new Size(w - S(16), S(40)), Font = Fonts.Row, Padding = new Padding(S(10), 0, 0, 0) };
            b.Click += (_, _) => { Close(); run(); };
            Controls.Add(b); y += S(42);
        }
        Action("Open " + MainForm.AppName, () => m.ShowMe());
        Action("Remap keys", () => m.ShowMe("remap"));
        Action("Quit", m.Quit);
        ClientSize = new Size(w, y + S(8));

        var wa = Screen.FromPoint(Cursor.Position).WorkingArea;
        Location = new Point(Math.Min(Cursor.Position.X - w / 2, wa.Right - w - S(12)), wa.Bottom - Height - S(12));
        if (Left < wa.Left) Left = wa.Left + S(12);
    }

    protected override void OnShown(EventArgs e) { base.OnShown(e); Activate(); }
    protected override void OnDeactivate(EventArgs e) { base.OnDeactivate(e); Close(); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); base.OnKeyDown(e); }
    protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); using var p = new Pen(Theme.Border); e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1); }
}
