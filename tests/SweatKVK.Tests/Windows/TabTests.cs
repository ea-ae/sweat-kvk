using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class TabTests
{
    static int[] Fit(int room, int[] always, params int[] widths) =>
        MainForm.TabsThatFit(widths, always.ToHashSet(), room, 10).ToArray();

    [Fact]
    public void AllTabsShowWhenTheyFit() => Assert.Equal(new[] { 0, 1, 2 }, Fit(90, new[] { 0 }, 30, 30, 30));

    [Fact]
    public void TheListTakesRoomToo() => Assert.Equal(new[] { 0, 1 }, Fit(89, new[] { 0 }, 30, 30, 30));

    [Fact]
    public void ShownAndUsedTabsStayInOrder() => Assert.Equal(new[] { 0, 1, 4, 5 }, Fit(130, new[] { 0, 5, 4 }, 30, 30, 30, 30, 30, 30));
}
