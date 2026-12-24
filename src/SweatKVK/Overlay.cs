using System.Net;
using System.Text.Json;

namespace SweatKVK;

/// <summary>
/// A page that shows SPM and accuracy over the run, next to the best SPM. It is only served to this PC, for a browser source
/// in OBS and for the <see cref="ScreenOverlay"/>.
/// </summary>
public sealed class Overlay : IDisposable
{
    public const string Address = "http://localhost:17380/";
    public const int Width = 560, Height = 230; // of the page, see overlay.html

    const int KnownAfter = 3;         // SPM is absurd before this second
    const double StoppedAfter = 1.6;  // the timer unchanged this long means that the run is paused or over

    readonly HttpListener _listener = new();
    readonly SortedList<int, (int Spm, double? Accuracy)> _points = new(); // by second of the run
    (int Spm, double Since)? _odd; // an SPM far from the one before, which only counts if it stays
    int? _shots;   // of the last reading that counted
    int _dashes;   // how many readings in a row had only dashes
    bool _detailed; // the panel shows KPS or TTK, which not everyone has turned on
    double? _length; // of a run of this scenario, in seconds
    double _countedAt;
    bool _finished; // the result is known
    bool _between; // the game has reset its numbers, but the next run isn't certain yet
    int _run;
    int _graph;    // goes up when the page has to start its graph over
    string? _scenario;
    // Of before the run, so that a new best is still seen to be above the old one.
    double? _best;
    IReadOnlyList<(double Second, double Spm)>? _pace;
    DateTime _readAt; // by the clock on the wall, like the files of the game
    volatile string _state = "null";
    volatile IReadOnlyDictionary<int, (string Json, bool Obs, int Fade)> _looks = new Dictionary<int, (string, bool, int)>();

    /// <summary>What there is to show, as JSON. Every page picks what it needs from it.</summary>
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
    /// <param name="length">How many seconds a run lasts, if known.</param>
    public void Follow(string? scenario, double? best, IReadOnlyList<(double Second, double Spm)>? pace, double? length = null)
    {
        if (scenario != _scenario)
        {
            _scenario = scenario;
            Clear();
            (_best, _pace, _length) = (null, null, null);
        }
        else if (_best != null && _points.Count > 0 || best == _best && pace == _pace && length == _length) return;
        if (_best == null || _points.Count == 0) (_best, _pace, _length) = (best, pace, length);
        Show();
    }

    /// <summary>Applies how the overlays look.</summary>
    public void Dress(IEnumerable<OverlayLook> looks) => _looks = looks.ToDictionary(l => l.Id, l => (JsonSerializer.Serialize(new
    {
        style = l.Style.ToString().ToLowerInvariant(), pace = l.Pace, accuracy = l.Accuracy, @fixed = l.FixedNumbers, scale = l.Scale.ToString().ToLowerInvariant(),
        lead = l.Lead, glint = l.Glint, shine = l.Shine, sparks = l.Sparks, pulse = l.Pulse,
    }), l.ObsOn, l.ScreenFade ?? 0));

