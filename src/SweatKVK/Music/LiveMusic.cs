using System.Globalization;

namespace SweatKVK.Music;

/// <summary>
/// Dynamic music while playing: takes what is read from the panel, and plays one of the user's songs that
/// follows the run.
/// </summary>
public sealed class LiveMusic : IDisposable
{
    const double Heard = 0.12;                    // seconds until what is mixed now is heard
    const double BetweenReadings = 0.15;
    const double Noticed = 0.75;                  // the panel shows a new run so long after the game counts its start
    const double PausedAfter = 1.6, LostAfter = 3; // seconds without a tick of the panel's timer: when it was read, and when it wasn't
    const double MostSpm = 3;                     // times the best: more than that was misread
    const double EndMargin = 1.5;                 // so close to its end, a run that stands still is over, not paused

    /// <summary>What is known about the scenario being played.</summary>
    /// <param name="Length">Seconds that a run lasts, or null if that isn't known.</param>
    public record Scenario(string? Name, double? Best, double? Length, IReadOnlyList<PastRun> Past);

    readonly object _lock = new();
    readonly SongPlayer _player;
    readonly Follower _music;
    readonly RunLayer _run;
    readonly Action<string> _log;
    Speakers? _speakers;
    int _runs;              // of the monitor, as of the last look
    RunMonitor? _monitor;
    bool _paused, _resumed, _over = true;
    double _started, _spm, _tick, _phase; // the panel's last tick, and how long after a whole second of the run it came
    int _ticks;             // since the last pause
    double _startedSound, _said = -1; // for the log: the start on the player's clock, and the last desired intensity in it
    double _tempo = 1;                // of the song, as last logged
    double? _songAt;                  // where in the song it is
    Scenario? _scenario;

    public LiveMusic(Preset preset, SongPlayer player, Action<string>? log = null)
    {
        (_player, _music, _log) = (player, new Follower(preset), log ?? (_ => { }));
        _run = new RunLayer(_music, 0.25 + Heard + BetweenReadings);
    }

