using System.IO.Compression;
using System.Text.Json;

namespace SweatKVK.Music;

/// <summary>
/// The user's songs. Each is one zip with song.wav, preset.json (what belongs to which intensity), cuts.json (the exact
/// places to cut at) and, if the preset has quiet parts, quiet.wav (the song without drums and bass up to the last of them). They may come from someone else, so everything in them is checked, and nothing is unpacked to disk.
/// </summary>
public static class SongArchive
{
    const long MostText = 5_000_000, MostSound = 1_000_000_000; // bytes

    public static string Folder => Path.Combine(Settings.Folder, "music");
    static string FileOf(string name) => Path.Combine(Folder, name + ".zip");

    public static List<string> Names() => !Directory.Exists(Folder) ? new()
        : Directory.GetFiles(Folder, "*.zip").Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The name a song would get, after checking all of it.</summary>
    /// <exception cref="InvalidDataException">Says what is wrong.</exception>
    public static string Check(string file)
    {
        var preset = Read(file).Preset;
        var name = string.Concat(preset.Name.Where(c => !Path.GetInvalidFileNameChars().Contains(c))).Trim(' ', '.');
        return name.Length is > 0 and <= 80 ? name : throw new InvalidDataException("The song has no usable name");
    }

    /// <summary>Copies a checked archive next to the settings.</summary>
    public static void Add(string file, string name)
    {
        if (Path.GetFullPath(file).Equals(Path.GetFullPath(FileOf(name)), StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(Folder);
        File.Copy(file, FileOf(name) + ".new", true);
        File.Move(FileOf(name) + ".new", FileOf(name), true);
    }

    public static void Remove(string name) => File.Delete(FileOf(name));

    public static (Preset Preset, CutTable Cuts, float[] Song, float[]? Quiet) Load(string name) => Read(FileOf(name));

    static (Preset Preset, CutTable Cuts, float[] Song, float[]? Quiet) Read(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        // Also when a whole folder was zipped.
        MemoryStream Part(string name, long most)
        {
            var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException($"There is no {name} in it");
            if (entry.Length > most) throw new InvalidDataException($"{name} is too large");
            var bytes = new byte[entry.Length]; // no more is read, whatever the file claims
            using var from = entry.Open();
            from.ReadExactly(bytes);
            return new MemoryStream(bytes);
        }
        string Text(string name) => new StreamReader(Part(name, MostText)).ReadToEnd();
        try
        {
            var preset = Preset.Parse(Text("preset.json"));
            if (preset.Follower == null) throw new InvalidDataException("preset.json: follower is missing");
            return (preset, CutTable.Parse(Text("cuts.json")), SongPlayer.ReadWav(Part("song.wav", MostSound)),
                preset.Follower.Quiet.Count > 0 ? SongPlayer.ReadWav(Part("quiet.wav", MostSound), "quiet.wav") : null);
        }
        catch (EndOfStreamException e) { throw new InvalidDataException("The file is damaged", e); }
        catch (JsonException e) { throw new InvalidDataException("cuts.json: " + e.Message, e); }
    }
}