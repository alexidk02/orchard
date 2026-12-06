// Remap keys window (spec §3.3, design https://claude.ai/artifact/JHbYKxoMWqKfKm3V5Wbs19 "Remap keys").
// Pure parts first (layout, looks, words, colours; checked by --selftest), then the drawn keyboard and the window.
using System.Drawing.Drawing2D;

/// One key of the ANSI Magic Keyboard. Label = key cap (Mac symbol), Win = its Windows name, Name = spoken/list name.
public sealed record KeyDef(string Id, string Label, string Sub, string Win, float W, string Name);

public enum LookKind { None, OneWay, Swap }
public readonly record struct KeyLook(LookKind Kind, bool On, string Target);

public static class KeyLayout
{
    static KeyDef K(string id, string label, string sub = "", string? win = null, float w = 1, string? name = null) =>
        new(id, label, sub, win ?? label, w, name ?? label);
    static IEnumerable<KeyDef> Letters(string s) => s.Select(c => K(char.ToLowerInvariant(c).ToString(), c.ToString()));

    public static readonly KeyDef[][] Rows =
    {
        new[] { K("esc", "esc", "", "Esc", 1.5f) }.Concat(Enumerable.Range(1, 12).Select(n => K("f" + n, "F" + n))).Append(K("eject", "⏏", "", "Eject", 1, "⏏ eject")).ToArray(),
        new[] { K("grave", "`") }.Concat("1234567890".Select(c => K("d" + c, c.ToString()))).Concat(new[] { K("minus", "-"), K("equal", "="), K("bksp", "delete", "", "Backspace", 1.5f) }).ToArray(),
        new[] { K("tab", "tab", "", "Tab", 1.5f) }.Concat(Letters("QWERTYUIOP")).Concat(new[] { K("lbr", "["), K("rbr", "]"), K("bsl", "\\") }).ToArray(),
        new[] { K("caps", "caps lock", "", "Caps Lock", 1.75f) }.Concat(Letters("ASDFGHJKL")).Concat(new[] { K("semi", ";"), K("quote", "'"), K("enter", "return", "", "Enter", 1.75f) }).ToArray(),
        new[] { K("lshift", "shift", "", "Shift", 2.25f, "Left shift") }.Concat(Letters("ZXCVBNM")).Concat(new[] { K("comma", ","), K("dot", "."), K("slash", "/"), K("rshift", "shift", "", "Shift", 2.25f, "Right shift") }).ToArray(),
        new[] { K("fn", "fn"), K("ctrl", "⌃", "control", "Ctrl", 1, "⌃ control"), K("lopt", "⌥", "option", "Alt", 1, "Left ⌥ option"), K("lcmd", "⌘", "command", "Win", 1.25f, "Left ⌘ command"),
                K("space", "", "", "Space", 4, "Space"), K("rcmd", "⌘", "command", "Win", 1.25f, "Right ⌘ command"), K("ropt", "⌥", "option", "Alt", 1, "Right ⌥ option"),
                K("left", "←", "", "Left arrow"), K("up", "↑", "", "Up arrow"), K("down", "↓", "", "Down arrow"), K("right", "→", "", "Right arrow") },
    };

    /// "Keys this keyboard doesn't have", in the spec's order.
    public static readonly (string Id, string Label)[] Specials =
    {
        ("sp:home", "Home"), ("sp:end", "End"), ("sp:pgup", "Page Up"), ("sp:pgdn", "Page Down"), ("sp:ins", "Insert"), ("sp:del", "Delete (forward)"),
        ("sp:prtsc", "Print Screen"), ("sp:play", "Play / Pause"), ("sp:next", "Next track"), ("sp:prev", "Previous track"),
        ("sp:volup", "Volume up"), ("sp:voldn", "Volume down"), ("sp:mute", "Mute"), ("sp:none", "Nothing (turn key off)"),
    };

