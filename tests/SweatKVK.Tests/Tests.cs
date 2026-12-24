using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class PanelReaderTests
{
    static async Task<Reading?> LocateAndRead(Bitmap screen)
    {
        var reader = new PanelReader();
        var panel = await reader.LocateAsync(screen);
        Assert.NotNull(panel);
        using var crop = screen.Clone(panel!.Area, screen.PixelFormat);
        return await reader.ReadAsync(crop, panel.Pitch);
    }

    static Bitmap RealPanel() => new(Path.Combine(AppContext.BaseDirectory, "session-panel.png"));

    [Fact]
    public async Task ReadsRealScreenshot()
    {
        using var shot = RealPanel();
        Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(shot));
    }

    [Fact]
    public async Task FindsRealPanelInsideFullSizeFrame()
    {
        using var shot = RealPanel();
        using var frame = new Bitmap(2560, 1440);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.FromArgb(150, 150, 165));
            g.DrawImage(shot, new Rectangle(1900, 900, shot.Width, shot.Height));
        }
        Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(frame));
    }

    [Theory]
    [InlineData(0.7)]
    [InlineData(0.8)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public async Task ReadsOtherPanelSizes(double size)
    {
        using var shot = RealPanel();
        using var resized = new Bitmap(shot, (int)(shot.Width * size), (int)(shot.Height * size));
        Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(resized));
    }

    [Theory]
    [InlineData(1920, 1080, 0, 0)]
    [InlineData(1920, 1080, 1, 0)]
    [InlineData(3440, 1440, 0, 1)]
    [InlineData(3840, 2160, 1, 1)]
    [InlineData(1280, 960, 0.5, 0.5)]
    public async Task FindsPanelAnywhereAtAnyResolution(int width, int height, double x, double y)
    {
        using var shot = RealPanel();
        using var frame = new Bitmap(width, height);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.FromArgb(150, 150, 165));
            var panel = new Rectangle(38, 20, 236, 168); // only the panel itself, flush with the screen edge
            g.DrawImage(shot, new Rectangle((int)((width - 236) * x), (int)((height - 168) * y), 236, 168), panel, GraphicsUnit.Pixel);
        }
        Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(frame));
    }

    [Theory]
    [InlineData("45/50 (90.0 %)", 50, 90.0, 5)]
    [InlineData("131/187 (70.1 %)", 187, 70.1, 56)]
    [InlineData("45/50 (80.0 %)", 50, null, null)] // the two halves disagree: misread
    public async Task ReadsAccuracyAndMisses(string text, int shots, double? expected, int? misses)
    {
        using var shot = RealPanel();
        using var frame = new Bitmap(shot);
        using (var g = Graphics.FromImage(frame))
        using (var font = new Font("Arial", 14, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var back = new SolidBrush(shot.GetPixel(150, 152)))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.FillRectangle(back, 120, 103, 148, 18);
            g.DrawString(text, font, Brushes.White, new RectangleF(120, 103, 148, 18), new StringFormat { Alignment = StringAlignment.Far });
        }
        var reading = await LocateAndRead(frame);
        Assert.Equal((shots, expected, misses), (reading!.Shots, reading.Accuracy, reading.Misses));
    }

    // Real panel with the two values repainted, to cover the other digits. The font only approximates the game's.
    [Theory]
    [InlineData("00:00:15", "1013", 15, 1013)]
    [InlineData("00:00:28", "952", 28, 952)]
    [InlineData("00:00:39", "1,013", 39, 1013)]
    [InlineData("00:01:07", "887", 67, 887)]
    [InlineData("00:00:56", "12345", 56, 12345)]
    [InlineData("00:00:42", "1117", 42, 1117)]
    [InlineData("00:00:42", "1111", 42, null)] // known gap: Windows OCR skips it, which only delays the check
    public async Task ReadsOtherValues(string time, string spm, int seconds, int? expected)
    {
        using var shot = RealPanel();
        using var frame = new Bitmap(shot);
        using (var g = Graphics.FromImage(frame))
        using (var font = new Font("Arial", 14, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var big = new Font("Arial", 17, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var back = new SolidBrush(shot.GetPixel(150, 152)))
        using (var headBack = new SolidBrush(shot.GetPixel(145, 38)))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.FillRectangle(back, 180, 143, 88, 18);
            g.FillRectangle(headBack, 150, 27, 85, 22);
            g.DrawString(spm, font, Brushes.White, new RectangleF(180, 143, 88, 18), new StringFormat { Alignment = StringAlignment.Far });
            // Same positions as the game's evenly spaced timer: 00 : 00 : 00
            var parts = time.Split(':');
            for (int i = 0; i < 3; i++) g.DrawString(parts[i], big, Brushes.White, 153 + 26 * i, 28);
            for (int i = 0; i < 2; i++) g.DrawString(":", big, Brushes.White, 172 + 26 * i, 28);
        }
        Assert.Equal(new Reading(seconds, expected, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(frame));
    }

    [Theory]
    [InlineData(0.8f)]
    [InlineData(0.65f)] // rows of 13 pixels
    public async Task FindsASmallPanelAnywhereOnTheScreen(float size)
    {
        using var panel = new Bitmap(Path.Combine(AppContext.BaseDirectory, "session-panel.png"));
        foreach (var at in new[] { new Point(45, 45), new Point(1500, 610), new Point(900, 1200) })
        {
            using var screen = new Bitmap(2560, 1440);
            using (var g = Graphics.FromImage(screen))
            {
                g.Clear(Color.FromArgb(150, 150, 165));
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(panel, new RectangleF(at.X, at.Y, 236 * size, 168 * size), new RectangleF(38, 20, 236, 168), GraphicsUnit.Pixel);
            }
            Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(screen));
        }
    }
}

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

