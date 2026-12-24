using System.IO.Compression;
using System.Text.Json;
using SweatKVK.Music;
using Xunit;

/// <summary>Song files: what is right, what is refused, and how they are kept.</summary>
public class SongFileTests
{
    // 16 bars of 2 seconds: calm, then loud from 16 on.
    internal const string Text = """
        { // a comment
          "format": 3, "title": "Test", "length": 33, "beatsPerBar": 4, "barsPerRound": 4,
          "beats": [BEATS],
          "tracks": { "main": { "file": "audio/song.wav" }, "quiet": { "file": "audio/quiet.wav" } },
          "parts": [{ "from": 0, "name": "Calm", "intensity": [40, 80.5] }, { "from": 16, "intensity": [80.5, 100], "peak": 20, "endBars": [1, 3] }],
          "alternatives": [{ "track": "quiet", "from": 0, "to": 16, "intensity": [0, 40] }],
          "jumps": [{ "from": 30, "to": 18, "leave": 29.99, "land": 18.01, "gain": 0.5 }, { "from": 14, "to": 2 }],
          "exact": [[2, 2.01, 2.02], [30, 30.03, 30.04]],
          "starts": [{ "at": 2 }],
          "endings": [{ "on": "end", "intensity": [0, 40], "ring": 2.5 }, { "on": "end", "parts": [[31, 32.5]] }],
          "leave": 30, // and a trailing comma
        }
        """;

    static string Json(string from = "", string to = "") =>
        (from == "" ? Text : Text.Contains(from) ? Text.Replace(from, to) : throw new ArgumentException(from)).Replace("BEATS", string.Join(", ", Enumerable.Range(0, 65).Select(i => FormattableString.Invariant($"{i * 0.5}"))));

    static string Problem(string from, string to) => Assert.Throws<InvalidDataException>(() => Song.Parse(Json(from, to))).Message;

    [Fact]
    public void Everything_in_it_is_read()
    {
        var song = Song.Parse(Json());
        Assert.Equal(("Test", "", 60), (song.Title, song.Artist, song.LeaveBeat));
        Assert.Equal((29.99, 18.01), (song.Jumps[0].LeaveAt, song.Jumps[0].LandAt)); // its own places come first
        Assert.Equal((14, 2.02), (song.Jumps[1].LeaveAt, song.Jumps[1].LandAt));     // then those of the beat
        Assert.Equal(6, song.Limits.BeatsBetweenJumps);
        Assert.Equal(new[] { 40, 40, 80.5, 80.5 }, new[] { 0, 31, 32, 63 }.Select(b => song.PartAt(b).Least));
        Assert.Equal((0, 40.0, "Calm"), (song.Alternatives[0].Least, song.Alternatives[0].Most, song.Parts[0].Name));
        Assert.Equal(new[] { "ring", "parts", "parts" }, new Place[] { song.Alternatives[0], song.Parts[0], song.Parts[1] }.Select(p => song.Endings.Find(e => e.Fits(EndingOn.End, p))!.Parts.Length == 0 ? "ring" : "parts"));
        Assert.Equal(new[] { -1, 40, 40 }, new[] { 31, 32, 63 }.Select(song.PeakOf));
        Assert.Equal(new[] { 32, 40, 48, 56, 60 }, Enumerable.Range(32, 29).Where(song.EndsAt)); // bars 1 and 3, and where it has to leave
    }

