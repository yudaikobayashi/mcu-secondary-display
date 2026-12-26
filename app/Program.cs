// mcu-secondary-display in the notification area: this PC's virtual display on the board (Screen.cs), and what
// fingers on the display do (Touch.cs, Settings.cs).
//   mcu-secondary-display.exe [--log <file>] [--always]     --log: what is sent, a line every two seconds; --always: a
//                                                      frame every time, changed or not (for measuring)
namespace McuSecondaryDisplay;

static class Program
{
    public const string Title = "MCU Secondary Display"; // for people
    public const string Id = "mcu-secondary-display"; // for files, the registry, and the display's USB serial number

    [STAThread]
    static void Main(string[] args)
    {
        int log = Array.IndexOf(args, "--log");
        if (log >= 0 && log + 1 < args.Length)
            Log.File = args[log + 1];
        Screen.Always = args.Contains("--always");
        using var once = new Mutex(true, @"Local\" + Id, out bool first);
        if (!first) // it is running already
            return;
        ApplicationConfiguration.Initialize();
        Application.Run(new Tray());
    }
}
