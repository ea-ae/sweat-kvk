using System.Text.Json;

namespace SweatKVK.Music;

/// <summary>The exact places to cut at. The preset only has the beats, and the band plays a bit before or after those.</summary>
public sealed class CutTable
{
    const double Same = 0.03, MostOff = 0.04;

    /// <summary>From, to, and the exact places for them, in seconds. The gain is how much louder the song gets there, in dB.</summary>
    public double[][] Cuts { get; set; } = Array.Empty<double[]>();
    /// <summary>Beat, and the exact places to leave and to land there.</summary>
    public double[][] Hits { get; set; } = Array.Empty<double[]>();
    /// <summary>The ends of clips as in the preset, and the exact places for them.</summary>
    public double[][] Parts { get; set; } = Array.Empty<double[]>();

    /// <exception cref="InvalidDataException">Something is missing in it.</exception>
    public static CutTable Parse(string json)
    {
        var table = JsonSerializer.Deserialize<CutTable>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        bool Right(double[][]? rows, int length) => rows != null && rows.All(r => r?.Length == length && r.All(double.IsFinite));
        return table != null && Right(table.Cuts, 5) && Right(table.Hits, 3) && Right(table.Parts, 2) ? table : throw new InvalidDataException("cuts.json: every cut needs 5 numbers, every hit 3 and every part 2");
    }

    public (double Leave, double Land, double Gain) Find(double from, double to) =>
        Cuts.FirstOrDefault(c => Math.Abs(c[0] - from) < Same && Math.Abs(c[1] - to) < Same) is { } cut ? (cut[2], cut[3], cut[4]) : (Leave(from), Land(to), 0);

    public double Leave(double beat) => Hit(beat, 1);
    public double Land(double beat) => Hit(beat, 2);
    public double Part(double time) => Parts.FirstOrDefault(p => Math.Abs(p[0] - time) < 0.001) is { } part ? part[1] : time;

    double Hit(double beat, int column) =>
        Hits.FirstOrDefault(h => Math.Abs(h[0] - beat) < 0.001) is { } hit && Math.Abs(hit[column] - beat) < MostOff ? hit[column] : beat;
}

/// <summary>Turns instructions into sound. Its clock is the sound itself, so the state machine has to run on <see cref="Now"/>.</summary>
public sealed class SongPlayer : IMusicOutput
{
    public const int Rate = 44100;
    const int Cut = Rate / 100;       // samples of the crossfade at a cut
    const double EndFade = 1.5;       // seconds
    const double BandOver = 0.03;     // seconds in which drums and bass come or go

    readonly float[] _song;   // both channels in turn
    readonly float[]? _quiet; // the same without drums and bass, from the start up to somewhere
    readonly Queue<(long At, double Band)> _changes = new();
    double _band = 1, _bandTo = 1;
    readonly CutTable _cuts;
    readonly List<Voice> _voices = new();
    Voice? _playing, _stopped;
    long _mixed, _stopAt;
    bool _held;

    public SongPlayer(float[] song, CutTable cuts, float[]? quiet = null) => (_song, _cuts, _quiet) = (song, cuts, quiet);

    public double Now => (double)_mixed / Rate;

    /// <summary>From 0 to 1.</summary>
    public double Volume { get; set; } = 0.5;

    public void Do(Instruction instruction)
    {
        switch (instruction)
        {
            case PlayBar bar: Play(bar); break;
            case StopSong stop: Stop(stop.At); break;
            case PlayClip clip: Play(clip); break;
            case SetLayers layers: if (layers.Volumes.TryGetValue(Follower.Band, out var band)) Set(layers.At, band); break;
        }
    }

    void Play(PlayBar bar)
    {
        double from = bar.Beats[0], to = bar.Beats[^1], stretch = bar.Lengths.Sum() / (to - from);
        if (_playing != null && Math.Abs(_playing.To - from) < 1e-6) { _playing.Extend(to, stretch); return; }
        double land, gain = 0;
        long at;
        if (_playing != null)
        {
            (var leave, land, gain) = _cuts.Find(_playing.To, from);
            at = Soon(_playing.OutputAt(leave));
            _playing.End(at - Cut / 2, Cut);
        }
        else
        {
            land = _cuts.Land(from);
            at = Soon((long)Math.Round(bar.At * Rate));
            foreach (var voice in _voices) voice.End(at - Cut / 2, Cut); // a hit may still ring
        }
        _playing = Add(new Voice(_song, at, land, to, stretch, -gain));
    }

    void Set(double when, double band)
    {
        if (_playing == null) return;
        // The tempo and the cuts so far may have moved the beats a little.
        double beat = _playing.BeatNear((long)Math.Round(when * Rate), _cuts.Hits.Select(h => h[0]));
        _changes.Enqueue((_playing.OutputAt(_cuts.Land(beat)) - (long)(BandOver * Rate), band));
    }

