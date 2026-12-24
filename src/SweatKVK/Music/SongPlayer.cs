namespace SweatKVK.Music;

/// <summary>Turns instructions into sound. Its clock is the sound itself, so the music has to run on <see cref="Now"/>.</summary>
public sealed class SongPlayer
{
    public const int Rate = 44100;
    const int Cut = Rate / 100;       // samples of the crossfade at a cut
    const double EndFade = 1.5;       // seconds
    const double PauseFade = 0.6;     // seconds
    const double RingFade = 0.6;      // the same for an ending that still rings when the song goes on
    const double MostGain = 6;        // decibels, however many cuts follow each other
    const int SwitchOver = Rate * 3 / 100; // samples in which another track comes in

    readonly IReadOnlyDictionary<string, float[]> _tracks; // both channels in turn
    readonly List<Voice> _voices = new();
    Voice? _playing, _stopped;
    long _mixed, _stopAt;
    long _heldFor;                    // samples
    double _level = 1;                // goes down to 0 in a pause

    /// <param name="tracks">By name. The others may be shorter than the main one, which then plays instead.</param>
    public SongPlayer(IReadOnlyDictionary<string, float[]> tracks) => _tracks = tracks;

    public double Now => (double)_mixed / Rate;

    /// <summary>From 0 to 1.</summary>
    public double Volume { get; set; } = 0.5;
    /// <summary>Seconds in which the song comes in when it starts softly.</summary>
    public double FadeIn { get; set; }

    public void Do(Instruction instruction)
    {
        switch (instruction)
        {
            case PlayBeat beat: Play(beat); break;
            case StopSong stop: Stop(stop.Place); break;
            case PlayEnding end: Play(end); break;
        }
    }

    void Play(PlayBeat beat)
    {
        double stretch = beat.Length / (beat.To - beat.From);
        if (_playing != null && beat.Jump == null)
        {
            _playing.Extend(beat.To, stretch);
            _playing.Switch(_tracks[beat.Track], _playing.OutputAt(beat.Land) - SwitchOver);
            return;
        }
        long at;
        double gain = -(beat.Jump?.Gain ?? 0);
        int fade = beat.Soft ? Math.Max(Cut, (int)(FadeIn * Rate)) : Cut;
        if (_playing != null)
        {
            at = Soon(_playing.OutputAt(beat.Jump!.LeaveAt));
            _playing.End(at - Cut / 2, Cut);
            gain = Math.Clamp(gain + _playing.GainAt(at), -MostGain, MostGain); // the last cut may not have settled yet
        }
        else
        {
            at = Soon((long)Math.Round(beat.At * Rate));
            foreach (var voice in _voices) voice.Leave(at - Cut / 2, (int)(RingFade * Rate)); // an ending may still ring
        }
        _playing = Add(new Voice(_tracks[Song.Main], _tracks[beat.Track], at, beat.Land, beat.To, stretch, gain, fade: fade));
    }

    void Stop(double place)
    {
        if (_playing == null) return;
        _stopAt = Soon(_playing.OutputAt(place));
        _playing.End(_stopAt - Cut / 2, Cut);
        (_stopped, _playing) = (_playing, null);
    }

    void Play(PlayEnding end)
    {
        var (ending, main) = (end.Ending, _tracks[Song.Main]);
        if (ending.Parts.Length == 0)
        {
            _stopped?.End(_stopAt, (int)(Math.Max(0.1, ending.Ring) * Rate), ending.Volume);
            return;
        }
        double gain = _stopped?.GainAt(_stopAt) ?? 0;
        long at = _stopped != null ? _stopAt : Soon((long)Math.Round(end.At * Rate));
        for (int i = 0; i < ending.Parts.Length; i++)
        {
            double from = ending.Parts[i][0], to = ending.Parts[i][1];
            var voice = Add(new Voice(main, main, at, from, to, 1, gain, ending.Volume));
            at += (long)Math.Round((to - from) * Rate);
            gain = voice.GainAt(at);
            if (i < ending.Parts.Length - 1) voice.End(at - Cut / 2, Cut);
            else if (ending.Ring > 0) voice.End(at, (int)(ending.Ring * Rate));
            else voice.End(at - (int)(EndFade * Rate), (int)(EndFade * Rate));
        }
        _stopped = null;
    }

