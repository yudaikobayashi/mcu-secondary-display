// What fingers on the display do on this PC, by the mode in the settings: gestures with an action each (Gestures),
// touches on the screen (TouchScreen), moving the mouse pointer (Trackpad), nothing (Off).
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace McuSecondaryDisplay;

interface IPad
{
    void Event(int what, int finger, int x, int y); // x, y: 0..799, 0..479 on the display
    void Keep(); // several times a second while nothing comes
    void Release();
}

static class Pad
{
    public const int Up = 0, Down = 1, Move = 2, Cancel = 3; // Cancel: forget this finger, it was not meant for us

    public static IPad For(string mode, Rectangle area) => mode switch
    {
        "touch" => new TouchScreen(area),
        "trackpad" => new Trackpad(),
        "off" => new Off(),
        _ => new Gestures(),
    };

    static readonly Dictionary<string, byte> Media = new()
    {
        ["play"] = 0xB3, ["next"] = 0xB0, ["previous"] = 0xB1, ["louder"] = 0xAF, ["quieter"] = 0xAE, ["mute"] = 0xAD,
    };
    public static readonly Dictionary<string, byte> Keys = MakeKeys();
    static readonly HashSet<byte> Extended = [0x2E, 0x2D, 0x24, 0x23, 0x21, 0x22, 0x25, 0x26, 0x27, 0x28, 0x5B];

    static Dictionary<string, byte> MakeKeys()
    {
        var k = new Dictionary<string, byte>
        {
            ["ctrl"] = 0x11, ["shift"] = 0x10, ["alt"] = 0x12, ["win"] = 0x5B, ["space"] = 0x20, ["enter"] = 0x0D, ["tab"] = 0x09,
            ["esc"] = 0x1B, ["backspace"] = 0x08, ["delete"] = 0x2E, ["insert"] = 0x2D, ["home"] = 0x24, ["end"] = 0x23,
            ["pageup"] = 0x21, ["pagedown"] = 0x22, ["left"] = 0x25, ["up"] = 0x26, ["right"] = 0x27, ["down"] = 0x28,
            ["printscreen"] = 0x2C,
        };
        for (int f = 1; f <= 24; f++)
            k["f" + f] = (byte)(0x6F + f);
        foreach (char c in "abcdefghijklmnopqrstuvwxyz0123456789")
            k[c.ToString()] = (byte)char.ToUpperInvariant(c);
        return k;
    }

    /// <summary>The name of a key in "keys ..." actions, by its Windows key code.</summary>
    public static string KeyName(int code)
    {
        foreach (var (name, v) in Keys)
            if (v == code)
                return name;
        return "0x" + code.ToString("x2");
    }

    [DllImport("user32.dll")] static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    static void Press(IEnumerable<byte> codes) // together, in that order, and let go
    {
        foreach (byte vk in codes)
            keybd_event(vk, 0, Extended.Contains(vk) ? 1u : 0u, 0);
        foreach (byte vk in codes.Reverse())
            keybd_event(vk, 0, Extended.Contains(vk) ? 3u : 2u, 0);
    }

    /// <summary>Does what an action of the settings says.</summary>
    public static void Act(string action)
    {
        int space = action.IndexOf(' ');
        string kind = space < 0 ? action : action[..space], what = space < 0 ? "" : action[(space + 1)..];
        Overlay.Show(action);
        try
        {
            if (kind == "media" && Media.TryGetValue(what, out byte vk))
                Press([vk]);
            else if (kind == "keys")
                Press(what.ToLowerInvariant().Split('+', StringSplitOptions.RemoveEmptyEntries)
                    .Select(n => Keys.TryGetValue(n, out byte k) ? k : Convert.ToByte(n, 16)).ToList());
            else if (kind == "run" && what != "")
                Process.Start(new ProcessStartInfo(what) { UseShellExecute = true })?.Dispose();
            else if (kind == "mode" && Settings.Modes.Contains(what))
                Settings.Put(mode: what);
        }
        catch (Exception e) when (e is FormatException or OverflowException or System.ComponentModel.Win32Exception or IOException) { }
        // a key nobody knows, a program that is not there any more
    }
}

