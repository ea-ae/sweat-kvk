using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace SweatKVK;

/// <summary>
/// One look at the panel. SessionSeconds keeps counting across runs; the rest starts over each run.
/// Values that couldn't be read are null.
/// </summary>
public record Reading(int SessionSeconds, int? Spm, int? Kills, int? Shots,
    double? Accuracy = null, double? Kps = null, double? Ttk = null, int? Misses = null);

public record OcrToken(string Text, RectangleF Box)
{
    public float MidY => Box.Y + Box.Height / 2;
}

/// <summary>Reads KovaaK's session stats panel from an image using Windows' offline OCR.</summary>
public class PanelReader
{
    // Row spacing, in pixels, that the panel is enlarged to before OCR.
    const float TargetPitch = 60;

    readonly OcrEngine _engine = CreateEngine();

    // English first, like the panel. Other Latin-alphabet languages can stand in; Cyrillic, for one, can't.
    static OcrEngine CreateEngine()
    {
        var language = OcrEngine.AvailableRecognizerLanguages
            .Where(l => l.Script == "Latn")
            .OrderByDescending(l => l.LanguageTag.StartsWith("en")).FirstOrDefault();
        return (language == null ? null : OcrEngine.TryCreateFromLanguage(language)) ?? throw new InvalidOperationException(
            "Windows can't read English text yet. Add English under Settings > Time & language > Language, then reopen this");
    }
    public record Panel(Rectangle Area, float Pitch);

    /// <summary>Finds the panel anywhere in a screenshot by its labels.</summary>
    public async Task<Panel?> LocateAsync(Bitmap image)
    {
        foreach (float scale in new[] { 1, 1.5f })
        {
            var tokens = await RecognizeAsync(image, scale);
            if (Find(tokens, image.Size) is { } panel) return panel;
            // Of a small panel only the title is readable, being larger, and not always well. A closer look there is quick.
            foreach (var title in tokens.Select(t => (Token: t, Wrong: Differences(t.Text.ToUpperInvariant(), "SESSION")))
                .Where(t => t.Wrong <= 3).OrderBy(t => t.Wrong).Take(3).Select(t => t.Token))
                if (await LocateBelowAsync(image, title) is { } small) return small;
        }
        return null;
    }

    async Task<Panel?> LocateBelowAsync(Bitmap image, OcrToken title)
    {
        float pitch = title.Box.Width / 3.6f;
        var area = Rectangle.Round(new RectangleF(title.Box.X - pitch, title.MidY - pitch * 1.2f, pitch * 13, pitch * 9));
        area.Intersect(new Rectangle(Point.Empty, image.Size));
        if (area.Width < 20 || area.Height < 20) return null;
        using var part = image.Clone(area, PixelFormat.Format32bppArgb);
        foreach (float target in new[] { TargetPitch, TargetPitch * 0.75f })
        {
            var tokens = await RecognizeAsync(part, Math.Clamp(target / pitch, 1, 8));
            if (Find(tokens.Select(t => t with { Box = new(t.Box.X + area.X, t.Box.Y + area.Y, t.Box.Width, t.Box.Height) }).ToList(), image.Size) is { } panel)
                return panel;
        }
        return null;
    }

    static Panel? Find(List<OcrToken> tokens, Size image)
    {
        foreach (var spm in tokens.Where(t => IsLabel(t, "SPM")))
        {
            // KPS sits exactly three rows above SPM, sharing its left edge.
            var kps = tokens.FirstOrDefault(t => IsLabel(t, "KPS")
                && t.Box.Y < spm.Box.Y
                && Math.Abs(t.Box.X - spm.Box.X) < spm.Box.Height);
            if (kps == null) continue;

            float pitch = (spm.MidY - kps.MidY) / 3;
            var area = Rectangle.Round(new RectangleF(
                spm.Box.X - pitch * 0.4f, kps.MidY - pitch * 3.4f, pitch * 11.7f, pitch * 8.2f));
            area.Intersect(new Rectangle(Point.Empty, image));
            return new Panel(area, pitch);
        }
        return null;
    }