    static readonly Dictionary<string, KeyDef> byId = Rows.SelectMany(r => r).ToDictionary(k => k.Id);
    public static KeyDef? Key(string id) => byId.GetValueOrDefault(id);
    /// Name a target is shown with: the Windows name for keys, the label for extra keys.
    public static string TargetName(string? id) =>
        id == null ? "?" : byId.TryGetValue(id, out var k) ? k.Win : Specials.FirstOrDefault(s => s.Id == id).Label ?? id;
    public static string KeyName(string? id) => id != null && byId.TryGetValue(id, out var k) ? k.Name : id ?? "?";
    /// fn and eject have no virtual key (the key test showed fn is not visible to apps), so they can't be picked yet.
    public static bool Pickable(string id) => KeyIds.Vk(id) is > 0;

    public static KeyLook Look(string id, IEnumerable<KeyRule> rules)
    {
        foreach (var r in rules)
        {
            if (r.Type == "swap" && (r.A == id || r.B == id)) return new(LookKind.Swap, r.Enabled, TargetName(r.A == id ? r.B : r.A));
            if (r.Type == "oneway" && r.From == id) return new(LookKind.OneWay, r.Enabled, TargetName(r.To));
        }
        return new(LookKind.None, true, "");
    }
}

public static class RemapText
{
    public static string Title(KeyRule r) => r.Type == "swap" ? $"{KeyLayout.KeyName(r.A)} ⇄ {KeyLayout.KeyName(r.B)}" : KeyLayout.KeyName(r.From);
    public static string Detail(KeyRule r) => r.Type == "swap" ? "swapped with each other" : $"becomes {KeyLayout.TargetName(r.To)}";
    public static string Spoken(KeyRule r) => r.Type == "swap"
        ? $"{KeyLayout.KeyName(r.A)} swapped with {KeyLayout.TargetName(r.B)}"
        : $"{KeyLayout.KeyName(r.From)} becomes {KeyLayout.TargetName(r.To)}";

    /// The status line above the keyboard: bold head + text (spec §3.3, design wording).
    public static (string Head, string Text) Status(string? picked, string? dragging) =>
        dragging != null ? ("Drop it on the key to swap with.", "The two keys trade places.")
        : picked != null ? ($"What should {KeyLayout.KeyName(picked)} do?", $"Click the key it should act like, or pick one below. Click {KeyLayout.KeyName(picked)} again to cancel.")
        : ("Drag a key onto another to swap them,", "or click a key to change just that one.");

    public static string Aria(string id, IEnumerable<KeyRule> rules)
    {
        var l = KeyLayout.Look(id, rules);
        string s = KeyLayout.KeyName(id);
        if (l.Kind == LookKind.Swap) s += $", swapped with {l.Target}";
        else if (l.Kind == LookKind.OneWay) s += $", changed to {l.Target}";
        if (l.Kind != LookKind.None && !l.On) s += " (off)";
        if (!KeyLayout.Pickable(id)) s += ", can't be changed yet (run the key test)";
        return s;
    }
}

public enum KeyState { Normal, OneWay, Swap, Off, Selected, DropTarget, Disabled, Seen }
public readonly record struct KeyColors(Color Back, Color Border, Color Fore, Color Mark);

