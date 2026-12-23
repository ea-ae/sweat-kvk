namespace SweatKVK.Music;

/// <summary>
/// Turns a run into what the music needs: the desired intensity, and signals. Knows nothing about songs, and never asks the
/// music where it is. The rules are in docs/music.md. Call <see cref="Feed"/> before the music's own, with the same time.
/// </summary>
public class RunLayer
{
    public const double Unknown = 48;  // before anything can be told, and between runs: calm, but ready to go up
    const double Opening = 8, LongRun = 120; // runs of this many seconds have the time for a slow opening
    const double Down = 2;             // seconds in which one missed target doesn't show
    const double Step = 3;             // smaller changes aren't worth a new way through the song
    const double Close = 80, CloseFor = 3, ChokeBelow = 77, Back = 79, BackFor = 1, FarBelow = 47;
    const double Choke = 62;           // what a choke sounds like: tense, but without the drive
    const double OnPace = 65, LastPart = 20, LastLift = 10; // the last seconds of a good run get more and more
    const double Late = 0.3;           // how long the music can wait for the result, from when it wants to know
    const double SureBest = 1.01, NoBest = 0.97; // of the best, right before the end

    /// <summary>From how exciting the run is to how much the music should do. The step at 65 is on purpose: being on pace is the reward.</summary>
    static readonly (double, double)[] Scale = { (0, 8), (20, 20), (35, 30), (50, 45), (65, 76), (80, 86), (90, 94), (100, 100) };

    readonly IMusic _music;
    readonly double _ahead;
    readonly List<(double At, double Value)> _recent = new();
    IIntensity? _intensity; // null between runs
    double? _best, _length, _spm, _pausedAt, _closeSince, _backSince;
    double _startedAt;
    bool _close, _choked;

    /// <param name="ahead">Seconds before it is due that the music decides what to play.</param>
    public RunLayer(IMusic music, double ahead = 0.25) => (_music, _ahead) = (music, ahead);

    public double Desired => _music.Intensity;
    public bool Choked => _choked;

    /// <param name="intensity">A new one, from <see cref="Intensity.Create"/>.</param>
    /// <param name="best">The best SPM, or null if there is none.</param>
    /// <param name="length">Seconds that the run will last, or null if that isn't certain. Then the end only comes when it is told.</param>
    /// <param name="since">When it started, if that was a while ago.</param>
    public void Started(double now, IIntensity intensity, double? best, double? length, double? since = null)
    {
        if (_intensity != null) Restarted(now); // nobody told us
        (_intensity, _best, _length, _startedAt) = (intensity, best, length, since ?? now);
        _music.Intensity = length >= LongRun ? Opening : Unknown;
        _music.Start(now);
        _music.EndAt(_startedAt + length);
    }

    /// <summary>Call about 8 times a second.</summary>
    /// <param name="spm">The average so far, or null if it wasn't read.</param>
    public void Feed(double now, double? spm)
    {
        if (_intensity == null || _pausedAt != null) return;
        _spm = spm ?? _spm;
        double? left = _startedAt + _length - now;
        if (_intensity.Feed(now - _startedAt, spm) is { } value) Follow(value, now, left);
        if (!(left <= _ahead)) return; // also when the length isn't known
        double part = _best > 0 ? _spm / _best.Value ?? 0 : double.MaxValue;
        // Close to the best only the result can tell.
        if (part is >= SureBest or < NoBest || left <= _ahead - Late) End(part >= 1);
    }

    void Follow(double value, double now, double? left)
    {
        _recent.RemoveAll(r => r.At < now - Down);
        _recent.Add((now, value));
        double high = _recent.Max(r => r.Value); // so it goes up at once, and down only after some time
        if (Held(ref _closeSince, value >= Close, now) >= CloseFor) _close = true;
        bool back = Held(ref _backSince, value >= Back, now) >= BackFor;
        if (high < FarBelow) (_close, _choked) = (false, false); // too far off to be tense
        else if (_close && high < ChokeBelow) (_close, _choked) = (false, true); // only who was close can choke
        else if (_choked && back) (_close, _choked) = (true, false);

        double desired = _choked ? Choke : Intensity.Along(high, Scale);
        if (!_choked && high >= OnPace && left < LastPart) desired = Math.Min(100, desired + LastLift * (1 - Math.Max(0, left.Value) / LastPart));
        if (Math.Abs(desired - _music.Intensity) >= Step) _music.Intensity = desired;
    }

    /// <returns>For how many seconds something holds.</returns>
    static double Held(ref double? since, bool holds, double now)
    {
        since = holds ? since ?? now : null;
        return now - since ?? 0;
    }

    /// <summary>The run is over and its result is known. Too late, it changes nothing.</summary>
    public void Finished(bool newBest)
    {
        if (_intensity != null) End(newBest);
    }

    public void Restarted(double now)
    {
        if (_intensity == null) return;
        Resumed(now);
        Clear();
        _music.EndAt(null);
        _music.Restart();
    }

    public void Quit(double now)
    {
        if (_intensity == null) return;
        Resumed(now);
        _music.EndAt(null);
        End(false);
    }

    /// <param name="since">When the run stood still, if that was a while ago.</param>
    public void Paused(double now, double? since = null)
    {
        if (_intensity == null || _pausedAt != null) return;
        _pausedAt = now;
        _startedAt += now - (since ?? now);
        _music.Pause(now);
    }

    public void Resumed(double now)
    {
        if (_pausedAt is not { } from) return;
        (_pausedAt, _closeSince, _backSince) = (null, null, null);
        _startedAt += now - from;
        _recent.Clear();
        _music.Resume(now);
        _music.EndAt(_startedAt + _length);
    }

    /// <summary>It is known better now when the run started, or would have without its pauses.</summary>
    public void Corrected(double started)
    {
        if (_intensity == null || _pausedAt != null) return;
        _startedAt = started;
        _music.EndAt(_startedAt + _length);
    }

    void End(bool big)
    {
        _music.End(big);
        Clear();
    }

    void Clear()
    {
        (_intensity, _spm, _closeSince, _backSince, _close, _choked) = (null, null, null, null, false, false);
        _recent.Clear();
        _music.Intensity = Unknown;
    }
}