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
    readonly Queue<int> _latest = new();
    int _run;
    double? _best;
    volatile string _state = "null";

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

    /// <summary>Call after the monitor got the reading.</summary>
    public void Feed(RunMonitor monitor, Reading reading, double now, double? best)
    {
        if (monitor.Runs != _run)
        {
            Clear();
            _run = monitor.Runs;
        }
        // What is there stays after the run, until the next one starts.
        if (!(monitor.RunSeconds >= KnownAfter) || now - monitor.AdvancedAt >= StoppedAfter || reading.Spm is not { } read) return;

        // The middle one of three, so that a single misread number never shows.
        _latest.Enqueue(read);
        if (_latest.Count > 3) _latest.Dequeue();
        if (_latest.Count < 3) return;
        int spm = _latest.Order().ElementAt(1);

        _best ??= best; // of before the run, so that a new best is still seen to be above the old one
        int second = monitor.RunSeconds.Value;
        var accuracy = reading.Accuracy ?? (_points.Count > 0 ? _points.Values[^1].Accuracy : null);
        _points[second] = (spm, accuracy);
        _state = JsonSerializer.Serialize(new
        {
            run = _run, spm, accuracy, best = _best, points = _points.Select(p => new double?[] { p.Key, p.Value.Spm, p.Value.Accuracy }),
        });
    }

    /// <summary>Shows nothing until the next run.</summary>
    public void Clear()
    {
        _points.Clear();
        _latest.Clear();
        _best = null;
        _state = "null";
    }

    async Task ServeAsync()
    {
        using var file = typeof(Overlay).Assembly.GetManifestResourceStream("overlay.html")!;
        var page = new byte[file.Length];
        file.ReadExactly(page);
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
                response.ContentLength64 = body.Length;
                await response.OutputStream.WriteAsync(body).ConfigureAwait(false);
            }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException or IOException) { } // OBS hung up
        }
    }

    public void Dispose() => _listener.Close();
}