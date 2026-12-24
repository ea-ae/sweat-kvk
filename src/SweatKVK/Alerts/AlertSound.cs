using System.Collections.Concurrent;
using System.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.SpeechSynthesis;

namespace SweatKVK;

/// <summary>Built-in sounds, generated except for the pipe, and playback of those, of Windows' voice and of sound files.</summary>
public static class AlertSound
{
    const int Rate = 44100;

    /// <summary>A trigger with this as its sound speaks instead.</summary>
    public const string Voice = "Voice";

    // Each is short, because a trigger can change its pitch and play it several times. Beeps usually play three times:
    // in-game sounds are single hits, so the rhythm sets them apart.
    static readonly (string Name, int Times, Func<double[]> Make)[] Sounds =
    {
        ("Beep", 3, () => Pip(1500, 0.06, 0)),
        ("Soft beep", 1, () => Soft(1000, 0.15)),
        ("Retro beep", 3, () => Pip(1000, 0.06, 0, Square)),
        ("Buzzer", 1, () => Pip(140, 0.5, 0, Square)),
        ("Chirp", 3, () => Slide(1200, 2400, 0.06)),
        ("Ding", 1, () => Pluck(1760, 0.8)),
        ("Bell", 1, () => Mix(Pluck(880, 1), Pluck(2112, 0.7), Pluck(3459, 0.4))),
        ("Wood block", 1, () => Join(Pluck(1000, 0.07), Silence(0.08), Pluck(1000, 0.07), Silence(0.08), Pluck(750, 0.07))),
        ("Knock", 1, () => Join(Pluck(180, 0.1), Silence(0.05), Pluck(180, 0.1), Silence(0.05), Pluck(180, 0.1))),
        ("Siren", 1, () => Join(Slide(600, 1300, 0.25), Slide(1300, 600, 0.25), Slide(600, 1300, 0.25), Slide(1300, 600, 0.25))),
        ("SOS", 1, () => Join(Morse(0.05), Silence(0.08), Morse(0.13), Silence(0.08), Morse(0.05))),
        ("Level up", 1, () => Join(new[] { 523.0, 659, 784, 1047, 1319, 1568 }.Select(hz => Pip(hz, 0.07, 0, Square)).ToArray())),
        ("Sad trombone", 1, () => Join(Brass(233, 0.3), Brass(220, 0.3), Brass(208, 0.3), Brass(196, 1.1, sad: true))),
        ("Horn", 1, () => Join(Honk(0.12), Silence(0.05), Honk(0.12), Silence(0.05), Honk(0.7))),
        ("Boing", 1, Boing),
        ("Dubstep intro", 1, Dubstep),
        ("Metal pipe", 1, () => Recording("pipe.wav")),
    };

