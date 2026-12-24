namespace SweatKVK.Music;

/// <summary>
/// The places of a song and what can come after each. A node is a beat on a track, and right after a jump also how many beats
/// ago that was, as it takes some until the next. On each node there are options: play it, play the same beat on another track, or
/// jump. Everything is kept in arrays that are made once, as this runs while a game does.
/// </summary>
sealed class SongMap
{
    const double ToEnd = 4;            // seconds that a jump has to save on the way to an ending
    /// <summary>Seconds that an ending may come too early.</summary>
    public const double Early = 0.12;
    const int Work = 150_000;          // nodes to look at in one go at most. What is left has to wait for the next beat
    const double Exact = 0.005;        // costs that don't matter
    const double Noticeable = 0.05, NoticeablePart = 0.1; // by how much a cost has to change to be worth working all out again
    const double Tiny = 1e-6;

    readonly Song _song;
    readonly int _tracks, _apart, _last;
    readonly int[] _landing;           // of each beat: which place to land it is, or -1
    // Of each node
    readonly int[] _beat, _track, _fit, _next, _first; // the third: which of the ranges below it fits
    readonly Place[] _place;
    readonly double[] _calmest;        // where the song has to be left: how hot the calmest place is that it can go to, and NaN elsewhere
    readonly double[] _length, _fade;
    readonly double[] _ahead;          // what it costs to go on from there forever, without repetition
    readonly double[] _toEnd, _endIn;
    readonly int[] _order;             // from the last beat to the first
    // Of each option
    readonly int[] _target, _jump;
    readonly bool[] _enters;           // whether it leads into the part for the end

    readonly double[] _waits, _cuts;   // how many seconds each jump has to save, and what it costs now
    double _wait;                      // what a second costs at the place that is heard now
    readonly (double Least, double Most)[] _ranges; // of intensity, all that there are in the song, from calm to hot
    readonly double[] _off, _offThen;  // what a second in each of them costs, now and when it was worked out
    double _endPart;                   // what it costs to get into the part for the end
    double _most, _mostThen;           // the hottest that it may go to
    bool _done;                        // whether that was worked out to the end

    public SongMap(Song song)
    {
        (_song, _apart, _last) = (song, song.Limits.BeatsBetweenJumps, song.LeaveBeat);
        Tracks = song.Alternatives.Select(a => a.Track).Distinct().Prepend(Song.Main).ToArray();
        _tracks = Tracks.Length;
        Jumps = song.Jumps.Where(j => j.FromBeat <= _last && j.ToBeat < _last).DistinctBy(j => (j.FromBeat, j.ToBeat)).ToArray();
        (_waits, _cuts) = (Jumps.Select(j => Costs.Wait(j.Rating)).ToArray(), new double[Jumps.Length]);
        _ranges = song.Parts.Concat<Place>(song.Alternatives).Select(p => (p.Least, p.Most)).Distinct().Order().ToArray();
        (_off, _offThen) = (new double[_ranges.Length], new double[_ranges.Length]);
        _landing = new int[_last + 1];
        Array.Fill(_landing, -1);
        int landings = 0;
        foreach (int beat in Jumps.Select(j => j.ToBeat).Concat(song.Restart?.Beats ?? Array.Empty<int>()).Distinct()) _landing[beat] = landings++;

        int count = (_last + 1 + landings * _apart) * _tracks;
        (_beat, _track, _fit, _next, _first, _place, _calmest) = (new int[count], new int[count], new int[count], new int[count], new int[count + 1], new Place[count], new double[count]);
        Array.Fill(_calmest, double.NaN);
        (_length, _fade, _ahead, _toEnd, _endIn) = (new double[count], new double[count], new double[count], new double[count], new double[count]);

        var places = new Place?[_last + 1, _tracks]; // null where the track has nothing
        for (int beat = 0; beat <= _last; beat++) places[beat, 0] = song.PartAt(beat);
        foreach (var part in song.Alternatives)
            for (int beat = part.FromBeat; beat < Math.Min(part.ToBeat, _last); beat++) places[beat, Array.IndexOf(Tracks, part.Track)] = part;

        var from = Enumerable.Range(0, Jumps.Length).ToLookup(j => Jumps[j].FromBeat);
        var (targets, jumps, enters, all) = (new List<int>(), new List<int>(), new List<bool>(), new List<int>());
        void Add(int node, int beat, int track, int since, int land)
        {
            _first[node] = targets.Count;
            if (beat > _last || places[beat, track] is not { } place) return;
            all.Add(node);
            (_beat[node], _track[node], _place[node], _fit[node]) = (beat, track, place, Array.BinarySearch(_ranges, (place.Least, place.Most)));
            bool begins = song.PeakOf(beat) >= 0 && !(beat > 0 && song.PeakOf(beat - 1) >= 0);
            if (beat < _last)
            {
                _length[node] = song.Beats[beat + 1] - song.Beats[beat];
                _fade[node] = Math.Exp(-_length[node] / Costs.Foresight);
                _next[node] = NodeAt(beat + 1, places[beat + 1, track] != null ? track : 0, since + 1, land);
                Option(node, -1, begins);
                if (beat % song.BeatsPerBar == 0)
                    for (int other = 0; other < _tracks; other++)
                        if (other != track && places[beat, other] != null) Option(NodeAt(beat, other, since, land), -1, begins);
            }
            if (since < _apart && beat < _last) return;
            double calmest = double.PositiveInfinity;
            foreach (int jump in from[beat])
                for (int other = 0; other < _tracks; other++)
                {
                    int to = Jumps[jump].ToBeat;
                    if (places[to, other] is not { } there) continue;
                    Option(Landing(to, other), jump, song.PeakOf(to) >= 0 && song.PeakOf(beat) < 0);
                    calmest = Math.Min(calmest, there.Least);
                }
            if (beat == _last) _calmest[node] = calmest;
        }
        void Option(int target, int jump, bool enter)
        {
            targets.Add(target);
            jumps.Add(jump);
            enters.Add(enter);
        }
        for (int beat = 0; beat <= _last; beat++)
            for (int track = 0; track < _tracks; track++) Add(NodeAt(beat, track, _apart, 0), beat, track, _apart, 0);
        for (int landing = 0; landing < landings; landing++)
            for (int since = 0, land = Array.IndexOf(_landing, landing); since < _apart; since++)
                for (int track = 0; track < _tracks; track++) Add(NodeAt(land + since, track, since, land), land + since, track, since, land);
        _first[count] = targets.Count;
        (_target, _jump, _enters) = (targets.ToArray(), jumps.ToArray(), enters.ToArray());
        _order = all.OrderByDescending(n => _beat[n]).ToArray();
        FindEnds();
    }