public class HotkeyTests
{
    [Theory]
    [InlineData("F9")]
    [InlineData("Ctrl+F9")]
    [InlineData("Ctrl+Alt+Shift+K")]
    [InlineData("Alt+1")]
    [InlineData("Shift+F2")]
    [InlineData("Ctrl+PageUp")]
    public void ReadsWhatItWrites(string text) => Assert.Equal(text, Hotkey.Parse(text)?.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("W")]          // the game needs these
    [InlineData("Shift+W")]
    [InlineData("Space")]
    [InlineData("Alt+F4")]     // Windows needs these
    [InlineData("Alt+Tab")]
    [InlineData("F12")]
    [InlineData("Ctrl+LWin")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+nonsense")]
    [InlineData("Ctrl+12")]
    public void RefusesTheRest(string? text) => Assert.Null(Hotkey.Parse(text));
}

public class AlertSoundTests
{
    [Fact]
    public void SoundsAreAudibleShortAndNeverClip() => Assert.All(AlertSound.Names, name =>
    {
        var samples = AlertSound.Shape(AlertSound.Render(name), 0, AlertSound.UsualTimes(name));
        Assert.InRange(samples.Max(Math.Abs), 0.2, 0.95);
        Assert.InRange(samples.Length / 44100.0, 0.1, name is "Metal pipe" ? 4.6 : name is "Sad trombone" or "Dubstep intro" ? 3 : 1.25); // jokes need their time
    });

    [Fact]
    public void SoundsAreAllDifferent() =>
        Assert.Equal(AlertSound.Names.Length, AlertSound.Names.Select(n => string.Join(",", AlertSound.Render(n).Take(9000))+AlertSound.Render(n).Length).Distinct().Count());

    [Fact]
    public void PitchAndTimesChangeTheSound()
    {
        var ding = AlertSound.Render("Ding");
        Assert.Equal(ding, AlertSound.Shape(ding, 0, 1));
        Assert.Equal(ding.Length / 2, AlertSound.Shape(ding, 12, 1).Length); // an octave up is twice as fast
        Assert.True(AlertSound.Shape(ding, 0, 3).Length > ding.Length * 3);
    }

    [Fact]
    public async Task VoiceAlwaysGivesSomethingToHear() // a beep where Windows has no voice
    {
        Assert.NotEmpty(await AlertSound.SamplesAsync(new Trigger { Sound = AlertSound.Voice }));
        Assert.NotEmpty(await AlertSound.SamplesAsync(new Trigger { Sound = AlertSound.Voice, Say = "" }));
    }

    [Theory] // sounds that are no longer in the list
    [InlineData("Pips")]
    [InlineData("Laser")]
    [InlineData("Game over")]
    public void OldSoundsStillPlay(string name)
    {
        Assert.True(AlertSound.IsBuiltIn(name));
        Assert.DoesNotContain(name, AlertSound.Names);
        Assert.NotEqual(AlertSound.Render("Beep"), AlertSound.Render(name));
    }