    /// <summary>How loud drums and bass are at each of the next samples, or null if they are all there.</summary>
    double[]? Bands(int count)
    {
        if (_quiet == null || _band == 1 && _bandTo == 1 && _changes.Count == 0) return null;
        var bands = new double[count];
        for (int i = 0; i < count; i++)
        {
            while (_changes.TryPeek(out var next) && next.At <= _mixed + i) _bandTo = _changes.Dequeue().Band;
            double step = 1 / (BandOver * Rate);
            _band = Math.Abs(_bandTo - _band) <= step ? _bandTo : _band + Math.Sign(_bandTo - _band) * step;
            bands[i] = _band;
        }
        return bands;
    }

    void Stop(double when)
    {
        if (_playing == null) return;
        // The tempo and the cuts so far may have moved the beats a little.
        double beat = _playing.BeatNear((long)Math.Round(when * Rate), _cuts.Hits.Select(h => h[0]));
        _stopAt = Soon(_playing.OutputAt(_cuts.Leave(beat)));
        _playing.End(_stopAt - Cut / 2, Cut);
        (_stopped, _playing) = (_playing, null);
    }

    void Play(PlayClip clip)
    {
        if (clip.Clip.Parts.Count == 0)
        {
            _stopped?.End(_stopAt, (int)(Math.Max(0.1, clip.Clip.Ring) * Rate));
            return;
        }
        long at = _stopped != null ? _stopAt : Soon((long)Math.Round(clip.At * Rate));
        for (int i = 0; i < clip.Clip.Parts.Count; i++)
        {
            double from = _cuts.Part(clip.Clip.Parts[i][0]), to = _cuts.Part(clip.Clip.Parts[i][1]);
            var voice = Add(new Voice(_song, at, from, to, 1, 0));
            at += (long)Math.Round((to - from) * Rate);
            if (i < clip.Clip.Parts.Count - 1) voice.End(at - Cut / 2, Cut);
            else if (clip.Clip.Ring > 0) voice.End(at, (int)(clip.Clip.Ring * Rate));
            else voice.End(at - (int)(EndFade * Rate), (int)(EndFade * Rate));
        }
        _stopped = null;
    }

    /// <summary>Plays one cut with some seconds around it, instead of anything else.</summary>
    public void Audition(double from, double to, double before = 5, double after = 6)
    {
        long start = Silence() + Cut;
        var cut = _cuts.Find(from, to);
        long at = start + (long)Math.Round(before * Rate);
        Add(new Voice(_song, start, cut.Leave - before, cut.Leave, 1, 0)).End(at - Cut / 2, Cut);
        Add(new Voice(_song, at, cut.Land, cut.Land + after, 1, -cut.Gain)).End(at + (long)((after - 0.8) * Rate), (int)(0.8 * Rate));
    }

    /// <returns>When it is silent.</returns>
    public long Silence()
    {
        foreach (var voice in _voices) voice.End(_mixed, Cut);
        (_playing, _stopped) = (null, null);
        return _mixed + Cut;
    }

    /// <summary>Silence, while the music stays where it is.</summary>
    public void Hold(float[] to)
    {
        Array.Clear(to);
        _held = true;
    }

    long Soon(long at) => Math.Max(at, _mixed + Cut / 2);

    Voice Add(Voice voice)
    {
        _voices.Add(voice);
        return voice;
    }

    /// <param name="to">Both channels in turn. What was in it is replaced.</param>
    public void Mix(float[] to)
    {
        Array.Clear(to);
        var bands = Bands(to.Length / 2);
        foreach (var voice in _voices) voice.Mix(to, _mixed, _quiet, bands);
        for (int i = 0; i < to.Length; i++) to[i] = Math.Clamp(to[i] * (float)Volume, -1, 1);
        if (_held) for (int i = 0; i < 2 * Cut && i < to.Length; i++) to[i] *= i / 2 / (float)Cut; // no click
        _held = false;
        _mixed += to.Length / 2;
        _voices.RemoveAll(v => v.OverAt(_mixed));
    }

    /// <summary>A stretch of the song without cuts, possibly a little faster or slower, which changes the pitch as little.</summary>
    sealed class Voice
    {
        const double GainFor = 3; // seconds

        readonly float[] _song;
        readonly long _start;
        readonly double _gain;
        readonly List<(double At, double From, double Stretch)> _parts = new(); // from an output sample on: the sample in the song, and the tempo
        int _part;
        long _endAt = long.MaxValue;
        int _endOver = 1;

        public Voice(float[] song, long start, double from, double to, double stretch, double gain)
        {
            (_song, _start, _gain, To) = (song, start, gain, to);
            _parts.Add((start, Math.Round(from * Rate), stretch));
        }

        /// <summary>The beat up to which it was told to play, in seconds.</summary>
        public double To { get; private set; }

        public void Extend(double to, double stretch)
        {
            if (Math.Abs(stretch - _parts[^1].Stretch) > 1e-6) _parts.Add((At(To * Rate), To * Rate, stretch));
            To = to;
        }

        double At(double song)
        {
            var part = _parts.LastOrDefault(p => p.From <= song + 1e-4, _parts[0]);
            return part.At + (song - part.From) * part.Stretch;
        }

        public long OutputAt(double song) => (long)Math.Round(At(song * Rate));

