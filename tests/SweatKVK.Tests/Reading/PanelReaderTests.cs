using System.Drawing;
using System.Windows.Forms;
using SweatKVK;
using Xunit;

public class PanelReaderTests
{
    static async Task<Reading?> LocateAndRead(Bitmap screen)
    {
        var reader = new PanelReader();
        var panel = await reader.LocateAsync(screen);
        Assert.NotNull(panel);
        using var crop = screen.Clone(panel!.Area, screen.PixelFormat);
        return await reader.ReadAsync(crop, panel.Pitch);
    }

    static Bitmap RealPanel() => new(Path.Combine(AppContext.BaseDirectory, "session-panel.png"));

    [Fact]
    public async Task ReadsRealScreenshot()
    {
        using var shot = RealPanel();
        Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(shot));
    }

    [Fact]
    public async Task FindsRealPanelInsideFullSizeFrame()
    {
        using var shot = RealPanel();
        using var frame = new Bitmap(2560, 1440);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.FromArgb(150, 150, 165));
            g.DrawImage(shot, new Rectangle(1900, 900, shot.Width, shot.Height));
        }
        Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(frame));
    }

    [Theory]
    [InlineData(0.7)]
    [InlineData(0.8)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2.0)]
    public async Task ReadsOtherPanelSizes(double size)
    {
        using var shot = RealPanel();
        using var resized = new Bitmap(shot, (int)(shot.Width * size), (int)(shot.Height * size));
        Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(resized));
    }

    [Theory]
    [InlineData(1920, 1080, 0, 0)]
    [InlineData(1920, 1080, 1, 0)]
    [InlineData(3440, 1440, 0, 1)]
    [InlineData(3840, 2160, 1, 1)]
    [InlineData(1280, 960, 0.5, 0.5)]
    public async Task FindsPanelAnywhereAtAnyResolution(int width, int height, double x, double y)
    {
        using var shot = RealPanel();
        using var frame = new Bitmap(width, height);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.FromArgb(150, 150, 165));
            var panel = new Rectangle(38, 20, 236, 168); // only the panel itself, flush with the screen edge
            g.DrawImage(shot, new Rectangle((int)((width - 236) * x), (int)((height - 168) * y), 236, 168), panel, GraphicsUnit.Pixel);
        }
        Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(frame));
    }

    [Theory]
    [InlineData("45/50 (90.0 %)", 50, 90.0, 5)]
    [InlineData("131/187 (70.1 %)", 187, 70.1, 56)]
    [InlineData("45/50 (80.0 %)", 50, null, null)] // the two halves disagree: misread
    public async Task ReadsAccuracyAndMisses(string text, int shots, double? expected, int? misses)
    {
        using var shot = RealPanel();
        using var frame = new Bitmap(shot);
        using (var g = Graphics.FromImage(frame))
        using (var font = new Font("Arial", 14, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var back = new SolidBrush(shot.GetPixel(150, 152)))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.FillRectangle(back, 120, 103, 148, 18);
            g.DrawString(text, font, Brushes.White, new RectangleF(120, 103, 148, 18), new StringFormat { Alignment = StringAlignment.Far });
        }
        var reading = await LocateAndRead(frame);
        Assert.Equal((shots, expected, misses), (reading!.Shots, reading.Accuracy, reading.Misses));
    }

    // Real panel with the two values repainted, to cover the other digits. The font only approximates the game's.
    [Theory]
    [InlineData("00:00:15", "1013", 15, 1013)]
    [InlineData("00:00:28", "952", 28, 952)]
    [InlineData("00:00:39", "1,013", 39, 1013)]
    [InlineData("00:01:07", "887", 67, 887)]
    [InlineData("00:00:56", "12345", 56, 12345)]
    [InlineData("00:00:42", "1117", 42, 1117)]
    [InlineData("00:00:42", "1111", 42, null)] // known gap: Windows OCR skips it, which only delays the check
    public async Task ReadsOtherValues(string time, string spm, int seconds, int? expected)
    {
        using var shot = RealPanel();
        using var frame = new Bitmap(shot);
        using (var g = Graphics.FromImage(frame))
        using (var font = new Font("Arial", 14, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var big = new Font("Arial", 17, FontStyle.Bold, GraphicsUnit.Pixel))
        using (var back = new SolidBrush(shot.GetPixel(150, 152)))
        using (var headBack = new SolidBrush(shot.GetPixel(145, 38)))
        {
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
            g.FillRectangle(back, 180, 143, 88, 18);
            g.FillRectangle(headBack, 150, 27, 85, 22);
            g.DrawString(spm, font, Brushes.White, new RectangleF(180, 143, 88, 18), new StringFormat { Alignment = StringAlignment.Far });
            // Same positions as the game's evenly spaced timer: 00 : 00 : 00
            var parts = time.Split(':');
            for (int i = 0; i < 3; i++) g.DrawString(parts[i], big, Brushes.White, 153 + 26 * i, 28);
            for (int i = 0; i < 2; i++) g.DrawString(":", big, Brushes.White, 172 + 26 * i, 28);
        }
        Assert.Equal(new Reading(seconds, expected, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(frame));
    }

    [Theory]
    [InlineData(0.8f)]
    [InlineData(0.65f)] // rows of 13 pixels
    public async Task FindsASmallPanelAnywhereOnTheScreen(float size)
    {
        using var panel = new Bitmap(Path.Combine(AppContext.BaseDirectory, "session-panel.png"));
        foreach (var at in new[] { new Point(45, 45), new Point(1500, 610), new Point(900, 1200) })
        {
            using var screen = new Bitmap(2560, 1440);
            using (var g = Graphics.FromImage(screen))
            {
                g.Clear(Color.FromArgb(150, 150, 165));
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(panel, new RectangleF(at.X, at.Y, 236 * size, 168 * size), new RectangleF(38, 20, 236, 168), GraphicsUnit.Pixel);
            }
            Assert.Equal(new Reading(4, 406, 3, 3, 100, 0.7, 1.476, 0), await LocateAndRead(screen));
        }
    }
}
