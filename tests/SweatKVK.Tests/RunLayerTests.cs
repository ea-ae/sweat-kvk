using SweatKVK.Music;
using Xunit;

/// <summary>Music that only remembers what it was told.</summary>
sealed class Heard : IMusic
{
    public List<string> Calls { get; } = new();
    public double? Due { get; private set; }
    public double? Length { get; private set; }
    public double? Wanted { get; set; }
    public bool MayExceed { get; set; }
    public void Start(double now, double? length)
    {
        Calls.Add("start");
        Length = length;
    }
    public void Lasts(double? length) => Length = length;
    public void Restart() => Calls.Add("restart");
    public void EndAt(double? due) => Due = due;
    public void End(bool best) => Calls.Add(best ? "best end" : "end");
    public void Pause(double now) => Calls.Add("pause");
    public void Resume(double now) => Calls.Add("resume");
}

/// <summary>How a run becomes one number.</summary>
public class RunLayerTests
{
    /// <summary>A run with a best of 1000 and no end, read 8 times a second.</summary>
    sealed class Run
    {
        public readonly Heard Music = new();
        public readonly RunLayer Layer;
        public double Now;

        public Run(double? best = 1000)
        {
            Layer = new(Music);
            Layer.Started(0, best > 0 ? new(best.Value, 11) : null, null);
        }

        public double Wanted => Music.Wanted!.Value;

        /// <returns>What was wanted after each reading, and when.</returns>
        public List<(double At, double Wanted, bool MayExceed)> Play(double until, Func<double, double?> spm)
        {
            var wanted = new List<(double, double, bool)>();
            while (Now < until - 1e-9)
            {
                Now += 0.125;
                Layer.Feed(Now, spm(Now));
                if (Music.Wanted is { } now) wanted.Add((Now, now, Music.MayExceed));
            }
            return wanted;
        }

        public List<(double At, double Wanted, bool MayExceed)> Play(double until, double? spm) => Play(until, _ => spm);
    }

    static double Raw(double spm) => Math.Clamp((spm / 10 - 81) * 5, 0, 150);

    static double Between(double x, params (double X, double Y)[] points)
    {
        int next = Array.FindIndex(points, p => p.X >= x);
        if (next <= 0) return next < 0 ? points[^1].Y : points[0].Y;
        var (from, to) = (points[next - 1], points[next]);
        return from.Y + (to.Y - from.Y) * (x - from.X) / (to.X - from.X);
    }

    [Theory]
    [InlineData(500, 0)]
    [InlineData(810, 0)]
    [InlineData(880, 35)]
    [InlineData(950, 70)]
    [InlineData(1000, 95)]
    [InlineData(1040, 115)]
    [InlineData(1050, 120)]
    [InlineData(1100, 145)]
    [InlineData(1150, 150)]
    [InlineData(2000, 150)]
    public void A_steady_run_gets_exactly_to_the_number_of_its_pace(double spm, double wanted)
    {
        var run = new Run();
        run.Play(30, spm);
        Assert.Equal(wanted, run.Wanted, 6);
    }

    [Fact]
    public void It_starts_from_nothing_and_a_crazy_start_gets_to_the_top_at_about_10_seconds()
    {
        var run = new Run();
        var wanted = run.Play(30, 2000);
        Assert.InRange(wanted[0].Wanted, 0, 1);
        Assert.InRange(wanted.First(w => w.Wanted >= 50).At, 4, 6);
        Assert.InRange(wanted.First(w => w.Wanted >= 95).At, 9, 11);
        Assert.InRange(wanted.First(w => w.Wanted >= 100).At, 10, 13);
        Assert.InRange(wanted.First(w => w.Wanted >= 135).At, 13, 17); // so far above only a while later
    }

