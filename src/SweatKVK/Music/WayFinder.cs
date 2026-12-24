namespace SweatKVK.Music;

/// <summary>
/// Remembers what was heard, and tries out many ways through the next seconds of a song at once to find the one that costs the
/// least. What comes after those seconds is an estimate of <see cref="SongMap"/>, which knows nothing about repetition.
/// </summary>
sealed class WayFinder
{
    const double Look = 40, LookToEnd = 60; // seconds, and how long before the end it starts to look for a way to it
    const double Overtime = 15;             // seconds after the end that an ending may still take
    const double Same = 4;                  // seconds after which a cut still leads into the clip just heard
    const double Moment = 0.05;             // seconds that make no difference to the end
    const int Width = 300;                  // ways to keep on each beat
    const int Room = 4096;                  // a power of 2, for the ways of one beat before the worse ones are dropped
    const int Stretches = 1 << 15;
    const int Heard = 3;                    // how many times of each beat are remembered

    /// <summary>What the first cut of a way does: there is none yet, it leads back into the clip just heard, or somewhere else.</summary>
    enum Kind { None, Same, Other }

    struct Way
    {
        public int Node, First, Row, Jump, Fit;
        public Kind Kind;
        public int From, Earlier;           // the beat where it began or landed last, and the stretch before that
        public double FromAt, CutAt, PeakAt;
        public int Direction;               // of the last change, see SongMap.Direction
        public double ChangedAt;
        public double Time, Cost, Fade, Total;
    }

    readonly Song _song;
    readonly SongMap _map;
    readonly Random _random;
    readonly double[] _heard;               // the last times of each beat, the latest one first
    readonly double[] _chance;              // what chance adds to each jump, until the next one is taken
    readonly int[] _soon;                   // of each beat: the last one that still counts as the same place
    readonly (int From, int To, double At, int Earlier)[] _stretches = new (int, int, double, int)[Stretches]; // what ways have played
    int _stretchCount;
    double _start, _length, _wanted, _peakAt = double.NegativeInfinity;

    Way[] _now = new Way[Room], _new = new Way[Room];
    int _count;
    readonly long[] _keys = new long[Room * 2]; // to find ways that are at the same place
    readonly int[] _slots = new int[Room * 2], _used = new int[Room * 2];
    int _usedCount;
    readonly double[] _totals = new double[Room];
    readonly (double Total, int First)[] _best = new (double, int)[3]; // of each kind

    public WayFinder(Song song, SongMap map, Random random)
    {
        (_song, _map, _random) = (song, map, random);
        _heard = new double[song.Beats.Count * Heard];
        Array.Fill(_heard, double.NegativeInfinity);
        _chance = new double[map.Jumps.Length];
        _soon = new int[song.Beats.Count];
        for (int beat = 0, last = 0; beat < _soon.Length; beat++)
        {
            while (last + 1 < _soon.Length && song.Beats[last + 1] - song.Beats[beat] < Same) last++;
            _soon[beat] = last;
        }
        Shuffle();
    }

    /// <summary>Lets chance decide anew.</summary>
    public void Shuffle()
    {
        for (int i = 0; i < _chance.Length; i++) _chance[i] = _random.NextDouble() * Costs.Chance;
    }

    /// <summary>Remembers that a beat is played.</summary>
    public void Play(int beat, double at)
    {
        if (_song.PeakOf(beat) == beat) _peakAt = at;
        for (int i = Heard - 1; i > 0; i--) _heard[beat * Heard + i] = _heard[beat * Heard + i - 1];
        _heard[beat * Heard] = at;
    }

    /// <summary>What has been played so far.</summary>
    /// <param name="Fit">What the place heard last fits, see <see cref="SongMap.FitOf"/>.</param>
    /// <param name="From">The beat where the song began or landed last.</param>
    /// <param name="CutAt">When the last cut was.</param>
    /// <param name="Jump">The last jump, and how many times in a row it was taken.</param>
    /// <param name="Direction">Whether it got hotter or calmer with the last change, see <see cref="SongMap.Direction"/>, and when that was.</param>
    public record struct Past(int Fit, int From, double CutAt, int Jump, int Row, int Direction, double ChangedAt);

