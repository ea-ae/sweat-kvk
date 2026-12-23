namespace SweatKVK.Music;

/// <summary>
/// Follows one number, the intensity, without any run or clock. On every beat it takes the way through the song that stays
/// closest to it, weighing how far off the energy is against how good the cuts sound. When it knows the time of the end, it
/// stretches the last part a little, so that a bar line with a hit comes exactly then.
/// </summary>
public sealed class Follower : IMusic
{
    const double Ahead = 0.25, Tiny = 1e-6;
    const double Foresight = 30;      // seconds after which things matter about a third as much
    const int Apart = 6;              // beats between two cuts
    const double PerCut = 0.15, PerPoint = 0.03, Stuck = 0.12, Again = 1.5, AgainFor = 40; // in seconds of being off by 100
    const double Limit = 0.03, ForHit = 0.015, ReadyIn = 45; // how much longer or shorter a beat may get, and from how many seconds before the end on
    const double TooLong = 1, Check = 8;     // what a beat costs from which no ending can be reached in time, and how often that is checked, in seconds
    const double Late = 0.3, Near = 0.12;    // how long a hit waits to hear how to end, and how early it may be

    const string LastHit = "last hit", BigEnding = "new best", RestartHit = "restart hit", QuietEnd = "quiet end";
    const double Margin = 4;                 // drums and bass come back only when this much more is wanted
    const double IntroFor = 8;               // seconds without them at the start, unless it is told sooner how much is wanted
    /// <summary>The layer that <see cref="QuietPart"/> does without.</summary>
    public const string Band = "band";

    readonly Preset _preset;
    readonly FollowerSettings _song;
    readonly double[] _energy, _lengths, _fades; // of each beat. The last is how much less things after it matter
    readonly int _last; // the beat that has to be left, as the band's real ending starts there
    readonly (Jump Jump, int From, int To)[] _jumps;
    readonly ILookup<int, int> _at;   // which jumps leave on a beat
    readonly double[] _used;          // when each was taken last
    readonly double[] _stuck;         // from 0 to 1, for how long there will be no way to another energy
    double[,] _value = new double[0, 0];
    double _solvedFor = double.NaN;
    readonly int _noEndFrom, _noEndTo; // beats of the section without an ending. The second is the first one after it
    int _tooLong;                      // up to this one it takes too long to get through
    int _beat, _since;
    double _next;
    double? _due, _pausedAt;
    string? _end; // the clip to end with
    bool _again;  // starts again after it
    bool _quiet;  // no drums and bass
    double _introUntil, _introWith;

    public Follower(Preset preset)
    {
        _preset = preset;
        _song = preset.Follower ?? throw new InvalidDataException("follower: is missing");
        var energy = _song.Energy.ToArray();
        var beats = preset.Song.Beats;
        _energy = beats.Select(b =>
        {
            int i = Math.Max(0, Array.FindLastIndex(energy, e => e[0] <= b + 0.01));
            var part = energy[i];
            if (part.Length < 3 || i + 1 == energy.Length) return part[1];
            return part[1] + (part[2] - part[1]) * Math.Clamp((b - part[0]) / (energy[i + 1][0] - part[0]), 0, 1);
        }).ToArray();
        _last = preset.Song.BeatAt(_song.Leave);
        _lengths = beats.Zip(beats.Skip(1), (a, b) => b - a).ToArray();
        _fades = _lengths.Select(l => Math.Exp(-l / Foresight)).ToArray();
        _jumps = _song.Jumps.Values.SelectMany(j => j).DistinctBy(j => (j.FromBeat, j.ToBeat)).Select(j => (j, j.FromBeat, j.ToBeat)).ToArray();
        _at = Enumerable.Range(0, _jumps.Length).ToLookup(i => _jumps[i].From);
        _stuck = new double[beats.Count];
        double wait = 15;
        for (int i = _last - 1; i >= 0; i--)
        {
            wait = _at[i].Any(j => Math.Abs(_energy[_jumps[j].To] - _energy[i]) >= 15) ? 0 : wait + beats[i + 1] - beats[i];
            _stuck[i] = Math.Min(1, wait / 15);
        }
        _used = _jumps.Select(_ => double.MinValue).ToArray();
        if (_song.NoEnd == null) return;
        var none = preset.Sections[_song.NoEnd];
        (_noEndFrom, _noEndTo) = ((none.First - 1) * preset.Song.BeatsPerBar, none.Last * preset.Song.BeatsPerBar);
    }

    public double Intensity { get; set; } = 30;
    public bool Playing { get; private set; }
    public bool Ending => _end != null;
    public double Energy => !Playing ? 0 : _quiet && Quiet(_beat) is { } part ? part.Energy : _energy[_beat];
    public double EnergyAt(double song) => _preset.Song.BeatAt(song) is >= 0 and var beat ? _energy[beat] : 0;
    public double Position => _preset.Song.Beats[_beat];