    public string[] Tracks { get; }
    public Jump[] Jumps { get; }
    public int Nodes => _beat.Length;

    int NodeAt(int beat, int track, int since, int land) =>
        (since >= _apart ? beat : _last + 1 + _landing[land] * _apart + since) * _tracks + track;

    /// <summary>A beat to start on, from where the next jump can come any time.</summary>
    public int Free(int beat, string track) => NodeAt(beat, Array.IndexOf(Tracks, track), _apart, 0);
    /// <summary>A beat right after a cut.</summary>
    public int Landing(int beat, int track) => NodeAt(beat, track, 0, beat);

    public int BeatOf(int node) => _beat[node];
    public int TrackOf(int node) => _track[node];
    public Place PlaceOf(int node) => _place[node];
    /// <summary>A number that is the same for all places that fit the same intensities.</summary>
    public int FitOf(int node) => _fit[node];
    /// <summary>1 if it gets hotter from one fit to the other, -1 if it gets calmer, and 0 if neither.</summary>
    public int Direction(int from, int to) => _ranges[to].Least.CompareTo(_ranges[from].Least);
    public double LengthOf(int node) => _length[node];
    public double FadeOf(int node) => _fade[node];
    public int Next(int node) => _next[node];
    /// <summary>The first option, which is to play on, except where the song has to be left. The options of the next node come after the last one.</summary>
    public int First(int node) => _first[node];
    public int Target(int option) => _target[option];
    /// <returns>-1 if the song goes on without one.</returns>
    public int JumpOf(int option) => _jump[option];

    /// <summary>The option that plays a node on the main track, or -1.</summary>
    public int ToMain(int node)
    {
        for (int o = _first[node]; o < _first[node + 1]; o++) if (_jump[o] < 0 && _track[_target[o]] == 0) return o;
        return -1;
    }

    // ---- What is allowed, and what it costs

    /// <summary>What is never done, whatever it would save: a cut to a place that is too hot, unless the one heard before is hotter still or the song can't go on in any other way.</summary>
    /// <param name="heard">What the place heard before fits.</param>
    public bool MayTake(int option, int node, int heard)
    {
        int target = _target[option];
        double hot = _ranges[_fit[target]].Least;
        return target == node || hot <= _most || hot < _ranges[heard].Least || hot == _calmest[node];
    }

    /// <summary>Whether an option leads into the part for the end.</summary>
    public bool Enters(int option) => _enters[option];
    /// <summary>Whether it is the peak of the part for the end.</summary>
    public bool IsPeak(int node) => _song.PeakOf(_beat[node]) == _beat[node];

    /// <summary>Whether playing on from one node to the next gets too hot.</summary>
    public bool Rises(int fit, int next) => _ranges[_fit[next]].Least is var hot && hot > _ranges[fit].Least && hot > _most;

