using System.Text.Json;
using Microsoft.Win32;

public sealed class Settings
{
    public int PointerSpeed { get; set; } = 10;      // Windows scale 1-20, 10 = default
    public bool EnhancePrecision { get; set; } = true;
    public int ScrollPercent { get; set; } = 100;    // 25-400
    public bool InvertScroll { get; set; }
    public bool CtrlClickMiddle { get; set; } = true;  // click shortcuts on/off (old name kept so settings files still load)
    public List<ClickRule> ClickRules { get; set; } = new() { ClickRule.CtrlMiddle() }; // missing in old files: Ctrl + click = middle click
    public bool SwapButtons { get; set; }             // Magic Mouse left and right click swapped
    public int? OtherSpeed { get; set; }             // other mice; null = take the Windows setting on first run
    public bool? OtherPrecision { get; set; }
    public bool KeyChangesEnabled { get; set; } = true; // Magic Keyboard key changes; Ctrl+Alt+K flips it
    public bool BatteryWarn { get; set; } = true;     // low keyboard battery warning
    public int BatteryWarnAt { get; set; } = 20;      // 5-50 %
    public int BatteryRemindHours { get; set; } = 4;  // 1, 4, 24, or 0 = only once
    public string HomeLayout { get; set; } = "cards"; // Home page look: "cards" or "desk"
    public bool TutorialSeen { get; set; }            // the guided tour has been finished or skipped
    public List<KeyRule> Rules { get; set; } = new();

    public static readonly string Dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Orchard");
    static readonly string OldFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MagicMouseApp", "settings.json"); // before the app was called Orchard

    /// First start after the rename: copy the old settings over, once. Never overwrites newer ones.
    public static void CarryOver(string oldFile, string newFile)
    {
        if (File.Exists(newFile) || !File.Exists(oldFile)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(newFile)!);
        File.Copy(oldFile, newFile);
    }
    static readonly string FilePath = Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        try { CarryOver(OldFile, FilePath); } catch { } // a failed copy just means defaults
        try { return Parse(File.ReadAllText(FilePath)); }
        catch { return new(); } // missing file: defaults
    }
    /// Broken JSON gives defaults; a null rule list or null entries (hand-edited file) are cleaned so the app still starts.
    public static Settings Parse(string json)
    {
        Settings s;
        try { s = JsonSerializer.Deserialize<Settings>(json) ?? new(); } catch { return new(); }
        s.Rules ??= new();
        s.Rules.RemoveAll(r => r == null);
        s.ClickRules ??= new() { ClickRule.CtrlMiddle() };
        s.ClickRules.RemoveAll(r => r == null || r.Hold == null || r.Keys == null);
        return s;
    }
    public void Save()
    {
        Directory.CreateDirectory(Dir);
        // Write a copy, then swap it in: a crash or power cut mid-save never leaves a half-written settings file.
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, FilePath, overwrite: true);
    }
}


