using SweatKVK;
using Xunit;

public class RunPaceTests
{
    [Fact]
    public void ARunAgainstTheClockTellsThePaceOfAFasterOne()
    {
        var slower = Enumerable.Range(1, 115).Select(t => ((double)t, (1000.0 - t) * 60 / t)).ToList();
        var pace = RunPace.Countdown(slower, 480.4)!;
        Assert.Equal(slower.Take(pace.Count), pace);
        Assert.Equal(111, pace[^1].Second);
    }

    [Fact]
    public void AnyOtherRunDoesNot()
    {
        Assert.Null(RunPace.Countdown(Enumerable.Range(1, 60).Select(t => ((double)t, 1200.0 + 50 * Math.Sin(t))).ToList(), 1300));
        Assert.Null(RunPace.Countdown(Enumerable.Range(1, 60).Select(t => ((double)t, 1200.0)).ToList(), 1100));
    }
}