using System.Text.Json.Serialization;

namespace SweatKVK;

public enum Metric { Spm, SpmPercentOfBest, Accuracy, KillsPerSecond, TimeToKill, Misses }

/// <summary>One row of the table: plays its sound when its condition holds for a while, once per run unless told to repeat.</summary>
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

    // Settings from before these existed don't have them, so the defaults leave a trigger as it was.

    /// <summary>Seconds the condition must hold first. With 0 it goes off as soon as it is certain, see <see cref="CertainAfter"/>.</summary>
    [JsonPropertyName("Hold")] public int HoldFor { get; set; }
    /// <summary>From older settings, where 1 was the least and everybody had it.</summary>
    [JsonPropertyName("HoldFor")] public int OldHoldFor { set => HoldFor = value > 1 ? value : 0; }
    /// <summary>Seconds after which it goes off again if the condition still holds, or null for once per run.</summary>
    public int? RepeatEvery { get; set; }
    /// <summary>Plays without a break for as long as the condition holds. Goes before RepeatEvery.</summary>
    public bool Loop { get; set; }
    /// <summary>Goes off at every new miss. Only means something for misses above a number, see <see cref="PerMiss"/>.</summary>
    public bool EveryMiss { get; set; }
    [JsonIgnore] public bool CanCountMisses => Metric == Metric.Misses && Above;
    [JsonIgnore] public bool PerMiss => EveryMiss && CanCountMisses && !Loop;
    /// <summary>Semitones up or down.</summary>
    public int Pitch { get; set; }
    /// <summary>How often the sound plays each time it goes off.</summary>
    public int Times { get; set; } = 1;
    /// <summary>Percentage of the main volume.</summary>
    public int Volume { get; set; } = 100;
    /// <summary>What the voice says, if that is the sound.</summary>
    public string Say { get; set; } = "boing";

    public Trigger Copy() => (Trigger)MemberwiseClone();

    /// <summary>The number to compare the panel with, or null when it needs past runs and there are none.</summary>
    public double? Limit(double? bestSpm) => Metric == Metric.SpmPercentOfBest ? bestSpm * Value / 100 : Value;

    /// <returns>Null when the value wasn't read or there is nothing to compare it with.</returns>
    public bool? Holds(Reading reading, double? bestSpm)
    {
        double? value = Metric switch
        {
            Metric.Accuracy => reading.Accuracy,
            Metric.Misses => reading.Misses,
            Metric.KillsPerSecond => reading.Kps,
            Metric.TimeToKill => reading.Ttk > 0 ? reading.Ttk : null, // zero means no kills yet
            _ => reading.Spm,
        };
        if (value == null || Limit(bestSpm) is not { } limit) return null;
        return Above ? value > limit : value < limit;
    }

    /// <summary>
    /// Run time, in seconds, from which its value means anything. Right after the start the game divides the first kills
    /// by almost no time, which gives absurd speeds.
    /// </summary>
    [JsonIgnore] public int KnownAfter => Metric is Metric.Spm or Metric.SpmPercentOfBest or Metric.KillsPerSecond ? 3 : 0;

    /// <summary>
    /// Seconds after which a value is no misread, if a second reading agrees. The panel shows shots twice, so those are
    /// checked already. A speed could lose a digit in several readings in a row.
    /// </summary>
    [JsonIgnore] public double CertainAfter => Metric is Metric.Misses or Metric.Accuracy ? 0 : 0.3;

    /// <summary>Its time is over before it starts.</summary>
    [JsonIgnore] public bool NeverPlays => Before <= Math.Max(After, KnownAfter);

    public bool Covers(int runSeconds) => runSeconds >= After && !(runSeconds >= Before);
}