using System.Runtime.InteropServices;

namespace SweatKVK;

/// <summary>A key with Ctrl, Alt or Shift, as shown and saved: "Ctrl+F9".</summary>
public readonly record struct Hotkey(Keys Key, bool Ctrl, bool Alt, bool Shift)
{
    public static Hotkey From(Keys pressed) =>
        new(pressed & Keys.KeyCode, pressed.HasFlag(Keys.Control), pressed.HasFlag(Keys.Alt), pressed.HasFlag(Keys.Shift));

    public override string ToString() => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "")
        + (Key is >= Keys.D0 and <= Keys.D9 ? ((char)Key).ToString() : Key.ToString());

    /// <summary>Null for nothing, and for anything that makes no sense, such as after editing the settings by hand.</summary>
    public static Hotkey? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        bool Has(string name) => parts[..^1].Contains(name, StringComparer.OrdinalIgnoreCase);
        var last = parts[^1];
        Keys key;
        if (last.Length == 1 && char.IsAsciiDigit(last[0])) key = (Keys)last[0];
        else if (last.Any(char.IsAsciiDigit) && char.IsAsciiDigit(last[0]) || !Enum.TryParse(last, true, out key) || !Enum.IsDefined(key)) return null;
        var hotkey = new Hotkey(key, Has("Ctrl"), Has("Alt"), Has("Shift"));
        return hotkey.Problem == null ? hotkey : null;
    }

    static bool IsFunction(Keys key) => key is >= Keys.F1 and <= Keys.F24;

    /// <summary>Why it can't be used, or null. A keybind is taken away from the game, so plain keys are out.</summary>
    public string? Problem => this switch
    {
        { Key: Keys.None or Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LControlKey or Keys.RControlKey or Keys.LShiftKey or Keys.RShiftKey or Keys.LMenu or Keys.RMenu } => "Incomplete keybind",
        { Key: Keys.LWin or Keys.RWin or Keys.F12 } => "Reserved by Windows",
        { Key: Keys.F4 or Keys.Tab or Keys.Escape or Keys.Space, Alt: true } or { Key: Keys.Delete, Ctrl: true, Alt: true } or { Key: Keys.Escape, Ctrl: true } => "Reserved by Windows",
        { Ctrl: false, Alt: false } when !IsFunction(Key) => "Requires Ctrl, Alt or F1-F11",
        _ => null,
    };
}

/// <summary>
/// Keybinds that work while the game is in front, using the function Windows has for this.
/// Nothing listens in on the keyboard: Windows only reports the chosen keys, and only while they are claimed.
/// </summary>
sealed class Hotkeys
{
    const int Pressed = 0x0312, FirstId = 0x5B00;
    const uint AltFlag = 1, CtrlFlag = 2, ShiftFlag = 4, NoRepeat = 0x4000;

    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);

    readonly Dictionary<int, (Hotkey Key, IntPtr Window)> _claimed = new();

    /// <summary>Claims exactly these keys, by position, and gives back any others. Cheap to call when nothing changed.</summary>
    public void Claim(IntPtr window, IReadOnlyList<Hotkey?> keys)
    {
        // First give back, since a key may have moved to another position.
        foreach (var (i, old) in _claimed.ToList())
        {
            if (i < keys.Count && keys[i] == old.Key && window == old.Window) continue;
            UnregisterHotKey(old.Window, FirstId + i);
            _claimed.Remove(i);
        }
        for (int i = 0; i < keys.Count; i++)
        {
            // If another program has it by now, this one simply doesn't work until a later try.
            if (keys[i] is { } key && !_claimed.ContainsKey(i) && Register(window, FirstId + i, key)) _claimed[i] = (key, window);
        }
    }

    /// <summary>The position of the claimed key that a window message is about, or -1.</summary>
    public static int PressedIn(Message message) => message.Msg == Pressed ? Math.Max(-1, (int)message.WParam - FirstId) : -1;

    /// <summary>Whether no other program has the key.</summary>
    public static bool IsFree(IntPtr window, Hotkey key)
    {
        if (!Register(window, FirstId - 1, key)) return false;
        UnregisterHotKey(window, FirstId - 1);
        return true;
    }
    static bool Register(IntPtr window, int id, Hotkey key) =>
        RegisterHotKey(window, id, (key.Ctrl ? CtrlFlag : 0) | (key.Alt ? AltFlag : 0) | (key.Shift ? ShiftFlag : 0) | NoRepeat, (uint)key.Key);
}

/// <summary>Click it and press a key to set a keybind.</summary>
sealed class KeyBox : Control
{
    bool _hot, _waiting;
    Hotkey? _key;

    /// <summary>Checks a new key: returns why it can't be used, or null after taking it over.</summary>
    readonly Func<Hotkey?, string?> _set;
    readonly Action<string> _say;

    public KeyBox(Hotkey? key, Func<Hotkey?, string?> set, Action<string> say)
    {
        (_key, _set, _say) = (key, set, say);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.HotkeyField;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e) => Draw.Field(e.Graphics, ClientRectangle,
        _waiting ? "Press a key..." : _key?.ToString() ?? "Not set", Font, this, false, _hot || _waiting || Focused, _key != null || _waiting);

    public void ShowKey(Hotkey? key) { _key = key; Invalidate(); }

    void Wait(bool on)
    {
        _waiting = on;
        if (on) _say("Esc: cancel, Backspace: clear");
        Invalidate();
    }

    public void Clear() { _set(null); _key = null; Wait(false); _say(""); }

    // Sees every key first, including Tab, Esc and those with Alt.
    protected override bool ProcessCmdKey(ref Message message, Keys pressed)
    {
        if (!_waiting)
        {
            if (pressed is not (Keys.Enter or Keys.Space)) return base.ProcessCmdKey(ref message, pressed);
            Wait(true);
            return true;
        }
        var key = Hotkey.From(pressed);
        if (key.Key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu) return true; // more to come
        if (pressed == Keys.Escape) { Wait(false); _say(""); }
        else if (pressed is Keys.Back or Keys.Delete) Clear();
        else
        {
            _say(""); // before setting it, which may have something to say itself
            if ((key.Problem ?? _set(key)) is { } problem) _say(problem);
            else { _key = key; Wait(false); }
        }
        return true;
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); Wait(true); }
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Wait(false); }
}
