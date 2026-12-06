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

public enum ClickAct { Pass, MiddleDown, MiddleUp }

/// Ctrl + left click on the Magic Mouse becomes a middle click. The matching left-up is turned into middle-up
/// even if Ctrl was released first, so no button is left stuck.
public sealed class CtrlClick
{
    bool active;
    public ClickAct LeftDown(bool enabled, bool ctrl, bool magic)
    {
        if (enabled && ctrl && magic) { active = true; return ClickAct.MiddleDown; }
        return ClickAct.Pass;
    }
    public ClickAct LeftUp()
    {
        if (!active) return ClickAct.Pass;
        active = false;
        return ClickAct.MiddleUp;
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

        var c = new CtrlClick();
        Check(c.LeftDown(true, true, true) == ClickAct.MiddleDown, "ctrl+click on Magic Mouse -> middle down");
        Check(c.LeftUp() == ClickAct.MiddleUp, "its release -> middle up");
        Check(c.LeftUp() == ClickAct.Pass, "a second release passes through");
        Check(c.LeftDown(true, false, true) == ClickAct.Pass, "plain click passes");
        Check(c.LeftUp() == ClickAct.Pass, "plain release passes");
        Check(c.LeftDown(true, true, false) == ClickAct.Pass, "ctrl+click on another mouse passes");
        Check(c.LeftDown(false, true, true) == ClickAct.Pass, "feature off passes");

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
