using System.Text.Json.Serialization;

namespace SweatKVK;

public enum Metric { Spm, SpmPercentOfBest, Accuracy, KillsPerSecond, TimeToKill }

/// <summary>One row of the table: plays its sound once per run when its condition holds for a second.</summary>
public class Trigger
{
    public bool Enabled { get; set; } = true;
    public Metric Metric { get; set; } = Metric.SpmPercentOfBest;
    public bool Above { get; set; }
    public double Value { get; set; } = 85;
    /// <summary>Run time, in seconds, from which it can go off.</summary>
    public int After { get; set; } = 15;
    /// <summary>Run time from which it no longer goes off, or null for the whole run.</summary>
    public int? Before { get; set; }
    /// <summary>A built-in sound's name or the path of a sound file.</summary>
    public string Sound { get; set; } = AlertSound.Names[0];

    public Trigger Copy() => (Trigger)MemberwiseClone();

    /// <summary>The number to compare the panel with, or null when it needs past runs and there are none.</summary>
    public double? Limit(double? bestSpm) => Metric == Metric.SpmPercentOfBest ? bestSpm * Value / 100 : Value;

    /// <returns>Null when the value wasn't read or there is nothing to compare it with.</returns>
    public bool? Holds(Reading reading, double? bestSpm)
    {
        double? value = Metric switch
        {
            Metric.Accuracy => reading.Accuracy,
            Metric.KillsPerSecond => reading.Kps,
            Metric.TimeToKill => reading.Ttk > 0 ? reading.Ttk : null, // zero means no kills yet
            _ => reading.Spm,
        };
        if (value == null || Limit(bestSpm) is not { } limit) return null;
        return Above ? value > limit : value < limit;
    }

    /// <summary>Its time is over before it starts.</summary>
    [JsonIgnore] public bool NeverPlays => Before <= After;

    public bool Covers(int runSeconds) => runSeconds >= After && !(runSeconds >= Before);
}