using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using SweatKVK;
using SweatKVK.Music;
using Xunit;
using Xunit.Abstractions;

/// <summary>How the music follows the wanted intensity, on small made-up songs with a beat every half second.</summary>
public class FollowerTests(ITestOutputHelper output)
{
    static string Number(double x) => x.ToString(CultureInfo.InvariantCulture);

    // The songs here have levels, from 1 on. A place of one fits what is from its number to that of the next, and is called after it.
    static readonly double[] Five = { 0, 15, 50, 75, 95 };

    static string Fits(double[] levels, int from, int to) => $"\"intensity\": [{Number(levels[from - 1])}, {Number(to < levels.Length ? levels[to] : 100)}]";

    /// <summary>Writes "bucket": 2 as what the format has for it.</summary>
    static string With(double[] levels, string json)
    {
        json = Regex.Replace(json, "\"buckets\": \\[(\\d+), (\\d+)\\]", m => Fits(levels, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));
        return Regex.Replace(json, "\"bucket\": (\\d+)", m => $"\"name\": \"{m.Groups[1].Value}\", {Fits(levels, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[1].Value))}");
    }

    /// <summary>The middle of one of those five.</summary>
    static double In(int bucket) => new[] { 7.5, 32.5, 62.5, 85, 97.5 }[bucket - 1];

    /// <summary>Chance that always decides the same.</summary>
    sealed class Always(params double[] numbers) : Random
    {
        int _next;
        public override double NextDouble() => numbers[_next++ % numbers.Length];
    }

    /// <summary>A song of 4 beats per bar. The rest is as in song.json.</summary>
    static Song Make(int bars, string parts, string jumps, double leave, string starts = "{ \"at\": 0 }", string more = "", string endings = "", bool quiet = false, double beat = 0.5, double[]? levels = null) => Song.Parse(With(levels ?? Five, $$"""
        { "format": 3, "title": "Test", "length": {{Number(bars * 4 * beat + 1)}}, "beatsPerBar": 4,
          "beats": [{{string.Join(", ", Enumerable.Range(0, bars * 4 + 1).Select(i => Number(Math.Round(i * beat, 6))))}}],
          "tracks": { "main": { "file": "audio/a.mp3" }{{(quiet ? ", \"quiet\": { \"file\": \"audio/b.mp3\" }" : "")}} },
          "parts": [{{parts}}], "jumps": [{{jumps}}], "starts": [{{starts}}], "leave": {{Number(leave)}},
          "endings": [{{endings}} { "on": "end", "parts": [[1, 2]] }] {{(more == "" ? "" : ", " + more)}} }
        """));

    // 100 seconds, a bucket every 20, each with a loop. Ways lead one up and one down from the middle of each.
    static Song Stairs(string more = "", string endings = "") => Make(50,
        "{ \"from\": 0, \"bucket\": 1 }, { \"from\": 20, \"bucket\": 2 }, { \"from\": 40, \"bucket\": 3 }, { \"from\": 60, \"bucket\": 4 }, { \"from\": 80, \"bucket\": 5 }",
        string.Join(", ", Enumerable.Range(0, 5).SelectMany(i => new[] { (i * 20 + 18, i * 20 + 2) }
            .Concat(i < 4 ? new[] { (i * 20 + 10, i * 20 + 24) } : Array.Empty<(int, int)>()).Concat(i > 0 ? new[] { (i * 20 + 12, i * 20 - 14) } : Array.Empty<(int, int)>()))
            .Select(j => $"{{ \"from\": {j.Item1}, \"to\": {j.Item2} }}")), 98, more: more, endings: endings);

    /// <summary>Plays from one time to another, as the app does.</summary>
    static List<Instruction> Go(Follower music, double from, double to)
    {
        var played = new List<Instruction>();
        for (double now = from; now < to - 1e-9; now += 0.125) played.AddRange(music.Feed(now));
        return played;
    }

    static List<PlayBeat> Beats(IEnumerable<Instruction> played) => played.OfType<PlayBeat>().ToList();

    static Follower Started(Song song, double? length = null, int? bucket = null, Random? random = null)
    {
        var music = new Follower(song, random ?? new Random(1));
        music.Start(0, length);
        music.Wanted = bucket is { } b ? In(b) : null;
        return music;
    }

    /// <summary>Plays for so long at least, and until a bucket is heard.</summary>
    /// <returns>When that is.</returns>
    static double GoUntil(Follower music, double from, double to, int bucket)
    {
        Go(music, from, to);
        for (; music.Heard!.Bucket != bucket; to += 0.125)
        {
            Assert.InRange(to, from, from + 300);
            music.Feed(to);
        }
        return to;
    }

    static string WayOf(IEnumerable<Instruction> played) => string.Join(" ", Beats(played).Where(b => b.Jump != null).Select(b => $"{Number(b.Jump!.From)}>{Number(b.Jump.To)}"));

    // ---- Starts

    static List<double> StartsOf(Song song, params double?[] lengths)
    {
        var music = new Follower(song, new Random(1));
        var starts = new List<double>();
        double now = 0;
        foreach (var length in lengths)
        {
            music.Start(now, length);
            starts.Add(Beats(music.Feed(now))[0].From);
            music.End(false);
            Go(music, now, now + 5);
            Assert.False(music.Playing);
            now += 10;
        }
        return starts;
    }

    [Fact]
    public void Starts_take_turns_and_long_ones_need_a_long_run()
    {
        var song = Make(20, "{ \"from\": 0, \"bucket\": 2 }", "{ \"from\": 38, \"to\": 2 }", 38, "{ \"at\": 2 }, { \"at\": 6.5 }, { \"at\": 10, \"minRun\": 120 }");
        Assert.Equal(new[] { 2, 6.5, 2, 6.5 }, StartsOf(song, 60, 60, 60, null)); // of an unknown length counts as short
        Assert.Equal(new[] { 2, 6.5, 10, 2, 6.5, 10 }, StartsOf(song, 120, 120, 120, 60, 60, 300));
        Assert.Equal(new[] { 10.0, 10 }, StartsOf(Make(20, "{ \"from\": 0, \"bucket\": 2 }", "{ \"from\": 38, \"to\": 2 }", 38, "{ \"at\": 10, \"minRun\": 120 }"), 60, 60)); // none fits
    }

    static Song WithQuiet(string start = "{ \"at\": 4, \"track\": \"quiet\", \"until\": 8 }", string endings = "") => Make(30,
        "{ \"from\": 0, \"bucket\": 2 }, { \"from\": 40, \"bucket\": 4 }", "{ \"from\": 36, \"to\": 4 }, { \"from\": 20, \"to\": 44 }, { \"from\": 56, \"to\": 44 }, { \"from\": 52, \"to\": 12 }", 56,
        start, "\"alternatives\": [{ \"track\": \"quiet\", \"from\": 0, \"to\": 40, \"bucket\": 1 }]", endings, true);

    [Fact]
    public void It_stays_on_the_track_it_started_on_until_something_is_wanted()
    {
        var unknown = Beats(Go(Started(WithQuiet()), 0, 20));
        Assert.Equal(new[] { "quiet", "main" }, unknown.Select(b => b.Track).Distinct());
        Assert.Equal(8, unknown.First(b => b.Track == "main").At, 6);

        var forever = Beats(Go(Started(WithQuiet("{ \"at\": 4, \"track\": \"quiet\" }")), 0, 100));
        Assert.All(forever, b => Assert.Equal(("quiet", 1), (b.Track, b.Bucket)));

        var music = Started(WithQuiet());
        Go(music, 0, 3);
        music.Wanted = In(1);
        Assert.All(Beats(Go(music, 3, 100)), b => Assert.Equal("quiet", b.Track));
        music.Wanted = In(2);
        var louder = Beats(Go(music, 100, 104));
        Assert.Null(louder.First(b => b.Track == "main").Jump); // the band comes back on the next bar line
        Assert.Equal(0, louder.First(b => b.Track == "main").From % 2);
        Assert.InRange(louder.First(b => b.Track == "main").At, 100, 102.5);
    }

    // ---- Buckets

    /// <summary>A song with any number of buckets. Each has two places of 40 seconds, with loops, ways from one to the other, and ways to the buckets next to it.</summary>
    static Song With(int buckets)
    {
        var jumps = new List<(double From, double To)>();
        for (int bucket = 0; bucket < buckets; bucket++)
            for (int place = 0; place < 2; place++)
            {
                double at = bucket * 80 + place * 40, other = bucket * 80 + (1 - place) * 40;
                jumps.AddRange(new[] { (at + 38, at + 2), (at + 38, other + 4), (at + 16, other + 2), (at + 30, other + 12) });
                if (bucket > 0) jumps.AddRange(new[] { (at + 8, at - 80 + 6), (at + 24, at - 80 + 20) });
                if (bucket < buckets - 1) jumps.AddRange(new[] { (at + 10, at + 80 + 4), (at + 26, at + 80 + 18) });
            }
        return Make(buckets * 40, string.Join(", ", Enumerable.Range(0, buckets * 2).Select(i => $"{{ \"from\": {i * 40}, \"bucket\": {i / 2 + 1} }}")),
            string.Join(", ", jumps.Select(j => $"{{ \"from\": {Number(j.From)}, \"to\": {Number(j.To)} }}")), buckets * 80 - 2,
            levels: Enumerable.Range(0, buckets).Select(i => i * 100.0 / buckets).ToArray());
    }

