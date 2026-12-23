using System.Runtime.InteropServices;

namespace SweatKVK;

/// <summary>The dark look, applied to standard controls.</summary>
static class Theme
{
    public static readonly Color Back = Color.FromArgb(24, 26, 32), Panel = Color.FromArgb(34, 37, 45), Line = Color.FromArgb(47, 51, 61);
    public static readonly Color Field = Color.FromArgb(45, 49, 60), FieldHot = Color.FromArgb(54, 59, 72), Border = Color.FromArgb(78, 84, 100), Selected = Color.FromArgb(66, 72, 88), Fired = Color.FromArgb(40, 92, 62);
    public static readonly Color Accent = Color.FromArgb(74, 208, 122);
    public static readonly Color Text = Color.FromArgb(232, 234, 240), Muted = Color.FromArgb(150, 156, 170);
    public static readonly Color Green = Color.FromArgb(74, 208, 122), Orange = Color.FromArgb(245, 176, 65), Red = Color.FromArgb(240, 92, 92);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Apply(Form form)
    {
        form.BackColor = Back;
        form.ForeColor = Text;
        form.Font = new Font("Segoe UI", 9.75f);
        const int darkTitleBar = 20; // ignored by Windows versions that don't have it
        int on = 1;
        const int titleBarColour = 35; // Windows 11 only; Windows 10 ignores it and keeps its own dark grey
        int back = ColorTranslator.ToWin32(Back);
        void Colour()
        {
            _ = DwmSetWindowAttribute(form.Handle, darkTitleBar, ref on, sizeof(int));
            _ = DwmSetWindowAttribute(form.Handle, titleBarColour, ref back, sizeof(int));
        }
        form.HandleCreated += (_, _) => Colour();
        if (form.IsHandleCreated) Colour();
    }

    public static Button Button(string text, Action click)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = Text,
            Padding = new Padding(6, 1, 6, 1), Margin = new Padding(0, 3, 8, 3), Anchor = AnchorStyles.Left,
        };
        button.FlatAppearance.BorderColor = Line;
        button.FlatAppearance.MouseOverBackColor = Line;
        button.Click += (_, _) => click();
        LetGoAfterClick(button);
        return button;
    }

    /// <summary>Stops a control from staying highlighted after a click. With the keyboard, focus stays where it is.</summary>
    public static void LetGoAfterClick(Control control) => control.MouseUp += (_, _) => LetGo(control);

    public static void LetGo(Control control)
    {
        if (control.FindForm() is { } form && form.ActiveControl == control) form.ActiveControl = null;
    }

    public static ComboBox List(int width) => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, BackColor = Panel, ForeColor = Text,
        Width = width, MaxDropDownItems = 20, Margin = new Padding(0, 6, 8, 3), Anchor = AnchorStyles.Left,
    };

    public static Label Label(string text = "", Color? color = null) => new()
    {
        Text = text, AutoSize = true, ForeColor = color ?? Text, Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 8, 4),
    };
}