    // No longer offered, but still played for triggers that already use them.
    static readonly (string Name, Func<double[]> Make)[] Retired =
    {
        ("Pips", () => Repeat(Pip(1500))),
        ("High pips", () => Repeat(Pip(2200))),
        ("Low pips", () => Repeat(Pip(900))),
        ("Fast pips", () => Repeat(Pip(1500, 0.025, 0.02))),
        ("Slow pips", () => Repeat(Pip(1500, 0.07, 0.08))),
        ("Double pips", () => Repeat(Pip(1500), Pip(1500, gap: 0.155))),
        ("Triple pips", () => Repeat(Pip(1500), Pip(1500), Pip(1500, gap: 0.105))),
        ("Rising pips", () => Repeat(Pip(1200), Pip(1500), Pip(1900, gap: 0.105))),
        ("Falling pips", () => Repeat(Pip(1900), Pip(1500), Pip(1200, gap: 0.105))),
        ("Retro pips", () => Repeat(Pip(1000, wave: Square))),
        ("Short pips", () => Join(Pip(1500), Pip(1500), Pip(1500))),
        ("Single beep", () => Pip(1500, 0.2, 0)),
        ("Trill", () => Repeat(Pip(1400, 0.04, 0), Pip(1800, 0.04, 0))),
        ("Chirps", () => Repeat(Slide(1200, 2400, 0.06), Silence(0.06))),
        ("Crickets", () => Join(Cricket(), Silence(0.2), Cricket(), Silence(0.2), Cricket())),
        ("Digital watch", () => Join(Pip(2050, 0.06, 0.06), Pip(2050, 0.06, 0.4), Pip(2050, 0.06, 0.06), Pip(2050, 0.06, 0))),
        ("Alarm", () => Repeat(Pip(980, 0.12, 0, Square), Pip(740, 0.12, 0, Square))),
        ("Phone", () => Repeat(Pip(1100, 0.03, 0), Pip(1400, 0.03, 0))),
        ("Double buzz", () => Join(Pip(170, 0.12, 0.08, Square), Pip(170, 0.12, 0, Square))),
        ("Wrong answer", () => Join(Pip(330, 0.15, 0.03, Square), Pip(220, 0.35, 0, Square))),
        ("Correct answer", () => Join(Pluck(880, 0.12), Pluck(1319, 0.4))),
        ("Two-note", () => Repeat(Pluck(660, 0.14), Pluck(440, 0.14))),
        ("Ding dong", () => Join(Pluck(1319, 0.35), Pluck(1047, 0.65))),
        ("Sonar", () => Mix(Pluck(1200, 1), Join(Silence(0.3), Pluck(1200, 0.7).Select(s => s * 0.3).ToArray()))),
        ("Xylophone up", () => Join(Pluck(1047, 0.1), Pluck(1319, 0.1), Pluck(1568, 0.1), Pluck(2093, 0.4))),
        ("Xylophone down", () => Join(Pluck(2093, 0.1), Pluck(1568, 0.1), Pluck(1319, 0.1), Pluck(1047, 0.4))),
        ("Fanfare", () => Join(Pip(784, 0.09, 0.02, Square), Pip(784, 0.09, 0.02, Square), Pip(784, 0.09, 0.02, Square), Pip(1047, 0.4, 0, Square))),
        ("Coin", () => Join(Pip(988, 0.07, 0, Square), Pluck(1319, 0.45, Square))),
        ("Game over", () => Join(Pip(523, 0.15, 0.03, Square), Pip(415, 0.15, 0.03, Square), Pip(330, 0.15, 0.03, Square), Pip(262, 0.4, 0, Square))),
        ("Laser", () => Slide(2600, 300, 0.25)),
        ("Lasers", () => Repeat(Slide(2600, 500, 0.12), Silence(0.04))),
        ("Power up", () => Slide(300, 1800, 0.5)),
        ("Power down", () => Slide(1400, 200, 0.6)),
        ("Bubbles", () => Join(Slide(400, 1100, 0.07), Silence(0.06), Slide(550, 1400, 0.07), Silence(0.06), Slide(450, 1200, 0.07))),
        ("Wobble", () => Build(0.8, t => Edges(t, 0.8) * Math.Sin(2 * Math.PI * 700 * t + 12 * Math.Sin(2 * Math.PI * 8 * t)))),
        ("Whistle", () => Join(Slide(1400, 2300, 0.2), Silence(0.05), Slide(1500, 2600, 0.12), Slide(2600, 1200, 0.25))),
        ("Heartbeat", () => Join(Pluck(90, 0.15), Pluck(75, 0.2), Silence(0.3), Pluck(90, 0.15), Pluck(75, 0.2))),
        ("Shaker", () => Repeat(Hiss(0.05), Silence(0.05))),
    };

    public static readonly string[] Names = Sounds.Select(s => s.Name).ToArray();

    static readonly ConcurrentDictionary<string, double[]> Rendered = new(), Spoken = new();

    // Kept alive while the sound plays.
    static SoundPlayer? _player;
    static MediaPlayer? _filePlayer;
    static bool _playerAlerts, _filePlayerAlerts; // whether they play an alert, rather than something the user asked to hear
    static Trigger? _fileOf; // whose file it plays
    static readonly AlertQueue Queue = new();
    static int _stops;
    static readonly Dictionary<Trigger, MediaPlayer> Loops = new();

    public static bool IsBuiltIn(string sound) => sound == Voice || Names.Contains(sound) || Retired.Any(s => s.Name == sound);

