using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class SettingsTests
{
    [Fact]
    public void EverythingSurvivesSaving()
    {
        var settings = new Settings();
        settings.Default.Triggers.Add(new Trigger { Metric = Metric.TimeToKill, Above = true, Value = 0.65, After = 5, Before = 30, Sound = @"C:\a.mp3", Enabled = false });
        settings.Assign("VT Pasu", settings.AddCopy(settings.Default, "Clicking"));
        var back = Settings.Parse(settings.ToJson());
        Assert.Equal(2, back.ProfileFor("VT Pasu").Triggers.Count);
        Assert.Equal(settings.ToJson(), back.ToJson());
    }

    [Fact]
    public void TriggersFromBeforeKeepSoundingTheSame()
    {
        var trigger = Settings.Parse("{\"Profiles\":[{\"Name\":\"Default\",\"Triggers\":[{\"Metric\":\"Spm\",\"Value\":800,\"Sound\":\"Pips\"}]}]}").Default.Triggers[0];
        Assert.Equal(("Pips", 1, 0, 100, 0, (int?)null), (trigger.Sound, trigger.Times, trigger.Pitch, trigger.Volume, trigger.HoldFor, trigger.RepeatEvery));
    }

    [Fact]
    public void ProfilesHaveTheirOwnKeys()
    {
        var settings = new Settings { AlertsKey = "Ctrl+F1" };
        settings.Default.Key = "Ctrl+F2";
        var copy = settings.AddCopy(settings.Default, "B");
        Assert.Null(copy.Key); // two can't share one

        // A key moves to whatever it was given last.
        Hotkey first = Hotkey.Parse("Ctrl+F1")!.Value, second = Hotkey.Parse("Ctrl+F2")!.Value;
        Assert.Equal("Default", settings.Bind(second, copy));
        Assert.Equal((null, "Ctrl+F2"), (settings.Default.Key, copy.Key));
        Assert.Equal("Toggle alerts", settings.Bind(first, copy));
        Assert.Equal((null, "Ctrl+F1"), (settings.AlertsKey, copy.Key));
        Assert.Equal("B", settings.Bind(first, null));
        Assert.Equal(("Ctrl+F1", null), (settings.AlertsKey, copy.Key));
        Assert.Null(settings.Bind(first, null)); // the same again
        Assert.Null(settings.Bind(null, null));
        Assert.Null(settings.AlertsKey);
    }

    [Fact]
    public void ImportingKeepsThisPcsKeys()
    {
        var mine = new Settings { AlertsKey = "F1" };
        mine.Default.Key = "F2";
        var imported = new Settings { AlertsKey = "F7" };
        imported.AddCopy(imported.Default, "Theirs").Key = "F8";
        imported.KeepKeys(mine);
        Assert.Equal(("F1", "F2", null), (imported.AlertsKey, imported.Default.Key, imported.Profiles[1].Key));
    }
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"Profiles\":[]}")]
    public void StartsWithOneTrigger(string json) =>
        Assert.Equal(850, Assert.Single(Settings.Parse(json).ProfileFor("anything").Triggers).Limit(1000));

    [Fact]
    public void ExportBringsEverythingAlong()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        var before = Settings.Folder;
        try
        {
            string app = Path.Combine(root, "app"), other = Path.Combine(root, "other"), zip = Path.Combine(root, "all.zip"), sound = Path.Combine(root, "beep.wav");
            File.WriteAllText(sound, "one");

            Settings.Folder = app;
            var settings = Settings.Load();
            settings.Volume = 12;
            var kept = settings.Default.Triggers[0].Sound = Settings.KeepSound(sound);
            Assert.Equal(kept, Settings.KeepSound(sound)); // the same file isn't copied twice
            File.WriteAllText(sound, "two");
            Assert.NotEqual(kept, Settings.KeepSound(sound)); // but another one of that name is
            settings.Save();
            settings.Save();
            File.Delete(sound);

            settings.Export(zip);
            Settings.Folder = other; // as if on another PC
            var imported = Settings.Import(zip);
            Assert.Equal(settings.ToJson(), imported.ToJson());
            Assert.Equal("one", File.ReadAllText(Settings.SoundPath(imported.Default.Triggers[0].Sound)));
            imported.Save();
            Assert.Equal(12, Settings.Load().Volume);

            // A file from a stranger can't write anywhere else, or anything but sounds.
            using (var bad = new System.IO.Compression.ZipArchive(File.Create(zip), System.IO.Compression.ZipArchiveMode.Create))
                foreach (var name in new[] { "settings.json", "sounds/../../escaped.wav", "sounds/run.exe", "other.wav" })
                    using (var w = new StreamWriter(bad.CreateEntry(name).Open())) w.Write("{\"Profiles\":null}");
            Assert.Single(Settings.Import(zip).Profiles);
            Assert.False(File.Exists(Path.Combine(root, "escaped.wav")));
            Assert.False(File.Exists(Path.Combine(other, "sounds", "run.exe")));
            Assert.False(File.Exists(Path.Combine(other, "sounds", "other.wav")));

            File.WriteAllText(Path.Combine(other, "settings.json"), "{ oops");
            Assert.Equal(50, Settings.Load().Volume);
            Assert.Equal("{ oops", File.ReadAllText(Path.Combine(other, "settings.json.damaged")));
        }
        finally { Settings.Folder = before; Directory.Delete(root, true); }
    }

    [Fact]
    public void ScenariosShareProfiles()
    {
        var settings = new Settings();
        var tracking = settings.AddCopy(settings.Default, "Tracking");
        tracking.Triggers[0].Value = 70;
        settings.Assign("A", tracking);
        settings.Assign("B", tracking);
        Assert.Equal(70, settings.ProfileFor("B").Triggers[0].Value);
        Assert.Equal(85, settings.ProfileFor("C").Triggers[0].Value); // a copy, so the default is untouched
        Assert.Same(settings.Default, settings.ProfileFor(null));

        settings.Rename(tracking, "Track");
        Assert.Same(tracking, settings.ProfileFor("A"));
        Assert.Equal(new[] { "A", "B" }, settings.ScenariosUsing(tracking));

        settings.Assign("A", settings.Default);
        Assert.Equal(new[] { "B" }, settings.ScenariosUsing(tracking));
        settings.Delete(tracking);
        Assert.Same(settings.Default, settings.ProfileFor("B"));
        Assert.Empty(settings.ScenarioProfiles);
        settings.Delete(settings.Default);
        Assert.Single(settings.Profiles);
    }
}
