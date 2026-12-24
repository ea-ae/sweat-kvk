using System.Buffers.Binary;

namespace SweatKVK;

/// <summary>How the SPM went over a finished run, from the file with its performance that KovaaK's saves next to the stats.</summary>
public static class RunPace
{
    /// <summary>The performance file for a stats file. Runs from before April 2026 may have none.</summary>
    public static string FileFor(string statsFile) => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(statsFile))!, "performances",
        Path.GetFileName(statsFile).Replace(" Stats.csv", " Performance.perf"));

    /// <summary>The SPM so far at about every second, or null if there is no such file or it can't be read.</summary>
    public static IReadOnlyList<(double Second, double Spm)>? Read(string file)
    {
        try { return File.Exists(file) ? Parse(File.ReadAllBytes(file)) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The pace of the best of these runs, oldest first, or null if it isn't known.</summary>
    public static IReadOnlyList<(double Second, double Spm)>? OfBest(IReadOnlyList<(string File, double Spm)> runs)
    {
        if (runs.Count == 0) return null;
        var best = runs.MaxBy(r => r.Spm);
        if (Read(FileFor(best.File)) is { } own) return own;
        return runs.Select(r => FileFor(r.File)).LastOrDefault(File.Exists) is { } other && Read(other) is { } pace ? Countdown(pace, best.Spm) : null;
    }

    /// <summary>
    /// The pace of the best run by that of another one, or null if it can't be told. In scenarios against the clock, the score only
    /// drops at an even rate, so every run has the same SPM at the same second and the best one just ends first.
    /// </summary>
    public static IReadOnlyList<(double Second, double Spm)>? Countdown(IReadOnlyList<(double Second, double Spm)> other, double best)
    {
        if (other.Count < 10) return null;
        static double Score((double Second, double Spm) at) => at.Spm * at.Second / 60;
        var (first, last) = (other[0], other[^1]);
        double rate = (Score(first) - Score(last)) / (last.Second - first.Second);
        if (!(rate > 0) || other.Any(p => Math.Abs(Score(first) - rate * (p.Second - first.Second) - Score(p)) > rate)) return null;
        var pace = other.TakeWhile(p => p.Spm >= best).ToList();
        return pace.Count >= 10 ? pace : null;
    }

    // A protocol buffer. Field 2 repeats: a time (1) with one of several values, of which 7 is the score gained since the last one.
    public static IReadOnlyList<(double Second, double Spm)>? Parse(byte[] file)
    {
        var pace = new List<(double, double)>();
        double score = 0;
        try
        {
            foreach (var (field, moment, _) in Fields(file))
            {
                if (field != 2) continue;
                double second = 0;
                foreach (var (kind, value, number) in Fields(moment))
                {
                    if (kind == 1) second = number;
                    if (kind != 7) continue;
                    foreach (var (part, _, gained) in Fields(value)) if (part == 1) score += gained;
                    if (second > 0) pace.Add((second, score * 60 / second));
                }
            }
        }
        catch (InvalidDataException) { return null; }
        return pace.Count > 0 ? pace : null;
    }

    static List<(int Field, byte[] Bytes, float Number)> Fields(byte[] message)
    {
        var fields = new List<(int, byte[], float)>();
        int at = 0;
        ulong Varint()
        {
            ulong value = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                byte next = Take(1)[0];
                value |= (ulong)(next & 0x7f) << shift;
                if (next < 0x80) return value;
            }
            throw new InvalidDataException();
        }
        ReadOnlySpan<byte> Take(ulong count)
        {
            if (count > (ulong)(message.Length - at)) throw new InvalidDataException();
            var taken = message.AsSpan(at, (int)count);
            at += (int)count;
            return taken;
        }
        while (at < message.Length)
        {
            ulong key = Varint();
            int field = (int)(key >> 3);
            switch (key & 7)
            {
                case 0: Varint(); break;
                case 1: Take(8); break;
                case 2: fields.Add((field, Take(Varint()).ToArray(), 0)); break;
                case 5: fields.Add((field, Array.Empty<byte>(), BinaryPrimitives.ReadSingleLittleEndian(Take(4)))); break;
                default: throw new InvalidDataException();
            }
        }
        return fields;
    }
}