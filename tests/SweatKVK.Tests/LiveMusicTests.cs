using SweatKVK;
using SweatKVK.Music;
using Xunit;

public class LiveMusicTests
{
    sealed class Heard : IMusic
    {
        public List<string> Calls { get; } = new();
        public double? Due { get; private set; }
        public double Intensity { get; set; }
        public void Start(double now) => Calls.Add("start");
        public bool Restart() { Calls.Add("restart"); return true; }
        public void EndAt(double? due) => Due = due;
        public void End(bool big) => Calls.Add(big ? "big end" : "end");
        public void Pause(double now) => Calls.Add("pause");
        public void Resume(double now) => Calls.Add("resume");
    }

    static IIntensity Steady() => Intensity.Create(IntensityMode.Pace, 1000);

    [Fact]
    public void A_run_seen_late_ends_when_it_really_ends()
    {
        var music = new Heard();
        new RunLayer(music).Started(12, Steady(), 1000, 60, since: 10);
        Assert.Equal(70, music.Due);
    }

    [Fact]
    public void A_pause_noticed_late_moves_the_end_by_all_of_it()
    {
        var music = new Heard();
        var run = new RunLayer(music);
        run.Started(0, Steady(), 1000, 60);
        run.Paused(22, since: 20);
        run.Resumed(30);
        Assert.Equal(70, music.Due);
        Assert.Equal(new[] { "start", "pause", "resume" }, music.Calls);
    }

    [Fact]
    public void The_monitor_tells_when_each_run_started()
    {
        var monitor = new RunMonitor();
        void Read(double now, int seconds, int shots) => monitor.Feed(new Reading(seconds, 500, shots, shots), now, Array.Empty<Trigger>());
        Read(0, 100, 0); Read(0.2, 100, 0);
        Assert.Equal(1, monitor.Runs);
        for (int i = 1; i <= 20; i++) Read(i, 100 + i, i * 2);
        Assert.Equal(1, monitor.Runs);
        Read(21, 121, 1); Read(21.2, 121, 1);
        Assert.Equal(2, monitor.Runs);
        Assert.Equal(21, monitor.RunStartedAt);
    }

