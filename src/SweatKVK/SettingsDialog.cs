using System.Diagnostics;

namespace SweatKVK;

/// <summary>What isn't needed day to day: the game folder, moving settings around, and about the app.</summary>
sealed class SettingsDialog : SectionDialog
{
    const string Web = "https://github.com/ea-ae/sweat-kvk";
    const int TextWidth = 510;

    /// <param name="gameFolder">Where the game was found, or null, and whether the user picked that folder.</param>
    /// <param name="export">Returns whether it was done, rather than cancelled.</param>
    public SettingsDialog(Func<(string? Path, bool Picked)> gameFolder, Action choose, Action findAutomatically, Func<bool> export, Func<bool> import,
        Func<Settings> current)
        : base("Settings", TextWidth)
    {
        Page("General");
        var folder = Theme.Label();
        (folder.AutoSize, folder.AutoEllipsis, folder.Size, folder.Margin) = (false, true, new Size(TextWidth, 22), new Padding(0, 0, 0, 4));
        Button automatic = null!;
        void ShowFolder()
        {
            var (path, picked) = gameFolder();
            folder.Text = path ?? "Not found. Choose the FPSAimTrainer folder";
            folder.ForeColor = path != null ? Theme.Text : Theme.Orange;
            Tips.SetToolTip(folder, folder.Text);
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

        Page("Keybinds");
        var note = Theme.Label("", Theme.Orange);
        // Gives a reason not to take the key, or null after taking it.
        string? Take(Hotkey? key, string? other, Action<string?> set)
        {
            if (key is { } wanted)
            {
                if (wanted.ToString() == other) return "The other keybind already uses that";
                if (!Hotkeys.IsFree(Handle, wanted)) return "Another program already uses that";
            }
            set(key?.ToString());
            return null;
        }
        Control Bind(string name, Func<string?> get, Func<string?> other, Action<string?> set)
        {
            var label = Theme.Label(name);
            (label.AutoSize, label.Size, label.TextAlign) = (false, new Size(230, 26), ContentAlignment.MiddleLeft);
            var box = new KeyBox(Hotkey.Parse(get()), key => Take(key, other(), set), text => note.Text = text)
                { Size = new Size(150, 30), Margin = new Padding(0, 3, 8, 3), Anchor = AnchorStyles.Left, AccessibleName = name };
            return Line(label, box, Theme.Button("Clear", box.Clear));
        }
        Section("Keybinds", "Only work while KovaaK's is in front, so other programs and games keep their keys. A voice says what changed.",
            Bind("Alerts on or off", () => current().AlertsKey, () => current().ProfileKey, key => current().AlertsKey = key),
            Bind("Next profile for this scenario", () => current().ProfileKey, () => current().AlertsKey, key => current().ProfileKey = key),
            note);

        Page("About");
        var version = typeof(SettingsDialog).Assembly.GetName().Version!;
        Section($"SweatKVK {version.ToString(3)}", "Free and open source, under the AGPL-3.0 license. Not affiliated with KovaaK's.",
            Line(Link("Latest version", "/releases/latest"), Link("GitHub", ""), Link("License", "/blob/master/LICENSE"), Link("Report a problem", "/issues")));

        AddClose();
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
