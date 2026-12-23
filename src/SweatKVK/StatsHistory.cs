using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SweatKVK;

/// <summary>Read-only access to the files KovaaK's saves: the stats of each run, and which scenario is loaded.</summary>
public static class StatsHistory
{
    static readonly Regex FileName = new(
        @"^(?<name>.+) - Challenge - (?<end>\d{4}\.\d\d\.\d\d-\d\d\.\d\d\.\d\d) Stats\.csv$");

    /// <summary>The stats folder of the Steam install, or null if there is none.</summary>
    public static string? FindFolder()
    {
        if (Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is not string steam) return null;
        var libraries = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            libraries.AddRange(Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"")
                .Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
        return libraries.Select(l => StatsIn(Path.Combine(l, "steamapps", "common", "FPSAimTrainer"))).FirstOrDefault(s => s != null);
    }

    /// <summary>The stats folder for whichever level of the game's folder was picked, or null if it isn't KovaaK's.</summary>
    public static string? StatsIn(string picked)
    {
        // The game makes the stats folder after the first run, so it may not exist yet.
        if (Path.GetFileName(Path.TrimEndingDirectorySeparator(picked)).Equals("stats", StringComparison.OrdinalIgnoreCase))
            return Directory.Exists(picked) ? picked : null;
        foreach (var folder in new[] { Path.Combine(picked, "FPSAimTrainer"), picked })
            if (Directory.Exists(Path.Combine(folder, "stats")) || Directory.Exists(Path.Combine(folder, "Content", "Paks")))
                return Path.Combine(folder, "stats");
        return null;
    }

    public static string SessionFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FPSAimTrainer", "Saved", "SaveGames", "session.sav");

