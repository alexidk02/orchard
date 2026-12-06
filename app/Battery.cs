// Magic Keyboard battery: its vendor collection (Col02) is readable from a normal app (found with a probe, 2026-12-05).
// Report 0x90 = [0x90, flags, percent]; the keyboard also sends it by itself when the level changes.
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

sealed class KeyboardBattery
{
    /// null = no keyboard found yet, or it went away.
    public int? Percent { get; private set; }
    public event Action? Changed; // raised on the battery thread

    public static int? Parse(byte[] b, int n) => n >= 3 && b[0] == 0x90 && b[2] <= 100 ? b[2] : null;

    public KeyboardBattery() => new Thread(Run) { IsBackground = true, Name = "keyboard battery" }.Start();

    void Set(int? p)
    {
        if (p == Percent) return;
        Percent = p;
        Changed?.Invoke();
    }

    void Run()
    {
        while (true)
        {
            try { Watch(); } catch (Exception ex) { Engine.Log("battery: " + ex.Message); }
            Set(null);
            Thread.Sleep(TimeSpan.FromSeconds(30)); // keyboard off or asleep: look again later
        }
    }

    void Watch()
    {
        var path = HidPaths().FirstOrDefault(p => DeviceName.IsMagicKeyboard(p) && p.Contains("col02", StringComparison.OrdinalIgnoreCase));
        if (path == null) return;
        using var h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_RW, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (h.IsInvalid) return;
        var b = new byte[3];
        b[0] = 0x90;
        if (HidD_GetInputReport(h, b, b.Length)) Set(Parse(b, 3));
        using var fs = new FileStream(h, FileAccess.Read, 1, false);
        var buf = new byte[64];
        int n;
        while ((n = fs.Read(buf, 0, buf.Length)) > 0) // blocks until the keyboard sends a report; throws when it disconnects
            if (Parse(buf, n) is int p) Set(p);
    }

    /// Device paths of every HID collection on the PC.
    static IEnumerable<string> HidPaths()
    {
        HidD_GetHidGuid(out var g);
        var set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
        var did = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>() };
        try
        {
            for (int i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref did); i++)
            {
                SetupDiGetDeviceInterfaceDetail(set, ref did, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                var buf = Marshal.AllocHGlobal(req);
                try
                {
                    Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6); // cbSize of SP_DEVICE_INTERFACE_DETAIL_DATA_W
                    if (SetupDiGetDeviceInterfaceDetail(set, ref did, buf, req, out _, IntPtr.Zero))
                        yield return Marshal.PtrToStringUni(buf + 4)!;
                }
                finally { Marshal.FreeHGlobal(buf); }
            }
        }
        finally { SetupDiDestroyDeviceInfoList(set); }
    }

    const int DIGCF_PRESENT = 2, DIGCF_DEVICEINTERFACE = 0x10;
    [StructLayout(LayoutKind.Sequential)] struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
    [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr h, int f);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref SP_DEVICE_INTERFACE_DATA did);
    [DllImport("setupapi.dll", CharSet = CharSet.Unicode)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA did, IntPtr buf, int size, out int req, IntPtr d);
    [DllImport("setupapi.dll")] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
    const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000, FILE_SHARE_RW = 3, OPEN_EXISTING = 3;
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetInputReport(SafeFileHandle h, byte[] b, int len);
}

static class BatteryAlert
{
    /// Warn when the level is at or under warnAt: the first time, then every remindHours (0 = only once).
    /// The caller clears lastWarned when the level goes back above warnAt (charged).
    public static bool Due(int? pct, int warnAt, bool on, DateTime? lastWarned, DateTime now, int remindHours) =>
        on && pct is int p && p <= warnAt && (lastWarned == null || remindHours > 0 && now - lastWarned >= TimeSpan.FromHours(remindHours));
}

static class HomeLayouts
{
    public static bool IsDesk(string? v) => v == "desk"; // anything else, old files included, is the cards layout
}