    /// <summary>What an option costs, without the way to it.</summary>
    public double CostOf(int option, int node) =>
        (_jump[option] is >= 0 and var jump ? _cuts[jump] : _target[option] != node ? Costs.Switch : 0) + _off[_fit[_target[option]]] * _length[_target[option]];

    /// <summary>What it costs to go on forever after a node was played, without repetition.</summary>
    public double After(int node) => Rises(_fit[node], _next[node]) ? Least(_next[node], Costs.Rise, _off) : _ahead[_next[node]];

    /// <param name="rise">What it costs to play on right here.</param>
    double Least(int node, double rise, double[] off)
    {
        double least = double.MaxValue;
        int first = _first[node], end = _first[node + 1];
        for (int o = first; o < end; o++)
        {
            if (end - first > 1 && !MayTake(o, node, _fit[node])) continue;
            int target = _target[o], jump = _jump[o], next = _next[target];
            double cost = off[_fit[target]] * _length[target] + (jump >= 0 ? _cuts[jump] : target != node ? Costs.Switch : rise) + (_enters[o] ? _endPart : 0);
            least = Math.Min(least, cost + _fade[target] * (Rises(_fit[target], next) ? Least(next, Costs.Rise, off) : _ahead[next]));
        }
        return least;
    }

    /// <summary>What is wanted from now on. Call it on each beat, as it may take more than one of them to work all of it out.</summary>
    /// <param name="heard">What the place that is heard now fits.</param>
    /// <param name="endPart">What it costs now to get into the part for the end.</param>
    public void Aim(double wanted, int heard, double endPart)
    {
        _most = double.NegativeInfinity;
        foreach (var (least, _) in _ranges) if (least <= wanted) _most = least; // from calm to hot
        bool changed = _most != _mostThen;
        for (int i = 0; i < _off.Length; i++)
        {
            var (least, most) = _ranges[i];
            _off[i] = Costs.Off(Math.Max(0, Math.Max(least - wanted, most < 100 ? wanted - most : 0)));
            changed |= Math.Abs(_off[i] - _offThen[i]) > Math.Max(Noticeable, NoticeablePart * _offThen[i]);
        }
        double wait = Math.Max(1, _off[heard]);
        if (changed || Math.Abs(wait - _wait) > NoticeablePart * _wait || Math.Abs(endPart - _endPart) > Math.Max(Noticeable, NoticeablePart * _endPart))
        {
            (_mostThen, _wait, _endPart, _done) = (_most, wait, endPart, false);
            for (int j = 0; j < _cuts.Length; j++) _cuts[j] = Costs.PerCut + _waits[j] * wait;
            _off.CopyTo(_offThen, 0);
        }
        // Starts from the last answer, which is close.
        for (int work = 0; !_done && work < Work; work += _order.Length)
        {
            double change = 0;
            foreach (int node in _order)
            {
                double least = Least(node, 0, _offThen);
                change = Math.Max(change, Math.Abs(least - _ahead[node]));
                _ahead[node] = least;
            }
            _done = change < Exact;
        }
    }

    // ---- To a bar line on which an ending fits

    double EndCost(int option)
    {
        int target = _target[option], jump = _jump[option];
        return (jump >= 0 ? ToEnd + 0.05 * (100 - Jumps[jump].Rating) : 0) + _length[target] + _toEnd[_next[target]];
    }

    void FindEnds()
    {
        Array.Fill(_toEnd, double.PositiveInfinity);
        Array.Fill(_endIn, double.PositiveInfinity);
        foreach (int node in _order) if (_song.EndsAt(_beat[node])) _toEnd[node] = _endIn[node] = 0;
        for (bool changed = true; changed;)
        {
            changed = false;
            foreach (int node in _order)
            {
                if (_endIn[node] == 0) continue;
                int best = End(node);
                double cost = EndCost(best);
                if (!(cost < _toEnd[node] - Tiny)) continue;
                (_toEnd[node], changed) = (cost, true);
                _endIn[node] = _length[_target[best]] + _endIn[_next[_target[best]]];
            }
        }
    }

    /// <summary>Whether an ending fits on a node. If none can be reached from there, any bar line has to do.</summary>
    public bool CanEnd(int node) => _endIn[node] == 0 || _beat[node] % _song.BeatsPerBar == 0 && double.IsPositiveInfinity(_endIn[node]);

    /// <summary>Seconds until an ending fits, 0 if it does here, or infinite if it never will.</summary>
    public double EndIn(int node) => _endIn[node];

    /// <summary>The option that gets to an ending soonest.</summary>
    public int End(int node)
    {
        int best = _first[node];
        for (int o = best + 1; o < _first[node + 1]; o++) if (EndCost(o) < EndCost(best) - Tiny) best = o;
        return best;
    }
}