/// <summary>One finger: a tap, two taps, holding still, a stroke to the left, right, up or down; the settings say
/// what each does. Volume follows the finger as far as it goes, anything else happens once.</summary>
sealed class Gestures : IPad
{
    const int Step = 40, Still = 30, Stroke = 100; // pixels of the display
    const double Hold = 0.6, Again = 0.3; // seconds
    int id = -1, x0, y0, far;
    int? from; // volume: where the last step was
    bool done;
    long t0, tapped;

    static string Action(string gesture) => Settings.Now.Gestures.GetValueOrDefault(gesture, "");
    static bool Follows(string action) => action is "media louder" or "media quieter";

    public void Event(int what, int finger, int x, int y)
    {
        if (what == Pad.Down && id < 0)
            (id, x0, y0, far, from, done, t0) = (finger, x, y, 0, null, false, Stopwatch.GetTimestamp());
        if (finger != id)
            return;
        if (what == Pad.Cancel)
        {
            id = -1;
            return;
        }
        int dx = x - x0, dy = y - y0;
        far = Math.Max(far, Math.Max(Math.Abs(dx), Math.Abs(dy)));
        string way = Math.Abs(dx) > Math.Abs(dy) ? (dx < 0 ? "left" : "right") : (dy < 0 ? "up" : "down");
        if (from == null && !done && far > Step && way is "up" or "down" && Follows(Action(way)))
            (from, done) = (y0, true);
        while (from != null && Math.Abs(y - from.Value) >= Step)
        {
            bool up = y < from;
            string action = Action(up ? "up" : "down");
            if (Follows(action)) // back the other way: only if that is volume too
                Pad.Act(action);
            from += up ? -Step : Step;
        }
        if (what != Pad.Up)
            return;
        id = -1;
        int big = Math.Max(Math.Abs(dx), Math.Abs(dy)), little = Math.Min(Math.Abs(dx), Math.Abs(dy));
        if (done)
            return;
        if (big > Stroke && big > 2 * little)
            Pad.Act(Action(way));
        else if (far < Still && Stopwatch.GetElapsedTime(t0).TotalSeconds < Hold)
        {
            if (Action("double tap") == "")
                Pad.Act(Action("tap"));
            else if (tapped != 0)
            {
                tapped = 0;
                Pad.Act(Action("double tap"));
            }
            else
                tapped = Stopwatch.GetTimestamp(); // a second one may follow: Keep decides
        }
    }

    public void Keep()
    {
        if (tapped != 0 && Stopwatch.GetElapsedTime(tapped).TotalSeconds > Again)
        {
            tapped = 0;
            Pad.Act(Action("tap"));
        }
        if (id >= 0 && !done && far < Still && Stopwatch.GetElapsedTime(t0).TotalSeconds > Hold)
        {
            done = true;
            Pad.Act(Action("hold"));
        }
    }

    public void Release() => id = -1;
}

/// <summary>One finger moves the mouse pointer by as much as it moves, faster when it is fast. A tap: a click.
/// Holding still: a click with the right button.</summary>
sealed class Trackpad : IPad
{
    int id = -1, x0, y0, lastX, lastY, far;
    bool done;
    long t0;

    public void Event(int what, int finger, int x, int y)
    {
        if (what == Pad.Down && id < 0)
            (id, x0, y0, lastX, lastY, far, done, t0) = (finger, x, y, x, y, 0, false, Stopwatch.GetTimestamp());
        if (finger != id)
            return;
        if (what == Pad.Cancel)
        {
            id = -1;
            return;
        }
        int dx = x - lastX, dy = y - lastY;
        (lastX, lastY) = (x, y);
        far = Math.Max(far, Math.Max(Math.Abs(x - x0), Math.Abs(y - y0)));
        if (far > 8 && (dx != 0 || dy != 0))
        {
            double k = 1.2 + Math.Min(Math.Max(Math.Abs(dx), Math.Abs(dy)), 40) / 20.0; // 1.2 to 3.2 times
            Pad.mouse_event(0x0001, (int)Math.Round(dx * k), (int)Math.Round(dy * k), 0, 0);
        }
        if (what != Pad.Up)
            return;
        id = -1;
        if (far <= 8 && !done && Stopwatch.GetElapsedTime(t0).TotalSeconds < 0.4)
        {
            Pad.mouse_event(0x0002, 0, 0, 0, 0);
            Pad.mouse_event(0x0004, 0, 0, 0, 0);
        }
    }