    /// <summary>Fades out, while the music stays where it is.</summary>
    public void Hold(float[] to)
    {
        Array.Clear(to);
        if (_level <= 0) return;
        foreach (var voice in _voices) voice.Mix(to, _mixed + _heldFor);
        _heldFor += to.Length / 2;
        Shape(to, -1);
    }

    void Shape(float[] sound, int direction)
    {
        for (int i = 0; i < sound.Length; i += 2)
        {
            _level = Math.Clamp(_level + direction / (PauseFade * Rate), 0, 1);
            float volume = (float)(Volume * Math.Sin(Math.PI / 2 * _level));
            for (int side = 0; side < 2; side++) sound[i + side] = Math.Clamp(sound[i + side] * volume, -1, 1);
        }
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
        Shape(to, 1);
        _heldFor = 0;
        _mixed += to.Length / 2;
        _voices.RemoveAll(v => v.OverAt(_mixed));
    }

    /// <summary>A stretch of the song without cuts, possibly a little faster or slower, which changes the pitch as little.</summary>
    sealed class Voice
    {
        const double GainFor = 2, GainBack = 9; // seconds: after a cut the volume of before it stays, then it slowly becomes the song's own

        readonly float[] _main;
        readonly List<(long At, float[] Sound)> _tracks = new(); // from an output sample on: the track to hear
        readonly long _start;
        readonly double _gain, _volume;
        readonly int _fade;
        readonly List<(double At, double From, double Stretch)> _parts = new(); // from an output sample on: the sample in the song, and the tempo
        long _endAt = long.MaxValue;
        int _endOver = 1;
        long _leavesAt = long.MaxValue;
        int _leavesOver = 1;
        double _endVolume = 1;

        public Voice(float[] main, float[] track, long start, double from, double to, double stretch, double gain, double volume = 1, int fade = Cut)
        {
            (_main, _start, _gain, _volume, _fade, To) = (main, start, gain, volume, fade, to);
            _tracks.Add((long.MinValue / 2, track));
            _parts.Add((start, Math.Round(from * Rate), stretch));
        }

        /// <summary>The beat up to which it was told to play, in seconds.</summary>
        public double To { get; private set; }

        public void Extend(double to, double stretch)
        {
            if (Math.Abs(stretch - _parts[^1].Stretch) > 1e-6) _parts.Add((At(To * Rate), To * Rate, stretch));
            To = to;
        }

        /// <summary>Goes on with another track at the same place.</summary>
        public void Switch(float[] track, long at)
        {
            if (track != _tracks[^1].Sound) _tracks.Add((Math.Max(at, _tracks[^1].At + SwitchOver), track));
        }

        double At(double song)
        {
            var part = _parts.LastOrDefault(p => p.From <= song + 1e-4, _parts[0]);
            return part.At + (song - part.From) * part.Stretch;
        }

        public long OutputAt(double song) => (long)Math.Round(At(song * Rate));

        /// <summary>How much louder than the recording it is at an output sample, in decibels.</summary>
        public double GainAt(long output) => _gain * Math.Clamp(1 - ((output - _start) / (double)Rate - GainFor) / GainBack, 0, 1);

        /// <summary>Fades out from an output sample on, unless it ends sooner anyway.</summary>
        public void End(long at, int over, double volume = 1)
        {
            if (_endAt == long.MaxValue || at + over < _endAt + _endOver || over > Cut) (_endAt, _endOver, _endVolume) = (at, over, volume);
        }

        /// <summary>Goes away from an output sample on, whether it is fading out already or not.</summary>
        public void Leave(long at, int over)
        {
            if (_leavesAt == long.MaxValue) (_leavesAt, _leavesOver) = (at, over);
        }

        public bool OverAt(long output) => output >= _endAt + _endOver && _endAt != long.MaxValue || output >= _leavesAt + _leavesOver && _leavesAt != long.MaxValue;

