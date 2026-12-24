using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SweatKVK.Music;

/// <summary>How intense something is. A song has as many of them as it wants, from calm to intense.</summary>
public class Bucket
{
    /// <summary>The intensity from 0 to 100 at which it begins. It lasts until the next one.</summary>
    public required double From { get; set; }
    /// <summary>Only for people and the log.</summary>
    public string Name { get; set; } = "";
}

public class Track
{
    /// <summary>Where it is in the zip.</summary>
    public required string File { get; set; }
    /// <summary>Samples before the sound itself, which every mp3 starts with.</summary>
    public int Skip { get; set; }
}

/// <summary>A part of the song. It lasts until the next one.</summary>
public class Part
{
    public required double From { get; set; }
    /// <summary>Only for people.</summary>
    public string Name { get; set; } = "";
    /// <summary>Its number, counted from 1.</summary>
    public required int Bucket { get; set; }
    /// <summary>For a part that is meant for the end of a run: the bar line in it that should land there.</summary>
    public double? Peak { get; set; }
    /// <summary>No ending fits here.</summary>
    public bool NoEnd { get; set; }
    /// <summary>Bars of the round, from 1, on which an ending fits. All of them if null.</summary>
    public int[]? EndBars { get; set; }
}

/// <summary>The same place on another track, which makes it another bucket.</summary>
public class Alternative
{
    public required string Track { get; set; }
    public required double From { get; set; }
    public required double To { get; set; }
    public required int Bucket { get; set; }
    [JsonIgnore] public int FromBeat { get; internal set; }
    [JsonIgnore] public int ToBeat { get; internal set; }
}

/// <summary>A place where the song can go on somewhere else. The beat at the first is replaced by the one at the second.</summary>
public class Jump
{
    public required double From { get; set; }
    public required double To { get; set; }
    /// <summary>How good it sounds, from 0 to 100.</summary>
    public double Rating { get; set; } = 100;
    /// <summary>The exact places to cut at. The band plays a bit before or after the beat.</summary>
    public double? Leave { get; set; }
    public double? Land { get; set; }
    /// <summary>How much louder the song gets there, in dB.</summary>
    public double Gain { get; set; }
    /// <summary>How often it can be taken in a row, or null for any number.</summary>
    public int? Most { get; set; }
    /// <summary>Nobody has listened to it yet. Only for people.</summary>
    public bool Untested { get; set; }

    [JsonIgnore] public int FromBeat { get; internal set; }
    [JsonIgnore] public int ToBeat { get; internal set; }
    [JsonIgnore] public double LeaveAt { get; internal set; }
    [JsonIgnore] public double LandAt { get; internal set; }
    /// <summary>How much later than its beat the music is after the cut, in seconds.</summary>
    [JsonIgnore] public double Shift => LeaveAt - From - (LandAt - To);
}

/// <summary>Where the song can start from silence.</summary>
public class Start
{
    public required double At { get; set; }
    public string Track { get; set; } = Song.Main;
    /// <summary>For how many seconds at most it stays on that track while the wanted intensity isn't known.</summary>
    public double? Until { get; set; }
    /// <summary>Only for runs of at least so many seconds.</summary>
    public double? MinRun { get; set; }
    [JsonIgnore] public int Beat { get; internal set; }
}

public class Restart
{
    /// <summary>Where the song goes on. They take turns.</summary>
    public required double[] At { get; set; }
    /// <summary>Below this bucket it just plays on.</summary>
    public required int From { get; set; }
    [JsonIgnore] public int[] Beats { get; internal set; } = Array.Empty<int>();
}

public enum EndingOn { End, Best, Restart }

public class Ending
{
    public required EndingOn On { get; set; }
    /// <summary>The first and the last bucket that it is for. All if null.</summary>
    public int[]? Buckets { get; set; }
    /// <summary>Ranges of the song in seconds, one right after the other. Without any, the last chord rings out from where the song was.</summary>
    public double[][] Parts { get; set; } = Array.Empty<double[]>();
    /// <summary>For how many seconds the last sound rings out.</summary>
    public double Ring { get; set; }
    public double Volume { get; set; } = 1;

