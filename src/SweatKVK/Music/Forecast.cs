namespace SweatKVK.Music;

/// <summary>A finished run: its score, and when each kill came, in seconds from the start.</summary>
public record PastRun(string Stamp, double Score, double[] Kills);

/// <summary>
/// Where a run is heading: the usual result, how the average pace usually moves on the way there, and how far off it still
/// is at each second. Early on the usual result counts for most, later the pace does. All in % of the best.
/// </summary>
public class Forecast
{
    public const double JudgeFrom = 3;  // seconds before which the pace means nothing
    public const double Recent = 8;     // seconds that count as recent
    /// <summary>Fewer runs than this say too little, so the general numbers stand in.</summary>
    public const int Enough = 15;
    /// <summary>Runs with fewer kills don't show the pace: tracking scenarios, whose score comes from hits.</summary>
    public const int EnoughKills = 15;

    // The general numbers, for any player and scenario
    const double GeneralUsual = 87, GeneralSpread = 7, Jumpiness = 30;

    const int ForResult = 30, ForShape = 100; // how many of the latest runs count
    const double LeastSpread = 2, LeastError = 0.004;
    /// <summary>The next result is this much further from the usual one than the last ones were, as players get better and have good days.</summary>
    const double NextSpread = 1.1;

    readonly double[] _shape, _error; // at each second from JudgeFrom to the end

    /// <summary>The usual result, and how much results vary.</summary>
    public double Usual { get; } = GeneralUsual;
    public double Spread { get; } = GeneralSpread;
    /// <summary>How much the pace of 8 seconds alone varies.</summary>
    public double RecentSpread { get; }

    /// <summary>From the general numbers.</summary>
    public Forecast(double length = 60)
    {
        int seconds = Math.Max(1, (int)(length - JudgeFrom) + 1);
        // A pace that is steady apart from luck, which evens out until the end.
        double Error(double t) => Math.Max(LeastError * Usual, Jumpiness * Math.Sqrt(Math.Max(0, 1 / t - 1 / length)));
        _shape = Enumerable.Repeat(1.0, seconds).ToArray();
        _error = Enumerable.Range(0, seconds).Select(i => Error(JudgeFrom + i)).ToArray();
        RecentSpread = Error(Recent);
    }

    /// <summary>From the player's earlier runs of the scenario, if there are enough.</summary>
    /// <param name="past">Oldest first.</param>
    /// <param name="best">The best SPM among them.</param>
    public Forecast(IReadOnlyList<PastRun> past, double best, double length = 60) : this(length)
    {
        if (past.Count < Enough) return;
        var results = past.TakeLast(ForResult).Select(r => 100 * r.Score * 60 / length / best).ToList();
        Usual = results.Average();
        Spread = Math.Max(LeastSpread, Deviation(results));

        var kills = past.Where(r => r.Kills.Length >= EnoughKills).TakeLast(ForShape).Select(r => r.Kills).ToList();
        if (kills.Count < Enough) return;
        for (int i = 0; i < _shape.Length; i++)
        {
            double t = JudgeFrom + i;
            var paces = kills.Select(k => (double)CountUntil(k, t) / k.Length * length / t).Order().ToList(); // 1 is the pace of the whole run
            double middle = _shape[i] = (paces[(paces.Count - 1) / 2] + paces[paces.Count / 2]) / 2;
            _error[i] = Usual * Math.Max(LeastError, Math.Sqrt(paces.Average(p => (p - middle) * (p - middle))));
        }
        RecentSpread = Usual * Deviation(kills.Select(k => (double)(CountUntil(k, length / 2) - CountUntil(k, length / 2 - Recent)) / k.Length * length / Recent).ToList());
    }

    public static int CountUntil(double[] kills, double time)
    {
        int at = Array.BinarySearch(kills, time);
        if (at < 0) return ~at;
        while (at < kills.Length && kills[at] <= time) at++;
        return at;
    }

    /// <summary>The expected result, and how far off that may be.</summary>
    public (double Result, double Error) At(double pace, double time)
    {
        double seen = pace / Math.Max(LeastError, Between(_shape, time)), error = Between(_error, time);
        double weight = 1 / (error * error), usual = 1 / (Spread * Spread * NextSpread * NextSpread);
        return ((seen * weight + Usual * usual) / (weight + usual), 1 / Math.Sqrt(weight + usual));
    }

    static double Between(double[] perSecond, double time)
    {
        double at = Math.Clamp(time - JudgeFrom, 0, perSecond.Length - 1);
        int i = (int)at;
        return i + 1 >= perSecond.Length ? perSecond[^1] : perSecond[i] + (perSecond[i + 1] - perSecond[i]) * (at - i);
    }

    static double Deviation(IReadOnlyCollection<double> values)
    {
        double mean = values.Average();
        return Math.Sqrt(values.Average(v => (v - mean) * (v - mean)));
    }
}
