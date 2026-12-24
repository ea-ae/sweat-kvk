using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class TriggerTests
{
    // The average is absurd right after a restart, as the first kill is divided by almost no time.
    [Theory]
    [InlineData(Metric.Spm, 1500)]
    [InlineData(Metric.SpmPercentOfBest, 100)]
    [InlineData(Metric.KillsPerSecond, 3)]
    public void SpeedIsIgnoredInTheFirstSeconds(Metric metric, double value)
    {
        foreach (var loop in new[] { false, true })
        {
            var monitor = new WatchedRun();
            var trigger = new Trigger { Metric = metric, Above = true, Value = value, After = 0, Loop = loop };
            int? Heard(double from, double until, Func<double, int> spm)
            {
                for (double t = from; t < until; t += 0.25)
                    if (monitor.Feed(new Reading(100 + (int)t, spm(t), 1, (int)t + 1, Kps: spm(t) / 60.0), t, new[] { trigger }, 1500).Count > 0) return (int)t;
                return null;
            }
            Assert.Null(Heard(0, 10, t => t < 3 ? 1_000_000 : 100));
            Assert.Empty(monitor.Looping);

            monitor = new WatchedRun();
            Assert.Equal(3, Heard(0, 10, _ => 1600)); // a really good start still counts
        }
    }
    [Fact]
    public void DipsShorterThanTheHoldTimeAreIgnored()
    {
        var monitor = new WatchedRun();
        var below900 = new[] { new Trigger { Metric = Metric.Spm, Value = 900, HoldFor = 1 } };
        for (int i = 0; i < 240; i++) // one minute, dipping for 0.75 of every 3 seconds
            Assert.Empty(monitor.Feed(new Reading(i / 4, i % 12 < 3 ? 880 : 920, i / 4, i / 2), i * 0.25, below900));
    }

    [Fact]
    public void AMissIsHeardAtTheNextReadingButNotIfItWasMisread()
    {
        var monitor = new WatchedRun();
        var missed = new[] { new Trigger { Metric = Metric.Misses, Above = true, Value = 0, After = 1 } };
        List<Trigger> Feed(double t, int misses) => monitor.Feed(new Reading(100 + (int)t, 800, (int)t, (int)(t * 2), 90, 1, 1, misses), t, missed);
        for (double t = 0; t < 10; t += 0.12) { Assert.Empty(Feed(t, 0)); Assert.False(monitor.Unsure); }
        Assert.Empty(Feed(10.08, 1));
        Assert.True(monitor.Unsure);
        Assert.Empty(Feed(10.11, 0));  // misread
        Assert.False(monitor.Unsure);
        Assert.Empty(Feed(10.2, 1));
        Assert.Single(Feed(10.23, 1));
        for (double t = 10.3; t < 20; t += 0.12) { Assert.Empty(Feed(t, 2)); Assert.False(monitor.Unsure); } // once per run
    }

    // Run seconds at which it is heard, to the half second. The misses are what the panel shows at each reading, 8 a second.
    static string HeardMisses(Trigger trigger, Func<double, int?> misses, WatchedRun? monitor = null, double from = 0, double until = 20)
    {
        monitor ??= new WatchedRun();
        var heard = new List<string>();
        for (double t = from; t < until; t += monitor.Unsure ? 0.02 : 0.125)
            if (monitor.Feed(new Reading(100 + (int)t, 800, (int)(t - from), (int)((t - from) * 9), 90, 1, 0.1, misses(t)), t, new[] { trigger }).Count > 0)
                heard.Add((Math.Floor((t - from) * 2) / 2).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
        return string.Join(" ", heard);
    }

    static Trigger EveryMiss(double above = 0) => new() { Metric = Metric.Misses, Above = true, Value = above, After = 1, EveryMiss = true };

    [Fact]
    public void EveryMissIsHeard()
    {
        Func<double, int?> three = t => t < 5 ? 0 : t < 5.5 ? 1 : t < 12 ? 2 : 3;
        Assert.Equal("5.0 5.5 12.0", HeardMisses(EveryMiss(), three));
        Assert.Equal("12.0", HeardMisses(EveryMiss(2), three));
        Assert.Equal("", HeardMisses(EveryMiss(), t => t is > 7 and < 7.13 ? 9 : 0));      // one misread
        Assert.Equal("5.0", HeardMisses(EveryMiss(), t => t < 5 ? 0 : t is > 7 and < 7.5 ? null : 1)); // unread for a while
        Assert.Equal("", HeardMisses(EveryMiss(), t => t < 0.5 ? 0 : 1));                  // before its start
    }

    [Fact]
    public void EveryMissStartsOverWithTheRunAndNeverScansWithoutEnd()
    {
        var monitor = new WatchedRun();
        Assert.Equal("5.0", HeardMisses(EveryMiss(), t => t < 5 ? 0 : 1, monitor));
        Assert.Equal("3.0", HeardMisses(EveryMiss(), t => t < 23 ? 0 : 1, monitor, 20, 40));

        monitor = new WatchedRun(); // misses all the time, as when tracking
        int readings = 0;
        HeardMisses(EveryMiss(), t => { readings++; return (int)(t * 30); }, monitor);
        Assert.InRange(readings, 160, 260);
    }

    [Fact]
    public void EveryMissOnlyMeansSomethingForMissesAboveANumber()
    {
        var trigger = EveryMiss();
        Assert.True(trigger.PerMiss);
        trigger.Above = false;
        Assert.False(trigger.PerMiss);
        (trigger.Above, trigger.Metric) = (true, Metric.Spm);
        Assert.False(trigger.PerMiss);
    }

    [Theory]
    [InlineData("\"HoldFor\":1", 0)] // was the least there was
    [InlineData("\"HoldFor\":4", 4)]
    [InlineData("\"Hold\":1", 1)]
    [InlineData("\"Hold\":0", 0)]
    public void OldHoldTimesAreTakenOver(string saved, int expected)
    {
        var trigger = Settings.Parse("{\"Profiles\":[{\"Name\":\"Default\",\"Triggers\":[{\"Metric\":\"Misses\"," + saved + "}]}]}").Default.Triggers[0];
        Assert.Equal(expected, trigger.HoldFor);
        Assert.DoesNotContain("HoldFor", System.Text.Json.JsonSerializer.Serialize(trigger));
    }

    // One minute with steady values: when each trigger goes off, in run seconds.
    static string Fired(params Trigger[] triggers)
    {
        var monitor = new WatchedRun();
        return string.Join(" ", Enumerable.Range(0, 240).SelectMany(i => monitor
            .Feed(new Reading(i / 4, 800, i / 4, i / 2, 80, 1.2, 0.7, i / 10), i * 0.25, triggers, 1000)
            .Select(t => $"{Array.IndexOf(triggers, t)}@{i / 4}")));
    }

    [Theory]
    [InlineData(Metric.Spm, false, 801, true)]
    [InlineData(Metric.Spm, false, 800, false)]
    [InlineData(Metric.Spm, true, 799, true)]
    [InlineData(Metric.SpmPercentOfBest, false, 81, true)]
    [InlineData(Metric.SpmPercentOfBest, false, 79, false)]
    [InlineData(Metric.Accuracy, false, 85, true)]
    [InlineData(Metric.Accuracy, true, 85, false)]
    [InlineData(Metric.KillsPerSecond, false, 1.3, true)]
    [InlineData(Metric.TimeToKill, true, 0.6, true)]
    [InlineData(Metric.TimeToKill, true, 0.8, false)]
    public void ChecksEveryMetricBothWays(Metric metric, bool above, double value, bool fires) =>
        Assert.Equal(fires ? "0@15" : "", Fired(new Trigger { Metric = metric, Above = above, Value = value }));

    [Fact]
    public void EachTriggerHasItsOwnInterval() => Assert.Equal("1@5 0@15 2@40", Fired(
        new Trigger { Metric = Metric.Spm, Value = 900 },
        new Trigger { Metric = Metric.Accuracy, Value = 85, After = 5, Before = 10 },
        new Trigger { Metric = Metric.Spm, Value = 900, After = 40 },
        new Trigger { Metric = Metric.Spm, Value = 900, Enabled = false }));

    [Fact]
    public void CountsMisses() => // the 11th comes at 27.5 seconds
        Assert.Equal("0@27", Fired(new Trigger { Metric = Metric.Misses, Above = true, Value = 10, After = 5 }));

    [Theory]
    [InlineData(0, 15)]
    [InlineData(1, 15)]
    [InlineData(16, 19)]
    [InlineData(20, 23)] // speed only counts from 3 seconds on
    public void WaitsAsLongAsToldTo(int hold, int at) =>
        Assert.Equal($"0@{at}", Fired(new Trigger { Metric = Metric.Spm, Value = 900, HoldFor = hold }));

    [Fact]
    public void RepeatsOnlyWhileItHolds()
    {
        var monitor = new WatchedRun();
        var trigger = new Trigger { Metric = Metric.Spm, Value = 900, After = 5, Before = 50, RepeatEvery = 10 };
        var at = Enumerable.Range(0, 240).Where(i => monitor // good again from 20 to 30 seconds
            .Feed(new Reading(i / 4, i is >= 80 and < 120 ? 950 : 800, i / 4, i / 2), i * 0.25, new[] { trigger }).Count > 0).Select(i => i / 4);
        Assert.Equal(new[] { 5, 15, 30, 40 }, at);
        Assert.Equal(1, monitor.Fired);
    }

    [Theory]
    [InlineData(0.25)]
    [InlineData(0.31)] // readings rarely fall on whole seconds
    [InlineData(0.4)]
    public void RepeatsEverySecondWithoutDrifting(double step)
    {
        var monitor = new WatchedRun();
        var trigger = new Trigger { Metric = Metric.Spm, Value = 900, After = 5, Before = 50, RepeatEvery = 1 };
        int times = Enumerable.Range(0, (int)(60 / step)).Count(i =>
            monitor.Feed(new Reading((int)(i * step), 800, (int)(i * step), i), i * step, new[] { trigger }).Count > 0);
        Assert.InRange(times, 44, 46);
    }

    // Seconds at which it is heard when it goes off every second for ten seconds.
    static string Heard(double length, bool withAnother = false)
    {
        var (queue, start, one, other) = (new AlertQueue(), new DateTime(2026, 1, 1), new Trigger(), new Trigger());
        return string.Join(" ", Enumerable.Range(0, 10).Select(second =>
        {
            var wait = queue.Add(one, TimeSpan.FromSeconds(length), start.AddSeconds(second));
            if (withAnother) queue.Add(other, TimeSpan.FromSeconds(length), start.AddSeconds(second));
            return second + wait?.TotalSeconds;
        }).Where(at => at != null).Select(at => at!.Value.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void ShortIntervalsNeverLagBehind()
    {
        Assert.Equal("0 1 2 3 4 5 6 7 8 9", Heard(0.5));
        Assert.Equal("0 1 2 3 4 5 6 7 8 9", Heard(1.2)); // only its tail is cut off
        Assert.Equal("0 2 4 6 8", Heard(2)); // a longer one is heard in full
        Assert.Equal("0 1 2 3 4 5 6 7 8 9", Heard(0.3, true));
    }

    [Fact]
    public void LoopsOnlyWhileItHolds()
    {
        var monitor = new WatchedRun();
        var trigger = new Trigger { Metric = Metric.Spm, Value = 900, After = 5, Before = 40, Loop = true };
        var on = Enumerable.Range(0, 240).Where(i => // good again from 20 to 30 seconds, and one misread at 10
        {
            monitor.Feed(new Reading(i / 4, i is >= 80 and < 120 or 40 ? 950 : 800, i / 4, i / 2), i * 0.25, new[] { trigger });
            return monitor.Looping.Count > 0;
        }).Select(i => i / 4).Distinct().ToList();
        Assert.Equal(Enumerable.Range(5, 16).Concat(Enumerable.Range(30, 10)), on);
        Assert.Equal(1, monitor.Fired);
    }

    [Theory]
    [InlineData(false)] // finished or paused: the timer stands still
    [InlineData(true)]  // started over: the counters drop
    public void SoundsStopWithTheRun(bool restart)
    {
        var monitor = new WatchedRun();
        var trigger = new Trigger { Metric = Metric.Spm, Value = 900, After = 2, Loop = true };
        void Feed(int i, int seconds, int shots) => monitor.Feed(new Reading(seconds, 800, shots, shots), i * 0.25, new[] { trigger });
        for (int i = 0; i < 80; i++)
        {
            Feed(i, i / 4, i / 4);
            if (i > 4) Assert.False(monitor.Interrupted);
        }
        Assert.Single(monitor.Looping);
        var stopped = Enumerable.Range(80, 10).Any(i => { Feed(i, restart ? i / 4 : 19, restart ? 0 : 19); return monitor.Interrupted && monitor.Looping.Count == 0; });
        Assert.True(stopped);
    }

    [Fact]
    public void LoopStopsWhenItsProfileIsNoLongerUsed()
    {
        var monitor = new WatchedRun();
        var trigger = new Trigger { Metric = Metric.Spm, Value = 900, After = 2, Loop = true };
        for (int i = 0; i < 40; i++) monitor.Feed(new Reading(i / 4, 800, i / 4, i / 4), i * 0.25, new[] { trigger });
        Assert.Single(monitor.Looping);
        monitor.Feed(new Reading(10, 800, 10, 10), 10, Array.Empty<Trigger>());
        Assert.Empty(monitor.Looping);
    }

    [Fact]
    public void SilentOnceIntervalIsOver()
    {
        var monitor = new WatchedRun();
        var trigger = new[] { new Trigger { Metric = Metric.Spm, Value = 900, After = 5, Before = 20 } };
        for (int i = 0; i < 240; i++) // drops below only at 20 seconds
            Assert.Empty(monitor.Feed(new Reading(i / 4, i < 80 ? 950 : 800, i / 4, i / 2), i * 0.25, trigger));
    }

    [Fact]
    public void SilentWhenUnreadOrWithoutPastRunsOrKills()
    {
        Assert.Null(new Trigger { Metric = Metric.Accuracy }.Holds(new Reading(1, 1, 1, 1), 1000));
        Assert.Null(new Trigger().Holds(new Reading(1, 1, 1, 1), null));
        Assert.Null(new Trigger { Metric = Metric.TimeToKill }.Holds(new Reading(1, 1, 0, 1, 0, 0, 0), null));
    }
}
