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
    bool _startSeen;            // of the current run, so the monitor counts it from its real start
    bool _away;                 // nothing was read for a while, so another run may be going on
    double? _fedAt;
    int? _timer;
    int? _mostShots;            // read since then without a gap
    int _unread;                // how many readings before those had no shots
    double? _start;             // of the run on the panel's timer, by its numbers
    (int Kills, double Start)? _guess;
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
        // The monitor takes a run for a new one when it sees it for the first time, or again after a while with fewer shots.
        // But it began right then only if what was before it has been seen too.
        double passed = now - _fedAt ?? double.MaxValue;
        if (passed >= StoppedAfter) (_mostShots, _unread, _away) = (null, 0, _detailed);
        if (reading.SessionSeconds < _timer || reading.SessionSeconds > _timer + passed + 2) (_start, _guess) = (null, null); // misread, or another session
        (_fedAt, _timer) = (now, reading.SessionSeconds);
        if (monitor.Runs != _run)
        {
            _run = monitor.Runs;
            _startSeen = _mostShots > (reading.Shots ?? 0) || _mostShots == null && _unread >= 2 || reading.SessionSeconds <= KnownAfter
                || reading is { Shots: 0, Kills: 0 or null };
            if (_startSeen) _away = false;
            _mostShots = null;
            Clear();
            Show();
        }
        if (reading.Shots == null && _mostShots == null) _unread++;
        else if (!(reading.Shots <= _mostShots)) _mostShots = reading.Shots ?? _mostShots;
        // What is there stays after the run, until the next one starts.
        if (now - monitor.AdvancedAt >= StoppedAfter) return;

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
        if (dashes || _between || _finished || reading.Shots < _shots || SecondsInto(monitor, reading) is not (>= KnownAfter and var second) || reading.Spm is not { } read) return;

        // A number close to the last one shows at once. A misread one is mostly far off, and is not seen twice. The game's own
        // numbers are absurd for about half a second around a restart, but SPM is an average, so it can't jump later in a run.
        double range = Math.Max(0.2, 1.5 / second);
        bool Near(int? other) => Math.Abs(read - other ?? int.MaxValue) <= Math.Max(read, other ?? 0) * range;
        if (!Near(_points.Count > 0 ? _points.Values[^1].Spm : null))
        {
            _odd = (read, Near(_odd?.Spm) ? _odd!.Value.Since : now);
            if (now - _odd.Value.Since < (_points.Count > 0 ? 1.5 : 0.001)) return;
        }
        _odd = null;
        _shots = reading.Shots ?? _shots;
        _readAt = DateTime.Now;
        // The start of the run may turn out to be a little later than it seemed. The line waits then, instead of going back.
        int newest = _points.Count > 0 ? _points.Keys[^1] : 0;
        if (newest - second is > 0 and <= 3) second = newest;
        else if (newest > second)
        {
            while (_points.Count > 0 && _points.Keys[^1] > second) _points.RemoveAt(_points.Count - 1);
            _graph++;
        }
        _points[second] = (read, reading.Accuracy ?? (_points.Count > 0 ? _points.Values[^1].Accuracy : null));
        Show();
    }

    /// <summary>
    /// How long the run has been going on, or null if that isn't certain. The time to kill is the time so far divided by the kills,
    /// which tells it for a run whose start wasn't seen. KPS has to agree, and so does another reading with more kills, as a
    /// misread number stays the same until it changes.
    /// </summary>
    int? SecondsInto(RunMonitor monitor, Reading reading)
    {
        const double middle = 0.5; // the timer only shows whole seconds
        if (reading is { Kills: >= 3 and var kills, Ttk: > 0 and var ttk, Kps: { } kps } && Math.Abs(1 / ttk - kps) < 0.07)
        {
            double start = reading.SessionSeconds + middle - kills * ttk;
            if (kills > _guess?.Kills && Math.Abs(start - _guess.Value.Start) < 1.2 && !(Math.Abs(start - _start ?? double.MaxValue) < 2))
            {
                // What is there is at the wrong time if it was counted from elsewhere.
                if (_points.Count > 0 && !(Math.Abs(monitor.RunSeconds + start - reading.SessionSeconds ?? double.MaxValue) < 2 && _startSeen))
                {
                    _points.Clear();
                    _graph++;
                }
                _start = start;
            }
            if (kills > _guess?.Kills && Math.Abs(start - _start ?? double.MaxValue) < 2) _away = false;
            if (kills != _guess?.Kills) _guess = (kills, start);
        }
        if (_away) return null;
        int? byNumbers = _start is { } began ? (int)(reading.SessionSeconds + middle - began) : null;
        return _startSeen && !(Math.Abs(monitor.RunSeconds - byNumbers ?? 0) > 2) ? monitor.RunSeconds : byNumbers;
    }

    void Clear()
    {
        _points.Clear();
        _graph++;
        (_odd, _shots, _start, _guess) = (null, null, null, null);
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