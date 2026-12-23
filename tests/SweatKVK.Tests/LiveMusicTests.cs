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
}