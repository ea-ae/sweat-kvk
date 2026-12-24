using System.IO.Compression;
using System.Text.RegularExpressions;

namespace SweatKVK.Music;

/// <summary>
/// The user's songs. Each is one zip with song.json, which describes it, and the tracks that this names. They may come from a
/// stranger, so everything in them is checked, only those files are looked at, and nothing is unpacked to disk.
/// </summary>
public static class SongArchive
{
    const string Text = "song.json";
    const long MostText = 2_000_000, MostMp3 = 200_000_000, MostZip = 1_000_000_000; // bytes
    const long MostSamples = 200_000_000; // of all tracks together, 37 minutes. In memory they take 4 bytes each
    const int MostName = 80;

    public static string Folder => Path.Combine(Settings.Folder, "music");
    static string FileOf(string name) => Path.Combine(Folder, name + ".zip");

    public static List<string> Names() => !Directory.Exists(Folder) ? new()
        : Directory.GetFiles(Folder, "*.zip").Select(f => Path.GetFileNameWithoutExtension(f)).Order(StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The name a song would get, after checking all of it.</summary>
    /// <exception cref="InvalidDataException">Says what is wrong.</exception>
    public static string Check(string file, string? password = null) => NameFor(Read(file, password).Song.Title);

    /// <summary>A title as the name of a file, which can't lead anywhere else.</summary>
    /// <exception cref="InvalidDataException">Nothing of it is left.</exception>
    public static string NameFor(string title)
    {
        var name = string.Concat(title.Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
        if (name.Length > MostName) name = name[..(char.IsHighSurrogate(name[MostName - 1]) ? MostName - 1 : MostName)];
        name = name.Trim(' ', '.');
        // Windows has devices of these names, with any ending.
        if (Regex.IsMatch(name, @"\A(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(COM|LPT)[0-9\u00B9\u00B2\u00B3])\s*(\.|\z)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) name = "_" + name;
        return name != "" ? name : throw new InvalidDataException("title: has nothing that a file could be named after");
    }

    /// <summary>Copies a checked archive next to the settings, without its password.</summary>
    public static void Add(string file, string name, string? password = null)
    {
        if (Same(file, FileOf(name))) return;
        Directory.CreateDirectory(Folder);
        Copy(file, FileOf(name), password, null);
    }

    /// <param name="password">For the new file, or null for none.</param>
    public static void Export(string name, string file, string? password)
    {
        if (Same(file, FileOf(name))) throw new IOException("The app keeps the song there. Choose another place.");
        Copy(FileOf(name), file, null, password);
    }

    static bool Same(string a, string b) => Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    public static bool HasPassword(string file)
    {
        using var zip = Open(file);
        return zip.Entries.Any(e => e.IsEncrypted);
    }

    /// <summary>Copies a song's own files into a new one, with another password or none.</summary>
    public static void Copy(string file, string to, string? password, string? newPassword)
    {
        var unfinished = to + ".new";
        try
        {
            using (var from = Open(file))
            {
                var text = Part(from, Text, MostText, password);
                var files = Song.Parse(TextOf(text)).Tracks.Values.Select(t => t.File).Distinct(StringComparer.OrdinalIgnoreCase);
                using var zip = new ZipArchive(File.Create(unfinished), ZipArchiveMode.Create);
                Put(Text, text);
                foreach (var name in files) Put(name, Part(from, name, MostFor(name), password));

                void Put(string name, byte[] bytes)
                {
                    var level = IsMp3(name) ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                    var entry = newPassword == null ? zip.CreateEntry(name, level) : zip.CreateEntry(name, level, newPassword, ZipEncryptionMethod.Aes256);
                    using var part = entry.Open();
                    part.Write(bytes);
                }
            }
            File.Move(unfinished, to, true);
        }
        finally { File.Delete(unfinished); }
    }

    static bool IsMp3(string name) => name.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);
    static long MostFor(string name) => IsMp3(name) ? MostMp3 : MostSamples * 4 + 1000;
    static string TextOf(byte[] bytes) => new StreamReader(new MemoryStream(bytes)).ReadToEnd();

    static ZipArchive Open(string file)
    {
        if (new FileInfo(file).Length > MostZip) throw new InvalidDataException("The file is too large");
        return ZipFile.OpenRead(file);
    }

    static byte[] Part(ZipArchive zip, string name, long most, string? password)
    {
        // A whole folder may have been zipped. Then all of the song is in there.
        static string PathOf(ZipArchiveEntry e) => e.FullName.Replace('\\', '/');
        var top = zip.Entries.Select(PathOf).Where(p => p.Equals(Text, StringComparison.OrdinalIgnoreCase) || p.EndsWith("/" + Text, StringComparison.OrdinalIgnoreCase)).MinBy(p => p.Length)
            ?? throw new InvalidDataException($"There is no {Text} in it");
        var path = top[..^Text.Length] + name;
        var entry = zip.Entries.FirstOrDefault(e => PathOf(e).Equals(path, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException($"There is no {name} in it");
        if (entry.Length > most) throw new InvalidDataException($"{name} is too large");
        // Nothing can be packed this tightly, so it isn't worth the memory to try.
        if (entry.Length / 1100 > entry.CompressedLength) throw new InvalidDataException("The file is damaged");
        var bytes = new byte[entry.Length]; // no more is read, whatever the file claims
        try
        {
            using var from = entry.IsEncrypted && !string.IsNullOrEmpty(password) ? entry.Open(password) : entry.Open();
            from.ReadExactly(bytes);
        }
        catch (EndOfStreamException e) { throw new InvalidDataException("The file is damaged", e); }
        catch (System.Security.Cryptography.CryptographicException e) { throw new InvalidDataException("The file is damaged", e); }
        catch (NotSupportedException e) { throw new InvalidDataException("The file is packed in a way that Windows can't read", e); }
        return bytes;
    }

    public static void Remove(string name) => File.Delete(FileOf(name));

    public static (Song Song, Dictionary<string, float[]> Tracks) Load(string name) => Read(FileOf(name), null);

    static (Song Song, Dictionary<string, float[]> Tracks) Read(string file, string? password)
    {
        using var zip = Open(file);
        var song = Song.Parse(TextOf(Part(zip, Text, MostText, password)));
        var tracks = new Dictionary<string, float[]>();
        long left = MostSamples;
        foreach (var (name, track) in song.Tracks)
        {
            var bytes = Part(zip, track.File, MostFor(track.File), password);
            var sound = IsMp3(track.File) ? Mp3.Read(bytes, track.File, left) : SongPlayer.ReadWav(new MemoryStream(bytes), track.File, left);
            left -= sound.Length;
            tracks[name] = track.Skip == 0 ? sound : sound[Math.Min(track.Skip * 2, sound.Length)..];
            // A second less doesn't matter, as the last one is hardly ever played.
            double needed = name == Song.Main ? song.Length : song.Alternatives.Where(a => a.Track == name).Select(a => a.To).DefaultIfEmpty(0).Max();
            if (tracks[name].Length / 2.0 / SongPlayer.Rate < needed - 1) throw new InvalidDataException($"tracks.{name}: the sound is shorter than song.json says");
        }
        return (song, tracks);
    }
}
