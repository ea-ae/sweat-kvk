using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class RunMonitorTests
{
    static readonly Trigger[] Below900 = { new() { Metric = Metric.Spm, Value = 900 } };
    readonly WatchedRun _monitor = new();
    double _now;
    int _session = 100; // the panel timer never restarts between runs

    // Plays part of a run at four readings and two shots per second, killing with every other shot.
    // Returns the run times at which the alert fired.
    List<int> Play(int from, int to, int spm, bool kills = true)
    {
        var alerts = new List<int>();
        for (int s = from; s <= to; s++, _session++)
            for (int i = 0; i < 4; i++, _now += 0.25)
                if (Feed(spm, kills ? s : 0, s * 2 + i / 2)) alerts.Add(s);
        return alerts;
    }

    bool Feed(int? spm, int? kills, int? shots) => _monitor.Feed(new Reading(_session, spm, kills, shots), _now, Below900).Count > 0;

    [Fact] public void AlertsOnceAfterGracePeriod() => Assert.Equal(new[] { 15 }, Play(0, 59, 800));

    [Fact] public void SilentAtOrAboveThreshold() => Assert.Empty(Play(0, 59, 900));

    [Fact]
    public void AlertsWhenPaceDropsLater()
    {
        Assert.Empty(Play(0, 30, 950));
        Assert.Equal(new[] { 31 }, Play(31, 59, 880));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // tracking scenarios may have no kills
    public void EachRunGetsItsOwnGracePeriodAndAlert(bool kills)
    {
        Assert.Equal(new[] { 15 }, Play(0, 40, 800, kills));
        Assert.Empty(Play(0, 5, 800, kills)); // quick restart
        Assert.Equal(new[] { 15 }, Play(0, 40, 800, kills));
        Assert.Empty(Play(0, 59, 950, kills));
    }

    [Fact]
    public void WaitsForNextRunWhenOpenedMidRun()
    {
        Assert.Empty(Play(20, 59, 800));
        Assert.Null(_monitor.RunSeconds);
        Assert.Equal(new[] { 15 }, Play(0, 40, 800));
    }

    [Fact]
    public void SeesNewRunAfterResultsScreen()
    {
        Play(0, 59, 950);
        _now += 9; _session += 3;
        Assert.Equal(new[] { 15 }, Play(0, 40, 800));
    }

    [Fact]
    public void SingleMisreadsChangeNothing()
    {
        Play(0, 20, 950);
        Assert.False(Feed(95, 20, 42));    // SPM lost a digit
        _now += 0.25;
        Assert.False(Feed(950, 21, 4));    // shots lost a digit, kills disagree
        _now += 0.25;
        Assert.False(Feed(950, null, 4));  // shots lost a digit, kills unread
        _now += 0.25;
        Assert.False(Feed(null, null, null));
        _now += 0.25;
        _session -= 18;                    // timer misread
        Assert.False(Feed(95, 2, 4));
        _session += 19;
        _now += 0.25;
        Assert.Empty(Play(22, 40, 950));
        Assert.Equal(40, _monitor.RunSeconds);
    }

    // As read from a recording. The game started the new run at 6.43, and for a moment shows an absurd average.
    static readonly (double At, Reading Reading)[] Restart =
    {
        (5.93, new(2515, 858, 25, 35, 71.4, 1.7, 0.591, 10)), (6.13, new(2515, 858, 25, 35, 71.4, 1.7, 0.591, 10)), (6.33, new(2515, 858, 25, 35, 71.4, 1.7, 0.591, 10)),
        (6.43, new(2515, null, 25, null)), (6.6, new(2515, 80053, 25, null)), (6.75, new(2515, 80053, 25, null)), (6.9, new(2515, 80053, 25, null)), (6.95, new(2516, null, null, null)), (7.2, new(2516, null, null, null)),
        (7.4, new(2516, null, null, null)), (7.6, new(2516, 519, null, 1, 100, 0.9, 1.157, 0)), (7.8, new(2516, 519, null, 1, 100, 0.9, 1.157, 0)), (8.0, new(2517, 403, 2, 1, 100, 0.7, 1.487, 0)),
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ARestartInTheMiddleOfARunIsNotHeardAsAGreatPace(bool loop)
    {
        var great = new[] { new Trigger { Metric = Metric.Spm, Above = true, Value = 2000, After = 0, Loop = loop } };
        for (int i = 0; i < 24; i++) _monitor.Feed(new Reading(2509 + i / 4, 850, i, i + 1, 90, 1.6, 0.6, 0), i * 0.25, great);
        foreach (var (at, reading) in Restart)
        {
            Assert.Empty(_monitor.Feed(reading, at, great));
            Assert.Empty(_monitor.Looping);
        }
    }

    [Fact]
    public void ARestartInTheMiddleOfARunCountsFromWhenTheGameStartedIt()
    {
        for (int i = 0; i < 24; i++) _monitor.Feed(new Reading(2509 + i / 4, 850, i, i + 1, 90, 1.6, 0.6, 0), i * 0.25, Below900);
        int runs = _monitor.Runs;
        foreach (var (at, reading) in Restart)
        {
            _monitor.Feed(reading, at, Below900);
            Assert.InRange(_monitor.Runs, runs, runs + 1); // it may be known before its first shot
        }
        Assert.Equal(runs + 1, _monitor.Runs);
        Assert.Equal(6.443, _monitor.RunStartedAt, 0.001);
        Assert.Equal(2, _monitor.RunSeconds);
    }

    [Theory]
    [InlineData(1, 1.219, 13.481, true)]  // the first shot was a kill, so the game says how long the run has been going on
    [InlineData(2, 1.219, 11.9, true)]    // that may be of either kill, so it is a guess until more kills tell
    [InlineData(1, null, 11.9, true)]
    [InlineData(1, 7.219, 11.9, true)]    // misread, as KPS says something else
    public void ARestartAfterAnotherOneCountsFromTheLast(int shots, double? ttk, double startedAt, bool seen)
    {
        for (int i = 0; i < 24; i++, _now += 0.25) _monitor.Feed(new Reading(2490 + i / 4, 850, i, i + 5, 90, 1.6, 0.6, 0), _now, Below900);
        // The dashes began long before the run did.
        foreach (var (at, session) in new[] { (11.9, 2499), (12.4, 2499), (13.1, 2500), (14.0, 2501) }) _monitor.Feed(new Reading(session, null, null, null), at, Below900);
        for (double at = 14.7; at < 15; at += 0.125) _monitor.Feed(new Reading(2501, 492, null, shots, 100, 0.8, ttk, 0), at, Below900);
        Assert.Equal(startedAt, _monitor.RunStartedAt, 0.001);
        Assert.Equal(seen, _monitor.StartSeen);
    }

    // What the panel shows after so many seconds of a run with two kills in three seconds. It updates TTK three times a second, but kills at once.
    static Reading Panel(double ran, int session, Func<int, int>? misread = null)
    {
        double updated = Math.Floor(ran * 3) / 3;
        int kills = (int)(ran / 1.5), before = (int)(updated / 1.5);
        double? ttk = before > 0 ? Math.Round(updated / before, 3) : null;
        return new(session, 800, misread?.Invoke(kills) ?? kills, (int)ran + 1, 90, ttk is { } t ? Math.Round(1 / t, 1) : null, ttk, 0);
    }

    [Theory]
    [InlineData(0.1, 0.25)]
    [InlineData(0.2, 0.3)]
    [InlineData(0.5, 0.6)]
    public void TheStartOfARunThatWasGoingOnAlreadyIsWorkedOut(double every, double within)
    {
        foreach (double opened in new[] { 8.03, 20.4, 47.77 })
        {
            var monitor = new WatchedRun();
            double now = 0;
            for (; now < 8; now += every)
            {
                monitor.Feed(Panel(opened + now, 500 + (int)now), now, Below900);
                Assert.True(monitor.RunSeconds is null || Math.Abs(monitor.RunSeconds.Value - opened - now) < 1.7);
            }
            Assert.NotNull(monitor.RunSeconds);
            Assert.Equal(1, monitor.Runs);
            Assert.InRange(monitor.RunStartedAt, -opened - within, -opened + within);
        }
    }

    [Fact]
    public void ARunThatWasGoingOnWithFewShotsIsNotTakenForANewOne()
    {
        // Tracking: 1 kill in 20 seconds, with the same shot all the time
        for (; _now < 1; _now += 0.2) _monitor.Feed(new Reading(100 + (int)_now, 800, 1, 1, 90, 0, Math.Round(30 + _now, 3), 0), _now, Below900);
        Assert.Null(_monitor.RunSeconds);
        for (; _now < 5; _now += 0.2) _monitor.Feed(new Reading(100 + (int)_now, 800, 1, 1, 90, 0, Math.Round(30 + _now, 3), 0), _now, Below900);
        Assert.Equal(34, _monitor.RunSeconds);
        Assert.Equal(-30, _monitor.RunStartedAt, 0.01);
    }

    [Fact]
    public void MisreadKillsDoNotMoveTheStart()
    {
        for (; _now < 20; _now += 0.2) _monitor.Feed(Panel(_now, 100 + (int)_now), _now, Below900);
        double start = _monitor.RunStartedAt;
        for (; _now < 40; _now += 0.2) _monitor.Feed(Panel(_now, 100 + (int)_now, k => k + 10), _now, Below900);
        Assert.Equal((1, start), (_monitor.Runs, _monitor.RunStartedAt));

        // Without having seen the start they can agree on a wrong one, but not for good.
        var opened = new WatchedRun();
        for (double t = 0; t < 20; t += 0.2) opened.Feed(Panel(30 + t, 100 + (int)t, k => t < 8 ? k - 10 : k), t, Below900);
        Assert.InRange(opened.RunStartedAt, -30.3, -29.7);
    }

    [Fact]
    public void AStartThatWasSeenLateIsCorrected()
    {
        for (; _now < 10; _now += 0.2) _monitor.Feed(Panel(_now, 100 + (int)_now), _now, Below900);
        double start = _now + 0.5; // the panel can't be read for the first two seconds
        for (_now += 2.5; _now < start + 2.7; _now += 0.2) _monitor.Feed(Panel(_now - start, 100 + (int)_now), _now, Below900);
        Assert.Equal(2, _monitor.Runs);
        Assert.InRange(_monitor.RunStartedAt, start + 1.5, start + 2.5);
        for (; _now < start + 10; _now += 0.2) _monitor.Feed(Panel(_now - start, 100 + (int)_now), _now, Below900);
        Assert.Equal(2, _monitor.Runs);
        Assert.InRange(_monitor.RunStartedAt, start - 0.3, start + 0.3);
    }

    [Theory]
    [InlineData(20, 10)]  // back in a run with fewer shots than the one before
    [InlineData(8, 25)]   // and with more
    public void AnotherRunAfterLookingAwayGetsItsOwnTime(double before, double into)
    {
        for (; _now < before; _now += 0.2) _monitor.Feed(Panel(_now, 100 + (int)_now), _now, Below900);
        _now += 40;
        double start = _now - into;
        for (double end = _now + 6; _now < end; _now += 0.2) _monitor.Feed(Panel(_now - start, 100 + (int)_now), _now, Below900);
        Assert.InRange(_monitor.RunStartedAt, start - 0.3, start + 0.3);
        Assert.InRange(_monitor.RunSeconds!.Value, into + 4.5, into + 7);
        Assert.True(_monitor.Runs > 1);
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(8, true)]
    [InlineData(8, false)]
    [InlineData(15, true)]
    [InlineData(15, false)]
    public void WaitingBeforeTheFirstShotAfterAFinishedRunCounts(double wait, bool hit)
    {
        foreach (double every in new[] { 0.12, 0.52 })
        {
            var monitor = new WatchedRun();
            double now = 0;
            for (; now < 20; now += every) monitor.Feed(Panel(now, 100 + (int)now), now, Below900);
            for (; now < 26; now += every) monitor.Feed(Panel(20, 119), now, Below900); // the result
            double start = now;
            for (; now < start + wait + 12; now += every)
            {
                double ran = now - start, updated = Math.Floor(ran * 3) / 3;
                int session = 119 + (int)ran, shots = ran < wait ? 0 : 1 + (int)(ran - wait), kills = hit ? shots : shots - 1;
                double? ttk = kills > 0 ? Math.Round(updated / kills, 3) : null;
                monitor.Feed(shots == 0 ? new Reading(session, null, null, null) : new Reading(session, 800, kills, shots, 90, ttk is { } k ? Math.Round(1 / k, 1) : null, ttk, 0), now, Below900);
                if (shots > 0) Assert.InRange(monitor.RunSeconds!.Value, ran - 2.6, ran + 1);
            }
            Assert.InRange(monitor.RunStartedAt, start - 0.3, start + 0.6);
            Assert.Equal(2, monitor.Runs);
        }
    }

    [Fact]
    public void ARunPausedWhileLookingAwayIsStillTheSame()
    {
        for (; _now < 20; _now += 0.2) _monitor.Feed(Panel(_now, 100 + (int)_now), _now, Below900);
        _now += 40; // of which the game was paused for all
        for (; _now < 80; _now += 0.2) _monitor.Feed(Panel(_now - 40, 60 + (int)_now), _now, Below900);
        Assert.Equal(1, _monitor.Runs);
        Assert.InRange(_monitor.RunSeconds!.Value, 38, 40);
    }

    [Fact]
    public void APauseDoesNotMoveTheStart()
    {
        for (; _now < 20; _now += 0.2) _monitor.Feed(Panel(_now, 100 + (int)_now), _now, Below900);
        double start = _monitor.RunStartedAt;
        for (; _now < 25; _now += 0.2) _monitor.Feed(Panel(20, 120), _now, Below900);
        for (; _now < 45; _now += 0.2) _monitor.Feed(Panel(_now - 5, 95 + (int)_now), _now, Below900);
        Assert.Equal((1, start), (_monitor.Runs, _monitor.RunStartedAt));
        Assert.InRange(_monitor.RunSeconds!.Value, 38, 40);
    }

    [Fact]
    public void UnreadNumbersAloneAreNoRestart()
    {
        Play(0, 20, 950);
        int runs = _monitor.Runs;
        for (int i = 0; i < 4; i++, _now += 0.25) _monitor.Feed(new Reading(_session, 950, 20, null), _now, Below900);
        _session++;
        Play(22, 40, 950);
        Assert.Equal((runs, 40), (_monitor.Runs, _monitor.RunSeconds));
    }

    [Fact]
    public void SilentWhileTimerIsFrozen()
    {
        Play(0, 20, 950);
        for (int i = 0; i < 8; i++, _now += 0.25) Feed(950, 20, 41);
        for (int i = 0; i < 20; i++, _now += 0.25) Assert.False(Feed(800, 20, 41));
    }
}
