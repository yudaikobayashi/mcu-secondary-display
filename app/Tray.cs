// The icon in the notification area and its menu: Screen (send the screen or not), what fingers do, Settings,
// Start with Windows, Quit.
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace McuSecondaryDisplay;

sealed class Tray : ApplicationContext
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static readonly (string mode, string label)[] Modes =
        [("gestures", "Gestures"), ("touch", "Touch Screen"), ("trackpad", "Trackpad"), ("off", "Off")];
    readonly NotifyIcon icon;
    readonly Screen screen = new();
    SettingsForm? form;

    static string Command => $"\"{Environment.ProcessPath}\"";

    public Tray()
    {
        var menu = new ContextMenuStrip();
        var show = new ToolStripMenuItem("Screen", null, (_, _) => { if (screen.On) screen.Stop(); else screen.Start(); });
        menu.Items.Add(show);
        menu.Items.Add(new ToolStripSeparator());
        var modes = Modes.Select(m => new ToolStripMenuItem(m.label, null, (_, _) => Settings.Put(mode: m.mode)) { Tag = m.mode }).ToArray();
        menu.Items.AddRange(modes);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Settings", null, (_, _) => OpenSettings());
        var start = new ToolStripMenuItem("Start with Windows", null, (_, _) => StartWithWindows(!StartsWithWindows()));
        menu.Items.Add(start);
        menu.Items.Add("Quit", null, (_, _) => { icon!.Visible = false; screen.Stop(); Application.Exit(); });
        menu.Opening += (_, _) =>
        {
            show.Checked = screen.On;
            start.Checked = StartsWithWindows();
            foreach (var m in modes)
                m.Checked = (string)m.Tag! == Settings.Now.Mode;
        };
        icon = new NotifyIcon { Icon = Draw(), Text = Program.Title, ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += (_, _) => OpenSettings();
        SystemEvents.UserPreferenceChanged += (_, _) => icon.Icon = Draw(); // the taskbar may have changed colour
        screen.Start();
    }

    void OpenSettings()
    {
        if (form == null || form.IsDisposed)
            form = new SettingsForm { Icon = icon.Icon };
        form.Show();
        form.Activate();
    }

    static bool StartsWithWindows()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(Program.Id) as string == Command;
    }

    static void StartWithWindows(bool on)
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey, true)!;
        if (on)
            k.SetValue(Program.Id, Command);
        else
            k.DeleteValue(Program.Id, false);
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    /// <summary>A monitor on its stand, rounded, on the 16-pixel grid of the notification area; black or white as
    /// the taskbar needs.</summary>
    public static Icon Draw()
    {
        using var theme = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool light = theme?.GetValue("SystemUsesLightTheme") is int v && v != 0;
        int side = SystemInformation.SmallIconSize.Width;
        using var bmp = new Bitmap(side, side);
        using (var g = Graphics.FromImage(bmp))
        using (var ink = new SolidBrush(light ? Color.Black : Color.White))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            g.ScaleTransform(side / 16f, side / 16f);
            using var frame = Rounded(1, 1, 14, 10, 2.5f);
            using var glass = Rounded(3, 3, 10, 6, 0.8f);
            frame.AddPath(glass, false); // the glass is a hole in the frame
            g.FillPath(ink, frame);
            g.FillRectangle(ink, 6, 11, 4, 2);
            using var foot = Rounded(3, 13, 10, 2, 1);
            g.FillPath(ink, foot);
        }
        IntPtr h = bmp.GetHicon();
        using var temp = Icon.FromHandle(h);
        var made = (Icon)temp.Clone();
        DestroyIcon(h);
        return made;
    }

    static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath(FillMode.Alternate);
        p.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        p.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        p.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        p.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        p.CloseFigure();
        return p;
    }
}
