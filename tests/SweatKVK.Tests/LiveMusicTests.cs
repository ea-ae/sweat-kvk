using SweatKVK;
using SweatKVK.Music;
using Xunit;

public class LiveMusicTests
{
    [Fact]
    public void A_run_seen_late_ends_when_it_really_ends()
    {
        var music = new Heard();
        new RunLayer(music).Started(12, new(1000, 11), 60, since: 10);
        Assert.Equal(70, music.Due);
    }

    [Fact]
    public void A_pause_noticed_late_moves_the_end_by_all_of_it()
    {
        var music = new Heard();
        var run = new RunLayer(music);
        run.Started(0, new(1000, 11), 60);
        run.Paused(22, since: 20);
        run.Resumed(30);
        Assert.Equal(70, music.Due);
        Assert.Equal(new[] { "start", "pause", "resume" }, music.Calls);
    }

    [Theory]
    [InlineData(1020, "best end")]
    [InlineData(900, "end")]
    public void The_run_tells_how_to_end(double spm, string end)
    {
        var music = new Heard();
        var run = new RunLayer(music);
        run.Started(0, new(1000, 11), 60);
        for (double now = 0; now < 60; now += 0.125) run.Feed(now, spm);
        Assert.Equal(new[] { "start", end }, music.Calls);
        Assert.Null(music.Wanted);
    }

    [Fact]
    public void Close_to_the_best_only_the_result_tells()
    {
        var music = new Heard();
        var run = new RunLayer(music);
        run.Started(0, new(1000, 11), 60);
        for (double now = 0; now < 60; now += 0.125) run.Feed(now, 999);
        Assert.Equal(new[] { "start" }, music.Calls);
        run.Finished(true);
        Assert.Equal(new[] { "start", "best end" }, music.Calls);
    }

    [Fact]
    public void The_right_scenario_counts_even_if_it_is_only_known_after_the_start()
    {
        var music = new Heard();
        var run = new RunLayer(music);
        run.Started(0, new(1341, 11), 60);
        double now = 0;
        void Play(double until) { for (; now < until; now += 0.125) run.Feed(now, 1444); }
        Play(2);
        run.Known(new(1520, 11), 45);
        Assert.Equal((45, 45), (music.Due, music.Length));
        Assert.Null(music.Wanted);
        Play(30);
        Assert.Equal(70, music.Wanted!.Value, 6); // 95%, and not the 108% of the scenario before
        run.Known(null, null);
        Assert.Equal((null, null), (music.Due, music.Length));
        Play(35);
        Assert.Equal((60, false), (music.Wanted, music.MayExceed));
        Assert.Equal(new[] { "start" }, music.Calls);
    }

    [Fact]
    public void The_right_scenario_counts_after_a_wrong_number_too()
    {
        var music = new Heard();
        var run = new RunLayer(music);
        run.Started(0, new(1341, 11), 60);
        double now = 0;
        void Play(double until) { for (; now < until; now += 0.125) run.Feed(now, 1444); }
        Play(20);
        Assert.InRange(music.Wanted!.Value, 100, 150);
        Assert.True(music.MayExceed);
        run.Paused(20);
        run.Known(new(1520, 11), 50);
        Assert.Equal((60, 50), (music.Due, music.Length)); // the end is told again after the pause
        Assert.Equal((null, false), (music.Wanted, music.MayExceed));
        run.Resumed(30);
        Assert.Equal(60, music.Due);
        now = 30;
        Play(30.5);
        Assert.InRange(music.Wanted!.Value, 1, 49);     // up again from nothing
        Play(35);
        Assert.Equal(70, music.Wanted!.Value, 6);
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
}
