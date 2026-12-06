// Click shortcuts for the Magic Mouse: the add/edit dialog with its key recorder, and the card on the Magic Mouse page.
// The matching and the inputs sent live in Logic.cs (ClickShortcuts, ClickMapper).

/// Add or edit one click shortcut. Keys are recorded: press them all, let go, done.
sealed class ShortcutDialog : Form
{
    public ClickRule Rule { get; }
    readonly Label holdText = new(), keysText = new(), keysHead = new(), warn = new();
    readonly PillButton holdRec, keysRec, save, cancel;
    readonly List<PillButton> sides = new(), actions = new();
    readonly FlowLayoutPanel actionFlow = new() { AutoSize = true };
    readonly Label[] heads;
    // recording: the keys pressed so far, which are still down, and where the result goes
    List<int>? rec; readonly HashSet<int> down = new(); Action<List<int>>? recDone; Label? recLabel; PillButton? recButton;

    int S(float v) => (int)Math.Round(v * DeviceDpi / 96f);
    static Label Head(string t) => new() { Text = t, Font = Fonts.RowB, ForeColor = Theme.Text, AutoSize = true, BackColor = Theme.Card, UseMnemonic = false };

    public ShortcutDialog(ClickRule? edit)
    {
        Rule = edit == null ? new ClickRule { Hold = new() { ClickShortcuts.Ctrl } }
            : new ClickRule { Enabled = edit.Enabled, Hold = new(edit.Hold), Button = edit.Button, Action = edit.Action, Keys = new(edit.Keys) };
        Text = edit == null ? "Add a click shortcut" : "Edit click shortcut";
        FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false; StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None; BackColor = Theme.Card; ForeColor = Theme.Text; Font = Fonts.Row; KeyPreview = true;

        foreach (var l in new[] { holdText, keysText }) { l.AutoSize = true; l.Font = Fonts.H2; l.ForeColor = Theme.AccentText; l.BackColor = Theme.Card; l.UseMnemonic = false; }
        keysHead.Text = "Keys to press"; keysHead.Font = Fonts.RowB; keysHead.AutoSize = true; keysHead.BackColor = Theme.Card;
        warn.AutoSize = true; warn.Font = Fonts.Hint; warn.BackColor = Theme.Card; warn.ForeColor = Theme.Dark ? Color.FromArgb(0xF3, 0xB8, 0x66) : Color.FromArgb(0x8A, 0x4F, 0x00); warn.UseMnemonic = false;
        heads = new[] { Head("Hold these keys"), Head("Then click"), Head("And it does") };

        holdRec = Pill("Record", () => Record(holdText, holdRec!, k => Rule.Hold = k));
        keysRec = Pill("Record", () => Record(keysText, keysRec!, k => Rule.Keys = k));
        holdRec.AccessibleName = "Record the keys to hold"; keysRec.AccessibleName = "Record the keys to press";
        foreach (var (id, text) in new[] { ("left", "Left click"), ("right", "Right click") })
            sides.Add(Pill(text, () => { Rule.Button = id; Refresh2(); }, id));
        actionFlow.BackColor = Theme.Card;
        foreach (var (id, text) in ClickShortcuts.Actions)
        {
            var b = Pill(text, () => { Rule.Action = id; Refresh2(); }, id);
            b.Margin = new Padding(0, 0, S(6), S(6)); actions.Add(b); actionFlow.Controls.Add(b);
        }
        save = new PillButton { Primary = true, Text = "Save", AutoSize = true, MinimumSize = new Size(S(84), S(36)), Padding = new Padding(S(12), 0, S(12), 0), Font = Fonts.Hint };
        save.Click += (_, _) => { StopRecording(); DialogResult = DialogResult.OK; };
        cancel = Pill("Cancel", () => { StopRecording(); DialogResult = DialogResult.Cancel; });
        cancel.MinimumSize = new Size(S(84), S(36));

        Controls.AddRange(heads);
        Controls.AddRange(new Control[] { holdText, holdRec, keysHead, keysText, keysRec, actionFlow, warn, save, cancel });
        Controls.AddRange(sides.ToArray());
        Refresh2();
    }

    PillButton Pill(string text, Action click, string? tag = null)
    {
        var b = new PillButton { Text = text, AutoSize = true, MinimumSize = new Size(0, S(34)), Padding = new Padding(S(12), 0, S(12), 0), Font = Fonts.Hint, Tag = tag };
        b.Click += (_, _) => click();
        return b;
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(Handle); }