    /// <summary>How often a sound plays unless changed.</summary>
    public static int UsualTimes(string sound) => Sounds.FirstOrDefault(s => s.Name == sound) is { Times: > 0 } found ? found.Times : 1;

    /// <summary>Plays a trigger's sound now. Cuts off any other built-in sound.</summary>
    /// <param name="mainVolume">From 0 to 100. The trigger's own volume is a part of it.</param>
    public static async Task PlayAsync(int mainVolume, Trigger trigger)
    {
        if (!PlayFile(mainVolume, trigger, false)) PlaySamples(mainVolume, trigger, await SamplesAsync(trigger), false);
    }

    /// <summary>
    /// Plays an alert once earlier ones are done, so that triggers going off together are all heard.
    /// Unlike a sound the user asked for, <see cref="StopAlerts"/> ends it.
    /// </summary>
    public static async Task QueueAsync(int mainVolume, Trigger trigger)
    {
        int stops = _stops;
        bool file = IsFile(trigger);
        var samples = file ? null : await SamplesAsync(trigger);
        if (stops != _stops) return;
        var length = TimeSpan.FromSeconds(samples == null ? Count(trigger) : (double)samples.Length / Rate);
        if (file && _fileOf == trigger && _filePlayer?.PlaybackSession is { PlaybackState: MediaPlaybackState.Playing } playing
            && playing.NaturalDuration - playing.Position > AlertQueue.Tail) return; // how long a file is only shows now
        if (Queue.Add(trigger, length, DateTime.UtcNow) is not { } wait) return;
        if (wait > TimeSpan.Zero) await Task.Delay(wait);
        if (stops != _stops) return; // the run is over by now
        if (samples == null) PlayFile(mainVolume, trigger, true);
        else PlaySamples(mainVolume, trigger, samples, true);
    }

    /// <summary>Plays an alert at once and from its start, even if it is still playing.</summary>
    public static async Task RestartAsync(int mainVolume, Trigger trigger)
    {
        int stops = _stops;
        if (PlayFile(mainVolume, trigger, true)) return;
        var samples = await SamplesAsync(trigger);
        if (stops == _stops) PlaySamples(mainVolume, trigger, samples, true);
    }

    /// <summary>Ends every alert at once, also looping ones and those still waiting for their turn.</summary>
    public static void StopAlerts()
    {
        _stops++;
        Queue.Clear();
        if (_playerAlerts) _player?.Stop();
        if (_filePlayerAlerts) { _filePlayer?.Dispose(); _filePlayer = null; }
        _playerAlerts = _filePlayerAlerts = false;
        Loop(0, Array.Empty<Trigger>());
    }

    /// <summary>Keeps exactly these triggers' sounds going round, alongside anything else that plays.</summary>
    public static void Loop(int mainVolume, IReadOnlyCollection<Trigger> wanted)
    {
        foreach (var old in Loops.Keys.Where(t => !wanted.Contains(t)).ToList())
        {
            Loops.Remove(old, out var player);
            player!.Dispose();
        }
        foreach (var trigger in wanted)
        {
            if (Loops.TryGetValue(trigger, out var playing)) { playing.Volume = Loudness(mainVolume, trigger); continue; }
            var player = Loops[trigger] = new MediaPlayer { Volume = Loudness(mainVolume, trigger), IsLoopingEnabled = true };
            player.CommandManager.IsEnabled = false;
            _ = StartLoopAsync(player, trigger);
        }
    }

    static async Task StartLoopAsync(MediaPlayer player, Trigger trigger)
    {
        // A file goes round as it is. The short built-in sounds need a moment of rest in between.
        MediaSource Generated(double[] samples) =>
            MediaSource.CreateFromStream(new MemoryStream(ToWav(Join(samples, Silence(0.4)), 1)).AsRandomAccessStream(), "audio/wav");
        bool file = IsFile(trigger);
        var samples = file ? null : await SamplesAsync(trigger);
        if (Loops.GetValueOrDefault(trigger) != player) return; // stopped meanwhile
        if (file) player.MediaFailed += (_, _) => { if (file) { file = false; player.Source = Generated(Render(Names[0])); player.Play(); } };
        player.Source = file ? FileSource(trigger) : Generated(samples!);
        player.Play();
    }

