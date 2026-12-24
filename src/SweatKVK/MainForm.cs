using System.Diagnostics;

namespace SweatKVK;

public class MainForm : Form
{
    const int ContentWidth = 820;
    const string NewProfile = "+ New profile...";

    Settings _settings;
    readonly CancellationTokenSource _stop = new();
    readonly DateTime _opened = DateTime.UtcNow;

    readonly Toggle _enabled = new() { Text = "Alerts on", AutoSize = true, Margin = new Padding(0, 2, 18, 2), Anchor = AnchorStyles.Left };
    readonly Label _dot = Theme.Label("\u25CF");
    readonly Label _status = Theme.Label("Starting...");
    readonly Label _scenario = Theme.Label("Detecting scenario...");
    readonly Label _bestText = Theme.Label(color: Theme.Muted);
    readonly SelectBox _uses = new() { AccessibleName = "Profile for this scenario", Size = new Size(210, 30), Anchor = AnchorStyles.Right };
    readonly FlowLayoutPanel _tabs = new() { AutoSize = true, WrapContents = false, Margin = new Padding(0, 12, 0, 0) };
    readonly TriggerTable _table = new() { Dock = DockStyle.Top, Height = 250 };
    readonly Label _about = Theme.Label(color: Theme.Muted);
    readonly Button _rename, _delete;
    readonly Slider _volume = new() { Size = new Size(200, 24), Margin = new Padding(0, 4, 10, 4), Anchor = AnchorStyles.Left, AccessibleName = "Volume" };
    readonly Label _volumeText = Theme.Label();
    readonly ToolTip _tips = new() { AutoPopDelay = 15000 };

    string? _found;         // the last status with SPM in it
    double _foundAt;        // when that was, on the watch loop's clock
    bool _missing;          // looked for SPM in the game without ever finding it
    Form _front;            // the window that message boxes belong to
    DateTime _moreClosed;
    readonly Hotkeys _hotkeys = new();
    string? _statsFolder;
    DateTime _statsSeen, _sessionSeen;
    string? _playing;       // the scenario the game has loaded, as far as we know
    bool _guessed;          // it is only the last finished run's scenario
    double? _best;
    IReadOnlyList<(double Second, double Spm)>? _pace; // of the best run, if the game saved it
    int _runs;              // finished ones of this scenario, which the best is from
    Music.LiveMusic? _music; // only while it is on
    Overlay? _overlay;      // only while it is on, in OBS or on the screen
    readonly Dictionary<int, ScreenOverlay> _screens = new(); // by id of the overlay, also while the keybind hides them
    readonly HashSet<int> _opening = new();
    // On its own, as watching the game can wait a second and they must be gone at once when it isn't in front.
    readonly System.Windows.Forms.Timer _screenTimer = new() { Interval = 50 };
    IReadOnlySet<uint> _games = new HashSet<uint>(); // process ids of KovaaK's
    double? _length;        // of a run of this scenario, in seconds
    Task<string?> _musicChange = Task.FromResult<string?>(null);
    bool _finding;          // the best is still being looked up
    Task _refresh = Task.CompletedTask;
    bool _reload = true;    // look at the game's files again
    Profile _shown;         // the profile in the table, which isn't always the one in use

    public MainForm(Settings settings)
    {
        _settings = settings;
        _shown = settings.Default;
        _front = this;
        Text = "SweatKVK";
        Theme.Apply(this);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        Padding = new Padding(18, 14, 18, 14);
        using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("app.ico")!) Icon = new Icon(icon);

        _dot.Margin = new Padding(0, 4, 2, 4);
        _scenario.Font = new Font("Segoe UI Semibold", 13f);
        _scenario.AutoSize = _bestText.AutoSize = _about.AutoSize = _status.AutoSize = false;
        _scenario.AutoEllipsis = _bestText.AutoEllipsis = _about.AutoEllipsis = _status.AutoEllipsis = true;
        _status.Dock = DockStyle.Fill;
        _status.TextAlign = _about.TextAlign = ContentAlignment.MiddleLeft;
        _scenario.Size = new Size(510, 28);
        _bestText.Size = new Size(510, 22);
        _scenario.Margin = Padding.Empty;
        _bestText.Margin = new Padding(2, 0, 0, 0); // lines up with the larger text above

