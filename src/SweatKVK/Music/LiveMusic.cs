using System.Globalization;

namespace SweatKVK.Music;

/// <summary>
/// Dynamic music while playing: takes what is read from the panel, and plays one of the user's songs that
/// follows the run.
/// </summary>
public sealed class LiveMusic : IDisposable
{
    const double FadeIn = 1.2;                    // seconds. The panel shows a new run late, so the music never starts exactly with it
    const double Heard = 0.12;                    // seconds until what is mixed now is heard
    const double BetweenReadings = 0.15;
    const double Noticed = 0.75;                  // the first shots of a new run are on the panel so long after the game counts its start
    const double PausedAfter = 1.6, LostAfter = 3; // seconds without a tick of the panel's timer: when it was read, and when it wasn't
    const double MostSpm = 3;                     // times the best: more than that was misread
    const double Worth = 10;                      // by how much the wanted intensity has to change for the log
    const double EndMargin = 1.5;                 // so close to its end, a run that stands still is over, not paused

    /// <summary>What is known about the scenario being played.</summary>
    /// <param name="Length">Seconds that a run lasts, or null if that isn't known.</param>
    public record Scenario(string? Name, Scale? Scale, double? Length)
    {
        public double? Best => Scale?.Best;
    }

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
    int? _shown;            // the panel's timer at the last look, or null if it wasn't read
    double _startedSound;             // for the log: the start on the player's clock
    double? _said;                    // the wanted intensity, as last logged
    string _track = "";               // the same for the song's track
    double _songAt;                   // where in the song it is
    Scenario? _scenario;
    Scenario? _used;                  // what the run goes by

    public LiveMusic(Song song, SongPlayer player, Action<string>? log = null)
    {
        (_player, _music, _log) = (player, new Follower(song), log ?? (_ => { }));
        _run = new RunLayer(_music, 0.25 + Heard + BetweenReadings);
    }

    /// <summary>Loads the song, which takes a moment, and opens the sound device.</summary>
    /// <exception cref="IOException">Something is missing, or there is no sound device.</exception>
    /// <exception cref="InvalidDataException">Says what is wrong with a file.</exception>
    public static LiveMusic Open(string name)
    {
        var (song, tracks) = SongArchive.Load(name);
        var file = Path.Combine(SongArchive.Folder, "log.txt");
        if (new FileInfo(file) is { Exists: true, Length: > 1_000_000 }) File.Delete(file);
        var music = new LiveMusic(song, new SongPlayer(tracks) { FadeIn = FadeIn },
            line => { try { File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {line}\n"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } });
        music._speakers = new Speakers(music.Fill, e => music._log("Sound stopped: " + e.Message));
        return music;
    }

    /// <summary>From 0 to 1.</summary>
    public double Volume { set { lock (_lock) _player.Volume = value; } }
    /// <summary>Null while that is being looked up. Runs wait for it.</summary>
    public Scenario? Playing
    {
        set
        {
            lock (_lock)
            {
                _scenario = value;
                // The game saves which scenario it has loaded only as the run starts, so the last one's best may be in use.
                if (value == null || _over || value == _used) return;
                _used = value;
                _run.Known(value.Scale, value.Length);
                _log(FormattableString.Invariant($"It is {value.Name}, best {value.Best:0}, usually {value.Scale?.Gap:0.0} % less, {value.Length:0} s"));
            }
        }
    }

    /// <summary>Call after the monitor got its reading, or without one when the panel can't be read.</summary>
    /// <param name="now">The monitor's clock.</param>
    /// <param name="away">Another window is in front, so there is no need to wait and see whether the run stands still.</param>
    public void Feed(RunMonitor monitor, Reading? reading, double now, bool away = false)
    {
        lock (_lock)
        {
            // When the panel is back, its timer can be further than when it was last seen, without the run going on.
            bool ticks = reading?.SessionSeconds > _shown;
            _shown = reading?.SessionSeconds;
            if (_scenario == null) return;
            if (reading?.Spm > MostSpm * _scenario.Best) return; // happens for a moment around a restart
            double sound = _player.Now - Heard, offset = sound - now;
            if (monitor != _monitor) (_monitor, _runs) = (monitor, 0);
            if (monitor.Runs != _runs && monitor.RunSeconds != null)
            {
                _runs = monitor.Runs;
                (_paused, _resumed, _over, _started, _spm) = (false, false, false, monitor.RunStartedAt - (monitor.StartSeen ? 0 : Noticed), 0);
                _used = _scenario;
                _run.Started(sound, _scenario.Scale, _scenario.Length, _started + offset);
                _log(FormattableString.Invariant($"Run started {now - _started:0.00} s ago: {_scenario.Name}, best {_scenario.Best:0}, usually {_scenario.Scale?.Gap:0.0} % less, {_scenario.Length:0} s"));
            }
            if (_over) return;
            if (!_paused && !_resumed && monitor.StartSeen && monitor.RunStartedAt != _started)
            {
                _log(FormattableString.Invariant($"Start corrected by {monitor.RunStartedAt - _started:0.00} s"));
                _started = monitor.RunStartedAt;
                _run.Corrected(_started + offset);
            }
            _startedSound = _started + offset;

            double ran = Math.Max(monitor.AdvancedAt, monitor.RunStartedAt), still = now - ran; // the timer may have stood still before the run
            if (away || still >= (reading != null ? PausedAfter : LostAfter))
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
                if (!ticks) return;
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
            int? spm = reading == null || monitor.Waiting ? null : monitor.Spm;
            _spm = spm ?? _spm;
            _run.Feed(sound, spm);
            if (_music.Wanted is { } wanted && Math.Abs(wanted - _said ?? double.MaxValue) < Worth || _music.Wanted == _said) return;
            _said = _music.Wanted;
            if (_said != null) _log(FormattableString.Invariant($"{RunTime(_player.Now)}  {_said:0} wanted at {_spm:0} SPM"));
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

    static string Name(Place? place) => FormattableString.Invariant($"{place?.Name} ({place?.Least:0} to {place?.Most:0})");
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
                if (instruction is PlayBeat beat) Log(beat);
                if (instruction is PlayEnding end) _log(FormattableString.Invariant($"{RunTime(end.At + Heard)}  Ending \"{end.Ending.On}\""));
            }
            _player.Mix(sound);
        }
    }

    void Log(PlayBeat beat)
    {
        if (beat.Jump != null) _log(FormattableString.Invariant($"{RunTime(beat.At)}  Transition {SongTime(_songAt)} > {SongTime(beat.From)}, {Name(beat.Place)}, wanted {_music.Wanted:0}"));
        _songAt = beat.To;
        if (beat.Track != _track) _log(FormattableString.Invariant($"{RunTime(beat.At)}  Track \"{_track = beat.Track}\", {Name(beat.Place)}, wanted {_music.Wanted:0}"));
    }

    public void Dispose() => _speakers?.Dispose();
}