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
        Action ShowKeys = null!; // the profiles are others after an import
        Page("General");
        var folder = Theme.Label();
        (folder.AutoSize, folder.AutoEllipsis, folder.Size, folder.Margin) = (false, true, new Size(TextWidth, 22), new Padding(0, 0, 0, 4));
        Button automatic = null!;
        void ShowFolder()
        {
            var (path, picked) = gameFolder();
            folder.Text = path ?? "Not found";
            folder.ForeColor = path != null ? Theme.Text : Theme.Orange;
            Tips.SetToolTip(folder, folder.Text);
            automatic.Visible = picked; // already automatic otherwise
        }
        automatic = Theme.Button("Auto-detect", () => { findAutomatically(); ShowFolder(); });
        Section("Game folder", "FPSAimTrainer folder, used for % of best.",
            folder, Line(Theme.Button("Change...", () => { choose(); ShowFolder(); }), automatic));
        ShowFolder();

        var done = Theme.Label("", Theme.Green);
        Section("Backup", "Rules, profiles, volume and custom sounds in one file.",
            Line(Theme.Button("Export...", () => { if (export()) done.Text = "Exported"; }),
                Theme.Button("Import...", () => { if (import()) { done.Text = "Imported"; ShowKeys(); } }), done));

        Page("Keybinds");
        var note = Theme.Label("", Theme.Orange);
        var boxes = new List<(KeyBox Box, Func<string?> Key)>();
        Control Bind(string name, Profile? profile, Func<string?> now, bool music = false)
        {
            var label = Theme.Label(name);
            (label.AutoSize, label.AutoEllipsis, label.Size, label.TextAlign) = (false, true, new Size(230, 26), ContentAlignment.MiddleLeft);
            // Gives a reason not to take the key, or null after taking it.
            string? Take(Hotkey? key)
            {
                if (key is { } wanted && !Hotkeys.IsFree(Handle, wanted)) return "Used by another program";
                if (current().Bind(key, profile, music) is { } taken) note.Text = $"Removed from: {taken}";
                foreach (var (other, itsKey) in boxes) other.ShowKey(Hotkey.Parse(itsKey()));
                return null;
            }
            var box = new KeyBox(Hotkey.Parse(now()), Take, text => note.Text = text)
                { Size = new Size(150, 30), Margin = new Padding(0, 3, 8, 3), Anchor = AnchorStyles.Left, AccessibleName = name };
            boxes.Add((box, now));
            return Line(label, box, Theme.Button("Clear", box.Clear));
        }
        var keys = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty,
            AutoSize = true, AutoScroll = true, MinimumSize = new Size(TextWidth, 0), MaximumSize = new Size(TextWidth, 190), // scrolls with many profiles
        };
        DropList.DarkScrollBar(keys);
        ShowKeys = () =>
        {
            boxes.Clear();
            foreach (var old in keys.Controls.Cast<Control>().ToList()) old.Dispose();
            var rows = new List<Control> { Bind("Toggle alerts", null, () => current().AlertsKey) };
            if (Music.LiveMusic.Available) rows.Add(Bind("Toggle music", null, () => current().MusicKey, true));
            rows.AddRange(current().Profiles.Select(p => Bind("Profile: " + p.Name, p, () => p.Key)));
            if (IsHandleCreated) foreach (var row in rows) row.Scale(new SizeF(DeviceDpi / 96f, DeviceDpi / 96f)); // the window has done so with the others
            keys.Controls.AddRange(rows.ToArray());
        };
        ShowKeys();
        Section("Keybinds", "Active only while KovaaK's is focused. Profile keys apply to the current scenario.",
            keys, note);
        Page("About");
        var version = typeof(SettingsDialog).Assembly.GetName().Version!;
        Section($"SweatKVK {version.ToString(3)}", "Free and open source, under the AGPL-3.0 license. Not affiliated with KovaaK's.",
            Line(Link("Releases", "/releases/latest"), Link("GitHub", ""), Link("License", "/blob/master/LICENSE"), Link("Report issue", "/issues")));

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
