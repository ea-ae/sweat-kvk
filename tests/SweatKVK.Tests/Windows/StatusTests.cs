using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class StatusTests
{
    [Theory]
    [InlineData("SPM found: 601", 12.3, true, true, "SPM found: 601 \u00B7 12s ago")] // a menu now, but it did work
    [InlineData("SPM found: 601", 150, false, true, "SPM found: 601 \u00B7 2 min ago")]
    [InlineData(null, 5, true, false, "SPM not found. Turn on session stats in KovaaK's")]
    [InlineData(null, 5, false, null, "Ready. Go to KovaaK's and start a run")]
    public void KeepsSayingWhetherSpmWasFound(string? found, double ago, bool missing, bool? good, string text) =>
        Assert.Equal((good, text), MainForm.StatusWithoutSpm(found, ago, missing));
}