    [Theory]
    [InlineData(1, 25)]
    [InlineData(3, 35)]
    [InlineData(5, 50)]
    public void An_early_spike_of_2_seconds_does_not_get_far(double at, double most)
    {
        var run = new Run();
        run.Play(at, 810);
        Assert.InRange(run.Play(at + 2, 2000).Concat(run.Play(20, 810)).Max(w => w.Wanted), 1, most);
        Assert.Equal(0, run.Wanted, 6);
    }

    [Fact]
    public void A_short_peak_at_12_seconds_hardly_gets_above_the_best()
    {
        // As in a real run, with a best of 142.
        var run = new Run(142);
        var wanted = run.Play(20, t => Between(t, (0, 100), (6, 125), (10.4, 141), (11.7, 146), (14, 134)));
        Assert.InRange(wanted.Max(w => w.Wanted), 75, 97);
        run = new Run(142);
        wanted = run.Play(20, t => Between(t, (10.4, 141), (11.7, 146), (14, 134))); // as high from the first second
        Assert.InRange(wanted.Max(w => w.Wanted), 90, 100);
    }

    [Fact]
    public void The_later_it_is_the_faster_it_rises()
    {
        double Takes(double at)
        {
            var run = new Run();
            run.Play(at, 900);
            return run.Play(at + 20, 1050).First(w => w.Wanted >= 75).At - at;
        }
        var takes = new[] { 5.0, 10, 20, 40 }.Select(Takes).ToArray();
        Assert.Equal(takes.OrderDescending(), takes);
        Assert.InRange(takes[1], 1, 2.5);
        Assert.InRange(takes[3], 0, 0.75);
    }

    [Fact]
    public void Up_it_never_jumps_ahead_of_the_pace()
    {
        var random = new Random(1);
        var run = new Run();
        double spm = 950;
        var raw = new List<double>();
        foreach (var (at, wanted, _) in run.Play(300, _ => { raw.Add(Raw(spm = Math.Clamp(spm + random.Next(-20, 21), 800, 1100))); return spm; }))
        {
            int i = (int)(at * 8) - 1;
            Assert.InRange(wanted, 0, raw.Skip(i - 8).Take(9).Max() + 1e-6); // apart from the second until it goes down
        }
    }

    [Fact]
    public void Down_it_goes_after_a_second_and_then_all_the_way()
    {
        var run = new Run();
        run.Play(30, 1050);
        Assert.All(run.Play(31, 900), w => Assert.Equal(120, w.Wanted, 6));
        Assert.Equal(45, run.Play(31.25, 900)[^1].Wanted, 6);
    }

    [Fact]
    public void While_the_pace_falls_it_follows_a_second_later()
    {
        var run = new Run();
        run.Play(30, 1050);
        foreach (var (at, wanted, _) in run.Play(45, t => 1050 - (t - 30) * 10).Where(w => w.At > 31.5)) Assert.Equal(Raw(1050 - (at - 31) * 10), wanted, 6);
    }

    [Fact]
    public void A_fall_that_does_not_last_a_second_changes_nothing()
    {
        var run = new Run();
        run.Play(30, 1050);
        Assert.All(run.Play(30.875, 500).Concat(run.Play(40, 1050)), w => Assert.Equal(120, w.Wanted, 6));
    }

    [Theory]
    [InlineData(2900)]
    [InlineData(100)]
    public void One_misread_number_changes_nothing(double misread)
    {
        var run = new Run();
        run.Play(40, 950);
        Assert.All(run.Play(40.125, misread).Concat(run.Play(45, 950)), w => Assert.Equal(70, w.Wanted, 6));
        run.Play(48, _ => null);                                                               // nor after a while without any
        Assert.All(run.Play(48.125, misread).Concat(run.Play(55, 950)), w => Assert.Equal(70, w.Wanted, 6));
    }

    [Fact]
    public void Nothing_is_known_until_the_spm_was_read()
    {
        var run = new Run();
        Assert.Empty(run.Play(3, _ => null));
        Assert.Null(run.Music.Wanted);
        Assert.InRange(run.Play(3.5, 2000)[^1].Wanted, 0, 15); // that time doesn't count for the way up
    }

