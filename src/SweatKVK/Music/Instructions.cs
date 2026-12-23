namespace SweatKVK.Music;

/// <summary>Something for a player to do at a moment on the clock that the state machine is fed with.</summary>
public abstract record Instruction(double At);

/// <summary>Play a bar, or part of one: a lead-in, or up to a jump and after it. It follows the one before without a gap.</summary>
/// <param name="Bar">Its number in the song.</param>
/// <param name="Beats">Song positions of its beats and of its end.</param>
/// <param name="Lengths">Seconds that each beat lasts now, which is its tempo.</param>
/// <param name="Kind">The section's kind.</param>
public record PlayBar(double At, int Bar, double[] Beats, double[] Lengths, string Kind) : Instruction(At)
{
    public double End => At + Lengths.Sum();
}

/// <summary>Bring layers to these volumes (0 to 1) over some seconds, starting at that moment.</summary>
public record SetLayers(double At, IReadOnlyDictionary<string, double> Volumes, double Over) : Instruction(At);

/// <summary>Play a one-off sound on top.</summary>
/// <param name="Left">Song position up to which the music played before it.</param>
/// <param name="Stretch">Length of a beat compared to the recording, for clips that go along with the song.</param>
public record PlayClip(double At, string Name, Clip Clip, double Left, double Stretch) : Instruction(At);

/// <summary>Stop the song, in the middle of a bar if need be. Clips ring out.</summary>
public record StopSong(double At) : Instruction(At);

/// <summary>For showing what goes on. A player can ignore it.</summary>
/// <param name="Title">The state's title, if it has one.</param>
public record EnterState(double At, string Path, string? Title, string Why) : Instruction(At);

/// <summary>For showing where the song goes, whenever that changes. A player can ignore it.</summary>
/// <param name="Remaining">Seconds of the run that are left then, or null between runs.</param>
/// <param name="Way">The jumps on the way, and how long it takes at the usual tempo.</param>
/// <param name="Stretch">Length of a beat compared to the recording.</param>
/// <param name="Miss">Seconds from the end of the run to its last hit, 0 if it fits. Below 0 it is too early. Null if it isn't on the way there.</param>
public record ChooseWay(double At, double? Remaining, Way Way, double Stretch, double? Miss) : Instruction(At);

/// <summary>Where the instructions go: a player, or a log.</summary>
public interface IMusicOutput
{
    void Do(Instruction instruction);
}
