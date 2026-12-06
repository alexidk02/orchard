// Pure logic, no Windows calls, so --selftest can check it.

/// Scales wheel deltas by a factor and keeps the fraction, so slow scrolling isn't lost to rounding.
public sealed class WheelScaler
{
    double rem;
    public int Scale(int delta, double factor, bool invert)
    {
        double v = delta * factor * (invert ? -1 : 1) + rem;
        int o = (int)Math.Truncate(v);
        rem = v - o;
        return o;
    }
}

/// A click shortcut on the Magic Mouse: hold these keys + click this button -> do this.
public sealed class ClickRule
{
    public bool Enabled { get; set; } = true;
    public List<int> Hold { get; set; } = new();     // virtual keys, modifiers as one (ClickShortcuts.Norm)
    public string Button { get; set; } = "left";     // left | right (the side of the mouse)
    public string Action { get; set; } = "middle";   // middle | back | forward | left | right | double | keys
    public List<int> Keys { get; set; } = new();     // for "keys": the combo to press
    public static ClickRule CtrlMiddle() => new() { Hold = new() { 0x11 } };
}

/// One input to send: a mouse event (Flags, Data) or a key (Vk, Up).
public readonly record struct ClickOut(bool IsKey, uint Flags, int Data, int Vk, bool Up)
{
    public const uint LEFTDOWN = 0x2, LEFTUP = 0x4, RIGHTDOWN = 0x8, RIGHTUP = 0x10, MIDDLEDOWN = 0x20, MIDDLEUP = 0x40, XDOWN = 0x80, XUP = 0x100;
    public static ClickOut Mouse(uint flags, int data = 0) => new(false, flags, data, 0, false);
    public static ClickOut Key(int vk, bool up) => new(true, 0, 0, vk, up);
}

public static class ClickShortcuts
{
    public const int Ctrl = 0x11, Shift = 0x10, Alt = 0x12, Win = 0x5B, Mask = 0xE8; // 0xE8: unassigned key, pressed so Win/Alt let go alone open nothing
    public static readonly int[] Modifiers = { Ctrl, Shift, Alt, Win };

    /// Left and right Ctrl/Shift/Alt/Win count as one key.
    public static int Norm(int vk) => vk switch { 0xA0 or 0xA1 => Shift, 0xA2 or 0xA3 => Ctrl, 0xA4 or 0xA5 => Alt, 0x5C => Win, _ => vk };

    /// Modifiers first (Ctrl, Shift, Alt, Win), then the other keys in the order given; no repeats.
    public static List<int> Sort(List<int> keys)
    {
        var k = keys.Select(Norm).Distinct().ToList();
        return Modifiers.Where(k.Contains).Concat(k.Where(v => !Modifiers.Contains(v))).ToList();
    }

    /// The first switched-on rule for this button whose modifiers are exactly the ones held and whose other keys are all held.
    /// A plain left click is never taken over, so the mouse can't be made unusable.
    public static ClickRule? Match(List<ClickRule> rules, string button, Func<int, bool> held) =>
        rules.FirstOrDefault(r => r.Enabled && r.Button == button && !(r.Hold.Count == 0 && button == "left")
            && Modifiers.All(m => held(m) == r.Hold.Contains(m)) && r.Hold.Where(k => !Modifiers.Contains(k)).All(held));

    public static string KeyName(int vk) => vk switch
    {
        Ctrl => "Ctrl", Shift => "Shift", Alt => "Alt", Win => "Win",
        >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),
        0x20 => "Space", 0x0D => "Enter", 0x09 => "Tab", 0x1B => "Esc", 0x08 => "Backspace", 0x2E => "Delete", 0x2D => "Insert",
        0x24 => "Home", 0x23 => "End", 0x21 => "Page Up", 0x22 => "Page Down", 0x25 => "←", 0x26 => "↑", 0x27 => "→", 0x28 => "↓",
        0x2C => "Print Screen", 0x14 => "Caps Lock", 0xAD => "Mute", 0xAE => "Volume down", 0xAF => "Volume up",
        0xB0 => "Next track", 0xB1 => "Previous track", 0xB3 => "Play/Pause",
        0xBA => ";", 0xBB => "=", 0xBC => ",", 0xBD => "-", 0xBE => ".", 0xBF => "/", 0xC0 => "`", 0xDB => "[", 0xDC => "\\", 0xDD => "]", 0xDE => "'",
        _ => $"Key {vk:X2}",
    };
    public static string Combo(IEnumerable<int> keys) => string.Join(" + ", keys.Select(KeyName));

    public static string Describe(ClickRule r) => (r.Hold.Count > 0 ? Combo(r.Hold) + " + " : "") + r.Button + " click";
    public static readonly (string id, string text)[] Actions =
        { ("middle", "Middle click"), ("back", "Back"), ("forward", "Forward"), ("right", "Right click"), ("left", "Left click"), ("double", "Double click"), ("keys", "Press keys") };
    /// One line for Home: the single shortcut in words, or how many there are.
    public static string Summary(bool on, List<ClickRule> rules)
    {
        var live = rules.Where(r => r.Enabled).ToList();
        if (!on || live.Count == 0) return "Click shortcuts off";
        return live.Count == 1 ? Describe(live[0]) + " = " + ActionText(live[0]).ToLowerInvariant().Replace("keys: ", "") : live.Count + " click shortcuts";
    }
    public static string ActionText(ClickRule r) => r.Action == "keys"
        ? (r.Keys.Count > 0 ? "Keys: " + Combo(r.Keys) : "Keys: (none yet)")
        : Actions.FirstOrDefault(a => a.id == r.Action).text ?? r.Action;
}