    [Fact]
    public void PipsAreThirteenBeeps()
    {
        // Loudest sample in each 5 ms slice; count the changes from silence to sound.
        var loud = AlertSound.Render("Pips").Chunk(220).Select(c => c.Max(Math.Abs) > 0.1).ToList();
        Assert.Equal(13, loud.Where((on, i) => on && (i == 0 || !loud[i - 1])).Count());
    }
}

public class StatusTests
{
    [Theory]
    [InlineData("SPM found: 601", 12.3, true, true, "SPM found: 601 \u00B7 12s ago")] // a menu now, but it did work
    [InlineData("SPM found: 601", 150, false, true, "SPM found: 601 \u00B7 2 min ago")]
    [InlineData(null, 5, true, false, "SPM not found. Turn on session stats in KovaaK's")]
    [InlineData(null, 5, false, null, "Ready. Go to KovaaK's and start a run")]
    public void KeepsSayingWhetherSpmWasFound(string? found, double ago, bool missing, bool? good, string text) =>
        Assert.Equal((good, text), MainForm.StatusWithoutSpm(found, ago, missing));
}

public class SettingsTests
{
    [Fact]
    public void EverythingSurvivesSaving()
    {
        var settings = new Settings();
        settings.Default.Triggers.Add(new Trigger { Metric = Metric.TimeToKill, Above = true, Value = 0.65, After = 5, Before = 30, Sound = @"C:\a.mp3", Enabled = false });
        settings.Assign("VT Pasu", settings.AddCopy(settings.Default, "Clicking"));
        var back = Settings.Parse(settings.ToJson());
        Assert.Equal(2, back.ProfileFor("VT Pasu").Triggers.Count);
        Assert.Equal(settings.ToJson(), back.ToJson());
    }

    [Fact]
    public void TriggersFromBeforeKeepSoundingTheSame()
    {
        var trigger = Settings.Parse("{\"Profiles\":[{\"Name\":\"Default\",\"Triggers\":[{\"Metric\":\"Spm\",\"Value\":800,\"Sound\":\"Pips\"}]}]}").Default.Triggers[0];
        Assert.Equal(("Pips", 1, 0, 100, 0, (int?)null), (trigger.Sound, trigger.Times, trigger.Pitch, trigger.Volume, trigger.HoldFor, trigger.RepeatEvery));
    }

    [Fact]
    public void ProfilesHaveTheirOwnKeys()
    {
        var settings = new Settings { AlertsKey = "Ctrl+F1" };
        settings.Default.Key = "Ctrl+F2";
        var copy = settings.AddCopy(settings.Default, "B");
        Assert.Null(copy.Key); // two can't share one

        // A key moves to whatever it was given last.
        Hotkey first = Hotkey.Parse("Ctrl+F1")!.Value, second = Hotkey.Parse("Ctrl+F2")!.Value;
        Assert.Equal("Default", settings.Bind(second, copy));
        Assert.Equal((null, "Ctrl+F2"), (settings.Default.Key, copy.Key));
        Assert.Equal("Toggle alerts", settings.Bind(first, copy));
        Assert.Equal((null, "Ctrl+F1"), (settings.AlertsKey, copy.Key));
        Assert.Equal("B", settings.Bind(first, null));
        Assert.Equal(("Ctrl+F1", null), (settings.AlertsKey, copy.Key));
        Assert.Null(settings.Bind(first, null)); // the same again
        Assert.Null(settings.Bind(null, null));
        Assert.Null(settings.AlertsKey);
    }

    [Fact]
    public void ImportingKeepsThisPcsKeys()
    {
        var mine = new Settings { AlertsKey = "F1" };
        mine.Default.Key = "F2";
        var imported = new Settings { AlertsKey = "F7" };
        imported.AddCopy(imported.Default, "Theirs").Key = "F8";
        imported.KeepKeys(mine);
        Assert.Equal(("F1", "F2", null), (imported.AlertsKey, imported.Default.Key, imported.Profiles[1].Key));
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Profiles\":[]}")]
    public void StartsWithOneTrigger(string json) =>
        Assert.Equal(850, Assert.Single(Settings.Parse(json).ProfileFor("anything").Triggers).Limit(1000));