    /// <summary>The scenario the game has loaded, from its session file, or null if that can't be told.</summary>
    public static string? LoadedScenario(string sessionFile)
    {
        try
        {
            // Shared, so the game can still write or replace it.
            using var file = new FileStream(sessionFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var copy = new MemoryStream();
            file.CopyTo(copy);
            return ParseLoadedScenario(copy.ToArray());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // Unreal's save format: name, type, 8-byte size, 1 flag byte, then the length and text (negative length: UTF-16).
    public static string? ParseLoadedScenario(byte[] save)
    {
        var header = "\0ScenarioName\0\x0c\0\0\0StrProperty\0"u8;
        int at = save.AsSpan().IndexOf(header);
        if (at < 0) return null;
        at += header.Length + 9;
        if (at + 4 > save.Length) return null;
        int length = BitConverter.ToInt32(save, at);
        long bytes = length < 0 ? -2L * length : length;
        if (bytes == 0 || at + 4 + bytes > save.Length) return null;
        var text = (length < 0 ? Encoding.Unicode : Encoding.UTF8).GetString(save, at + 4, (int)bytes).TrimEnd('\0');
        return text.Length > 0 ? text : null;
    }

    public static string? ScenarioOf(string path)
    {
        var m = FileName.Match(Path.GetFileName(path));
        return m.Success ? m.Groups["name"].Value : null;
    }

    /// <summary>The scenario of the last finished run.</summary>
    public static string? LastPlayed(string folder) => !Directory.Exists(folder) ? null :
        Directory.EnumerateFiles(folder, "*Stats.csv")
            .Select(f => FileName.Match(Path.GetFileName(f))).Where(m => m.Success)
            .MaxBy(m => m.Groups["end"].Value, StringComparer.Ordinal)?.Groups["name"].Value;

    /// <summary>
    /// Highest final SPM of all finished runs of a scenario, or null if there are none. The game's own TopScores.sav isn't
    /// used: it has no run lengths, and sometimes lists another scenario's score.
    /// </summary>
    public static double? BestSpm(string folder, string scenario) => !Directory.Exists(folder) ? null :
        Directory.EnumerateFiles(folder, "*Stats.csv").Where(f => ScenarioOf(f) == scenario).Max(TryReadSpm);

    /// <summary>All finished runs of a scenario that lasts so many seconds, oldest first.</summary>
    public static List<Music.PastRun> Runs(string folder, string scenario, double length = 60) => !Directory.Exists(folder) ? new() :
        Directory.EnumerateFiles(folder, "*Stats.csv").Where(f => ScenarioOf(f) == scenario).Select(TryReadRun).OfType<Music.PastRun>()
            .Where(r => r.Kills.LastOrDefault() <= length + 1).OrderBy(r => r.Stamp, StringComparer.Ordinal).ToList();

    static Music.PastRun? TryReadRun(string path)
    {
        try { return ParseRun(File.ReadAllText(path), FileName.Match(Path.GetFileName(path)).Groups["end"].Value); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static readonly Regex StartLine = new(@"^Challenge Start:,([\d:.]+)", RegexOptions.Multiline),
        ScoreLine = new(@"^Score:,([\d.]+)", RegexOptions.Multiline),
        KillLine = new(@"^\d+,(\d\d:\d\d:\d\d\.\d+),", RegexOptions.Multiline);

    /// <returns>Null if the file says too little.</returns>
    public static Music.PastRun? ParseRun(string csv, string stamp)
    {
        var inv = CultureInfo.InvariantCulture;
        if (!TimeSpan.TryParse(StartLine.Match(csv).Groups[1].Value, inv, out var start)) return null;
        if (!double.TryParse(ScoreLine.Match(csv).Groups[1].Value, NumberStyles.Float, inv, out var score)) return null;
        var kills = new List<double>();
        foreach (Match line in KillLine.Matches(csv))
            if (TimeSpan.TryParse(line.Groups[1].Value, inv, out var at)) kills.Add(((at - start).TotalSeconds + 86400) % 86400); // may cross midnight
        return new(stamp, score, kills.Order().ToArray());
    }

    /// <summary>How many seconds a scenario's runs last, or null if the last ones differ or there are none.</summary>
    public static double? RunLength(string folder, string scenario)
    {
        if (!Directory.Exists(folder)) return null;
        var lengths = Directory.EnumerateFiles(folder, "*Stats.csv").Where(f => ScenarioOf(f) == scenario).OrderDescending(StringComparer.Ordinal).Take(3).Select(f =>
        {
            try { return ParseSeconds(File.ReadAllText(f), FileName.Match(Path.GetFileName(f)).Groups["end"].Value); }
            catch (IOException) { return null; }
        }).OfType<double>().ToList();
        return lengths.Count > 0 && lengths.Max() - lengths.Min() <= 1 ? lengths.Min() : null; // saving can take it into the next second
    }

    static double? TryReadSpm(string path)
    {
        try
        {
            var end = FileName.Match(Path.GetFileName(path)).Groups["end"].Value;
            return ParseSpm(File.ReadAllText(path), end);
        }
        catch (IOException) { return null; }
    }

    public static double? ParseSpm(string csv, string endStamp) =>
        double.TryParse(Field(csv, "Score"), NumberStyles.Float, CultureInfo.InvariantCulture, out var score) && ParseSeconds(csv, endStamp) is { } seconds
            ? score * 60 / seconds : null;

    static string? Field(string csv, string name)
    {
        var m = Regex.Match(csv, $@"^{Regex.Escape(name)}:,(.*?)\r?$", RegexOptions.Multiline);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>How long a run lasted, without pauses.</summary>
    static double? ParseSeconds(string csv, string endStamp)
    {
        var inv = CultureInfo.InvariantCulture;
        if (!TimeSpan.TryParse(Field(csv, "Challenge Start"), inv, out var start)) return null;
        if (!DateTime.TryParseExact(endStamp, "yyyy.MM.dd-HH.mm.ss", inv, DateTimeStyles.None, out var end)) return null;
        double.TryParse(Field(csv, "Pause Duration"), NumberStyles.Float, inv, out var paused);

        var seconds = (end.TimeOfDay - start).TotalSeconds;
        if (seconds < 0) seconds += 86400; // run crossed midnight
        // The file name only has whole seconds, so round to undo the lost fraction.
        seconds = Math.Ceiling(seconds - paused);
        return seconds >= 1 ? seconds : null;
    }
}
