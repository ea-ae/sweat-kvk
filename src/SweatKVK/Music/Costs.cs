namespace SweatKVK.Music;

/// <summary>
/// What a way through a song costs, in seconds of waiting: 1 is a second at a place that isn't as intense as wanted. The least sum
/// wins. What can't be bought at any cost is in <see cref="SongMap.MayTake"/>. All that can be tuned is here.
/// </summary>
static class Costs
{
    /// <summary>Seconds after which things matter about a third as much.</summary>
    public const double Foresight = 30;

    const double Border = 2, PerPoint = 0.04;
    /// <summary>A second at a place that is so far from the wanted intensity: 0.2 for 1, 1.1 for 5, 1.8 for 20 and 3 for 50. Right at a border it is little, or the song would never rest there.</summary>
    public static double Off(double distance) => distance * distance / (distance * distance + Border * Border) + PerPoint * distance;

    /// <summary>Any cut, so that there are none for nothing.</summary>
    public const double PerCut = 0.1;
    /// <summary>What a cut has to save because of its rating: nothing for 100, 1 for 90, 3 for 85, 10 for 75 and 32 for 60.</summary>
    public static double Wait(double rating) => Math.Pow((100 - rating) / 10, 2.5);
    /// <summary>A cut so soon after another: 4 right after it, 1.5 after 4 seconds and almost nothing after 8.</summary>
    public static double Pair(double seconds) => 4 * Math.Exp(-seconds * seconds / 16);
    /// <summary>Another track at the same place.</summary>
    public const double Switch = 0.05;
    const double Inertia = 8, InertiaFor = 4;
    /// <summary>Turning back so many seconds after it got hotter or calmer: 8 at once, 3 after 4 seconds and almost nothing after 15. Going on in the same direction is free.</summary>
    public static double TurnBack(double seconds) => Inertia * Math.Exp(-seconds / InertiaFor);
    /// <summary>The same cut more often in a row than it can be taken.</summary>
    public const double TooOften = 1000;

    /// <summary>Playing on into a place that is too hot. Far more than anything else, so it only happens if there is no way around it.</summary>
    public const double Rise = 1e4;

    /// <summary>Seconds that count as lately.</summary>
    public const double Lately = 40;
    const double Second = 0.3, Third = 4, More = 20;
    const double Earlier = 0.5, EarlierFor = 60;
    /// <summary>A second at a place that was heard so many times lately.</summary>
    public static double Again(int times) => times switch { 0 => 0, 1 => Second, 2 => Third, _ => More };
    /// <summary>A second at a place that was last heard so many seconds ago, if that wasn't lately: 0.3 after 40, and 0.1 after 4 minutes.</summary>
    public static double Before(double ago) => Earlier / (1 + ago / EarlierFor);

    /// <summary>What chance adds to a cut at most.</summary>
    public const double Chance = 1;
    /// <summary>Ways are about equally good if they differ by so much at most, without repetition and chance.</summary>
    public const double Equal = 1.5;

    /// <summary>An ending that comes so many seconds late: 1 for 1, 6 for 2, 19 for 3 and 100 for 5.</summary>
    public static double Late(double seconds) => seconds * seconds * (1 + seconds * seconds / 8);

    /// <summary>Seconds that a run counts as if its length isn't known.</summary>
    public const double UsualRun = 60;
    /// <summary>
    /// Getting into the part for the end when so much of the run is over: far too much at the start, 6 in the middle and nothing at
    /// the end. For a great run it gets cheaper sooner: 6 after a third for a wanted intensity of 135.
    /// </summary>
    public static double EndPart(double over, double wanted) => 100 * Math.Pow(1 - Math.Clamp(over + (wanted - 100) / 210, 0, 1), 4);
    /// <summary>What it is worth to hear its peak: 40 right at the end, 30 if it is 4 seconds from it, and 20 far from it. Less if it was heard not long ago.</summary>
    public static double Peak(double off, double ago) => (20 + 20 / (1 + off * off / 16)) * (1 - Math.Exp(-ago * ago / 3600));
}