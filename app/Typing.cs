// Typing test on the Key test page: random common words, Monkeytype-style scoring.
using System.Drawing.Drawing2D;

/// The rules of one run: what was typed per word, and the score. No UI, so the selftest covers it.
sealed class TypingRun
{
    static readonly string[] Common = (
        "the be of and a to in he have it that for they with as not on she at by this we you do but from or which one would all " +
        "will there say who make when can more if no man out other so what time up go about than into could state only new year some " +
        "take come these know see use get like then first any work now may such give over think most even find day also after way many " +
        "must look before great back through long where much should well people down own just because good each those feel seem how high " +
        "too place little world very still nation hand old life tell write become here show house both between need mean call develop under " +
        "last right move thing general school never same another begin while number part turn real leave might want point form off child few " +
        "small since against ask late home interest large person end open public follow during present without again hold govern around " +
        "possible head consider word program problem however lead system set order eye plan run keep face fact group play stand increase " +
        "early course change help line city put close case force meet once water upon war build hear light unite live every country bring " +
        "center let side try provide continue name certain power pay result question study woman member until far night always service away " +
        "report something company week church toward start social room figure nature though young less enough almost read include president " +
        "just job major enjoy object judge jump quite quick quiet equal require next six box example expect fix size zero lazy prize amazing zone"
    ).Split(' ');
    static readonly string[][] WithLetter = Enumerable.Range('a', 26).Select(l => Common.Where(w => w.Contains((char)l)).ToArray()).ToArray();
    /// Every run of this many words has all 26 letters, so a normal 30 s test presses every letter key.
    public const int Block = 30;

    public readonly List<string> Words = new();
    public readonly List<string> Typed = new() { "" };
    public int Current => Typed.Count - 1;
    int keys, right;
    readonly Random rng;
    readonly IReadOnlyList<string>? fixedWords;

    public TypingRun(IReadOnlyList<string>? words = null, int seed = 0)
    {
        fixedWords = words;
        rng = seed == 0 ? new Random() : new Random(seed);
        if (words != null) Words.AddRange(words); else More();
    }

    void More()
    {
        while (Words.Count < Current + 120) AddBlock();
    }

    void AddBlock()
    {
        var block = new List<string>();
        foreach (var l in Enumerable.Range(0, 26).OrderBy(_ => rng.Next())) // first a word for each letter not covered yet
            if (!block.Any(w => w.Contains((char)('a' + l)))) block.Add(WithLetter[l][rng.Next(WithLetter[l].Length)]);
        while (block.Count < Block) block.Add(Common[rng.Next(Common.Length)]);
        do block = block.OrderBy(_ => rng.Next()).ToList(); // mix, and never the same word twice in a row
        while (block.Zip(block.Skip(1)).Any(p => p.First == p.Second) || Words.Count > 0 && Words[^1] == block[0]);
        Words.AddRange(block);
    }

    public void Type(char c)
    {
        if (Current >= Words.Count) return; // a fixed list ran out
        if (c == ' ')
        {
            if (Typed[^1].Length == 0) return; // space on an empty word does nothing
            keys++; right++;                   // the space itself is in the right place
            Typed.Add("");
            if (fixedWords == null) More();
            return;
        }
        var word = Words[Current];
        if (Typed[^1].Length >= word.Length + 10) return; // cap extra letters so a line can't run away
        int at = Typed[^1].Length;
        keys++; if (at < word.Length && word[at] == c) right++;
        Typed[^1] += c;
    }

    public void Back() { if (Typed[^1].Length > 0) Typed[^1] = Typed[^1][..^1]; }

    /// Letters of fully right words plus their spaces, and the current word while it is still a right prefix.
    public int CorrectChars
    {
        get
        {
            int n = 0;
            for (int i = 0; i < Current; i++) if (Typed[i] == Words[i]) n += Words[i].Length + 1;
            if (Current < Words.Count && Words[Current].StartsWith(Typed[^1], StringComparison.Ordinal)) n += Typed[^1].Length;
            return n;
        }
    }
    public int Accuracy => keys == 0 ? 100 : (int)Math.Round(100.0 * right / keys);
    public static double WpmOf(int chars, double seconds) => seconds <= 0 ? 0 : chars / 5.0 / (seconds / 60);
    public double Wpm(double seconds) => WpmOf(CorrectChars, seconds);
}