    public void Keep()
    {
        if (id < 0 || done || far > 8 || Stopwatch.GetElapsedTime(t0).TotalSeconds <= 0.6)
            return;
        done = true;
        Pad.mouse_event(0x0008, 0, 0, 0, 0);
        Pad.mouse_event(0x0010, 0, 0, 0, 0);
    }

    public void Release() => id = -1;
}

/// <summary>Fingers on the display are fingers on the part of the screen it shows.</summary>
sealed class TouchScreen : IPad
{
    const uint InRange = 0x2, InContact = 0x4, DownFlag = 0x10000, Update = 0x20000, UpFlag = 0x40000;

    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_INFO
    {
        public uint pointerType, pointerId, frameId, pointerFlags;
        public IntPtr sourceDevice, hwndTarget;
        public POINT ptPixelLocation, ptHimetricLocation, ptPixelLocationRaw, ptHimetricLocationRaw;
        public uint dwTime, historyCount;
        public int InputData;
        public uint dwKeyStates;
        public ulong PerformanceCount;
        public int ButtonChangeType;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct POINTER_TOUCH_INFO
    {
        public POINTER_INFO pointerInfo;
        public uint touchFlags, touchMask;
        public RECT rcContact, rcContactRaw;
        public uint orientation, pressure;
    }

    [DllImport("user32.dll")] static extern bool InitializeTouchInjection(uint max, uint mode);
    [DllImport("user32.dll")] static extern bool InjectTouchInput(uint count, [In] POINTER_TOUCH_INFO[] contacts);

    readonly Rectangle area;
    readonly Dictionary<int, Point> down = [];

    public TouchScreen(Rectangle area)
    {
        this.area = area;
        InitializeTouchInjection(10, 3); // no circles drawn under the fingers
    }

    void Send(int finger = -1, uint flags = 0)
    {
        if (down.Count == 0)
            return;
        var frame = new POINTER_TOUCH_INFO[down.Count];
        int k = 0;
        foreach (var (id, at) in down)
        {
            ref var c = ref frame[k++];
            (c.pointerInfo.pointerType, c.pointerInfo.pointerId) = (2, (uint)id); // PT_TOUCH
            c.pointerInfo.pointerFlags = id == finger ? flags : Update | InRange | InContact;
            c.pointerInfo.ptPixelLocation = new POINT { X = at.X, Y = at.Y };
            (c.touchMask, c.orientation, c.pressure) = (7, 90, 32000); // contact area, orientation, pressure
            c.rcContact = new RECT { Left = at.X - 2, Top = at.Y - 2, Right = at.X + 2, Bottom = at.Y + 2 };
        }
        InjectTouchInput((uint)frame.Length, frame);
    }

    public void Event(int what, int finger, int x, int y)
    {
        if (what is Pad.Up or Pad.Cancel)
        {
            if (down.ContainsKey(finger))
            {
                Send(finger, UpFlag);
                down.Remove(finger);
            }
            return;
        }
        bool isNew = !down.ContainsKey(finger);
        down[finger] = new Point(area.Left + x * area.Width / 800, area.Top + y * area.Height / 480);
        Send(isNew ? finger : -1, DownFlag | InRange | InContact);
    }

    public void Keep() => Send(); // Windows drops a touch it hears nothing about

    public void Release()
    {
        foreach (int finger in down.Keys.ToList())
        {
            Send(finger, UpFlag);
            down.Remove(finger);
        }
    }
}

sealed class Off : IPad
{
    public void Event(int what, int finger, int x, int y) { }
    public void Keep() { }
    public void Release() { }
}