    static MediaSource FileSource(Trigger trigger) => MediaSource.CreateFromUri(new Uri(Path.GetFullPath(Settings.SoundPath(trigger.Sound))));

    public static bool IsFile(Trigger trigger) => !IsBuiltIn(trigger.Sound) && File.Exists(Settings.SoundPath(trigger.Sound));

    static int Count(Trigger trigger) => Math.Clamp(trigger.Times, 1, 10);

    static double Loudness(int mainVolume, Trigger trigger) => mainVolume / 100.0 * Math.Clamp(trigger.Volume, 0, 100) / 100;

    static bool PlayFile(int mainVolume, Trigger trigger, bool alert)
    {
        if (!IsFile(trigger)) return false;
        _filePlayer?.Dispose();
        var player = _filePlayer = new MediaPlayer { Volume = Loudness(mainVolume, trigger) };
        (_filePlayerAlerts, _fileOf) = (alert, trigger);
        player.CommandManager.IsEnabled = false; // stay out of Windows' media controls
        int left = Count(trigger) - 1;
        player.MediaEnded += (_, _) => { if (left-- > 0) { player.PlaybackSession.Position = TimeSpan.Zero; player.Play(); } };
        player.MediaFailed += (_, _) => { if (_filePlayer == player) PlaySamples(mainVolume, trigger, Render(Names[0]), alert); };
        player.Source = FileSource(trigger);
        player.Play();
        return true;
    }

    static void PlaySamples(int mainVolume, Trigger trigger, double[] samples, bool alert)
    {
        _playerAlerts = alert;
        _player = new SoundPlayer(new MemoryStream(ToWav(samples, Loudness(mainVolume, trigger))));
        _player.Play();
    }

    /// <summary>Everything a trigger plays when it goes off, before volume.</summary>
    public static async Task<double[]> SamplesAsync(Trigger trigger) =>
        Shape(trigger.Sound == Voice ? await SpeakAsync(trigger.Say) : await Task.Run(() => Render(trigger.Sound)), trigger.Pitch, Count(trigger));

    /// <summary>Samples of a built-in sound, from -1 to 1. Falls back to the first one, for instance when a file is gone.</summary>
    public static double[] Render(string name) => Rendered.GetOrAdd(name, _ =>
        (Sounds.FirstOrDefault(s => s.Name == name).Make ?? Retired.FirstOrDefault(s => s.Name == name).Make ?? Sounds[0].Make)());

    /// <summary>Changes the pitch like a tape does, so higher is also quicker, and repeats the sound with pauses to match.</summary>
    public static double[] Shape(double[] sound, int semitones, int times)
    {
        var once = semitones == 0 ? sound : Resample(sound, Math.Pow(2, Math.Clamp(semitones, -12, 12) / 12.0));
        var pause = Silence(Math.Clamp((double)once.Length / Rate * 0.8, 0.04, 0.3));
        return Join(Enumerable.Range(0, times).SelectMany(i => i == 0 ? new[] { once } : new[] { pause, once }).ToArray());
    }

    static double[] Resample(double[] sound, double speed) => Enumerable.Range(0, (int)(sound.Length / speed)).Select(i =>
    {
        double at = i * speed;
        int j = (int)at;
        return j + 1 < sound.Length ? sound[j] + (sound[j + 1] - sound[j]) * (at - j) : sound[^1];
    }).ToArray();

    // ---- Windows' own voice, which works offline

    static async Task<double[]> SpeakAsync(string text)
    {
        text = text.Trim();
        if (text.Length > 100) text = text[..100];
        if (Spoken.TryGetValue(text, out var known)) return known;
        try
        {
            using var voice = new SpeechSynthesizer();
            using var stream = await voice.SynthesizeTextToStreamAsync(text);
            using var copy = new MemoryStream();
            await stream.AsStreamForRead().CopyToAsync(copy);
            if (FromWav(copy.ToArray()) is { } spoken) return Spoken[text] = spoken;
        }
        catch (Exception) { } // no voice installed, or it refuses: a beep is better than silence
        return Render(Names[0]);
    }

