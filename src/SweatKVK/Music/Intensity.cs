namespace SweatKVK.Music;

/// <summary>Turns the readings of one run into a single number from 0 to 100: how exciting it is. Knows nothing about music.</summary>
public interface IIntensity
{
    /// <param name="time">Seconds into the run. The panel only has whole seconds, so this should come from a clock.</param>
    /// <param name="spm">The average so far, as on the panel, or null if it wasn't read.</param>
    /// <returns>Null when it can't be told.</returns>
    double? Feed(double time, double? spm);
}

public enum IntensityMode
{
    /// <summary>A forecast from the player's earlier runs of the scenario.</summary>
    History,
    /// <summary>The same with general numbers, which only needs the best.</summary>
    General,
    /// <summary>Only the current pace.</summary>
    Pace,
}

/// <summary>The ways to work out the intensity. Their scale is described in docs/music.md.</summary>
public static class Intensity
{
    /// <summary>For one run. The next one needs a new one.</summary>
    /// <param name="best">The best SPM, or null if there is none.</param>
    /// <param name="past">The player's earlier runs of the scenario, oldest first. Only for <see cref="IntensityMode.History"/>.</param>
    public static IIntensity Create(IntensityMode mode, double? best, IReadOnlyList<PastRun>? past = null, double length = 60) =>
        !(best > 0) ? new SteadyIntensity()
        : mode switch
        {
            IntensityMode.History => new ForecastIntensity(best.Value, new Forecast(past ?? Array.Empty<PastRun>(), best.Value, length)),
            IntensityMode.General => new ForecastIntensity(best.Value, new Forecast(length)),
            IntensityMode.Pace => new PaceIntensity(best.Value),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };

    const double LeastStep = 1; // % of the best

    /// <summary>Straight lines between points, which go up. The ends hold beyond them.</summary>
    internal static double Along(double x, params (double X, double Intensity)[] points)
    {
        var below = points[0];
        if (x < below.X) return below.Intensity;
        foreach (var point in points.Skip(1))
        {
            // Points that move can get out of order. Each needs the ones before it too, and some room, or a single kill would
            // take the intensity across several of them and back.
            double at = Math.Max(point.X, below.X + LeastStep);
            if (x < at) return below.Intensity + (point.Intensity - below.Intensity) * (x - below.X) / (at - below.X);
            below = (at, point.Intensity);
        }
        return below.Intensity;
    }
}

/// <summary>Without a best there is nothing to compare with, but still music.</summary>
class SteadyIntensity : IIntensity
{
    public double? Feed(double time, double? spm) => 50;
}

class PaceIntensity : IIntensity
{
    const double LuckUntil = 10, LuckMost = 50; // a good pace in the first seconds is often luck

    readonly double _best;

    public PaceIntensity(double best) => _best = best;

    public double? Feed(double time, double? spm)
    {
        if (time < Forecast.JudgeFrom || spm / _best * 100 is not { } pace) return null;
        double intensity = Intensity.Along(pace, (0, 0), (76, 20), (85, 35), (91, 50), (95, 65), (100, 80), (102, 90), (104, 100));
        return time < LuckUntil ? Math.Min(intensity, LuckMost) : intensity;
    }
}

class ForecastIntensity : IIntensity
{
    const double PaceHold = 5, PaceLeast = 65;      // so many seconds on new best pace give at least this
    const double Collapse = 2.5, CollapseMost = 25; // the recent pace this many of its spreads below the usual gives at most this
    const double Slack = 2;                         // how far from 8 seconds back a reading may be, when some are missing

    readonly double _best;
    readonly Forecast _forecast;
    // Every run starts with nothing, even if its first reading comes later.
    readonly List<(double Time, double Score)> _scores = new() { (0, 0) };
    double? _onPaceSince;

    public ForecastIntensity(double best, Forecast forecast) => (_best, _forecast) = (best, forecast);

    public double? Feed(double time, double? spm)
    {
        if (spm / _best * 100 is not { } pace) return null;
        var recent = RecentPace(time, pace);
        if (time < Forecast.JudgeFrom) return null;

        if (pace < 100) _onPaceSince = null;
        else _onPaceSince ??= time;
        var (result, error) = _forecast.At(pace, time);
        double intensity = Scale(result, error);
        if (time - _onPaceSince >= PaceHold) intensity = Math.Max(intensity, PaceLeast);
        // The first 8 seconds that count need to be over.
        if (time > Forecast.JudgeFrom + Forecast.Recent && recent < _forecast.Usual - Collapse * _forecast.RecentSpread) intensity = Math.Min(intensity, CollapseMost);
        return intensity;
    }

    // A chance to end above a goal is a number of errors from it: 0.84 below is 20%, 1.28 is 10%, 0.39 is 35%.
    double Scale(double result, double error)
    {
        double usual = _forecast.Usual, spread = _forecast.Spread;
        return Intensity.Along(result,
            (usual - 2.4 * spread, 0), (usual - 1.2 * spread, 20), (usual - 0.4 * spread, 35), (usual + 0.4 * spread, 50),
            (95 - 0.8416 * error, 65),                              // 20% chance of 95% of the best
            (100 - 1.2816 * error, 80), (100 - 0.3853 * error, 90), // 10% and 35% chance of a new best
            (100 + 1.2816 * error, 100));                           // 90%
    }

    /// <summary>The pace of the last 8 seconds alone. The panel's is an average, so the score so far follows from it.</summary>
    double? RecentPace(double time, double pace)
    {
        double score = pace * time, from = Math.Max(0, time - Forecast.Recent);
        _scores.RemoveAll(s => s.Time < from - Slack);
        (double Time, double Score)? old = _scores.Count == 0 ? null : _scores.MinBy(s => Math.Abs(s.Time - from));
        _scores.Add((time, score));
        return old is { } o && Math.Abs(o.Time - from) <= Slack && time > o.Time ? (score - o.Score) / (time - o.Time) : null;
    }
}
