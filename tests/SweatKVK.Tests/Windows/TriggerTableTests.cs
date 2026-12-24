using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class TriggerTableTests
{
    [Theory]
    [InlineData("85%", false, 85.0)]
    [InlineData("15 s", false, 15.0)]
    [InlineData("0,65", false, 0.65)]
    [InlineData("1,315", true, 1315.0)]
    [InlineData("1.315", true, 1315.0)]
    [InlineData("1,315", false, 1.315)]
    [InlineData("12,345,678", true, null)] // too large
    [InlineData("-5", true, null)]
    [InlineData("", false, null)]
    public void ReadsNumbersAsTyped(string text, bool thousands, double? expected) =>
        Assert.Equal(expected, TriggerTable.ParseNumber(text, thousands));

    [Fact]
    public void KnowsWhenATriggerCanNeverPlay()
    {
        Assert.True(new Trigger { After = 15, Before = 15 }.NeverPlays);
        Assert.False(new Trigger { After = 15, Before = 16 }.NeverPlays);
        Assert.True(new Trigger { Metric = Metric.Spm, After = 0, Before = 3 }.NeverPlays); // too early to say anything
        Assert.False(new Trigger { Metric = Metric.Misses, After = 0, Before = 3 }.NeverPlays);
        Assert.False(new Trigger { After = 15 }.NeverPlays);
    }

    // Controls need a single-threaded apartment and a message loop.
    static void OnWindowThread(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() => { try { action(); } catch (Exception e) { error = e; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error != null) throw new Exception(error.ToString());
    }

    // Doesn't take focus from whatever is being done on this PC.
    class QuietForm : Form { protected override bool ShowWithoutActivation => true; }

    [Fact]
    public void EditsGoIntoTheTriggers() => OnWindowThread(() =>
    {
        var triggers = new List<Trigger> { new() };
        int changes = 0;
        var played = new List<string>();
        using var form = new QuietForm { ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), Size = new Size(900, 300) };
        var table = new TriggerTable { Dock = DockStyle.Fill };
        table.Changed += () => changes++;
        table.PlaySound += trigger => played.Add(trigger.Sound);
        form.Controls.Add(table);
        form.Show();
        table.Edit(triggers);

        string Type(int column, string text)
        {
            table[column, 0].Value = text;
            Application.DoEvents();
            return table[column, 0].FormattedValue!.ToString()!;
        }
        void Pick(int column, string choice)
        {
            table.Choose(0, column, Array.IndexOf(TriggerTable.Choices(triggers[0], column).Items, choice));
            Assert.Equal(choice, table[column, 0].FormattedValue);
            Assert.Equal(choice, TriggerTable.Choices(triggers[0], column).Items[TriggerTable.Choices(triggers[0], column).Selected]);
        }

        Pick(TriggerTable.When, "Average TTK");
        Assert.Equal((Metric.TimeToKill, true, 1.0), (triggers[0].Metric, triggers[0].Above, triggers[0].Value));
        Pick(TriggerTable.Is, "below");
        Assert.False(triggers[0].Above);
        Type(TriggerTable.Value, "0,65");
        Assert.Equal(0.65, triggers[0].Value);
        Assert.NotEqual("abc", Type(TriggerTable.Value, "abc")); // not a number: keeps the old one
        Assert.Equal(0.65, triggers[0].Value);
        Type(TriggerTable.After, "5");
        Type(TriggerTable.Before, "30");
        Assert.Equal((5, 30), (triggers[0].After, triggers[0].Before));
        Assert.Equal(("30 s", false), table.Shown(0, TriggerTable.Before));
        Assert.Equal("", Type(TriggerTable.Before, "")); // empty means the whole run, and says so
        Assert.Null(triggers[0].Before);
        Assert.Equal(("run end", true), table.Shown(0, TriggerTable.Before));
        Assert.Equal(("0.65 s", false), table.Shown(0, TriggerTable.Value));
        Pick(TriggerTable.Sound, "Siren");
        Assert.Equal("Siren", triggers[0].Sound);
        Assert.Equal("Siren", Assert.Single(played));
        table[TriggerTable.On, 0].Value = false;
        Assert.False(triggers[0].Enabled);

        table.AddTrigger();
        table.AddTrigger();
        Assert.Equal(3, triggers.Count);
        Assert.Equal(3, triggers.Select(t => t.Sound).Distinct().Count());
        Assert.True(changes >= 9);
        table.Remove(0);
        Assert.Equal((2, 2), (triggers.Count, table.RowCount));
        // A sound file that isn't built in shows by its name.
        table.Edit(new() { new Trigger { Sound = @"C:\sounds\my beep.wav" } });
        Assert.Equal(1, table.RowCount);
        Assert.Equal("my beep.wav (missing)", table[TriggerTable.Sound, 0].FormattedValue);
        table.Edit(triggers);
        Assert.Equal(2, table.RowCount);
    });
}
