// The picture of one monitor of this PC, with the mouse pointer on it, by Windows' desktop duplication: Next()
// returns when the picture or the pointer has changed, so a still screen costs nothing.
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace McuSecondaryDisplay;

sealed unsafe class Capture : IDisposable
{
    public const string Virtual = "MTT1337"; // Virtual Display Driver (github.com/VirtualDrivers/Virtual-Display-Driver)
    public int Width, Height;
    public Rectangle Area; // where the monitor is on the desktop
    public byte[] Shot = []; // BGRA, Width x Height: the desktop with the pointer
    byte[] desk = [];
    readonly ID3D11Device device;
    readonly ID3D11DeviceContext context;
    readonly IDXGIOutputDuplication copy;
    readonly ID3D11Texture2D staging;
    byte[] shape = [];
    OutduplPointerShapeInfo shapeInfo;
    bool pointerOn;
    Point pointerAt;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string? device, uint n, ref DISPLAY_DEVICE d, uint flags);

    /// <summary>The name ("\\.\DISPLAY3") of the virtual display, or null.</summary>
    public static string? VirtualDisplay()
    {
        var d = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        for (uint i = 0; EnumDisplayDevices(null, i, ref d, 0); i++)
        {
            var m = new DISPLAY_DEVICE { cb = d.cb };
            if ((d.StateFlags & 1) != 0 && EnumDisplayDevices(d.DeviceName, 0, ref m, 0) && m.DeviceID.Contains(Virtual))
                return d.DeviceName;
        }
        return null;
    }

    /// <summary>The virtual display if there is one, else the first monitor. Throws when it cannot be copied.</summary>
    public Capture()
    {
        string? wanted = VirtualDisplay();
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? adapter = null;
        IDXGIOutput? output = null;
        for (uint a = 0; output == null && factory.EnumAdapters1(a, out var ad).Success; a++)
        {
            for (uint o = 0; output == null && ad.EnumOutputs(o, out var op).Success; o++)
                if (wanted == null || op.Description.DeviceName == wanted)
                    (adapter, output) = (ad, op);
                else
                    op.Dispose();
            if (output == null)
                ad.Dispose();
        }
        if (adapter == null || output == null)
            throw new InvalidOperationException("no monitor");
        D3D11.D3D11CreateDevice(adapter, DriverType.Unknown, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0], out device!, out context!).CheckError();
        var r = output.Description.DesktopCoordinates;
        Area = new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        using (var o1 = output.QueryInterface<IDXGIOutput1>())
            copy = o1.DuplicateOutput(device);
        (Width, Height) = (Area.Width, Area.Height);
        staging = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)Width, (uint)Height, 1, 1,
            BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));
        desk = new byte[Width * Height * 4];
        Shot = new byte[Width * Height * 4];
        output.Dispose();
        adapter.Dispose();
    }

    /// <summary>Waits up to `ms` for a change; true when Shot is new. Throws when the monitor is gone or has changed.</summary>
    public bool Next(int ms)
    {
        var r = copy.AcquireNextFrame((uint)ms, out var info, out var resource);
        if (r == Vortice.DXGI.ResultCode.WaitTimeout)
            return false;
        r.CheckError();
        try
        {
            bool changed = false;
            if (info.LastPresentTime != 0)
            {
                using var texture = resource!.QueryInterface<ID3D11Texture2D>();
                context.CopyResource(staging, texture);
                var map = context.Map(staging, 0, MapMode.Read);
                fixed (byte* to = desk)
                    for (int y = 0; y < Height; y++)
                        Buffer.MemoryCopy((byte*)map.DataPointer + y * map.RowPitch, to + y * Width * 4, Width * 4, Width * 4);
                context.Unmap(staging, 0);
                changed = true;
            }
            if (info.LastMouseUpdateTime != 0)
            {
                pointerOn = info.PointerPosition.Visible;
                pointerAt = new Point(info.PointerPosition.Position.X, info.PointerPosition.Position.Y);
                if (info.PointerShapeBufferSize > 0)
                {
                    shape = new byte[info.PointerShapeBufferSize];
                    fixed (byte* p = shape)
                        copy.GetFramePointerShape(info.PointerShapeBufferSize, (IntPtr)p, out _, out shapeInfo);
                }
                changed = true;
            }
            if (changed)
            {
                Buffer.BlockCopy(desk, 0, Shot, 0, desk.Length);
                if (pointerOn)
                    DrawPointer();
            }
            return changed;
        }
        finally
        {
            resource?.Dispose();
            copy.ReleaseFrame();
        }
    }

    void DrawPointer() // the three kinds of pointer Windows has
    {
        int w = (int)shapeInfo.Width, h = (int)shapeInfo.Height, pitch = (int)shapeInfo.Pitch, type = (int)shapeInfo.Type;
        if (shape.Length == 0)
            return;
        if (type == 1) // monochrome: an AND mask above an XOR mask, one bit a pixel
            h /= 2;
        fixed (byte* s = shape, d = Shot)
            for (int y = 0; y < h; y++)
            {
                int ty = pointerAt.Y + y;
                if (ty < 0 || ty >= Height)
                    continue;
                for (int x = 0; x < w; x++)
                {
                    int tx = pointerAt.X + x;
                    if (tx < 0 || tx >= Width)
                        continue;
                    byte* t = d + (ty * Width + tx) * 4;
                    if (type == 1)
                    {
                        int bit = 0x80 >> (x & 7);
                        bool and = (s[y * pitch + x / 8] & bit) != 0, xor = (s[(y + h) * pitch + x / 8] & bit) != 0;
                        if (!and)
                            t[0] = t[1] = t[2] = (byte)(xor ? 255 : 0);
                        else if (xor)
                            (t[0], t[1], t[2]) = ((byte)~t[0], (byte)~t[1], (byte)~t[2]);
                        continue;
                    }
                    byte* c = s + y * pitch + x * 4;
                    if (type == 2) // colour with transparency
                    {
                        int a = c[3];
                        for (int k = 0; k < 3; k++)
                            t[k] = (byte)((c[k] * a + t[k] * (255 - a)) / 255);
                    }
                    else if (c[3] == 0) // masked colour: put
                        (t[0], t[1], t[2]) = (c[0], c[1], c[2]);
                    else // masked colour: XOR
                        (t[0], t[1], t[2]) = ((byte)(t[0] ^ c[0]), (byte)(t[1] ^ c[1]), (byte)(t[2] ^ c[2]));
                }
            }
    }

    public void Dispose()
    {
        copy.Dispose();
        staging.Dispose();
        context.Dispose();
        device.Dispose();
    }
}