/// Key colours per state, light from the design (blue = one-way, orange = swap), dark made to match.
public static class KeyPalette
{
    static Color C(int rgb) => Color.FromArgb(255, Color.FromArgb(rgb));
    public static KeyColors For(bool dark, KeyState s) => dark
        ? s switch
        {
            KeyState.OneWay => new(C(0x1A2A45), C(0x4D8DFF), C(0xF5F5F7), C(0x9CC0FF)),
            KeyState.Swap => new(C(0x3B2A14), C(0xE08A2A), C(0xF5F5F7), C(0xF3B467)),
            KeyState.Off => new(C(0x2C2C2E), C(0x77777D), C(0xF5F5F7), C(0xA1A1A8)),
            KeyState.Selected => new(C(0x2F6FE4), C(0x2F6FE4), Color.White, Color.White),
            KeyState.DropTarget => new(C(0x4A3214), C(0xE08A2A), C(0xF5F5F7), C(0xF3B467)),
            KeyState.Disabled => new(C(0x242426), C(0x3A3A3C), C(0x98989F), C(0x98989F)),
            KeyState.Seen => new(C(0x1F3A26), C(0x30D158), C(0xF5F5F7), C(0x7EE29A)),
            _ => new(C(0x2C2C2E), C(0x48484A), C(0xF5F5F7), C(0xA1A1A8)),
        }
        : s switch
        {
            KeyState.OneWay => new(C(0xEAF1FD), C(0x2F6FE4), C(0x1B1D24), C(0x1F55C0)),
            KeyState.Swap => new(C(0xFDF1E1), C(0xC46A00), C(0x1B1D24), C(0x8A4600)),
            KeyState.Off => new(Color.White, C(0x9AA1B0), C(0x1B1D24), C(0x5D6271)),
            KeyState.Selected => new(C(0x2F6FE4), C(0x2F6FE4), Color.White, Color.White),
            KeyState.DropTarget => new(C(0xFBE3C3), C(0xC46A00), C(0x1B1D24), C(0x8A4600)),
            KeyState.Disabled => new(C(0xF2F3F6), C(0xD5D8E0), C(0x5D6271), C(0x5D6271)),
            KeyState.Seen => new(C(0xE3F7E8), C(0x248A3D), C(0x1B1D24), C(0x1E6B30)),
            _ => new(Color.White, C(0xD5D8E0), C(0x1B1D24), C(0x5D6271)),
        };
}

/// WCAG contrast ratio between two colours.
public static class Contrast
{
    static double Lum(Color c)
    {
        static double Ch(int v) { double s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        return 0.2126 * Ch(c.R) + 0.7152 * Ch(c.G) + 0.0722 * Ch(c.B);
    }
    public static double Ratio(Color a, Color b)
    {
        double x = Lum(a), y = Lum(b);
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }
}

/// The drawn keyboard: click a key then a target for a one-way change, drag a key onto another to swap.
/// Without a mouse: arrows move, Enter/Space picks, Esc cancels (two one-way picks A→B, B→A make a swap).
sealed class KeyboardView : Control
{
    public Func<List<KeyRule>> GetRules = () => new();
    public Action<List<KeyRule>> Commit = _ => { };
    public event Action? StateChanged;
    public string? Picked { get; private set; }
    public string? Dragging { get; private set; }
    /// Key test mode: keys in this set light green, and clicking does nothing.
    public HashSet<string>? Seen;

    readonly List<(KeyDef Key, int Row, RectangleF Box)> cells = new();
    readonly ToolTip tip = new();
    string? over, pressed, hovered;
    Point pressAt;
    int focus;

    const float U = 40, G = 6, TopH = 30, RowH = 46;
    float Sc => DeviceDpi / 96f;

    public KeyboardView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        TabStop = true; AccessibleName = "Magic Keyboard keys"; AccessibleRole = AccessibleRole.Grouping;
        Font = new Font("Segoe UI", 9f);
        LayoutKeys();
    }

    public Size Natural => new((int)Math.Ceiling((14.5f * (U + G) - G) * Sc), (int)Math.Ceiling((TopH + 5 * RowH + 5 * G) * Sc));