    /// <summary>Loads the song, which takes a moment, and opens the sound device.</summary>
    /// <exception cref="IOException">Something is missing, or there is no sound device.</exception>
    /// <exception cref="InvalidDataException">Says what is wrong with a file.</exception>
    public static LiveMusic Open(string name)
    {
        var (preset, cuts, song, quiet) = SongArchive.Load(name);
        var file = Path.Combine(SongArchive.Folder, "log.txt");
        if (new FileInfo(file) is { Exists: true, Length: > 1_000_000 }) File.Delete(file);
        var music = new LiveMusic(preset, new SongPlayer(song, cuts, quiet),
            line => { try { File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {line}\n"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } });
        music._speakers = new Speakers(music.Fill, e => music._log("Sound stopped: " + e.Message));
        return music;
    }

    /// <summary>From 0 to 1.</summary>
    public double Volume { set { lock (_lock) _player.Volume = value; } }
    /// <summary>Null while that is being looked up. Runs wait for it.</summary>
    public Scenario? Playing { set { lock (_lock) _scenario = value; } }
    /// <summary>For tests and the log.</summary>
    public double Desired { get { lock (_lock) return _music.Intensity; } }

    /// <summary>Call after the monitor got its reading, or without one when the panel can't be read.</summary>
    /// <param name="now">The monitor's clock.</param>
    public void Feed(RunMonitor monitor, Reading? reading, double now)
    {
        lock (_lock)
        {
            if (_scenario == null) return;
            if (reading?.Spm > MostSpm * _scenario.Best) return; // happens for a moment around a restart
            double sound = _player.Now - Heard, offset = sound - now;
            if (monitor != _monitor) (_monitor, _runs) = (monitor, 0);
            if (monitor.Runs != _runs && monitor.RunSeconds != null)
            {
                _runs = monitor.Runs;
                (_paused, _resumed, _over, _started, _spm) = (false, false, false, monitor.RunStartedAt - Noticed, 0);
                _run.Started(sound, Intensity.Create(IntensityMode.History, _scenario.Best, _scenario.Past, _scenario.Length ?? 60), _scenario.Best, _scenario.Length, _started + offset);
                _log(FormattableString.Invariant($"Run started {now - _started:0.00} s ago: {_scenario.Name}, best {_scenario.Best:0}, {_scenario.Length:0} s, {_scenario.Past.Count} earlier runs"));
            }
            if (_over) return;
            _startedSound = _started + offset;

            double ran = Math.Max(monitor.AdvancedAt, monitor.RunStartedAt), still = now - ran; // the timer may have stood still before the run
            if (still >= (reading != null ? PausedAfter : LostAfter))
            {
                if (!_paused && !(ran - _started >= _scenario.Length - EndMargin))
                {
                    _paused = _resumed = true;
                    _run.Paused(sound, ran + offset);
                    _log(FormattableString.Invariant($"Paused at {ran - _started:0.0} s"));
                }
                else if (!_paused) _run.Feed(sound, null); // the end can still be due
                return;
            }
            if (_paused)
            {
                (_paused, _ticks) = (false, 0);
                _run.Resumed(sound);
                _log("Resumed");
            }
            if (monitor.AdvancedAt > Math.Max(_tick, _started) && monitor.RunSeconds is { } seconds)
            {
                // The panel only has whole seconds, but a tick is exact. The first one after a pause may have been seen late.
                (_tick, _ticks) = (monitor.AdvancedAt, _ticks + 1);
                if (!_resumed) _phase = _tick - _started - seconds;
                else if (_ticks == 2)
                {
                    _started = _tick - seconds - _phase;
                    _run.Corrected(_started + offset);
                }
            }
            _spm = reading?.Spm ?? _spm;
            _run.Feed(sound, reading?.Spm);
            if (Math.Abs(_music.Intensity - _said) < 8) return;
            _said = _music.Intensity;
            _log(FormattableString.Invariant($"{RunTime(_player.Now)}  Desired {_said:0} at {_spm:0} SPM"));
        }
    }

    /// <summary>The game has saved a run's result.</summary>
    public void Finished()
    {
        lock (_lock)
        {
            if (_over || _paused && _scenario?.Length != null) return; // that was an earlier run
            _over = true;
            _run.Finished(_spm > (_scenario?.Best ?? double.MaxValue));
            _log(FormattableString.Invariant($"Result saved, last SPM {_spm:0}, best {_scenario?.Best:0}"));
        }
    }

    /// <summary>The game was closed.</summary>
    public void Quit()
    {
        lock (_lock)
        {
            if (_over) return;
            (_over, _paused) = (true, false);
            _run.Quit(_player.Now - Heard);
        }
    }

    string RunTime(double at) => FormattableString.Invariant($"{at - Heard - _startedSound,5:0.0} s");
    static string SongTime(double song) => FormattableString.Invariant($"{(int)(song / 60)}:{song % 60:00.00}");

    /// <param name="sound">Both channels in turn. Called by the speakers, on their own thread.</param>
    public void Fill(float[] sound)
    {
        lock (_lock)
        {
            if (_paused)
            {
                _player.Hold(sound);
                return;
            }
            foreach (var instruction in _music.Feed(_player.Now))
            {
                _player.Do(instruction);
                if (instruction is PlayBar bar)
                {
                    if (_songAt is { } from && Math.Abs(from - bar.Beats[0]) > 0.001)
                        _log(FormattableString.Invariant($"{RunTime(bar.At)}  Transition {SongTime(from)} > {SongTime(bar.Beats[0])}, energy {_music.EnergyAt(from):0} > {_music.EnergyAt(bar.Beats[0]):0}, desired {_music.Intensity:0}"));
                    _songAt = bar.Beats[^1];
                    double tempo = (bar.Beats[^1] - bar.Beats[0]) / bar.Lengths.Sum();
                    if (Math.Abs(tempo - _tempo) > 0.004)
                    {
                        _tempo = tempo;
                        _log(FormattableString.Invariant($"{RunTime(bar.At)}  Tempo {(tempo - 1) * 100:+0.0;-0.0;0} %"));
                    }
                }
                if (instruction is SetLayers layers) _log(FormattableString.Invariant($"{RunTime(layers.At)}  Drums and bass {(layers.Volumes[Follower.Band] > 0 ? "in" : "out")}, desired {_music.Intensity:0}"));
                if (instruction is PlayClip) _songAt = null;
                if (instruction is PlayClip clip) _log(FormattableString.Invariant($"{clip.Name}, {RunTime(clip.At + Heard)} into the run, desired {_music.Intensity:0}"));
            }
            _player.Mix(sound);
        }
    }

    public void Dispose() => _speakers?.Dispose();
}