    public void Start(double now)
    {
        if (Playing)
        {
            if (_end != null) (_end, _again) = (RestartHit, true); // a new run while the end of the last one is still to come
            return;
        }
        (Playing, _end, _again, _next, _since, _solvedFor, _due, _pausedAt) = (true, null, false, now, Apart, double.NaN, null, null);
        (_introUntil, _introWith) = (now + IntroFor, Intensity);
        Array.Fill(_used, double.MinValue);
        // From the start of a part, whichever is the closest.
        _beat = _song.Starts.Select(_preset.Song.BeatAt).MinBy(b => Math.Abs(_energy[b] - Intensity));
    }

    public void EndAt(double? due) => _due = due;

    public void End(bool big)
    {
        if (!Playing) return;
        (_end, _again) = (big ? BigEnding : LastHit, false);
        if (_due - _next > 1) _due = null; // much earlier than planned
    }

    public bool Restart()
    {
        if (!Playing || _end == null && _energy[_beat] < _song.Calm) return false;
        (_end, _again, _due) = (RestartHit, true, null);
        return true;
    }

    public void Stop() => Playing = false;

    public void Pause(double now) => _pausedAt ??= now;

    public void Resume(double now)
    {
        _next += now - _pausedAt ?? 0;
        _pausedAt = null;
    }

    public List<Instruction> Feed(double now)
    {
        var play = new List<Instruction>();
        while (Playing && _pausedAt == null && _next <= now + Ahead + Tiny)
        {
            if (_end == null && IsDue && CanHit(_beat) && now + Ahead < _due + Late) break; // how to end can still be told
            Beat(play);
        }
        return play;
    }

    bool IsDue => _next >= _due - Near;

    void Beat(List<Instruction> play)
    {
        var beats = _preset.Song.Beats;
        double stretch = Stretch();
        if ((_end ?? (IsDue ? LastHit : null)) is { } name && EndsHere())
        {
            if (name == LastHit && _quiet) name = QuietEnd; // the loud one would come out of nowhere
            play.Add(new StopSong(_next));
            play.Add(new PlayClip(_next, name, _preset.Clips[name], beats[_beat], stretch));
            if (!_again)
            {
                (Playing, _end, _due) = (false, null, null);
                return;
            }
            _next += _preset.Clips[name].Parts.Sum(p => p[1] - p[0]);
            (_beat, _since, _end, _again, _solvedFor) = (_preset.Song.BeatAt(_song.Verse), 0, null, false, double.NaN);
        }
        CheckTime();
        if (((_end != null || IsDue ? Out(_beat) : null) ?? Best(_beat, _since)) is { } cut)
        {
            _used[cut] = _next;
            (_beat, _since) = (_jumps[cut].To, 0);
            _solvedFor = double.NaN; // the same one again would be recognised
        }
        if (_again && _energy[_beat] < _song.Calm) (_end, _again) = (null, false); // calm by now, so it can just go on
        double length = _lengths[_beat] * stretch;
        play.Add(new PlayBar(_next, _beat / _preset.Song.BeatsPerBar + 1, new[] { beats[_beat], beats[_beat + 1] }, new[] { length }, ""));
        if ((_beat % _preset.Song.BeatsPerBar == 0 || _since == 0) && WantsQuiet() != _quiet)
        {
            _quiet = !_quiet;
            play.Add(new SetLayers(_next, new Dictionary<string, double> { [Band] = _quiet ? 0 : 1 }, 0));
        }
        _next += length;
        _beat++;
        _since = Math.Min(Apart, _since + 1);
    }

    QuietPart? Quiet(int beat) => _song.Quiet.FirstOrDefault(q => beat >= q.FromBeat && beat < q.ToBeat);

    bool WantsQuiet() => Quiet(_beat) is { } part
        && (Intensity < part.Below + (_quiet ? Margin : 0) || Intensity == _introWith && _next < _introUntil);

    bool EndsHere()
    {
        if (!CanHit(_beat)) return false;
        if (_due != null && !_again) return IsDue; // a restart doesn't wait for the end of the new run
        // The big peak has its own hit a moment later, which is worth the wait.
        return !(_end == BigEnding && _song.Hit - Position is > Near and < 8);
    }

    bool NoEnd(int beat) => beat >= _noEndFrom && beat < _noEndTo;

    /// <summary>The first way back out of the section without an ending.</summary>
    int? Out(int beat) => NoEnd(beat) ? _at[beat].Where(i => _jumps[i].To < _noEndFrom).Select(i => (int?)i).FirstOrDefault() : null;

    /// <summary>That section is only for when there is time to play it through before the end.</summary>
    void CheckTime()
    {
        double left = Math.Max(0, Math.Floor((_due - _next ?? double.MaxValue) / Check) * Check), end = _preset.Song.Beats[_noEndTo];
        int until = _noEndFrom;
        while (until < _noEndTo && end - _preset.Song.Beats[until] > left) until++;
        if (until != _tooLong) (_tooLong, _solvedFor) = (until, double.NaN);
    }