static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--selftest")) return SelfTest.Run(Console.Out);
        if (args.Length > 1 && args[0] == "--icon") { AppIconFile.Write(args[1]); return 0; } // dev aid: remakes app.ico from the drawing

        if (args.Length > 1 && args[0] == "--shot") { MainForm.Animate = false; ApplicationConfiguration.Initialize(); using var dry = new Engine(Settings.Load(), live: false); return Shot(dry, args[1]); }
        using var single = new Mutex(true, "Orchard-single", out bool first);
        if (!first) { MessageBox.Show(MainForm.AppName + " is already running (see the tray icon)."); return 0; }

        ApplicationConfiguration.Initialize();
        // A surprise error shows a friendly note (and is logged) instead of .NET's crash box; the app keeps running.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, a) => Oops(a.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Engine.Log("crash: " + a.ExceptionObject);
        try { MainForm.CarryOverStartup(); } catch (Exception ex) { Engine.Log("startup entry: " + ex.Message); }
        using var engine = new Engine(Settings.Load());
        var form = new MainForm(engine, new KeyboardBattery());
        if (args.Contains("--hidden")) { form.Opacity = 0; form.Shown += (_, _) => { form.Hide(); form.Opacity = 1; }; }
        Application.Run(form);
        return 0;
    }

    static DateTime lastOops;
    static void Oops(Exception ex)
    {
        Engine.Log("error: " + ex);
        if (DateTime.Now - lastOops < TimeSpan.FromSeconds(30)) return; // one note, not a pile of them
        lastOops = DateTime.Now;
        var r = MessageBox.Show("Something went wrong, sorry. The app is still running.\n\nWould you like to report it? A short form opens on GitHub. The details are in log.txt in the settings folder, if you want to add them.",
            MainForm.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
        if (r == DialogResult.Yes) MainForm.OpenUrl(Feedback.BugUrl(Application.ProductVersion.Split('+')[0], Environment.OSVersion.Version.ToString()));
    }

    // Dev aid: `--shot file.png` saves a picture of every page and the tray popup (file.home.png, file.remap.png, ...)
    // with sample rules held in memory only, never saved, so the layout can be checked without clicking.
    static int Shot(Engine engine, string png)
    {
        var r = KeyRules.Add(new(), new KeyRule { Type = "swap", A = "lopt", B = "lcmd" });
        engine.S.Rules = KeyRules.Add(r, new KeyRule { Type = "swap", A = "ropt", B = "rcmd" });
        engine.S.TutorialSeen = true; // the tour gets its own pictures below
        engine.S.ClickRules = new() { ClickRule.CtrlMiddle(), new ClickRule { Hold = new() { 0x11, 0x10 }, Action = "back" }, new ClickRule { Hold = new() { 0x12 }, Button = "right", Action = "keys", Keys = new() { 0x11, 0x57 }, Enabled = false } };
        var f = new MainForm(engine, new KeyboardBattery()) { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0) };
        f.Show();
        for (int i = 0; i < 20; i++) { Application.DoEvents(); Thread.Sleep(50); } // let the battery reading arrive
        void Save(Control c, string tag)
        {
            Application.DoEvents();
            using var bmp = new Bitmap(c.Width, c.Height);
            c.DrawToBitmap(bmp, new Rectangle(Point.Empty, c.Size));
            bmp.Save(Path.ChangeExtension(png, "." + tag + ".png"));
        }
        foreach (var id in new[] { "home", "mouse", "remap", "keytest", "settings" }) { f.Go(id); Save(f, id); }
        f.Go("keytest"); // typing test mid-run (one right word, one with mistakes and extra letters) and its result
        static IEnumerable<Control> All(Control c) => c.Controls.Cast<Control>().SelectMany(x => All(x).Prepend(x));
        if (All(f).OfType<TypingBox>().FirstOrDefault() is TypingBox tb)
        {
            foreach (var ch in tb.Run.Words[0] + " " + tb.Run.Words[1][0] + "qq" + tb.Run.Words[1][1..] + "zz") tb.Run.Type(ch);
            tb.Focus(); tb.Invalidate(); Save(f, "keytest-typing");
            tb.Result = (72, 96, 30); tb.Invalidate(); Save(f, "keytest-result");
        }
        f.Go("settings"); // the bottom of Settings too
        if (All(f).OfType<SettingsPage>().FirstOrDefault()?.Parent is ScrollableControl sc) { sc.AutoScrollPosition = new Point(0, 10000); Save(f, "settings-bottom"); }
        var layout = engine.S.HomeLayout;
        engine.S.HomeLayout = HomeLayouts.IsDesk(layout) ? "cards" : "desk"; // the other Home layout too
        f.Go("home"); Save(f, "home-other"); engine.S.HomeLayout = layout;
        f.StartTour(); // every tour step (never ended here: ending saves the settings)
        for (int i = 0; i < Tour.Steps.Length; i++) { f.CurrentTour!.Show(i); Save(f.CurrentTour, $"tour{i + 1}"); } // the tour layer alone: DrawToBitmap gets the stacking order wrong
        var dlg = new ShortcutDialog(engine.S.ClickRules[2]) { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0) };
        dlg.Show(); Save(dlg, "shortcut"); dlg.Dispose();
        var dlg2 = new ShortcutDialog(new ClickRule { Hold = new() { 0x5A } }) { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, 0) };
        dlg2.Show(); Save(dlg2, "shortcut-warn"); dlg2.Dispose();
        var t = new TrayPopup(f) { Location = new Point(-5000, 0) };
        t.Show(); Save(t, "tray"); t.Dispose();
        f.Quit();
        return 0;
    }
}
