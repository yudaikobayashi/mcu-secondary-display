// The way to the display: its USB port, a serial port here. It carries frames, each 4 bytes of length (low byte
// first) and then the JPEG, and brings back what fingers do, 8 bytes each (fw/.../main/usb.c).
using System.IO.Ports;
using Microsoft.Win32;

namespace McuSecondaryDisplay;

sealed class Usb : IDisposable
{
    public const int Kb = 6000; // what it is given at most, kilobytes a second
    readonly SerialPort port;

    /// <summary>The display's serial port, or null when it is not there. Other boards have Espressif's 303A:4001 too:
    /// the display is the one with this serial number. The port is a part (MI_00) of that device.</summary>
    public static string? Port()
    {
        const string Key = @"SYSTEM\CurrentControlSet\Enum\USB\VID_303A&PID_4001";
        using var device = Registry.LocalMachine.OpenSubKey(Key + @"\" + Program.Id);
        using var parts = Registry.LocalMachine.OpenSubKey(Key + "&MI_00");
        if (device?.GetValue("ParentIdPrefix") is not string prefix || parts == null)
            return null;
        var here = SerialPort.GetPortNames();
        foreach (string part in parts.GetSubKeyNames())
        {
            using var p = parts.OpenSubKey(part + @"\Device Parameters");
            if (part.StartsWith(prefix + "&", StringComparison.OrdinalIgnoreCase) && p?.GetValue("PortName") is string name && here.Contains(name))
                return name;
        }
        return null;
    }

    public Usb(string name)
    {
        port = new SerialPort(name) { DtrEnable = true, WriteTimeout = 3000, ReadTimeout = 50 }; // DTR: "a new frame begins"
        port.Open();
        Thread.Sleep(200);
    }

    public void Send(byte[] data, int n)
    {
        var all = new byte[n + 4]; // in one piece: the length, then the frame
        BitConverter.TryWriteBytes(all, n);
        Buffer.BlockCopy(data, 0, all, 4, n);
        port.Write(all, 0, n + 4);
    }

    /// <summary>Waits 50 ms at most; 0: nothing came.</summary>
    public int Read(byte[] to, int at, int n)
    {
        try { return port.Read(to, at, n); }
        catch (TimeoutException) { return 0; }
    }

    public void Dispose() => port.Dispose();
}