    /// <summary>Whether a last hit fits on a beat.</summary>
    bool CanHit(int beat)
    {
        var song = _preset.Song;
        if (beat % song.BeatsPerBar != 0 || NoEnd(beat)) return false;
        int bar = beat / song.BeatsPerBar;
        bool In(string name) => _preset.Sections[name] is var s && bar + 1 >= s.First && bar + 1 <= s.Last;
        return beat >= _last || _song.HitOn.Holds(null, new Moment(null, null, bar % song.BarsPerRound + 1, In), _ => 0) == true;
    }

    /// <summary>How long beats last from here on, so that one with a hit comes when the end is due.</summary>
    double Stretch()
    {
        if (_again || _due - _next is not (> Near and < ReadyIn and var left)) return 1;
        double time = 0;
        (double Off, double Stretch)? best = null;
        for (int beat = _beat, since = _since; time * (1 - Limit) < left + 8 && beat <= _last;)
        {
            if (time > 0 && CanHit(beat))
            {
                double stretch = left / time;
                if (Math.Abs(stretch - 1) <= Limit)
                {
                    // The hit of the big peak is the best one there is.
                    double off = beat == _preset.Song.BeatAt(_song.Hit) && Math.Abs(stretch - 1) <= ForHit ? -1 : Math.Abs(stretch - 1);
                    if (best == null || off < best.Value.Off) best = (off, stretch);
                }
                else if (stretch < 1) return best?.Stretch ?? 1 - Limit; // as little late as possible
            }
            if (beat == _last && Best(beat, since) == null) break;
            if (Best(beat, since) is { } cut) (beat, since) = (_jumps[cut].To, 0);
            time += _lengths[beat++];
            since = Math.Min(Apart, since + 1);
        }
        return best?.Stretch is { } change && Math.Abs(change - 1) * left > Near * 0.8 ? change : 1; // nobody hears so small a difference
    }

    /// <summary>The next cut if nothing changes, and in how many seconds it comes.</summary>
    public (Jump Jump, double In)? Next(double now)
    {
        if (!Playing || Ending) return null;
        double time = _next - now;
        for (int beat = _beat, since = _since; time < 60 && beat < _last + 1; beat++, since = Math.Min(Apart, since + 1))
        {
            if (Best(beat, since) is { } cut) return (_jumps[cut].Jump, time);
            time += _lengths[beat];
        }
        return null;
    }

    /// <summary>The energy from now on if nothing changes: in how many seconds, and how much.</summary>
    public List<(double In, double Energy)> Plan(double now, double seconds)
    {
        var plan = new List<(double, double)>();
        double time = _next - now;
        for (int beat = _beat, since = _since; Playing && !Ending && time < seconds && beat < _last;)
        {
            if (Best(beat, since) is { } cut) (beat, since) = (_jumps[cut].To, 0);
            plan.Add((time, _energy[beat]));
            time += _lengths[beat++];
            since = Math.Min(Apart, since + 1);
        }
        return plan;
    }

    int? Best(int beat, int since)
    {
        Solve();
        int? best = null;
        double least = Stay(beat, since);
        foreach (int i in Ways(beat, since))
            if (Cost(i) + Stay(_jumps[i].To, 0) is var cost && cost < least - Tiny) (best, least) = (i, cost);
        return best;
    }

    IEnumerable<int> Ways(int beat, int since) => since >= Apart || beat == _last ? _at[beat] : Enumerable.Empty<int>();

    double Cost(int i) => PerCut + (100 - _jumps[i].Jump.Rating) * PerPoint + (_next - _used[i] < AgainFor ? Again : 0);

    /// <summary>What it costs to play this beat and go on as well as possible.</summary>
    double Stay(int beat, int since) => beat >= _last ? 1e6
        : (Math.Abs(_energy[beat] - Intensity) / 100 + Stuck * _stuck[beat] + (NoEnd(beat) && beat < _tooLong ? TooLong : 0)) * _lengths[beat] + _fades[beat] * _value[beat + 1, Math.Min(Apart, since + 1)];

    void Solve()
    {
        if (_solvedFor == Intensity) return;
        _solvedFor = Intensity;
        if (_value.Length == 0) _value = new double[_last + 1, Apart + 1];
        for (int round = 0; round < 300; round++)
        {
            double change = 0;
            for (int beat = _last; beat >= 0; beat--)
                for (int since = Apart; since >= 0; since--)
                {
                    double value = Stay(beat, since);
                    foreach (int i in Ways(beat, since)) value = Math.Min(value, Cost(i) + Stay(_jumps[i].To, 0));
                    change = Math.Max(change, Math.Abs(value - _value[beat, since]));
                    _value[beat, since] = value;
                }
            if (change < 1e-3) return;
        }
    }
}