/// Turns Magic Mouse button presses into shortcut actions. What a press started is remembered per button,
/// so its release finishes the same action even if the keys were let go first (no stuck buttons).
public sealed class ClickMapper
{
    readonly List<ClickOut>?[] pendingUp = new List<ClickOut>?[2];

    /// null = let the press through untouched.
    public List<ClickOut>? Down(bool rightSide, List<ClickRule> rules, bool swap, Func<int, bool> held)
    {
        int i = rightSide ? 1 : 0;
        List<ClickOut> down = new(), up = new();
        if (ClickShortcuts.Match(rules, rightSide ? "right" : "left", held) is ClickRule r)
        {
            if (held(ClickShortcuts.Win) || held(ClickShortcuts.Alt)) Mask(down);
            Plan(r, held, down, up);
        }
        else if (swap) Button(rightSide ? "left" : "right", down, up);
        else return null;
        pendingUp[i] = up;
        return down;
    }

    /// null = let the release through untouched.
    public List<ClickOut>? Up(bool rightSide)
    {
        int i = rightSide ? 1 : 0;
        var u = pendingUp[i]; pendingUp[i] = null;
        return u;
    }

    static void Mask(List<ClickOut> o) { o.Add(ClickOut.Key(ClickShortcuts.Mask, false)); o.Add(ClickOut.Key(ClickShortcuts.Mask, true)); }

    static void Button(string b, List<ClickOut> down, List<ClickOut> up)
    {
        var (d, u, data) = b switch
        {
            "right" => (ClickOut.RIGHTDOWN, ClickOut.RIGHTUP, 0),
            "middle" => (ClickOut.MIDDLEDOWN, ClickOut.MIDDLEUP, 0),
            "back" => (ClickOut.XDOWN, ClickOut.XUP, 1),
            "forward" => (ClickOut.XDOWN, ClickOut.XUP, 2),
            _ => (ClickOut.LEFTDOWN, ClickOut.LEFTUP, 0),
        };
        down.Add(ClickOut.Mouse(d, data)); up.Add(ClickOut.Mouse(u, data));
    }

    static void Plan(ClickRule r, Func<int, bool> held, List<ClickOut> down, List<ClickOut> up)
    {
        switch (r.Action)
        {
            case "double":
                for (int n = 0; n < 2; n++) { down.Add(ClickOut.Mouse(ClickOut.LEFTDOWN)); down.Add(ClickOut.Mouse(ClickOut.LEFTUP)); }
                break;
            case "keys":
                // The held trigger keys would join the combo (Alt + Ctrl + W), so they are let go for it and held again after.
                var lift = ClickShortcuts.Modifiers.Where(m => held(m) && !r.Keys.Contains(m)).ToList();
                foreach (var m in lift) down.Add(ClickOut.Key(m, true));
                foreach (var k in r.Keys) down.Add(ClickOut.Key(k, false));
                foreach (var k in Enumerable.Reverse(r.Keys)) down.Add(ClickOut.Key(k, true));
                foreach (var m in lift) down.Add(ClickOut.Key(m, false));
                if (lift.Contains(ClickShortcuts.Win) || lift.Contains(ClickShortcuts.Alt)) Mask(down);
                break;
            default: Button(r.Action, down, up); break;
        }
    }
}

public static class DeviceName
{
    // Bluetooth HID path has VID&0001004C_PID&0323, USB has VID_05AC&PID_0323.
    public static bool IsMagicMouse(string? path)
    {
        if (path == null) return false;
        var p = path.ToLowerInvariant();
        return p.Contains("pid&0323") && p.Contains("004c") || p.Contains("vid_05ac&pid_0323");
    }

    // Same shape for the Magic Keyboard (PID 0320); matches every collection (Col01 keyboard, Col02 vendor).
    public static bool IsMagicKeyboard(string? path)
    {
        if (path == null) return false;
        var p = path.ToLowerInvariant();
        return p.Contains("pid&0320") && p.Contains("004c") || p.Contains("vid_05ac&pid_0320");
    }
}

/// One key change, saved in settings.json. Swap uses A and B; one-way uses From and To (spec §4.2 ids).
public sealed class KeyRule
{
    public int Id { get; set; }
    public string Type { get; set; } = "oneway"; // "swap" | "oneway"
    public string? A { get; set; }
    public string? B { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public bool Enabled { get; set; } = true;
}

/// Spec key ids → virtual-key codes, as the low-level hook reports them (left/right specific).
public static class KeyIds
{
    static readonly Dictionary<string, int> map = Build();
    static Dictionary<string, int> Build()
    {
        var m = new Dictionary<string, int>
        {
            ["lcmd"] = 0x5B, ["rcmd"] = 0x5C, ["lopt"] = 0xA4, ["ropt"] = 0xA5, ["ctrl"] = 0xA2,
            ["lshift"] = 0xA0, ["rshift"] = 0xA1, ["caps"] = 0x14, ["esc"] = 0x1B,
            ["bksp"] = 0x08, ["enter"] = 0x0D, ["tab"] = 0x09, ["space"] = 0x20,
            ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
            ["grave"] = 0xC0, ["minus"] = 0xBD, ["equal"] = 0xBB, ["lbr"] = 0xDB, ["rbr"] = 0xDD, ["bsl"] = 0xDC,
            ["semi"] = 0xBA, ["quote"] = 0xDE, ["comma"] = 0xBC, ["dot"] = 0xBE, ["slash"] = 0xBF,
            ["sp:home"] = 0x24, ["sp:end"] = 0x23, ["sp:pgup"] = 0x21, ["sp:pgdn"] = 0x22, ["sp:ins"] = 0x2D, ["sp:del"] = 0x2E,
            ["sp:prtsc"] = 0x2C, ["sp:play"] = 0xB3, ["sp:next"] = 0xB0, ["sp:prev"] = 0xB1,
            ["sp:volup"] = 0xAF, ["sp:voldn"] = 0xAE, ["sp:mute"] = 0xAD, ["sp:none"] = 0,
        };
        for (int i = 1; i <= 12; i++) m["f" + i] = 0x6F + i;
        for (char c = 'a'; c <= 'z'; c++) m[c.ToString()] = c - 'a' + 0x41;
        for (int d = 0; d <= 9; d++) m["d" + d] = 0x30 + d;
        return m;
    }
    /// null for fn, eject and unknown ids (no virtual key); 0 for sp:none (swallow the key).
    public static int? Vk(string id) => map.TryGetValue(id, out var v) ? v : null;