/// Shows a TypingRun: three lines of words, right letters in text colour, wrong ones red, a caret; or the result.
sealed class TypingBox : Control
{
    public TypingRun Run = new();
    public (int Wpm, int Accuracy, int Seconds)? Result;
    public event Action? Restart;
    static readonly Font Mono = new("Consolas", 16f), Big = new("Segoe UI", 30f, FontStyle.Bold);
    static Color Wrong => Theme.Dark ? Color.FromArgb(0xFF, 0x69, 0x61) : Color.FromArgb(0xD7, 0x00, 0x15);
    static Color Extra => Theme.Dark ? Color.FromArgb(0xA0, 0x41, 0x3C) : Color.FromArgb(0x9B, 0x1C, 0x1C);
    const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

    public TypingBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        AccessibleRole = AccessibleRole.Text; AccessibleName = "Typing test";
        Cursor = Cursors.IBeam;
    }
    protected override bool IsInputKey(Keys k) => true; // Tab, arrows and the rest stay here
    protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Tab) { e.Handled = true; Restart?.Invoke(); } base.OnKeyDown(e); }
    protected override void OnMouseDown(MouseEventArgs e) { Focus(); base.OnMouseDown(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics; g.Clear(BackColor);
        if (Result is { } r) { PaintResult(g, r); return; }
        int cw = TextRenderer.MeasureText(g, "m", Mono, Size.Empty, Flags).Width, lh = (int)(Mono.GetHeight(g) * 1.6f);
        var run = Run;

        // lay words out in lines; a word shows its extra typed letters too
        var place = new List<(int Line, int X)>();
        int line = 0, x = 0;
        for (int i = 0; i < run.Words.Count && line <= LineOf(place, run.Current) + 3; i++)
        {
            int len = Math.Max(run.Words[i].Length, i <= run.Current ? run.Typed[i].Length : 0) * cw;
            if (x > 0 && x + len > Width) { line++; x = 0; }
            place.Add((line, x)); x += len + cw;
        }
        int first = Math.Max(0, LineOf(place, run.Current) - 1); // keep the current line second once past the first
        int top = (Height - 3 * lh) / 2 + (lh - Mono.Height) / 2;
        for (int i = 0; i < place.Count; i++)
        {
            int ln = place[i].Line - first;
            if (ln < 0 || ln > 2) continue;
            string word = run.Words[i], typed = i <= run.Current ? run.Typed[i] : "";
            int y = top + ln * lh;
            for (int j = 0; j < Math.Max(word.Length, typed.Length); j++)
            {
                Color c = j >= typed.Length ? Theme.Sub : j >= word.Length ? Extra : typed[j] == word[j] ? Theme.Text : Wrong;
                string ch = (j < word.Length ? word[j] : typed[j]).ToString(); // a wrong letter shows the one that was due, in red
                TextRenderer.DrawText(g, ch, Mono, new Point(place[i].X + j * cw, y), c, Flags);
            }
            if (i == run.Current && Focused)
                using (var caret = new SolidBrush(Theme.Accent))
                    g.FillRectangle(caret, place[i].X + typed.Length * cw - 1, y - lh / 10, Math.Max(2, cw / 6), Mono.Height + lh / 5);
        }
        if (!Focused)
        {
            using var veil = new SolidBrush(Color.FromArgb(170, BackColor));
            g.FillRectangle(veil, ClientRectangle);
            TextRenderer.DrawText(g, "Click here or press Tab to start typing", Fonts.Row, ClientRectangle, Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    static int LineOf(List<(int Line, int X)> place, int i) => i < place.Count ? place[i].Line : place.Count > 0 ? place[^1].Line : 0;

    void PaintResult(Graphics g, (int Wpm, int Accuracy, int Seconds) r)
    {
        var big = $"{r.Wpm} wpm";
        int S(int v) => v * DeviceDpi / 96;
        var sz = TextRenderer.MeasureText(g, big, Big);
        int y = (Height - sz.Height - S(56)) / 2;
        TextRenderer.DrawText(g, big, Big, new Point((Width - sz.Width) / 2, y), Theme.AccentText);
        TextRenderer.DrawText(g, $"{r.Accuracy}% accuracy  ·  {r.Seconds} s", Fonts.Row, new Rectangle(0, y + sz.Height, Width, S(28)), Theme.Text, TextFormatFlags.HorizontalCenter);
        TextRenderer.DrawText(g, "Press Tab or Restart to go again", Fonts.Hint, new Rectangle(0, y + sz.Height + S(28), Width, S(24)), Theme.Sub, TextFormatFlags.HorizontalCenter);
    }
}