    /// <summary>The option to take on a node.</summary>
    /// <param name="due">When the end is, or null if that isn't known.</param>
    /// <param name="wanted">The wanted intensity.</param>
    /// <param name="start">When the run has started, and how long it is.</param>
    public int Find(int node, double now, Past past, double wanted, double? due, double start, double length)
    {
        int first = _map.First(node), only = first, open = 0;
        for (int o = first; o < _map.First(node + 1); o++) if (_map.MayTake(o, node, past.Fit)) (only, open) = (o, open + 1);
        if (open <= 1) return only;
        var here = new Way
        {
            Node = node, First = -1, Row = past.Row, Jump = past.Jump, Fit = past.Fit, From = _map.BeatOf(node), Earlier = -1, FromAt = now, CutAt = past.CutAt, PeakAt = _peakAt, Time = now, Fade = 1,
            Direction = past.Direction, ChangedAt = past.ChangedAt,
        };
        (_wanted, _start, _length) = (wanted, start, length);
        var best = Search(here, past.From, due);
        if (best != Kind.Same) return _best[(int)best].First;
        // Never the same clip twice in a row, if there is something else that would be about as good if nothing had been heard yet.
        Search(here, past.From, due, memory: false);
        double others = Math.Min(_best[(int)Kind.None].Total, _best[(int)Kind.Other].Total);
        best = Search(here, past.From, due, same: !(others <= _best[(int)Kind.Same].Total + Costs.Equal));
        return _best[(int)best].First;
    }

    double At(int option, double time) => _map.JumpOf(option) is >= 0 and var jump ? time + _map.Jumps[jump].Shift : time;

    /// <summary>Whether a cut leads back into the clip just heard: to a place in it, or to one from which it gets there in a moment.</summary>
    bool IsSame(int from, int leave, int land) => land < leave && _soon[land] >= from;

    /// <summary>Fills <see cref="_best"/>.</summary>
    /// <param name="from">Where the clip just heard began.</param>
    /// <param name="memory">Whether repetition and chance count.</param>
    /// <param name="same">Whether the first cut may lead back into the clip just heard.</param>
    /// <returns>The best kind.</returns>
    Kind Search(in Way here, int from, double? due, bool memory = true, bool same = true)
    {
        Array.Fill(_best, (double.PositiveInfinity, _map.First(here.Node)));
        if (due - here.Time > LookToEnd) due = null;
        double until = due + Overtime ?? here.Time + Look;
        (_now[0], _stretchCount) = (here, 0);
        for (int count = 1; count > 0;)
        {
            _count = 0;
            for (int i = 0; i < count; i++)
            {
                ref var way = ref _now[i];
                int node = way.Node, beat = _map.BeatOf(node), end = _map.First(node + 1), stretch = -1;
                for (int o = _map.First(node); o < end; o++)
                {
                    double at = At(o, way.Time);
                    if (!_map.MayTake(o, node, way.Fit)) continue;
                    int jump = _map.JumpOf(o), target = _map.Target(o), place = _map.BeatOf(target), next = _map.Next(target);
                    double length = _map.LengthOf(target), cost = _map.CostOf(o, node);
                    if (_map.Enters(o)) cost += Costs.EndPart((at - _start) / _length, _wanted);
                    var to = way;
                    if (jump >= 0)
                    {
                        if (to.Kind == Kind.None) to.Kind = IsSame(from, beat, place) ? Kind.Same : Kind.Other;
                        if (to.Kind == Kind.Same && !same) continue;
                        to.Row = jump == way.Jump ? way.Row + 1 : 1;
                        if (to.Row > _map.Jumps[jump].Most) cost += Costs.TooOften;
                        cost += Costs.Pair(at - way.CutAt);
                        if (memory) cost += _chance[jump];
                        if (stretch < 0) stretch = Remember(way, beat);
                        (to.Jump, to.From, to.FromAt, to.Earlier, to.CutAt) = (jump, place, at, stretch, at);
                    }
                    else if (target == node && _map.Rises(way.Fit, node)) cost += Costs.Rise;
                    if (memory) cost += length * Repetition(to, place, at);
                    if (_map.Direction(way.Fit, _map.FitOf(target)) is not 0 and var direction)
                    {
                        if (direction == -way.Direction) cost += Costs.TurnBack(at - way.ChangedAt);
                        (to.Direction, to.ChangedAt) = (direction, at);
                    }

                    (to.Node, to.Fit, to.Time) = (next, _map.FitOf(target), at + length);
                    if (to.First < 0) to.First = o;
                    to.Cost += to.Fade * cost;
                    to.Fade *= _map.FadeOf(target);
                    if (_map.IsPeak(next))
                    {
                        to.Cost -= to.Fade * Costs.Peak(to.Time - _start - _length, to.Time - to.PeakAt);
                        to.PeakAt = to.Time;
                    }
                    if (due is { } then && to.Time >= then - SongMap.Early && _map.CanEnd(next))
                    {
                        Finish(to, to.Fade * Costs.Late(Math.Max(0, to.Time - then)));
                        continue;
                    }
                    double after = _map.After(target);
                    if (to.Time >= until) Finish(to, to.Fade * (due != null ? Costs.Late(Overtime) : after));
                    else
                    {
                        to.Total = to.Cost + to.Fade * after;
                        Add(to, due != null);
                    }
                }
            }
            for (int i = 0; i < _usedCount; i++) _keys[_used[i]] = 0;
            _usedCount = 0;
            if (_count > Width) Narrow();
            (_now, _new, count) = (_new, _now, _count);
        }
        int best = 0;
        for (int i = 1; i < _best.Length; i++) if (_best[i].Total < _best[best].Total) best = i;
        return (Kind)best;
    }