    /// <summary>Shows how a run came out, from the file that the game saved. The last numbers on screen are a little older.</summary>
    /// <param name="end">In whole seconds, by the clock on the wall.</param>
    public void Finish(DateTime end, double spm, double? accuracy)
    {
        // Another run may have started by now, or the file is of one that wasn't seen.
        if (_points.Count == 0 || _between || (_readAt - end).TotalSeconds is < -3 or > 1.5) return;
        _points[_points.Keys[^1]] = ((int)Math.Round(spm), accuracy ?? _points.Values[^1].Accuracy);
        _finished = true;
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

        // Without a shot the SPM is 0, which the game shows as a dash.
        int? into = monitor.Placed ? monitor.RunSeconds : null;
        if (monitor.Waiting)
        {
            if (into >= KnownAfter) Add(into.Value, 0, null, now);
            return;
        }

        // At a restart the game shows dashes for shots, KPS and TTK, first next to an SPM such as 80,053, and the monitor only
        // knows of the new run once it had a shot. Until then the old run is hidden. Shots alone are often just not readable.
        _detailed |= reading.Kps != null || reading.Ttk != null;
        bool dashes = _detailed && reading is { Shots: null, Kps: null, Ttk: null };
        _dashes = dashes ? _dashes + 1 : 0;
        bool reset = _dashes >= 2 || _between && !(reading.Shots >= _shots);
        if (reset != _between)
        {
            _between = reset;
            Show();
        }
        if (dashes || _between || _finished || reading.Shots < _shots || into is not (>= KnownAfter and var second) || reading.Spm is not { } read) return;

        // A number close to the last one shows at once. A misread one is mostly far off, and is not seen twice. The game's own
        // numbers are absurd for about half a second around a restart, but SPM is an average: the later in a run, the less it can
        // change, even at four times the pace of the best run.
        int? last = _points.Count > 0 ? _points.Values[^1].Spm : null;
        double most = 4 * Math.Max(_best ?? 0, 2000) * Math.Min(now - _countedAt, 1.5) / second;
        bool Near(int? other) => Math.Abs(read - other ?? int.MaxValue) <= Math.Max(Math.Max(read, other ?? 0) * 0.2, most);
        if (!Near(last))
        {
            _odd = (read, Near(_odd?.Spm) ? _odd!.Value.Since : now);
            if (now - _odd.Value.Since < (last != null ? 1.5 : 0.001)) return;
        }        _odd = null;
        _shots = reading.Shots ?? _shots;
        Add(second, read, reading.Accuracy, now);
    }

    void Add(int second, int spm, double? accuracy, double now)
    {
        (_readAt, _countedAt) = (DateTime.Now, now);
        // The start of the run may turn out to be a little later than it seemed. The line waits then, instead of going back.
        int newest = _points.Count > 0 ? _points.Keys[^1] : 0;
        if (newest - second is > 0 and <= 3) second = newest;
        else if (newest > second)
        {
            while (_points.Count > 0 && _points.Keys[^1] > second) _points.RemoveAt(_points.Count - 1);
            _graph++;
        }
        _points[second] = (spm, accuracy ?? (_points.Count > 0 ? _points.Values[^1].Accuracy : null));
        Show();
    }


    void Clear()
    {
        _points.Clear();
        _graph++;
        (_odd, _shots) = (null, null);
        (_dashes, _between, _finished) = (0, false, false);
    }

    void Show()
    {
        (int Spm, double? Accuracy)? last = _points.Count > 0 && !_between ? _points.Values[^1] : null;
        _state = _best == null && last == null ? "null" : JsonSerializer.Serialize(new
        {
            run = _graph, spm = last?.Spm, accuracy = last?.Accuracy, best = _best, length = _length, finished = _finished,
            points = _points.Where(_ => !_between).Select(p => new double?[] { p.Key, p.Value.Spm, p.Value.Accuracy }),
            pace = _pace?.Where(p => p.Second >= KnownAfter - 0.1).Select(p => new[] { Math.Round(p.Second, 2), Math.Round(p.Spm, 1) }),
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
                // Each overlay has its number as the path, and the default has none. One that was deleted looks like the default.
                var path = System.Text.RegularExpressions.Regex.Match(context.Request.Url?.AbsolutePath ?? "", @"^(?<state>/state)?/?(?<id>\d{0,9})$");
                if (!int.TryParse(path.Groups["id"].Value, out int id)) id = 1;
                var looks = _looks;
                if (!looks.TryGetValue(id, out var look) && !looks.TryGetValue(1, out look)) look = ("{}", false, 0);
                bool screen = context.Request.Url?.Query == "?screen";
                var data = screen || look.Obs ? _state : "null";
                var (type, body) = !path.Success ? ("text/plain", Array.Empty<byte>())
                    : path.Groups["state"].Success ? ("application/json", System.Text.Encoding.UTF8.GetBytes($"{{\"look\":{look.Json},\"fade\":{(screen ? look.Fade : 0)},\"data\":{data}}}"))
                    : ("text/html; charset=utf-8", page);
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