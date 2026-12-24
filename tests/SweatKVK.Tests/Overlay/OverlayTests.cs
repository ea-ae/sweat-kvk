using System.Drawing;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.Json;
using SweatKVK;
using Xunit;

public class OverlayTests
{
    readonly RunMonitor _monitor = new();
    double _now;
    int _session = 100;

    /// <summary>Plays a run from its start, with eight readings a second.</summary>
    void Play(Overlay overlay, int seconds, Func<double, int?> spm, double? best = 1000, double? accuracy = 90, double? kps = null)
    {
        overlay.Follow("a", best, null);
        for (int i = 0; i < seconds * 8; i++, _now += 0.125)
        {
            var reading = new Reading(_session + i / 8, spm(i / 8.0), i / 8, i / 4, accuracy, kps);
            _monitor.Feed(reading, _now);
            overlay.Feed(_monitor);
        }
        _session += seconds;
    }

    static JsonElement Read(Overlay overlay) => JsonDocument.Parse(overlay.State).RootElement;
    static int[] Seconds(JsonElement state) => state.GetProperty("points").EnumerateArray().Select(p => p[0].GetInt32()).ToArray();

    static string FreeAddress()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return $"http://localhost:{port}/";
    }

    [Fact]
    public void HasOnePointPerSecondFromTheThirdOn()
    {
        using var overlay = new Overlay();
        Play(overlay, 3, _ => 1_000_000);
        Assert.Empty(Seconds(Read(overlay)));

        using var other = new Overlay();
        var monitor = new RunMonitor();
        other.Follow("a", 1000, null);
        for (double t = 0; t < 10; t += 0.125)
        {
            var reading = new Reading(100 + (int)t, 900 + (int)t, (int)t, (int)(t * 2), 95.5);
            monitor.Feed(reading, t);
            other.Feed(monitor);
        }
        var state = Read(other);
        Assert.Equal(Enumerable.Range(3, 7), Seconds(state));
        Assert.Equal((909, 95.5, 1000), (state.GetProperty("spm").GetInt32(), state.GetProperty("accuracy").GetDouble(), state.GetProperty("best").GetInt32()));
    }

    [Fact]
    public void NeverShowsASingleMisreadNumber()
    {
        using var overlay = new Overlay();
        int count = 0;
        Play(overlay, 20, _ => ++count % 5 == 0 ? 90 : 900);
        Assert.All(Read(overlay).GetProperty("points").EnumerateArray(), p => Assert.Equal(900, p[1].GetInt32()));
    }

    [Fact]
    public void ANewRunStartsOver()
    {
        using var overlay = new Overlay();
        Play(overlay, 20, _ => 900);
        Assert.Equal(19, Seconds(Read(overlay))[^1]);
        Play(overlay, 2, _ => 5000);
        Assert.Empty(Seconds(Read(overlay)));
        Play(overlay, 8, _ => 800);
        Assert.Equal(800, Read(overlay).GetProperty("spm").GetInt32());
    }

    // As read from a recording of a restart in the middle of a run.
    [Fact]
    public void ARestartNeverShowsTheAbsurdSpmOfTheGame()
    {
        using var overlay = new Overlay();
        Play(overlay, 13, _ => 900, kps: 1.8);
        void Next(int second, int? spm, int? kills, int? shots, int times)
        {
            for (int i = 0; i < times; i++, _now += 0.125)
            {
                var reading = new Reading(_session + second, spm, kills, shots, shots == null ? null : 100);
                _monitor.Feed(reading, _now);
                overlay.Feed(_monitor);
                Assert.DoesNotContain("80053", overlay.State);
            }
        }
        Next(0, 80053, 12, null, 4);
        Assert.Empty(Seconds(Read(overlay)));
        Next(1, 0, 0, null, 5);
        Next(1, 519, 1, 1, 3);
        Next(2, 838, 3, 3, 8);
        Assert.Empty(Seconds(Read(overlay)));
        Next(3, 955, 5, 5, 8); // the run counts from the first dashes
        Assert.Equal(955, Read(overlay).GetProperty("spm").GetInt32());
        Next(4, 1037, 6, 6, 8);
        Assert.Equal(1037, Read(overlay).GetProperty("spm").GetInt32());
    }

    [Fact]
    public void ShowsARunThatWasGoingOnBeforeTheAppWasOpened()
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 20, 28, 0.125);
        Assert.InRange(Seconds(Read(overlay))[0], 20, 25);
        EndsAt(27, overlay);
    }

    /// <summary>Feeds a part of a run with two kills a second that began at a time of the panel's timer.</summary>
    void Part(Overlay overlay, int began, double from, double to, double every, Func<Reading, int, Reading>? change = null)
    {
        int count = 0;
        for (double t = from; t < to; t += every, _now += every)
        {
            double updated = Math.Floor(t * 3) / 3; // the game updates this three times a second, but the kills at once
            double? ttk = (int)(updated * 2) is > 0 and var before ? Math.Round(updated / before, 3) : null;
            var reading = new Reading(began + (int)t, 900, (int)(t * 2), (int)(t * 2), 90, ttk == null ? null : Math.Round(1 / ttk.Value, 1), ttk);
            if (change != null) reading = change(reading, count++);
            _monitor.Feed(reading, _now);
            overlay.Feed(_monitor);
        }
    }

    void Gone(double seconds)
    {
        _now += seconds;
    }

    static void EndsAt(int second, Overlay overlay) => Assert.InRange(Seconds(Read(overlay))[^1], second - 1, second + 1);

    [Theory]
    [InlineData(1, 0.12), InlineData(1, 0.52), InlineData(1.6, 0.12), InlineData(1.6, 0.52), InlineData(5, 0.12), InlineData(5, 0.52)]
    [InlineData(30, 0.12), InlineData(30, 0.52), InlineData(55, 0.12), InlineData(55, 0.52)]
    public void NeverTakesTheMiddleOfARunForItsStart(double opened, double every)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, opened, opened + 8, every);
        EndsAt((int)(opened + 7.9), overlay);
        Assert.InRange(Seconds(Read(overlay))[0], Math.Max(3, (int)opened - 1), 60);
    }

    [Theory]
    [InlineData(0.12), InlineData(0.52)]
    public void AMisreadFirstNumberNeverPutsARunAtTheWrongTime(double every)
    {
        foreach (var misread in new Func<Reading, Reading>[] { r => r with { Shots = null }, r => r with { Kills = null }, r => r with { Ttk = null },
            r => r with { Shots = 1 }, r => r with { Kills = r.Kills / 10 }, r => r with { Ttk = 5 }, r => r with { SessionSeconds = 53 } })
        {
            var test = new OverlayTests();
            using var overlay = new Overlay();
            overlay.Follow("a", 1000, null);
            test.Part(overlay, 500, 30, 40, every, (r, i) => i == 0 ? misread(r) : r);
            Assert.All(Seconds(Read(overlay)), s => Assert.InRange(s, 29, 40));
            EndsAt(39, overlay);
        }
    }

    [Theory]
    [InlineData(0.12), InlineData(0.52)]
    public void ShowsNothingIfThePartOfTheRunIsUnknown(double every)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 30, 36, every, (r, _) => r with { Kps = null, Ttk = null }); // turned off in the game
        Assert.Empty(Seconds(Read(overlay)));
    }

    [Theory]
    [InlineData(0.12), InlineData(0.52)]
    public void ShowsNothingWhilePausedAndThenTheNextRun(double every)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 30, 40, every, (_, _) => new Reading(530, 900, 60, 60, 90, 2, 0.5));
        Assert.Empty(Seconds(Read(overlay)));
        Part(overlay, 531, 0, 10, every);
        EndsAt(9, overlay);
        Assert.InRange(Seconds(Read(overlay))[0], 3, 4);
    }

    [Theory]
    [InlineData(0.12), InlineData(0.52)]
    public void RestartsRightAfterEachOtherStartOver(double every)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 12, every);
        Part(overlay, 512, 0, 5, every);
        Part(overlay, 517, 0, 1, every); // in its first second
        Part(overlay, 518, 0, 8, every);
        EndsAt(7, overlay);
    }

    [Theory]
    [InlineData(0.12), InlineData(0.52)]
    public void KnowsWhichRunItIsAfterThePanelWasGone(double every)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 12, every);
        Gone(6);
        Part(overlay, 494, 18, 28, every); // the timer stood still
        Assert.All(Seconds(Read(overlay)).Skip(12), s => Assert.InRange(s, 17, 28));
        EndsAt(27, overlay);
        Gone(20);
        Part(overlay, 540, 8, 18, every); // another run by now
        Assert.All(Seconds(Read(overlay)), s => Assert.InRange(s, 3, 18));
        EndsAt(17, overlay);
        overlay.Follow("never played", null, null);
        Assert.Equal("null", overlay.State);
    }

    [Theory]
    [InlineData(0.12), InlineData(0.52)]
    public void TheFirstSpmAfterAWaitCountsAtOnce(double every)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 12, every);
        double shot = 0;
        for (double t = 0; t < 21; t += every, _now += every)
        {
            // A kill is worth 100 here, which makes 300 SPM after 20 seconds.
            bool waits = t < 20;
            if (!waits && shot == 0) shot = t;
            _monitor.Feed(waits ? new Reading(512 + (int)t, null, null, null) : new Reading(512 + (int)t, 300, 1, 1, 100, 0.1, Math.Round(shot, 3), 0), _now);
            overlay.Feed(_monitor);
            if (!waits && t >= shot + every * 0.9) Assert.Equal(300, Read(overlay).GetProperty("spm").GetInt32());
        }
    }

    /// <summary>Feeds a part of a run without kills, as when tracking. The score is 1,000 less a point per second.</summary>
    void Track(Overlay overlay, int began, double from, double to, Func<Reading, int, Reading>? change = null)
    {
        int count = 0;
        for (double t = from; t < to; t += 0.12, _now += 0.12)
        {
            var reading = new Reading(began + (int)t, (int)((1000 - t) * 60 / Math.Max(t, 0.5)), null, (int)(t * 110), 50, null, null, (int)(t * 55));
            _monitor.Feed(change?.Invoke(reading, count) ?? reading, _now);
            overlay.Feed(_monitor);
            count++;
        }
    }

    // As recorded: without kills there is no time to kill either, so nothing to measure the start by.
    [Fact]
    public void ARunWithoutKillsGoesOnAfterLookingAway()
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 12, 0.12); // the panel has shown KPS and TTK before
        Track(overlay, 512, 0, 6);
        Gone(8);
        Track(overlay, 512, 6, 20); // the timer stood still
        EndsAt(19, overlay);
        int runs = _monitor.Runs;
        Gone(8);
        Track(overlay, 532, 0.3, 10); // restarted while away
        Assert.Equal(runs + 1, _monitor.Runs);
        EndsAt(9, overlay);
    }

    [Fact]
    public void ALongTimeAwayWithoutKillsMayBeAnotherRun()
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 12, 0.12);
        Track(overlay, 512, 0, 6);
        Gone(30);
        Track(overlay, 530, 12, 20);
        Assert.True(Seconds(Read(overlay)).All(second => second <= 6));
    }

    [Fact]
    public void ARunRestartedWhileAwayIsNotTakenForTheOneBeforeWithoutKills()
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Track(overlay, 0, 0, 2, (_, _) => new Reading(0, null, null, null)); // nothing but tracking since the app was opened
        Track(overlay, 0, 0, 5);
        EndsAt(4, overlay);
        Gone(20);
        Track(overlay, 9, 6, 20);
        Assert.All(Seconds(Read(overlay)), second => Assert.InRange(second, 3, 5));
    }

    [Theory]
    [InlineData(0, true), InlineData(16, false)]
    public void LookingAwayBeforeTheFirstShotOfATrackingRun(int went, bool same)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Track(overlay, 0, 0, 2, (_, _) => new Reading(0, null, null, null));
        Track(overlay, 0, 0, 5, (r, _) => new Reading(r.SessionSeconds, null, null, null));
        Assert.True(_monitor.Waiting);
        Gone(20);
        Track(overlay, went, 5, 15); // another run by now if the timer went on
        if (same) EndsAt(14, overlay);
        else Assert.False(_monitor.Placed);
    }

    [Fact]
    public void UnreadableShotsDoNotHideARun()
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 12, 0.12);
        Track(overlay, 512, 0, 30, (r, i) =>
        {
            if (i > 60) Assert.NotEmpty(Seconds(Read(overlay)));
            return i > 60 && i % 10 < 4 ? r with { Shots = null, Accuracy = null, Misses = null } : r;
        });
        EndsAt(29, overlay);
    }

    // Seen in the recording: looking away between the end of a run and the next one brought the old graph back for a moment.
    [Theory]
    [InlineData(0.12), InlineData(0.52)]
    public void LookingAwayAfterARunDoesNotBringItsGraphBack(double every)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 12, every);
        Part(overlay, 512, 0, 1.6, every, (_, _) => new Reading(511, null, null, null)); // the timer stands still
        Assert.Empty(Seconds(Read(overlay)));
        Gone(6);
        Part(overlay, 516, 4, 5, every, (r, _) =>
        {
            Assert.Empty(Seconds(Read(overlay)));
            return r with { Shots = null, Kps = null, Ttk = null };
        });
        Part(overlay, 516, 5, 16, every);
        EndsAt(15, overlay);
        Assert.All(Seconds(Read(overlay)), s => Assert.InRange(s, 5, 16));
    }

    // As recorded: until the first shot there is only the timer, for a moment next to the old kills and an absurd SPM.
    [Theory]
    [InlineData(0.12, 10, true), InlineData(0.52, 10, true), InlineData(0.12, 10, false), InlineData(0.52, 10, false), InlineData(0.12, 30, false), InlineData(0.52, 30, false)]
    public void ARunGoesOnWhileThePlayerWaits(double every, int wait, bool restarted)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, restarted ? 12 : 20, every);
        int began = restarted ? 512 : 520;
        if (!restarted) Part(overlay, 520, 0, 6, every, (_, _) => new Reading(519, 900, 39, 39, 90, 2, 0.5)); // the result stays there
        int runs = _monitor.Runs;
        double start = _now;
        for (double t = 0; t < wait; t += every, _now += every)
        {
            var reading = t < 0.5 ? new Reading(began + (int)t, 80053, 39, null) : new Reading(began + (int)t, null, null, null);
            _monitor.Feed(reading, _now);
            overlay.Feed(_monitor);
            if (t < 4) continue;
            Assert.True(_monitor.Waiting && _monitor.Placed);
            Assert.InRange(_monitor.RunSeconds!.Value - t, -1.6, 1.1);
            Assert.Equal((0, _monitor.RunSeconds), (Read(overlay).GetProperty("spm").GetInt32(), Seconds(Read(overlay))[^1]));
        }
        for (double t = wait; t < wait + 10; t += every, _now += every)
        {
            int kills = (int)((t - wait) * 2), shots = kills + 1;
            double updated = Math.Floor(t * 3) / 3;
            int before = (int)(Math.Max(0, updated - wait) * 2);
            double? ttk = before > 0 ? Math.Round(updated / before, 3) : null;
            var reading = new Reading(began + (int)t, kills == 0 ? null : (int)(kills * 600 / t), kills, shots, 100.0 * kills / shots, ttk == null ? null : Math.Round(1 / ttk.Value, 1), ttk);
            _monitor.Feed(reading, _now);
            overlay.Feed(_monitor);
            Assert.InRange(_monitor.RunSeconds!.Value - t, -1.6, 1.1);
        }
        Assert.Equal((runs + 1, false), (_monitor.Runs, _monitor.Waiting)); // once
        Assert.InRange(_monitor.RunStartedAt, start - 1.1, start + 1.1);
        EndsAt(wait + 9, overlay);
        Assert.InRange(Read(overlay).GetProperty("spm").GetInt32(), 200, 600);
    }

    [Theory]
    [InlineData(0.12), InlineData(0.52)]
    public void ACoveredPanelIsNotANewRunForLong(double every)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 20, every);
        Part(overlay, 500, 20, 23, every, (r, _) => new Reading(r.SessionSeconds, null, null, null));
        Part(overlay, 500, 23, 26, every);
        Assert.InRange(_monitor.RunSeconds!.Value, 24, 26);
        EndsAt(25, overlay);
    }

    // The SPM of the game is absurd for about half a second around a restart, while the other numbers may still be of the old run.
    [Theory]
    [InlineData(0.12, true), InlineData(0.12, false), InlineData(0.52, true), InlineData(0.52, false)]
    public void ARunNeverJumpsToAnAbsurdSpm(double every, bool shots)
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        Part(overlay, 500, 0, 12, every);
        Part(overlay, 500, 12, 13, every, (r, i) => r with { Spm = 7000 - i * 50, Shots = shots ? r.Shots : null });
        Assert.All(Read(overlay).GetProperty("points").EnumerateArray(), p => Assert.Equal(900, p[1].GetInt32()));
    }

    [Fact]
    public void ShowsTheNewestNumberWhenTheClockOfTheRunGoesBack()
    {
        using var overlay = new Overlay();
        overlay.Follow("a", 1000, null);
        var corrected = new RunMonitor(); // it takes the run to have begun two seconds later
        for (double t = 0; t < 13; t += 0.125)
        {
            var reading = new Reading(500 + (int)t, t < 12 ? 900 : 950, (int)(t * 2), (int)(t * 2), 90);
            _monitor.Feed(reading, t);
            if (t >= 2) corrected.Feed(reading with { Shots = reading.Shots - 4 }, t);
            overlay.Feed(t < 12 ? _monitor : corrected);
        }
        Assert.Equal((12, 10), (_monitor.RunSeconds, corrected.RunSeconds));
        Assert.Equal(950, Read(overlay).GetProperty("spm").GetInt32());
        Assert.Equal(Enumerable.Range(3, 9), Seconds(Read(overlay)));
    }

    [Fact]
    public void UnreadableShotsNeverHideTheRun()
    {
        using var overlay = new Overlay();
        Play(overlay, 10, _ => 900);
        var before = Seconds(Read(overlay));
        foreach (var shots in new int?[] { null, null, null, null, 45 })
        {
            var reading = new Reading(_session, 900, 10, shots, 90, 1.8, 0.55);
            _monitor.Feed(reading, _now);
            overlay.Feed(_monitor);
            Assert.Equal(before, Seconds(Read(overlay)).Take(before.Length));
            _now += 0.125;
        }
    }

    [Fact]
    public void KeepsTheRunAndItsOldBestAfterTheEnd()
    {
        using var overlay = new Overlay();
        Play(overlay, 20, _ => 1100, best: 1000);
        var before = overlay.State;
        var last = new Reading(_session - 1, 1100, 19, 39, 90);
        for (int i = 0; i < 80; i++, _now += 0.125)
        {
            _monitor.Feed(last, _now);
            overlay.Follow("a", 1100, null); // the game saved the run, which is the best now
            overlay.Feed(_monitor);
        }
        Assert.Equal(before, overlay.State);
        overlay.Follow("b", null, null);
        Assert.Equal("null", overlay.State);
    }

    [Fact]
    public void ShowsTheBestAndItsPaceBeforeARun()
    {
        using var overlay = new Overlay();
        Assert.Equal("null", overlay.State);
        var pace = new[] { (0.98, 5000.0), (2.98, 900.0), (3.98, 950.0) };
        overlay.Follow("a", 1000, pace);
        var state = Read(overlay);
        Assert.Equal((1000, JsonValueKind.Null, 0), (state.GetProperty("best").GetInt32(), state.GetProperty("spm").ValueKind, Seconds(state).Length));
        Assert.Equal(new[] { 900.0, 950.0 }, state.GetProperty("pace").EnumerateArray().Select(p => p[1].GetDouble()));
        overlay.Follow(null, null, null); // the game was closed
        Assert.Equal("null", overlay.State);
    }

    [Fact]
    public void ShowsTheSavedResultOfTheRunItSaw()
    {
        using var overlay = new Overlay();
        Play(overlay, 20, _ => 900);
        var end = DateTime.Now;
        var before = overlay.State;
        overlay.Finish(end.AddMinutes(-1), 700, 50); // of an earlier run
        Assert.Equal(before, overlay.State);
        overlay.Finish(end, 912.4, 91.5);
        Assert.Equal((912, 91.5), (Read(overlay).GetProperty("spm").GetInt32(), Read(overlay).GetProperty("accuracy").GetDouble()));
        Play(overlay, 1, _ => 900); // the next run has begun
        Assert.Empty(Seconds(Read(overlay)));
        overlay.Finish(end, 912.4, 91.5);
        Assert.Empty(Seconds(Read(overlay)));
    }

    [Fact]
    public void ReadsHowARunCameOut()
    {
        var file = Path.Combine(Path.GetTempPath(), "a - Challenge - 2026.12.24-23.39.20 Stats.csv");
        File.WriteAllText(file, "Hit Count:,131\r\nMiss Count:,15\r\nScore:,1240.88208\r\nChallenge Start:,23:38:20.758\r\nPause Duration:,0\r\n");
        try
        {
            var (end, spm, accuracy) = StatsHistory.Result(file)!.Value;
            Assert.Equal((new DateTime(2026, 12, 24, 23, 39, 20), 1240.88, 89.73), (end, Math.Round(spm, 2), Math.Round(accuracy!.Value, 2)));
        }
        finally { File.Delete(file); }
        Assert.Null(StatsHistory.Result(file));
    }

    [Fact]
    public void KeepsTheRunOnAPanelWithoutKpsAndTtk()
    {
        using var overlay = new Overlay();
        Play(overlay, 10, _ => 900); // has neither
        var before = Seconds(Read(overlay));
        for (int i = 0; i < 4; i++, _now += 0.125)
        {
            var reading = new Reading(_session, 900, 9, null, 90); // the shots can't be read for a moment
            _monitor.Feed(reading, _now);
            overlay.Feed(_monitor);
        }
        Assert.Equal(before, Seconds(Read(overlay)).Take(before.Length));
    }

    [Theory]
    [InlineData(ScreenPlace.TopLeft, 100 + 29, 50 + 29)]
    [InlineData(ScreenPlace.Top, 100 + 1000, 50 + 29)]
    [InlineData(ScreenPlace.BottomRight, 100 + 2560 - 29 - 561, 50 + 1440 - 29 - 230)]
    public void SitsAtAnEdgeOfTheGame(ScreenPlace place, int x, int y)
    {
        var bounds = ScreenOverlay.BoundsIn(new Rectangle(100, 50, 2560, 1440), place, ScreenSize.Medium);
        Assert.Equal(new Size(561, 230), bounds.Size);
        Assert.True(Math.Abs(bounds.X - x) <= 1 && Math.Abs(bounds.Y - y) <= 1, bounds.ToString());
    }

    [DllImport("user32.dll")] static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);

    [Fact]
    public void IsLeftOutOfCapturesOnlyIfWanted()
    {
        var settings = new Settings();
        Assert.False(settings.Overlays[0].ScreenUncaptured);
        (settings.Overlays[0].Scale, settings.Overlays[0].ScreenUncaptured) = (OverlayScale.Log, true);
        var saved = Settings.Parse(settings.ToJson()).Overlays[0];
        Assert.Equal((OverlayScale.Log, true), (saved.Scale, saved.ScreenUncaptured));

        uint hidden = 99, shown = 99;
        var thread = new Thread(() =>
        {
            using var screen = (ScreenOverlay)Activator.CreateInstance(typeof(ScreenOverlay), true)!;
            screen.LeaveOut(true);
            GetWindowDisplayAffinity(screen.Handle, out hidden);
            screen.LeaveOut(false);
            GetWindowDisplayAffinity(screen.Handle, out shown);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Equal((0x11u, 0u), (hidden, shown));
    }

    [Theory]
    [InlineData("true", OverlayScale.Fixed), InlineData("false", OverlayScale.Automatic)]
    public void KeepsTheScaleOfVersion150(string saved, OverlayScale scale)
    {
        var settings = Settings.Parse("{\"Overlays\":[{\"Id\":1,\"FixedScale\":" + saved + "}]}");
        Assert.Equal(scale, settings.Overlays[0].Scale);
        Assert.DoesNotContain("FixedScale", settings.ToJson());
        Assert.Equal(scale, Settings.Parse(settings.ToJson()).Overlays[0].Scale);
    }

    [Fact]
    public void GivesTheOverlayAKeybind()
    {
        var settings = new Settings();
        var key = Hotkey.Parse("Ctrl+F9");
        settings.Bind(key, null, Switchable.Overlay);
        Assert.Equal("Toggle on-screen overlay", settings.Bind(key, null));
        Assert.Equal((null, "Ctrl+F9"), (settings.OverlayKey, settings.AlertsKey));
    }

    [Fact]
    public void TheKeybindHidesWhatIsOnTheScreen()
    {
        var settings = new Settings();
        settings.ToggleScreen(); // none is there yet
        Assert.Equal((true, false), (settings.Overlays[0].ScreenOn, settings.ScreenHidden));
        settings.ToggleScreen();
        Assert.Equal((true, true), (settings.Overlays[0].ScreenOn, settings.ScreenHidden));
        settings.ToggleScreen();
        Assert.False(settings.ScreenHidden);
    }

    [Fact]
    public void AnOverlayIsForObsOrTheScreenOrBoth()
    {
        var settings = new Settings();
        (settings.Overlays[0].ObsOn, settings.Overlays[0].ScreenOn, settings.Overlays[0].ScreenFade) = (true, true, 50);
        var second = settings.AddOverlay(settings.Overlays[0], "B");
        Assert.Equal((false, false, 50), (second.ObsOn, second.ScreenOn, second.ScreenFade));
        var reset = settings.ResetOverlay(settings.Overlays[0]);
        Assert.Equal((true, true, null), (reset.ObsOn, reset.ScreenOn, reset.ScreenFade));

        var imported = Settings.Parse(settings.ToJson());
        (imported.Overlays[0].ObsOn, imported.Overlays[1].ScreenOn) = (false, true); // on the PC that it is from
        imported.KeepOverlaysOn(settings);
        Assert.Equal((true, false), (imported.Overlays[0].ObsOn, imported.Overlays[1].ScreenOn));
    }

    [Theory]
    [InlineData("{}", 100)]
    [InlineData("{\"ReadEvery\":300}", 300)]
    [InlineData("{\"ReadEvery\":0}", 100)]
    [InlineData("{\"ReadEvery\":60000}", 500)]
    public void ReadsAtASaneInterval(string saved, int every) => Assert.Equal(every, Settings.Parse(saved).ReadEvery);

    [Fact]
    public void KeepsADefaultOverlayThatCanBeReset()
    {
        var settings = Settings.Parse("{\"Overlays\":[]}");
        var first = Assert.Single(settings.Overlays);
        Assert.Equal((1, "Default", Overlay.Address), (first.Id, first.Name, first.Url));
        first.Style = OverlayStyle.Keys;
        var second = settings.AddOverlay(first, "Desktop");
        Assert.Equal((2, OverlayStyle.Keys, Overlay.Address + "2"), (second.Id, second.Style, second.Url));
        settings.ResetOverlay(first);
        Assert.Equal((OverlayStyle.Lines, OverlayStyle.Keys), (settings.Overlays[0].Style, settings.Overlays[1].Style));
        Assert.Equal(settings.ToJson(), Settings.Parse(settings.ToJson()).ToJson());
    }
    // As the game writes them: a header, and per second a number of shots and the score gained.
    static byte[] Performance(params (float Second, float Gained)[] moments)
    {
        byte[] Part(int field, byte[] bytes) => new[] { (byte)(field << 3 | 2), (byte)bytes.Length }.Concat(bytes).ToArray();
        byte[] Number(float value) => new byte[] { 1 << 3 | 5 }.Concat(BitConverter.GetBytes(value)).ToArray();
        return Part(1, new byte[] { 0x18, 0xf0, 0xa5, 0x03 }).Concat(moments.SelectMany(m =>
            Part(2, Number(m.Second).Concat(Part(2, new byte[] { 8, 1 })).ToArray()).Concat(Part(2, Number(m.Second).Concat(Part(7, Number(m.Gained))).ToArray())))).ToArray();
    }

    [Fact]
    public void ReadsThePaceOfARun()
    {
        var file = Performance((1, 10), (2, 20), (4, -10));
        Assert.Equal(new[] { (1.0, 600.0), (2.0, 900.0), (4.0, 300.0) }, RunPace.Parse(file));
        Assert.Null(RunPace.Parse(file[..^3])); // cut off
        Assert.Null(RunPace.Parse(Array.Empty<byte>()));
        Assert.Null(RunPace.Read("no such file"));
        Assert.Equal(@"C:\game\performances\a - Challenge - 2026.12.24-23.02.42 Performance.perf", RunPace.FileFor(@"C:\game\stats\a - Challenge - 2026.12.24-23.02.42 Stats.csv"));
    }

    [Fact]
    public void WorksWithoutABestOrAccuracy()
    {
        using var overlay = new Overlay();
        Play(overlay, 10, _ => 900, best: null, accuracy: null);
        var state = Read(overlay);
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (state.GetProperty("best").ValueKind, state.GetProperty("accuracy").ValueKind));
    }

    [Fact]
    public async Task ServesThePageAndTheState()
    {
        var address = FreeAddress();
        using var client = new HttpClient();
        using (var overlay = Overlay.Open(address))
        {
            Assert.Contains("<canvas>", await client.GetStringAsync(address));
            Assert.Equal("{\"look\":{},\"fade\":0,\"data\":null}", await client.GetStringAsync(address + "state"));
            Assert.NotEmpty((await client.GetAsync(address + "state")).Headers.GetValues("X-Page").Single());
            Play(overlay, 10, _ => 900);
            overlay.Dress(new[] { new OverlayLook { ObsOn = true, ScreenFade = 50 }, new OverlayLook { Id = 2, Style = OverlayStyle.Panel, ObsOn = true }, new OverlayLook { Id = 3, ScreenOn = true } });
            async Task<string> Style(string path) => JsonDocument.Parse(await client.GetStringAsync(address + path)).RootElement.GetProperty("look").GetProperty("style").GetString()!;
            Assert.Equal(new[] { "lines", "lines", "panel", "lines" }, new[] { await Style("state"), await Style("state/"), await Style("state/2"), await Style("state/9") });
            Assert.EndsWith($"\"data\":{overlay.State}}}", await client.GetStringAsync(address + "state/2"));
            async Task<int> Fade(string path) => JsonDocument.Parse(await client.GetStringAsync(address + path)).RootElement.GetProperty("fade").GetInt32();
            Assert.Equal((0, 50), (await Fade("state/"), await Fade("state/?screen"))); // never in OBS
            Assert.EndsWith("null}", await client.GetStringAsync(address + "state/3")); // only on the screen
            Assert.EndsWith($"\"data\":{overlay.State}}}", await client.GetStringAsync(address + "state/3?screen"));
            Assert.Contains("<canvas>", await client.GetStringAsync(address + "2"));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(address + "settings.json")).StatusCode);
            Assert.Throws<IOException>(() => Overlay.Open(address));
        }
        using (Overlay.Open(address)) { } // free again
    }
}