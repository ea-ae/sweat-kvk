namespace SweatKVK.Music;

/// <summary>A way through the song: the jumps in it, and its seconds at the usual tempo.</summary>
public record Way(IReadOnlyList<Jump> Jumps, double Seconds)
{
    const int MostJumps = 4;

    /// <summary>That of the worst jump in it.</summary>
    public double Rating => Jumps.Select(j => j.Rating).DefaultIfEmpty(100).Min();

    /// <summary>Every way from a beat to one of the ends that takes at most so many seconds.</summary>
    public static IEnumerable<Way> All(Song song, IReadOnlyList<Jump> jumps, int from, IReadOnlyList<int> ends, double most)
    {
        var starts = new List<(Jump[] Jumps, int Beat, double Seconds)> { (Array.Empty<Jump>(), from, 0) };
        for (int count = 0; ; count++)
        {
            foreach (var start in starts)
                foreach (int end in ends.Where(e => e >= start.Beat))
                    if (start.Seconds + song.Beats[end] - song.Beats[start.Beat] is var seconds && seconds <= most) yield return new Way(start.Jumps, seconds);
            if (count == MostJumps) yield break;
            starts = starts.SelectMany(s => jumps.Where(j => j.FromBeat >= s.Beat)
                .Select(j => (Jumps: s.Jumps.Append(j).ToArray(), Beat: j.ToBeat, Seconds: s.Seconds + song.Beats[j.FromBeat] - song.Beats[s.Beat]))).Where(s => s.Seconds <= most).ToList();
        }
    }

    /// <summary>The shortest way from a beat to any of the beats from first to last, or null if there is none.</summary>
    public static Way? Soonest(Song song, IReadOnlyList<Jump> jumps, int from, int first, int last)
    {
        Way? Best(int beat, Func<Jump, Way?> after)
        {
            var best = beat <= last ? new Way(Array.Empty<Jump>(), song.Beats[Math.Max(first, beat)] - song.Beats[beat]) : null;
            foreach (var jump in jumps.Where(j => j.FromBeat >= beat))
                if (after(jump) is { } rest && rest.Seconds + song.Beats[jump.FromBeat] - song.Beats[beat] is var seconds && !(seconds >= best?.Seconds))
                    best = new Way(rest.Jumps.Prepend(jump).ToArray(), seconds);
            return best;
        }
        // What is best after each jump: with none more, then with one more, and so on.
        var best = jumps.ToDictionary(j => j, j => Best(j.ToBeat, _ => null));
        for (int i = 1; i < MostJumps; i++)
        {
            var before = best;
            best = jumps.ToDictionary(j => j, j => Best(j.ToBeat, next => before[next]));
        }
        return Best(from, jump => best[jump]);
    }
}