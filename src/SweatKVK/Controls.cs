using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace SweatKVK;

/// <summary>Shared drawing, so that inputs look the same in the table and outside it.</summary>
static class Draw
{
    public static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var path = new GraphicsPath();
        path.AddArc(r.Left, r.Top, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Fill(Graphics g, RectangleF r, float radius, Color fill, Color? border = null)
    {
        var before = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Rounded(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), radius);
        using var brush = new SolidBrush(fill);
        g.FillPath(brush, path);
        if (border is { } color)
        {
            using var pen = new Pen(color);
            g.DrawPath(pen, path);
        }
        g.SmoothingMode = before; // left on, it would blur the edges of plain rectangles
    }

    static void Stroke(Graphics g, Pen pen, params PointF[] points)
    {
        var before = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.DrawLines(pen, points);
        g.SmoothingMode = before;
    }

    /// <summary>An input box: with a chevron for a list to pick from, without for something to type in.</summary>
    public static void Field(Graphics g, Rectangle r, string text, Font font, Control owner, bool chevron, bool hot, bool enabled = true, bool wrong = false)
    {
        int unit = owner.LogicalToDeviceUnits(4);
        Fill(g, r, unit, hot ? Theme.FieldHot : Theme.Field, wrong ? Theme.Red : hot ? Theme.Accent : Theme.Border);
        int arrow = chevron ? unit * 5 : 0;
        TextRenderer.DrawText(g, text, font, new Rectangle(r.X + unit, r.Y, r.Width - arrow - unit, r.Height),
            enabled ? Theme.Text : Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        if (!chevron) return;
        float x = r.Right - unit * 3, y = r.Y + r.Height / 2f, w = unit;
        using var pen = new Pen(hot ? Theme.Text : Theme.Muted, unit * 0.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        Stroke(g, pen, new PointF(x - w, y - w / 2), new PointF(x, y + w / 2), new PointF(x + w, y - w / 2));
    }

    public static void Check(Graphics g, Rectangle r, bool on, bool hot)
    {
        Fill(g, r, r.Width / 4f, on ? Theme.Accent : Theme.Field, on ? Theme.Accent : hot ? Theme.Accent : Theme.Border);
        if (!on) return;
        using var pen = new Pen(Theme.Back, r.Width / 8f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        Stroke(g, pen,
            new PointF(r.X + r.Width * 0.25f, r.Y + r.Height * 0.52f),
            new PointF(r.X + r.Width * 0.43f, r.Y + r.Height * 0.70f),
            new PointF(r.X + r.Width * 0.75f, r.Y + r.Height * 0.32f));
    }
}

/// <summary>The list that opens under a select box or a table cell.</summary>
sealed class DropList : ToolStripDropDown
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window, string app, string? ids);

    public static void DarkScrollBar(Control control) => control.HandleCreated += (_, _) => _ = SetWindowTheme(control.Handle, "DarkMode_Explorer", null);

    /// <param name="field">Where the box is, within its owner.</param>
    public static DropList Open(Control owner, Rectangle field, IReadOnlyList<string> items, int selected, Action<int> picked)
    {
        int row = owner.LogicalToDeviceUnits(26);
        var list = new ListBox
        {
            DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = row, BorderStyle = BorderStyle.None, IntegralHeight = false,
            BackColor = Theme.Field, ForeColor = Theme.Text, Font = owner.Font, AccessibleName = "Choices",
        };
        list.Items.AddRange(items.ToArray<object>());
        int widest = items.Count == 0 ? 0 : items.Max(i => TextRenderer.MeasureText(i, owner.Font).Width) + owner.LogicalToDeviceUnits(36);
        list.Size = new Size(Math.Max(field.Width - 2, widest), row * Math.Clamp(items.Count, 1, 12));
        DarkScrollBar(list);

        var host = new ToolStripControlHost(list) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false, Size = list.Size };
        var drop = new DropList { Padding = new Padding(1), BackColor = Theme.Border, DropShadowEnabled = true, AutoSize = true };
        drop.Items.Add(host);

        void Pick()
        {
            int index = list.SelectedIndex;
            drop.Close();
            if (index >= 0) owner.BeginInvoke(() => picked(index));
        }
        list.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool hot = e.State.HasFlag(DrawItemState.Selected);
            using var back = new SolidBrush(hot ? Theme.Selected : Theme.Field);
            e.Graphics.FillRectangle(back, e.Bounds);
            TextRenderer.DrawText(e.Graphics, items[e.Index], list.Font, Rectangle.Inflate(e.Bounds, -owner.LogicalToDeviceUnits(6), 0),
                e.Index == selected ? Theme.Accent : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        list.MouseMove += (_, e) =>
        {
            int over = list.IndexFromPoint(e.Location);
            if (over >= 0 && over != list.SelectedIndex) list.SelectedIndex = over;
        };
        list.MouseClick += (_, e) => { if (list.IndexFromPoint(e.Location) >= 0) Pick(); };
        list.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Enter or Keys.Space) { e.SuppressKeyPress = true; Pick(); }
        };
        drop.Opened += (_, _) => { if (selected < items.Count) list.SelectedIndex = selected; list.Focus(); };
        drop.Closed += (_, _) => owner.BeginInvoke(drop.Dispose);
        drop.Show(owner, new Point(field.Left, field.Bottom + 1));
        return drop;
    }
}