    static readonly Dictionary<int, string> byVk = map.Where(p => !p.Key.StartsWith("sp:")).ToDictionary(p => p.Value, p => p.Key);
    /// Key test: the drawn key for a Raw Input key. Raw Input gives generic shift/ctrl/alt VKs, so the side
    /// comes from the scan code (right shift 0x36) or the E0 flag (right alt). null = not a Magic Keyboard key.
    public static string? FromRaw(int vk, int scan, bool e0) => vk switch
    {
        0x10 => scan == 0x36 ? "rshift" : "lshift",
        0x11 => "ctrl", // one control key on the Magic Keyboard
        0x12 => e0 ? "ropt" : "lopt",
        _ => byVk.GetValueOrDefault(vk),
    };
}

public static class KeyRules
{
    static IEnumerable<string> Sources(KeyRule r) =>
        (r.Type == "swap" ? new[] { r.A, r.B } : new[] { r.From }).OfType<string>();

    /// Spec §3.3: a key is a source in only one rule, so a new rule replaces every older rule sharing a source.
    /// A→B followed by B→A becomes one swap.
    public static List<KeyRule> Add(List<KeyRule> rules, KeyRule r)
    {
        if (r.Type == "oneway" && r.From != null && r.To != null && !r.To.StartsWith("sp:")
            && rules.Any(x => x.Type == "oneway" && x.From == r.To && x.To == r.From))
            r = new KeyRule { Type = "swap", A = r.To, B = r.From };
        var src = Sources(r).ToHashSet();
        var list = rules.Where(x => !Sources(x).Any(src.Contains)).ToList();
        r.Id = rules.Count == 0 ? 1 : rules.Max(x => x.Id) + 1;
        list.Add(r);
        return list;
    }

    /// Source VK → target VK (0 = swallow) for the enabled rules. Rules with unknown or missing ids are skipped.
    public static Dictionary<int, int> BuildMap(IEnumerable<KeyRule> rules)
    {
        var m = new Dictionary<int, int>();
        static int? Src(string? id) => id == null || id.StartsWith("sp:") ? null : KeyIds.Vk(id) is int v and > 0 ? v : null;
        foreach (var r in rules.Where(r => r.Enabled))
        {
            if (r.Type == "swap" && Src(r.A) is int a && Src(r.B) is int b) { m[a] = b; m[b] = a; }
            else if (r.Type == "oneway" && Src(r.From) is int f && r.To != null && KeyIds.Vk(r.To) is int t) m[f] = t;
        }
        return m;
    }
}

/// Remembers what each held key was turned into, so its release (and auto-repeat) matches the press even if the
/// rules, the pause switch or the active keyboard change in between. Used only on the hook thread.
public sealed class HeldKeys
{
    const int Pass = -1; // decided on the first press: leave this key alone until it is released
    readonly Dictionary<int, int> sent = new();
    /// null = pass through, 0 = swallow, else send that VK. map null = key changes are off right now.
    /// The decision is made on the first press and kept for auto-repeat and the release, so a key pressed
    /// unchanged can't turn into a remapped release (that would leave the real key stuck down).
    public int? Down(int vk, IReadOnlyDictionary<int, int>? map)
    {
        if (!sent.TryGetValue(vk, out var t))
        {
            t = map != null && map.TryGetValue(vk, out var m) ? m : Pass;
            sent[vk] = t;
        }
        return t == Pass ? null : t;
    }
    public int? Up(int vk) => sent.Remove(vk, out var t) && t != Pass ? t : null;
    public bool IsHeld(int vk) => sent.TryGetValue(vk, out var t) && t != Pass;
    /// The hook will miss the real releases (an admin window or the secure desktop took the keyboard):
    /// returns the sent keys to release now; their real release and repeats then pass untouched.
    public List<int> ReleaseAll()
    {
        var up = sent.Values.Where(t => t > 0).ToList();
        foreach (var k in sent.Keys.ToList()) sent[k] = Pass;
        return up;
    }
}

public enum KeyAct { Pass, Swallow, Send, TogglePause }

/// Everything the keyboard hook decides for one physical (not injected) key event, in one testable place.
public sealed class KeyDecider
{
    const int VK_K = 0x4B;
    readonly HeldKeys held = new();
    bool pauseKeyDown;