        public double BeatNear(long output, IEnumerable<double> beats)
        {
            var part = _parts.LastOrDefault(p => p.At <= output, _parts[0]);
            double song = (part.From + (output - part.At) / part.Stretch) / Rate, beat = beats.DefaultIfEmpty(song).MinBy(b => Math.Abs(b - song));
            return Math.Abs(beat - song) < 0.12 ? beat : song;
        }

        /// <summary>Fades out from an output sample on, unless it ends sooner anyway.</summary>
        public void End(long at, int over)
        {
            if (_endAt == long.MaxValue || at + over < _endAt + _endOver || over > Cut) (_endAt, _endOver) = (at, over);
        }

        public bool OverAt(long output) => output >= _endAt + _endOver && _endAt != long.MaxValue;

        public void Mix(float[] to, long first, float[]? quiet, double[]? bands)
        {
            int count = to.Length / 2;
            for (int i = 0; i < count; i++)
            {
                long at = first + i, since = at - (_start - Cut / 2);
                if (since < 0) continue;
                if (OverAt(at)) break;
                double volume = since < Cut ? Math.Sin(Math.PI / 2 * since / Cut) : 1;
                if (at > _endAt) volume *= Math.Cos(Math.PI / 2 * (at - _endAt) / _endOver);
                double age = (at - _start) / (double)Rate;
                if (_gain != 0 && age < GainFor) volume *= Math.Pow(10, _gain * (1 - Math.Max(0, age) / GainFor) / 20);

                while (_part + 1 < _parts.Count && _parts[_part + 1].At <= at) _part++;
                var (partAt, from, stretch) = _parts[_part];
                double song = from + (at - partAt) / stretch;
                long whole = (long)Math.Floor(song);
                double rest = song - whole;
                double band = bands == null || 2 * (whole + 3) >= quiet!.Length ? 1 : bands[i];
                for (int side = 0; side < 2; side++)
                {
                    double sound = band > 0 ? band * At(_song, whole, rest, side) : 0;
                    if (band < 1) sound += (1 - band) * At(quiet!, whole, rest, side);
                    to[2 * i + side] += (float)(sound * volume);
                }
            }
        }

        /// <summary>A smooth curve through the four samples around a place.</summary>
        static double At(float[] song, long at, double x, int side)
        {
            if (x < 1e-6) return Sample(song, at, side);
            double a = Sample(song, at - 1, side), b = Sample(song, at, side), c = Sample(song, at + 1, side), d = Sample(song, at + 2, side);
            return b + 0.5 * x * (c - a + x * (2 * a - 5 * b + 4 * c - d + x * (3 * (b - c) + d - a)));
        }

        static float Sample(float[] song, long at, int side) => at >= 0 && 2 * at + side < song.Length ? song[2 * at + side] : 0;
    }

    /// <summary>Reads a stereo wav of 44.1 kHz, as whole numbers of 16 bits or as floats.</summary>
    /// <exception cref="InvalidDataException">Says what is wrong.</exception>
    public static float[] ReadWav(Stream file, string called = "song.wav")
    {
        using var reader = new BinaryReader(file);
        if (new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException($"{called} is no wav file");
        reader.ReadInt32();
        reader.ReadChars(4);
        int bits = 0;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            var name = new string(reader.ReadChars(4));
            uint size = reader.ReadUInt32();
            if (name == "fmt ")
            {
                var format = reader.ReadBytes((int)size);
                bits = BitConverter.ToInt16(format, 14);
                if (BitConverter.ToInt16(format, 2) != 2 || BitConverter.ToInt32(format, 4) != Rate || bits is not (16 or 32)) throw new InvalidDataException($"{called} has to be stereo, 44.1 kHz, 16 or 32 bits");
            }
            else if (name == "data")
            {
                var song = new float[size / (bits / 8)];
                var block = new byte[1 << 20];
                for (int i = 0; i < song.Length;)
                {
                    int bytes = reader.BaseStream.ReadAtLeast(block, (int)Math.Min(block.Length, (long)(song.Length - i) * bits / 8), false) / (bits / 8) * (bits / 8);
                    if (bytes == 0) break;
                    if (bits == 32) Buffer.BlockCopy(block, 0, song, i * 4, bytes);
                    else for (int j = 0; j < bytes / 2; j++) song[i + j] = BitConverter.ToInt16(block, 2 * j) / 32768f;
                    i += bytes / (bits / 8);
                }
                return song;
            }
            else reader.BaseStream.Position += size + size % 2;
        }
        throw new InvalidDataException($"{called} has no sound in it");
    }

    public static void WriteWav(string file, IReadOnlyList<float> sound)
    {
        using var writer = new BinaryWriter(File.Create(file));
        writer.Write("RIFF"u8); writer.Write(36 + sound.Count * 2); writer.Write("WAVEfmt "u8); writer.Write(16);
        writer.Write((short)1); writer.Write((short)2); writer.Write(Rate); writer.Write(Rate * 4); writer.Write((short)4); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(sound.Count * 2);
        foreach (var s in sound) writer.Write((short)Math.Round(s * 32767));
    }
}