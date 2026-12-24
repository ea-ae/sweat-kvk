namespace SweatKVK.Music;

/// <summary>
/// Turns a run into what the music needs: one number for how intense it should be, and signals. Knows nothing about
/// songs, and never asks the music where it is. Call <see cref="Feed"/> before the music's own, with the same time.
/// </summary>
public class RunLayer
{
    // From the average SPM so far to an intensity from 0 to 150. How much an SPM is worth is in Scale, and all else that can be tuned is here.
    const double Full = 100;           // what a song can give. What is above only tells a great run from a good one
    const double WithoutBest = 60;
    // Up it is smoothed, as one point more or less changes the average by about 60 / time SPM. So the delay gets shorter the same way.
    const double Delay = 20;           // divided by the seconds of the run so far, it is the seconds in which about 2/3 of the way is made
    const double Steady = 0.1;         // times the seconds so far: what it rises in a second on top of that, to really arrive
    const double LongestStep = 0.5;    // seconds that count at most from one reading to the next, if some are missing
    const double HeldFor = 1;          // seconds until it goes down

    const double Late = 0.3;           // how long the music can wait for the result, from when it wants to know
    const double SureBest = 1.01, NoBest = 0.97; // of the best, right before the end
    const double Tiny = 1e-6;

    readonly IMusic _music;
    readonly double _ahead;
    readonly List<(double Time, double Intensity)> _lately = new(); // the readings of the last second, and the one before, not smoothed
    bool _running;
    Scale? _scale;
    double? _length, _spm, _pausedAt, _fellAt;
    double _startedAt, _intensity;

    /// <param name="ahead">Seconds before it is due that the music decides what to play.</param>
    public RunLayer(IMusic music, double ahead = 0.25) => (_music, _ahead) = (music, ahead);

    /// <param name="scale">Of the scenario, or null if it has no runs yet.</param>
    /// <param name="length">Seconds that the run will last, or null if that isn't certain. Then the end only comes when it is told.</param>
    /// <param name="since">When it started, if that was a while ago.</param>
    public void Started(double now, Scale? scale, double? length, double? since = null)
    {
        if (_running) Restarted(now); // nobody told us
        (_running, _scale, _length, _startedAt) = (true, scale, length, since ?? now);
        _music.Wanted = _scale == null ? WithoutBest : null;
        _music.Start(now, length);
        _music.EndAt(_startedAt + length);
    }

    /// <summary>Call about 8 times a second.</summary>
    /// <param name="spm">The average so far, or null if it wasn't read.</param>
    public void Feed(double now, double? spm)
    {
        if (!_running || _pausedAt != null) return;
        _spm = spm ?? _spm;
        if (spm is { } read && _scale != null) Judge(read, _scale, Math.Max(0, now - _startedAt));
        double? left = _startedAt + _length - now;
        if (!(left <= _ahead)) return; // also when the length isn't known
        double part = _scale == null ? double.MaxValue : _spm / _scale.Best ?? 0;
        // Close to the best only the result can tell.
        if (part is >= SureBest or < NoBest || left <= _ahead - Late) End(part >= 1);
    }

    /// <param name="time">Seconds of the run so far.</param>
    void Judge(double spm, Scale scale, double time)
    {
        double intensity = scale.Intensity(spm);
        for (int i = 0; i < _lately.Count; i++) _lately[i] = (Math.Min(_lately[i].Time, time), _lately[i].Intensity); // the start can be corrected
        (double Time, double Intensity)? before = _lately.Count > 0 ? _lately[^1] : null;
        _lately.Add((time, intensity));
        while (_lately.Count > 1 && _lately[1].Time <= time - HeldFor + Tiny) _lately.RemoveAt(0);
        if (before is not { } last) return;

        double was = _intensity, top = Math.Min(intensity, last.Intensity); // one reading alone could be a misread one
        if (was < Full) top = Math.Min(top, Full); // what is above doesn't make it faster up to there
        double rise = top - was;
        if (rise > 0)
        {
            double sure = Math.Min(time - last.Time, LongestStep) * time;
            _intensity = Math.Min(top, was + rise * (1 - Math.Exp(-sure / Delay)) + sure * Steady);
        }
        else _intensity = Math.Min(was, _lately.Max(r => r.Intensity));
        if (_intensity < was) _fellAt = time;
        // By its own number too, or else a lucky start would get around the smoothing.
        _music.MayExceed = spm >= scale.Best * (1 - Tiny) && _intensity >= Scale.AtBest - Tiny && !(time - _fellAt < HeldFor - Tiny);
        _music.Wanted = _intensity;
    }

    /// <summary>The run is over and its result is known. Too late, it changes nothing.</summary>
    public void Finished(bool newBest)
    {
        if (_running) End(newBest);
    }

    public void Restarted(double now)
    {
        if (!_running) return;
        Resumed(now);
        Clear();
        _music.EndAt(null);
        _music.Restart();
    }

    public void Quit(double now)
    {
        if (!_running) return;
        Resumed(now);
        _music.EndAt(null);
        End(false);
    }

    /// <param name="since">When the run stood still, if that was a while ago.</param>
    public void Paused(double now, double? since = null)
    {
        if (!_running || _pausedAt != null) return;
        _pausedAt = now;
        _startedAt += now - (since ?? now);
        _music.Pause(now);
    }

    public void Resumed(double now)
    {
        if (_pausedAt is not { } from) return;
        _pausedAt = null;
        _startedAt += now - from;
        _music.Resume(now);
        _music.EndAt(_startedAt + _length);
    }

    /// <summary>It turned out only now which scenario this is. What was made of the wrong best is dropped.</summary>
    public void Known(Scale? scale, double? length)
    {
        if (!_running) return;
        (_scale, _length) = (scale, length);
        Forget();
        if (_scale == null) _music.Wanted = WithoutBest;
        _music.Lasts(length);
        if (_pausedAt == null) _music.EndAt(_startedAt + _length);
    }

    /// <summary>It is known better now when the run started, or would have without its pauses.</summary>
    public void Corrected(double started)
    {
        if (!_running || _pausedAt != null) return;
        _startedAt = started;
        _music.EndAt(_startedAt + _length);
    }

    void End(bool best)
    {
        _music.End(best);
        Clear();
    }

    void Clear()
    {
        (_running, _spm) = (false, null);
        Forget();
    }

    void Forget()
    {
        (_fellAt, _intensity) = (null, 0);
        _lately.Clear();
        (_music.Wanted, _music.MayExceed) = (null, false);
    }
}
