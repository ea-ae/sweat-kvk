namespace SweatKVK.Music;

/// <summary>
/// The music as the run sees it: something that follows an intensity and takes signals. It knows nothing about runs, and nobody
/// has to ask it where it is. All times are on the same steady clock, in seconds.
/// </summary>
public interface IMusic
{
    /// <summary>How intense the music should be, from 0 to 100, or more for more than a song can give, or null while that isn't known. It can change any time.</summary>
    double? Wanted { get; set; }

    /// <summary>Whether the music may be a bit more intense than wanted, if nothing fits exactly.</summary>
    bool MayExceed { get; set; }

    /// <summary>Starts out of silence. If the music plays already, it just goes on.</summary>
    /// <param name="length">Seconds that it will be needed for, or null if that isn't known.</param>
    void Start(double now, double? length);

    /// <summary>It turned out only now for how many seconds it will be needed, counted from the start. Null if that isn't known.</summary>
    void Lasts(double? length);

    /// <summary>Goes back to a verse after a short ending. If it is calm already, the music just goes on.</summary>
    void Restart();

    /// <summary>
    /// When an end will be due, as early as that is known, or null if it isn't any more. The music then gets a bar line ready for
    /// that moment. How to end is told by <see cref="End"/>, best 0.25 s before and at the latest 0.05 s after it. Otherwise it is the usual ending.
    /// </summary>
    void EndAt(double? due);

    /// <summary>Ends when it is due, or else on one of the next bar lines.</summary>
    /// <param name="best">With the ending for a new best.</param>
    void End(bool best);

    /// <summary>Holds the music where it is. A due end has to be told again afterwards.</summary>
    void Pause(double now);
    void Resume(double now);
}