    public bool Fits(EndingOn on, int bucket) => On == on && (Buckets == null || bucket >= Buckets[0] && bucket <= Buckets[1]);
}

public class Limits
{
    public int BeatsBetweenJumps { get; set; } = 6;
}

/// <summary>
/// All there is to know about a song, as in its song.json. Only data. Times are seconds in
/// the main track. It may come from a stranger, so everything is checked, and there are limits to how much there can be.
/// </summary>
public class Song
{
    public const string Main = "main";
    /// <summary>Of song.json. Goes up with every change that makes songs from before unreadable, or new ones unreadable for apps from before.</summary>
    const int Newest = 2;
    const double Longest = 2400; // seconds
    // Far more than a song needs. A file could otherwise take up any amount of time while a game runs.
    const int MostBeats = 5000, MostParts = 500, MostJumps = 300, MostTracks = 4, MostPlaces = 50, MostText = 100;
    const double MostOff = 0.25; // seconds between a beat and its exact place

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // a typo would otherwise do nothing, silently
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) },
    };

    /// <summary>The version of the format, and not of the file.</summary>
    public required int Format { get; set; }
    public required string Title { get; set; }
    public string Artist { get; set; } = "";
    /// <summary>Who made the file.</summary>
    public string Author { get; set; } = "";
    /// <summary>Of the file. Only for people.</summary>
    public string Version { get; set; } = "";
    public required double Length { get; set; }
    public required int BeatsPerBar { get; set; }
    /// <summary>Bars in which the chords go round, counted from the first bar.</summary>
    public int BarsPerRound { get; set; } = 1;
    /// <summary>When every beat comes, and the end of the last bar.</summary>
    public required List<double> Beats { get; set; }
    public required Dictionary<string, Track> Tracks { get; set; }
    /// <summary>From calm to intense.</summary>
    public required List<Bucket> Buckets { get; set; }
    public required List<Part> Parts { get; set; }
    public List<Alternative> Alternatives { get; set; } = new();
    public required List<Jump> Jumps { get; set; }
    /// <summary>Beat, and the exact places to leave and to land there.</summary>
    public List<double[]> Exact { get; set; } = new();
    public required List<Start> Starts { get; set; }
    public Restart? Restart { get; set; }
    public required List<Ending> Endings { get; set; }
    /// <summary>The song has to jump away here at the latest.</summary>
    public required double Leave { get; set; }
    public Limits Limits { get; set; } = new();

    // Worked out from the above, for each beat
    double[] _leave = Array.Empty<double>(), _land = Array.Empty<double>();
    int[] _bucket = Array.Empty<int>(), _peak = Array.Empty<int>();
    bool[] _ends = Array.Empty<bool>();

    [JsonIgnore] public int LeaveBeat { get; private set; }

    /// <summary>The exact place to leave the song on a beat.</summary>
    public double LeaveAt(int beat) => _leave[beat];
    public double LandAt(int beat) => _land[beat];
    /// <summary>Of the main track.</summary>
    public int BucketAt(int beat) => _bucket[beat];
    /// <summary>The beat of the peak, in a part for the end, or -1 elsewhere.</summary>
    public int PeakOf(int beat) => _peak[beat];
    /// <summary>Whether an ending fits there.</summary>
    public bool EndsAt(int beat) => _ends[beat];

    /// <summary>The bucket that an intensity belongs to, counted from 1.</summary>
    public int BucketOf(double intensity)
    {
        int bucket = 1;
        while (bucket < Buckets.Count && intensity >= Buckets[bucket].From) bucket++;
        return bucket;
    }

    /// <summary>Where a bucket ends, which is where the next one begins.</summary>
    public double EndOf(int bucket) => bucket < Buckets.Count ? Buckets[bucket].From : 100;

    /// <summary>How far an intensity is outside of a bucket, or 0 within it. Nothing is too much for the hottest one.</summary>
    public double Distance(int bucket, double intensity) => Math.Max(0, Math.Max(Buckets[bucket - 1].From - intensity, bucket < Buckets.Count ? intensity - EndOf(bucket) : 0));

    /// <summary>Which beat comes at a time, counted from 0, or -1 if none does.</summary>
    public int BeatAt(double time)
    {
        int next = Beats.BinarySearch(time);
        if (next >= 0) return next;
        next = ~next;
        if (next < Beats.Count && Beats[next] - time < 0.005) return next;
        return next > 0 && time - Beats[next - 1] < 0.005 ? next - 1 : -1;
    }

    /// <exception cref="InvalidDataException">Says what is wrong, and where.</exception>
    public static Song Parse(string json)
    {
        Song song;
        try
        {
            CheckFormat(json);
            song = JsonSerializer.Deserialize<Song>(json, Json)!;
        }
        catch (JsonException e)
        {
            var missing = Regex.Match(e.Message, "missing required properties.*?: '(\\w+)'");
            var reason = missing.Success ? $"{missing.Groups[1].Value} is missing"
                : e.Message.Contains("could not be mapped") ? "unknown field"
                : e.Message.Contains("could not be converted") ? "not a possible value" : e.Message.Split(" Path:")[0].Split(" LineNumber:")[0];
            var place = e.Path?.TrimStart('$', '.');
            throw new InvalidDataException($"song.json, {(string.IsNullOrEmpty(place) ? "" : place + ", ")}line {e.LineNumber + 1}: {reason}", e);
        }
        song.Check();
        return song;
    }

    /// <summary>Before anything else, as a newer format may have fields that are unknown here.</summary>
    static void CheckFormat(string json)
    {
        using var all = JsonDocument.Parse(json, new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        Require(all.RootElement.ValueKind == JsonValueKind.Object, "song.json", "has to be one { }");
        Require(all.RootElement.TryGetProperty("format", out var format), "format", "is missing");
        int number = 0;
        Require(format.ValueKind == JsonValueKind.Number && format.TryGetInt32(out number) && number >= 1, "format", $"has to be {Newest}");
        if (number > Newest) throw new InvalidDataException("This song needs a newer version of SweatKVK");
        if (number < Newest) throw new InvalidDataException("This song was made for an older version of SweatKVK. Ask its author for a new one");
    }

    static void Require([DoesNotReturnIf(false)] bool ok, string place, string problem)
    {
        if (!ok) throw new InvalidDataException($"{place}: {problem}");
    }

    static bool Within(double value, double least, double most) => value >= least && value <= most; // false for NaN too

    static void CheckCount(string place, int count, int most) => Require(count <= most, place, $"there can't be more than {most}");

    void Check()
    {
        CheckTexts();
        Require(Within(Length, 1, Longest), "length", $"has to be from 1 to {Longest} seconds");
        CheckBeats();
        CheckTracks();
        LeaveBeat = CheckBeat("leave", Leave);
        CheckBuckets();
        CheckParts();
        CheckAlternatives();
        CheckExact();
        CheckJumps();
        CheckPeaks();
        CheckStarts();
        CheckEndings();
        Require(Limits.BeatsBetweenJumps is >= 0 and <= 16, "limits.beatsBetweenJumps", "has to be from 0 to 16");
    }

    void CheckTexts()
    {
        Require(Title.Trim() != "", "title", "is missing");
        foreach (var (name, text) in new[] { ("title", Title), ("artist", Artist), ("author", Author), ("version", Version) }) CheckText(name, text);
    }

    static void CheckText(string name, string text)
    {
        Require(text.Length <= MostText, name, $"can't be longer than {MostText} characters");
        // Nothing that breaks a line or turns the direction of the text, which could make it look like something else.
        Require(!text.Any(c => char.IsControl(c) || c is >= '\u2028' and <= '\u202E' or >= '\u2066' and <= '\u2069'), name, "can only have normal characters");
    }

    void CheckBeats()
    {
        Require(BeatsPerBar is >= 1 and <= 32, "beatsPerBar", "has to be from 1 to 32");
        Require(BarsPerRound is >= 1 and <= 64, "barsPerRound", "has to be from 1 to 64");
        CheckCount("beats", Beats.Count, MostBeats);
        Require(Beats.Count > BeatsPerBar && (Beats.Count - 1) % BeatsPerBar == 0, "beats", "there have to be whole bars, and the end of the last one");
        for (int i = 0; i < Beats.Count; i++)
            Require(Within(Beats[i], i == 0 ? 0 : Beats[i - 1] + 0.05, Length), $"beats[{i}]", "has to be at least 0.05 seconds after the beat before it and within the song");
    }

    void CheckTracks()
    {
        Require(Tracks.ContainsKey(Main), "tracks", $"there is no \"{Main}\"");
        CheckCount("tracks", Tracks.Count, MostTracks);
        foreach (var (name, track) in Tracks)
        {
            Require(track != null, $"tracks.{name}", "is empty");
            // Nothing outside of the zip, whatever the name says.
            Require(track.File.Length <= MostText && !track.File.Contains("..") && Regex.IsMatch(track.File, @"\Aaudio/[^/\\:*?""<>|\x00-\x1f]+\.(mp3|wav)\z", RegexOptions.IgnoreCase),
                $"tracks.{name}.file", "has to be audio/ and the name of an .mp3 or .wav");
            Require(track.Skip is >= 0 and <= 100_000, $"tracks.{name}.skip", "has to be from 0 to 100000");
        }
    }

    void CheckBuckets()
    {
        Require(Buckets.Count > 0, "buckets", "there are none");
        CheckCount("buckets", Buckets.Count, MostPlaces);
        for (int i = 0; i < Buckets.Count; i++)
        {
            var (bucket, place) = (Buckets[i], $"buckets[{i}]");
            Require(bucket != null, place, "is empty");
            if (i == 0) Require(bucket.From == 0, $"{place}.from", "the first one has to begin at 0");
            else Require(bucket.From > Buckets[i - 1].From && bucket.From < 100, $"{place}.from", "has to be above the one before it and below 100");
            CheckText($"{place}.name", bucket.Name);
        }
    }

    void CheckBucket(string place, int bucket) => Require(bucket >= 1 && bucket <= Buckets.Count, place, $"has to be from 1 to {Buckets.Count}");

    void CheckParts()
    {
        Require(Parts.Count > 0, "parts", "there are none");
        CheckCount("parts", Parts.Count, MostParts);
        (_bucket, _peak, _ends) = (new int[Beats.Count], new int[Beats.Count], new bool[Beats.Count]);
        Array.Fill(_peak, -1);
        for (int i = 0; i < Parts.Count; i++)
        {
            var (part, place) = (Parts[i], $"parts[{i}]");
            Require(part != null, place, "is empty");
            if (i == 0) Require(Within(part.From, 0, Beats[0] + 0.005), $"{place}.from", "the first part has to start at the first beat or before it");
            else CheckBarLine($"{place}.from", part.From);
            Require(i == 0 || part.From > Parts[i - 1].From, $"{place}.from", "has to be after the part before it");
            CheckBucket($"{place}.bucket", part.Bucket);
            Require(part.EndBars == null || part.EndBars.Length >= 1 && part.EndBars.Length <= BarsPerRound && part.EndBars.All(b => b >= 1 && b <= BarsPerRound),
                $"{place}.endBars", $"has to be bars of the round, from 1 to {BarsPerRound}. For none there is noEnd");
        }
        for (int beat = 0, i = 0; beat < Beats.Count; beat++)
        {
            while (i + 1 < Parts.Count && Parts[i + 1].From <= Beats[beat] + 0.005) i++;
            var part = Parts[i];
            _bucket[beat] = part.Bucket;
            // Where the song has to be left, it can always end too.
            _ends[beat] = beat % BeatsPerBar == 0 && !part.NoEnd
                && (beat >= LeaveBeat || part.EndBars == null || part.EndBars.Contains(beat / BeatsPerBar % BarsPerRound + 1));
        }
    }

    void CheckAlternatives()
    {
        CheckCount("alternatives", Alternatives.Count, MostParts);
        for (int i = 0; i < Alternatives.Count; i++)
        {
            var (part, place) = (Alternatives[i], $"alternatives[{i}]");
            Require(part != null, place, "is empty");
            Require(part.Track != Main && Tracks.ContainsKey(part.Track), $"{place}.track", $"has to be one of the tracks besides \"{Main}\"");
            (part.FromBeat, part.ToBeat) = (CheckBarLine($"{place}.from", part.From), CheckBarLine($"{place}.to", part.To));
            Require(part.FromBeat < part.ToBeat, place, "has to end after it starts");
            Require(!Alternatives.Take(i).Any(a => a.Track == part.Track && a.FromBeat < part.ToBeat && part.FromBeat < a.ToBeat), place, "there is another one at that place on that track");
            CheckBucket($"{place}.bucket", part.Bucket);
        }
    }

    void CheckExact()
    {
        CheckCount("exact", Exact.Count, MostBeats);
        (_leave, _land) = (Beats.ToArray(), Beats.ToArray());
        for (int i = 0; i < Exact.Count; i++)
        {
            var place = $"exact[{i}]";
            Require(Exact[i] is { Length: 3 }, place, "has to be a beat, the place to leave and the place to land");
            int beat = CheckBeat(place, Exact[i][0]);
            CheckClose(place, Exact[i][1], beat);
            CheckClose(place, Exact[i][2], beat);
            (_leave[beat], _land[beat]) = (Exact[i][1], Exact[i][2]);
        }
    }

    void CheckClose(string place, double time, int beat) =>
        Require(Within(time, Math.Max(0, Beats[beat] - MostOff), Math.Min(Length, Beats[beat] + MostOff)), place, "has to be within 0.25 seconds of its beat");

    void CheckJumps()
    {
        CheckCount("jumps", Jumps.Count, MostJumps);
        for (int i = 0; i < Jumps.Count; i++)
        {
            var (jump, place) = (Jumps[i], $"jumps[{i}]");
            Require(jump != null, place, "is empty");
            (jump.FromBeat, jump.ToBeat) = (CheckBeat($"{place}.from", jump.From), CheckBeat($"{place}.to", jump.To));
            Require(jump.FromBeat != jump.ToBeat && (jump.ToBeat - jump.FromBeat) % BeatsPerBar == 0, place, "has to land on the same beat of another bar");
            Require(Within(jump.Rating, 0, 100), $"{place}.rating", "has to be from 0 to 100");
            Require(Within(jump.Gain, -24, 24), $"{place}.gain", "has to be from -24 to 24");
            Require(jump.Most is null or > 0, $"{place}.most", "has to be above 0");
            (jump.LeaveAt, jump.LandAt) = (jump.Leave ?? _leave[jump.FromBeat], jump.Land ?? _land[jump.ToBeat]);
            CheckClose($"{place}.leave", jump.LeaveAt, jump.FromBeat);
            CheckClose($"{place}.land", jump.LandAt, jump.ToBeat);
        }
        Require(Jumps.Any(j => j.FromBeat == LeaveBeat && j.ToBeat < LeaveBeat), "leave", "no jump goes back from there");
    }

    void CheckPeaks()
    {
        for (int i = 0; i < Parts.Count; i++)
        {
            if (Parts[i].Peak is not { } peak) continue;
            var place = $"parts[{i}].peak";
            int from = i == 0 ? 0 : BeatAt(Parts[i].From), to = i + 1 < Parts.Count ? BeatAt(Parts[i + 1].From) : Beats.Count, beat = CheckBeforeLeave(place, CheckBarLine(place, peak));
            Require(beat > from && beat < to, place, "has to be within the part, after its first beat");
            Array.Fill(_peak, beat, from, to - from);
            _ends[beat] = true;
        }
    }

    void CheckStarts()
    {
        Require(Starts.Count > 0, "starts", "there are none");
        CheckCount("starts", Starts.Count, MostPlaces);
        for (int i = 0; i < Starts.Count; i++)
        {
            var (start, place) = (Starts[i], $"starts[{i}]");
            Require(start != null, place, "is empty");
            start.Beat = CheckPlace($"{place}.at", CheckBeat($"{place}.at", start.At));
            Require(start.Track == Main || Alternatives.Any(a => a.Track == start.Track && start.Beat >= a.FromBeat && start.Beat < a.ToBeat),
                $"{place}.track", "there is no alternative on that track at that place");
            Require(start.Until == null || Within(start.Until.Value, 0, Longest), $"{place}.until", $"has to be from 0 to {Longest}");
            Require(start.MinRun == null || Within(start.MinRun.Value, 0, 1e6), $"{place}.minRun", "can't be negative");
        }
        if (Restart == null) return;
        Require(Restart.At.Length > 0, "restart.at", "there are none");
        CheckCount("restart.at", Restart.At.Length, MostPlaces);
        CheckBucket("restart.from", Restart.From);
        Restart.Beats = Restart.At.Select((at, i) => CheckPlace($"restart.at[{i}]", CheckBarLine($"restart.at[{i}]", at))).ToArray();
    }

    /// <summary>Where the song can begin at any time.</summary>
    int CheckPlace(string place, int beat)
    {
        CheckBeforeLeave(place, beat);
        Require(_peak[beat] < 0, place, "can't be in a part for the end");
        return beat;
    }

    int CheckBeforeLeave(string place, int beat)
    {
        Require(beat < LeaveBeat, place, "has to be before leave");
        return beat;
    }

    void CheckEndings()
    {
        CheckCount("endings", Endings.Count, MostPlaces);
        for (int i = 0; i < Endings.Count; i++)
        {
            var (ending, place) = (Endings[i], $"endings[{i}]");
            Require(ending != null, place, "is empty");
            Require(ending.Buckets == null || ending.Buckets is [>= 1, _] && ending.Buckets[0] <= ending.Buckets[1] && ending.Buckets[1] <= Buckets.Count, $"{place}.buckets",
                $"has to be the first and the last bucket, from 1 to {Buckets.Count}");
            CheckCount($"{place}.parts", ending.Parts.Length, MostPlaces);
            Require(ending.Parts.All(p => p is { Length: 2 } && p[0] >= 0 && p[0] < p[1] && p[1] <= Length), $"{place}.parts", "each has to be a from and a to within the song");
            Require(Within(ending.Ring, 0, 60), $"{place}.ring", "has to be from 0 to 60");
            Require(Within(ending.Volume, 0, 4), $"{place}.volume", "has to be from 0 to 4");
        }
        Require(Endings.Any(e => e.On == EndingOn.End && e.Buckets == null), "endings", "there has to be one on \"end\" without buckets");
    }

    int CheckBeat(string place, double time)
    {
        int beat = BeatAt(time);
        Require(beat >= 0, place, "there is no beat at that time");
        return beat;
    }

    int CheckBarLine(string place, double time)
    {
        int beat = CheckBeat(place, time);
        Require(beat % BeatsPerBar == 0, place, "has to be the first beat of a bar");
        return beat;
    }
}
