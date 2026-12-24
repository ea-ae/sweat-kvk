using SweatKVK;
using SweatKVK.Music;
using Xunit;

public class ScaleTests
{
    // Runs spread evenly around a typical one.
    static Scale Of(double typical, double spread, int runs) =>
        Scale.From(Enumerable.Range(0, runs).Select(i => typical * (1 + spread * (2.0 * (i * 7 % runs) / (runs - 1) - 1))).ToList())!;

    [Theory]
    [InlineData(0.03)]
    [InlineData(0.10)]
    [InlineData(0.25)]
    public void HowHardAnSpmIsToReachDecidesAndNotItsPercentage(double spread)
    {
        var scale = Of(1000, spread, 31);
        Assert.InRange(scale.Intensity(1000), 35, 45);
        Assert.InRange(scale.Intensity(1000 * (1 + spread * 0.9)), 65, 90);  // few runs are better
        Assert.InRange(scale.Intensity(1000 * (1 - spread * 0.9)), 0, 20);   // few are worse
    }

    [Fact]
    public void TheBestIsAlwaysTheSameNumberAndATypicalRunNearlyAlways()
    {
        foreach (double spread in new[] { 0, 0.001, 0.03, 0.1, 0.4 })
            foreach (int runs in new[] { 5, 9, 31, 200 })
                Assert.Equal(95, Of(1000, spread, runs) is var scale ? scale.Intensity(scale.Best) : 0, 6);
        foreach (double spread in new[] { 0.03, 0.1, 0.4 })
            foreach (int runs in new[] { 9, 31, 201 }) Assert.InRange(Of(1000, spread, runs).Intensity(1000), 36, 44);
    }

    [Fact]
    public void AsGoodAsTheBestIsNeverABitLess()
    {
        foreach (var scale in new[] { Of(1000, 0.1, 31), Scale.From(new[] { 1000.0 })! })
            foreach (double off in new[] { -1e-9, 0, 1e-9 }) Assert.Equal(Scale.AtBest, scale.Intensity(scale.Best * (1 + off)));
    }

    [Fact]
    public void APercentBelowTheBestCountsMoreWhereRunsAreAlike()
    {
        Scale tight = Of(1000, 0.03, 31), wide = Of(1000, 0.25, 31);
        Assert.True(tight.Intensity(tight.Best * 0.95) < wide.Intensity(wide.Best * 0.95) - 15);
    }

    [Fact]
    public void WithFewRunsAUsualCurveHangsOnTheBest()
    {
        Assert.Null(Scale.From(Array.Empty<double>()));
        Assert.Null(Scale.From(new double[] { 0, 0 }));
        foreach (var spms in new[] { new[] { 1000.0 }, new[] { 1000.0, 400, 300, 500 } })
        {
            var scale = Scale.From(spms)!;
            Assert.Equal(95, scale.Intensity(1000), 6);
            Assert.InRange(scale.Intensity(920), 38, 45);
        }
        Assert.True(Scale.From(new[] { 1000.0, 400, 300, 500, 450 })!.Intensity(600) > 40); // now they count
    }

    [Fact]
    public void OnlyRecentRunsCountButEveryRunCanBeTheBest()
    {
        var spms = new List<double> { 1000 };
        spms.AddRange(Enumerable.Repeat(300.0, 50));
        spms.AddRange(Enumerable.Repeat(900.0, 30));
        var scale = Scale.From(spms)!;
        Assert.Equal(1000, scale.Best);
        Assert.InRange(scale.Intensity(900), 35, 45);
        Assert.Equal(0, scale.Intensity(300), 6);
    }

    [Fact]
    public void ItNeverGoesDownWithMoreSpmAndHasNoJumps()
    {
        foreach (var scale in new[] { Of(1000, 0, 60), Of(1000, 0.02, 60), Of(600, 0.6, 60), Scale.From(new[] { 1000.0 })! })
        {
            for (int spm = 0; spm < 3000; spm++) Assert.InRange(scale.Intensity(spm + 1) - scale.Intensity(spm), 0, 8);
            Assert.Equal((0, 150), (scale.Intensity(0), scale.Intensity(1e9)));
        }
    }

    [Fact]
    public void RunsComeOldestFirst()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            void Save(string scenario, string end, int score) => File.WriteAllText(Path.Combine(folder.FullName, $"{scenario} - Challenge - {end} Stats.csv"),
                $"Score:,{score}\r\nChallenge Start:,10:00:00.000\r\n");
            Save("A", "2026.02.01-10.01.00", 800);
            Save("A", "2025.12.31-10.01.00", 1000);
            Save("B", "2026.01.01-10.01.00", 5000);
            Save("A", "2026.01.15-10.01.00", 900);
            Assert.Equal(new double[] { 1000, 900, 800 }, StatsHistory.Spms(folder.FullName, "A"));
            Assert.Equal(1000, StatsHistory.BestSpm(folder.FullName, "A"));
            Assert.Empty(StatsHistory.Spms(folder.FullName, "C"));
            Assert.Null(StatsHistory.BestSpm(folder.FullName, "C"));
            Assert.Empty(StatsHistory.Spms(Path.Combine(folder.FullName, "none"), "A"));
        }
        finally { folder.Delete(true); }
    }
}