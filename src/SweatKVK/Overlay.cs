using System.Net;
using System.Text.Json;

namespace SweatKVK;

/// <summary>
/// A page for a browser source in OBS that shows SPM and accuracy over the run, next to the best SPM. It is only served to
/// this PC, and nothing is drawn over the game.
/// </summary>
public sealed class Overlay : IDisposable
{
    public const string Address = "http://localhost:17380/";
    public const int Width = 560, Height = 230; // of the page, see overlay.html

    const int KnownAfter = 3;         // SPM is absurd before this second
    const double StoppedAfter = 1.6;  // the timer unchanged this long means that the run is paused or over

    readonly HttpListener _listener = new();
    readonly SortedList<int, (int Spm, double? Accuracy)> _points = new(); // by second of the run
    int? _odd;     // an SPM far from the one before, which only counts if the next one is like it
    int? _shots;   // of the last reading that counted
    int _dashes;   // how many readings in a row had only dashes
    bool _between; // the game has reset its numbers, but the next run isn't certain yet
    int _run;
    string? _scenario;
    // Of before the run, so that a new best is still seen to be above the old one.
    double? _best;
    IReadOnlyList<(double Second, double Spm)>? _pace;
    Parts _parts = new();
    volatile string _state = "null";

    /// <summary>What can be turned on and off.</summary>
    public record Parts(bool Pace = true, bool Accuracy = true, bool Effects = true, bool Fixed = false);

    /// <summary>What the page shows, as JSON.</summary>
    public string State => _state;

    /// <summary>Starts serving the page.</summary>
    /// <exception cref="IOException">Another program uses the address.</exception>
    public static Overlay Open(string address = Address)
    {
        var overlay = new Overlay();
        overlay._listener.Prefixes.Add(address);
        try { overlay._listener.Start(); }
        catch (HttpListenerException e) { throw new IOException($"Can't use {address}: {e.Message}", e); }
        _ = overlay.ServeAsync();
        return overlay;
    }

    /// <summary>What is being played. Only the best is shown until a run starts.</summary>
    /// <param name="scenario">Null if there is nothing to show, as the game is closed.</param>
    /// <param name="pace">How the SPM went in the best run.</param>
    public void Follow(string? scenario, double? best, IReadOnlyList<(double Second, double Spm)>? pace, Parts parts)
    {
        if (scenario != _scenario)
        {
            _scenario = scenario;
            Clear();
            (_best, _pace) = (null, null);
        }
        else if (parts == _parts && (_best != null && _points.Count > 0 || best == _best && pace == _pace)) return;
        _parts = parts;
        if (_best == null || _points.Count == 0) (_best, _pace) = (best, pace);
        Show();
    }

    /// <summary>Call after the monitor got the reading.</summary>
    public void Feed(RunMonitor monitor, Reading reading, double now)
    {
        if (monitor.Runs != _run)
        {
            _run = monitor.Runs;
            Clear();
            Show();
        }
        // What is there stays after the run, until the next one starts.
        if (now - monitor.AdvancedAt >= StoppedAfter) return;

        // At a restart the game shows dashes for shots, KPS and TTK, first next to an SPM such as 80,053, and the monitor only
        // knows of the new run once it had a shot. Until then the old run is hidden. Shots alone are often just not readable.
        bool dashes = reading is { Shots: null, Kps: null, Ttk: null };
        _dashes = dashes ? _dashes + 1 : 0;
        bool reset = _dashes >= 2 || _between && !(reading.Shots >= _shots);
        if (reset != _between)
        {
            _between = reset;
            Show();
        }
        if (dashes || _between || reading.Shots < _shots || !(monitor.RunSeconds >= KnownAfter) || reading.Spm is not { } read) return;

        // A number close to the last one shows at once. A misread one is mostly far off, and is not seen twice.
        bool Near(int? other) => Math.Abs(read - other ?? int.MaxValue) <= Math.Max(read, other ?? 0) * 0.2;
        if (!Near(_points.Count > 0 ? _points.Values[^1].Spm : null) && !Near(_odd))
        {
            _odd = read;
            return;
        }
        _odd = null;
        _shots = reading.Shots ?? _shots;
        _points[monitor.RunSeconds.Value] = (read, reading.Accuracy ?? (_points.Count > 0 ? _points.Values[^1].Accuracy : null));
        Show();
    }

    void Clear()
    {
        _points.Clear();
        (_odd, _shots, _dashes, _between) = (null, null, 0, false);
    }

    void Show()
    {
        (int Spm, double? Accuracy)? last = _points.Count > 0 && !_between ? _points.Values[^1] : null;
        _state = _best == null && last == null ? "null" : JsonSerializer.Serialize(new
        {
            run = _run, spm = last?.Spm, accuracy = _parts.Accuracy ? last?.Accuracy : null, best = _best, effects = _parts.Effects, @fixed = _parts.Fixed,
            points = _points.Where(_ => !_between).Select(p => new double?[] { p.Key, p.Value.Spm, _parts.Accuracy ? p.Value.Accuracy : null }),
            pace = !_parts.Pace ? null : _pace?.Where(p => p.Second >= KnownAfter - 0.1).Select(p => new[] { Math.Round(p.Second, 2), Math.Round(p.Spm, 1) }),
        });
    }

    async Task ServeAsync()
    {
        using var file = typeof(Overlay).Assembly.GetManifestResourceStream("overlay.html")!;
        var page = new byte[file.Length];
        file.ReadExactly(page);
        var version = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(page))[..16];
        while (true)
        {
            HttpListenerContext context;
            try { context = await _listener.GetContextAsync().ConfigureAwait(false); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException) { return; } // closed
            try
            {
                using var response = context.Response;
                var path = context.Request.Url?.AbsolutePath;
                var (type, body) = path == "/" ? ("text/html; charset=utf-8", page)
                    : path == "/state" ? ("application/json", System.Text.Encoding.UTF8.GetBytes(_state)) : ("text/plain", Array.Empty<byte>());
                if (body.Length == 0) response.StatusCode = 404;
                response.ContentType = type;
                response.Headers["Cache-Control"] = "no-store";
                response.Headers["X-Page"] = version;
                response.ContentLength64 = body.Length;
                await response.OutputStream.WriteAsync(body).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException) { } // OBS hung up
        }
    }

    public void Dispose() => _listener.Close();
}