/// <summary>A drop-down list in the app's own look.</summary>
sealed class SelectBox : Control
{
    string[] _items = Array.Empty<string>();
    int _index = -1;
    bool _hot;
    DateTime _closed;

    /// <summary>Raised only when the user picks something.</summary>
    public event Action? Picked;

    public SelectBox()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.ComboBox;
        Cursor = Cursors.Hand;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Index { get => _index; set { _index = value; Text = Item ?? ""; AccessibleDescription = Text; Invalidate(); } }
    public string? Item => _index >= 0 && _index < _items.Length ? _items[_index] : null;

    public void SetItems(IEnumerable<string> items, int index)
    {
        _items = items.ToArray();
        Index = index;
    }

    public void Open(bool byMouse = false)
    {
        if (!Enabled || _items.Length == 0 || (DateTime.UtcNow - _closed).TotalMilliseconds < 200) return; // the click that closed it
        DropList.Open(this, ClientRectangle, _items, _index, i => { if (i == _index) return; Index = i; Picked?.Invoke(); })
            .Closed += (_, _) =>
            {
                _closed = DateTime.UtcNow;
                if (byMouse) BeginInvoke(() => Theme.LetGo(this));
            };
    }

    protected override void OnPaint(PaintEventArgs e) => Draw.Field(e.Graphics, ClientRectangle, Text, Font, this, true, (_hot || Focused) && Enabled, Enabled);
    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); if (e.Button == MouseButtons.Left) Open(true); }
    protected override bool IsInputKey(Keys key) => key is Keys.Down or Keys.Up || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Down or Keys.Up or Keys.Space or Keys.Enter or Keys.F4) { e.SuppressKeyPress = true; Open(); }
    }
}

/// <summary>An on/off switch.</summary>
sealed class Toggle : CheckBox
{
    public Toggle()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        Cursor = Cursors.Hand;
        Theme.LetGoAfterClick(this);
    }

    public override Size GetPreferredSize(Size proposed)
    {
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(text.Width + LogicalToDeviceUnits(46), Math.Max(text.Height, LogicalToDeviceUnits(24)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Back);
        int w = LogicalToDeviceUnits(36), h = LogicalToDeviceUnits(20), gap = LogicalToDeviceUnits(3);
        var track = new Rectangle(0, (Height - h) / 2, w, h);
        Draw.Fill(e.Graphics, track, h / 2f, Checked ? Theme.Accent : Theme.Field, Checked ? Theme.Accent : Focused ? Theme.Accent : Theme.Border);
        int knob = h - gap * 2;
        Draw.Fill(e.Graphics, new RectangleF(Checked ? track.Right - gap - knob : track.X + gap, track.Y + gap, knob, knob), knob / 2f,
            Checked ? Theme.Back : Theme.Muted);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(w + gap * 2, 0, Width - w, Height), Theme.Text,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
    }
}

