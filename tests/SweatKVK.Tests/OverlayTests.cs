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
        for (int i = 0; i < seconds * 8; i++, _now += 0.125)
        {
            var reading = new Reading(_session + i / 8, spm(i / 8.0), i / 8, i / 4, accuracy);
            _monitor.Feed(reading, _now, Array.Empty<Trigger>());
            overlay.Feed(_monitor, reading, _now, best);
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
        Assert.Equal("null", overlay.State);
        _session -= 3; _now = 0;

        using var other = new Overlay();
        var monitor = new RunMonitor();
        for (double t = 0; t < 10; t += 0.125)
        {
            var reading = new Reading(100 + (int)t, 900 + (int)t, (int)t, (int)(t * 2), 95.5);
            monitor.Feed(reading, t, Array.Empty<Trigger>());
            other.Feed(monitor, reading, t, 1000);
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
        Assert.Equal("null", overlay.State);
        Play(overlay, 8, _ => 800);
        Assert.Equal(800, Read(overlay).GetProperty("spm").GetInt32());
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
            overlay.Feed(_monitor, last, _now, 1100); // the game saved the run, which is the best now
        }
        Assert.Equal(before, overlay.State);
        overlay.Clear();
        Assert.Equal("null", overlay.State);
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
            Play(overlay, 10, _ => 900);
            Assert.Equal(overlay.State, await client.GetStringAsync(address + "state"));
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(address + "settings.json")).StatusCode);
            Assert.Throws<IOException>(() => Overlay.Open(address));
        }
        using (Overlay.Open(address)) { } // free again
    }
}