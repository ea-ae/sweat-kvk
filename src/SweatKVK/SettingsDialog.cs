using System.Diagnostics;

namespace SweatKVK;

/// <summary>What isn't needed day to day: the game folder, moving settings around, and about the app.</summary>
sealed class SettingsDialog : Form
{
    const string Web = "https://github.com/ea-ae/sweat-kvk";
    const int TextWidth = 510;

    /// <param name="gameFolder">Where the game was found, or null, and whether the user picked that folder.</param>
    /// <param name="export">Returns whether it was done, rather than cancelled.</param>
    public SettingsDialog(Func<(string? Path, bool Picked)> gameFolder, Action choose, Action findAutomatically, Func<bool> export, Func<bool> import)
    {
        Text = "Settings";
        Theme.Apply(this);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        MinimizeBox = MaximizeBox = ShowInTaskbar = false;
        Padding = new Padding(18, 14, 18, 14);

        var tips = new ToolTip();
        Disposed += (_, _) => tips.Dispose();
        var rows = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };

        void Section(string title, string text, params Control[] controls)
        {
            var body = new FlowLayoutPanel
            {
                AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel,
                Padding = new Padding(14, 8, 14, 10), Margin = new Padding(0, 0, 0, 10),
            };
            var heading = Theme.Label(title);
            heading.Font = new Font("Segoe UI Semibold", 10.5f);
            heading.Margin = new Padding(0, 0, 0, 2);
            var explanation = Theme.Label(text, Theme.Muted);
            explanation.MinimumSize = new Size(TextWidth, 0); // keeps the sections equally wide
            explanation.MaximumSize = new Size(TextWidth, 0);
            explanation.Margin = new Padding(0, 0, 0, 4);
            body.Controls.Add(heading);
            body.Controls.Add(explanation);
            body.Controls.AddRange(controls);
            rows.Controls.Add(body);
        }
        static FlowLayoutPanel Line(params Control[] controls)
        {
            var line = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty, WrapContents = false };
            line.Controls.AddRange(controls);
            return line;
        }

        var folder = Theme.Label();
        (folder.AutoSize, folder.AutoEllipsis, folder.Size, folder.Margin) = (false, true, new Size(TextWidth, 22), new Padding(0, 0, 0, 4));
        Button automatic = null!;
        void ShowFolder()
        {
            var (path, picked) = gameFolder();
            folder.Text = path ?? "Not found. Choose the FPSAimTrainer folder";
            folder.ForeColor = path != null ? Theme.Text : Theme.Orange;
            tips.SetToolTip(folder, folder.Text);
            automatic.Visible = picked; // already automatic otherwise
        }
        automatic = Theme.Button("Find automatically", () => { findAutomatically(); ShowFolder(); });
        Section("Game folder", "Where KovaaK's keeps your runs. Used for % of best.",
            folder, Line(Theme.Button("Change...", () => { choose(); ShowFolder(); }), automatic));
        ShowFolder();

        var done = Theme.Label("", Theme.Green);
        Section("Backup", "Your triggers, profiles, volume and own sounds in one file, for a backup or a friend.",
            Line(Theme.Button("Export all...", () => { if (export()) done.Text = "Exported"; }),
                Theme.Button("Import...", () => { if (import()) done.Text = "Imported"; }), done));

        var version = typeof(SettingsDialog).Assembly.GetName().Version!;
        Section($"SweatKVK {version.ToString(3)}", "Free and open source, under the AGPL-3.0 license. Not affiliated with KovaaK's.",
            Line(Link("Check for updates", "/releases/latest"), Link("GitHub", ""), Link("License", "/blob/master/LICENSE"), Link("Report a problem", "/issues")));

        var close = Theme.Button("Close", Close);
        (close.Anchor, close.Margin) = (AnchorStyles.Right, Padding.Empty);
        rows.Controls.Add(close);
        Controls.Add(rows);
        CancelButton = close; // Esc
        Shown += (_, _) => close.Focus();
    }

    /// <summary>Opens a page in the browser. The app itself never goes online.</summary>
    static LinkLabel Link(string text, string page)
    {
        var link = new LinkLabel
        {
            Text = text, AutoSize = true, LinkColor = Theme.Accent, ActiveLinkColor = Theme.Text, VisitedLinkColor = Theme.Accent,
            LinkBehavior = LinkBehavior.HoverUnderline, Margin = new Padding(0, 2, 18, 2),
        };
        link.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(Web + page) { UseShellExecute = true })?.Dispose(); }
            catch (System.ComponentModel.Win32Exception) { MessageBox.Show(link.FindForm(), "Couldn't open the browser. The page is " + Web + page, "SweatKVK"); }
        };
        return link;
    }
}
