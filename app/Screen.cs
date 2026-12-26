// Sends the monitor to the display as JPEG frames, 800x480, over USB, and again by itself when the display comes
// back. A frame goes out when the screen has changed, 60 times a second at most (30 while the link is poor); the
// JPEG quality follows what the link carries. Nothing piles up: the next frame is made while one is sent, and waits
// for it.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace McuSecondaryDisplay;

sealed unsafe class Screen
{
    const int W = 800, H = 480;
    CancellationTokenSource? stop;
    Thread? thread;
    public bool On => stop != null;
    public static bool Always; // for measuring: a frame every time, changed or not

    [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);

    public void Start()
    {
        if (stop != null)
            return;
        var s = stop = new CancellationTokenSource();
        thread = new Thread(() =>
        {
            timeBeginPeriod(1); // sleeps as short as a frame
            while (!s.IsCancellationRequested)
            {
                try { Once(s.Token); }
                catch (Exception e) { Log.Line("again: " + e.Message); }
                s.Token.WaitHandle.WaitOne(2000);
            }
        }) { IsBackground = true, Name = "screen" };
        thread.Start();
    }

    public void Stop()
    {
        stop?.Cancel();
        thread?.Join(5000);
        (stop, thread) = (null, null);
    }

    void Once(CancellationToken stopped)
    {
        using var link = new Usb(Usb.Port() ?? throw new IOException("the display is not there"));
        using var capture = new Capture();
        using var ended = CancellationTokenSource.CreateLinkedTokenSource(stopped);
        using var ready = new BlockingCollection<(byte[] data, int n)>(1);
        Exception? failed = null;
        var sync = new object();
        double fps = 60, want = Usb.Kb * 1000.0 / 60; // want: bytes a frame
        int sent = 0, bytes = 0;
        double busy = 0; // seconds spent sending
        double avgBytes = 20000, avgTook = 20000 / (Usb.Kb * 1000.0);

        void Guarded(Action work)
        {
            try { work(); }
            catch (OperationCanceledException) { }
            catch (Exception e) { failed ??= e; }
            ended.Cancel();
        }
        var sender = new Thread(() => Guarded(() =>
        {
            foreach (var (data, n) in ready.GetConsumingEnumerable(ended.Token))
            {
                long t = Stopwatch.GetTimestamp();
                link.Send(data, n);
                double took = Math.Max(Stopwatch.GetElapsedTime(t).TotalSeconds, 1e-3);
                lock (sync)
                {
                    // what the link carries, from the last ten frames or so (one send alone says little: the display
                    // takes some at once and makes others wait); a frame that took far too long counts at once
                    (avgBytes, avgTook) = (avgBytes * 0.9 + n * 0.1, avgTook * 0.9 + took * 0.1);
                    double most = Usb.Kb * 1000.0 / fps, fits = 0.8 * avgBytes / avgTook / fps;
                    want = Math.Clamp(took > 2 / fps ? want / 2 : fits < want ? fits : want * 1.25, 2000, most);
                    (sent, bytes, busy) = (sent + 1, bytes + n, busy + took);
                }
            }
        })) { IsBackground = true, Name = "screen send" };
        var fingers = new Thread(() => Guarded(() => Fingers(link, capture, ended.Token))) { IsBackground = true, Name = "fingers" };
        sender.Start();
        fingers.Start();
        try
        {
            var small = new byte[W * H * 4];
            var info = new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Opaque);
            var linear = new SKSamplingOptions(SKFilterMode.Linear);
            int q = 40, poor = 0, fine = 0;
            byte[]? last = null;
            bool sharp = true; // the frame on the display is as good as it gets
            bool wasOver = false;

            byte[] Encode(int quality, bool learn) // the screen now, as a JPEG that fits the link
            {
                double aim;
                lock (sync)
                    aim = want;
                fixed (byte* from = capture.Shot, to = small)
                {
                    using var big = new SKPixmap(new SKImageInfo(capture.Width, capture.Height, SKColorType.Bgra8888, SKAlphaType.Opaque), (IntPtr)from, capture.Width * 4);
                    using var pix = new SKPixmap(info, (IntPtr)to, W * 4);
                    big.ScalePixels(pix, linear);
                    // the display stretches W x H over the monitor's shape: so much wider is a pixel there
                    Overlay.Draw(info, (IntPtr)to, (float)capture.Width / capture.Height * H / W);
                    while (true)
                    {
                        using var jpeg = pix.Encode(new SKJpegEncoderOptions(quality, SKJpegEncoderDownsample.Downsample420, SKJpegEncoderAlphaOption.Ignore))
                            ?? throw new InvalidOperationException("no JPEG");
                        if (jpeg.Size > aim * 1.5 && quality > 5)
                        {
                            quality = Math.Max(5, quality - 8);
                            continue;
                        }
                        if (learn)
                            q = Math.Clamp(quality + (jpeg.Size < aim * 0.5 ? 10 : jpeg.Size < aim * 0.85 ? 3 : jpeg.Size > aim ? -2 : 0), 5, 92);
                        return jpeg.ToArray();
                    }
                }
            }
            long due = Stopwatch.GetTimestamp(), report = due, lastAt = due;
            while (!ended.IsCancellationRequested)
            {
                int wait = (int)((due - Stopwatch.GetTimestamp()) * 1000 / Stopwatch.Frequency);
                if (wait > 0)
                    Thread.Sleep(wait);
                long now = Stopwatch.GetTimestamp();
                if (Stopwatch.GetElapsedTime(report, now).TotalSeconds >= 2)
                {
                    lock (sync)
                    {
                        double dt = Stopwatch.GetElapsedTime(report, now).TotalSeconds;
                        if (sent > 0)
                            Log.Line($"{sent / dt,4:0.0} frames/s, {bytes / dt / 1000,6:0.0} KB/s, {bytes / sent / 1000.0,5:0.0} KB a frame, {busy / sent * 1000,4:0.0} ms a frame, quality {q}, want {want / 1000:0.0} KB, link {avgBytes / avgTook / 1000:0} KB/s");
                        poor = q <= 20 && sent > 0 ? poor + 1 : 0;
                        fine = q >= 70 ? fine + 1 : 0;
                        if (fps == 60 && poor >= 3) // too coarse: half as often, twice the bytes
                            (fps, want, poor) = (30, want * 2, 0);
                        else if (fps == 30 && fine >= 5)
                            (fps, want, fine) = (60, want / 2, 0);
                        (sent, bytes, busy, report) = (0, 0, 0, now);
                    }
                }
                bool over = Overlay.On; // what a gesture did, fading: a frame every time, and one more without it
                bool changed = capture.Next(Always || over || wasOver ? 0 : 100) || Always || over || wasOver;
                wasOver = over;
                if (!changed)
                {
                    double quiet = Stopwatch.GetElapsedTime(lastAt).TotalSeconds;
                    if (last != null && !sharp) // the screen has come to rest: once more, as good as it gets
                        (last, sharp) = (Encode(90, false), true);
                    else if (last == null || quiet < 1) // else: the last frame again, so that the display knows we are here
                        continue;
                    ready.Add((last, last.Length), ended.Token);
                    lastAt = Stopwatch.GetTimestamp();
                    continue;
                }
                last = Encode(q, true);
                sharp = q >= 85;
                ready.Add((last, last.Length), ended.Token); // waits while the frame before is still on its way
                lastAt = Stopwatch.GetTimestamp();
                double beat;
                lock (sync)
                    beat = Stopwatch.Frequency / fps;
                due = Math.Max(due + (long)beat, Stopwatch.GetTimestamp() - Stopwatch.Frequency / 10);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            ended.Cancel();
            sender.Join(4000);
            fingers.Join(1000);
        }
        if (failed != null && !stopped.IsCancellationRequested)
            throw failed;
    }

    static void Fingers(Usb link, Capture capture, CancellationToken ended)
    {
        var m = new byte[8];
        int have = 0;
        string? mode = null;
        IPad? pad = null;
        try
        {
            while (!ended.IsCancellationRequested)
            {
                int k = link.Read(m, have, 8 - have);
                if (k == 0)
                {
                    pad?.Keep();
                    continue;
                }
                if ((have += k) < 8)
                    continue;
                have = 0;
                if (m[0] != 0xA5)
                    continue;
                if (mode != Settings.Now.Mode) // the user has chosen another one
                {
                    pad?.Release();
                    mode = Settings.Now.Mode;
                    pad = Pad.For(mode, capture.Area);
                }
                pad!.Event(m[1], m[2], m[4] | m[5] << 8, m[6] | m[7] << 8);
            }
        }
        finally { pad?.Release(); }
    }
}

static class Log
{
    public static string? File;
    public static void Line(string s)
    {
        if (File != null)
            lock (typeof(Log))
                System.IO.File.AppendAllText(File, s + "\n");
    }
}