    /// ctrl/alt = held as Windows sees them; map = null when key changes are off or another keyboard is in use;
    /// queueFull = the sender is backed up (fail-safe: new keys pass untouched, but releases of sent keys still go out).
    public (KeyAct Act, int Vk) Decide(int vk, bool down, bool ctrl, bool alt, IReadOnlyDictionary<int, int>? map, bool queueFull)
    {
        if (vk == VK_K && down && (pauseKeyDown || ctrl && alt))
        {
            if (pauseKeyDown) return (KeyAct.Swallow, 0); // auto-repeat of the shortcut
            pauseKeyDown = true;
            return (KeyAct.TogglePause, 0);
        }
        if (vk == VK_K && !down && pauseKeyDown) { pauseKeyDown = false; return (KeyAct.Swallow, 0); }
        if (down && queueFull && !held.IsHeld(vk)) return (KeyAct.Pass, 0);
        int? t = down ? held.Down(vk, map) : held.Up(vk);
        return t switch { null => (KeyAct.Pass, 0), 0 => (KeyAct.Swallow, 0), int v => (KeyAct.Send, v) };
    }
    public List<int> ReleaseAll() => held.ReleaseAll();
}

public static class KeySend
{
    /// KEYBDINPUT scan code and flags from MapVirtualKey(vk, MAPVK_VK_TO_VSC_EX): a 0xE0/0xE1 high byte means an
    /// extended key (KEYEVENTF_EXTENDEDKEY 1); KEYEVENTF_KEYUP is 2. Scan 0 (some media keys) sends the VK alone.
    public static (ushort scan, uint flags) Fields(uint scanEx, bool up) =>
        ((ushort)(scanEx & 0xFF), (up ? 2u : 0u) | ((scanEx >> 8) is 0xE0 or 0xE1 ? 1u : 0u));
}

public static class SelfTest
{
    public static int Run(TextWriter o)
    {
        int fails = 0;
        void Check(bool ok, string what) { o.WriteLine((ok ? "PASS " : "FAIL ") + what); if (!ok) fails++; }

        var w = new WheelScaler();
        Check(w.Scale(120, 1, false) == 120, "factor 1 passes delta through");
        Check(w.Scale(120, 2, false) == 240, "factor 2 doubles");
        Check(w.Scale(120, 1, true) == -120, "invert flips sign");
        w = new WheelScaler();
        int sum = 0; for (int i = 0; i < 10; i++) sum += w.Scale(3, 0.5, false);
        Check(sum == 15, "small deltas at 0.5 accumulate to 15 over 10 events");
        w = new WheelScaler();
        sum = 0; for (int i = 0; i < 4; i++) sum += w.Scale(-1, 0.25, false);
        Check(sum == -1, "negative fractions accumulate too");

        // Click shortcuts (Magic Mouse): hold keys + left/right click -> an action.
        const int CTRL = 0x11, SHIFT = 0x10, ALT = 0x12, WIN = 0x5B;
        static Func<int, bool> Held(params int[] k) => v => k.Contains(v);
        var ctrlMid = ClickRule.CtrlMiddle();
        var shiftBack = new ClickRule { Hold = new() { CTRL, SHIFT }, Action = "back" };
        var altKeys = new ClickRule { Hold = new() { ALT }, Button = "right", Action = "keys", Keys = new() { CTRL, 0x57 } };
        var crules = new List<ClickRule> { ctrlMid, shiftBack, altKeys };
        Check(ClickShortcuts.Norm(0xA2) == CTRL && ClickShortcuts.Norm(0xA5) == ALT && ClickShortcuts.Norm(0x5C) == WIN && ClickShortcuts.Norm(0xA1) == SHIFT && ClickShortcuts.Norm(0x41) == 0x41, "click keys: left/right modifiers count as one");
        Check(ClickShortcuts.Match(crules, "left", Held(CTRL)) == ctrlMid, "click: Ctrl + left matches the Ctrl rule");
        Check(ClickShortcuts.Match(crules, "left", Held(CTRL, SHIFT)) == shiftBack, "click: Ctrl + Shift picks the exact rule, not the Ctrl one");
        Check(ClickShortcuts.Match(crules, "left", Held()) == null && ClickShortcuts.Match(crules, "right", Held(CTRL)) == null, "click: plain clicks and other buttons pass");
        Check(ClickShortcuts.Match(crules, "left", Held(CTRL, 0x41)) == ctrlMid, "click: a held letter that no rule names does not block");
        Check(ClickShortcuts.Match(new() { new ClickRule { Hold = new() { CTRL, 0x5A }, Action = "back" } }, "left", Held(CTRL)) == null, "click: a rule's letter must be held too");
        Check(ClickShortcuts.Match(new() { new ClickRule { Hold = new() { CTRL }, Enabled = false } }, "left", Held(CTRL)) == null, "click: switched-off rule is skipped");
        Check(ClickShortcuts.Match(new() { new ClickRule { Hold = new(), Action = "back" } }, "left", Held()) == null, "click: a plain left click can never be taken over");
        Check(ClickShortcuts.Match(new() { new ClickRule { Hold = new(), Button = "right", Action = "back" } }, "right", Held()) != null, "click: a plain right click can");

        var cm = new ClickMapper();
        var dn = cm.Down(false, crules, false, Held(CTRL));
        Check(dn != null && dn.SequenceEqual(new[] { ClickOut.Mouse(ClickOut.MIDDLEDOWN) }), "click: Ctrl + left -> middle down");
        Check(cm.Up(false)!.SequenceEqual(new[] { ClickOut.Mouse(ClickOut.MIDDLEUP) }), "click: its release -> middle up, even with Ctrl let go");
        Check(cm.Up(false) == null && cm.Down(false, crules, false, Held()) == null && cm.Up(false) == null, "click: plain click and release pass untouched");
        Check(cm.Down(false, crules, true, Held())!.SequenceEqual(new[] { ClickOut.Mouse(ClickOut.RIGHTDOWN) }) && cm.Up(false)!.SequenceEqual(new[] { ClickOut.Mouse(ClickOut.RIGHTUP) }), "click: swapped buttons, left side gives right click");
        Check(cm.Down(false, crules, false, Held(CTRL, SHIFT))!.SequenceEqual(new[] { ClickOut.Mouse(ClickOut.XDOWN, 1) }) && cm.Up(false)!.SequenceEqual(new[] { ClickOut.Mouse(ClickOut.XUP, 1) }), "click: back is mouse button 4");
        var keysOut = cm.Down(true, crules, false, Held(ALT))!;
        Check(keysOut.SequenceEqual(new[] { ClickOut.Key(0xE8, false), ClickOut.Key(0xE8, true), ClickOut.Key(ALT, true), ClickOut.Key(CTRL, false), ClickOut.Key(0x57, false), ClickOut.Key(0x57, true), ClickOut.Key(CTRL, true), ClickOut.Key(ALT, false), ClickOut.Key(0xE8, false), ClickOut.Key(0xE8, true) }),
            "click: Alt + right -> Ctrl+W typed without Alt, Alt held again after, menu bar kept shut");
        Check(cm.Up(true)!.Count == 0, "click: the keys rule's release is swallowed");
        var dbl = cm.Down(false, new() { new ClickRule { Hold = new() { SHIFT }, Action = "double" } }, false, Held(SHIFT))!;
        Check(dbl.Count == 4 && dbl[0] == ClickOut.Mouse(ClickOut.LEFTDOWN) && dbl[3] == ClickOut.Mouse(ClickOut.LEFTUP) && cm.Up(false)!.Count == 0, "click: double click is two full clicks");
        Check(cm.Down(false, new() { new ClickRule { Hold = new() { WIN }, Action = "middle" } }, false, Held(WIN))!.First() == ClickOut.Key(0xE8, false), "click: with Win held, a mask key stops the Start menu opening");
        cm.Up(false);
        Check(ClickShortcuts.Describe(shiftBack) == "Ctrl + Shift + left click" && ClickShortcuts.ActionText(altKeys) == "Keys: Ctrl + W" && ClickShortcuts.ActionText(ctrlMid) == "Middle click", "click: rules read in plain words");
        Check(ClickShortcuts.Summary(true, new() { ctrlMid }) == "Ctrl + left click = middle click" && ClickShortcuts.Summary(true, crules) == "3 click shortcuts"
            && ClickShortcuts.Summary(false, crules) == "Click shortcuts off" && ClickShortcuts.Summary(true, new()) == "Click shortcuts off", "click: Home summary line");
        Check(Feedback.BugUrl("1.0.0", "10.0.19045.0") == "https://github.com/alexidk02/orchard/issues/new?template=bug.yml&version=Orchard%201.0.0%2C%20Windows%2010.0.19045.0"
            && Feedback.IdeaUrl == "https://github.com/alexidk02/orchard/issues/new?template=idea.yml", "feedback: bug form link carries the app and Windows versions");
        var mig = Path.Combine(Path.GetTempPath(), "orchard-selftest-" + Guid.NewGuid().ToString("N"));
        var oldF = Path.Combine(mig, "MagicMouseApp", "settings.json"); var newF = Path.Combine(mig, "Orchard", "settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(oldF)!); File.WriteAllText(oldF, "{\"PointerSpeed\":7}");
        Settings.CarryOver(oldF, newF);
        bool moved = File.Exists(newF) && File.ReadAllText(newF).Contains("7");
        File.WriteAllText(newF, "{\"PointerSpeed\":3}"); Settings.CarryOver(oldF, newF);
        Check(moved && File.ReadAllText(newF).Contains("3"), "rename: old settings are copied to the Orchard folder once, never over newer ones");
        Directory.Delete(mig, true);
        Check(ClickShortcuts.Sort(new() { 0x57, ALT, CTRL }).SequenceEqual(new[] { CTRL, ALT, 0x57 }), "click keys: modifiers first, in Ctrl Shift Alt Win order");
        Check(Settings.Parse("{}").ClickRules.Single().Hold.SequenceEqual(new[] { CTRL }) && Settings.Parse("{\"ClickRules\":null}").ClickRules.Count == 1 && Settings.Parse("{\"ClickRules\":[]}").ClickRules.Count == 0 && !Settings.Parse("{}").SwapButtons, "click: old settings get Ctrl + click = middle click; an emptied list stays empty");

        Check(DeviceName.IsMagicMouse(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0323&Col01#9&644d8e0"), "BT Magic Mouse path");
        Check(DeviceName.IsMagicMouse(@"\\?\HID#VID_05AC&PID_0323&MI_01&Col01#8&1"), "USB Magic Mouse path");
        Check(!DeviceName.IsMagicMouse(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0320&Col01"), "Magic Keyboard is not the mouse");
        Check(!DeviceName.IsMagicMouse(@"\\?\HID#VID_046D&PID_C077#7&1"), "Logitech mouse is not");
        Check(!DeviceName.IsMagicMouse(null), "null path");

        Check(DeviceName.IsMagicKeyboard(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0320&Col01#9&4d3229c&7&0000"), "BT Magic Keyboard path");
        Check(DeviceName.IsMagicKeyboard(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0320&Col02#9&4d3229c&7&0001"), "its vendor collection too");
        Check(DeviceName.IsMagicKeyboard(@"\\?\HID#VID_05AC&PID_0320&MI_00#8&1"), "USB Magic Keyboard path");
        Check(!DeviceName.IsMagicKeyboard(@"\\?\HID#{00001124-0000-1000-8000-00805f9b34fb}_VID&0001004c_PID&0323&Col01"), "Magic Mouse is not the keyboard");
        Check(!DeviceName.IsMagicKeyboard(@"\\?\HID#VID_0C45&PID_8016&MI_00#8&1f9c68"), "Sonix keyboard is not");
        Check(!DeviceName.IsMagicKeyboard(null), "null keyboard path");

        Check(KeyIds.Vk("lcmd") == 0x5B && KeyIds.Vk("sp:pgup") == 0x21 && KeyIds.Vk("sp:none") == 0, "key ids map to VKs");
        Check(KeyIds.Vk("fn") == null && KeyIds.Vk("nonsense") == null, "fn and unknown ids have no VK");
        Check(KeyIds.FromRaw(0x10, 0x2A, false) == "lshift" && KeyIds.FromRaw(0x10, 0x36, false) == "rshift", "key test: Raw Input shift tells left from right by scan code");
        Check(KeyIds.FromRaw(0x12, 0x38, false) == "lopt" && KeyIds.FromRaw(0x12, 0x38, true) == "ropt" && KeyIds.FromRaw(0x11, 0x1D, false) == "ctrl", "key test: Raw Input alt/ctrl tell left from right by E0");
        Check(KeyIds.FromRaw(0xB3, 0, false) == null && KeyIds.FromRaw(0xFF, 0, false) == null, "key test: keys not on the Magic Keyboard light nothing");
        Check(KeyLayout.Rows.SelectMany(r => r).Where(k => k.Id is not ("fn" or "eject")).All(k => KeyIds.FromRaw(KeyIds.Vk(k.Id)!.Value, 0, false) == k.Id), "key test: every drawn key except fn and eject lights from its own VK");

        var rules = KeyRules.Add(new(), new KeyRule { Type = "swap", A = "lcmd", B = "ctrl" });
        var map = KeyRules.BuildMap(rules);
        Check(map[0x5B] == 0xA2 && map[0xA2] == 0x5B, "swap maps both ways");
        rules = KeyRules.Add(rules, new KeyRule { Type = "oneway", From = "lcmd", To = "sp:home" });
        Check(rules.Count == 1 && rules[0].Type == "oneway", "new rule on a source removes the older swap");
        rules = KeyRules.Add(KeyRules.Add(new(), new KeyRule { Type = "oneway", From = "a", To = "b" }), new KeyRule { Type = "oneway", From = "b", To = "a" });
        Check(rules.Count == 1 && rules[0].Type == "swap", "A→B then B→A becomes one swap");
        Check(!KeyRules.BuildMap(new[] { new KeyRule { Type = "oneway", From = "caps", To = "esc", Enabled = false } }).ContainsKey(0x14), "disabled rule does nothing");
        Check(KeyRules.BuildMap(new[] { new KeyRule { Type = "oneway", From = "zzz", To = "esc" }, new KeyRule { Type = "swap", A = "a" } }).Count == 0, "unknown ids are skipped");
        Check(KeyRules.BuildMap(new[] { new KeyRule { Type = "oneway", From = "caps", To = "sp:none" } })[0x14] == 0, "sp:none turns a key off");

        var held = new HeldKeys(); map = KeyRules.BuildMap(KeyRules.Add(new(), new KeyRule { Type = "swap", A = "lcmd", B = "ctrl" }));
        Check(held.Down(0x5B, map) == 0xA2, "⌘ down sends Ctrl down");
        Check(held.Down(0x43, map) == null, "C passes, so ⌘+C is Ctrl+C");
        Check(held.Down(0x5B, map) == 0xA2, "auto-repeat keeps the first target");
        Check(held.Up(0x5B) == 0xA2, "held key releases what it pressed");
        Check(held.Down(0x5B, null) == null, "changes off: ⌘ passes");
        held.Down(0xA2, map);
        Check(held.Up(0xA2) == 0x5B, "release still mapped after changes went off mid-hold");
        Check(held.Up(0x41) == null, "release of a key never pressed passes");
        held = new HeldKeys();
        held.Down(0x5B, null);
        Check(held.Down(0x5B, map) == null && held.Up(0x5B) == null, "a key pressed while changes were off stays unchanged until released (no stuck Win)");
        held = new HeldKeys();
        held.Down(0x5B, map); held.Down(0x41, map); held.Down(0x14, new Dictionary<int, int> { [0x14] = 0 });
        Check(held.ReleaseAll().SequenceEqual(new[] { 0xA2 }), "admin window in front: every sent key is released (passed and turned-off keys need nothing)");
        Check(held.Down(0x5B, map) == null && held.Up(0x5B) == null, "after that, the real release and any repeats pass, so nothing is released twice");
        Check(held.ReleaseAll().Count == 0, "nothing held, nothing to release");
        var dec2 = new KeyDecider();
        dec2.Decide(0x5B, true, false, false, map, false);
        Check(dec2.ReleaseAll().SequenceEqual(new[] { 0xA2 }), "key decider hands out the keys to release");

        var dec = new KeyDecider();
        Check(dec.Decide(0x4B, true, true, true, null, false) == (KeyAct.TogglePause, 0), "Ctrl+Alt+K toggles the pause");
        Check(dec.Decide(0x4B, true, true, true, null, false) == (KeyAct.Swallow, 0), "holding Ctrl+Alt+K does not toggle again on auto-repeat");
        Check(dec.Decide(0x4B, false, true, true, null, false) == (KeyAct.Swallow, 0), "the K release after the shortcut is swallowed");
        Check(dec.Decide(0x4B, true, false, false, map, false) == (KeyAct.Pass, 0), "plain K passes");
        dec = new KeyDecider();
        Check(dec.Decide(0x5B, true, false, false, map, false) == (KeyAct.Send, 0xA2), "remapped key down is sent");
        Check(dec.Decide(0x5B, false, false, false, map, true) == (KeyAct.Send, 0xA2), "its release is sent even when the send queue is full");
        Check(dec.Decide(0x5B, true, false, false, map, true) == (KeyAct.Pass, 0) && dec.Decide(0x5B, false, false, false, map, false) == (KeyAct.Pass, 0), "queue full: a new key passes untouched, release too");

        Check(KeyboardBattery.Parse(new byte[] { 0x90, 0x04, 0x54 }, 3) == 84 && KeyboardBattery.Parse(new byte[] { 0x90, 0x04, 0x53 }, 3) == 83, "battery: report 0x90, third byte is the percent (real readings)");
        Check(KeyboardBattery.Parse(new byte[] { 0x91, 0x04, 0x54 }, 3) == null && KeyboardBattery.Parse(new byte[] { 0x90, 0x04 }, 2) == null && KeyboardBattery.Parse(new byte[] { 0x90, 0x04, 0xC8 }, 3) == null, "battery: other reports, short reads and values over 100 are ignored");
        var t0 = new DateTime(2026, 12, 6, 12, 0, 0);
        Check(BatteryAlert.Due(20, 20, true, null, t0, 4) && !BatteryAlert.Due(21, 20, true, null, t0, 4), "low battery: warns at the level, not above it");
        Check(!BatteryAlert.Due(10, 20, false, null, t0, 4) && !BatteryAlert.Due(null, 20, true, null, t0, 4), "low battery: switched off or no reading, no warning");
        Check(!BatteryAlert.Due(15, 20, true, t0, t0.AddHours(3.9), 4) && BatteryAlert.Due(15, 20, true, t0, t0.AddHours(4), 4), "low battery: reminds again after the chosen hours");
        Check(!BatteryAlert.Due(5, 20, true, t0, t0.AddDays(30), 0), "low battery: 'only once' never reminds");
        Check(!HomeLayouts.IsDesk(null) && !HomeLayouts.IsDesk("weird") && HomeLayouts.IsDesk("desk"), "home layout: only 'desk' means desk");
        Check(new Settings().HomeLayout == "cards" && Settings.Parse("{}").HomeLayout == "cards", "home layout: cards by default and for old settings files");
        Check(!new Settings().TutorialSeen && !Settings.Parse("{}").TutorialSeen && Settings.Parse("{\"TutorialSeen\":true}").TutorialSeen, "tour: not seen by default or in old settings files; seen is kept");
        Check(Tour.Steps.Length == 9 && Tour.Steps[^1].Target == "coffee", "tour: nine steps, ending on the coffee button");
        Check(Tour.Steps.All(s => s.Page is null or "home" or "mouse" or "remap" or "keytest" or "settings"), "tour: every step opens a real page");
        Check(Tour.Steps.All(s => s.Target == null || Tour.Targets.Contains(s.Target)), "tour: every lit-up part is one the window knows");
        Check(Tour.Steps.All(s => s.Title != "" && s.Text != ""), "tour: every step has a title and text");
        Check(FadeLayer.Ease(0) == 0 && FadeLayer.Ease(1) == 1 && FadeLayer.Ease(-1) == 0 && FadeLayer.Ease(2) == 1, "fade: starts at 0, ends at 1, stays inside");
        Check(Enumerable.Range(1, 20).All(i => FadeLayer.Ease(i / 20f) > FadeLayer.Ease((i - 1) / 20f)) && FadeLayer.Ease(0.5f) > 0.5f, "fade: always moving forward, faster at the start");
        var ico = Path.Combine(Path.GetTempPath(), "mm-selftest.ico");
        AppIconFile.Write(ico);
        bool icoOk = true;
        foreach (var px in AppIconFile.Sizes.Where(p => p < 256)) { using var i = new Icon(ico, px, px); icoOk &= i.Width == px; }
        var bytes = File.ReadAllBytes(ico); // System.Drawing never picks 256 px: check its directory entry (width 0 = 256) and PNG data instead
        int last = 6 + 16 * (AppIconFile.Sizes.Length - 1), at = BitConverter.ToInt32(bytes, last + 12);
        icoOk &= bytes[last] == 0 && bytes[at + 1] == (byte)'P' && bytes[at + 2] == (byte)'N';
        using (var i = new Icon(ico, 16, 16)) using (var bmp = i.ToBitmap()) icoOk &= bmp.GetPixel(0, 0).A == 0 && bmp.GetPixel(8, 8).A == 255; // round corner clear, middle solid
        File.Delete(ico);
        Check(icoOk, "app icon file has every size, transparent corners");

        TypingRun Run(string keys) { var r = new TypingRun(new[] { "the", "cat", "sat" }); foreach (var ch in keys) if (ch == '<') r.Back(); else r.Type(ch); return r; }
        Check(Run("the ").CorrectChars == 4 && Run("the ").Accuracy == 100, "typing: a right word counts its letters and space");
        Check(Run("thx ").CorrectChars == 0 && Run("thx ").Accuracy == 75, "typing: a wrong word counts nothing, 3 of 4 keys right");
        Check(Run("thx<e").Typed[0] == "the" && Run("thx<e ").CorrectChars == 4, "typing: backspace fixes the current word");
        Check(Run("  the").Current == 0 && Run("  the").Accuracy == 100, "typing: space on an empty word is ignored");
        Check(Run(new string('e', 30)).Typed[0].Length == 13, "typing: extra letters stop at word length + 10");
        Check(Run("the ca").CorrectChars == 6 && Run("the cx").CorrectChars == 4, "typing: the current word counts while it is still right");
        Check(Math.Abs(TypingRun.WpmOf(60, 30) - 24) < 0.001, "typing: 60 right letters in 30 s = 24 wpm");
        Check(new TypingRun().Words.Count >= 100 && new TypingRun().Words.All(w => w.All(char.IsLower)), "typing: plenty of random lowercase words");
        bool everyLetter = Enumerable.Range(1, 200).All(seed =>
        {
            var w = new TypingRun(seed: seed).Words;
            return Enumerable.Range(0, 3).All(b => w.Skip(b * TypingRun.Block).Take(TypingRun.Block).SelectMany(x => x).Distinct().Count() == 26);
        });
        Check(everyLetter, "typing: every block of words has all 26 letters (200 random runs)");
        Check(Enumerable.Range(1, 200).All(seed => { var w = new TypingRun(seed: seed).Words; return w.Zip(w.Skip(1)).All(p => p.First != p.Second); }), "typing: never the same word twice in a row");
        Check(Settings.Parse("{\"Rules\":null}").Rules.Count == 0, "settings with \"Rules\": null load with no rules");
        Check(Settings.Parse("{\"Rules\":[null,{\"Type\":\"swap\",\"A\":\"a\",\"B\":\"b\"}]}").Rules.Count == 1, "null rule entries are dropped");
        Check(Settings.Parse("not json").PointerSpeed == 10, "broken settings file gives defaults");

        var old = System.Text.Json.JsonSerializer.Deserialize<Settings>("{\"PointerSpeed\":12}")!;
        Check(old.Rules.Count == 0 && old.KeyChangesEnabled && old.PointerSpeed == 12, "old settings.json loads with no rules");
        Check(Engine.InputSize == (IntPtr.Size == 8 ? 40 : 28), "INPUT struct has the size Windows expects");
        Check(KeySend.Fields(0xE05B, false) == (0x5B, 1u), "extended scan code (left Win) sets the extended flag");
        Check(KeySend.Fields(0x001E, true) == (0x1E, 2u), "plain scan code on release sets only key-up");
        Check(KeySend.Fields(0, false) == (0, 0u), "media key with no scan code sends VK only");

        // Remap keys window (spec §3.3)
        Check(KeyLayout.Rows.SelectMany(r => r).Where(k => k.Id is not ("fn" or "eject")).All(k => KeyIds.Vk(k.Id) is > 0), "every drawn key except fn and eject can be remapped");
        Check(KeyLayout.Rows.SelectMany(r => r).Count() == 78, "ANSI Magic Keyboard has 78 keys");
        var swapRules = KeyRules.Add(new(), new KeyRule { Type = "swap", A = "lcmd", B = "ctrl" });
        Check(KeyLayout.Look("lcmd", swapRules) == new KeyLook(LookKind.Swap, true, "Ctrl") && KeyLayout.Look("ctrl", swapRules) == new KeyLook(LookKind.Swap, true, "Win"), "a swap shows on both keys");
        Check(KeyLayout.Look("caps", new List<KeyRule> { new KeyRule { Type = "oneway", From = "caps", To = "sp:end", Enabled = false } }) == new KeyLook(LookKind.OneWay, false, "End"), "a switched-off one-way rule shows as off");
        Check(KeyLayout.Look("a", swapRules).Kind == LookKind.None, "an unchanged key looks normal");
        Check(RemapText.Title(swapRules[0]) == "Left ⌘ command ⇄ ⌃ control" && RemapText.Detail(swapRules[0]) == "swapped with each other", "swap row text");
        Check(RemapText.Detail(new KeyRule { Type = "oneway", From = "caps", To = "esc" }) == "becomes Esc", "one-way row text");
        Check(RemapText.Status(null, null) == ("Drag a key onto another to swap them,", "or click a key to change just that one."), "idle status text");
        Check(RemapText.Status("lcmd", null) == ("What should Left ⌘ command do?", "Click the key it should act like, or pick one below. Click Left ⌘ command again to cancel."), "key picked status text");
        Check(RemapText.Status(null, "lcmd") == ("Drop it on the key to swap with.", "The two keys trade places."), "dragging status text");
        Check(RemapText.Aria("lcmd", swapRules) == "Left ⌘ command, swapped with Ctrl", "screen reader name of a swapped key");
        bool readable = true;
        foreach (bool dark in new[] { false, true })
            foreach (KeyState ks in Enum.GetValues<KeyState>())
            {
                var p = KeyPalette.For(dark, ks);
                if (Contrast.Ratio(p.Fore, p.Back) < 4.5 || Contrast.Ratio(p.Mark, p.Back) < 4.5) { readable = false; o.WriteLine($"     low contrast: dark={dark} {ks}"); }
            }
        Check(readable, "every key state is readable (4.5:1) in light and dark");

        o.WriteLine(fails == 0 ? "ALL PASS" : $"{fails} FAILED");
        return fails == 0 ? 0 : 1;
    }
}

/// Links to the app's GitHub issue forms (bug.yml and idea.yml in the public repo's .github/ISSUE_TEMPLATE).
public static class Feedback
{
    public const string Repo = "https://github.com/alexidk02/orchard";
    /// GitHub fills the form field with id "version" from the query, so reports say which app and Windows they came from.
    public static string BugUrl(string appVersion, string windows) =>
        Repo + "/issues/new?template=bug.yml&version=" + Uri.EscapeDataString($"Orchard {appVersion}, Windows {windows}");
    public const string IdeaUrl = Repo + "/issues/new?template=idea.yml";
}