    /// Texts, chosen pills, warnings and positions, from Rule.
    void Refresh2()
    {
        if (rec == null)
        {
            holdText.Text = Rule.Hold.Count > 0 ? ClickShortcuts.Combo(Rule.Hold) : "No keys (just the click)";
            keysText.Text = Rule.Keys.Count > 0 ? ClickShortcuts.Combo(Rule.Keys) : "None yet";
        }
        foreach (var b in sides) b.Selected = (string)b.Tag! == Rule.Button;
        foreach (var b in actions) b.Selected = (string)b.Tag! == Rule.Action;
        bool keys = Rule.Action == "keys";
        keysHead.Visible = keysText.Visible = keysRec.Visible = keys;

        string? problem = Rule.Hold.Count == 0 && Rule.Button == "left" ? "A plain left click can't be changed, or the mouse would stop working. Record a key to hold."
            : keys && Rule.Keys.Count == 0 ? "Record the keys it should press."
            : null;
        string? tip = Rule.Hold.Any(k => !ClickShortcuts.Modifiers.Contains(k)) ? "Holding a letter or other key also types it. Ctrl, Shift, Alt or Win work best." : null;
        warn.Text = problem ?? tip ?? "";
        bool showWarn = warn.Text != ""; // not warn.Visible: that reads false until the dialog is on screen
        warn.Visible = showWarn;
        save.Enabled = problem == null && rec == null;

        int pad = S(24), w = S(520), y = S(20);
        heads[0].Location = new Point(pad, y); y += S(30);
        holdText.Location = new Point(pad, y + S(6)); holdRec.Location = new Point(w - pad - holdRec.PreferredSize.Width, y); y += S(52);
        heads[1].Location = new Point(pad, y); y += S(30);
        int x = pad; foreach (var b in sides) { b.Location = new Point(x, y); x += b.PreferredSize.Width + S(6); }
        y += S(50);
        heads[2].Location = new Point(pad, y); y += S(30);
        actionFlow.MaximumSize = new Size(w - 2 * pad, 0); actionFlow.Location = new Point(pad, y); y += actionFlow.PreferredSize.Height + S(10);
        if (keys)
        {
            keysHead.Location = new Point(pad, y); y += S(30);
            keysText.Location = new Point(pad, y + S(6)); keysRec.Location = new Point(w - pad - keysRec.PreferredSize.Width, y); y += S(52);
        }
        if (showWarn) { warn.MaximumSize = new Size(w - 2 * pad, 0); warn.Location = new Point(pad, y); y += warn.PreferredHeight + S(14); }
        y += S(8);
        save.Location = new Point(w - pad - save.PreferredSize.Width, y);
        cancel.Location = new Point(save.Left - S(8) - cancel.PreferredSize.Width, y);
        ClientSize = new Size(w, y + save.PreferredSize.Height + S(20));
    }

    void Record(Label shows, PillButton button, Action<List<int>> done)
    {
        if (rec != null) { bool same = recButton == button; StopRecording(); if (same) return; } // its button again = stop
        rec = new(); down.Clear(); recDone = done; recLabel = shows; recButton = button;
        shows.Text = "Press the keys now, then let go…"; button.Text = "Stop";
        save.Enabled = false;
        ActiveControl = null; // so Space or Enter is recorded, not clicked
    }

    void StopRecording()
    {
        if (rec == null) return;
        var got = rec; rec = null;
        recButton!.Text = "Record";
        if (got.Count > 0) recDone!(ClickShortcuts.Sort(got));
        Refresh2();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (rec != null && msg.Msg is 0x100 or 0x104) // WM_KEYDOWN, WM_SYSKEYDOWN (Alt and F10 come as these)
        {
            int vk = ClickShortcuts.Norm((int)msg.WParam & 0xFF);
            if (down.Add(vk) && !rec.Contains(vk)) rec.Add(vk);
            recLabel!.Text = ClickShortcuts.Combo(ClickShortcuts.Sort(rec));
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (rec != null)
        {
            down.Remove(ClickShortcuts.Norm((int)e.KeyCode & 0xFF));
            if (down.Count == 0 && rec.Count > 0) StopRecording(); // everything let go: that's the combo
            e.Handled = e.SuppressKeyPress = true;
            return;
        }
        base.OnKeyUp(e);
    }
}