    /// <summary>Reads 16-bit mono, without the silence around it, or null if there is nothing to hear.</summary>
    static double[]? FromWav(byte[] wav)
    {
        int rate = 0;
        for (int at = 12; at + 8 <= wav.Length;)
        {
            var id = System.Text.Encoding.ASCII.GetString(wav, at, 4);
            int size = (int)Math.Min(BitConverter.ToUInt32(wav, at + 4), (uint)(wav.Length - at - 8));
            if (id == "fmt ")
            {
                if (BitConverter.ToInt16(wav, at + 10) != 1 || BitConverter.ToInt16(wav, at + 22) != 16) return null;
                rate = BitConverter.ToInt32(wav, at + 12);
            }
            else if (id == "data" && rate > 0)
            {
                var samples = Enumerable.Range(0, size / 2).Select(i => BitConverter.ToInt16(wav, at + 8 + i * 2) / 32768.0).ToArray();
                int first = Array.FindIndex(samples, s => Math.Abs(s) > 0.01), last = Array.FindLastIndex(samples, s => Math.Abs(s) > 0.01);
                return first < 0 ? null : Level(Resample(samples[first..(last + 1)], (double)rate / Rate), 0.8);
            }
            at += 8 + size + size % 2;
        }
        return null;
    }

    static double[] Recording(string resource)
    {
        using var stream = typeof(AlertSound).Assembly.GetManifestResourceStream(resource)!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return FromWav(copy.ToArray())!;
    }

    // ---- Making sounds

    static double[] Join(params double[][] parts) => parts.SelectMany(p => p).ToArray();

    // About a second, in whole repeats so it never stops halfway through a beep.
    static double[] Repeat(params double[][] parts)
    {
        var pattern = Join(parts);
        return Enumerable.Repeat(pattern, (int)Math.Round((double)Rate / pattern.Length)).SelectMany(p => p).ToArray();
    }

    static double[] Mix(params double[][] parts) => Enumerable.Range(0, parts.Max(p => p.Length))
        .Select(i => parts.Sum(p => i < p.Length ? p[i] : 0) / parts.Length * 1.5).ToArray();

    static double[] Build(double seconds, Func<double, double> sample) =>
        Enumerable.Range(0, (int)(Rate * seconds)).Select(i => sample((double)i / Rate)).ToArray();

    static double[] Silence(double seconds) => new double[(int)(Rate * seconds)];

    // Fades in and out over 4 ms so it doesn't click.
    static double Edges(double t, double length) => 0.44 * Math.Clamp(Math.Min(t, length - t) / 0.004, 0, 1);

    static double Sine(double phase) => Math.Sin(2 * Math.PI * phase);

    // Quieter than a sine, because its overtones make it sound louder.
    static double Square(double phase) => phase % 1 < 0.5 ? 0.5 : -0.5;

    static double[] Pip(double hz, double on = 0.040, double gap = 0.035, Func<double, double>? wave = null) =>
        Build(on + gap, t => Edges(t, on) * (wave ?? Sine)(hz * t));

    // One quiet beep that swells and fades instead of starting and stopping.
    static double[] Soft(double hz, double seconds) =>
        Build(seconds, t => 0.22 * Sine(hz * t) * Math.Pow(Math.Sin(Math.PI * t / seconds), 2));

    static double[] Level(double[] sound, double peak)
    {
        double loudest = Math.Max(1e-9, sound.Max(Math.Abs));
        return sound.Select(s => s * peak / loudest).ToArray();
    }

    // A tone whose pitch changes: hz gives it over time, sample turns the number of waves so far into sound.
    static double[] Glide(double seconds, Func<double, double> hz, Func<double, double, double> sample)
    {
        double waves = 0;
        return Build(seconds, t => { waves += hz(t) / Rate; return sample(waves, t); });
    }

    // Overtones up to a soft cutoff, as in brass or a synth with a filter.
    static double Rich(double waves, double hz, double cutoff)
    {
        double sum = 0;
        for (int k = 1; k <= 30 && k * hz < 9000; k++) sum += Sine(k * waves) / k / (1 + Math.Pow(k * hz / cutoff, 4));
        return sum;
    }