    void Finish(in Way way, double rest)
    {
        ref var best = ref _best[(int)way.Kind];
        if (way.Cost + rest is var total && total < best.Total) best = (total, way.First);
    }

    /// <summary>What a second at a place costs because it was heard before, or will have been on this way.</summary>
    double Repetition(in Way way, int beat, double at)
    {
        int times = 0;
        for (int i = 0; i < Heard && at - _heard[beat * Heard + i] < Costs.Lately; i++) times++;
        for (int s = way.Earlier; s >= 0; s = _stretches[s].Earlier)
        {
            ref var stretch = ref _stretches[s];
            if (beat >= stretch.From && beat < stretch.To && at - stretch.At - (_song.Beats[beat] - _song.Beats[stretch.From]) < Costs.Lately) times++;
        }
        return times > 0 ? Costs.Again(times) : Costs.Before(at - _heard[beat * Heard]);
    }

    /// <summary>Notes what a way has played up to a cut.</summary>
    int Remember(in Way way, int to)
    {
        if (_stretchCount == Stretches || to <= way.From) return way.Earlier;
        _stretches[_stretchCount] = (way.From, to, way.FromAt, way.Earlier);
        return _stretchCount++;
    }

    /// <summary>Of several ways to the same place only the best one is of use. If the end is near, when it gets there matters too.</summary>
    void Add(in Way way, bool timed)
    {
        long key = ((long)way.Node * 3 + (int)way.Kind << 20) + (timed ? (long)(way.Time / Moment) & 0xFFFFF : 0) + 1;
        int slot = (int)((ulong)key * 0x9E3779B97F4A7C15 >> 40) & (_keys.Length - 1);
        for (; _keys[slot] != 0; slot = slot + 1 & _keys.Length - 1)
        {
            if (_keys[slot] != key) continue;
            if (way.Total < _new[_slots[slot]].Total) _new[_slots[slot]] = way;
            return;
        }
        if (_count == Room) return;
        (_keys[slot], _slots[slot], _used[_usedCount++]) = (key, _count, slot);
        _new[_count++] = way;
    }

    /// <summary>Drops the worse ways.</summary>
    void Narrow()
    {
        for (int i = 0; i < _count; i++) _totals[i] = _new[i].Total;
        Array.Sort(_totals, 0, _count);
        double most = _totals[Width - 1];
        int kept = 0;
        for (int i = 0; i < _count && kept < Width; i++) if (_new[i].Total <= most) _new[kept++] = _new[i];
        _count = kept;
    }
}
