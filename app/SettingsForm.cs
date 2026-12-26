// The window for the settings: what fingers on the display do. Every change is kept at once.
namespace McuSecondaryDisplay;

sealed class SettingsForm : Form
{
    static readonly (string gesture, string label)[] Gestures =
    [
        ("tap", "Tap"), ("double tap", "Double Tap"), ("hold", "Hold"), ("left", "Swipe Left"), ("right", "Swipe Right"),
        ("up", "Swipe Up"), ("down", "Swipe Down"),
    ];
    static readonly (string action, string label)[] Actions =
    [
        ("", "Nothing"), ("media play", "Play / Pause"), ("media next", "Next Track"), ("media previous", "Previous Track"),
        ("media louder", "Volume Up"), ("media quieter", "Volume Down"), ("media mute", "Mute"), ("keys", "Keys\u2026"),
        ("run", "Program\u2026"), ("mode touch", "Touch Screen Mode"), ("mode trackpad", "Trackpad Mode"), ("mode off", "Off Mode"),
    ];
    const string Press = "Press the keys";
    readonly ComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    readonly Dictionary<string, ComboBox> rows = [];
    string? waiting; // the gesture whose keys are being pressed
    bool filling;

    /// <summary>An action as the user reads it.</summary>
    public static string Readable(string action)
    {
        foreach (var (a, label) in Actions)
            if (a == action)
                return label;
        if (action.StartsWith("keys "))
            return string.Join("+", action[5..].Split('+').Select(k => k.Length == 1 || k[0] == 'f' && k.Length < 4 ? k.ToUpperInvariant() : char.ToUpperInvariant(k[0]) + k[1..]));
        return action.StartsWith("run ") ? Path.GetFileName(action[4..]) : action;
    }

    public SettingsForm()
    {
        (Text, FormBorderStyle, MaximizeBox, MinimizeBox) = (Program.Title, FormBorderStyle.FixedDialog, false, false);
        (AutoSize, AutoSizeMode, StartPosition, AutoScaleMode) = (true, AutoSizeMode.GrowAndShrink, FormStartPosition.CenterScreen, AutoScaleMode.Dpi);
        var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16) };
        Controls.Add(table);

        void Row(string label, ComboBox box, int below)
        {
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 32, 0) });
            box.Margin = new Padding(0, 3, 0, 3 + below);
            table.Controls.Add(box);
        }
        Row("Touch", mode, 12);
        mode.Items.AddRange(Tray.Modes.Select(m => (object)m.label).ToArray());
        mode.SelectionChangeCommitted += (_, _) => Settings.Put(mode: Tray.Modes[mode.SelectedIndex].mode);
        foreach (var (gesture, label) in Gestures)
        {
            var box = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
            Row(label, box, 0);
            rows[gesture] = box;
            box.SelectionChangeCommitted += (_, _) => Chosen(gesture);
        }
        Settings.Changed += Later;
        FormClosed += (_, _) => Settings.Changed -= Later;
        Fill();
    }

    void Later() // the menu or a gesture has changed something, on whatever thread
    {
        if (IsHandleCreated)
            BeginInvoke(Fill);
    }

    void Fill()
    {
        filling = true;
        var now = Settings.Now;
        mode.SelectedIndex = Array.FindIndex(Tray.Modes, m => m.mode == now.Mode);
        foreach (var (gesture, box) in rows)
        {
            string text = gesture == waiting ? Press : Readable(now.Gestures[gesture]);
            box.Items.Clear();
            box.Items.AddRange(Actions.Select(a => (object)a.label).ToArray());
            if (!box.Items.Contains(text)) // its own keys or program
                box.Items.Add(text);
            box.SelectedItem = text;
            box.Enabled = now.Mode == "gestures"; // the gestures count in their mode only
        }
        filling = false;
    }

    void Chosen(string gesture)
    {
        if (filling)
            return;
        waiting = null;
        int index = rows[gesture].SelectedIndex;
        string action = index < Actions.Length ? Actions[index].action : Settings.Now.Gestures[gesture];
        if (action == "keys")
        {
            waiting = gesture;
            Fill();
            ActiveControl = null;
            return;
        }
        if (action == "run")
        {
            using var pick = new OpenFileDialog();
            action = pick.ShowDialog(this) == DialogResult.OK ? "run " + pick.FileName : Settings.Now.Gestures[gesture];
        }
        Settings.Put(gesture: gesture, action: action);
        Fill();
    }

    protected override bool ProcessCmdKey(ref Message m, Keys keys)
    {
        if (waiting == null)
            return base.ProcessCmdKey(ref m, keys);
        var key = keys & Keys.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
            return true;
        var held = new List<string>();
        if (keys.HasFlag(Keys.Control)) held.Add("ctrl");
        if (keys.HasFlag(Keys.Shift)) held.Add("shift");
        if (keys.HasFlag(Keys.Alt)) held.Add("alt");
        held.Add(Pad.KeyName((int)key));
        string gesture = waiting;
        waiting = null;
        Settings.Put(gesture: gesture, action: "keys " + string.Join("+", held));
        Fill();
        return true;
    }
}