    [Theory]
    [InlineData("\"format\": 3", "\"format\": 4, \"new\": true", "This song needs a newer version of SweatKVK")]
    [InlineData("\"format\": 3", "\"format\": 2, \"buckets\": 5", "This song was made for an older version of SweatKVK. Ask its author for a new one")]
    [InlineData("\"format\": 3,", "", "format: is missing")]
    [InlineData("\"format\": 3", "\"format\": 0", "format: has to be 3")]
    [InlineData("\"format\": 3", "\"format\": 3, \"license\": \"\"", "license, line 2: unknown field")]
    [InlineData("\"format\": 3", "\"format\": 3, \"$type\": \"System.Object\"", "unknown field")]
    [InlineData("\"title\": \"Test\"", "\"title\": \" \"", "title: is missing")]
    [InlineData("\"title\": \"Test\", ", "", "title is missing")]
    [InlineData("\"title\": \"Test\"", "\"title\": \"a\\nb\"", "title: can only have normal characters")]
    [InlineData("\"title\": \"Test\"", "\"title\": \"a\\u202Egpj\"", "title: can only have normal characters")]
    [InlineData("\"length\": 33", "\"length\": 1e999", "length: ")]
    [InlineData("\"length\": 33", "\"length\": 20", "beats[41]: ")]
    [InlineData("\"length\": 33", "\"length\": \"33\"", "length, line 2: not a possible value")]
    [InlineData("\"beatsPerBar\": 4", "\"beatsPerBar\": 5", "beats: there have to be whole bars")]
    [InlineData("\"beatsPerBar\": 4", "\"beatsPerBar\": 0", "beatsPerBar: ")]
    [InlineData("\"main\"", "\"Main\"", "tracks: there is no \"main\"")]
    [InlineData("audio/quiet.wav", "../quiet.wav", "tracks.quiet.file: ")]
    [InlineData("audio/quiet.wav", "audio/../quiet.wav", "tracks.quiet.file: ")]
    [InlineData("audio/quiet.wav", "audio/..\\\\quiet.wav", "tracks.quiet.file: ")]
    [InlineData("audio/quiet.wav", "C:/audio/quiet.wav", "tracks.quiet.file: ")]
    [InlineData("audio/quiet.wav", "/audio/quiet.wav", "tracks.quiet.file: ")]
    [InlineData("audio/quiet.wav", "audio/quiet.exe", "tracks.quiet.file: ")]
    [InlineData("audio/quiet.wav", "audio/quiet.exe\\n.wav", "tracks.quiet.file: ")]
    [InlineData("\"from\": 0, \"name\"", "\"from\": 1, \"name\"", "parts[0].from: ")]
    [InlineData("{ \"from\": 0, \"name\": \"Calm\", \"intensity\": [40, 80.5] }", "null", "parts[0]: is empty")]
    [InlineData("\"from\": 16, \"intensity\"", "\"from\": 16.5, \"intensity\"", "parts[1].from: has to be the first beat of a bar")]
    [InlineData("\"from\": 16, \"intensity\"", "\"from\": 16.2, \"intensity\"", "parts[1].from: there is no beat at that time")]
    [InlineData("[80.5, 100]", "[80.5, 101]", "parts[1].intensity: has to be the lowest and the highest one, from 0 to 100")]
    [InlineData("[80.5, 100]", "[-1, 100]", "parts[1].intensity: ")]
    [InlineData("[80.5, 100]", "[80.5, 80]", "parts[1].intensity: ")]
    [InlineData("[80.5, 100]", "[80.5]", "parts[1].intensity: ")]
    [InlineData("[80.5, 100]", "null", "parts[1]")]
    [InlineData("[80.5, 100]", "80.5", "parts[1].intensity, line 5: not a possible value")]
    [InlineData("\"intensity\": [80.5, 100]", "\"bucket\": 3", "parts[1].bucket, line 5: unknown field")]
    [InlineData("\"intensity\": [80.5, 100], ", "", "parts[1], line 5: intensity is missing")]
    [InlineData("\"to\": 16, \"intensity\": [0, 40]", "\"to\": 16, \"intensity\": [50, 40]", "alternatives[0].intensity: ")]
    [InlineData("\"Calm\"", "\"Ca\\nlm\"", "parts[0].name: can only have normal characters")]
    [InlineData("\"peak\": 20", "\"peak\": 16", "parts[1].peak: has to be within the part")]
    [InlineData("\"peak\": 20", "\"peak\": 14", "parts[1].peak: has to be within the part")]
    [InlineData("\"peak\": 20", "\"peak\": 20.5", "parts[1].peak: has to be the first beat of a bar")]
    [InlineData("\"peak\": 20", "\"peak\": 30", "parts[1].peak: has to be before leave")]
    [InlineData("{ \"at\": 2 }", "{ \"at\": 18 }", "starts[0].at: can't be in a part for the end")]
    [InlineData("\"starts\"", "\"restart\": { \"at\": [2], \"from\": 101 }, \"starts\"", "restart.from: ")]
    [InlineData("\"starts\"", "\"restart\": { \"at\": [18], \"from\": 3 }, \"starts\"", "restart.at[0]: can't be in a part for the end")]
    [InlineData("\"end\", \"intensity\": [0, 40]", "\"end\", \"intensity\": [0, 400]", "endings[0].intensity: ")]
    [InlineData("\"end\", \"intensity\": [0, 40]", "\"end\", \"intensity\": [2, 1]", "endings[0].intensity: ")]
    [InlineData("\"endBars\": [1, 3]", "\"endBars\": [5]", "parts[1].endBars: ")]
    [InlineData("\"track\": \"quiet\"", "\"track\": \"main\"", "alternatives[0].track: ")]
    [InlineData("\"to\": 16, \"intensity\"", "\"to\": 0, \"intensity\"", "alternatives[0]: has to end after it starts")]
    [InlineData("\"from\": 14, \"to\": 2", "\"from\": 14, \"to\": 2.5", "jumps[1]: has to land on the same beat of another bar")]
    [InlineData("\"from\": 14, \"to\": 2", "\"from\": 14", "jumps[1], line 7: to is missing")]
    [InlineData("\"from\": 14, \"to\": 2", "\"from\": 14, \"to\": 2, \"raiting\": 5", "jumps[1].raiting, line 7: unknown field")]
    [InlineData("\"from\": 14, \"to\": 2", "\"from\": 14, \"to\": 2, \"rating\": 101", "jumps[1].rating: ")]
    [InlineData("\"from\": 14, \"to\": 2", "\"from\": 14, \"to\": 2, \"most\": 0", "jumps[1].most: ")]
    [InlineData("\"leave\": 29.99", "\"leave\": 28", "jumps[0].leave: has to be within 0.25 seconds of its beat")]
    [InlineData("\"gain\": 0.5", "\"gain\": 90", "jumps[0].gain: ")]
    [InlineData("[2, 2.01, 2.02]", "[2, 2.01]", "exact[0]: ")]
    [InlineData("[{ \"at\": 2 }]", "[]", "starts: there are none")]
    [InlineData("{ \"at\": 2 }", "{ \"at\": 2, \"track\": \"other\" }", "starts[0].track: ")]
    [InlineData("{ \"at\": 2 }", "{ \"at\": 31 }", "starts[0].at: has to be before leave")]
    [InlineData("\"starts\"", "\"restart\": { \"at\": [], \"from\": 3 }, \"starts\"", "restart.at: there are none")]
    [InlineData("{ \"on\": \"end\", \"parts\"", "{ \"on\": \"best\", \"parts\"", "endings: there has to be one on \"end\" without intensity")]
    [InlineData("{ \"on\": \"end\", \"parts\"", "{ \"on\": \"win\", \"parts\"", "endings[1].on, line 10: not a possible value")]
    [InlineData("[[31, 32.5]]", "[[31, 40]]", "endings[1].parts: ")]
    [InlineData("\"leave\": 30,", "\"leave\": 28,", "leave: no jump goes back from there")]
    [InlineData("\"leave\": 30,", "\"leave\": 30, \"leave\": 30,", "leave")]
    [InlineData("\"leave\": 30,", "\"leave\": 30, \"limits\": { \"beatsBetweenJumps\": 17 }", "limits.beatsBetweenJumps: ")]
    [InlineData("\"leave\": 30,", "\"leave\": 30, \"peak\": 20,", "peak, line 11: unknown field")]
    public void Mistakes_are_refused_with_their_place(string from, string to, string problem) => Assert.Contains(problem, Problem(from, to));

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{ \"format\": 3")]
    [InlineData("{ \"format\": 3 }")]
    public void What_is_no_song_is_refused(string json) => Assert.Throws<InvalidDataException>(() => Song.Parse(json));

    [Fact]
    public void Nesting_without_end_is_refused() => Assert.Throws<InvalidDataException>(() => Song.Parse("{ \"format\": 3, \"title\": " + new string('[', 500_000)));

    [Fact]
    public void Nothing_can_be_there_too_often()
    {
        string Many(string what, int count) => string.Join(", ", Enumerable.Repeat(what, count));
        Assert.Contains("jumps: there can't be more", Problem("{ \"from\": 14, \"to\": 2 }", Many("{ \"from\": 14, \"to\": 2 }", 1000)));
        Assert.Contains("parts: there can't be more", Problem("{ \"from\": 16, \"intensity\"", Many("{ \"from\": 0, \"intensity\": [0, 100] }", 1000) + ", { \"from\": 16, \"intensity\""));
        Assert.Contains("alternatives: there can't be more", Problem("\"alternatives\": [", "\"alternatives\": [" + Many("{ \"track\": \"quiet\", \"from\": 0, \"to\": 16, \"intensity\": [0, 40] }", 1000) + ","));
        Assert.Contains("starts: there can't be more", Problem("{ \"at\": 2 }", Many("{ \"at\": 2 }", 1000)));
        Assert.Contains("restart.at: there can't be more", Problem("\"starts\"", $"\"restart\": {{ \"at\": [{Many("2", 1000)}], \"from\": 4 }}, \"starts\""));
        Assert.Contains("endings: there can't be more", Problem("\"endings\": [", "\"endings\": [" + Many("{ \"on\": \"best\" }", 1000) + ","));
        Assert.Contains("endings[1].parts: there can't be more", Problem("[[31, 32.5]]", $"[{Many("[31, 32]", 1000)}]"));
        Assert.Contains("exact: there can't be more", Problem("\"exact\": [", "\"exact\": [" + Many("[2, 2, 2]", 6000) + ","));
        Assert.Contains("tracks: there can't be more", Problem("\"quiet\": {", string.Concat(Enumerable.Range(0, 9).Select(i => $"\"t{i}\": {{ \"file\": \"audio/a.mp3\" }}, ")) + "\"quiet\": {"));
        Assert.Contains("beats: there can't be more", Problem("BEATS", Many("1", 10_001)));
        foreach (var field in new[] { "artist", "author", "version" })
            Assert.Contains($"{field}: can't be longer", Problem("\"length\"", $"\"{field}\": \"{new string('a', 1000)}\", \"length\""));
    }

    [Theory]
    [InlineData("Test", "Test")]
    [InlineData("..\\..\\Test/1", "Test1")]
    [InlineData("C:\\Test", "CTest")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("Com1", "_Com1")]
    [InlineData("LPT\u00B9 .a", "_LPT\u00B9 .a")]
    [InlineData("Contact", "Contact")]
    [InlineData(" ..Test. . ", "Test")]
    [InlineData("a:b*c?", "abc")]
    public void A_title_can_not_lead_anywhere(string title, string name)
    {
        Assert.Equal(name, SongArchive.NameFor(title));
        Assert.Equal(SongArchive.Folder, Path.GetDirectoryName(Path.GetFullPath(Path.Combine(SongArchive.Folder, name + ".zip"))));
    }

    [Fact]
    public void A_title_needs_something_to_name_a_file_after()
    {
        Assert.Throws<InvalidDataException>(() => SongArchive.NameFor("../.."));
        Assert.InRange(SongArchive.NameFor(new string('a', 100)).Length, 1, 80);
    }

    // With everything that there can be in one. The beats are shortened.
    const string Example = """
        {
          "format": 3,
          "title": "Example",
          "artist": "", "author": "", "version": "1", // optional. author made this file, version is that of the file
          "length": 65,
          "beatsPerBar": 4,
          "barsPerRound": 4,          // bars in which the chords go round, counted from the first bar. Default 1
          "beats": [0, 0.5, 1],       // every beat, then the end of the last bar. Shortened here
          "tracks": {
            "main": { "file": "audio/song.mp3", "skip": 1105 },
            "quiet": { "file": "audio/quiet.mp3", "skip": 1105 }
          },
          "parts": [
            { "from": 0, "name": "Verse", "intensity": [20, 60] },
            { "from": 16, "name": "Build-up", "intensity": [20, 60], "noEnd": true },
            { "from": 24, "name": "Chorus", "intensity": [60, 90], "endBars": [1, 3] },
            { "from": 40, "name": "Climax", "intensity": [90, 100], "peak": 48 }
          ],
          "alternatives": [{ "track": "quiet", "name": "Quiet", "from": 0, "to": 16, "intensity": [0, 20] }],
          "jumps": [
            { "from": 14, "to": 2 },
            { "from": 8, "to": 24, "rating": 95, "leave": 7.98, "land": 24.01, "gain": 0.5 },
            { "from": 56, "to": 24, "most": 2 },
            { "from": 56, "to": 4, "rating": 85, "untested": true }
          ],
          "exact": [[8, 7.99, 8.01]],
          "starts": [{ "at": 0, "track": "quiet", "until": 8 }, { "at": 4, "minRun": 120 }],
          "restart": { "at": [4], "from": 60 },
          "endings": [
            { "on": "best", "parts": [[56, 64]] },
            { "on": "end", "intensity": [0, 20], "ring": 2.5 },
            { "on": "end", "parts": [[60, 64]] },
            { "on": "restart", "parts": [[60, 62]], "ring": 1 }
          ],
          "leave": 56,
          "limits": { "beatsBetweenJumps": 6 }
        }
        """;

    [Fact]
    public void A_song_with_everything_is_right()
    {
        var song = Song.Parse(Example.Replace("[0, 0.5, 1]", $"[{string.Join(", ", Enumerable.Range(0, 129).Select(i => FormattableString.Invariant($"{i * 0.5}")))}]"));
        Assert.Equal((4, 4, 112), (song.Jumps.Count, song.Endings.Count, song.LeaveBeat));
        new Follower(song).Start(0, 60);
    }

    [Fact]
    public void The_example_in_the_description_works()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "docs", "song-format.md"))) folder = folder.Parent;
        var text = File.ReadAllText(Path.Combine(folder.FullName, "docs", "song-format.md")).ReplaceLineEndings("\n");
        const string begin = "```jsonc\n";
        int from = text.IndexOf(begin) + begin.Length;
        var song = Song.Parse(text[from..text.IndexOf("```", from)]);
        Assert.Equal((4, 60), (song.Jumps.Count, song.LeaveBeat));

        // It gets up, down and up again.
        var music = new Follower(song, new Random(1));
        music.Start(0, null);
        foreach (var (wanted, least, start) in new[] { (100, 60, 0), (10, 0, 60), (100, 60, 120) })
        {
            music.Wanted = wanted;
            bool heard = false;
            for (double now = start; now < start + 60; now += 0.125)
            {
                music.Feed(now);
                heard |= music.Heard!.Least == least;
            }
            Assert.True(heard);
        }
    }

    // ---- Zips

    static byte[] Wav(double seconds)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        int size = (int)(seconds * SongPlayer.Rate) * 4;
        writer.Write("RIFF"u8); writer.Write(36 + size); writer.Write("WAVEfmt "u8); writer.Write(16);
        writer.Write((short)1); writer.Write((short)2); writer.Write(SongPlayer.Rate); writer.Write(SongPlayer.Rate * 4); writer.Write((short)4); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(size);
        for (int i = 0; i < size / 2; i++) writer.Write((short)(i % 1000));
        return file.ToArray();
    }

    static void InFolder(Action<Func<string, string>> test)
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        try { test(name => Path.Combine(folder, name)); }
        finally { Directory.Delete(folder, true); }
    }

    static void Zip(string file, params (string Name, byte[] Bytes)[] parts)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var (name, bytes) in parts) using (var part = zip.CreateEntry(name, CompressionLevel.Fastest).Open()) part.Write(bytes);
    }

    static byte[] Bytes(string text) => System.Text.Encoding.UTF8.GetBytes(text);

    [Fact]
    public void A_zip_that_is_no_song_is_refused() => InFolder(at =>
    {
        Zip(at("a.zip"), ("readme.txt", Bytes("hello")));
        Assert.Contains("song.json", Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("a.zip"))).Message);
        Zip(at("b.zip"), ("song.json", Bytes("{ \"nonsense\": 1 }")));
        Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("b.zip")));
        File.WriteAllText(at("c.zip"), "not a zip at all");
        Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("c.zip")));
        Zip(at("d.zip"), ("song.json", Bytes(Json())), ("audio/song.wav", Wav(33)));
        Assert.Contains("There is no audio/quiet.wav", Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("d.zip"))).Message);
        Zip(at("e.zip"), ("song.json", Bytes(Json())), ("audio/song.wav", Wav(20)), ("audio/quiet.wav", Wav(16)));
        Assert.Contains("tracks.main: the sound is shorter", Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("e.zip"))).Message);
        Zip(at("f.zip"), ("song.json", new byte[3_000_000]));
        Assert.Contains("song.json is too large", Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("f.zip"))).Message);
        Zip(at("g.zip"), ("song.json", Bytes(Json(".wav", ".mp3"))), ("audio/song.mp3", Bytes("no sound")), ("audio/quiet.mp3", Bytes("no sound")));
        Assert.Contains("audio/song.mp3", Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("g.zip"))).Message);
    });

    [Fact]
    public void A_song_can_be_exported_with_a_password_and_imported_again() => InFolder(at =>
    {
        // Zipped with its folder, and with things in it that don't belong there.
        Zip(at("song.zip"), ("Test/song.json", Bytes(Json())), ("Test/audio/song.wav", Wav(33)), ("Test/audio/quiet.wav", Wav(16)), ("Test/audio/other.wav", Wav(1)),
            ("Test/run.exe", Bytes("stays out")), ("../escaped.txt", Bytes("stays out")));
        Assert.Equal("Test", SongArchive.Check(at("song.zip")));
        SongArchive.Copy(at("song.zip"), at("locked.zip"), null, "secret");
        Assert.True(SongArchive.HasPassword(at("locked.zip")));
        Assert.Equal("Test", SongArchive.Check(at("locked.zip"), "secret"));
        Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("locked.zip"), "wrong"));
        Assert.Throws<InvalidDataException>(() => SongArchive.Check(at("locked.zip")));

        Assert.Throws<InvalidDataException>(() => SongArchive.Copy(at("locked.zip"), at("open.zip"), "wrong", null));
        Assert.False(File.Exists(at("open.zip")) || File.Exists(at("open.zip.new"))); // nothing half done is left
        SongArchive.Copy(at("locked.zip"), at("open.zip"), "secret", null);
        Assert.False(SongArchive.HasPassword(at("open.zip")));
        Assert.Equal("Test", SongArchive.Check(at("open.zip")));
        using var open = ZipFile.OpenRead(at("open.zip"));
        Assert.Equal(new[] { "song.json", "audio/song.wav", "audio/quiet.wav" }, open.Entries.Select(e => e.FullName));
        using var sound = open.GetEntry("audio/song.wav")!.Open();
        var copy = new MemoryStream();
        sound.CopyTo(copy);
        Assert.Equal(Wav(33), copy.ToArray());
    });

    [Fact]
    public async Task An_mp3_can_be_played_too()
    {
        using var from = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        using var to = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        await from.WriteAsync(System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions.AsBuffer(Wav(33)));
        from.Seek(0);
        var job = await new Windows.Media.Transcoding.MediaTranscoder().PrepareStreamTranscodeAsync(from, to, Windows.Media.MediaProperties.MediaEncodingProfile.CreateMp3(Windows.Media.MediaProperties.AudioEncodingQuality.High));
        await job.TranscodeAsync();
        to.Seek(0);
        var mp3 = new MemoryStream();
        to.AsStreamForRead().CopyTo(mp3);
        InFolder(at =>
        {
            Zip(at("song.zip"), ("song.json", Bytes(Json(".wav\" }", ".mp3\", \"skip\": 1105 }"))), ("audio/song.mp3", mp3.ToArray()), ("audio/quiet.mp3", mp3.ToArray()));
            Assert.Equal("Test", SongArchive.Check(at("song.zip")));
        });
    }

    [Fact]
    public void A_wav_can_not_lie_about_itself()
    {
        var wav = Wav(1);
        float[] Read(Action<byte[]> change, long most = 1_000_000)
        {
            var bytes = wav.ToArray();
            change(bytes);
            return SongPlayer.ReadWav(new MemoryStream(bytes), "a.wav", most);
        }
        Assert.Equal(88200, Read(_ => { }).Length);
        Assert.Equal(88200, Read(b => BitConverter.TryWriteBytes(b.AsSpan(40), uint.MaxValue)).Length); // no more than there is
        void Refused(Action<byte[]> change, long most = 1_000_000) => Assert.Throws<InvalidDataException>(() => Read(change, most));
        Refused(_ => { }, 1000);                                                    // too long
        Refused(b => BitConverter.TryWriteBytes(b.AsSpan(16), uint.MaxValue));      // the format's size
        Refused(b => BitConverter.TryWriteBytes(b.AsSpan(16), 2));
        Refused(b => BitConverter.TryWriteBytes(b.AsSpan(34), (short)0));           // no bits
        Refused(b => "junk"u8.CopyTo(b.AsSpan(12)));                                // no format before the sound
        Refused(b => b[0] = 0);
        foreach (int length in new[] { 0, 3, 11, 20, 43 }) Assert.Throws<InvalidDataException>(() => SongPlayer.ReadWav(new MemoryStream(wav[..length]), "a.wav", 1000));

        // Floats that are no numbers.
        var random = new Random(1);
        for (int i = 0; i < 2000; i++)
        {
            var broken = wav[..2000];
            for (int j = 0; j < 5; j++) broken[random.Next(random.Next(2) == 0 ? 60 : 2000)] = (byte)random.Next(256);
            try { Assert.All(SongPlayer.ReadWav(new MemoryStream(broken), "a.wav", 1000), s => Assert.True(float.IsFinite(s))); }
            catch (InvalidDataException) { }
        }
    }

    [Fact]
    public void Broken_songs_never_do_anything_but_get_refused()
    {
        var (random, json) = (new Random(2), Json());
        for (int i = 0; i < 3000; i++)
        {
            var broken = json.ToCharArray();
            for (int j = random.Next(1, 4); j > 0; j--) broken[random.Next(broken.Length)] = "0123456789-.,:[]{}\"e \\nul"[random.Next(25)];
            try { new Follower(Song.Parse(new string(broken))).Start(0, 60); }
            catch (InvalidDataException) { }
        }
    }
}
