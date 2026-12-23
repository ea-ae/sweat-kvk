using System.Media;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace SweatKVK;

/// <summary>Built-in sounds, all generated, and playback of those and of sound files.</summary>
public static class AlertSound
{
    const int Rate = 44100;

    // In-game sounds are single hits, so the first ones are quick runs of pips: the rhythm sets them apart.
    static readonly (string Name, Func<double[]> Make)[] Sounds =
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
        ("Soft beep", () => Soft(1000, 0.15)),
        ("Soft high beep", () => Soft(1500, 0.12)),
        ("Soft low beep", () => Soft(600, 0.18)),
        ("Soft blip", () => Soft(1200, 0.1)),
        ("Trill", () => Repeat(Pip(1400, 0.04, 0), Pip(1800, 0.04, 0))),
        ("Chirps", () => Repeat(Slide(1200, 2400, 0.06), Silence(0.06))),
        ("Crickets", () => Join(Cricket(), Silence(0.2), Cricket(), Silence(0.2), Cricket())),
        ("Digital watch", () => Join(Pip(2050, 0.06, 0.06), Pip(2050, 0.06, 0.4), Pip(2050, 0.06, 0.06), Pip(2050, 0.06, 0))),
        ("Alarm", () => Repeat(Pip(980, 0.12, 0, Square), Pip(740, 0.12, 0, Square))),
        ("Siren", () => Join(Slide(600, 1300, 0.25), Slide(1300, 600, 0.25), Slide(600, 1300, 0.25), Slide(1300, 600, 0.25))),
        ("Phone", () => Repeat(Pip(1100, 0.03, 0), Pip(1400, 0.03, 0))),
        ("Buzzer", () => Pip(140, 0.5, 0, Square)),
        ("Double buzz", () => Join(Pip(170, 0.12, 0.08, Square), Pip(170, 0.12, 0, Square))),
        ("Wrong answer", () => Join(Pip(330, 0.15, 0.03, Square), Pip(220, 0.35, 0, Square))),
        ("Correct answer", () => Join(Pluck(880, 0.12), Pluck(1319, 0.4))),
        ("Two-note", () => Repeat(Pluck(660, 0.14), Pluck(440, 0.14))),
        ("Ding", () => Pluck(1760, 0.8)),
        ("Ding dong", () => Join(Pluck(1319, 0.35), Pluck(1047, 0.65))),
        ("Bell", () => Mix(Pluck(880, 1), Pluck(2112, 0.7), Pluck(3459, 0.4))),
        ("Sonar", () => Mix(Pluck(1200, 1), Join(Silence(0.3), Pluck(1200, 0.7).Select(s => s * 0.3).ToArray()))),
        ("Xylophone up", () => Join(Pluck(1047, 0.1), Pluck(1319, 0.1), Pluck(1568, 0.1), Pluck(2093, 0.4))),
        ("Xylophone down", () => Join(Pluck(2093, 0.1), Pluck(1568, 0.1), Pluck(1319, 0.1), Pluck(1047, 0.4))),
        ("Fanfare", () => Join(Pip(784, 0.09, 0.02, Square), Pip(784, 0.09, 0.02, Square), Pip(784, 0.09, 0.02, Square), Pip(1047, 0.4, 0, Square))),
        ("Coin", () => Join(Pip(988, 0.07, 0, Square), Pluck(1319, 0.45, Square))),
        ("Level up", () => Join(new[] { 523.0, 659, 784, 1047, 1319, 1568 }.Select(hz => Pip(hz, 0.07, 0, Square)).ToArray())),
        ("Game over", () => Join(Pip(523, 0.15, 0.03, Square), Pip(415, 0.15, 0.03, Square), Pip(330, 0.15, 0.03, Square), Pip(262, 0.4, 0, Square))),
        ("Laser", () => Slide(2600, 300, 0.25)),
        ("Lasers", () => Repeat(Slide(2600, 500, 0.12), Silence(0.04))),
        ("Power up", () => Slide(300, 1800, 0.5)),
        ("Power down", () => Slide(1400, 200, 0.6)),
        ("Bubbles", () => Join(Slide(400, 1100, 0.07), Silence(0.06), Slide(550, 1400, 0.07), Silence(0.06), Slide(450, 1200, 0.07))),
        ("Wobble", () => Build(0.8, t => Edges(t, 0.8) * Math.Sin(2 * Math.PI * 700 * t + 12 * Math.Sin(2 * Math.PI * 8 * t)))),
        ("Whistle", () => Join(Slide(1400, 2300, 0.2), Silence(0.05), Slide(1500, 2600, 0.12), Slide(2600, 1200, 0.25))),
        ("Wood block", () => Join(Pluck(1000, 0.07), Silence(0.08), Pluck(1000, 0.07), Silence(0.08), Pluck(750, 0.07))),
        ("Knock", () => Join(Pluck(180, 0.1), Silence(0.05), Pluck(180, 0.1), Silence(0.05), Pluck(180, 0.1))),
        ("Heartbeat", () => Join(Pluck(90, 0.15), Pluck(75, 0.2), Silence(0.3), Pluck(90, 0.15), Pluck(75, 0.2))),
        ("Shaker", () => Repeat(Hiss(0.05), Silence(0.05))),
        ("SOS", () => Join(Morse(0.05), Silence(0.08), Morse(0.13), Silence(0.08), Morse(0.05))),
    };

    public static readonly string[] Names = Sounds.Select(s => s.Name).ToArray();

    // Kept alive while the sound plays.
    static SoundPlayer? _player;
    static MediaPlayer? _filePlayer;
    static DateTime _busyUntil;

    /// <summary>Plays the file, or the built-in sound of that name if there is no such file. Cuts off any other built-in sound.</summary>
    public static void Play(int volumePercent, string file, string name)
    {
        if (!File.Exists(file)) { PlaySamples(volumePercent, Render(name)); return; }
        _filePlayer?.Dispose();
        _filePlayer = new MediaPlayer { Volume = volumePercent / 100.0 };
        _filePlayer.CommandManager.IsEnabled = false; // stay out of Windows' media controls
        _filePlayer.MediaFailed += (_, _) => PlaySamples(volumePercent, Render(Names[0]));
        _filePlayer.Source = MediaSource.CreateFromUri(new Uri(Path.GetFullPath(file)));
        _filePlayer.Play();
    }

    /// <summary>Plays once earlier queued sounds are done, so that triggers going off together are all heard.</summary>
    public static async Task QueueAsync(int volumePercent, string file, string name)
    {
        var length = TimeSpan.FromSeconds(File.Exists(file) ? 1 : (double)Render(name).Length / Rate);
        var now = DateTime.UtcNow;
        var start = _busyUntil > now ? _busyUntil : now;
        _busyUntil = start + length + TimeSpan.FromSeconds(0.1);
        if (start > now) await Task.Delay(start - now);
        Play(volumePercent, file, name);
    }
    static void PlaySamples(int volumePercent, double[] samples)
    {
        _player = new SoundPlayer(new MemoryStream(ToWav(samples, volumePercent / 100.0)));
        _player.Play();
    }

    /// <summary>Samples of a built-in sound, from -1 to 1. Falls back to the first one, for instance when a file is gone.</summary>
    public static double[] Render(string name) =>
        (Sounds.FirstOrDefault(s => s.Name == name).Make ?? Sounds[0].Make)();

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