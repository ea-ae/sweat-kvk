namespace SweatKVK.Music;

/// <summary>
/// The music as the run sees it: something that follows a number and takes signals. It knows nothing about runs, and nobody
/// has to ask it where it is. All times are on the same steady clock, in seconds.
/// </summary>
public interface IMusic
{
    /// <summary>The desired intensity, from 0 to 100. It can change any time.</summary>
    double Intensity { get; set; }

    /// <summary>Starts out of silence. If the music plays already, it just goes on.</summary>
    void Start(double now);

    /// <summary>Goes back to the verse after a short last hit. If it is calm already, the music just goes on.</summary>
    /// <returns>Whether anything changes.</returns>
    bool Restart();

    /// <summary>
    /// When an end will be due, as early as that is known, or null if it isn't any more. The music then gets a hit ready for that
    /// moment. How to end is told by <see cref="End"/>, best 0.25 s before and at the latest 0.05 s after it. Otherwise it is the last hit.
    /// </summary>
    void EndAt(double? due);

    /// <summary>Ends when it is due, or else on one of the next bar lines.</summary>
    /// <param name="big">With the band's whole ending instead of only the last hit.</param>
    void End(bool big);

    /// <summary>Holds the music where it is. A due end has to be told again afterwards.</summary>
    void Pause(double now);
    void Resume(double now);
}