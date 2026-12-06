// Windows side: Raw Input tells which mouse is moving, a low-level hook rewrites wheel and Ctrl+click,
// and the global pointer speed is switched while the Magic Mouse is the active device.
using System.Collections.Concurrent;
using System.Runtime.InteropServices;

public sealed class Engine : NativeWindow, IDisposable
{
    public Settings S;
    public event Action<bool>? ActiveChanged;
    volatile bool magicActive;
    public bool MagicActive => magicActive;

    readonly WheelScaler vWheel = new(), hWheel = new();
    readonly ClickMapper clicks = new();
    static readonly List<ClickRule> NoClickRules = new();
    // Keys held as Windows sees them (modifiers as one, ClickShortcuts.Norm), for click shortcuts; hook thread only.
    readonly bool[] held = new bool[256];
    readonly Dictionary<IntPtr, bool> isMagic = new();
    readonly HookProc proc;
    IntPtr hook;
    uint hookThreadId;
    readonly Thread hookThread, sendThread;
    readonly BlockingCollection<INPUT> outbox = new();
    internal static int InputSize => Marshal.SizeOf<INPUT>();

    // Magic Keyboard: key changes are on while it is the last keyboard typed on (spec §1.5).
    public event Action<bool>? KeyboardActiveChanged; // raised on the UI thread (Raw Input window)
    public event Action? KeyChangesToggled;           // raised on the hook thread (Ctrl+Alt+K); subscribers marshal
    volatile bool keyboardActive;
    public bool KeyboardActive => keyboardActive;
    /// Key test page: each Magic Keyboard key press (vk, scan, E0), on the UI thread. While Testing, key changes rest
    /// so every key reaches Raw Input (a remapped key never does).
    public event Action<int, int, bool>? MagicKeyDown;
    public volatile bool Testing;
    readonly Dictionary<IntPtr, bool> isAppleKeyboard = new();
    volatile Dictionary<int, int> keyMap = new();      // replaced as a whole by Reapply, never mutated
    readonly KeyDecider keys = new(); // hook thread only
    // Admin windows and the secure desktop (Ctrl+Alt+Del, UAC, lock) hide keys from the hook and refuse our SendInput,
    // so a key held into one would stay down: release what we hold, and send those releases once a normal window is back.
    readonly WinEventProc wproc;
    readonly List<int> pendingUps = new(); // hook thread only
    static readonly bool weAreAdmin = Environment.IsPrivilegedProcess;
    volatile bool altDown;
    const long OurTag = 0x4D4D4B42; // dwExtraInfo on our own key events
    // Ctrl state from our own keyboard hook: GetAsyncKeyState read on the hook thread always returned false.
    readonly HookProc kproc;
    IntPtr khook;
    volatile bool ctrlDown;
    // Diagnostic log (%APPDATA%\MagicMouseApp\log.txt), written off the hook thread.
    static readonly BlockingCollection<string> logq = StartLog();
    static BlockingCollection<string> StartLog()
    {
        var q = new BlockingCollection<string>();
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MagicMouseApp", "log.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        new Thread(() => { foreach (var s in q.GetConsumingEnumerable()) try { File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {s}{Environment.NewLine}"); } catch { } }) { IsBackground = true }.Start();
        return q;
    }
    internal static void Log(string s) => logq.TryAdd(s);
    readonly int otherSpeed; readonly int[] otherAccel = new int[3];

    /// live false: settings only, no hooks and no Raw Input (for --shot pictures while the real app runs).
#pragma warning disable CS8618 // dry engine (--shot) leaves the hook fields unset; Dispose checks hookThread
    public Engine(Settings s, bool live = true)
#pragma warning restore CS8618
    {
        S = s;
        // The user's normal Windows values, used for every other mouse and restored on exit.
        // Read from the saved profile, not the live value: if a previous run was killed while the Magic Mouse
        // was active, the live value is still the Magic Mouse speed and every other mouse would inherit it.
        SystemParametersInfo(SPI_GETMOUSESPEED, 0, out otherSpeed, 0);
        SystemParametersInfo(SPI_GETMOUSE, 0, otherAccel, 0);
        using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Mouse"))
        {
            int Reg(string name, int fallback) => int.TryParse(k?.GetValue(name) as string, out var v) ? v : fallback;
            otherSpeed = Math.Clamp(Reg("MouseSensitivity", otherSpeed), 1, 20);
            otherAccel[0] = Reg("MouseThreshold1", otherAccel[0]);
            otherAccel[1] = Reg("MouseThreshold2", otherAccel[1]);
            otherAccel[2] = Reg("MouseSpeed", otherAccel[2]);
        }
        Log($"windows mouse settings: speed {otherSpeed}, precision {otherAccel[2]}");
        S.OtherSpeed ??= otherSpeed;
        S.OtherPrecision ??= otherAccel[2] != 0;

        if (!live) return;
        CreateHandle(new CreateParams());
        keyMap = KeyRules.BuildMap(S.Rules);
        var rid = new[]
        {
            new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 2, dwFlags = RIDEV_INPUTSINK, hwndTarget = Handle }, // mice
            new RAWINPUTDEVICE { usUsagePage = 1, usUsage = 6, dwFlags = RIDEV_INPUTSINK, hwndTarget = Handle }, // keyboards
        };
        if (!RegisterRawInputDevices(rid, (uint)rid.Length, Marshal.SizeOf<RAWINPUTDEVICE>()))
            throw new InvalidOperationException("RegisterRawInputDevices failed " + Marshal.GetLastWin32Error());

        // The hook lives on its own thread with its own message loop, so a busy UI thread can never stall the mouse.
        // Injection runs on a third thread, so the hook callback only queues work and returns at once.
        proc = HookCallback;
        kproc = KeyCallback;
        wproc = WindowSwitched;
        var ready = new ManualResetEventSlim();
        string? err = null;
        hookThread = new Thread(() =>
        {
            hookThreadId = GetCurrentThreadId();
            hook = SetWindowsHookEx(WH_MOUSE_LL, proc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) err = "SetWindowsHookEx failed " + Marshal.GetLastWin32Error();
            khook = SetWindowsHookEx(WH_KEYBOARD_LL, kproc, GetModuleHandle(null), 0);
            if (khook == IntPtr.Zero) err ??= "keyboard hook failed " + Marshal.GetLastWin32Error();
            // Window and desktop switches, delivered on this thread (same thread as the key hook, so `keys` needs no lock).
            var fg = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, wproc, 0, 0, 0);
            var ds = SetWinEventHook(EVENT_SYSTEM_DESKTOPSWITCH, EVENT_SYSTEM_DESKTOPSWITCH, IntPtr.Zero, wproc, 0, 0, 0);
            ready.Set();
            if (err != null) return;
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref msg); DispatchMessage(ref msg); }
            UnhookWinEvent(fg); UnhookWinEvent(ds);
            UnhookWindowsHookEx(hook);
            UnhookWindowsHookEx(khook);
        }) { IsBackground = true, Name = "mouse hook" };
        hookThread.Start();
        ready.Wait();
        if (err != null) throw new InvalidOperationException(err);