/// <summary>A horizontal slider.</summary>
sealed class Slider : Control
{
    readonly int _from, _to, _step;
    int _value;
    public event Action? Moved;

    public Slider(int from = 0, int to = 100, int step = 5)
    {
        (_from, _to, _step, _value) = (from, to, step, from);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.Slider;
        Cursor = Cursors.Hand;
        Theme.LetGoAfterClick(this);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, _from, _to);
            if (value == _value) return;
            _value = value;
            Invalidate();
            Moved?.Invoke();
        }
    }

    int Knob => LogicalToDeviceUnits(14);

    protected override void OnPaint(PaintEventArgs e)
    {
        int bar = LogicalToDeviceUnits(4);
        float x = (Width - Knob) * (_value - _from) / (float)(_to - _from);
        Draw.Fill(e.Graphics, new RectangleF(0, (Height - bar) / 2f, Width, bar), bar / 2f, Theme.Border);
        if (x > bar) Draw.Fill(e.Graphics, new RectangleF(0, (Height - bar) / 2f, x + Knob / 2f, bar), bar / 2f, Theme.Accent);
        Draw.Fill(e.Graphics, new RectangleF(x, (Height - Knob) / 2f, Knob, Knob), Knob / 2f, Focused ? Color.White : Theme.Text);
    }

    void Follow(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Value = _from + (int)Math.Round((e.X - Knob / 2.0) * (_to - _from) / (Width - Knob)); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); Follow(e); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); Follow(e); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override bool IsInputKey(Keys key) => key is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Left or Keys.Down) Value -= _step;
        if (e.KeyCode is Keys.Right or Keys.Up) Value += _step;
    }
}

/// <summary>A tab. The dot marks what is in use, such as a profile, and the underline the one shown.</summary>
sealed class Tab : Control
{
    bool _selected, _hot;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Selected { get => _selected; set { _selected = value; Invalidate(); } }
    bool _inUse;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool InUse
    {
        get => _inUse;
        set
        {
            if (value == _inUse) return;
            _inUse = value;
            AccessibleName = value ? $"{Text}, active" : Text;
            if (Parent != null) Width = WidthIn(Parent);
            Invalidate();
        }
    }
    public Tab(string name, bool selected, bool inUse)
    {
        (Text, _selected, _inUse) = (name, selected, inUse);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.PageTab;
        AccessibleName = inUse ? $"{name}, active" : name;
        Cursor = Cursors.Hand;
        Margin = new Padding(0, 0, 2, 0);
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        if (Parent == null) return;
        Size = new Size(WidthIn(Parent), LogicalToDeviceUnits(34));
    }

    /// <summary>How wide it is in a window. Long names are cut off.</summary>
    public int WidthIn(Control owner) => Math.Min(TextRenderer.MeasureText(Text, owner.Font).Width, owner.LogicalToDeviceUnits(210))
        + owner.LogicalToDeviceUnits(InUse ? 38 : 24);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_selected ? Theme.Panel : _hot || Focused ? Theme.Field : Theme.Back);
        int pad = LogicalToDeviceUnits(12), dot = InUse ? LogicalToDeviceUnits(14) : 0;
        using (var accent = new SolidBrush(Theme.Accent))
            if (_selected) g.FillRectangle(accent, 0, 0, Width, LogicalToDeviceUnits(2));
        if (InUse)
        {
            int size = LogicalToDeviceUnits(8);
            Draw.Fill(g, new RectangleF(pad, (Height - size) / 2f, size, size), size / 2f, Theme.Green);
        }
        TextRenderer.DrawText(g, Text, Font, new Rectangle(pad + dot, 0, Width - pad - dot, Height), _selected ? Theme.Text : Theme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty); }
}

/// <summary>Opens the settings.</summary>
sealed class GearButton : Control
{
    readonly Font _icons = new("Segoe MDL2 Assets", 12f); // part of Windows 10 and 11
    bool _hot;