    /// <summary>How many letters are wrong, missing or too many.</summary>
    static int Differences(string text, string word)
    {
        var row = Enumerable.Range(0, word.Length + 1).ToArray();
        for (int i = 1; i <= text.Length; i++)
        {
            int corner = row[0];
            row[0] = i;
            for (int j = 1; j <= word.Length; j++)
                (corner, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (text[i - 1] == word[j - 1] ? 0 : 1)));
        }
        return row[^1];
    }

    /// <summary>Returns null when the timer is unreadable. Unclear values are left out, not guessed.</summary>
    public async Task<Reading?> ReadAsync(Bitmap panelImage, float pitch)
    {
        // OCR occasionally skips a number at one size and finds it at another.
        float scale = Math.Clamp(TargetPitch / pitch, 1, 5);
        var reading = await ReadAtScaleAsync(panelImage, scale);
        return reading?.Spm != null ? reading : await ReadAtScaleAsync(panelImage, scale * 0.75f) ?? reading;
    }

    async Task<Reading?> ReadAtScaleAsync(Bitmap panelImage, float scale)
    {
        var tokens = await RecognizeAsync(panelImage, scale);
        var session = tokens.FirstOrDefault(t => IsLabel(t, "SESSION"));
        var spmLabel = tokens.FirstOrDefault(t => IsLabel(t, "SPM"));
        if (session == null || spmLabel == null) return null;

        // The enlarged image gives a finer row spacing than the one measured while locating.
        float finePitch = (spmLabel.MidY - session.MidY) / 5.73f;
        if (finePitch <= 0) return null;
        Task<string> ReadPart(OcrToken label, float offset, float width) => ReadBesideWordAsync(panelImage, spmLabel, finePitch,
            new RectangleF(label.Box.X + offset * finePitch, label.MidY - finePitch * 0.5f, width * finePitch, finePitch));

        var spm = ParseCount(TextRightOf(tokens, spmLabel)) ?? ParseCount(await ReadPart(spmLabel, 8.1f, 3f));
        var minutes = ParsePair(await ReadPart(session, 6.35f, 1.05f));
        var seconds = ParsePair(await ReadPart(session, 7.65f, 1.05f));
        if (minutes == null || seconds == null) return null;

        string Row(string name) => tokens.FirstOrDefault(t => IsLabel(t, name)) is { } label ? TextRightOf(tokens, label) : "";
        var shots = Regex.Match(Row("Accuracy"), @"^([\d,.]+)/([\d,.]+)\((\d{1,3}[.,]\d)?");
        int? hit = ParseCount(shots.Groups[1].Value), fired = ParseCount(shots.Groups[2].Value);
        var accuracy = ParseAccuracy(hit, fired, shots.Groups[3].Value);
        return new Reading(minutes.Value * 60 + seconds.Value, spm,
            ParseCount(Row("Count")), fired, accuracy,
            ParseDecimal(Row("KPS"), 1), ParseDecimal(Row("TTK"), 3), accuracy == null ? null : fired - hit);
    }

    // The panel shows accuracy twice, as "45/50" and "90.0 %". It only counts when both agree.
    static double? ParseAccuracy(int? hit, int? fired, string shown)
    {
        if (!(fired > 0) || !double.TryParse(shown.Replace(',', '.'), CultureInfo.InvariantCulture, out var percent)) return null;
        return Math.Abs(100.0 * hit.GetValueOrDefault(-1) / fired.Value - percent) < 0.11 ? percent : null;
    }

    // These are shown as whole numbers, so separators can only be thousands separators.
    static int? ParseCount(string text) =>
        Regex.IsMatch(text, @"^\d{1,3}([,.]\d{3})+$|^\d+$") && int.TryParse(Regex.Replace(text, "[,.]", ""), out int n) ? n : null;

    // Always shown with the same number of decimals, so anything else is a misread (such as a lost point).
    static double? ParseDecimal(string text, int decimals)
    {
        var m = Regex.Match(text, $@"^(\d+)[.,](\d{{{decimals}}})s?$");
        return m.Success ? double.Parse($"{m.Groups[1]}.{m.Groups[2]}", CultureInfo.InvariantCulture) : null;
    }

    static int? ParsePair(string text) => Regex.IsMatch(text, @"^[0-5]\d$") ? int.Parse(text) : null;

    /// <summary>
    /// Windows OCR silently drops text shaped like 00:00:04 and the occasional lone number, but
    /// reliably reads digits next to a word. So they are copied beside the panel's own "SPM:" label.
    /// </summary>
    async Task<string> ReadBesideWordAsync(Bitmap image, OcrToken word, float pitch, RectangleF from)
    {
        var wordFrom = RectangleF.Inflate(word.Box, pitch * 0.08f, pitch * 0.08f);
        if (!new RectangleF(PointF.Empty, image.Size).Contains(from)) return "";

        float zoom = TargetPitch / pitch;
        using var canvas = new Bitmap((int)(from.Width * zoom) + 267, 120, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.Clear(image.GetPixel((int)from.X, (int)from.Y));
            g.DrawImage(image, new RectangleF(36, 60 - wordFrom.Height * zoom / 2, wordFrom.Width * zoom, wordFrom.Height * zoom),
                wordFrom, GraphicsUnit.Pixel);
            g.DrawImage(image, new RectangleF(180, 60 - from.Height * zoom / 2, from.Width * zoom, from.Height * zoom),
                from, GraphicsUnit.Pixel);
        }

        foreach (var scale in new[] { 1, 0.75f, 1.25f })
        {
            var text = string.Concat((await RecognizeAsync(canvas, scale))
                .Where(t => t.Box.X > 150).OrderBy(t => t.Box.X).Select(t => t.Text));
            if (text.Length > 0 && text.All(c => char.IsAsciiDigit(c) || c is ',' or '.')) return text;
        }
        return "";
    }
    static string TextRightOf(IEnumerable<OcrToken> tokens, OcrToken label) => string.Concat(tokens
        .Where(t => t.Box.X > label.Box.Right && Math.Abs(t.MidY - label.MidY) < label.Box.Height * 0.7f)
        .OrderBy(t => t.Box.X).Select(t => t.Text));

    static bool IsLabel(OcrToken t, string name) =>
        t.Text.TrimEnd(':', '.', ';').Equals(name, StringComparison.OrdinalIgnoreCase);

    async Task<List<OcrToken>> RecognizeAsync(Bitmap image, float scale)
    {
        scale = Math.Min(scale, (float)OcrEngine.MaxImageDimension / Math.Max(image.Width, image.Height));
        int w = Math.Max(1, (int)(image.Width * scale)), h = Math.Max(1, (int)(image.Height * scale));
        using var scaled = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(scaled))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(image, new Rectangle(0, 0, w, h), new Rectangle(Point.Empty, image.Size), GraphicsUnit.Pixel);
        }

        var data = scaled.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var bytes = new byte[w * h * 4];
        System.Runtime.InteropServices.Marshal.Copy(data.Scan0, bytes, 0, bytes.Length);
        scaled.UnlockBits(data);

        using var soft = SoftwareBitmap.CreateCopyFromBuffer(
            bytes.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        var result = await _engine.RecognizeAsync(soft);
        return result.Lines.SelectMany(l => l.Words).Select(word =>
        {
            var b = word.BoundingRect;
            return new OcrToken(word.Text, new RectangleF(
                (float)b.X / scale, (float)b.Y / scale, (float)b.Width / scale, (float)b.Height / scale));
        }).ToList();
    }
}