    void LayoutKeys()
    {
        cells.Clear();
        float y = 0;
        for (int r = 0; r < KeyLayout.Rows.Length; r++)
        {
            float x = 0, h = (r == 0 ? TopH : RowH) * Sc;
            foreach (var k in KeyLayout.Rows[r])
            {
                float w = (k.W * (U + G) - G) * Sc;
                cells.Add((k, r, new RectangleF(x, y, w, h)));
                x += w + G * Sc;
            }
            y += h + G * Sc;
        }
    }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); LayoutKeys(); }

    int Hit(Point p) => cells.FindIndex(c => c.Box.Contains(p));

    public void CancelPick() { if (Picked == null && Dragging == null) return; Picked = null; Dragging = null; over = null; Changed(); }

    void Changed() { Invalidate(); StateChanged?.Invoke(); AccessibilityNotifyClients(AccessibleEvents.NameChange, focus); }

    public void Pick(string id)
    {
        if (Seen != null || !KeyLayout.Pickable(id)) return;
        if (Picked == null) Picked = id;
        else if (Picked == id) Picked = null;
        else { var from = Picked; Picked = null; Commit(KeyRules.Add(GetRules(), new KeyRule { Type = "oneway", From = from, To = id })); }
        Changed();
    }

    /// A target from "Keys this keyboard doesn't have".
    public void Assign(string target)
    {
        if (Picked == null) return;
        var from = Picked; Picked = null;
        Commit(KeyRules.Add(GetRules(), new KeyRule { Type = "oneway", From = from, To = target }));
        Changed();
    }

    // ---- mouse ----
    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        int i = Hit(e.Location);
        if (e.Button == MouseButtons.Left && i >= 0 && Seen == null) { pressed = cells[i].Key.Id; pressAt = e.Location; focus = i; }
        base.OnMouseDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int i = Hit(e.Location);
        string? id = i >= 0 ? cells[i].Key.Id : null;
        if (id != hovered && Seen == null) { hovered = id; tip.SetToolTip(this, id == null ? null : RemapText.Aria(id, GetRules())); }
        if (pressed != null && Dragging == null && e.Button == MouseButtons.Left && KeyLayout.Pickable(pressed)
            && (Math.Abs(e.X - pressAt.X) > SystemInformation.DragSize.Width || Math.Abs(e.Y - pressAt.Y) > SystemInformation.DragSize.Height))
        { Dragging = pressed; Picked = null; Changed(); }
        if (Dragging != null && over != id) { over = id; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (Dragging != null)
        {
            string a = Dragging;
            Dragging = null;
            if (over != null && over != a && KeyLayout.Pickable(over))
                Commit(KeyRules.Add(GetRules(), new KeyRule { Type = "swap", A = a, B = over }));
            over = null;
            Changed();
        }
        else if (pressed != null && Hit(e.Location) is int i && i >= 0 && cells[i].Key.Id == pressed) Pick(pressed);
        pressed = null;
        base.OnMouseUp(e);
    }

    protected override void OnMouseLeave(EventArgs e) { hovered = null; base.OnMouseLeave(e); }

    // ---- keyboard ----
    protected override bool IsInputKey(Keys k) => Seen != null || k is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Escape || base.IsInputKey(k); // key test: every key stays here
    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.KeyCode)
        {
            case Keys.Left: MoveTo(focus - 1); break;
            case Keys.Right: MoveTo(focus + 1); break;
            case Keys.Up: MoveRow(-1); break;
            case Keys.Down: MoveRow(1); break;
            case Keys.Enter or Keys.Space: Pick(cells[focus].Key.Id); break;
            case Keys.Escape: CancelPick(); break;
            default: base.OnKeyDown(e); return;
        }
        e.Handled = true;
    }

    void MoveTo(int i)
    {
        focus = Math.Clamp(i, 0, cells.Count - 1);
        Invalidate();
        AccessibilityNotifyClients(AccessibleEvents.Focus, focus);
    }

    void MoveRow(int d)
    {
        int row = cells[focus].Row + d;
        if (row < 0 || row >= KeyLayout.Rows.Length) return;
        float cx = cells[focus].Box.X + cells[focus].Box.Width / 2;
        int best = -1; float bestD = float.MaxValue;
        for (int i = 0; i < cells.Count; i++)
            if (cells[i].Row == row && Math.Abs(cells[i].Box.X + cells[i].Box.Width / 2 - cx) is var dist && dist < bestD) { best = i; bestD = dist; }
        if (best >= 0) MoveTo(best);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); AccessibilityNotifyClients(AccessibleEvents.Focus, focus); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    // ---- painting ----
    KeyState StateOf(string id, KeyLook look)
    {
        if (Seen != null) return Seen.Contains(id) ? KeyState.Seen : KeyLayout.Pickable(id) ? KeyState.Normal : KeyState.Disabled;
        if (Picked == id) return KeyState.Selected;
        if (Dragging != null && over == id && Dragging != id) return KeyState.DropTarget;
        if (!KeyLayout.Pickable(id)) return KeyState.Disabled;
        return look.Kind switch { LookKind.None => KeyState.Normal, _ when !look.On => KeyState.Off, LookKind.Swap => KeyState.Swap, _ => KeyState.OneWay };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.Clear(BackColor);
        var rules = GetRules();
        using var small = new Font(Font.FontFamily, 6.5f);
        using var mark = new Font(Font.FontFamily, 6.5f, FontStyle.Bold);
        using var markOff = new Font(Font.FontFamily, 6.5f, FontStyle.Bold | FontStyle.Strikeout);
        using var big = new Font(Font.FontFamily, 9.5f);
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.None, FormatFlags = StringFormatFlags.NoWrap };
        for (int i = 0; i < cells.Count; i++)
        {
            var (k, row, box) = cells[i];
            var look = KeyLayout.Look(k.Id, rules);
            var st = StateOf(k.Id, look);
            var c = KeyPalette.For(Theme.Dark, st);
            var r = new RectangleF(box.X + 1, box.Y + 1, box.Width - 2, box.Height - 2);
            using (var path = Theme.Round(r, 7 * Sc))
            {
                using (var b = new SolidBrush(c.Back)) g.FillPath(b, path);
                using (var p = new Pen(c.Border, 1.5f * Sc)) g.DrawPath(p, path);
            }
            int alpha = Dragging == k.Id ? 100 : 255; // the dragged key fades
            using var fore = new SolidBrush(Color.FromArgb(alpha, c.Fore));
            using var markB = new SolidBrush(Color.FromArgb(alpha, c.Mark));
            var labelFont = row == 0 || k.Label.Length > 2 ? Font : big;
            bool hasMark = look.Kind != LookKind.None;
            if (row == 0 && hasMark)
            {
                // top row is short: label left half, change right half
                g.DrawString(k.Label, Font, fore, new RectangleF(r.X, r.Y, r.Width, r.Height * 0.55f), center);
                g.DrawString((look.Kind == LookKind.Swap ? "⇄ " : "→ ") + look.Target, look.On ? mark : markOff, markB, new RectangleF(r.X, r.Y + r.Height * 0.48f, r.Width, r.Height * 0.52f), center);
            }
            else
            {
                var lines = new List<(string Text, Font F, Brush B)> { (k.Label, labelFont, fore) };
                if (k.Sub.Length > 0) lines.Add((k.Sub, small, fore));
                if (hasMark) lines.Add(((look.Kind == LookKind.Swap ? "⇄ " : "→ ") + look.Target, look.On ? mark : markOff, markB));
                float total = lines.Sum(l => l.F.GetHeight(g));
                float y = r.Y + (r.Height - total) / 2;
                foreach (var (text, f, b) in lines)
                {
                    float h = f.GetHeight(g);
                    g.DrawString(text, f, b, new RectangleF(r.X, y, r.Width, h), center);
                    y += h;
                }
            }
            if (i == focus && Focused && ShowFocusCues)
            {
                using var ring = Theme.Round(RectangleF.Inflate(box, 2 * Sc, 2 * Sc), 9 * Sc);
                using var pen = new Pen(Theme.Accent, 2f * Sc);
                g.DrawPath(pen, ring);
            }
        }
    }

    // ---- accessibility: one child per key ----
    protected override AccessibleObject CreateAccessibilityInstance() => new Acc(this);
    sealed class Acc(KeyboardView v) : ControlAccessibleObject(v)
    {
        public override int GetChildCount() => v.cells.Count;
        public override AccessibleObject GetChild(int i) => new KeyAcc(v, this, i);
        public override AccessibleObject? GetFocused() => v.Focused ? GetChild(v.focus) : base.GetFocused();
    }
    sealed class KeyAcc(KeyboardView v, AccessibleObject parent, int i) : AccessibleObject
    {
        string Id => v.cells[i].Key.Id;
        public override string Name => RemapText.Aria(Id, v.GetRules());
        public override AccessibleRole Role => AccessibleRole.PushButton;
        public override AccessibleObject Parent => parent;
        public override Rectangle Bounds => v.RectangleToScreen(Rectangle.Round(v.cells[i].Box));
        public override AccessibleStates State =>
            AccessibleStates.Focusable | (v.Focused && v.focus == i ? AccessibleStates.Focused : 0)
            | (v.Picked == Id ? AccessibleStates.Selected : 0) | (KeyLayout.Pickable(Id) ? 0 : AccessibleStates.Unavailable);
        public override string DefaultAction => "Pick";
        public override void DoDefaultAction() => v.Pick(Id);
    }
}

