namespace SweatKVK.Music;

/// <summary>
/// Follows the wanted intensity through a song, beat by beat, without knowing anything about runs. When it knows the time of the
/// end, it looks for a way that gets to a bar line on which an ending fits just then.
/// </summary>
public sealed class Follower : IMusic
{
    const double Ahead = 0.25, Tiny = 1e-6;
    const double Late = 0.3;                 // how long an ending waits to hear how to end
    const double GoesOnFor = 8;              // seconds after an end in which a new start goes on with the song
    const double HitRings = 1;               // seconds of the last part of an ending that are always heard
    const double PeakWait = 8;               // seconds that the end of a new best can wait for the peak

    readonly Song _song;
    readonly SongMap _map;
    readonly WayFinder _ways;
    readonly int[] _turns, _restartTurns;    // when each place to start was used last
    readonly List<Instruction> _play = new();
    int _turn;
    int _heard = -1;                         // the last beat, as a node
    int _node, _from, _row, _lastJump;       // the second: the beat where it began or landed last
    double _next, _cutAt, _began;
    int _direction;                          // whether it got hotter or calmer with the last change, and when that was
    double _changedAt;
    double? _length;                         // of the run
    double? _due, _pausedAt, _leaveTrack;    // the last: until when it can stay on the track it started on
    EndingOn? _end;                          // the ending that was told
    bool _again;                             // starts again after it
    bool _silent;                            // what comes next comes after silence
    bool _soft;                              // and comes in slowly
    (int Node, double At, Ending Ending)? _last; // the last end, until the next start
    double? _stay;                           // what it stays at while nothing is wanted
    double _wanted;                          // what it goes for now

    /// <param name="random">Where chance comes from, which decides between ways that are about equally good.</param>
    public Follower(Song song, Random? random = null)
    {
        (_song, _map) = (song, new SongMap(song));
        _ways = new WayFinder(song, _map, random ?? new Random());
        (_turns, _restartTurns) = (new int[song.Starts.Count], new int[song.Restart?.Beats.Length ?? 0]);
    }

    public double? Wanted { get; set; }
    public bool Playing { get; private set; }
    /// <summary>Where the last beat was, or null before the first one.</summary>
    public Place? Heard => _heard < 0 ? null : _map.PlaceOf(_heard);

    public void Start(double now, double? length)
    {
        (_began, _length) = (now, length);
        if (Playing)
        {
            if (_end == null) return;
            // A new run while the end of the last one is still to come.
            _again = _song.Restart != null;
            _end = _again ? EndingOn.Restart : null;
            return;
        }
        (Playing, _end, _again, _next, _due, _pausedAt, _lastJump, _row, _cutAt, _soft) = (true, null, false, now, null, null, -1, 0, double.NegativeInfinity, true);
        _ways.Shuffle();
        if (_last is { } last)
        {
            _last = null;
            if (now - last.At < GoesOnFor && GoOn(now, last.Node, last.At, last.Ending)) return;
        }
        // Without one for so short a run, the one that needs the least.
        double least = _song.Starts.Min(s => s.MinRun ?? 0), most = Math.Max(length ?? 0, least);
        var start = _song.Starts[Turn(_turns, i => (_song.Starts[i].MinRun ?? 0) <= most)];
        _leaveTrack = now + start.Until;
        Begin(_map.Free(start.Beat, start.Track));
    }

    /// <summary>Right after an end the song goes on: where it was if it only rang out, and otherwise at a verse.</summary>
    bool GoOn(double now, int node, double at, Ending ending)
    {
        if (ending.Parts.Length == 0)
        {
            for (double until = Math.Min(now, at + ending.Ring); at < until - Tiny && _map.JumpOf(_map.First(node)) < 0; node = _map.Next(node)) at += _map.LengthOf(node);
            _next = Math.Max(now, at);
        }
        else if (_song.Restart != null)
        {
            _next = Math.Max(now, at + ending.Parts.SkipLast(1).Sum(p => p[1] - p[0]) + HitRings);
            node = _map.Landing(_song.Restart.Beats[Turn(_restartTurns, _ => true)], 0);
        }
        else return false;
        _leaveTrack = null;
        Begin(node);
        return true;
    }

    /// <summary>Of the places that fit, the one that wasn't used for the longest time.</summary>
    int Turn(int[] turns, Func<int, bool> fits)
    {
        int best = Enumerable.Range(0, turns.Length).Where(fits).MinBy(i => turns[i]);
        turns[best] = ++_turn;
        return best;
    }

    void Begin(int node) => (_node, _from, _silent, _heard, _stay, _direction) = (node, _map.BeatOf(node), true, node, null, 0);

    public void Lasts(double? length) => _length = length;

    public void EndAt(double? due) => _due = due;

    public void End(bool best)
    {
        if (!Playing) return;
        (_end, _again) = (best ? EndingOn.Best : EndingOn.End, false);
        if (_due - _next > 1) _due = null; // much earlier than planned
    }

    public void Restart()
    {
        if (!Playing) return;
        if (_song.Restart == null) _end = null; // it just plays on
        else if (_end != null || Heard!.Least >= _song.Restart.From) (_end, _again, _due) = (EndingOn.Restart, true, null);
    }

