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
        Func<Settings> current, Func<Task<string?>> musicChanged, Func<Task<string?>> overlaysChanged, Action overlaysDressed)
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

        var interval = new SelectBox { Size = new Size(150, 30), Margin = new Padding(0, 3, 8, 3), AccessibleName = "Reading interval" };
        void ShowInterval() => interval.SetItems(Settings.ReadChoices.Select((ms, i) => i == 0 ? $"{ms} ms (default)" : $"{ms} ms"),
            Math.Max(0, Array.FindLastIndex(Settings.ReadChoices, ms => ms <= current().ReadEvery)));
        interval.Picked += () => current().ReadEvery = Settings.ReadChoices[interval.Index];
        ShowInterval();
        Section("Reading interval", "How often the screen is read. Longer uses less CPU, but alerts, music and overlays react later.", interval);

        var done = Theme.Label("", Theme.Green);        Section("Backup", "Rules, profiles, volume and custom sounds in one file.",
            Line(Theme.Button("Export...", () => { if (export()) done.Text = "Exported"; }),
                Theme.Button("Import...", () => { if (import()) { done.Text = "Imported"; ShowKeys(); ShowInterval(); MusicShown(); OverlaysShown(); } }), done));

        Page("Music");
        MusicPage(current, musicChanged);

        Page("Overlays");
        OverlaysPage(current, overlaysChanged, overlaysDressed);

        Page("Keybinds");
        var note = Theme.Label("", Theme.Orange);
        var boxes = new List<(KeyBox Box, Func<string?> Key)>();
        Control Bind(string name, Profile? profile, Func<string?> now, Switchable which = Switchable.Alerts)
        {
            var label = Theme.Label(name);
            (label.AutoSize, label.AutoEllipsis, label.Size, label.TextAlign) = (false, true, new Size(230, 26), ContentAlignment.MiddleLeft);
            // Gives a reason not to take the key, or null after taking it.
            string? Take(Hotkey? key)
            {
                if (key is { } wanted && !Hotkeys.IsFree(Handle, wanted)) return "Used by another program";
                if (current().Bind(key, profile, which) is { } taken) note.Text = $"Removed from: {taken}";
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
            rows.Add(Bind("Toggle music", null, () => current().MusicKey, Switchable.Music));
            rows.Add(Bind("Toggle on-screen overlay", null, () => current().OverlayKey, Switchable.Overlay));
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

    /// <param name="changed">Turns the overlays on or off as the settings say, and gives a problem or null.</param>
    /// <param name="dressed">Applies how they look.</param>
    void OverlaysPage(Func<Settings> current, Func<Task<string?>> changed, Action dressed)
    {
        OverlayLook shown = current().Overlays[0];
        bool showing = false;
        var parts = new List<Action>(); // each shows its part of the overlay that is picked
        var pick = new SelectBox { Size = new Size(150, 30), Margin = new Padding(0, 3, 8, 3), Anchor = AnchorStyles.Left, AccessibleName = "Overlay" };
        Button rename = null!, delete = null!;

        void Show(OverlayLook look)
        {
            shown = look;
            showing = true;
            var all = current().Overlays;
            pick.SetItems(all.Select(o => o.Name), all.IndexOf(look));
            rename.Enabled = delete.Enabled = look != all[0];
            foreach (var part in parts) part();
            showing = false;
        }
        Toggle Switch(string text, string tip, Func<OverlayLook, bool> get, Action<OverlayLook, bool> set, Action applied)
        {
            var toggle = new Toggle { Text = text, AutoSize = true, Margin = new Padding(0, 3, 1, 3) };
            if (tip != "") Tips.SetToolTip(toggle, tip);
            toggle.CheckedChanged += (_, _) =>
            {
                if (showing) return;
                set(shown, toggle.Checked);
                applied();
            };
            parts.Add(() => toggle.Checked = get(shown));
            return toggle;
        }
        SelectBox Choice(string name, string[] items, Func<OverlayLook, int> get, Action<OverlayLook, int> set)
        {
            var box = new SelectBox { Size = new Size(150, 30), Margin = new Padding(0, 3, 18, 3), Anchor = AnchorStyles.Left, AccessibleName = name };
            box.Picked += () => { set(shown, box.Index); Show(shown); dressed(); };
            parts.Add(() => box.SetItems(items, get(shown)));
            return box;
        }
        Label Name(string text)
        {
            var label = Theme.Label(text, Theme.Muted);
            (label.AutoSize, label.Size, label.TextAlign) = (false, new Size(64, 26), ContentAlignment.MiddleLeft);
            return label;
        }
        Control Row(string name, params Control[] controls) => Line(controls.Prepend(Name(name)).ToArray());
        string? AskName(string title, string name, string action)
        {
            using var dialog = new ProfileDialog(title, "", name, action, null, n => !current().Overlays.Any(o => (o != shown || action == "Add") && o.Name.Equals(n, StringComparison.OrdinalIgnoreCase)));
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.ProfileName : null;
        }

        // ---- Which one

        pick.Picked += () => Show(current().Overlays[pick.Index]);
        var add = Theme.Button("New...", () =>
        {
            if (AskName("New overlay", "", "Add") is not { } name) return;
            Show(current().AddOverlay(shown, name));
            dressed();
        });
        rename = Theme.Button("Rename...", () =>
        {
            if (AskName("Rename overlay", shown.Name, "Rename") is not { } name) return;
            shown.Name = name;
            Show(shown);
        });
        delete = Theme.Button("Delete", async () =>
        {
            if (MessageBox.Show(this, $"Delete \"{shown.Name}\"?", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            current().Overlays.Remove(shown);
            Show(current().Overlays[0]);
            await changed();
        });
        var reset = Theme.Button("Reset", () => { Show(current().ResetOverlay(shown)); dressed(); });
        Tips.SetToolTip(reset, "Back to the standard settings");
        Section("Overlay", "Live graph of SPM, accuracy and PB, for OBS, on-screen or both.", Line(pick, add, rename, delete, reset));

        // ---- What both have

        var style = Choice("Style", new[] { "Lines", "Panel", "Keys" }, l => (int)l.Style, (l, i) => l.Style = (OverlayStyle)i);
        var numbers = Choice("Numbers", new[] { "At the lines", "Fixed" }, l => l.FixedNumbers ? 1 : 0, (l, i) => l.FixedNumbers = i == 1);
        parts.Add(() => numbers.Enabled = shown.Style == OverlayStyle.Lines); // the others have their own place for them
        var scale = Choice("Scale", new[] { "Automatic", "Linear around PB", "Log around PB", "Fixed log" }, l => (int)l.Scale, (l, i) => l.Scale = (OverlayScale)i);
        Tips.SetToolTip(scale, "Automatic: fits the graph to the run\nAround PB: the PB stays in place, the rest rescales\nFixed log: nothing ever rescales");
        Section("Look", "",
            Row("Style", style, Name("Numbers"), numbers),
            Row("Scale", scale),
            Row("Show", Switch("PB pace", "The SPM of your best run", l => l.Pace, (l, v) => l.Pace = v, dressed),
                Switch("Accuracy", "Line and number", l => l.Accuracy, (l, v) => l.Accuracy = v, dressed)),
            Row("PB effects", Switch("Lead", "Fills the gap to your best run", l => l.Lead, (l, v) => l.Lead = v, dressed),
                Switch("Glint", "Light passes over the SPM number", l => l.Glint, (l, v) => l.Glint = v, dressed),
                Switch("Shine", "Light runs along the line", l => l.Shine, (l, v) => l.Shine = v, dressed),
                Switch("Sparks", "Chips fly off the line", l => l.Sparks, (l, v) => l.Sparks = v, dressed),
                Switch("Pulse", "Frames open up around the end of the line", l => l.Pulse, (l, v) => l.Pulse = v, dressed)));

        // ---- What each has for itself

        Tab obsTab = new("OBS", true, false), screenTab = new("On-screen", false, false);
        Label obsNote = Theme.Label("", Theme.Orange), screenNote = Theme.Label("", Theme.Orange);
        async void Switched(Label note)
        {
            Show(shown);
            var problem = await changed();
            if (IsDisposed) return;
            Show(shown);
            if (problem != null) (note.Text, note.ForeColor) = (problem, Theme.Orange);
        }

        var url = Theme.Label();
        var copied = Theme.Label("", Theme.Green);
        var copy = Theme.Button("Copy URL", () =>
        {
            try { Clipboard.SetText(shown.Url); copied.Text = "Copied"; }
            catch (System.Runtime.InteropServices.ExternalException) { copied.Text = "Clipboard in use, try again"; }
        });
        var preview = Theme.Button("Preview", () => OpenPage(shown.Url + "?demo&preview"));
        Tips.SetToolTip(preview, "Opens in your browser and follows the settings");
        parts.Add(() =>
        {
            (obsTab.InUse, screenTab.InUse) = (shown.ObsOn, shown.ScreenOn);
            preview.Enabled = current().Overlays.Any(o => o.ObsOn || o.ScreenOn); // the page isn't there otherwise
            (url.Text, copied.Text, obsNote.Text) = (shown.Url, "", "");
            (screenNote.Text, screenNote.ForeColor) = (shown.ScreenOn && current().ScreenHidden ? "Hidden with the keybind" : "", Theme.Muted);
        });
        var obs = Pane(Line(Switch("On", "", l => l.ObsOn, (l, v) => l.ObsOn = v, () => Switched(obsNote)), obsNote),
            Theme.Label($"Sources > + > Browser. Paste the URL and set width {Overlay.Width}, height {Overlay.Height}.", Theme.Muted), url, Line(copy, preview, copied));

        var fades = new int?[] { null, 10, 25, 50, 75, 90 };
        var fade = Choice("Fade out", fades.Select(f => f == null ? "Never" : $"{f}% into run").ToArray(),
            l => Math.Max(0, Array.IndexOf(fades, l.ScreenFade)), (l, i) => l.ScreenFade = fades[i]);
        Tips.SetToolTip(fade, "Hidden from then until the run ends");
        var screen = Pane(Line(Switch("On", "", l => l.ScreenOn, (l, v) =>
            {
                l.ScreenOn = v;
                if (v) current().ScreenHidden = false;
            }, () => Switched(screenNote)), screenNote),
            Row("Position", Choice("Position", new[] { "Top left", "Top", "Top right", "Bottom left", "Bottom", "Bottom right" }, l => (int)l.ScreenPlace, (l, i) => l.ScreenPlace = (ScreenPlace)i),
                Name("Size"), Choice("Size", new[] { "Small", "Medium", "Large" }, l => (int)l.ScreenSize, (l, i) => l.ScreenSize = (ScreenSize)i)),
            Row("Fade out", fade, Switch("Hide from capture", "Leaves it out of recordings and streams of the screen.\nIf off, keep it clear of the stats panel, which is read from the screen too",
                l => l.ScreenUncaptured, (l, v) => l.ScreenUncaptured = v, () => { })));

        // Equally high, so that switching doesn't move anything.
        static FlowLayoutPanel Pane(params Control[] controls)
        {
            var pane = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty, MinimumSize = new Size(TextWidth, 124) };
            pane.Controls.AddRange(controls);
            return pane;
        }
        void Turn(bool toObs) => (obsTab.Selected, screenTab.Selected, obs.Visible, screen.Visible) = (toObs, !toObs, toObs, !toObs);
        obsTab.Click += (_, _) => Turn(true);
        screenTab.Click += (_, _) => Turn(false);
        Add(Line(obsTab, screenTab));
        Section("", "", obs, screen);
        Turn(true);

        Show(shown);
        OverlaysShown = () => Show(current().Overlays[0]);
    }
    /// <summary>Shows the overlays anew, after an import.</summary>
    Action OverlaysShown = () => { };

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
        link.LinkClicked += (_, _) => OpenPage(Web + page);
        return link;
    }

    static void OpenPage(string page)
    {
        try { Process.Start(new ProcessStartInfo(page) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { MessageBox.Show(ActiveForm, "Couldn't open the browser. The page is " + page, "SweatKVK"); }
    }
}