/// The Remap keys page: status line, drawn keyboard, extra keys, and the list of changes.
sealed class RemapPage : Page
{
    Engine e => E;
    readonly KeyboardView kb = new();
    readonly Label head = new() { AutoSize = true }, body = new() { AutoSize = true }, sub = new() { AutoSize = true }, count = new() { AutoSize = true };
    readonly Panel status = new(), list = new() { AutoScroll = true };
    readonly List<Button> specials = new();
    readonly Label empty = new() { Text = "No changes yet. Click a key on the keyboard to start.", AutoSize = true };

    static readonly Font H2 = new("Segoe UI Semibold", 10.5f), Row = new("Segoe UI", 10f), RowBold = new("Segoe UI Semibold", 10f), Small = new("Segoe UI", 9f);

    public RemapPage(MainForm m) : base(m)
    {
        var e = this.e;
        ForeColor = Theme.Text; Font = Row;

        int M = X0, y = S(18);
        var title = new Label { Text = "Remap keys", Font = Fonts.H1, AutoSize = true, Location = new Point(M - S(3), y) };
        Controls.Add(title);
        sub.Font = Small; sub.ForeColor = Theme.Sub; sub.Location = new Point(M, y + S(40)); Controls.Add(sub);
        y += S(70);

        // left column
        var kbSize = kb.Natural;
        int leftW = kbSize.Width + S(48);
        status.Location = new Point(M, y); status.Size = new Size(leftW, S(44));
        head.Font = RowBold; body.Font = Row;
        status.Controls.Add(head); status.Controls.Add(body);
        Controls.Add(status);
        y += S(56);

        var kbCard = new Card { Location = new Point(M, y), Size = new Size(leftW, kbSize.Height + S(44)) };
        kb.BackColor = Theme.Card; kb.Location = new Point(S(24), S(22)); kb.Size = kbSize;
        kb.GetRules = () => e.S.Rules; kb.Commit = Commit; kb.StateChanged += ShowState;
        kbCard.Controls.Add(kb);
        Controls.Add(kbCard);
        y += kbCard.Height + S(16);

        var spCard = new Card { Location = new Point(M, y), Width = leftW };
        spCard.Controls.Add(new Label { Text = "Keys this keyboard doesn't have", Font = H2, BackColor = Theme.Card, AutoSize = true, Location = new Point(S(20), S(14)) });
        var hint = new Label { Text = "pick a key first, then one of these", Font = Small, ForeColor = Theme.Sub, BackColor = Theme.Card, AutoSize = true };
        hint.Location = new Point(leftW - S(20) - hint.PreferredWidth, S(17)); spCard.Controls.Add(hint);
        var flow = new FlowLayoutPanel { Location = new Point(S(16), S(44)), Width = leftW - S(32), AutoSize = true, MaximumSize = new Size(leftW - S(32), 0), BackColor = Theme.Card };
        foreach (var (id, label) in KeyLayout.Specials)
        {
            var b = FlatButton(label);
            b.Click += (_, _) => kb.Assign(id);
            specials.Add(b); flow.Controls.Add(b);
        }
        spCard.Controls.Add(flow);
        spCard.Height = S(44) + flow.PreferredSize.Height + S(14);
        Controls.Add(spCard);
        y += spCard.Height + S(12);

        var limits = new Label
        {
            Text = "Ctrl+Alt+Del and the sign-in screen can't be changed. In admin windows, changes work only if the app runs as administrator.",
            Font = Small, ForeColor = Theme.Sub, AutoSize = true, MaximumSize = new Size(leftW, 0), Location = new Point(M, y)
        };
        Controls.Add(limits);
        int bottom = limits.Bottom;

        // right column: your changes
        int rx = M + leftW + S(20), rw = Math.Max(S(320), X0 + Inner - rx), top = status.Top;
        var reset = FlatButton("Reset all");
        reset.Location = new Point(rx + rw - reset.Width, title.Top + S(6));
        reset.Click += (_, _) => { if (e.S.Rules.Count > 0) { kb.CancelPick(); Commit(new()); } };
        Controls.Add(reset);

        var chCard = new Card { Location = new Point(rx, top), Size = new Size(rw, bottom - top) };
        chCard.Controls.Add(new Label { Text = "Your changes", Font = H2, BackColor = Theme.Card, AutoSize = true, Location = new Point(S(20), S(16)) });
        count.Font = Small; count.ForeColor = Theme.Sub; count.BackColor = Theme.Card; chCard.Controls.Add(count);
        chCard.Controls.Add(new Separator { Location = new Point(0, S(48)), Width = rw });
        var foot = new Label { Text = "Changes work right away, while you type on the Magic Keyboard. Your other keyboards stay as they are. Ctrl+Alt+K pauses them.", Font = Small, ForeColor = Theme.Sub, BackColor = Theme.Card, AutoSize = true, MaximumSize = new Size(rw - S(40), 0) };
        foot.Location = new Point(S(20), chCard.Height - S(14) - foot.PreferredHeight);
        chCard.Controls.Add(foot);
        chCard.Controls.Add(new Separator { Location = new Point(0, foot.Top - S(12)), Width = rw });
        list.Location = new Point(0, S(49)); list.Size = new Size(rw, foot.Top - S(12) - S(49)); list.BackColor = Theme.Card;
        empty.Font = Row; empty.ForeColor = Theme.Sub; empty.BackColor = Theme.Card; empty.Location = new Point(S(20), S(18)); empty.MaximumSize = new Size(rw - S(40), 0);
        chCard.Controls.Add(list);
        Controls.Add(chCard);

        Width = Math.Max(W, rx + rw + M); Height = bottom + S(28);

        // Tab order: keyboard, extra keys, changes, Reset all.
        kbCard.TabIndex = 0; spCard.TabIndex = 1; chCard.TabIndex = 2; reset.TabIndex = 3;

        RefreshAll();
    }

