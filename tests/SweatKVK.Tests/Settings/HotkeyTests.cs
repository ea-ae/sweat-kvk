using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class HotkeyTests
{
    [Theory]
    [InlineData("F9")]
    [InlineData("Ctrl+F9")]
    [InlineData("Ctrl+Alt+Shift+K")]
    [InlineData("Alt+1")]
    [InlineData("Shift+F2")]
    [InlineData("Ctrl+PageUp")]
    public void ReadsWhatItWrites(string text) => Assert.Equal(text, Hotkey.Parse(text)?.ToString());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("W")]          // the game needs these
    [InlineData("Shift+W")]
    [InlineData("Space")]
    [InlineData("Alt+F4")]     // Windows needs these
    [InlineData("Alt+Tab")]
    [InlineData("F12")]
    [InlineData("Ctrl+LWin")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+nonsense")]
    [InlineData("Ctrl+12")]
    public void RefusesTheRest(string? text) => Assert.Null(Hotkey.Parse(text));
}
