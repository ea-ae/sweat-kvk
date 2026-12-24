using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class AlertSoundTests
{
    [Fact]
    public void SoundsAreAudibleShortAndNeverClip() => Assert.All(AlertSound.Names, name =>
    {
        var samples = AlertSound.Shape(AlertSound.Render(name), 0, AlertSound.UsualTimes(name));
        Assert.InRange(samples.Max(Math.Abs), 0.2, 0.95);
        Assert.InRange(samples.Length / 44100.0, 0.1, name is "Metal pipe" ? 4.6 : name is "Sad trombone" or "Dubstep intro" ? 3 : 1.25); // jokes need their time
    });

    [Fact]
    public void SoundsAreAllDifferent() =>
        Assert.Equal(AlertSound.Names.Length, AlertSound.Names.Select(n => string.Join(",", AlertSound.Render(n).Take(9000))+AlertSound.Render(n).Length).Distinct().Count());

    [Fact]
    public void PitchAndTimesChangeTheSound()
    {
        var ding = AlertSound.Render("Ding");
        Assert.Equal(ding, AlertSound.Shape(ding, 0, 1));
        Assert.Equal(ding.Length / 2, AlertSound.Shape(ding, 12, 1).Length); // an octave up is twice as fast
        Assert.True(AlertSound.Shape(ding, 0, 3).Length > ding.Length * 3);
    }

    [Fact]
    public async Task VoiceAlwaysGivesSomethingToHear() // a beep where Windows has no voice
    {
        Assert.NotEmpty(await AlertSound.SamplesAsync(new Trigger { Sound = AlertSound.Voice }));
        Assert.NotEmpty(await AlertSound.SamplesAsync(new Trigger { Sound = AlertSound.Voice, Say = "" }));
    }

    [Theory] // sounds that are no longer in the list
    [InlineData("Pips")]
    [InlineData("Laser")]
    [InlineData("Game over")]
    public void OldSoundsStillPlay(string name)
    {
        Assert.True(AlertSound.IsBuiltIn(name));
        Assert.DoesNotContain(name, AlertSound.Names);
        Assert.NotEqual(AlertSound.Render("Beep"), AlertSound.Render(name));
    }

    [Fact]
    public void PipsAreThirteenBeeps()
    {
        // Loudest sample in each 5 ms slice; count the changes from silence to sound.
        var loud = AlertSound.Render("Pips").Chunk(220).Select(c => c.Max(Math.Abs) > 0.1).ToList();
        Assert.Equal(13, loud.Where((on, i) => on && (i == 0 || !loud[i - 1])).Count());
    }
}