    Button FlatButton(string text)
    {
        var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, AutoSize = true, Height = S(34), Padding = new Padding(S(6), 0, S(6), 0), BackColor = Theme.Card, ForeColor = Theme.Text, Font = Small, UseVisualStyleBackColor = false, Cursor = Cursors.Hand };
        b.FlatAppearance.BorderColor = Theme.Track;
        return b;
    }

    public override void Changed() => RefreshAll(); // sidebar news: keyboard switch, Ctrl+Alt+K
    protected override void OnHandleCreated(EventArgs a) { base.OnHandleCreated(a); BeginInvoke(() => kb.Focus()); }

    void Commit(List<KeyRule> rules)
    {
        e.S.Rules = rules;
        e.S.Save();
        e.Reapply();
        M.Changed(); // sidebar box, then this page's RefreshAll
    }

    public void RefreshAll()
    {
        ShowSubtitle();
        ShowState();
        BuildList();
        kb.Invalidate();
    }

    void ShowSubtitle() =>
        sub.Text = !e.S.KeyChangesEnabled ? "Magic Keyboard · key changes are paused (Ctrl+Alt+K turns them back on)"
            : e.KeyboardActive ? "Magic Keyboard · in use now, changes are on"
            : "Magic Keyboard · changes turn on as soon as you type on it";

    void ShowState()
    {
        var (h, t) = RemapText.Status(kb.Picked, kb.Dragging);
        var c = kb.Dragging != null ? KeyPalette.For(Theme.Dark, KeyState.Swap) : kb.Picked != null ? KeyPalette.For(Theme.Dark, KeyState.OneWay) : new KeyColors(Theme.Card, Theme.Sep, Theme.Text, Theme.Text);
        status.BackColor = c.Back;
        head.ForeColor = body.ForeColor = c.Fore;
        head.Text = h; body.Text = t;
        head.Location = new Point(S(14), (status.Height - head.PreferredHeight) / 2);
        body.Location = new Point(head.Left + head.PreferredWidth - S(4), head.Top); // labels carry ~6 px padding each
        foreach (var b in specials) b.Enabled = kb.Picked != null;
    }

    void BuildList()
    {
        var rules = e.S.Rules;
        count.Text = rules.Count == 1 ? "1 change" : $"{rules.Count} changes";
        count.Location = new Point(list.Width - S(20) - count.PreferredWidth, S(19));
        list.SuspendLayout();
        foreach (Control c in list.Controls.Cast<Control>().ToList()) { list.Controls.Remove(c); if (c != empty) c.Dispose(); }
        if (rules.Count == 0) list.Controls.Add(empty);
        int y = 0, w = list.Width - SystemInformation.VerticalScrollBarWidth;
        foreach (var r in rules)
        {
            var row = new Panel { Location = new Point(0, y), Size = new Size(w, S(60)), BackColor = Theme.Card };
            var pal = KeyPalette.For(Theme.Dark, r.Type == "swap" ? KeyState.Swap : KeyState.OneWay);
            var t = new Label { Text = RemapText.Title(r), Font = RowBold, AutoSize = true, AutoEllipsis = true, MaximumSize = new Size(w - S(130), 0), Location = new Point(S(20), S(10)), ForeColor = r.Enabled ? Theme.Text : Theme.Sub };
            var d = new Label { Text = RemapText.Detail(r), Font = Small, AutoSize = true, Location = new Point(S(20), S(32)), ForeColor = r.Enabled ? pal.Mark : Theme.Sub };
            var sw = new Toggle(r.Enabled, (r.Enabled ? "Turn off: " : "Turn on: ") + RemapText.Spoken(r)) { Size = new Size(S(46), S(28)), BackColor = Theme.Card, Location = new Point(w - S(92), S(16)) };
            var rule = r;
            sw.CheckedChanged += (_, _) => { rule.Enabled = sw.Checked; BeginInvoke(() => Commit(e.S.Rules)); };
            var x = FlatButton("×");
            x.AutoSize = false; x.Size = new Size(S(34), S(34)); x.Location = new Point(w - S(42), S(13)); x.FlatAppearance.BorderSize = 0;
            x.Font = new Font("Segoe UI", 13f); x.ForeColor = Theme.Sub; x.Padding = Padding.Empty;
            x.AccessibleName = "Remove: " + RemapText.Spoken(r);
            x.Click += (_, _) => BeginInvoke(() => Commit(e.S.Rules.Where(q => q != rule).ToList()));
            row.Controls.AddRange(new Control[] { t, d, sw, x });
            row.Controls.Add(new Separator { Location = new Point(0, row.Height - 1), Width = w });
            list.Controls.Add(row);
            y += row.Height;
        }
        list.ResumeLayout();
    }
}