    /// <summary>Cuts and changes of the track to a bucket that is too hot, though it isn't calmer than the one before and the song could go on in another way.</summary>
    static IEnumerable<PlayBeat> TooHot(Song song, List<PlayBeat> played, int most)
    {
        int Quiet(int beat) => song.Alternatives.Find(a => beat >= a.FromBeat && beat < a.ToBeat)?.Bucket ?? 99;
        int calmest = song.Jumps.Where(j => j.FromBeat == song.LeaveBeat && j.ToBeat < song.LeaveBeat).Min(j => Math.Min(song.BucketAt(j.ToBeat), Quiet(j.ToBeat)));
        foreach (var (before, beat) in played.Zip(played.Skip(1)))
        {
            int at = song.BeatAt(beat.From);
            bool chosen = beat.Jump != null ? beat.Jump.FromBeat != song.LeaveBeat || beat.Bucket != calmest : beat.Track != before.Track && (before.Track == "main" || Quiet(at) != 99);
            if (chosen && beat.Bucket > most && beat.Bucket >= before.Bucket) yield return beat;
        }
    }

    /// <summary>How often a place is heard within 40 seconds at most.</summary>
    static int MostPlays(List<PlayBeat> played) =>
        played.GroupBy(b => b.From).Max(g => g.Max(b => g.Count(x => x.At <= b.At && x.At > b.At - 40)));

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(8)]
    public void A_song_can_have_any_number_of_buckets(int buckets)
    {
        var song = With(buckets);
        double latest = 0;
        for (int from = 1; from <= buckets; from++)
            for (int to = 1; to <= buckets; to++)
            {
                var music = Started(song);
                music.Wanted = (from - 0.5) * 100 / buckets;
                double now = GoUntil(music, 0, 60, from);
                music.Wanted = (to - 0.5) * 100 / buckets;
                var way = Beats(Go(music, now, now + 240));
                double arrived = way.FindIndex(b => b.Bucket == to) is >= 0 and var i ? way[i].At - now : double.NaN;
                latest = Math.Max(latest, arrived / Math.Max(1, Math.Abs(to - from)));
                Assert.InRange(arrived, 0, 24 * Math.Max(1, Math.Abs(to - from)));
                Assert.All(way.Where(b => b.At > now + arrived), b => Assert.Equal(to, b.Bucket)); // it has two places there, so it can stay
                Assert.Empty(TooHot(song, way, to));
                Assert.InRange(MostPlays(way), 1, 3);
            }
        output.WriteLine($"at most {latest:0.0} s per bucket");
    }

    [Fact]
    public void Places_of_a_song_need_no_levels_in_common()
    {
        // Three that overlap.
        var song = Make(60, "{ \"from\": 0, \"intensity\": [0, 45] }, { \"from\": 40, \"intensity\": [30, 70] }, { \"from\": 80, \"intensity\": [62.5, 100] }",
            "{ \"from\": 38, \"to\": 2 }, { \"from\": 78, \"to\": 42 }, { \"from\": 118, \"to\": 82 }, " + string.Join(", ", new[] { 10, 20, 30 }.SelectMany(at => new[] { (at, at + 40), (at + 40, at + 80), (at + 40, at), (at + 80, at + 40) }).Select(j => $"{{ \"from\": {j.Item1}, \"to\": {j.Item2} }}")), 118);
        var music = Started(song);
        double now = 0;
        foreach (var (wanted, least) in new[] { (10, 0), (50, 30), (90, 62.5), (150, 62.5), (20, 0), (50, 30) })
        {
            music.Wanted = wanted;
            Go(music, now, now += 30);
            Assert.Equal(least, music.Heard!.Least);
        }
    }

    [Fact]
    public void No_place_comes_4_times_within_40_seconds()
    {
        for (int seed = 0; seed < 10; seed++)
            for (double wanted = 5; wanted <= 100; wanted += 7.3)
            {
                var music = Started(With(3), random: new Random(seed));
                music.Wanted = wanted;
                Assert.InRange(MostPlays(Beats(Go(music, 0, 400))), 1, 3);
            }
    }

    [Fact]
    public void Nothing_is_too_hot()
    {
        // Between the two of them there is nothing. Closer is the hotter one.
        var song = Make(40, "{ \"from\": 0, \"bucket\": 2 }, { \"from\": 40, \"bucket\": 4 }", "{ \"from\": 38, \"to\": 2 }, { \"from\": 10, \"to\": 44 }, { \"from\": 26, \"to\": 50 }, { \"from\": 76, \"to\": 42 }, { \"from\": 60, \"to\": 4 }", 76);
        var music = Started(song);
        music.Wanted = 73;
        Assert.All(Beats(Go(music, 0, 200)), b => Assert.Equal(2, b.Bucket));
        music.Wanted = 76;
        Assert.Equal(4, Beats(Go(music, 200, 240))[^1].Bucket);
        music.Wanted = 40;
        Go(music, 240, 280);
        Assert.All(Beats(Go(music, 280, 400)), b => Assert.Equal(2, b.Bucket));
    }

    [Fact]
    public void A_calmer_place_is_fine_even_if_it_is_still_too_hot()
    {
        var song = Make(50, "{ \"from\": 0, \"bucket\": 5 }, { \"from\": 40, \"bucket\": 4 }",
            "{ \"from\": 38, \"to\": 2 }, { \"from\": 10, \"to\": 44 }, { \"from\": 60, \"to\": 4 }, { \"from\": 98, \"to\": 42 }", 98);
        var way = Beats(Go(Started(song, bucket: 2), 0, 200));
        Assert.All(way.Where(b => b.At > 10.1), b => Assert.Equal(4, b.Bucket));
    }

    [Fact]
    public void It_leaves_before_it_gets_too_hot_if_it_can()
    {
        string parts = "{ \"from\": 0, \"bucket\": 2 }, { \"from\": 30, \"bucket\": 4 }", back = "{ \"from\": 58, \"to\": 32 }";
        Assert.All(Beats(Go(Started(Make(30, parts, back + ", { \"from\": 24, \"to\": 2 }", 58), bucket: 2), 0, 300)), b => Assert.Equal(2, b.Bucket));
        Assert.Equal(4, Beats(Go(Started(Make(30, parts, back, 58), bucket: 2), 0, 40))[^1].Bucket); // there is nothing else

        // On the other track the same place is calm.
        var song = Make(30, "{ \"from\": 0, \"bucket\": 2 }, { \"from\": 20, \"bucket\": 4 }, { \"from\": 40, \"bucket\": 2 }", "{ \"from\": 58, \"to\": 2 }", 58,
            more: "\"alternatives\": [{ \"track\": \"quiet\", \"from\": 10, \"to\": 40, \"bucket\": 1 }]", quiet: true);
        var around = Beats(Go(Started(song, bucket: 2), 0, 300));
        Assert.Equal(new[] { 2, 1 }, around.Select(b => b.Bucket).Distinct());
        Assert.All(around.Where(b => b.From is >= 10 and < 20), b => Assert.Equal("main", b.Track)); // and no longer than it has to be
    }

    [Fact]
    public void It_goes_through_a_calmer_bucket_if_that_is_the_only_way()
    {
        var song = Make(40, "{ \"from\": 0, \"bucket\": 2 }, { \"from\": 20, \"bucket\": 1 }, { \"from\": 40, \"bucket\": 4 }",
            "{ \"from\": 18, \"to\": 2 }, { \"from\": 30, \"to\": 44 }, { \"from\": 76, \"to\": 42 }", 76);
        var way = Beats(Go(Started(song, bucket: 4), 0, 100));
        Assert.Equal(new[] { 2, 1, 4 }, way.Select(b => b.Bucket).Distinct());
        Assert.Equal(4, way[^1].Bucket);
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(15, true)]
    public void A_cut_rated_75_is_worth_15_seconds_but_not_3(double later, bool taken)
    {
        // Both lead to the same place. The good one is so many seconds later.
        var song = Make(60, "{ \"from\": 0, \"bucket\": 2 }, { \"from\": 60, \"bucket\": 4 }",
            $"{{ \"from\": 10, \"to\": 70, \"rating\": 75 }}, {{ \"from\": {Number(10 + later)}, \"to\": {Number(70 + later)} }}, {{ \"from\": 58, \"to\": 2 }}, {{ \"from\": 118, \"to\": 62 }}, {{ \"from\": 110, \"to\": 2 }}", 118);
        foreach (var random in Enumerable.Range(0, 50).Select(i => new Random(i)).Append(new Always(0)).Append(new Always(0.999999)).Append(new Always(0, 0.999999)).Append(new Always(0.999999, 0)))
            Assert.Equal(taken ? 10 : 10 + later, Beats(Go(Started(song, bucket: 4, random: random), 0, 40)).First(b => b.Jump != null).Jump!.From);
    }

    // ---- Repetition

    // Six places of 20 seconds in one bucket. From the end of each a cut leads back to where it began, and others to two more. What comes after it is far too hot.
    static Song Places() => Make(72, string.Join(", ", Enumerable.Range(0, 6).Select(i => $"{{ \"from\": {i * 24}, \"bucket\": 3 }}, {{ \"from\": {i * 24 + 20}, \"bucket\": 5 }}")),
        string.Join(", ", Enumerable.Range(0, 6).SelectMany(i => new[] { i, (i + 1) % 6, (i + 3) % 6 }.Select(to => $"{{ \"from\": {i * 24 + 18}, \"to\": {to * 24 + 2} }}"))) + ", { \"from\": 142, \"to\": 122 }", 142);

    [Fact]
    public void The_same_clip_never_comes_twice_in_a_row_if_there_is_another()
    {
        var chances = Enumerable.Range(0, 200).Select(i => new Random(i)).Concat(new[] { new Always(0), new Always(0.999999), new Always(0, 0.999999), new Always(0.999999, 0), new Always(0, 0, 0.999999) });
        foreach (var random in chances)
        {
            double began = 0;
            var jumps = Beats(Go(Started(Places(), bucket: 3, random: random), 0, 300)).Where(b => b.Jump != null).Select(b => b.Jump!).ToList();
            Assert.True(jumps.Count > 3);
            foreach (var jump in jumps)
            {
                Assert.False(jump.To < jump.From && jump.To > began - 4, $"{jump.From} to {jump.To}, and it began at {began}");
                began = jump.To;
            }
        }
        // If it is the only one, it comes again.
        Assert.Equal("58>2 58>2", WayOf(Go(Started(Make(30, "{ \"from\": 0, \"bucket\": 3 }", "{ \"from\": 58, \"to\": 2 }", 58), bucket: 3), 0, 120)));
    }

    [Fact]
    public void Two_equal_runs_in_a_row_are_not_the_same()
    {
        foreach (var random in new Random[] { new(1), new(2), new Always(0) }) // even if chance changes nothing, as it knows what was heard before
        {
            var music = new Follower(Places(), random);
            string before = "";
            for (int run = 0; run < 12; run++)
            {
                double now = run * 75;
                music.Start(now, 60);
                music.Wanted = In(3);
                music.EndAt(now + 60);
                string way = WayOf(Go(music, now, now + 70));
                Assert.False(music.Playing);
                output.WriteLine(way);
                Assert.NotEqual(before, way);
                before = way;
            }
        }
    }

    // ---- As in a run, where the number never stands still

    [Fact]
    public void Small_changes_around_a_border_do_not_make_it_restless()
    {
        double Cuts(Func<int, Random, double> wanted)
        {
            int cuts = 0;
            for (int seed = 0; seed < 20; seed++)
            {
                var (random, music) = (new Random(seed), Started(With(4), 60));
                music.EndAt(60);
                for (int i = 0; i < 480; i++)
                {
                    music.Wanted = wanted(i, random);
                    cuts += Beats(music.Feed(i / 8.0)).Count(b => b.Jump != null);
                }
            }
            return cuts / 20.0;
        }
        // Around 75, where the last bucket begins: up slowly and down in steps, about every 2 seconds.
        double level = 75;
        double restless = Cuts((i, random) => level = random.Next(16) == 0 ? level - random.Next(3, 9) : Math.Min(80, level + 0.35)), steady = Math.Max(Cuts((_, _) => 71), Cuts((_, _) => 79));
        output.WriteLine($"{restless} cuts in a run, {steady} with a steady number");
        Assert.InRange(restless, 0.25, steady + 1.5);
    }

    [Fact]
    public void A_real_change_is_followed_soon()
    {
        for (double at = 20; at < 60; at += 3.3)
        {
            var music = Started(With(3));
            music.Wanted = 50;
            double now = GoUntil(music, 0, at, 2);
            music.Wanted = 90;
            Assert.InRange(Beats(Go(music, now, now + 60)).First(b => b.Bucket == 3).At - now, 0, 24); // the ways up are up to 24 seconds apart
        }
    }

    // ---- The part for the end

    // Three places of 30 seconds in the hottest bucket, with many ways into the part from 100 to 130, whose peak is at 114.
    static Song WithEndPart() => Make(65, "{ \"from\": 0, \"bucket\": 5 }, { \"from\": 90, \"bucket\": 4 }, { \"from\": 100, \"bucket\": 5, \"peak\": 114 }",
        "{ \"from\": 28, \"to\": 32 }, { \"from\": 58, \"to\": 62 }, { \"from\": 88, \"to\": 2 }, { \"from\": 58, \"to\": 2 }, { \"from\": 126, \"to\": 6 }, "
        + string.Join(", ", Enumerable.Range(1, 20).Select(i => $"{{ \"from\": {i * 4}, \"to\": 102 }}")), 126);

    static (double At, double Peak) EndPartOf(double wanted, double? length = 60, double falls = double.MaxValue, bool told = true)
    {
        var music = Started(WithEndPart(), length);
        if (told) music.EndAt(length);
        var played = new List<Instruction>();
        for (double now = 0; now < 70; now += 0.125)
        {
            music.Wanted = now < falls ? wanted : 50;
            played.AddRange(music.Feed(now));
        }
        double At(double from, double to) => Beats(played).Where(b => b.From >= from && b.From < to).Select(b => b.At).FirstOrDefault(double.NaN);
        var stop = played.OfType<StopSong>().FirstOrDefault();
        return (At(100, 130), stop != null && Math.Abs(stop.Place - 114) < 0.01 ? stop.At : At(114, 114.5));
    }

    [Theory]
    [InlineData(8, 150, false)]     // never early in the run
    [InlineData(20, 97.5, false)]
    [InlineData(20, 140, true)]     // a third of it is enough for a truly great one
    [InlineData(32, 97.5, true)]
    [InlineData(32, 85, false)]     // too hot is too hot
    [InlineData(44, 97.5, true)]
    public void The_part_for_the_end_is_worth_it_the_sooner_the_better_the_run_is(double at, double wanted, bool taken)
    {
        // There is one way into it, at that time.
        var song = Make(80, "{ \"from\": 0, \"bucket\": 5 }, { \"from\": 80, \"bucket\": 4 }, { \"from\": 100, \"bucket\": 5, \"peak\": 114 }, { \"from\": 130, \"bucket\": 5 }",
            $"{{ \"from\": {Number(at)}, \"to\": {Number(100 + at % 2)} }}, {{ \"from\": 78, \"to\": 2 }}, {{ \"from\": 158, \"to\": 132 }}, {{ \"from\": 128, \"to\": 48 }}", 158);
        foreach (bool known in new[] { true, false }) // without a known length it is the same
        {
            var music = Started(song, known ? 60 : null);
            music.EndAt(known ? 60 : null);
            music.Wanted = wanted;
            Assert.Equal(taken, Beats(Go(music, 0, 59)).Any(b => b.From >= 100));
        }
    }

    [Fact]
    public void If_it_can_the_peak_comes_with_the_end()
    {
        foreach (double wanted in new[] { 97.5, 115, 150 })
        {
            var (at, peak) = EndPartOf(wanted);
            output.WriteLine($"{Number(wanted)}: from {Number(at)}, with the peak at {Number(peak)}");
            Assert.InRange(peak, 59, 61);
        }
        Assert.Equal(double.NaN, EndPartOf(85).At);
    }

    [Fact]
    public void A_length_that_is_only_known_later_counts()
    {
        // The song goes on as it was, but the way to the end is another one.
        var music = Started(WithEndPart(), 120);
        music.EndAt(120);
        music.Wanted = 97.5;
        var played = Go(music, 0, 10);
        music.Lasts(60);
        music.EndAt(60);
        played.AddRange(Go(music, 10, 63));
        Assert.All(Beats(played).Zip(Beats(played).Skip(1)), p => Assert.Equal(p.First.At + p.First.Length, p.Second.At, 6));
        Assert.InRange(played.OfType<StopSong>().Single().At, 59.8, 62);
        Assert.Contains(Beats(played), b => b.From >= 100);
        // Until it is known, it is far too early for that part.
        var still = Started(WithEndPart(), 120);
        still.EndAt(120);
        still.Wanted = 97.5;
        Assert.DoesNotContain(Beats(Go(still, 0, 50)), b => b.From >= 100);
    }

    [Fact]
    public void The_part_for_the_end_is_left_if_it_gets_too_hot()
    {
        var song = WithEndPart();
        var music = Started(song, 60);
        music.EndAt(60);
        music.Wanted = 150;
        double now = 0;
        for (; !(Beats(music.Feed(now)) is [.., { From: >= 102 }]); now += 0.125) Assert.InRange(now, 0, 60);
        music.Wanted = 85;
        var after = Beats(Go(music, now, 59)).Where(b => b.From < 100).ToList();
        Assert.True(after.Count == 0 || after[0].At < now + 26); // on the first cut there is
    }

    [Fact]
    public void If_it_can_not_stay_either_it_goes_wrong_as_little_as_possible()
    {
        // Bucket 2 has no loop: it runs on into 1, or there is a jump that gets to 4 with less of it.
        var song = Make(40, "{ \"from\": 0, \"bucket\": 2 }, { \"from\": 20, \"bucket\": 1 }, { \"from\": 40, \"bucket\": 4 }",
            "{ \"from\": 14, \"to\": 36 }, { \"from\": 60, \"to\": 44 }", 60);
        var music = Started(song, bucket: 4);
        var way = Beats(Go(music, 0, 60));
        Assert.Equal(new[] { 2, 1, 4 }, way.Select(b => b.Bucket).Distinct());
        Assert.Equal(8, way.Count(b => b.Bucket == 1)); // from 36 to 40
    }

    [Fact]
    public void It_goes_where_a_bucket_lasts_rather_than_back_for_a_moment()
    {
        // After a start on 5 there are 6 seconds of it at 20, which can come again every 12, and at 80 it lasts.
        var song = Make(60, "{ \"from\": 0, \"bucket\": 5 }, { \"from\": 10, \"bucket\": 4 }, { \"from\": 20, \"bucket\": 5 }, { \"from\": 26, \"bucket\": 4 }, { \"from\": 80, \"bucket\": 5 }",
            "{ \"from\": 30, \"to\": 18 }, { \"from\": 40, \"to\": 70 }, { \"from\": 110, \"to\": 82 }", 110);
        Assert.All(Beats(Go(Started(song, bucket: 5), 0, 200)).Where(b => b.At > 60), b => Assert.Equal(5, b.Bucket));
    }

    [Fact]
    public void The_way_is_as_close_to_the_wanted_bucket_as_it_can_be()
    {
        // Until the jump at 34 it is either quiet or not, and arrives just as soon.
        var up = Started(WithQuiet(), bucket: 1);
        Go(up, 0, 5);
        up.Wanted = In(4);
        var way = Beats(Go(up, 5, 40));
        Assert.InRange(way.First(b => b.Track == "main").At, 5, 7.5);
        Assert.All(way.SkipWhile(b => b.Track == "quiet"), b => Assert.Equal("main", b.Track));
        Assert.Equal(20, way.First(b => b.Jump != null).Jump!.From);

        // The same down: from 5 to 1, with a 3 on the other track until the jump.
        var down = Started(Make(40, "{ \"from\": 0, \"bucket\": 5 }, { \"from\": 40, \"bucket\": 1 }", "{ \"from\": 38, \"to\": 2 }, { \"from\": 20, \"to\": 44 }, { \"from\": 60, \"to\": 42 }", 60,
            more: "\"alternatives\": [{ \"track\": \"quiet\", \"from\": 0, \"to\": 40, \"bucket\": 3 }]", quiet: true), bucket: 5);
        Go(down, 0, 5);
        down.Wanted = In(1);
        way = Beats(Go(down, 5, 40));
        Assert.InRange(way.First(b => b.Bucket == 3).At, 5, 7.5);
        Assert.Equal(new[] { 5, 3, 1 }, way.Select(b => b.Bucket).Distinct());
    }

    [Theory]
    [InlineData(100, 100, 1)]
    [InlineData(90, 100, 1)]
    [InlineData(85, 100, 1)]
    public void It_leaves_a_short_loop_for_another_place_in_the_same_bucket(double there, double back, int inRowAtMost)
    {
        // 6 seconds from 14 to 20 go round, but there are ways to 44 and back, all on 3. After 20 and 50 comes something else.
        var song = Make(40, "{ \"from\": 0, \"bucket\": 3 }, { \"from\": 20, \"bucket\": 1 }, { \"from\": 40, \"bucket\": 3 }, { \"from\": 50, \"bucket\": 5 }",
            $"{{ \"from\": 20, \"to\": 14 }}, {{ \"from\": 17, \"to\": 43, \"rating\": {Number(there)} }}, {{ \"from\": 50, \"to\": 44 }}, {{ \"from\": 48, \"to\": 2, \"rating\": {Number(back)} }}, {{ \"from\": 70, \"to\": 4 }}", 70);
        var played = Beats(Go(Started(song, bucket: 3), 0, 400));
        Assert.All(played, b => Assert.Equal(3, b.Bucket));
        var jumps = played.Where(b => b.Jump != null).Select(b => b.Jump!).ToList();
        int inRow = 1, most = 1;
        for (int i = 1; i < jumps.Count; i++) most = Math.Max(most, inRow = jumps[i] == jumps[i - 1] ? inRow + 1 : 1);
        output.WriteLine($"{there}, {back}: {most} times in a row, " + string.Join(" ", jumps.Take(30).Select(j => $"{Number(j.From)}>{Number(j.To)}")));
        Assert.InRange(most, 1, inRowAtMost);
        Assert.Contains(jumps, j => j.From == 17);
    }

    [Fact]
    public void Staying_takes_few_jumps_and_no_bad_ones()
    {
        var song = Make(40, "{ \"from\": 0, \"bucket\": 3 }", "{ \"from\": 60, \"to\": 40 }, { \"from\": 60, \"to\": 38, \"rating\": 95 }, { \"from\": 56, \"to\": 48 }, { \"from\": 59, \"to\": 37, \"rating\": 60 }", 60);
        var jumps = Beats(Go(Started(song, bucket: 3), 0, 400)).Where(b => b.Jump != null).ToList();
        Assert.All(jumps, b => Assert.Equal(60, b.Jump!.From));    // the last chance, and never the bad one
    }

    [Fact]
    public void A_short_loop_is_left_for_a_calmer_part_after_a_few_rounds()
    {
        // On 3 there are only the 6 seconds from 10 to 16. From 0 to 10 it is 2.
        var song = Make(40, "{ \"from\": 0, \"bucket\": 2 }, { \"from\": 10, \"bucket\": 3 }", "{ \"from\": 16, \"to\": 10 }, { \"from\": 16, \"to\": 2 }", 16);
        var music = Started(song, bucket: 3);
        var jumps = string.Concat(Beats(Go(music, 0, 200)).Where(b => b.Jump != null).Select(b => b.Jump!.To == 10 ? "a" : "b"));
        output.WriteLine(jumps);
        Assert.DoesNotContain("aaa", jumps);
        Assert.Contains("b", jumps);
    }
    [Fact]
    public void A_jump_can_only_be_taken_so_often_in_a_row()
    {
        var song = Make(40, "{ \"from\": 0, \"bucket\": 3 }", "{ \"from\": 60, \"to\": 12, \"most\": 2 }, { \"from\": 60, \"to\": 10, \"rating\": 20 }", 60);
        var taken = string.Concat(Beats(Go(Started(song, bucket: 3), 0, 500)).Where(b => b.Jump != null).Select(b => b.Jump!.To == 12 ? "a" : "b"));
        Assert.StartsWith("aabaab", taken);
    }

    [Fact]
    public void Jumps_keep_their_distance()
    {
        foreach (int apart in new[] { 0, 6, 12 })
        {
            var beats = Beats(Go(Started(Random(new Random(5), apart), bucket: 3), 0, 300));
            var at = Enumerable.Range(0, beats.Count).Where(i => beats[i].Jump != null).ToList();
            Assert.All(at.Zip(at.Skip(1)).Where(p => beats[p.Second].Jump!.From != LeaveOf(beats)), p => Assert.True(p.Second - p.First >= apart));
        }
        static double LeaveOf(List<PlayBeat> beats) => beats.Max(b => b.To);
    }

    // ---- Never the wrong way

    static Song Random(Random random, int apart = 6, int worst = 50)
    {
        int bars = random.Next(20, 90);
        var (parts, alternatives) = (new List<string>(), new List<string>());
        for (int bar = 0; bar < bars; bar += random.Next(2, 14))
            parts.Add($"{{ \"from\": {bar * 2}, \"bucket\": {random.Next(1, 6)} }}");
        bool quiet = random.Next(2) == 0;
        if (quiet)
            for (int bar = random.Next(8); bar < bars - 8; bar += random.Next(9, 20))
                alternatives.Add($"{{ \"track\": \"quiet\", \"from\": {bar * 2}, \"to\": {bar * 2 + random.Next(1, 9) * 2}, \"bucket\": {random.Next(1, 6)} }}");
        int last = bars * 4 - random.Next(0, 12);
        var jumps = new List<string>();
        for (int i = random.Next(3, 40); i >= 0; i--)
        {
            int from = i == 0 ? last : random.Next(0, last), to = from % 4 + 4 * random.Next(0, last / 4);
            if (to >= last) to -= 4;
            if (to == from) { if (i == 0) to = from % 4; else continue; }
            jumps.Add($"{{ \"from\": {Number(from * 0.5)}, \"to\": {Number(to * 0.5)}, \"rating\": {random.Next(worst, 101)} }}");
        }
        return Make(bars, string.Join(", ", parts), string.Join(", ", jumps), last * 0.5, $"{{ \"at\": {Number(random.Next(0, last) * 0.5)} }}",
            $"\"limits\": {{ \"beatsBetweenJumps\": {apart} }}, \"alternatives\": [{string.Join(", ", alternatives)}]", quiet: quiet);
    }

    /// <summary>What can be played after what, once more, as simple as possible and as slow as that is.</summary>
    sealed class Model
    {
        public readonly record struct Place(int Beat, bool Quiet, int Since);
        readonly Song _song;
        readonly int _apart;
        readonly Dictionary<Place, List<Place>> _after = new();

        public Model(Song song)
        {
            (_song, _apart) = (song, song.Limits.BeatsBetweenJumps);
            for (int beat = 0; beat < song.LeaveBeat; beat++)
                foreach (bool quiet in new[] { false, true })
                    for (int since = 0; since <= _apart; since++)
                        if (Bucket(beat, quiet) != 0) _after[new(beat, quiet, since)] = After(new(beat, quiet, since));
        }

        List<Place> After(Place p)
        {
            var next = new List<Place>();
            int beat = p.Beat + 1, since = Math.Min(_apart, p.Since + 1);
            bool goesOn = p.Quiet && Bucket(beat, true) != 0;
            if (beat < _song.LeaveBeat) next.Add(new(beat, goesOn, since));
            if (beat < _song.LeaveBeat && beat % 4 == 0 && Bucket(beat, !goesOn) != 0) next.Add(new(beat, !goesOn, since));
            if (since == _apart || beat == _song.LeaveBeat)
                foreach (var jump in _song.Jumps.Where(j => j.FromBeat == beat && j.ToBeat < _song.LeaveBeat))
                    foreach (bool quiet in new[] { false, true })
                        if (Bucket(jump.ToBeat, quiet) != 0) next.Add(new(jump.ToBeat, quiet, 0));
            return next;
        }

        public int Bucket(int beat, bool quiet) => !quiet ? _song.BucketAt(beat)
            : _song.Alternatives.Find(a => beat >= a.FromBeat && beat < a.ToBeat) is { } part && beat < _song.LeaveBeat ? part.Bucket : 0;
        public int Bucket(Place p) => Bucket(p.Beat, p.Quiet);
        public bool CanFollow(Place p, Place next) => _after[p].Contains(next);

        /// <summary>Beats until a bucket, without anything hotter on the way, or null.</summary>
        public int? Soonest(Place from, int bucket)
        {
            var (seen, now) = (new HashSet<Place> { from }, new List<Place> { from });
            for (int beats = 0; now.Count > 0; beats++)
            {
                now = now.SelectMany(p => _after[p]).Where(p => Bucket(p) <= bucket && seen.Add(p)).ToList();
                if (now.Any(p => Bucket(p) == bucket)) return beats;
            }
            return null;
        }
    }

    [Fact]
    public void It_never_goes_where_it_must_not_on_any_song()
    {
        var random = new Random(7);
        int cuts = 0;
        var late = new List<int>();
        for (int i = 0; i < 200; i++)
        {
            bool good = i % 2 == 0; // only cuts that cost nothing
            var song = Random(random, worst: good ? 100 : 50);
            var (model, music) = (new Model(song), Started(song, bucket: random.Next(1, 6), random: new Random(i)));
            Model.Place? last = null;
            int heard = 0;
            for (int change = 0; change < 5; change++)
            {
                int to = random.Next(1, 6);
                (music.Wanted, var from) = (In(to), last);
                var way = Beats(Go(music, change * 40, change * 40 + 40));
                Assert.Empty(TooHot(song, way, to));
                Assert.All(way, b => Assert.Equal(b.To - b.From, b.Length));
                var places = new List<Model.Place>();
                foreach (var b in way)
                {
                    var place = new Model.Place(song.BeatAt(b.From), b.Track == "quiet", b.Jump != null ? 0 : last is { } l ? Math.Min(6, l.Since + 1) : 6);
                    if (last is { } before) Assert.True(model.CanFollow(before, place), $"song {i}: {before} to {place}");
                    Assert.Equal(model.Bucket(place), b.Bucket);
                    places.Add((last = place).Value);
                    if (b.Jump != null) cuts++;
                }
                // Up to a bucket where it can stay for a while.
                if (good && from is { } here && heard < to && model.Soonest(here, to) is { } beats and < 60) late.Add(places.FindIndex(p => model.Bucket(p) == to) is >= 0 and var found ? found - beats : 99);
                heard = music.Heard!.Bucket;
            }
        }
        late.Sort();
        output.WriteLine($"{cuts} cuts. {late.Count} ways up, {late.Count(l => l <= 0)} the soonest, 80% at most {late[late.Count * 8 / 10]} beats later");
        Assert.True(cuts > 1000 && late.Count > 70);
        Assert.InRange(late[late.Count / 2], 0, 0);
        Assert.InRange(late[late.Count * 3 / 4], 0, 10); // when it only gets there for a moment, or by places that were heard too often
    }

    // ---- The end

    [Fact]
    public void It_ends_with_the_run_without_a_change_of_tempo()
    {
        var late = new List<double>();
        for (double length = 50; length < 70; length += 0.37)
            foreach (int buckets in new[] { 1, 3 })
            {
                var music = Started(With(buckets), length, 3);
                music.EndAt(length);
                var played = Go(music, 0, length - 0.125);
                music.End(false);
                played.AddRange(Go(music, length - 0.125, length + 5));
                late.Add(Assert.Single(played.OfType<PlayEnding>()).At - length);
                Assert.Equal(0, played.OfType<StopSong>().Single().Place % 2, 6); // on a bar line
                Assert.All(Beats(played), b => Assert.Equal(b.To - b.From, b.Length));
                Assert.All(Beats(played).Zip(Beats(played).Skip(1)), p => Assert.Equal(p.First.At + p.First.Length, p.Second.At, 6)); // no gaps
            }
        output.WriteLine($"{late.Min():0.00} to {late.Max():0.00} s late, {late.Average():0.00} on average");
        Assert.All(late, l => Assert.InRange(l, -0.13, 2)); // the next bar line at the latest
    }

    [Fact]
    public void It_takes_the_way_that_ends_with_the_run()
    {
        // From 60 to 100 no ending fits. Whoever stays there is late.
        var song = Make(80, "{ \"from\": 0, \"bucket\": 3 }, { \"from\": 60, \"bucket\": 3, \"noEnd\": true }, { \"from\": 100, \"bucket\": 3 }",
            "{ \"from\": 158, \"to\": 102 }, { \"from\": 30, \"to\": 102 }, { \"from\": 50, \"to\": 110 }", 158);
        for (double length = 60; length < 80; length += 2)
        {
            var music = Started(song, length, 3);
            music.EndAt(length);
            Assert.InRange(Go(music, 0, length + 20).OfType<PlayEnding>().Single().At, length - 0.13, length + 0.13); // never where none fits
        }
    }

    [Fact]
    public void Exact_places_count_for_the_time_of_the_end()
    {
        var song = Make(30, "{ \"from\": 0, \"bucket\": 2 }", "{ \"from\": 20, \"to\": 4, \"leave\": 20.1, \"land\": 3.95 }", 20, more: "\"exact\": [[0, 0.02, 0.05]]");
        var music = Started(song, 60, 2);
        music.EndAt(60);
        var played = Go(music, 0, 63);
        Assert.Equal(new[] { 0.05, 3.95 }, Beats(played).Where(b => b.Jump != null || b.At == 0).Select(b => b.Land).Distinct());
        // The time that is really played: up to each cut, and from where it lands.
        double time = 0, from = 0.05;
        foreach (var jump in Beats(played).Where(b => b.Jump != null).Select(b => b.Jump!)) (time, from) = (time + jump.LeaveAt - from, jump.LandAt);
        time += played.OfType<StopSong>().Single().Place - from;
        Assert.Equal(time, played.OfType<PlayEnding>().Single().At, 6);
        Assert.InRange(time, 59.87, 62);
    }

    [Fact]
    public void An_ending_waits_for_a_bar_on_which_it_fits()
    {
        var song = Make(60, "{ \"from\": 0, \"bucket\": 2, \"endBars\": [2, 4] }, { \"from\": 60, \"bucket\": 4, \"noEnd\": true }, { \"from\": 80, \"bucket\": 4 }",
            "{ \"from\": 50, \"to\": 10 }, { \"from\": 30, \"to\": 62 }, { \"from\": 110, \"to\": 82 }", 110, more: "\"barsPerRound\": 4");
        for (double length = 30; length < 100; length += 1.7)
            foreach (int bucket in new[] { 2, 4 })
            {
                var music = Started(song, length, bucket);
                music.EndAt(length);
                var played = Go(music, 0, length + 10);
                double stop = played.OfType<StopSong>().Single().Place;
                Assert.True(stop < 60 ? stop % 4 == 2 : stop >= 80, $"{length}: {stop}");
                Assert.InRange(played.OfType<PlayEnding>().Single().At, length - 0.2, length + 4.01); // there are 4 seconds between them
            }
    }

    [Fact]
    public void Endings_depend_on_the_bucket_and_what_happened()
    {
        string endings = "{ \"on\": \"best\", \"buckets\": [4, 5], \"parts\": [[4, 5]] }, { \"on\": \"end\", \"buckets\": [1, 1], \"ring\": 2.5 }, { \"on\": \"end\", \"buckets\": [2, 4], \"parts\": [[6, 7]] }, ";
        string EndOf(int bucket, bool best)
        {
            var music = Started(Make(20, $"{{ \"from\": 0, \"bucket\": {bucket} }}", "{ \"from\": 38, \"to\": 2 }", 38, endings: endings), bucket: bucket);
            Go(music, 0, 30);
            music.End(best);
            var ending = Go(music, 30, 40).OfType<PlayEnding>().Single().Ending;
            return ending.Parts.Length == 0 ? "ring" : Number(ending.Parts[0][0]);
        }
        Assert.Equal("ring 6 6 6 1", string.Join(" ", Enumerable.Range(1, 5).Select(b => EndOf(b, false))));
        Assert.Equal("ring 6 6 4 4", string.Join(" ", Enumerable.Range(1, 5).Select(b => EndOf(b, true)))); // without one of its own it is the usual one
    }

    [Fact]
    public void The_end_of_a_new_best_waits_for_the_peak()
    {
        var song = Make(60, "{ \"from\": 0, \"bucket\": 3 }, { \"from\": 40, \"bucket\": 3, \"peak\": 60 }", "{ \"from\": 110, \"to\": 2 }", 110);
        foreach (var (best, stop) in new[] { (true, 60.0), (false, 54) })
        {
            var music = Started(song, null, 3);
            Go(music, 0, 53);
            music.End(best);
            Assert.Equal(stop, Go(music, 53, 63).OfType<StopSong>().Single().Place, 6);
        }
    }

    // ---- Restart, pause

    /// <summary>Seconds until it gets hotter again, when that is wanted so long after it got calmer.</summary>
    static double Back(double after, double wanted)
    {
        var music = Started(WithQuiet("{ \"at\": 4 }"), bucket: 2);
        Go(music, 0, 20);
        music.Wanted = 10;
        double calm = GoUntil(music, 20, 20.125, 1) + after;
        Go(music, calm - after, calm);
        Assert.Equal(1, music.Heard!.Bucket);
        music.Wanted = wanted;
        return GoUntil(music, calm, calm + 0.125, 2) - calm;
    }

    [Fact]
    public void Turning_back_is_only_hard_right_after_a_change_and_for_little()
    {
        const double Bar = 2.25;                        // it can only change on a bar line
        Assert.InRange(Back(1, 16), Bar + 1, 15);       // a bit too calm, so there is no hurry
        Assert.InRange(Back(1, 48), 0, Bar);            // far too calm
        Assert.InRange(Back(30, 16), 0, 2 * Bar);       // the last change was long ago
    }

    static Song WithRestart() => Stairs("\"restart\": { \"at\": [22, 42], \"from\": 50 }", "{ \"on\": \"restart\", \"parts\": [[90, 92]], \"ring\": 1 }, ");

    [Fact]
    public void A_restart_goes_on_at_a_verse_after_a_short_ending()
    {
        var music = Started(WithRestart(), bucket: 4);
        var verses = new List<double>();
        double now = 0;
        for (int i = 1; i <= 3; i++)
        {
            now = GoUntil(music, now, now + 80, 4);
            music.Wanted = null;
            music.Restart();
            var played = Go(music, now, now + 10);
            int end = played.FindIndex(p => p is PlayEnding);
            var next = (PlayBeat)played[end + 1];
            Assert.Equal((played[end].At + 2, 90), (next.At, ((PlayEnding)played[end]).Ending.Parts[0][0]));
            Assert.All(Beats(played.Skip(end)), b => Assert.Equal(next.Bucket, b.Bucket)); // until something is known, it stays like that
            verses.Add(next.From);
            Go(music, now + 10, now + 10.5);
            music.Wanted = In(4);
            now += 10.5;
        }
        Assert.Equal(new[] { 22.0, 42, 22 }, verses);
    }

    [Fact]
    public void Below_its_bucket_a_restart_changes_nothing()
    {
        foreach (var song in new[] { WithRestart(), Stairs() })
        {
            var music = Started(song, bucket: song.Restart == null ? 5 : 2);
            Go(music, 0, 60);
            music.Restart();
            Assert.DoesNotContain(Go(music, 60, 90), p => p is not PlayBeat);
        }
    }

    [Theory]
    [InlineData(1, 3)]    // while the chord still rings
    [InlineData(6, 6)]    // after it
    public void A_start_right_after_a_calm_end_goes_on_where_it_was(double after, double most)
    {
        var music = Started(Stairs(endings: "{ \"on\": \"end\", \"buckets\": [1, 2], \"ring\": 2.5 }, "), bucket: 1);
        Go(music, 0, 10);
        music.End(false);
        var last = Beats(Go(music, 10, 14)).LastOrDefault() ?? Beats(Go(Started(Stairs(), bucket: 1), 0, 10))[^1];
        Assert.False(music.Playing);
        music.Start(12 + after, 60);
        var first = Beats(Go(music, 12 + after, 13 + after + 1))[0];
        Assert.True(first.Soft);
        Assert.InRange(first.At, 12 + after - 0.01, 12 + after + 0.6);
        Assert.InRange(first.From - last.To, 0, most);
    }

    [Theory]
    [InlineData(0.2, 22)] // not before the hit was heard
    [InlineData(5, 22)]
    [InlineData(12, 0)]   // much later it is a new start
    public void A_start_right_after_a_last_hit_goes_on_at_a_verse(double after, double from)
    {
        var music = Started(WithRestart(), bucket: 4);
        Go(music, 0, 80);
        music.End(false);
        double end = Go(music, 80, 84).OfType<PlayEnding>().Single().At;
        Assert.False(music.Playing);
        double now = Math.Max(84, end + after);
        music.Start(now, 60);
        var first = Beats(Go(music, now, now + 3))[0];
        Assert.Equal(from, first.From);
        Assert.True(first.Soft && first.At >= end + 1 - 0.01);
    }

    [Fact]
    public void A_run_that_starts_before_the_last_one_has_ended_is_a_restart()
    {
        var music = Started(WithRestart(), bucket: 4);
        Go(music, 0, 100);
        music.End(true);
        music.Start(100, 60);
        music.EndAt(160);
        var played = Go(music, 100, 165);
        Assert.Equal(new[] { EndingOn.Restart, EndingOn.End }, played.OfType<PlayEnding>().Select(p => p.Ending.On));
        Assert.InRange(played.OfType<PlayEnding>().Last().At, 159.9, 160.1);
    }

    [Fact]
    public void A_pause_moves_everything()
    {
        var (still, music) = (Started(Stairs(), bucket: 3), Started(Stairs(), bucket: 3));
        var expected = Beats(Go(still, 0, 60)).Select(b => (b.From, b.At)).ToList();
        var played = Beats(Go(music, 0, 20));
        music.Pause(20);
        Assert.Empty(Go(music, 20, 27));
        music.Resume(27);
        played.AddRange(Beats(Go(music, 27, 67)));
        Assert.Equal(expected.Take(45), played.Take(45).Select((b, i) => (b.From, i < 41 ? b.At : b.At - 7)));
    }

    // ---- Sound

    static float[] Noise(int seconds)
    {
        var random = new Random(1);
        return Enumerable.Range(0, SongPlayer.Rate * 2 * seconds).Select(_ => (float)(random.NextDouble() - 0.5)).ToArray();
    }

    static SongPlayer Player(float[] main, float[]? quiet = null) => new(quiet == null ? new() { ["main"] = main } : new Dictionary<string, float[]> { ["main"] = main, ["quiet"] = quiet }) { Volume = 1 };

    [Fact]
    public void Without_a_tempo_change_the_song_plays_exactly()
    {
        var song = Noise(6);
        var player = Player(song);
        player.Do(new PlayBeat(0.5, 1, 5, 4, "main", 1));
        var sound = new float[SongPlayer.Rate * 2 * 4];
        player.Mix(sound);
        int at = (int)(SongPlayer.Rate * 2.5), from = SongPlayer.Rate * 3; // half a second in is second 1 of the song
        Assert.Equal(song.AsSpan(from * 2, 2000).ToArray(), sound.AsSpan(at * 2, 2000).ToArray());
    }

    [Fact]
    public void Out_of_silence_the_song_comes_in_slowly_but_not_after_a_cut()
    {
        var player = Player(Enumerable.Repeat(0.5f, SongPlayer.Rate * 2 * 12).ToArray());
        player.FadeIn = 1;
        var jump = Song.Parse(OneJump).Jumps[0];
        player.Do(new PlayBeat(0, 0, 4, 4, "main", 0, Soft: true));
        player.Do(new PlayBeat(4 + jump.Shift, 8, 10, 2, "main", jump.LandAt, jump));
        var sound = new float[SongPlayer.Rate * 2 * 5];
        player.Mix(sound);
        double At(double seconds) => sound[(int)(seconds * SongPlayer.Rate) * 2];
        Assert.InRange(At(0.02), 0, 0.05);
        Assert.InRange(At(0.5), 0.3, 0.4);
        Assert.All(new[] { 1.1, 3.9, 4.2, 4.9 }, t => Assert.Equal(0.5, At(t), 2));
    }

    [Fact]
    public void A_cut_is_exact_to_the_sample()
    {
        var song = Noise(12);
        var player = Player(song);
        var jump = Song.Parse(OneJump).Jumps[0];
        player.Do(new PlayBeat(1, 0, 4, 4, "main", 0));
        player.Do(new PlayBeat(5 + jump.Shift, 8, 10, 2, "main", jump.LandAt, jump));
        var sound = new float[SongPlayer.Rate * 2 * 6];
        player.Mix(sound);
        int leave = (int)Math.Round(4.1 * SongPlayer.Rate), cut = leave + SongPlayer.Rate, land = (int)Math.Round(8.05 * SongPlayer.Rate);
        Assert.Equal(song.AsSpan((leave - 2000) * 2, 1000).ToArray(), sound.AsSpan((cut - 2000) * 2, 1000).ToArray());
        Assert.Equal(song.AsSpan((land + 1000) * 2, 1000).ToArray(), sound.AsSpan((cut + 1000) * 2, 1000).ToArray());
    }

    const string OneJump = """
            { "format": 3, "title": "Test", "length": 12, "beatsPerBar": 1, "beats": [0, 4, 8, 10], "tracks": { "main": { "file": "audio/a.mp3" } }, "parts": [{ "from": 0, "intensity": [0, 100] }],
              "jumps": [{ "from": 4, "to": 8, "leave": 4.1, "land": 8.05 }, { "from": 10, "to": 0 }], "starts": [{ "at": 0 }], "endings": [{ "on": "end" }], "leave": 10 }
            """;

    [Fact]
    public void Another_track_can_come_and_go_on_a_beat()
    {
        float[] Tone(float level, int seconds) => Enumerable.Repeat(level, SongPlayer.Rate * 2 * seconds).ToArray();
        var player = Player(Tone(0.5f, 12), Tone(0.2f, 7));
        void Beat(double at, string track) => player.Do(new PlayBeat(at, at, at + 2, 2, track, at));
        foreach (var (at, track) in new[] { (0, "main"), (2, "quiet"), (4, "main"), (6, "quiet"), (8, "main") }) Beat(at, track);
        var sound = new float[SongPlayer.Rate * 2 * 9];
        player.Mix(sound);
        float At(double second) => sound[(int)(second * SongPlayer.Rate) * 2];
        Assert.Equal(new[] { 0.5f, 0.2f, 0.2f, 0.5f }, new[] { At(1.9), At(2.01), At(3.9), At(4.01) });
        Assert.Equal(new[] { 0.2f, 0.5f }, new[] { At(6.5), At(7.5) }); // it is shorter than the song
    }

    [Fact]
    public void An_ending_plays_the_main_track_at_its_volume()
    {
        float[] Tone(float level) => Enumerable.Repeat(level, SongPlayer.Rate * 2 * 10).ToArray();
        float At(string ending, double second)
        {
            var player = Player(Tone(0.4f), Tone(0.2f));
            player.Do(new PlayBeat(1, 1, 2, 1, "quiet", 1));
            player.Do(new StopSong(2, 2));
            player.Do(new PlayEnding(2, System.Text.Json.JsonSerializer.Deserialize<Ending>(ending, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!));
            var sound = new float[SongPlayer.Rate * 2 * 6];
            player.Mix(sound);
            return sound[(int)(second * SongPlayer.Rate) * 2];
        }
        Assert.Equal(0.2f, At("{ \"on\": 0, \"parts\": [[5, 8]], \"volume\": 0.5 }", 3), 4);
        Assert.Equal(0.4f, At("{ \"on\": 0, \"parts\": [[5, 8]], \"ring\": 1 }", 4.9), 4);
        Assert.Equal(0, At("{ \"on\": 0, \"parts\": [[5, 8]] }", 5.1), 4);
        Assert.Equal(0.2 * Math.Cos(Math.PI / 4), At("{ \"on\": 0, \"ring\": 2 }", 3), 3); // rings out on the track it was on
        Assert.Equal(0.1 * Math.Cos(Math.PI / 4), At("{ \"on\": 0, \"ring\": 2, \"volume\": 0.5 }", 3), 3);
    }

    [Fact]
    public void After_a_cut_the_volume_stays_and_then_slowly_becomes_the_songs_own()
    {
        var jumps = Song.Parse("""
            { "format": 3, "title": "Test", "length": 60, "beatsPerBar": 1, "beats": [0, 4, 20, 24, 60], "tracks": { "main": { "file": "audio/a.mp3" } }, "parts": [{ "from": 0, "intensity": [0, 100] }],
              "jumps": [{ "from": 4, "to": 20, "gain": 4 }, { "from": 24, "to": 4, "gain": 1 }, { "from": 60, "to": 0 }], "starts": [{ "at": 0 }], "endings": [{ "on": "end" }], "leave": 60 }
            """).Jumps;
        Func<double, double> Decibels(params Instruction[] then)
        {
            var player = Player(Enumerable.Repeat(0.4f, SongPlayer.Rate * 2 * 60).ToArray());
            player.Do(new PlayBeat(0, 0, 4, 4, "main", 0));
            player.Do(new PlayBeat(4, 20, 24, 4, "main", 20, jumps[0]));
            foreach (var instruction in then) player.Do(instruction);
            var sound = new float[SongPlayer.Rate * 2 * 22];
            player.Mix(sound);
            return second => 20 * Math.Log10(sound[(int)(second * SongPlayer.Rate) * 2] / 0.4);
        }
        double left = -4 * (1 - 2 / 9.0); // of the first cut, 4 s after it

        var one = Decibels(new PlayBeat(8, 24, 60, 36, "main", 24));
        Assert.Equal(new[] { 0, -4, -4, left, -2, 0 }, new[] { 3.9, 4.1, 5.9, 8, 10.5, 15.1 }.Select(t => Math.Round(one(t), 2)), (a, b) => Math.Abs(a - b) < 0.02);

        var two = Decibels(new PlayBeat(8, 4, 20, 16, "main", 4, jumps[1]));
        Assert.Equal(new[] { left, left - 1, 0 }, new[] { 7.98, 8.1, 19.1 }.Select(two), (a, b) => Math.Abs(a - b) < 0.02);

        var end = Decibels(new StopSong(8, 24), new PlayEnding(8, System.Text.Json.JsonSerializer.Deserialize<Ending>("{ \"on\": 0, \"parts\": [[30, 34], [40, 58]] }", new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!));
        Assert.Equal(new[] { left, left, left * 7 / 9, left * 7 / 9 * 2 / 9 }, new[] { 8.1, 9.9, 12.1, 21 }.Select(end), (a, b) => Math.Abs(a - b) < 0.05);
    }

    // ---- All of it together
    [Fact]
    public void A_whole_run_is_followed_from_the_panel_to_the_sound()
    {
        var log = new List<string>();
        var player = Player(Enumerable.Repeat(0.5f, SongPlayer.Rate * 2 * 101).ToArray());
        using var music = new LiveMusic(Stairs(), player, log.Add) { Playing = new("Some scenario", new(1000, 7), 60) };
        var monitor = new RunMonitor();
        var block = new float[SongPlayer.Rate / 50 * 2];
        double quiet = 0;
        for (int i = 0; i < 3500; i++) // 70 seconds, of which the run takes 60 from 0.25 on
        {
            double now = i / 50.0, run = now - 1;
            if (i % 6 == 0)
            {
                var reading = new Reading(100 + (int)Math.Clamp(now, 0, 60), run < 25 ? 900 : 1010, (int)Math.Clamp(now * 2, 0, 120), (int)Math.Clamp(now * 2, 0, 120));
                monitor.Feed(reading, now, Array.Empty<Trigger>());
                music.Feed(monitor, reading, now);
            }
            music.Fill(block);
            if (block.All(s => s == 0)) quiet = quiet == 0 ? now : quiet; else quiet = 0;
        }
        Assert.Contains(log, l => l.Contains("wanted at 900 SPM"));
        Assert.Contains(log, l => l.Contains("wanted at 1010 SPM"));
        Assert.Contains(log, l => l.Contains("Transition") && l.Contains("4 (75 to 95), wanted"));
        var end = Assert.Single(log, l => l.Contains("Ending"));
        output.WriteLine(string.Join("\n", log));
        Assert.InRange(double.Parse(end.TrimStart().Split(' ')[0], CultureInfo.InvariantCulture), 59.8, 62.1); // on the next bar line at the latest
        Assert.InRange(quiet, 58, 64); // the last chord is over
    }

    [Fact]
    public void A_pause_fades_and_goes_on_from_the_same_place()
    {
        var song = new float[SongPlayer.Rate * 2 * 10];
        for (int i = 0; i < song.Length; i++) song[i] = i / 2 / (float)SongPlayer.Rate / 10; // tells where it is
        var player = Player(song);
        player.Do(new PlayBeat(0, 0, 10, 10, "main", 0));
        float[] Take(double seconds, bool hold) { var part = new float[(int)(seconds * SongPlayer.Rate) * 2]; if (hold) player.Hold(part); else player.Mix(part); return part; }
        var before = Take(5, false);
        float[] first = Take(0.3, true), second = Take(0.5, true), later = Take(1, true), after = Take(1, false);
        Assert.Equal(before[^1], first[0], 2);
        Assert.Equal(first[^1], second[0], 2);
        Assert.InRange(first[^1], 0.3, 0.4);
        Assert.Equal(0, second[^1]);
        Assert.All(later, s => Assert.Equal(0, s));
        Assert.InRange(after[1000], 0, 0.05);
        Assert.Equal(0.6, after[^1], 2);
    }

    [Fact]
    public void A_run_without_a_single_shot_has_music_from_its_start_to_its_end()
    {
        var log = new List<string>();
        using var music = new LiveMusic(Stairs(), Player(new float[SongPlayer.Rate * 2 * 101]), log.Add) { Playing = new("Some scenario", new(1000, 7), 60) };
        var monitor = new RunMonitor();
        var block = new float[SongPlayer.Rate / 10 * 2];
        for (int i = 0; i < 700; i++)
        {
            double now = i / 10.0; // the timer stands still for 4 seconds, then the run goes on for 60
            var reading = new Reading(100 + (int)Math.Clamp(now - 4, 0, 60), null, null, null);
            monitor.Feed(reading, now, Array.Empty<Trigger>());
            music.Feed(monitor, reading, now);
            music.Fill(block);
        }
        output.WriteLine(string.Join("\n", log));
        Assert.Single(log, l => l.StartsWith("Run started"));
        var end = Assert.Single(log, l => l.Contains("Ending"));
        Assert.InRange(double.Parse(end.TrimStart().Split(' ')[0], CultureInfo.InvariantCulture), 58.5, 62.4);
    }

    [Fact]
    public void Another_window_in_front_pauses_at_once()
    {
        var log = new List<string>();
        using var music = new LiveMusic(Stairs(), Player(new float[SongPlayer.Rate * 2 * 101]), log.Add) { Playing = new("Some scenario", new(1000, 7), 60) };
        var monitor = new RunMonitor();
        for (int i = 0; i < 100; i++)
        {
            double now = i / 10.0;
            var reading = new Reading(100 + (int)now, 900, (int)(now * 2), (int)(now * 2));
            monitor.Feed(reading, now, Array.Empty<Trigger>());
            music.Feed(monitor, reading, now);
        }
        Assert.DoesNotContain(log, l => l.StartsWith("Paused"));
        music.Feed(monitor, null, 10, away: true);
        Assert.Contains(log, l => l.StartsWith("Paused"));
    }

    [Fact]
    public void Music_only_goes_on_when_the_run_does()
    {
        var log = new List<string>();
        using var music = new LiveMusic(Stairs(), Player(new float[SongPlayer.Rate * 2 * 101]), log.Add) { Playing = new("Some scenario", new(1000, 7), 60) };
        var monitor = new RunMonitor();
        var block = new float[SongPlayer.Rate / 10 * 2];
        for (int i = 0; i < 850; i++)
        {
            // Paused from 20.5 to 40. The panel is hidden, but seen at 30 for two seconds, a second further than before.
            double now = i / 10.0, run = now < 20.5 ? now : now < 40 ? 21 : now - 19;
            bool hidden = now is >= 20.5 and < 30 or >= 32 and < 40;
            var reading = hidden ? null : new Reading(100 + (int)Math.Min(run, 60), 900, (int)Math.Min(run * 2, 120), (int)Math.Min(run * 2, 120));
            if (reading != null) monitor.Feed(reading, now, Array.Empty<Trigger>());
            music.Feed(monitor, reading, now);
            music.Fill(block);
            if (Math.Abs(now - 39) < 0.01) Assert.DoesNotContain("Resumed", log);
        }
        output.WriteLine(string.Join("\n", log));
        Assert.Single(log, "Resumed");
        Assert.Single(log, l => l.Contains("Paused at 20"));
        var end = Assert.Single(log, l => l.Contains("Ending"));
        Assert.InRange(double.Parse(end.TrimStart().Split(' ')[0], CultureInfo.InvariantCulture), 59.7, 62.4);
    }

    // ---- Speed

    [Fact]
    public void Something_new_takes_no_time_worth_mentioning()
    {
        var random = new Random(3);
        var parts = string.Join(", ", Enumerable.Range(0, 30).Select(i => $"{{ \"from\": {i * 20}, \"bucket\": {random.Next(1, 6)} }}"));
        var jumps = string.Join(", ", Enumerable.Range(0, 60).Select(i => (From: i == 0 ? 1190 : random.Next(8, 1190), To: random.Next(0, 297) * 4)).Select(j => (j.From, To: j.To + j.From % 4)).Where(j => j.From != j.To)
            .Select(j => $"{{ \"from\": {Number(j.From * 0.5)}, \"to\": {Number(j.To * 0.5)}, \"rating\": {random.Next(70, 101)} }}"));
        var song = Make(300, parts, jumps, 595, quiet: true, more: "\"alternatives\": [{ \"track\": \"quiet\", \"from\": 40, \"to\": 400, \"bucket\": 1 }]");
        var clock = Stopwatch.StartNew();
        var music = Started(song, 100_000);
        double load = clock.Elapsed.TotalMilliseconds;
        Go(music, 0, 60);
        music.EndAt(100_000);
        var (changes, others) = (new List<double>(), new List<double>());
        double both = 0;
        long bytes = 0;
        for (int i = 0; i < 24000; i++)
        {
            bool change = i % 80 == 0;
            if (change) music.Wanted = random.Next(0, 101);
            long before = GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            music.Feed(60 + i / 8.0);
            // The next beat, which is when it looks for a way, comes in one of the next 4.
            both = (i % 4 == 0 ? 0 : both) + clock.Elapsed.TotalMilliseconds;
            if (i % 4 == 3) (i % 80 == 3 ? changes : others).Add(both);
            bytes += GC.GetAllocatedBytesForCurrentThread() - before;
        }
        string Of(List<double> times) => FormattableString.Invariant($"{times.Order().ElementAt(times.Count / 2):0.000} ms, 99% below {times.Order().ElementAt(times.Count * 99 / 100):0.00}, most {times.Max():0.00}");
        output.WriteLine($"Load {load:0} ms. With something new: {Of(changes)}. Without: {Of(others)}. {bytes / 6000} bytes per beat");
        Assert.True(changes.Order().ElementAt(changes.Count / 2) < 10); // far more than it takes, as this PC may be busy
        foreach (var times in new[] { changes, others }) Assert.InRange(times.Order().ElementAt(times.Count * 99 / 100), 0, 50);
        Assert.InRange(bytes / 6000, 0, 400);                           // the instruction itself, and nothing for finding the way
    }

    [Fact]
    public void The_largest_song_there_can_be_does_not_take_forever()
    {
        // As bad as it gets: every track all along, and short loops everywhere.
        var random = new Random(4);
        var parts = string.Join(", ", Enumerable.Range(0, 400).Select(i => $"{{ \"from\": {Number(i * 4 * 4 * 0.4 / 2)}, \"bucket\": {random.Next(1, 6)} }}"));
        var jumps = string.Join(", ", Enumerable.Range(0, 300).Select(i => i == 0 ? 4990 : random.Next(80, 4990)).Select(b => $"{{ \"from\": {Number(Math.Round(b * 0.4, 6))}, \"to\": {Number(Math.Round((b - 4 * random.Next(1, 20)) * 0.4, 6))} }}"));
        string file = "{ \"file\": \"audio/a.mp3\" }", alternative = string.Join(", ", new[] { "a", "b", "c" }.Select((n, i) => $"{{ \"track\": \"{n}\", \"from\": 0, \"to\": 1992, \"bucket\": {i + 1} }}"));
        var song = Song.Parse(With(Five, $$"""
            { "format": 3, "title": "Test", "length": 2000, "beatsPerBar": 4, "beats": [{{string.Join(", ", Enumerable.Range(0, 4997).Select(i => Number(Math.Round(i * 0.4, 6))))}}],
              "tracks": { "main": {{file}}, "a": {{file}}, "b": {{file}}, "c": {{file}} }, "parts": [{{parts}}], "alternatives": [{{alternative}}], "jumps": [{{jumps}}],
              "starts": [{ "at": 0 }], "endings": [{ "on": "end" }], "leave": 1996, "limits": { "beatsBetweenJumps": 16 } }
            """));
        var clock = Stopwatch.StartNew();
        var music = Started(song);
        double load = clock.Elapsed.TotalSeconds, most = 0;
        for (int i = 0; i < 400; i++)
        {
            if (i % 20 == 0) music.Wanted = random.Next(0, 101);
            clock.Restart();
            music.Feed(i * 0.4);
            most = Math.Max(most, clock.Elapsed.TotalSeconds);
        }
        output.WriteLine(FormattableString.Invariant($"Load {load:0.0} s, longest beat {most * 1000:0} ms"));
        Assert.True(load < 20 && most < 2);
    }
}

/// <summary>In the songs of the tests, each place is called after its level.</summary>
static class Levels
{
    extension(Place place) { public int Bucket => int.Parse(place.Name); }
    extension(PlayBeat beat) { public int Bucket => beat.Place!.Bucket; }
    public static int BucketAt(this Song song, int beat) => song.PartAt(beat).Bucket;
}
