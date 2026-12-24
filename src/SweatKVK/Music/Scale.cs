namespace SweatKVK.Music;

/// <summary>
/// How intense an SPM is, from 0 to 150. The best is always the same number, and how much each percent below or above it
/// counts is up to the player's own runs of this scenario: a typical one is a fixed number too, and they shape what is between.
/// </summary>
/// <param name="Gap">How far a typical run is below the best, in % of the best.</param>
public record Scale(double Best, double Gap)
{
    /// <summary>Turned off, a typical run counts as <see cref="FixedGap"/> below the best in every scenario.</summary>
    public static bool ByOwnRuns { get; } = true;

    /// <summary>What the best counts as, in every scenario. The hottest bucket of a song should begin there.</summary>
    public const double AtBest = 95;
    const double AtTypical = 40, Most = 150;
    const double FixedGap = 7;
    const int Recent = 30;             // runs that count
    const int FewestRuns = 5;          // with fewer, only the assumed ones count
    const double AssumedRuns = 5;      // so that the first few don't decide everything. Around the typical run, or while that isn't known, with one in ten as good as the best
    const double AssumedSpread = 0.07; // of the SPM, what is usual in a scenario
    const double Narrow = 0.9;         // how wide the hill of one run is, by Silverman's rule
    static readonly double PerOdds = 35 / Math.Log(9); // below a typical run
    const double LeastOdds = 1;        // between a typical run and the best, for when all runs were about the same

    double[]? _runs;                   // logarithms, as a run can be 10 % better or worse, not 100 SPM
    double _width, _assumed, _atBest;

    /// <param name="spms">The final SPM of all finished runs, oldest first.</param>
    /// <returns>Null without any.</returns>
    public static Scale? From(IReadOnlyList<double> spms)
    {
        if (spms.Count == 0 || spms.Max() is not (> 0 and var best)) return null;
        if (!ByOwnRuns) return new(best, FixedGap);
        var recent = spms.TakeLast(Recent).Where(s => s > 0).Select(s => Math.Log(s)).Order().ToArray();
        double assumed = Math.Log(best) - Slope(AssumedSpread) * Math.Log(9);
        if (spms.Count < FewestRuns || recent.Length < FewestRuns) return new(best, 100 * (1 - Math.Exp(assumed) / best)) { _runs = [], _assumed = assumed, _atBest = Math.Log(9) };

        double typical = (recent[(recent.Length - 1) / 2] + recent[recent.Length / 2]) / 2;
        double spread = Math.Sqrt((recent.Sum(r => (r - typical) * (r - typical)) + AssumedRuns * AssumedSpread * AssumedSpread) / (recent.Length + AssumedRuns));
        var scale = new Scale(best, 100 * (1 - Math.Exp(typical) / best))
        {
            _runs = recent, _assumed = typical, _width = Slope(spread * Narrow * Math.Pow(recent.Length, -0.2)),
        };
        scale._atBest = scale.Odds(best);
        return scale;
    }

    /// <summary>Never goes down with more SPM.</summary>
    public double Intensity(double spm)
    {
        if (_runs == null) return Math.Clamp(AtBest + 100 * (spm / Best - 1) * (AtBest - AtTypical) / Gap, 0, Most);
        if (!(spm > 0)) return 0;
        double odds = Odds(spm), toBest = (AtBest - AtTypical) / Math.Max(_atBest, LeastOdds);
        return Math.Clamp(AtBest + toBest * (Math.Max(odds, 0) - _atBest) + PerOdds * Math.Min(odds, 0), 0, Most);
    }

    /// <summary>
    /// How many runs are worse than this for each better one, as a logarithm. Every run is a small hill, so that together
    /// they make one smooth curve.
    /// </summary>
    double Odds(double spm)
    {
        double at = Math.Log(spm), x = (at - _assumed) / Slope(AssumedSpread);
        double worse = AssumedRuns * Part(x), better = AssumedRuns * Part(-x);
        foreach (double run in _runs!)
        {
            worse += Part((at - run) / _width);
            better += Part((run - at) / _width);
        }
        return Math.Log(worse / better);
    }

    // The logistic curve: nearly the normal one, but its odds are simple to work with.
    static double Part(double x) => 1 / (1 + Math.Exp(-x));
    static double Slope(double spread) => spread * Math.Sqrt(3) / Math.PI;
}