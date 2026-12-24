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
    public static double? BestSpm(string folder, string scenario) => Spms(folder, scenario) is { Count: > 0 } spms ? spms.Max() : null;

    /// <summary>Final SPM of all finished runs of a scenario, oldest first.</summary>
    public static List<double> Spms(string folder, string scenario) => Runs(folder, scenario).Select(r => r.Spm).ToList();

    /// <summary>The stats file and final SPM of all finished runs of a scenario, oldest first.</summary>
    public static List<(string File, double Spm)> Runs(string folder, string scenario) => !Directory.Exists(folder) ? new() :
        Directory.EnumerateFiles(folder, "*Stats.csv").Where(f => ScenarioOf(f) == scenario).Order(StringComparer.Ordinal)
            .Select(f => (File: f, Spm: TryReadSpm(f))).Where(r => r.Spm != null).Select(r => (r.File, r.Spm!.Value)).ToList();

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

    /// <summary>How a finished run came out: when it ended, its final SPM and its accuracy. Null if the file can't be read.</summary>
    public static (DateTime End, double Spm, double? Accuracy)? Result(string file)
    {
        var stamp = FileName.Match(Path.GetFileName(file)).Groups["end"].Value;
        if (!DateTime.TryParseExact(stamp, "yyyy.MM.dd-HH.mm.ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)) return null;
        try
        {
            var csv = File.ReadAllText(file);
            if (ParseSpm(csv, stamp) is not { } spm) return null;
            bool counted = int.TryParse(Field(csv, "Hit Count"), out int hits) & int.TryParse(Field(csv, "Miss Count"), out int misses);
            return (end, spm, counted && hits + misses > 0 ? 100.0 * hits / (hits + misses) : null);
        }
        catch (IOException) { return null; }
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
