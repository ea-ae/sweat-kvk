namespace SweatKVK.Music;

/// <summary>Something for the player to do at a moment on its clock.</summary>
public abstract record Instruction(double At);

/// <summary>Play a beat. It follows the one before without a gap.</summary>
/// <param name="From">Where the beat is in the song, in seconds.</param>
/// <param name="To">The beat after it.</param>
/// <param name="Length">Seconds that it lasts.</param>
/// <param name="Track">The track to hear.</param>
/// <param name="Land">The exact place where the beat starts.</param>
/// <param name="Jump">The jump that led here, or null if the song just goes on or starts.</param>
/// <param name="Bucket">How intense it is there: the number of its bucket, counted from 1.</param>
public record PlayBeat(double At, double From, double To, double Length, string Track, double Land, Jump? Jump = null, int Bucket = 0, bool Soft = false) : Instruction(At);

/// <summary>Stop the song, in the middle of a bar if need be.</summary>
/// <param name="Place">The exact place in the song.</param>
public record StopSong(double At, double Place) : Instruction(At);

/// <summary>Right after the song has stopped.</summary>
public record PlayEnding(double At, Ending Ending) : Instruction(At);
