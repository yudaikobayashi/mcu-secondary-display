// What the user has chosen, kept in %LOCALAPPDATA%\mcu-secondary-display\settings.json:
//   mode       what fingers on the display do: "gestures", "touch" (the touch screen of what is shown), "trackpad"
//              (they move the mouse pointer), "off"
//   gestures   in the mode "gestures", gesture -> action. An action is "" (nothing), "media <play|next|previous|
//              louder|quieter|mute>", "keys <ctrl+shift+a>", "run <program or file>", or "mode <mode>".
using System.Text.Json;

namespace McuSecondaryDisplay;

sealed record Values(string Mode, IReadOnlyDictionary<string, string> Gestures);

static class Settings
{
    public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Id);
    static readonly string File = Path.Combine(Folder, "settings.json");
    public static readonly string[] Modes = ["gestures", "touch", "trackpad", "off"];
    public static readonly string[] Gestures = ["tap", "double tap", "hold", "left", "right", "up", "down"]; // the last four: a stroke that way
    static readonly Dictionary<string, string> Usual = new()
    {
        ["tap"] = "media play", ["double tap"] = "", ["hold"] = "", ["left"] = "media next", ["right"] = "media previous",
        ["up"] = "media louder", ["down"] = "media quieter",
    };
    static Values? now;
    public static event Action? Changed;

    public static Values Now => now ??= Read();

    static Values Read()
    {
        string mode = "gestures";
        var gestures = new Dictionary<string, string>(Usual);
        try
        {
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(File));
            if (doc.RootElement.TryGetProperty("mode", out var m) && Modes.Contains(m.GetString()))
                mode = m.GetString()!;
            if (doc.RootElement.TryGetProperty("gestures", out var g))
                foreach (var p in g.EnumerateObject())
                    if (Gestures.Contains(p.Name) && p.Value.ValueKind == JsonValueKind.String)
                        gestures[p.Name] = p.Value.GetString()!;
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { }
        return new Values(mode, gestures);
    }

    /// <summary>Kept at once.</summary>
    public static void Put(string? mode = null, string? gesture = null, string? action = null)
    {
        var gestures = new Dictionary<string, string>(Now.Gestures);
        if (gesture != null)
            gestures[gesture] = action ?? "";
        now = new Values(mode ?? Now.Mode, gestures);
        Directory.CreateDirectory(Folder);
        System.IO.File.WriteAllText(File, JsonSerializer.Serialize(new { mode = now.Mode, gestures }, new JsonSerializerOptions { WriteIndented = true }));
        Changed?.Invoke();
    }
}