    public GearButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.PushButton;
        AccessibleName = "Settings";
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Back);
        if (_hot || Focused) Draw.Fill(e.Graphics, ClientRectangle, LogicalToDeviceUnits(4), Theme.Field, Focused ? Theme.Accent : null);
        TextRenderer.DrawText(e.Graphics, "\uE713", _icons, ClientRectangle, _hot ? Theme.Text : Theme.Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hot = true; Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hot = false; Invalidate(); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode is Keys.Enter or Keys.Space) OnClick(EventArgs.Empty); }
    protected override void Dispose(bool disposing) { if (disposing) _icons.Dispose(); base.Dispose(disposing); }
}

/// <summary>Asks for a profile's name.</summary>
sealed class ProfileDialog : Form
{
    readonly TextBox _name = new() { Width = 360, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Field, ForeColor = Theme.Text, MaxLength = 80, AccessibleName = "Name" };
    readonly Toggle _use = new() { AutoSize = true, Checked = true, Margin = new Padding(0, 10, 0, 4) };

    public string ProfileName => _name.Text.Trim();
    public bool UseNow => _use.Checked;

    /// <param name="scenario">Offers to use the profile for this scenario, unless null.</param>
    /// <param name="free">Whether a name can be used.</param>
    public ProfileDialog(string title, string explanation, string name, string action, string? scenario, Func<string, bool> free)
    {
        Text = title;
        Theme.Apply(this);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        Padding = new Padding(18, 14, 18, 14);

        var ok = Theme.Button(action, () => DialogResult = DialogResult.OK);
        var cancel = Theme.Button("Cancel", () => DialogResult = DialogResult.Cancel);
        var taken = Theme.Label("Name already in use", Theme.Orange);
        void Check()
        {
            bool unique = free(ProfileName);
            ok.Enabled = ProfileName.Length > 0 && unique;
            taken.Visible = !unique;
        }
        _name.Text = name;
        _name.TextChanged += (_, _) => Check();
        Check();

        var rows = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };
        rows.Controls.Add(Theme.Label("Name", Theme.Muted));
        rows.Controls.Add(_name);
        rows.Controls.Add(taken);
        if (explanation != "") rows.Controls.Add(Theme.Label(explanation, Theme.Muted));
        if (scenario != null) { _use.Text = $"Assign to {scenario}"; rows.Controls.Add(_use); }
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange(new Control[] { ok, cancel });
        rows.Controls.Add(buttons);
        Controls.Add(rows);
        (AcceptButton, CancelButton) = (ok, cancel);
        Shown += (_, _) => { _name.Focus(); _name.SelectAll(); };
    }
}

/// <summary>Asks for a song file's password.</summary>
sealed class PasswordDialog : Form
{
    readonly TextBox _password = new() { Width = 300, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Field, ForeColor = Theme.Text, MaxLength = 200, AccessibleName = "Password" };

    /// <summary>Null for none.</summary>
    public string? Password => _password.Text == "" ? null : _password.Text;

    /// <param name="needed">The file has one already. Otherwise a new one is chosen, which stays readable against typos.</param>
    public PasswordDialog(string title, string action, bool needed)
    {
        Text = title;
        Theme.Apply(this);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        Padding = new Padding(18, 14, 18, 14);

        var ok = Theme.Button(action, () => DialogResult = DialogResult.OK);
        var cancel = Theme.Button("Cancel", () => DialogResult = DialogResult.Cancel);
        _password.UseSystemPasswordChar = needed;
        ok.Enabled = !needed;
        if (needed) _password.TextChanged += (_, _) => ok.Enabled = Password != null;

        var rows = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };
        rows.Controls.Add(Theme.Label(needed ? "Password" : "Password (optional)", Theme.Muted));
        rows.Controls.Add(_password);
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 10, 0, 0) };
        buttons.Controls.AddRange(new Control[] { ok, cancel });
        rows.Controls.Add(buttons);
        Controls.Add(rows);
        (AcceptButton, CancelButton) = (ok, cancel);
        Shown += (_, _) => _password.Focus();
    }
}
