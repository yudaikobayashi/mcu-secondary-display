// What a gesture has just done, shown for a moment in the middle of the picture that goes to the display: the
// button's symbol in a dark circle, fading. Keys are shown as text ("Ctrl+S"), a program as its icon. Only the
// display shows it, not this PC's screen.
using System.Diagnostics;
using System.Drawing.Imaging;
using SkiaSharp;

namespace McuSecondaryDisplay;

static class Overlay
{
    const double Lasts = 0.6; // seconds
    static readonly object sync = new();
    static string action = "";
    static long since;
    static (string path, SKBitmap? icon) program;

    public static void Show(string what)
    {
        lock (sync)
            (action, since) = (what, Stopwatch.GetTimestamp());
    }

    /// <summary>True while there is something to draw.</summary>
    public static bool On
    {
        get
        {
            lock (sync)
                return action != "" && Stopwatch.GetElapsedTime(since).TotalSeconds < Lasts;
        }
    }

    /// <summary>Draws on the picture (BGRA). `wide`: how much wider than high a pixel of the display shows, so that
    /// the circle is round there.</summary>
    public static void Draw(SKImageInfo info, IntPtr pixels, float wide)
    {
        string what;
        float age;
        lock (sync)
            (what, age) = (action, (float)(Stopwatch.GetElapsedTime(since).TotalSeconds / Lasts));
        if (what != "" && age < 1)
            Paint(info, pixels, wide, what, age);
    }

    public static void Paint(SKImageInfo info, IntPtr pixels, float wide, string what, float age)
    {
        using var surface = SKSurface.Create(info, pixels, info.RowBytes);
        var c = surface.Canvas;
        float strength = age < 0.4f ? 1 : 1 - (age - 0.4f) / 0.6f;
        using var back = new SKPaint { Color = new SKColor(0, 0, 0, (byte)(160 * strength)), IsAntialias = true };
        using var ink = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * strength)), IsAntialias = true };
        c.Translate(info.Width / 2f, info.Height / 2f);
        c.Scale(1 / wide, 1);
        string kind = what.Split(' ')[0];
        if (kind == "media")
        {
            c.DrawCircle(0, 0, 70, back);
            Symbol(c, what[6..], ink);
        }
        else if (kind == "run" && Icon(what[4..]) is SKBitmap icon)
        {
            c.DrawCircle(0, 0, 70, back);
            using var faded = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * strength)) };
            c.DrawBitmap(icon, new SKRect(-36, -36, 36, 36), faded);
        }
        else // keys, a mode, a program without an icon: its name
        {
            string text = SettingsForm.Readable(what);
            using var face = SKTypeface.FromFamilyName("Segoe UI", SKFontStyle.Bold);
            using var font = new SKFont(face, 34);
            float half = Math.Max(70, font.MeasureText(text) / 2 + 36);
            c.DrawRoundRect(new SKRect(-half, -50, half, 50), 50, 50, back);
            c.DrawText(text, 0, 12, SKTextAlign.Center, font, ink);
        }
    }

    static void Symbol(SKCanvas c, string button, SKPaint ink) // in a circle of radius 70
    {
        void Triangle(float x, float tip) // upright side at x, the point at tip
        {
            using var p = new SKPath();
            p.MoveTo(x, -26);
            p.LineTo(x, 26);
            p.LineTo(tip, 0);
            p.Close();
            c.DrawPath(p, ink);
        }
        void Speaker()
        {
            using var p = new SKPath();
            p.MoveTo(-36, -10);
            p.LineTo(-24, -10);
            p.LineTo(-6, -26);
            p.LineTo(-6, 26);
            p.LineTo(-24, 10);
            p.LineTo(-36, 10);
            p.Close();
            c.DrawPath(p, ink);
        }
        switch (button)
        {
            case "play": // play / pause, as on the key
                Triangle(-34, -4);
                c.DrawRect(new SKRect(6, -26, 16, 26), ink);
                c.DrawRect(new SKRect(24, -26, 34, 26), ink);
                break;
            case "next" or "previous":
                if (button == "previous")
                    c.Scale(-1, 1);
                Triangle(-34, -6);
                Triangle(-6, 22);
                c.DrawRect(new SKRect(22, -26, 31, 26), ink);
                break;
            case "louder" or "quieter":
                Speaker();
                c.DrawRect(new SKRect(8, -5, 36, 5), ink);
                if (button == "louder")
                    c.DrawRect(new SKRect(17, -14, 27, 14), ink);
                break;
            case "mute":
                Speaker();
                using (var stroke = new SKPaint { Color = ink.Color, IsAntialias = true, StrokeWidth = 8, StrokeCap = SKStrokeCap.Round, IsStroke = true })
                {
                    c.DrawLine(10, -12, 34, 12, stroke);
                    c.DrawLine(10, 12, 34, -12, stroke);
                }
                break;
        }
    }

    static SKBitmap? Icon(string path) // the program's or file's icon, as Explorer shows it
    {
        if (program.path == path)
            return program.icon;
        SKBitmap? made = null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(path);
            if (icon != null)
            {
                using var bmp = icon.ToBitmap();
                var bits = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                made = new SKBitmap(new SKImageInfo(bmp.Width, bmp.Height, SKColorType.Bgra8888, SKAlphaType.Premul));
                for (int y = 0; y < bmp.Height; y++)
                    unsafe { Buffer.MemoryCopy((byte*)bits.Scan0 + y * bits.Stride, (byte*)made.GetPixels() + y * made.RowBytes, made.RowBytes, bmp.Width * 4); }
                bmp.UnlockBits(bits);
            }
        }
        catch (Exception e) when (e is IOException or ArgumentException) { }
        program = (path, made);
        return made;
    }
}
