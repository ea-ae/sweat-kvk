using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.Json;
using SweatKVK;
using Xunit;

public class OverlayTests
{
    readonly RunMonitor _monitor = new();
    double _now;
    int _session = 100;

    /// <summary>Plays a run from its start, with eight readings a second.</summary>
    void Play(Overlay overlay, int seconds, Func<double, int?> spm, double? best = 1000, double? accuracy = 90)
    {
        overlay.Follow("a", best, null, new());
        for (int i = 0; i < seconds * 8; i++, _now += 0.125)
        {
            var reading = new Reading(_session + i / 8, spm(i / 8.0), i / 8, i / 4, accuracy);
            _monitor.Feed(reading, _now, Array.Empty<Trigger>());
            overlay.Feed(_monitor, reading, _now);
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
        other.Follow("a", 1000, null, new());
        for (double t = 0; t < 10; t += 0.125)
        {
            var reading = new Reading(100 + (int)t, 900 + (int)t, (int)t, (int)(t * 2), 95.5);
            monitor.Feed(reading, t, Array.Empty<Trigger>());
            other.Feed(monitor, reading, t);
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
        Play(overlay, 13, _ => 900);
        void Next(int second, int? spm, int? kills, int? shots, int times)
        {
            for (int i = 0; i < times; i++, _now += 0.125)
            {
                var reading = new Reading(_session + second, spm, kills, shots, shots == null ? null : 100);
                _monitor.Feed(reading, _now, Array.Empty<Trigger>());
                overlay.Feed(_monitor, reading, _now);
                Assert.DoesNotContain("80053", overlay.State);
            }
        }
        Next(0, 80053, 12, null, 4);
        Assert.Empty(Seconds(Read(overlay)));
        Next(1, 0, 0, null, 5);
        Next(1, 519, 1, 1, 3);
        Next(2, 838, 3, 3, 8);
        Next(3, 955, 5, 5, 8);
        Assert.Empty(Seconds(Read(overlay)));
        Next(4, 1037, 6, 6, 8);
        Assert.Equal(1037, Read(overlay).GetProperty("spm").GetInt32());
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
            _monitor.Feed(reading, _now, Array.Empty<Trigger>());
            overlay.Feed(_monitor, reading, _now);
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
            _monitor.Feed(last, _now, Array.Empty<Trigger>());
            overlay.Follow("a", 1100, null, new()); // the game saved the run, which is the best now
            overlay.Feed(_monitor, last, _now);
        }
        Assert.Equal(before, overlay.State);
        overlay.Follow("b", null, null, new());
        Assert.Equal("null", overlay.State);
    }

    [Fact]
    public void ShowsTheBestAndItsPaceBeforeARun()
    {
        using var overlay = new Overlay();
        Assert.Equal("null", overlay.State);
        var pace = new[] { (0.98, 5000.0), (2.98, 900.0), (3.98, 950.0) };
        overlay.Follow("a", 1000, pace, new());
        var state = Read(overlay);
        Assert.Equal((1000, JsonValueKind.Null, 0), (state.GetProperty("best").GetInt32(), state.GetProperty("spm").ValueKind, Seconds(state).Length));
        Assert.Equal(new[] { 900.0, 950.0 }, state.GetProperty("pace").EnumerateArray().Select(p => p[1].GetDouble()));
        overlay.Follow("a", 1000, pace, new(Pace: false));
        Assert.Equal(JsonValueKind.Null, Read(overlay).GetProperty("pace").ValueKind);
        overlay.Follow(null, null, null, new()); // the game was closed
        Assert.Equal("null", overlay.State);
    }

    [Fact]
    public void LeavesOutWhatIsOff()
    {
        using var overlay = new Overlay();
        Play(overlay, 10, _ => 900);
        Assert.Equal((90.0, true), (Read(overlay).GetProperty("accuracy").GetDouble(), Read(overlay).GetProperty("effects").GetBoolean()));
        overlay.Follow("a", 1000, null, new(Accuracy: false, Effects: false, Fixed: true)); // in the middle of a run
        var state = Read(overlay);
        Assert.Equal((JsonValueKind.Null, false, true), (state.GetProperty("accuracy").ValueKind, state.GetProperty("effects").GetBoolean(), state.GetProperty("fixed").GetBoolean()));
        Assert.All(state.GetProperty("points").EnumerateArray(), p => Assert.Equal(JsonValueKind.Null, p[2].ValueKind));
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
            Assert.Equal("null", await client.GetStringAsync(address + "state"));
            Assert.NotEmpty((await client.GetAsync(address + "state")).Headers.GetValues("X-Page").Single());
            Play(overlay, 10, _ => 900);
            Assert.Equal(overlay.State, await client.GetStringAsync(address + "state"));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(address + "settings.json")).StatusCode);
            Assert.Throws<IOException>(() => Overlay.Open(address));
        }
        using (Overlay.Open(address)) { } // free again
    }
}