    static double[] Brass(double note, double seconds, bool sad = false) => Level(Glide(seconds,
        t => note * (1 - 0.06 * Math.Exp(-t / 0.04)) * (sad ? 1 + 0.03 * Sine(5.5 * t) - 0.07 * t : 1),
        (waves, t) => Rich(waves, note, 500 + 1100 * Math.Min(1, t / 0.08)) * Math.Clamp(Math.Min(t / 0.03, (seconds - t) / 0.07), 0, 1)), 0.5);

    static double[] Honk(double seconds) => Level(Glide(seconds, t => 1 - 0.04 * Math.Exp(-t / 0.02) - 0.05 * Math.Max(0, t - seconds + 0.15) / 0.15,
        (waves, t) => new[] { 466.0, 470, 587, 698 }.Sum(hz => Rich(waves * hz, hz, 3500)) * Math.Clamp(Math.Min(t, seconds - t) / 0.012, 0, 1)), 0.5);

    static double[] Boing() => Level(Glide(0.9, t => 190 + 150 * Math.Exp(-5 * t) + 110 * Math.Exp(-2.5 * t) * Sine(13 * t),
        (waves, t) => (Sine(waves) + 0.5 * Sine(2 * waves) + 0.25 * Sine(3 * waves)) * Math.Min(1, t / 0.004) * Math.Exp(-3.5 * t) * (0.9 - t)), 0.55);

    // Two beats of build-up, then four of wobbling bass, at 140 beats per minute.
    static double[] Dubstep()
    {
        const double beat = 60 / 140.0;
        var random = new Random(2);
        double Snare(double t) => t < 0 ? 0 : (0.7 * (random.NextDouble() * 2 - 1) + 0.5 * Sine(190 * t)) * Math.Exp(-t * 16);
        double Kick(double t) => t < 0 ? 0 : Sine(50 * t + 6 * (1 - Math.Exp(-t * 30))) * Math.Exp(-t * 9);
        var build = Glide(2 * beat, t => 250 * Math.Pow(8, t / (2 * beat)), (waves, t) =>
        {
            double step = t < beat ? beat / 2 : beat / 4;
            return t > 1.85 * beat ? 0 : (0.25 * Rich(waves, 600, 3000) + 0.5 * Snare(t % step)) * (0.3 + 0.7 * t / (2 * beat));
        });
        double[] notes = { 55, 55, 65.4, 49 }, wobbles = { 3, 2, 4, 6 };
        int At(double t) => Math.Min(3, (int)(t / beat));
        var drop = Glide(4 * beat, t => notes[At(t)], (waves, t) =>
        {
            double open = 0.5 - 0.5 * Math.Cos(2 * Math.PI * wobbles[At(t)] * (t / beat));
            return (0.8 * Rich(waves, notes[At(t)], 150 + 2400 * open * open) + Kick(t) + (t >= 2 * beat ? 0.9 * Snare(t - 2 * beat) : 0))
                * Math.Clamp((4 * beat - t) / 0.08, 0, 1);
        });
        return Level(Join(build, drop), 0.6);
    }

    // Struck: starts at once and dies away.
    static double[] Pluck(double hz, double seconds, Func<double, double>? wave = null) =>
        Build(seconds, t => 0.6 * (wave ?? Sine)(hz * t) * Math.Min(1, t / 0.003) * Math.Pow(1 - t / seconds, 2));

    static double[] Slide(double from, double to, double seconds) =>
        Build(seconds, t => Edges(t, seconds) * Sine(from * t + (to - from) * t * t / (2 * seconds)));

    static double[] Hiss(double seconds)
    {
        var random = new Random(1);
        return Build(seconds, t => 0.5 * (random.NextDouble() * 2 - 1) * Math.Pow(1 - t / seconds, 2));
    }

    static double[] Cricket() => Join(Enumerable.Repeat(Pip(3200, 0.02, 0.015), 5).ToArray());

    static double[] Morse(double on) => Join(Pip(800, on, 0.04), Pip(800, on, 0.04), Pip(800, on, 0.04));

    static byte[] ToWav(double[] samples, double volume)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int bytes = samples.Length * 2;
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8);
        w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(Rate); w.Write(Rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(bytes);
        foreach (var s in samples) w.Write((short)(s * volume * short.MaxValue));
        w.Flush();
        return ms.ToArray();
    }
}