        var gear = new GearButton { Size = new Size(30, 30), Margin = Padding.Empty, Anchor = AnchorStyles.Right };
        gear.Click += (_, _) => OpenSettings();
        _tips.SetToolTip(gear, "Settings");
        var top = new TableLayoutPanel { Size = new Size(ContentWidth, 32), ColumnCount = 4, RowCount = 1, Margin = Padding.Empty };
        for (int i = 0; i < 4; i++) top.ColumnStyles.Add(i == 2 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        top.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        top.Controls.AddRange(new Control[] { _enabled, _dot, _status, gear });

        // What is being played, and the profile that goes with it.
        var card = new TableLayoutPanel
        {
            Width = ContentWidth, Height = 72, ColumnCount = 3, RowCount = 1, BackColor = Theme.Panel, Padding = new Padding(14, 8, 14, 8), Margin = new Padding(0, 10, 0, 0),
        };
        card.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        card.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var names = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Margin = Padding.Empty, Anchor = AnchorStyles.Left };
        names.Controls.AddRange(new Control[] { _scenario, _bestText });
        var uses = Theme.Label("Profile", Theme.Muted);
        uses.Anchor = AnchorStyles.Right;
        card.Controls.AddRange(new Control[] { names, uses, _uses });

        // The table sits in a panel of its own colour, joined to the tabs above it.
        _rename = Theme.Button("Rename...", RenameProfile);
        _delete = Theme.Button("Delete profile", DeleteProfile);
        _about.Dock = DockStyle.Fill;
        _delete.Margin = _delete.Margin with { Right = 0 };
        var add = Theme.Button("+ Add rule", _table.AddTrigger);
        // Padded so that the buttons line up with the boxes above, on both sides.
        var under = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 46, ColumnCount = 4, RowCount = 1, BackColor = Theme.Panel, Padding = new Padding(11, 0, 11, 6) };
        for (int i = 0; i < 4; i++) under.ColumnStyles.Add(i == 1 ? new ColumnStyle(SizeType.Percent, 100) : new ColumnStyle(SizeType.AutoSize));
        under.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        under.Controls.AddRange(new Control[] { add, _about, _rename, _delete });
        var editor = new Panel { Size = new Size(ContentWidth, 300), BackColor = Theme.Panel, Margin = Padding.Empty, Padding = new Padding(6, 4, 6, 4) };
        editor.Controls.Add(_table);
        editor.Controls.Add(under);

        var rows = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Dock = DockStyle.Fill };
        var volumeName = Theme.Label("Volume", Theme.Muted);
        var volume = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 12, 0, 0) };
        volume.Controls.AddRange(new Control[] { volumeName, _volume, _volumeText });
        rows.Controls.AddRange(new Control[] { top, card, _tabs, editor, volume });
        Controls.Add(rows);

        _table.Changed += () => { Save(); ShowScenario(); };
        _table.PlaySound += Play;
        _table.ShowMore += OpenTrigger;
        _uses.Picked += PickProfile;
        _bestText.Click += (_, _) => { if (_statsFolder == null) OpenSettings(); };
        _volume.Value = _settings.Volume;
        ShowVolume();
        _volume.Moved += () => { _settings.Volume = _volume.Value; ShowVolume(); if (_music != null) _music.Volume = _volume.Value / 100.0; };
        _enabled.Checked = _settings.Enabled;
        void ShowEnabled() => _enabled.Text = _enabled.Checked ? "Alerts on" : "Alerts off";
        ShowEnabled();
        _enabled.CheckedChanged += (_, _) => { _settings.Enabled = _enabled.Checked; ShowEnabled(); Save(); };
        FindStats();
        ShowProfile(_settings.Default);

        // Clicking anything that isn't an input leaves the one being used.
        void LeaveOnClick(Control control)
        {
            if (control is Form or Panel or Label) control.MouseDown += (_, _) => { _table.Deselect(); ActiveControl = null; };
            if (control is Form or Panel) foreach (Control child in control.Controls) LeaveOnClick(child);
        }
        LeaveOnClick(this);

        Shown += async (_, _) => await WatchAsync(_stop.Token);
        Shown += async (_, _) => { if (_settings.MusicOn && await MusicChangedAsync() is { } problem) ShowStatus(Theme.Red, "Music: " + problem); };
        if (_settings.Overlays.Any(o => o.ObsOn || o.ScreenOn)) Shown += async (_, _) => { if (await OverlaysChangedAsync() is { } problem) ShowStatus(Theme.Red, "Overlay: " + problem); };
        // Going back to the game: a half-typed number counts, and the volume is saved.
        Deactivate += (_, _) => { _table.EndEdit(); Save(); };
        _screenTimer.Tick += (_, _) => FollowGame();
        _screenTimer.Start();
        FormClosing += (_, _) => { _table.EndEdit(); _stop.Cancel(); Save(); };
    }

    void ShowStatus(Color color, string text)
    {
        _dot.ForeColor = color;
        _status.Text = text;
    }

    /// <summary>
    /// The status while SPM isn't on screen. People look at it by leaving the game, so it has to go on saying
    /// whether SPM was found, instead of only that nothing is being read at the moment.
    /// </summary>
    public static (bool? Good, string Text) StatusWithoutSpm(string? found, double secondsAgo, bool missing) =>
        found != null ? (true, $"{found} \u00B7 {(secondsAgo < 60 ? $"{secondsAgo:0}s" : $"{Math.Floor(secondsAgo / 60)} min")} ago")
        : missing ? (false, "SPM not found. Turn on session stats in KovaaK's")
        : (null, "Ready. Go to KovaaK's and start a run");

    void ShowWithoutSpm(double now)
    {
        var (good, text) = StatusWithoutSpm(_found, now - _foundAt, _missing);
        ShowStatus(good == true ? Theme.Green : good == false ? Theme.Red : Theme.Muted, text);
    }

    void Save()
    {
        try { _settings.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { ShowStatus(Theme.Red, "Couldn't save the settings: " + e.Message); }
    }

    void ShowVolume() => _volumeText.Text = $"{_volume.Value}%";

    // ---- Profiles

    /// <summary>Opens a profile in the table. This doesn't change which one is in use.</summary>
    void ShowProfile(Profile profile)
    {
        _shown = profile;
        _table.Edit(profile.Triggers);
        ShowScenario();
    }

    void ShowTabs(Profile inUse)
    {
        var wanted = _settings.Profiles.Select(p => (p.Name, Selected: p == _shown, InUse: p == inUse && _playing != null)).ToList();
        if (_tabs.Tag is List<(string, bool, bool)> now && now.SequenceEqual(wanted)) return;
        _tabs.Tag = wanted;
        _tabs.SuspendLayout();
        foreach (var old in _tabs.Controls.Cast<Control>().ToList()) old.Dispose();
        var tabs = _settings.Profiles.Select(profile =>
        {
            var tab = new Tab(profile.Name, profile == _shown, profile == inUse && _playing != null);
            tab.Click += (_, _) => ShowProfile(profile);
            _tips.SetToolTip(tab, profile.Name + (tab.InUse ? "\nActive" : "\nInactive"));
            return tab;
        }).ToList();
        var add = new Tab(NewProfile, false, false);
        add.Click += (_, _) => AddProfile();
        var more = new Tab("More \u25BE", false, false);

        int Width(Tab tab) => tab.WidthIn(this) + tab.Margin.Horizontal;
        var always = new HashSet<int> { 0, _settings.Profiles.IndexOf(_shown), _settings.Profiles.IndexOf(inUse) };
        var fit = TabsThatFit(tabs.Select(Width).ToList(), always, LogicalToDeviceUnits(ContentWidth) - Width(add), Width(more));
        _tabs.Controls.AddRange(fit.Select(i => (Control)tabs[i]).ToArray());
        var hidden = _settings.Profiles.Where((_, i) => !fit.Contains(i)).ToList();
        foreach (var tab in tabs.Where((_, i) => !fit.Contains(i))) tab.Dispose();
        if (hidden.Count == 0) more.Dispose();
        else
        {
            more.Click += (_, _) =>
            {
                if ((DateTime.UtcNow - _moreClosed).TotalMilliseconds < 200) return; // the click that closed it
                DropList.Open(_tabs, more.Bounds, hidden.Select(p => p.Name).ToList(), -1, i => ShowProfile(hidden[i]))
                    .Closed += (_, _) => _moreClosed = DateTime.UtcNow;
            };
            _tips.SetToolTip(more, $"{hidden.Count} more profile{(hidden.Count == 1 ? "" : "s")}");
            _tabs.Controls.Add(more);
        }
        _tabs.Controls.Add(add);
        _tabs.ResumeLayout();
    }

    /// <summary>Which tabs to show on one line, in order. The rest go in a list, whose own tab then needs room too.</summary>
    /// <param name="always">Tabs that are shown whatever happens.</param>
    public static List<int> TabsThatFit(IReadOnlyList<int> widths, IReadOnlySet<int> always, int room, int more)
    {
        var all = Enumerable.Range(0, widths.Count).ToList();
        if (widths.Sum() <= room) return all;
        room -= more + always.Sum(i => widths[i]);
        var fit = always.ToList();
        foreach (int i in all.Where(i => !always.Contains(i)))
        {
            if (widths[i] > room) break;
            room -= widths[i];
            fit.Add(i);
        }
        return fit.Order().ToList();
    }
    void PickProfile()
    {
        if (_playing == null) return;
        if (_uses.Index == _settings.Profiles.Count) { AddProfile(); return; }
        var profile = _settings.Profiles[_uses.Index];
        _settings.Assign(_playing, profile);
        Save();
        ShowProfile(profile);
    }

    void AddProfile()
    {
        var name = _playing != null && _settings.Find(_playing) == null ? _playing : "";
        using var dialog = new ProfileDialog("New profile", $"Copy of {_shown.Name}", name, "Create", _playing, n => _settings.Find(n) == null);
        if (dialog.ShowDialog(this) == DialogResult.OK)
        {
            var profile = _settings.AddCopy(_shown, dialog.ProfileName);
            if (dialog.UseNow && _playing != null) _settings.Assign(_playing, profile);
            Save();
            ShowProfile(profile);
        }
        ShowScenario(); // also puts the select box back after cancelling
    }

    void RenameProfile()
    {
        var profile = _shown;
        using var dialog = new ProfileDialog("Rename profile", "", profile.Name, "Rename", null, n => (_settings.Find(n) ?? profile) == profile);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        _settings.Rename(profile, dialog.ProfileName);
        Save();
        ShowScenario();
    }

    void DeleteProfile()
    {
        int count = _settings.ScenariosUsing(_shown).Count;
        var effect = count == 0 ? "" : $" {Scenarios(count)} will go back to {_settings.Default.Name}.";
        if (MessageBox.Show(this, $"Delete the profile \"{_shown.Name}\"?{effect}", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
        _settings.Delete(_shown);
        Save();
        ShowProfile(_settings.ProfileFor(_playing));
    }

    static string Scenarios(int count) => count == 1 ? "1 scenario" : $"{count} scenarios";

    // ---- Settings

    // While the game is in front there is nothing to see of this window, so a voice says what a keybind did.
    void Say(string text) => Play(new Trigger { Sound = AlertSound.Voice, Say = text });

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        int key = Hotkeys.PressedIn(message);
        if (key == 0)
        {
            _enabled.Checked = !_enabled.Checked;
            Say(_enabled.Text);
        }
        else if (key == 1) _ = ToggleMusicAsync();
        else if (key == 2) _ = ToggleOverlayAsync();
        else if (key > 2 && key <= _settings.Profiles.Count + 2)
        {
            if (_playing == null) { Say("No scenario detected"); return; }
            var profile = _settings.Profiles[key - 3];
            _settings.Assign(_playing, profile);
            Save();
            ShowProfile(profile);
            Say(profile.Name);
        }
    }

    /// <summary>Claims the keybinds while the game is in front and gives them back otherwise.</summary>
    void ClaimKeys(bool playing) => _hotkeys.Claim(Handle, playing
        ? _settings.Profiles.Select(p => p.Key).Prepend(_settings.OverlayKey).Prepend(_settings.MusicKey).Prepend(_settings.AlertsKey).Select(Hotkey.Parse).ToList() : Array.Empty<Hotkey?>());

    async Task ToggleMusicAsync()
    {
        _settings.MusicOn = !_settings.MusicOn;
        Say(await MusicChangedAsync() != null ? "Music failed" : _settings.MusicOn ? "Music on" : "Music off");
    }

    /// <summary>Plays what the settings say from now on.</summary>
    /// <returns>What went wrong, or null.</returns>
    Task<string?> MusicChangedAsync()
    {
        var before = _musicChange;
        return _musicChange = Change();

        async Task<string?> Change()
        {
            await before; // one after the other
            string? problem = null;
            var wanted = _settings.MusicOn ? _settings.Song : null;
            if (_settings.MusicOn && wanted == null) problem = "Import a song first";
            StopMusic();
            if (wanted != null)
            {
                try
                {
                    var music = await Task.Run(() => Music.LiveMusic.Open(wanted));
                    if (_stop.IsCancellationRequested) { music.Dispose(); return null; }
                    music.Volume = _volume.Value / 100.0;
                    _music = music;
                    _reload = true; // it needs to know more about the scenario
                }
                catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { problem = e.Message; }
            }
            if (problem != null) _settings.MusicOn = false;
            Save();
            return problem;
        }
    }
    void StopMusic()
    {
        _music?.Dispose();
        _music = null;
    }

    /// <summary>Shows each overlay in OBS and on the screen or not, as the settings say.</summary>
    /// <returns>What went wrong, or null.</returns>
    async Task<string?> OverlaysChangedAsync()
    {
        string? problem = null;
        if (!_settings.Overlays.Any(o => o.ObsOn || o.ScreenOn))
        {
            _overlay?.Dispose();
            _overlay = null;
        }
        else if (_overlay == null)
        {
            try { _overlay = Overlay.Open(); }
            catch (IOException e)
            {
                problem = e.Message;
                foreach (var look in _settings.Overlays) (look.ObsOn, look.ScreenOn) = (false, false);
            }
        }
        _overlay?.Dress(_settings.Overlays);

        bool Wanted(int id) => _settings.Overlays.Any(o => o.Id == id && o.ScreenOn);
        foreach (var id in _screens.Keys.Where(id => !Wanted(id)).ToList())
        {
            _screens.Remove(id, out var gone);
            gone!.Dispose();
        }
        foreach (var id in _settings.Overlays.Where(o => o.ScreenOn && !_settings.ScreenHidden).Select(o => o.Id).ToList())
        {
            if (_screens.ContainsKey(id) || !_opening.Add(id)) continue;
            try
            {
                var screen = await ScreenOverlay.OpenAsync();
                if (_stop.IsCancellationRequested || !Wanted(id)) screen.Dispose();
                else _screens[id] = screen;
            }
            catch (IOException e)
            {
                problem = e.Message;
                foreach (var look in _settings.Overlays) look.ScreenOn = false;
            }
            finally { _opening.Remove(id); }
        }
        Save();
        return problem;
    }

    /// <summary>Shows the overlays on the screen only while the game is in front.</summary>
    void FollowGame()
    {
        if (_screens.Count == 0) return;
        var front = _settings.ScreenHidden ? null : GameScreen.ActiveArea(_games);
        foreach (var (id, screen) in _screens)
            if (_settings.Overlays.Find(o => o.Id == id) is { } look) screen.Follow(look.ScreenOn ? front : null, look);
    }

    async Task ToggleOverlayAsync()    {
        _settings.ToggleScreen();
        if (await OverlaysChangedAsync() != null) Say("Overlay failed"); // otherwise it can be seen
    }
    void Play(Trigger trigger) => _ = AlertSound.PlayAsync(_volume.Value, trigger);

    void OpenTrigger(Trigger trigger)
    {
        using var dialog = new TriggerDialog(trigger, () => { _table.ShowAgain(trigger); ShowScenario(); }, () => Play(trigger));
        dialog.Heard += () => Play(trigger);
        dialog.ShowDialog(this);
        Save();
    }

    void OpenSettings()
    {
        using var dialog = new SettingsDialog(() => (_statsFolder == null ? null : Path.GetDirectoryName(_statsFolder), _settings.GameFolder != null),
            ChooseFolder, () => { _settings.GameFolder = null; Save(); FindStats(); ShowScenario(); }, ExportAll, ImportAll, () => _settings, MusicChangedAsync, OverlaysChangedAsync, () => _overlay?.Dress(_settings.Overlays));
        _front = dialog;
        try { dialog.ShowDialog(this); }
        finally { _front = this; }
        Save();
    }

    const string ExportFilter = "SweatKVK settings|*.zip";

    bool ExportAll()
    {
        using var dialog = new SaveFileDialog { Filter = ExportFilter, FileName = "SweatKVK settings.zip" };
        if (dialog.ShowDialog(_front) != DialogResult.OK) return false;
        try { _settings.Export(dialog.FileName); return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { MessageBox.Show(_front, "Couldn't export: " + e.Message, Text); return false; }
    }

    bool ImportAll()
    {
        using var dialog = new OpenFileDialog { Filter = ExportFilter };
        if (dialog.ShowDialog(_front) != DialogResult.OK) return false;
        if (MessageBox.Show(_front, "This replaces all your current rules and profiles.", Text, MessageBoxButtons.OKCancel) != DialogResult.OK) return false;
        try { Use(Settings.Import(dialog.FileName)); return true; }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            MessageBox.Show(_front, "Couldn't import that file: " + e.Message, Text);
            return false;
        }
    }

    void Use(Settings imported)
    {
        // These belong to this PC.
        (imported.GameFolder, imported.MusicOn, imported.Song) = (_settings.GameFolder, _settings.MusicOn, _settings.Song);
        imported.KeepOverlaysOn(_settings);
        imported.ReadEvery = _settings.ReadEvery;
        imported.KeepKeys(_settings);
        _settings = imported;
        _tabs.Tag = null; // the tabs belong to the old profiles
        _volume.Value = imported.Volume;
        _enabled.Checked = imported.Enabled;
        _ = OverlaysChangedAsync(); // saves too
        ShowProfile(imported.ProfileFor(_playing));
    }

    // ---- The game's files

    void ChooseFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose the FPSAimTrainer folder", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(_front) != DialogResult.OK) return;
        if (StatsHistory.StatsIn(dialog.SelectedPath) == null)
        {
            MessageBox.Show(_front, "That isn't the KovaaK's folder. In Steam, right-click KovaaK's > Manage > Browse local files to see where it is.", Text);
            return;
        }
        _settings.GameFolder = dialog.SelectedPath;
        Save();
        FindStats();
        ShowScenario();
    }

    void FindStats()
    {
        // A folder picked on another PC may not exist on this one.
        var picked = _settings.GameFolder;
        _statsFolder = (picked == null ? null : StatsHistory.StatsIn(picked)) ?? StatsHistory.FindFolder();
        _reload = true;
    }

    /// <summary>Follows the scenario being played and its past runs, whenever the game has saved something new.</summary>
    async Task RefreshScenarioAsync()
    {
        try
        {
            var session = File.GetLastWriteTimeUtc(StatsHistory.SessionFile);
            var stats = _statsFolder == null ? default : Directory.GetLastWriteTimeUtc(_statsFolder);
            if (!_reload && session == _sessionSeen && stats == _statsSeen) return;
            // Let the game finish writing first.
            if (!_reload && DateTime.UtcNow - (session > stats ? session : stats) is { TotalSeconds: >= 0 and < 1 }) return;
            _reload = false;
            var savedBefore = _statsSeen;
            (_sessionSeen, _statsSeen) = (session, stats);

            if (_statsSeen != savedBefore && savedBefore != default) _music?.Finished();
            var folder = _statsFolder;
            var before = _playing;
            (_playing, _guessed) = await Task.Run(() =>
            {
                var loaded = StatsHistory.LoadedScenario(StatsHistory.SessionFile);
                return (loaded ?? (folder == null ? null : StatsHistory.LastPlayed(folder)), loaded == null);
            });
            // An old guess may be another scenario's, so its best isn't used until a run is finished.
            _finding = folder != null && _playing != null && (!_guessed || stats > _opened);
            if (_playing != before || !_finding) (_best, _pace, _length) = (null, null, null);
            // Show the profile now in use, unless the user is busy in this window.
            if (_playing != before && (before == null || ActiveForm == null)) ShowProfile(_settings.ProfileFor(_playing));
            else ShowScenario();
            if (_playing != before && _music != null) _music.Playing = null;
            if (!_finding)
            {
                if (_music != null) _music.Playing = new(_playing, null, null);
                return;
            }

            // Can take seconds the first time with thousands of runs.
            var playing = _playing!;
            var (spms, pace, result, length) = await Task.Run(() =>
            {
                var runs = StatsHistory.Runs(folder!, playing);
                return (runs.Select(r => r.Spm).ToList(), runs.Count > 0 ? RunPace.Read(RunPace.FileFor(runs.MaxBy(r => r.Spm).File)) : null,
                    runs.Count > 0 ? StatsHistory.Result(runs[^1].File) : null, StatsHistory.RunLength(folder!, playing));
            });
            (_pace, _length) = (pace, length);
            if (result is { } last) _overlay?.Finish(last.End, last.Spm, last.Accuracy);
            (_best, _runs) = (spms.Count > 0 ? spms.Max() : null, spms.Count);
            _finding = false;
            ShowScenario();
            if (_music == null) return;
            var scenario = await Task.Run(() => new Music.LiveMusic.Scenario(playing, Music.Scale.From(spms), length));
            if (_music != null) _music.Playing = scenario;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _reload = true; }
    }

    void ShowScenario()
    {
        var inUse = _settings.ProfileFor(_playing);
        _scenario.Text = _playing ?? "No scenario detected";
        _bestText.Text = _playing == null ? "% of best unavailable"
            : _statsFolder == null ? "Game folder not found. Click to select"
            : _finding && _best == null ? "Loading best SPM..."
            : _guessed && _best == null ? "Detected from last run. % of best available after next run"
            : _best == null ? "No runs yet. % of best available after first run"
            : $"Best: {_best:N0} SPM  \u00B7  {_runs:N0} {(_runs == 1 ? "run" : "runs")}"
                + string.Concat(inUse.Triggers.Where(t => t.Metric == Metric.SpmPercentOfBest).Select(t => t.Value).Distinct().Where(p => p != 100).Take(3)
                    .Select(p => $"  \u00B7  {p:0.###}% is {_best * p / 100:N0}"))
                + (_guessed ? "  \u00B7  detected from last run" : "");
        bool noFolder = _playing != null && _statsFolder == null;
        (_bestText.ForeColor, _bestText.Cursor) = noFolder ? (Theme.Orange, Cursors.Hand) : (Theme.Muted, Cursors.Default);
        _tips.SetToolTip(_scenario, _scenario.Text);
        _tips.SetToolTip(_bestText, _bestText.Text);

        _uses.Enabled = _playing != null;
        _uses.SetItems(_settings.Profiles.Select(p => p.Name).Append(NewProfile), _settings.Profiles.IndexOf(inUse));
        ShowTabs(inUse);

        bool isDefault = _shown == _settings.Default;
        var users = _settings.ScenariosUsing(_shown);
        _rename.Visible = _delete.Visible = !isDefault;
        bool never = _shown.Triggers.Any(t => t.Enabled && t.NeverPlays);
        _about.Text = never ? "Invalid rule: End must be after Start (SPM and KPS start at 3 s)"
            : isDefault ? "Default for all scenarios"
            : users.Count == 0 ? "Not assigned" : $"Used by {Scenarios(users.Count)}";
        _about.ForeColor = never ? Theme.Red : Theme.Muted;
        _tips.SetToolTip(_about, users.Count > 0 ? string.Join("\n", users) : _about.Text);
    }

    // ---- Watching the screen

    async Task WatchAsync(CancellationToken stop)
    {
        try
        {
            var reader = new PanelReader();
            var monitor = new RunMonitor();
            var rules = new AlertRules();
            var clock = Stopwatch.StartNew();
            PanelReader.Panel? panel = null;
            Rectangle lastGame = default;
            IReadOnlySet<uint> kovaaks = new HashSet<uint>();
            double nextScan = 0;
            bool seenKovaaks = false;
            int misses = 0;
            bool black = false;

            while (true)
            {
                int wait = _settings.ReadEvery; // reading takes about 20 ms on top
                bool playing = false, away = false;
                try
                {
                    if (clock.Elapsed.TotalSeconds >= nextScan)
                    {
                        var programs = ProcessList.Scan();
                        nextScan = clock.Elapsed.TotalSeconds + 1;
                        kovaaks = programs.KovaaksIds();
                        if (seenKovaaks && kovaaks.Count == 0)
                        {
                            // The game was closed: start afresh when it is back.
                            (monitor, rules) = (new RunMonitor(), new AlertRules());
                            panel = null;
                            (_found, _missing) = (null, false);
                            _music?.Quit();
                            _overlay?.Follow(null, null, null);
                        }
                        seenKovaaks = kovaaks.Count > 0;
                        // Not waited for, so that alerts carry on meanwhile.
                        if (_refresh.IsCompleted)
                        {
                            await _refresh; // passes on an error
                            _refresh = RefreshScenarioAsync();
                        }
                    }

                    var front = GameScreen.ActiveArea(kovaaks);
                    ClaimKeys(front != null);
                    _games = kovaaks;
                    if (kovaaks.Count > 0) _overlay?.Follow(_playing, _best, _pace, _length);
                    if (!_settings.Enabled && _music == null && _overlay == null)
                    {
                        // Off means off: nothing is captured, and runs are tracked afresh once back on.
                        (monitor, rules) = (new RunMonitor(), new AlertRules());
                        panel = null;
                        ShowStatus(Theme.Muted, "Alerts disabled");
                    }
                    else if (kovaaks.Count == 0)
                    {
                        ShowStatus(Theme.Muted, "Waiting for KovaaK's");
                        wait = 1000;
                    }
                    else if (GameScreen.ActiveArea(kovaaks) is not { } game)
                    {
                        away = true;
                        ShowWithoutSpm(clock.Elapsed.TotalSeconds);
                        wait = 1000;
                    }
                    else
                    {
                        if (game != lastGame) panel = null;
                        lastGame = game;
                        if (panel == null)
                        {
                            using var full = GameScreen.Capture(game, game, kovaaks);
                            if (full != null) (panel, black) = await Task.Run(async () => (await reader.LocateAsync(full), GameScreen.IsBlack(full)), stop);
                            misses = 0;
                        }
                        if (panel == null)
                        {
                            _missing = true;
                            if (black) ShowStatus(Theme.Red, "No game image. Use borderless or windowed fullscreen");
                            else ShowWithoutSpm(clock.Elapsed.TotalSeconds); // perhaps only a menu
                            wait = 1000;
                        }
                        else
                        {
                            playing = true;
                            var area = panel.Area;
                            area.Offset(game.Location);
                            double now = clock.Elapsed.TotalSeconds;
                            using var image = GameScreen.Capture(area, game, kovaaks);
                            var found = panel;
                            var reading = image == null ? null
                                : await Task.Run(() => reader.ReadAsync(image, found.Pitch), stop);
                            if (reading == null)
                            {
                                if (++misses >= 8) panel = null; // moved or hidden: look for it again
                            }
                            else
                            {
                                misses = 0;
                                monitor.Best = _best;
                                monitor.Feed(reading, now);
                                var fired = rules.Feed(monitor, reading, now, _settings.Enabled ? _settings.ProfileFor(_playing).Triggers : Enumerable.Empty<Trigger>());
                                if (rules.Unsure) wait = 1;
                                _music?.Feed(monitor, reading, now);
                                _overlay?.Feed(monitor);
                                if (monitor.Interrupted) AlertSound.StopAlerts();
                                foreach (var trigger in fired)
                                {
                                    if (trigger.PerMiss) _ = AlertSound.RestartAsync(_volume.Value, trigger);
                                    else if (!trigger.Loop) _ = AlertSound.QueueAsync(_volume.Value, trigger);
                                    _table.Flash(trigger);
                                }
                                AlertSound.Loop(_volume.Value, rules.Looping);
                                if (reading.Spm is { } spm)
                                {
                                    _foundAt = now;
                                    _found = $"SPM found: {spm:N0}"
                                        + (reading.Accuracy is { } accuracy ? $" \u00B7 accuracy {accuracy:N1}%" : "") + (monitor.RunSeconds is { } run
                                        ? $" \u00B7 {run}s into run{(rules.Fired > 0 ? $" \u00B7 {rules.Fired} triggered" : "")}"
                                        : " \u00B7 waiting for next run");
                                    ShowStatus(Theme.Green, _found);
                                }
                            }
                        }
                    }
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    ShowStatus(Theme.Red, "Screen capture unavailable, retrying"); // e.g. lock screen or UAC prompt
                    wait = 1000;
                }
                if (misses > 0 || !playing) _music?.Feed(monitor, null, clock.Elapsed.TotalSeconds, away); // a pause hides the panel
                if (!playing)
                {
                    // Left the game or its run, or alerts are off: even a long sound ends here.
                    rules.Interrupt();
                    AlertSound.StopAlerts();
                }
                await Task.Delay(wait, stop);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { ShowStatus(Theme.Red, "Stopped: " + e.Message); }
        finally
        {
            AlertSound.StopAlerts();
            StopMusic();
            _screenTimer.Dispose();
            foreach (var screen in _screens.Values) screen.Dispose();
            _overlay?.Dispose();
            if (IsHandleCreated) ClaimKeys(false);
        }
    }
}