    [Theory]
    [InlineData("12:00:00.500", "2026.01.01-12.01.00", 60)]
    [InlineData("23:59:30.200", "2026.01.02-00.00.30", 60)]
    public void The_length_of_a_run_comes_from_its_file(string start, string end, double length)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            File.WriteAllText(Path.Combine(folder, $"Some Scenario - Challenge - {end} Stats.csv"), $"Challenge Start:,{start}\nScore:,900\n");
            Assert.Equal(length, StatsHistory.RunLength(folder, "Some Scenario"));
            Assert.Equal(900, StatsHistory.BestSpm(folder, "Some Scenario"));
            Assert.Null(StatsHistory.RunLength(folder, "Another"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void A_key_belongs_to_one_thing_only()
    {
        var settings = new Settings();
        var key = Hotkey.Parse("Ctrl+F9");
        settings.Bind(key, null);
        Assert.Equal("Toggle alerts", settings.Bind(key, null, music: true));
        Assert.Null(settings.AlertsKey);
        Assert.Equal("Ctrl+F9", settings.MusicKey);
        Assert.Equal("Toggle music", settings.Bind(key, settings.Default));
        Assert.Null(settings.MusicKey);
    }

    static string Zip(params (string Name, string Text)[] files)
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory().FullName, "song.zip");
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (name, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        return path;
    }

    [Fact]
    public void A_zip_that_is_no_song_is_refused()
    {
        Assert.Contains("preset.json", Assert.Throws<InvalidDataException>(() => SongArchive.Check(Zip(("readme.txt", "hello")))).Message);
        Assert.Throws<InvalidDataException>(() => SongArchive.Check(Zip(("preset.json", "{ \"nonsense\": 1 }"))));
        var text = Path.Combine(Directory.CreateTempSubdirectory().FullName, "song.zip");
        File.WriteAllText(text, "not a zip at all");
        Assert.Throws<InvalidDataException>(() => SongArchive.Check(text));
    }

    [Theory]
    [InlineData("{}", true)]
    [InlineData("{ \"cuts\": [[1, 2, 1, 2, 0]], \"hits\": [[1, 1, 1]], \"parts\": [[1, 1]] }", true)]
    [InlineData("{ \"cuts\": [[1, 2]] }", false)]
    [InlineData("{ \"cuts\": null }", false)]
    public void Cuts_have_to_be_complete(string json, bool right)
    {
        if (right) CutTable.Parse(json);
        else Assert.Throws<InvalidDataException>(() => CutTable.Parse(json));
    }

    [Fact]
    public void Without_a_tempo_change_the_song_plays_exactly()
    {
        var random = new Random(1);
        var song = Enumerable.Range(0, SongPlayer.Rate * 2 * 6).Select(_ => (float)(random.NextDouble() - 0.5)).ToArray();
        var player = new SongPlayer(song, new CutTable()) { Volume = 1 };
        player.Do(new PlayBar(0.5, 1, new[] { 1.0, 5.0 }, new[] { 4.0 }, ""));
        var sound = new float[SongPlayer.Rate * 2 * 4];
        player.Mix(sound);
        int at = (int)(SongPlayer.Rate * 2.5), from = SongPlayer.Rate * 3; // half a second in is second 1 of the song
        Assert.Equal(song.AsSpan(from * 2, 2000).ToArray(), sound.AsSpan(at * 2, 2000).ToArray());
    }

    [Fact]
    public void Drums_and_bass_can_leave_on_a_beat_and_come_back()
    {
        float[] Tone(float level) => Enumerable.Repeat(level, SongPlayer.Rate * 2 * 10).ToArray();
        var player = new SongPlayer(Tone(0.5f), new CutTable(), Tone(0.2f)) { Volume = 1 };
        void Band(double at, double volume) => player.Do(new SetLayers(at, new Dictionary<string, double> { [Follower.Band] = volume }, 0));
        player.Do(new PlayBar(0, 1, new[] { 0.0, 9 }, new[] { 9.0 }, ""));
        Band(2, 0);
        Band(4, 1);
        var sound = new float[SongPlayer.Rate * 2 * 6];
        player.Mix(sound);
        float At(double second) => sound[(int)(second * SongPlayer.Rate) * 2];
        Assert.Equal(new[] { 0.5f, 0.2f, 0.2f, 0.5f }, new[] { At(1.9), At(2.01), At(3.9), At(4.01) });
    }

    // 2 minutes with a bar every 2 seconds: calm, then loud from 60 on, with a way back at 100.
    static Preset Song() => Preset.Parse($$"""
        { "name": "Test", "initial": "all", "start": 0,
          "song": { "length": 125, "beatsPerBar": 4, "barsPerRound": 4, "beats": [{{string.Join(", ", Enumerable.Range(0, 241).Select(i => FormattableString.Invariant($"{i * 0.5}")))}}] },
          "sections": { "all": { "first": 1, "last": 60 } }, "states": { "all": {} },
          "clips": { "last hit": { "parts": [[120, 122]] }, "new best": { "parts": [[120, 122]] }, "restart hit": { "parts": [[120, 122]] }, "quiet end": { "ring": 2 } },
          "follower": { "energy": [[0, 30], [60, 85]], "quiet": [{ "from": 0, "to": 60, "energy": 15, "below": 22 }],
            "jumps": { "up": [{ "from": 20, "to": 60 }, { "from": 40, "to": 70 }], "loop": [{ "from": 54, "to": 12 }], "down": [{ "from": 80, "to": 10 }, { "from": 100, "to": 10 }] },
            "starts": [10], "verse": 10, "calm": 50, "leave": 100, "hit": 90, "hitOn": { "in": "all" } } }
        """);

    [Fact]
    public void The_quiet_level_can_be_reached_from_everywhere_and_left_again()
    {
        for (double loud = 5; loud < 60; loud += 3.5)
        {
            var music = new Follower(Song()) { Intensity = 48 };
            music.Start(0);
            void Go(double from, double to) { for (double now = from; now < to; now += 0.125) music.Feed(now); }
            music.Intensity = 90;
            Go(0, loud);
            music.Intensity = 5;
            Go(loud, loud + 50);
            Assert.Equal(15, music.Energy);
            music.Intensity = 90;
            Go(loud + 50, loud + 53);
            Assert.True(music.Energy >= 30, $"{loud}: {music.Energy}"); // the band is back at the next bar line
        }
    }

    [Fact]
    public void It_starts_without_the_band_and_a_quiet_run_ends_quietly()
    {
        var music = new Follower(Song()) { Intensity = 48 };
        music.Start(0);
        var first = music.Feed(0);
        Assert.Equal(0, Assert.Single(first.OfType<SetLayers>()).Volumes[Follower.Band]);
        music.Intensity = 40;
        Assert.Equal(1, Assert.Single(Enumerable.Range(1, 40).SelectMany(i => music.Feed(i / 8.0)).OfType<SetLayers>()).Volumes[Follower.Band]);
        music.Intensity = 10;
        for (double now = 5; now < 10; now += 0.125) music.Feed(now);
        music.End(false);
        Assert.Equal("quiet end", Assert.Single(Enumerable.Range(80, 40).SelectMany(i => music.Feed(i / 8.0)).OfType<PlayClip>()).Name);
    }
}