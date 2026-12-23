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

    public static CutTable Load(string file) => JsonSerializer.Deserialize<CutTable>(File.ReadAllText(file), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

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

    readonly float[] _song; // both channels in turn
    readonly CutTable _cuts;
    readonly List<Voice> _voices = new();
    Voice? _playing, _stopped;
    long _mixed, _stopAt;
    bool _held;

    public SongPlayer(float[] song, CutTable cuts) => (_song, _cuts) = (song, cuts);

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
            // The layers would need separate recordings of the calm part. Without them it is always the full band.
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
        foreach (var voice in _voices) voice.Mix(to, _mixed);
        for (int i = 0; i < to.Length; i++) to[i] = Math.Clamp(to[i] * (float)Volume, -1, 1);
        if (_held) for (int i = 0; i < 2 * Cut && i < to.Length; i++) to[i] *= i / 2 / (float)Cut; // no click
        _held = false;
        _mixed += to.Length / 2;
        _voices.RemoveAll(v => v.OverAt(_mixed));
    }

    /// <summary>A stretch of the song without cuts, possibly faster or slower.</summary>
    sealed class Voice
    {
        const int Splice = Rate / 50, Search = Rate * 6 / 1000, Tolerance = Rate * 8 / 1000;
        const double GainFor = 3; // seconds

        readonly float[] _song;
        readonly long _start;
        readonly double _gain;
        readonly List<(long At, double From, double Stretch)> _parts = new(); // the tempo from each output sample on
        long _shift;       // from output to song samples, now
        long _next, _spliceAt = long.MinValue; // the one it changes to, and since when
        long _endAt = long.MaxValue;
        int _endOver = 1;

        public Voice(float[] song, long start, double from, double to, double stretch, double gain)
        {
            (_song, _start, _gain, To) = (song, start, gain, to);
            _parts.Add((start, from, stretch));
            _shift = _next = (long)Math.Round(from * Rate) - start;
        }

        /// <summary>The beat up to which it was told to play, in seconds.</summary>
        public double To { get; private set; }

        public void Extend(double to, double stretch)
        {
            if (Math.Abs(stretch - _parts[^1].Stretch) > 1e-6) _parts.Add((OutputAt(To), To, stretch));
            To = to;
        }

        public long OutputAt(double song)
        {
            var part = _parts.LastOrDefault(p => p.From <= song + 1e-9, _parts[0]);
            return part.At + (long)Math.Round((song - part.From) * part.Stretch * Rate);
        }

        double SongAt(long output)
        {
            var part = _parts.LastOrDefault(p => p.At <= output, _parts[0]);
            return part.From + (output - part.At) / part.Stretch / Rate;
        }

        public double BeatNear(long output, IEnumerable<double> beats)
        {
            double song = SongAt(output), beat = beats.DefaultIfEmpty(song).MinBy(b => Math.Abs(b - song));
            return Math.Abs(beat - song) < 0.12 ? beat : song;
        }

        /// <summary>Fades out from an output sample on, unless it ends sooner anyway.</summary>
        public void End(long at, int over)
        {
            if (_endAt == long.MaxValue || at + over < _endAt + _endOver || over > Cut) (_endAt, _endOver) = (at, over);
        }

        public bool OverAt(long output) => output >= _endAt + _endOver && _endAt != long.MaxValue;

        public void Mix(float[] to, long first)
        {
            int count = to.Length / 2;
            for (int i = 0; i < count; i++)
            {
                long at = first + i, since = at - (_start - Cut / 2);
                if (since < 0) continue;
                if (at >= _endAt + _endOver && _endAt != long.MaxValue) break;
                double volume = since < Cut ? Math.Sin(Math.PI / 2 * since / Cut) : 1;
                if (at > _endAt) volume *= Math.Cos(Math.PI / 2 * (at - _endAt) / _endOver);
                double age = (at - _start) / (double)Rate;
                if (_gain != 0 && age < GainFor) volume *= Math.Pow(10, _gain * (1 - Math.Max(0, age) / GainFor) / 20);

                if (_spliceAt == long.MinValue && (at & 63) == 0 && at > _start) Follow(at);
                double other = 0;
                if (_spliceAt != long.MinValue && (other = (double)(at - _spliceAt) / Splice) >= 1) (_shift, _spliceAt, other) = (_next, long.MinValue, 0);
                for (int side = 0; side < 2; side++)
                {
                    double sound = Sample(at + _shift, side);
                    if (other > 0) sound += (Sample(at + _next, side) - sound) * other;
                    to[2 * i + side] += (float)(sound * volume);
                }
            }
        }

        float Sample(long at, int side) => at >= 0 && 2 * at + side < _song.Length ? _song[2 * at + side] : 0;

        /// <summary>At another tempo, skips or repeats a few milliseconds now and then, where the sound is alike. The pitch stays.</summary>
        void Follow(long at)
        {
            long wanted = (long)Math.Round(SongAt(at) * Rate) - at;
            if (Math.Abs(wanted - _shift) <= Tolerance) return;
            double best = double.MinValue;
            for (long shift = wanted - Search; shift <= wanted + Search; shift += 2)
            {
                double product = 0, power = 1e-9;
                for (int i = 0; i < Splice; i += 4)
                {
                    float a = Sample(at + _shift + i, 0) + Sample(at + _shift + i, 1), b = Sample(at + shift + i, 0) + Sample(at + shift + i, 1);
                    product += a * b;
                    power += b * b;
                }
                if (product / Math.Sqrt(power) is var alike && alike > best) (best, _next) = (alike, shift);
            }
            _spliceAt = at;
        }
    }

    /// <summary>Reads a stereo wav of 44.1 kHz, as whole numbers of 16 bits or as floats.</summary>
    public static float[] ReadWav(string file)
    {
        using var reader = new BinaryReader(File.OpenRead(file));
        if (new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException($"{file} is no wav file");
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
                if (BitConverter.ToInt16(format, 2) != 2 || BitConverter.ToInt32(format, 4) != Rate || bits is not (16 or 32)) throw new InvalidDataException($"{file} has to be stereo, 44.1 kHz, 16 or 32 bits");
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
        throw new InvalidDataException($"{file} has no sound in it");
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