        sendThread = new Thread(() => { foreach (var i in outbox.GetConsumingEnumerable()) Send(i); })
        { IsBackground = true, Name = "input sender" };
        sendThread.Start();
    }

    /// Call after the settings change so a new speed applies right away.
    public void Reapply() { keyMap = KeyRules.BuildMap(S.Rules); ApplyPointer(magicActive); }

    void ApplyPointer(bool magic) =>
        SetPointer(magic ? S.PointerSpeed : S.OtherSpeed ?? otherSpeed, magic ? S.EnhancePrecision : S.OtherPrecision ?? otherAccel[2] != 0);

    void SetPointer(int speed, bool precision)
    {
        // fWinIni 0: nothing written to the profile (a crash can't keep the app's speeds) and no
        // WM_SETTINGCHANGE broadcast, which blocks until every window answers.
        SystemParametersInfo(SPI_SETMOUSESPEED, 0, (IntPtr)speed, 0);
        var accel = (int[])otherAccel.Clone();
        if (precision && accel[2] == 0) { accel[0] = 6; accel[1] = 10; }
        accel[2] = precision ? 1 : 0;
        SystemParametersInfo(SPI_SETMOUSE, 0, accel, 0);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WM_INPUT)
        {
            uint size = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
            if (GetRawInputData(m.LParam, RID_HEADER, out var h, ref size, (uint)Marshal.SizeOf<RAWINPUTHEADER>()) != unchecked((uint)-1)
                && h.hDevice != IntPtr.Zero) // hDevice 0 = injected input (ours included), ignore
            {
                if (h.dwType == RIM_TYPEMOUSE)
                {
                    bool magic = IsDevice(h.hDevice, isMagic, DeviceName.IsMagicMouse);
                    if (magic != magicActive) { magicActive = magic; ApplyPointer(magic); ActiveChanged?.Invoke(magic); }
                }
                else if (h.dwType == RIM_TYPEKEYBOARD)
                {
                    // shortcut: Raw Input arrives after the low-level hook and never for keys the hook blocks, so a keyboard switch is only noticed on a key that is not remapped (spec §4.1, accepted by the user). Interception would be exact but locks all input after Bluetooth reconnects.
                    bool apple = IsDevice(h.hDevice, isAppleKeyboard, DeviceName.IsMagicKeyboard);
                    if (apple != keyboardActive) { keyboardActive = apple; Log($"keyboard in use: {(apple ? "Magic Keyboard" : "other")}"); KeyboardActiveChanged?.Invoke(apple); }
                    if (apple && MagicKeyDown != null)
                    {
                        uint full = 0, hs = (uint)Marshal.SizeOf<RAWINPUTHEADER>();
                        GetRawInputData(m.LParam, RID_INPUT, null, ref full, hs);
                        var buf = new byte[full];
                        // RAWKEYBOARD after the header: MakeCode, Flags (1 = up, 2 = E0), Reserved, VKey
                        if (full > 0 && GetRawInputData(m.LParam, RID_INPUT, buf, ref full, hs) == full && (BitConverter.ToUInt16(buf, (int)hs + 2) & 1) == 0)
                            MagicKeyDown(BitConverter.ToUInt16(buf, (int)hs + 6), BitConverter.ToUInt16(buf, (int)hs), (BitConverter.ToUInt16(buf, (int)hs + 2) & 2) != 0);
                    }
                }
            }
        }
        base.WndProc(ref m);
    }

    bool IsDevice(IntPtr dev, Dictionary<IntPtr, bool> cache, Func<string?, bool> test)
    {
        if (cache.TryGetValue(dev, out var v)) return v;
        uint chars = 0;
        GetRawInputDeviceInfo(dev, RIDI_DEVICENAME, IntPtr.Zero, ref chars);
        var buf = Marshal.AllocHGlobal((int)chars * 2 + 2);
        try
        {
            string? name = GetRawInputDeviceInfo(dev, RIDI_DEVICENAME, buf, ref chars) > 0 ? Marshal.PtrToStringUni(buf) : null;
            bool m = test(name);
            if (name != null) cache[dev] = m; // no name yet (device restarting): ask again next time
            Log($"device {dev}: match={m} name={name ?? "(none)"}");
            return m;
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    // Runs on the hook thread. Must return fast: Windows drops the hook if it takes longer than ~1 s.
    IntPtr HookCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var d = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            bool injected = (d.flags & LLMHF_INJECTED) != 0;
            int msg = (int)wParam;
            // shortcut: "which mouse" is the last device Raw Input saw move; a click with no movement right after switching mice can be attributed to the previous mouse. Upgrade: a filter driver.
            // Fail safe: if the sender thread is stuck (queue backing up), stop rewriting and let input through untouched.
            if (!injected && outbox.Count < 16)
            {
                if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN)
                {
                    // Click shortcuts and the left/right swap: Magic Mouse only, and paused with the key changes (Ctrl+Alt+K).
                    var outs = magicActive && S.KeyChangesEnabled
                        ? clicks.Down(msg == WM_RBUTTONDOWN, S.CtrlClickMiddle ? S.ClickRules : NoClickRules, S.SwapButtons, vk => held[vk])
                        : null;
                    if (outs != null) { foreach (var o in outs) outbox.Add(o.IsKey ? Key(o.Vk, o.Up) : Mouse(o.Flags, o.Data)); return 1; }
                }
                else if (msg is WM_LBUTTONUP or WM_RBUTTONUP)
                {
                    if (clicks.Up(msg == WM_RBUTTONUP) is List<ClickOut> outs) { foreach (var o in outs) outbox.Add(o.IsKey ? Key(o.Vk, o.Up) : Mouse(o.Flags, o.Data)); return 1; }
                }
                else if ((msg == WM_MOUSEWHEEL || msg == WM_MOUSEHWHEEL) && magicActive
                         && (S.ScrollPercent != 100 || S.InvertScroll))
                {
                    int delta = (short)(d.mouseData >> 16);
                    bool vertical = msg == WM_MOUSEWHEEL;
                    int outDelta = (vertical ? vWheel : hWheel).Scale(delta, S.ScrollPercent / 100.0, S.InvertScroll);
                    if (outDelta != 0) outbox.Add(Mouse(vertical ? MOUSEEVENTF_WHEEL : MOUSEEVENTF_HWHEEL, outDelta));
                    return 1;
                }
            }
        }
        return CallNextHookEx(hook, code, wParam, lParam);
    }

    // Runs on the hook thread: remaps Magic Keyboard keys, handles Ctrl+Alt+K, and tracks Ctrl/Alt as Windows sees them.
    IntPtr KeyCallback(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            int vk = (int)k.vkCode, msg = (int)wParam;
            bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN, up = msg == WM_KEYUP || msg == WM_SYSKEYUP;
            // Our own and other tools' injected keys pass untouched, so nothing is remapped twice (no loops).
            if ((k.flags & LLKHF_INJECTED) == 0 && (down || up))
            {
                var (act, t) = keys.Decide(vk, down, ctrlDown, altDown, keyboardActive && S.KeyChangesEnabled && !Testing ? keyMap : null, outbox.Count >= 16);
                switch (act)
                {
                    case KeyAct.TogglePause: S.KeyChangesEnabled = !S.KeyChangesEnabled; KeyChangesToggled?.Invoke(); return 1;
                    case KeyAct.Swallow: return 1;
                    // The swallowed key never reaches Windows; the injected one comes back through this hook and is tracked then.
                    case KeyAct.Send: outbox.Add(Key(t, up)); return 1;
                }
            }
            if (vk is 0x11 or 0xA2 or 0xA3) { if (down) ctrlDown = true; else if (up) ctrlDown = false; }
            if (vk is > 0 and < 256) { int n = ClickShortcuts.Norm(vk); if (down) held[n] = true; else if (up) held[n] = false; }
            if (vk is 0x12 or 0xA4 or 0xA5) { if (down) altDown = true; else if (up) altDown = false; }
        }
        return CallNextHookEx(khook, code, wParam, lParam);
    }

    void WindowSwitched(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time)
    {
        var front = GetForegroundWindow(); // 0 while the secure desktop is up
        if (!Reachable(front))
        {
            var ups = keys.ReleaseAll();
            Array.Clear(held); // key-ups get lost behind admin windows and the secure desktop
            if (ups.Count > 0) { pendingUps.AddRange(ups); Log($"admin window or secure desktop: {ups.Count} held key(s) released once a normal window is back"); }
        }
        else if (pendingUps.Count > 0)
        {
            foreach (var vk in pendingUps) outbox.Add(Key(vk, true));
            pendingUps.Clear();
        }
    }

    static bool Reachable(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        if (weAreAdmin) return true;
        GetWindowThreadProcessId(hwnd, out uint pid);
        var p = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (p == IntPtr.Zero) return false; // can't even look: treat as admin
        try
        {
            if (!OpenProcessToken(p, TOKEN_QUERY, out var tok)) return false;
            try { return GetTokenInformation(tok, TokenElevation, out int elevated, 4, out _) && elevated == 0; }
            finally { CloseHandle(tok); }
        }
        finally { CloseHandle(p); }
    }

    static INPUT Mouse(uint flags, int data) =>
        new() { type = INPUT_MOUSE, u = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = unchecked((uint)data) } } };

    static INPUT Key(int vk, bool up)
    {
        var (scan, flags) = KeySend.Fields(MapVirtualKey((uint)vk, MAPVK_VK_TO_VSC_EX), up);
        return new() { type = INPUT_KEYBOARD, u = new InputUnion { ki = new KEYBDINPUT { wVk = (ushort)vk, wScan = scan, dwFlags = flags, extra = (IntPtr)OurTag } } };
    }

    static void Send(INPUT i)
    {
        uint n = SendInput(1, new[] { i }, Marshal.SizeOf<INPUT>());
        if (n == 0) Log(i.type == INPUT_MOUSE
            ? $"SendInput failed mouse flags=0x{i.u.mi.dwFlags:X} err {Marshal.GetLastWin32Error()}"
            : $"SendInput failed key vk=0x{i.u.ki.wVk:X2} flags=0x{i.u.ki.dwFlags:X} err {Marshal.GetLastWin32Error()}");
    }

    public void Dispose()
    {
        if (hookThread == null) return; // not live
        PostThreadMessage(hookThreadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        hookThread.Join(1000);
        outbox.CompleteAdding();
        SetPointer(otherSpeed, otherAccel[2] != 0); // give the Windows settings back
        DestroyHandle();
    }

    // ---- Win32 ----
    const int WH_MOUSE_LL = 14, WH_KEYBOARD_LL = 13, WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105, WM_QUIT = 0x12, WM_INPUT = 0xFF, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205, WM_MOUSEWHEEL = 0x20A, WM_MOUSEHWHEEL = 0x20E;
    const uint LLMHF_INJECTED = 1, RIDEV_INPUTSINK = 0x100, RID_HEADER = 0x10000005, RIM_TYPEMOUSE = 0, RIM_TYPEKEYBOARD = 1, RIDI_DEVICENAME = 0x20000007;
    const uint LLKHF_INJECTED = 0x10, INPUT_MOUSE = 0, INPUT_KEYBOARD = 1, MAPVK_VK_TO_VSC_EX = 4;    const uint MOUSEEVENTF_MIDDLEDOWN = 0x20, MOUSEEVENTF_MIDDLEUP = 0x40, MOUSEEVENTF_WHEEL = 0x800, MOUSEEVENTF_HWHEEL = 0x1000;
    const int VK_CONTROL = 0x11;
    const uint SPI_GETMOUSE = 3, SPI_SETMOUSE = 4, SPI_GETMOUSESPEED = 0x70, SPI_SETMOUSESPEED = 0x71;

    delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [StructLayout(LayoutKind.Sequential)] struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr extra; }
    // The union is its own struct so it lands at the right alignment on both x64 (offset 8) and x86 (offset 4).
    [StructLayout(LayoutKind.Explicit)] struct InputUnion { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public InputUnion u; }
    [StructLayout(LayoutKind.Sequential)] struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public UIntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }
    [StructLayout(LayoutKind.Sequential)] struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice, wParam; }
    [StructLayout(LayoutKind.Sequential)] struct MSG { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int ptX, ptY; }

    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, HookProc fn, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll")] static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll")] static extern bool PostThreadMessage(uint thread, int msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] inputs, int size);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] static extern uint MapVirtualKey(uint code, uint mapType);
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint n, int size);
    delegate void WinEventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);
    const uint EVENT_SYSTEM_FOREGROUND = 0x0003, EVENT_SYSTEM_DESKTOPSWITCH = 0x0020, PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, TOKEN_QUERY = 0x0008;
    const int TokenElevation = 20;
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEventProc fn, uint pid, uint tid, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr tok);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr tok, int cls, out int info, int len, out int retLen);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, out RAWINPUTHEADER data, ref uint size, uint headerSize);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr h, uint cmd, byte[]? data, ref uint size, uint headerSize);
    const uint RID_INPUT = 0x10000003;
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, IntPtr data, ref uint size);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint p, out int v, uint w);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint p, int[] v, uint w);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint a, uint p, IntPtr v, uint w);
}
