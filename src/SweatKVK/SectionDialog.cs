namespace SweatKVK;

/// <summary>A small window made of titled sections, with a Close button below them.</summary>
abstract class SectionDialog : Form
{
    readonly FlowLayoutPanel _rows = new() { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };
    readonly List<(Tab Tab, FlowLayoutPanel Page)> _pages = new();
    readonly int _width;

    protected ToolTip Tips { get; } = new() { AutoPopDelay = 15000 };

    protected SectionDialog(string title, int width)
    {
        Text = title;
        _width = width;
        Theme.Apply(this);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        Padding = new Padding(18, 14, 18, 14);
        Disposed += (_, _) => Tips.Dispose();
        Controls.Add(_rows);
    }

    /// <summary>Starts a tab. Sections added from here on go in it.</summary>
    protected void Page(string name)
    {
        var page = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty };
        var tab = new Tab(name, false, false);
        tab.Click += (_, _) => ShowPage(tab);
        _pages.Add((tab, page));
    }

    protected override void OnLoad(EventArgs e)
    {
        // Every page gets the size of the largest, so that switching never resizes the window. Only now are the sizes final.
        var sizes = _pages.Select(p => p.Page.GetPreferredSize(Size.Empty)).ToList();
        foreach (var (_, page) in _pages) page.MinimumSize = new Size(sizes.Max(s => s.Width), sizes.Max(s => s.Height));
        base.OnLoad(e);
    }

    void ShowPage(Tab shown)
    {
        // The new page appears over the old one before that goes, so the window has no reason to resize or flash.
        var next = _pages.First(p => p.Tab == shown).Page;
        next.Visible = true;
        next.BringToFront();
        foreach (var (tab, page) in _pages) (tab.Selected, page.Visible) = (tab == shown, page == next);
    }

    /// <param name="title">Empty for a section below its own tabs.</param>
    protected void Section(string title, string explanation, params Control[] controls)
    {
        var body = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel,
            Padding = new Padding(14, 8, 14, 10), Margin = new Padding(0, 0, 0, 10),
            MinimumSize = new Size(_width + 28, 0), // keeps the sections equally wide
        };
        if (title != "")
        {
            var heading = Theme.Label(title);
            (heading.Font, heading.Margin) = (new Font("Segoe UI Semibold", 10.5f), new Padding(0, 0, 0, 4));
            body.Controls.Add(heading);
        }
        if (explanation != "")
        {
            var text = Theme.Label(explanation, Theme.Muted);
            (text.MaximumSize, text.Margin) = (new Size(_width, 0), new Padding(0, 0, 0, 4));
            body.Controls.Add(text);
        }
        body.Controls.AddRange(controls);
        Add(body);
    }

    /// <summary>Adds something between the sections.</summary>
    protected void Add(Control control) => (_pages.Count > 0 ? _pages[^1].Page : _rows).Controls.Add(control);

    protected static FlowLayoutPanel Line(params Control[] controls)
    {
        var line = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
        line.Controls.AddRange(controls);
        return line;
    }

    /// <summary>Call after the last section.</summary>
    protected void AddClose()
    {
        if (_pages.Count > 0)
        {
            var tabs = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            tabs.Controls.AddRange(_pages.Select(p => (Control)p.Tab).ToArray());
            _rows.Controls.Add(tabs);
            var stack = new Panel { AutoSize = true, Margin = Padding.Empty };
            stack.Controls.AddRange(_pages.Select(p => (Control)p.Page).ToArray());
            _rows.Controls.Add(stack);
            ShowPage(_pages[0].Tab);
        }
        var close = Theme.Button("Close", Close);
        (close.Anchor, close.Margin) = (AnchorStyles.Right, Padding.Empty);
        _rows.Controls.Add(close);
        CancelButton = close; // Esc
        Shown += (_, _) => close.Focus();
    }
}