    [Fact]
    public void ExportBringsEverythingAlong()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        var before = Settings.Folder;
        try
        {
            string app = Path.Combine(root, "app"), other = Path.Combine(root, "other"), zip = Path.Combine(root, "all.zip"), sound = Path.Combine(root, "beep.wav");
            File.WriteAllText(sound, "one");

            Settings.Folder = app;
            var settings = Settings.Load();
            settings.Volume = 12;
            var kept = settings.Default.Triggers[0].Sound = Settings.KeepSound(sound);
            Assert.Equal(kept, Settings.KeepSound(sound)); // the same file isn't copied twice
            File.WriteAllText(sound, "two");
            Assert.NotEqual(kept, Settings.KeepSound(sound)); // but another one of that name is
            settings.Save();
            settings.Save();
            File.Delete(sound);

            settings.Export(zip);
            Settings.Folder = other; // as if on another PC
            var imported = Settings.Import(zip);
            Assert.Equal(settings.ToJson(), imported.ToJson());
            Assert.Equal("one", File.ReadAllText(Settings.SoundPath(imported.Default.Triggers[0].Sound)));
            imported.Save();
            Assert.Equal(12, Settings.Load().Volume);

            // A file from a stranger can't write anywhere else, or anything but sounds.
            using (var bad = new System.IO.Compression.ZipArchive(File.Create(zip), System.IO.Compression.ZipArchiveMode.Create))
                foreach (var name in new[] { "settings.json", "sounds/../../escaped.wav", "sounds/run.exe", "other.wav" })
                    using (var w = new StreamWriter(bad.CreateEntry(name).Open())) w.Write("{\"Profiles\":null}");
            Assert.Single(Settings.Import(zip).Profiles);
            Assert.False(File.Exists(Path.Combine(root, "escaped.wav")));
            Assert.False(File.Exists(Path.Combine(other, "sounds", "run.exe")));
            Assert.False(File.Exists(Path.Combine(other, "sounds", "other.wav")));

            File.WriteAllText(Path.Combine(other, "settings.json"), "{ oops");
            Assert.Equal(50, Settings.Load().Volume);
            Assert.Equal("{ oops", File.ReadAllText(Path.Combine(other, "settings.json.damaged")));
        }
        finally { Settings.Folder = before; Directory.Delete(root, true); }
    }

    [Fact]
    public void ScenariosShareProfiles()
    {
        var settings = new Settings();
        var tracking = settings.AddCopy(settings.Default, "Tracking");
        tracking.Triggers[0].Value = 70;
        settings.Assign("A", tracking);
        settings.Assign("B", tracking);
        Assert.Equal(70, settings.ProfileFor("B").Triggers[0].Value);
        Assert.Equal(85, settings.ProfileFor("C").Triggers[0].Value); // a copy, so the default is untouched
        Assert.Same(settings.Default, settings.ProfileFor(null));

        settings.Rename(tracking, "Track");
        Assert.Same(tracking, settings.ProfileFor("A"));
        Assert.Equal(new[] { "A", "B" }, settings.ScenariosUsing(tracking));

        settings.Assign("A", settings.Default);
        Assert.Equal(new[] { "B" }, settings.ScenariosUsing(tracking));
        settings.Delete(tracking);
        Assert.Same(settings.Default, settings.ProfileFor("B"));
        Assert.Empty(settings.ScenarioProfiles);
        settings.Delete(settings.Default);
        Assert.Single(settings.Profiles);
    }
}
public class GameFilesTests
{
    static byte[] Save(string name, bool wide)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Text(string s) { w.Write(s.Length + 1); w.Write(System.Text.Encoding.ASCII.GetBytes(s + "\0")); }
        Text("MapName"); Text("StrProperty"); w.Write(6L); w.Write((byte)0); Text("x");
        Text("ScenarioName"); Text("StrProperty"); w.Write(0L); w.Write((byte)0);
        if (wide) { w.Write(-(name.Length + 1)); w.Write(System.Text.Encoding.Unicode.GetBytes(name + "\0")); }
        else Text(name);
        Text("FullScenarioPath");
        return ms.ToArray();
    }

    [Theory]
    [InlineData("VT Pasu Intermediate S5", false)]
    [InlineData("\u0422\u0435\u0441\u0442 \u30A8\u30A4\u30E0", true)]
    public void ReadsLoadedScenario(string name, bool wide) => Assert.Equal(name, StatsHistory.ParseLoadedScenario(Save(name, wide)));

    [Fact]
    public void SurvivesCutOffOrMissingSessionFile()
    {
        var save = Save("VT Pasu", false);
        for (int i = 0; i < save.Length - 25; i++) Assert.Null(StatsHistory.ParseLoadedScenario(save[..i]));
        Assert.Null(StatsHistory.LoadedScenario(@"C:\does\not\exist.sav"));
    }

    [Fact]
    public void AcceptsAnyLevelOfTheGameFolder()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var game = Path.Combine(root, "FPSAimTrainer");
            var stats = Path.Combine(game, "FPSAimTrainer", "stats");
            Assert.Null(StatsHistory.StatsIn(root));
            Directory.CreateDirectory(Path.Combine(game, "FPSAimTrainer", "Content", "Paks")); // installed, never played
            Assert.Equal(stats, StatsHistory.StatsIn(game));
            Assert.Null(StatsHistory.LastPlayed(stats));
            Assert.Null(StatsHistory.BestSpm(stats, "x"));
            Directory.CreateDirectory(stats);
            foreach (var picked in new[] { game, Path.GetDirectoryName(stats)!, stats, stats + @"\" })
                Assert.Equal(stats, StatsHistory.StatsIn(picked)!.TrimEnd('\\'));
        }
        finally { Directory.Delete(root, true); }
    }
}