        public void Mix(float[] to, long first)
        {
            int count = to.Length / 2, part = 0, now = 0;
            for (int i = 0; i < count; i++)
            {
                long at = first + i, since = at - (_start - Cut / 2);
                if (since < 0) continue;
                if (OverAt(at)) break;
                double volume = since < _fade ? _volume * Math.Sin(Math.PI / 2 * since / _fade) : _volume;
                if (at > _endAt) volume *= Math.Cos(Math.PI / 2 * (at - _endAt) / _endOver) * (1 + (_endVolume - 1) * Math.Min(1, (at - _endAt) / (double)Cut));
                if (at > _leavesAt) volume *= Math.Cos(Math.PI / 2 * (at - _leavesAt) / _leavesOver);
                if (GainAt(at) is var gain && gain != 0) volume *= Math.Pow(10, gain / 20);

                while (part + 1 < _parts.Count && _parts[part + 1].At <= at) part++;
                var (partAt, from, stretch) = _parts[part];
                double song = from + (at - partAt) / stretch;
                long whole = (long)Math.Floor(song);
                double rest = song - whole;
                while (now + 1 < _tracks.Count && _tracks[now + 1].At <= at) now++;
                double old = now == 0 ? 0 : 1 - (at - _tracks[now].At) / (double)SwitchOver; // how much of the track before is still heard
                var track = Has(_tracks[now].Sound, whole);
                for (int side = 0; side < 2; side++)
                {
                    double sound = At(track, whole, rest, side);
                    if (old > 0) sound += old * (At(Has(_tracks[now - 1].Sound, whole), whole, rest, side) - sound);
                    to[2 * i + side] += (float)(sound * volume);
                }
            }
        }

        float[] Has(float[] track, long at) => 2 * (at + 3) < track.Length ? track : _main;

        /// <summary>A smooth curve through the four samples around a place.</summary>
        static double At(float[] song, long at, double x, int side)
        {
            if (x < 1e-6) return Sample(song, at, side);
            double a = Sample(song, at - 1, side), b = Sample(song, at, side), c = Sample(song, at + 1, side), d = Sample(song, at + 2, side);
            return b + 0.5 * x * (c - a + x * (2 * a - 5 * b + 4 * c - d + x * (3 * (b - c) + d - a)));
        }

        static float Sample(float[] song, long at, int side) => at >= 0 && 2 * at + side < song.Length ? song[2 * at + side] : 0;
    }

    /// <summary>Reads a stereo wav of 44.1 kHz, as whole numbers of 16 bits or as floats. It believes nothing that the file says about itself.</summary>
    /// <param name="most">Samples that are too many, of both channels together.</param>
    /// <exception cref="InvalidDataException">Says what is wrong.</exception>
    public static float[] ReadWav(Stream file, string called, long most)
    {
        using var reader = new BinaryReader(file);
        var head = reader.ReadBytes(12);
        if (head.Length < 12 || !head.AsSpan(0, 4).SequenceEqual("RIFF"u8)) throw new InvalidDataException($"{called} is no wav file");
        int bytes = 0; // of a sample
        while (file.Position + 8 <= file.Length)
        {
            uint name = reader.ReadUInt32();
            long size = Math.Min(reader.ReadUInt32(), file.Length - file.Position);
            if (name == 0x20746D66) // "fmt "
            {
                var format = reader.ReadBytes((int)Math.Min(size, 64));
                file.Position += size - format.Length + size % 2;
                int kind = format.Length < 16 ? 0 : BitConverter.ToUInt16(format, 0), bits = kind == 0 ? 0 : BitConverter.ToInt16(format, 14);
                if (kind == 0xFFFE && format.Length >= 26) kind = BitConverter.ToUInt16(format, 24); // the long form has it further on
                bytes = (kind, bits) switch { (1, 16) => 2, (3, 32) => 4, _ => 0 };
                if (bytes == 0 || BitConverter.ToInt16(format, 2) != 2 || BitConverter.ToInt32(format, 4) != Rate) throw new InvalidDataException($"{called} has to be stereo, 44.1 kHz, 16 bits or 32 bit float");
            }
            else if (name == 0x61746164 && bytes > 0) // "data"
            {
                long count = size / bytes / 2 * 2;
                if (count > most) throw new InvalidDataException($"{called} is too long");
                var song = new float[count];
                var block = new byte[1 << 20];
                for (int i = 0; i < song.Length;)
                {
                    int read = file.ReadAtLeast(block, (int)Math.Min(block.Length, (count - i) * bytes), false) / bytes;
                    if (read == 0) break;
                    if (bytes == 4) Buffer.BlockCopy(block, 0, song, i * 4, read * 4);
                    else for (int j = 0; j < read; j++) song[i + j] = BitConverter.ToInt16(block, 2 * j) / 32768f;
                    i += read;
                }
                if (bytes == 4) for (int i = 0; i < song.Length; i++) song[i] = float.IsFinite(song[i]) ? Math.Clamp(song[i], -4, 4) : 0;
                return song;
            }
            else file.Position += Math.Min(size + size % 2, file.Length - file.Position);
        }
        throw new InvalidDataException($"{called} has no sound in it");
    }
}
