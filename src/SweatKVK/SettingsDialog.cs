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
        Func<Settings> current, Func<Task<string?>> musicChanged, Func<string?> overlayChanged)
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
                Theme.Button("Import...", () => { if (import()) { done.Text = "Imported"; ShowKeys(); MusicShown(); } }), done));

        Page("Music");
        MusicPage(current, musicChanged);

        Page("Overlay");
        OverlayPage(current, overlayChanged);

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
            rows.Add(Bind("Toggle music", null, () => current().MusicKey, true));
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

    /// <param name="changed">Applies the settings, and gives a problem or null.</param>
    void OverlayPage(Func<Settings> current, Func<string?> changed)
    {
        var on = new Toggle { Text = "On", AutoSize = true, Checked = current().OverlayOn };
        var note = Theme.Label("", Theme.Orange);
        (note.AutoSize, note.AutoEllipsis, note.Size, note.Margin) = (false, true, new Size(TextWidth, 22), new Padding(0, 4, 0, 4));
        on.CheckedChanged += (_, _) =>
        {
            if (on.Checked == current().OverlayOn) return;
            current().OverlayOn = on.Checked;
            note.Text = changed() ?? "";
            on.Checked = current().OverlayOn;
        };
        var pace = new Toggle { Text = "PB pace", AutoSize = true, Checked = current().OverlayPace };
        pace.CheckedChanged += (_, _) => current().OverlayPace = pace.Checked;
        var accuracy = new Toggle { Text = "Accuracy", AutoSize = true, Checked = current().OverlayAccuracy };
        accuracy.CheckedChanged += (_, _) => current().OverlayAccuracy = accuracy.Checked;
        var effects = new Toggle { Text = "Effects", AutoSize = true, Checked = current().OverlayEffects };
        effects.CheckedChanged += (_, _) => current().OverlayEffects = effects.Checked;
        var still = new Toggle { Text = "Fixed numbers", AutoSize = true, Checked = current().OverlayFixed };
        still.CheckedChanged += (_, _) => current().OverlayFixed = still.Checked;
        var copied = Theme.Label("", Theme.Green);
        var copy = Theme.Button("Copy URL", () =>
        {
            try { Clipboard.SetText(Overlay.Address); copied.Text = "Copied"; }
            catch (System.Runtime.InteropServices.ExternalException) { copied.Text = ""; note.Text = "Clipboard in use by another program"; }
        });
        Section("OBS overlay", "Live graph of SPM, accuracy and PB.", on, note);
        Section("Show", "", pace, accuracy, effects, still);
        Section("Browser source", $"Width {Overlay.Width}, height {Overlay.Height}.", Theme.Label(Overlay.Address), Line(copy, copied));
    }

    /// <param name="changed">Applies the settings, and gives a problem or null.</param>
    void MusicPage(Func<Settings> current, Func<Task<string?>> changed)
    {
        var on = new Toggle { Text = "On", AutoSize = true, Checked = current().MusicOn };
        var note = Theme.Label("", Theme.Orange);
        (note.AutoSize, note.AutoEllipsis, note.Size, note.Margin) = (false, true, new Size(TextWidth, 22), new Padding(0, 4, 0, 4));
        var songs = new ListBox
        {
            Size = new Size(TextWidth, 104), IntegralHeight = false, BorderStyle = BorderStyle.None, BackColor = Theme.Field, ForeColor = Theme.Text,
            Margin = new Padding(0, 2, 0, 6), AccessibleName = "Songs", DrawMode = DrawMode.OwnerDrawFixed, ItemHeight = 26,
        };
        DropList.DarkScrollBar(songs);
        songs.HandleCreated += (_, _) => songs.ItemHeight = LogicalToDeviceUnits(26);
        songs.DrawItem += (_, e) =>
        {
            if (e.Index < 0) return;
            bool picked = e.State.HasFlag(DrawItemState.Selected);
            using var back = new SolidBrush(picked ? Theme.Selected : Theme.Field);
            e.Graphics.FillRectangle(back, e.Bounds);
            TextRenderer.DrawText(e.Graphics, (string)songs.Items[e.Index], songs.Font, Rectangle.Inflate(e.Bounds, -LogicalToDeviceUnits(8), 0), picked ? Theme.Accent : Theme.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        Button export = null!, remove = null!;
        bool showing = false;
        void ShowNow()
        {
            showing = true;
            songs.Items.Clear();
            songs.Items.AddRange(Music.SongArchive.Names().ToArray<object>());
            songs.SelectedItem = current().Song;
            on.Checked = current().MusicOn;
            export.Enabled = remove.Enabled = songs.SelectedItem != null;
            showing = false;
        }
        void Note(string text, Color? color = null) => (note.Text, note.ForeColor) = (text, color ?? Theme.Orange);
        async void Apply()
        {
            Note("");
            var problem = await changed();
            if (IsDisposed) return;
            Note(problem ?? "");
            ShowNow();
        }
        async void Import()
        {
            using var dialog = new OpenFileDialog { Filter = "Song|*.zip" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            Note("");
            try
            {
                string? password = null;
                if (Music.SongArchive.HasPassword(dialog.FileName))
                {
                    using var ask = new PasswordDialog("Import song", "Import", needed: true);
                    if (ask.ShowDialog(this) != DialogResult.OK) return;
                    password = ask.Password;
                }
                var name = await Task.Run(() => Music.SongArchive.Check(dialog.FileName, password));
                if (IsDisposed) return;
                if (Music.SongArchive.Names().Contains(name, StringComparer.OrdinalIgnoreCase)
                    && MessageBox.Show(this, $"Replace \"{name}\"?", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return;
                await Task.Run(() => Music.SongArchive.Add(dialog.FileName, name, password));
                current().Song = name;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                if (!IsDisposed) Note("Couldn't import: " + e.Message);
                return;
            }
            if (!IsDisposed) Apply();
        }
        async void Export()
        {
            if (songs.SelectedItem is not string name) return;
            using var ask = new PasswordDialog("Export song", "Export...", needed: false);
            if (ask.ShowDialog(this) != DialogResult.OK) return;
            using var dialog = new SaveFileDialog { Filter = "Song|*.zip", FileName = name + ".zip" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            Note("Exporting...", Theme.Muted);
            export.Enabled = false;
            try
            {
                await Task.Run(() => Music.SongArchive.Export(name, dialog.FileName, ask.Password));
                if (!IsDisposed) Note("Exported", Theme.Green);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { if (!IsDisposed) Note("Couldn't export: " + e.Message); }
            if (!IsDisposed) export.Enabled = songs.SelectedItem != null;
        }
        void Remove()
        {
            if (songs.SelectedItem is not string name || MessageBox.Show(this, $"Remove \"{name}\"?", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            try { Music.SongArchive.Remove(name); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Note("Couldn't remove it: " + e.Message); return; }
            current().Song = Music.SongArchive.Names().FirstOrDefault();
            if (current().Song == null) current().MusicOn = false;
            Apply();
        }
        export = Theme.Button("Export...", Export);
        remove = Theme.Button("Remove", Remove);
        songs.SelectedIndexChanged += (_, _) => { if (!showing && songs.SelectedItem is string name && name != current().Song) { current().Song = name; Apply(); } };
        on.CheckedChanged += (_, _) => { if (!showing) { current().MusicOn = on.Checked; Apply(); } };
        Section("Dynamic music", "A song that follows how your run is going.", on);
        Section("Songs", "Each song is one .zip file. The selected one plays.", songs, Line(Theme.Button("Import...", Import), export, remove), note);
        ShowNow();
        MusicShown = ShowNow;
    }

    /// <summary>Shows the music settings anew, after an import.</summary>
    Action MusicShown = () => { };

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