    public void Pause(double now) => _pausedAt ??= now;

    public void Resume(double now)
    {
        _next += now - _pausedAt ?? 0;
        _began += now - _pausedAt ?? 0;
        _leaveTrack += now - _pausedAt ?? 0;
        _pausedAt = null;
    }

    /// <returns>What to play next. The list is used again by the next call.</returns>
    public IReadOnlyList<Instruction> Feed(double now)
    {
        _play.Clear();
        if (_silent && _pausedAt == null) _next = Math.Max(_next, now); // nothing can start in the past, and the end counts on it
        while (Playing && _pausedAt == null && _next <= now + Ahead + Tiny)
        {
            if (_end == null && IsDue && _map.CanEnd(_node) && now + Ahead < _due + Late) break; // how to end can still be told
            Beat();
        }
        return _play;
    }

    bool IsDue => _next >= _due - SongMap.Early;

    void Beat()
    {
        Aim();
        if (_again && Heard!.Least < _song.Restart!.From) (_end, _again) = (null, false); // calm by now, so it can just go on
        if ((_end ?? (IsDue ? EndingOn.End : null)) is { } on && EndsHere())
        {
            End(on);
            if (!Playing) return;
        }
        int option = Choose(), node = _map.Target(option), beat = _map.BeatOf(node);
        double land = _song.LandAt(beat);
        Jump? jump = null;
        if (_map.JumpOf(option) is >= 0 and var taken)
        {
            jump = _map.Jumps[taken];
            (_row, _lastJump, _from) = (taken == _lastJump ? _row + 1 : 1, taken, beat);
            (_next, land) = (_next + jump.Shift, jump.LandAt);
            _cutAt = _next;
            _ways.Shuffle();
        }
        _ways.Play(beat, _next);
        double from = _song.Beats[beat], length = _map.LengthOf(node);
        if (_map.Direction(_map.FitOf(_heard), _map.FitOf(node)) is not 0 and var direction) (_direction, _changedAt) = (direction, _next);
        _heard = node;
        _play.Add(new PlayBeat(_next, from, _song.Beats[beat + 1], length, _map.Tracks[_map.TrackOf(node)], land, jump, Heard, _soft));
        _next += length;
        if (_silent) _next -= land - from; // it starts right there
        (_silent, _soft) = (false, false);
        _node = _map.Next(node);
    }

    void End(EndingOn on)
    {
        int beat = _map.BeatOf(_node);
        var ending = _song.Endings.Find(e => e.Fits(on, Heard!)) ?? _song.Endings.Find(e => e.Fits(EndingOn.End, Heard!))!;
        _play.Add(new StopSong(_next, _song.LeaveAt(beat)));
        _next += _song.LeaveAt(beat) - _song.Beats[beat];
        _play.Add(new PlayEnding(_next, ending));
        bool again = _again;
        (_end, _again) = (null, false);
        if (!again)
        {
            (Playing, _due, _last) = (false, null, (_node, _next, ending));
            return;
        }
        _next += ending.Parts.Length > 0 ? ending.Parts.Sum(p => p[1] - p[0]) : ending.Ring;
        _leaveTrack = null;
        Begin(_map.Landing(_song.Restart!.Beats[Turn(_restartTurns, _ => true)], 0));
        Aim();
    }

    /// <summary>Takes note of what is wanted now. Without anything it stays as intense as it is.</summary>
    void Aim()
    {
        if (Wanted != null) (_leaveTrack, _stay) = (null, null);
        else _stay ??= (Heard!.Least + Heard.Most) / 2;
        _wanted = Wanted ?? _stay!.Value;
        _map.Aim(_wanted, _map.FitOf(_heard), Costs.EndPart((_next - Began) / Length, _wanted));
    }

    int Choose()
    {
        if (_silent) return _map.First(_node);
        if (_end != null && (_due == null || _again) && _map.EndIn(_node) is > 0 and < double.PositiveInfinity) return _map.End(_node);
        if (_leaveTrack is { } until && _map.TrackOf(_node) != 0 && _map.BeatOf(_node) is var beat && beat % _song.BeatsPerBar == 0
            && _next + _song.Beats[Math.Min(beat + _song.BeatsPerBar, _song.Beats.Count - 1)] - _song.Beats[beat] > until + Tiny && _map.ToMain(_node) is >= 0 and var main)
        {
            (_leaveTrack, _stay) = (null, null);
            return main;
        }
        return _ways.Find(_node, _next, new(_map.FitOf(_heard), _from, _cutAt, _lastJump, _row, _direction, _changedAt), _wanted, _again ? null : _due, Began, Length); // a restart doesn't wait for the end of the new run
    }

    double Length => _length ?? Costs.UsualRun;
    double Began => _length != null && _due - _length is { } began ? began : _began;

    bool EndsHere()
    {
        if (!_map.CanEnd(_node)) return false;
        if (_due != null && !_again) return IsDue; // a restart doesn't wait for the end of the new run
        // The peak has its own hit a moment later, which is worth the wait.
        int beat = _map.BeatOf(_node), peak = _song.PeakOf(beat);
        return !(_end == EndingOn.Best && peak >= 0 && _song.Beats[peak] - _song.Beats[beat] is > SongMap.Early and < PeakWait);
    }
}