public class ProcessListTests
{
    [Fact]
    public void ScanFindsPrograms() => Assert.NotNull(ProcessList.Scan().KovaaksIds());

    [Fact]
    public void RecognisesOnlyKovaaks() => Assert.Equal(new uint[] { 7 },
        new ProcessList(new[] { (7u, "FPSAimTrainer-Win64-Shipping.exe"), (8u, "VALORANT.exe") }).KovaaksIds());
}

public class StatsHistoryTests
{
    [Fact]
    public void SixtySecondRunHasSpmEqualToScore()
    {
        var csv = "Score:,1013.280762\r\nChallenge Start:,03:10:09.341\r\nPause Duration:,0\r\n";
        Assert.Equal(1013.28, StatsHistory.ParseSpm(csv, "2026.12.23-03.11.09")!.Value, 2);
    }

    [Fact]
    public void HandlesMidnight()
    {
        var csv = "Score:,500\nChallenge Start:,23:59:30.500\nPause Duration:,0\n";
        Assert.Equal(500, StatsHistory.ParseSpm(csv, "2026.12.24-00.00.30")!.Value, 2);
    }

    [Fact]
    public void BestCountsEveryRunOfThatScenarioOnly()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            void Run(string scenario, int day, string score) => File.WriteAllText(
                Path.Combine(folder, $"{scenario} - Challenge - {new DateTime(2026, 1, 1).AddDays(day):yyyy.MM.dd}-12.01.00 Stats.csv"),
                $"Score:,{score}\nChallenge Start:,12:00:00.500\nPause Duration:,0\n");
            Run("A", 0, "900"); // the best is the oldest of many
            for (int day = 1; day <= 60; day++) Run("A", day, "700");
            Run("A", 61, "unreadable");
            Run("A Hard", 5, "5000");
            Assert.Equal(900, StatsHistory.BestSpm(folder, "A")!.Value, 2);
            Assert.Null(StatsHistory.BestSpm(folder, "B"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ReadsScenarioFromFileName() => Assert.Equal("A - B",
        StatsHistory.ScenarioOf(@"C:\x\A - B - Challenge - 2026.12.23-03.11.09 Stats.csv"));
}

public class TabTests
{
    static int[] Fit(int room, int[] always, params int[] widths) =>
        MainForm.TabsThatFit(widths, always.ToHashSet(), room, 10).ToArray();

    [Fact]
    public void AllTabsShowWhenTheyFit() => Assert.Equal(new[] { 0, 1, 2 }, Fit(90, new[] { 0 }, 30, 30, 30));

    [Fact]
    public void TheListTakesRoomToo() => Assert.Equal(new[] { 0, 1 }, Fit(89, new[] { 0 }, 30, 30, 30));

    [Fact]
    public void ShownAndUsedTabsStayInOrder() => Assert.Equal(new[] { 0, 1, 4, 5 }, Fit(130, new[] { 0, 5, 4 }, 30, 30, 30, 30, 30, 30));
}

public class TriggerTableTests
{
    [Theory]
    [InlineData("85%", false, 85.0)]
    [InlineData("15 s", false, 15.0)]
    [InlineData("0,65", false, 0.65)]
    [InlineData("1,315", true, 1315.0)]
    [InlineData("1.315", true, 1315.0)]
    [InlineData("1,315", false, 1.315)]
    [InlineData("12,345,678", true, null)] // too large
    [InlineData("-5", true, null)]
    [InlineData("", false, null)]
    public void ReadsNumbersAsTyped(string text, bool thousands, double? expected) =>
        Assert.Equal(expected, TriggerTable.ParseNumber(text, thousands));

    [Fact]
    public void KnowsWhenATriggerCanNeverPlay()
    {
        Assert.True(new Trigger { After = 15, Before = 15 }.NeverPlays);
        Assert.False(new Trigger { After = 15, Before = 16 }.NeverPlays);
        Assert.True(new Trigger { Metric = Metric.Spm, After = 0, Before = 3 }.NeverPlays); // too early to say anything
        Assert.False(new Trigger { Metric = Metric.Misses, After = 0, Before = 3 }.NeverPlays);
        Assert.False(new Trigger { After = 15 }.NeverPlays);
    }

    // Controls need a single-threaded apartment and a message loop.
    static void OnWindowThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Exception(error.ToString());
    }

    // Doesn't take focus from whatever is being done on this PC.
    class QuietForm : Form { protected override bool ShowWithoutActivation => true; }

    [Fact]
    public void EditsGoIntoTheTriggers() => OnWindowThread(() =>
    {
        var triggers = new List<Trigger> { new() };
        int changes = 0;
        var played = new List<string>();
        using var form = new QuietForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), Size = new Size(900, 300) };
        var table = new TriggerTable { Dock = DockStyle.Fill };
        table.Changed += () => changes++;
        table.PlaySound += trigger => played.Add(trigger.Sound);
        form.Controls.Add(table);
        form.Show();
        table.Edit(triggers);

        string Type(int column, string text)
        {
            table[column, 0].Value = text;
            Application.DoEvents();
            return table[column, 0].FormattedValue!.ToString()!;
        }
        void Pick(int column, string choice)
        {
            table.Choose(0, column, Array.IndexOf(TriggerTable.Choices(triggers[0], column).Items, choice));
            Assert.Equal(choice, table[column, 0].FormattedValue);
            Assert.Equal(choice, TriggerTable.Choices(triggers[0], column).Items[TriggerTable.Choices(triggers[0], column).Selected]);
        }

        Pick(TriggerTable.When, "Average TTK");
        Assert.Equal((Metric.TimeToKill, true, 1.0), (triggers[0].Metric, triggers[0].Above, triggers[0].Value));
        Pick(TriggerTable.Is, "below");
        Assert.False(triggers[0].Above);
        Type(TriggerTable.Value, "0,65");
        Assert.Equal(0.65, triggers[0].Value);
        Assert.NotEqual("abc", Type(TriggerTable.Value, "abc")); // not a number: keeps the old one
        Assert.Equal(0.65, triggers[0].Value);
        Type(TriggerTable.After, "5");
        Type(TriggerTable.Before, "30");
        Assert.Equal((5, 30), (triggers[0].After, triggers[0].Before));
        Assert.Equal(("30 s", false), table.Shown(0, TriggerTable.Before));
        Assert.Equal("", Type(TriggerTable.Before, "")); // empty means the whole run, and says so
        Assert.Null(triggers[0].Before);
        Assert.Equal(("run end", true), table.Shown(0, TriggerTable.Before));
        Assert.Equal(("0.65 s", false), table.Shown(0, TriggerTable.Value));
        Pick(TriggerTable.Sound, "Siren");
        Assert.Equal("Siren", triggers[0].Sound);
        Assert.Equal("Siren", Assert.Single(played));
        table[TriggerTable.On, 0].Value = false;
        Assert.False(triggers[0].Enabled);

        table.AddTrigger();
        table.AddTrigger();
        Assert.Equal(3, triggers.Count);
        Assert.Equal(3, triggers.Select(t => t.Sound).Distinct().Count());
        Assert.True(changes >= 9);
        table.Remove(0);
        Assert.Equal((2, 2), (triggers.Count, table.RowCount));
        // A sound file that isn't built in shows by its name.
        table.Edit(new() { new Trigger { Sound = @"C:\sounds\my beep.wav" } });
        Assert.Equal(1, table.RowCount);
        Assert.Equal("my beep.wav (missing)", table[TriggerTable.Sound, 0].FormattedValue);
        table.Edit(triggers);
        Assert.Equal(2, table.RowCount);
    });
}