    [Fact]
    public void A_great_run_that_gets_worse_still_rises()
    {
        var run = new Run();
        run.Play(3, 2000);
        double before = run.Wanted;
        var wanted = run.Play(14, t => Math.Max(1500, 2000 - (t - 3) * 100)); // from 200% to 150%
        Assert.InRange(before, 0, 50);
        Assert.Equal(wanted.Select(w => w.Wanted).Order(), wanted.Select(w => w.Wanted));
        Assert.InRange(run.Wanted, 100, 150);
        run.Play(20, 1500);
        Assert.Equal(150, run.Wanted, 6);
    }

    [Fact]
    public void Without_a_best_it_is_60_all_along()
    {
        var run = new Run(null);
        Assert.Equal(60, run.Wanted);
        Assert.All(run.Play(30, 100).Concat(run.Play(60, 2000)), w => Assert.Equal((60, false), (w.Wanted, w.MayExceed)));
    }

    [Theory]
    [InlineData(999, false)]
    [InlineData(1000, true)]
    [InlineData(1200, true)]
    public void It_may_be_more_intense_from_the_best_on(double spm, bool may)
    {
        var run = new Run();
        run.Play(30, spm);
        Assert.Equal(may, run.Music.MayExceed);
    }

    [Fact]
    public void It_may_not_be_more_intense_on_the_way_down_or_after_a_lucky_start()
    {
        var run = new Run();
        Assert.All(run.Play(5, 2000), w => Assert.False(w.MayExceed));
        Assert.True(run.Play(30, 1050)[^1].MayExceed);
        Assert.All(run.Play(34, t => 1050 - (t - 30) * 10).Where(w => w.At > 31.125), w => Assert.False(w.MayExceed)); // 101% is still above the best
        Assert.True(run.Play(37, 1010)[^1].MayExceed);
        Assert.False(run.Play(37.125, 990)[^1].MayExceed); // below the best it is at once
    }

    [Fact]
    public void A_pause_does_not_count()
    {
        var (run, still) = (new Run(), new Run());
        run.Play(8, 1050);
        still.Play(8, 1050);
        run.Layer.Paused(8);
        double before = run.Wanted;
        run.Play(60, 500);
        Assert.Equal(before, run.Wanted);
        run.Layer.Resumed(60);
        run.Play(62, 1050);
        still.Play(10, 1050);
        Assert.Equal(still.Wanted, run.Wanted, 6);
        // Noticed late, and the first reading after it is a misread one.
        run.Play(90, 1050);
        run.Layer.Paused(90, since: 88.5);
        run.Layer.Resumed(120);
        run.Now = 120;
        Assert.All(run.Play(120.25, 500).Concat(run.Play(125, 1050)), w => Assert.Equal(120, w.Wanted, 6));
    }

    [Fact]
    public void A_new_run_starts_from_nothing_again()
    {
        var run = new Run();
        run.Play(40, 1050);
        run.Layer.Restarted(40);
        Assert.Equal((null, false), (run.Music.Wanted, run.Music.MayExceed));
        run.Layer.Started(40, new(1000, 11), 60);
        Assert.Null(run.Music.Wanted);
        Assert.InRange(run.Play(41, 1050)[^1].Wanted, 0, 5);
        Assert.InRange(run.Play(45, 1050)[^1].Wanted, 30, 65);
    }

    [Fact]
    public void A_run_seen_late_is_followed_quickly()
    {
        var music = new Heard();
        var layer = new RunLayer(music);
        layer.Started(100, new(1000, 11), 60, since: 60);
        for (double now = 100.125; now <= 102; now += 0.125) layer.Feed(now, 1050);
        Assert.InRange(music.Wanted!.Value, 95, 105);
    }
}
