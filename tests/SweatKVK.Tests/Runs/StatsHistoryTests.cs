using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class StatsHistoryTests
{
    [Fact]
    public void SixtySecondRunHasSpmEqualToScore()
    {
        var csv = "Score:,1013.280762\r\nChallenge Start:,03:10:09.341\r\nPause Duration:,0\r\n";
        Assert.Equal(1013.28, StatsHistory.ParseSpm(csv, "2026.12.23-03.11.09")!.Value, 2);
    }

    [Fact]
    public void HandlesMidnight()
    {
        var csv = "Score:,500\nChallenge Start:,23:59:30.500\nPause Duration:,0\n";
        Assert.Equal(500, StatsHistory.ParseSpm(csv, "2026.12.24-00.00.30")!.Value, 2);
    }

    [Fact]
    public void BestCountsEveryRunOfThatScenarioOnly()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            void Run(string scenario, int day, string score) => File.WriteAllText(
                Path.Combine(folder, $"{scenario} - Challenge - {new DateTime(2026, 1, 1).AddDays(day):yyyy.MM.dd}-12.01.00 Stats.csv"),
                $"Score:,{score}\nChallenge Start:,12:00:00.500\nPause Duration:,0\n");
            Run("A", 0, "900"); // the best is the oldest of many
            for (int day = 1; day <= 60; day++) Run("A", day, "700");
            Run("A", 61, "unreadable");
            Run("A Hard", 5, "5000");
            Assert.Equal(900, StatsHistory.BestSpm(folder, "A")!.Value, 2);
            Assert.Null(StatsHistory.BestSpm(folder, "B"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ReadsScenarioFromFileName() => Assert.Equal("A - B",
        StatsHistory.ScenarioOf(@"C:\x\A - B - Challenge - 2026.12.23-03.11.09 Stats.csv"));
}
