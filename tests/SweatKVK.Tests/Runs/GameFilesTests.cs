using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class GameFilesTests
{
    static byte[] Save(string name, bool wide)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        void Text(string s) { w.Write(s.Length + 1); w.Write(System.Text.Encoding.ASCII.GetBytes(s + "\0")); }
        Text("MapName"); Text("StrProperty"); w.Write(6L); w.Write((byte)0); Text("x");
        Text("ScenarioName"); Text("StrProperty"); w.Write(0L); w.Write((byte)0);
        if (wide) { w.Write(-(name.Length + 1)); w.Write(System.Text.Encoding.Unicode.GetBytes(name + "\0")); }
        else Text(name);
        Text("FullScenarioPath");
        return ms.ToArray();
    }

    [Theory]
    [InlineData("VT Pasu Intermediate S5", false)]
    [InlineData("\u0422\u0435\u0441\u0442 \u30A8\u30A4\u30E0", true)]
    public void ReadsLoadedScenario(string name, bool wide) => Assert.Equal(name, StatsHistory.ParseLoadedScenario(Save(name, wide)));

    [Fact]
    public void SurvivesCutOffOrMissingSessionFile()
    {
        var save = Save("VT Pasu", false);
        for (int i = 0; i < save.Length - 25; i++) Assert.Null(StatsHistory.ParseLoadedScenario(save[..i]));
        Assert.Null(StatsHistory.LoadedScenario(@"C:\does\not\exist.sav"));
    }

    [Fact]
    public void AcceptsAnyLevelOfTheGameFolder()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var game = Path.Combine(root, "FPSAimTrainer");
            var stats = Path.Combine(game, "FPSAimTrainer", "stats");
            Assert.Null(StatsHistory.StatsIn(root));
            Directory.CreateDirectory(Path.Combine(game, "FPSAimTrainer", "Content", "Paks")); // installed, never played
            Assert.Equal(stats, StatsHistory.StatsIn(game));
            Assert.Null(StatsHistory.LastPlayed(stats));
            Assert.Null(StatsHistory.BestSpm(stats, "x"));
            Directory.CreateDirectory(stats);
            foreach (var picked in new[] { game, Path.GetDirectoryName(stats)!, stats, stats + @"\" })
                Assert.Equal(stats, StatsHistory.StatsIn(picked)!.TrimEnd('\\'));
        }
        finally { Directory.Delete(root, true); }
    }
}
