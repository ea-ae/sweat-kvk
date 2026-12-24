namespace SweatKVK;

/// <summary>
/// The one place that knows which run is going on, since when and how it goes, for the alerts, the music and the overlay.
/// The panel's timer covers the whole session, so runs are told apart by the shot and kill counters, which go back to zero
/// when a run starts.
/// </summary>
public class RunMonitor
{
    const double TimerSlack = 2;       // seconds the panel timer may disagree with the real clock
    const double FrozenAfter = 1.6;    // timer unchanged this long means paused or finished
    const int FreshRunShots = 3;       // so few shots means we are seeing the start of a run
    const double FreshRunSeconds = 5;  // unless it has been going on for longer than this
    const int Measured = 8, Agreeing = 6; // how many of the last measured starts have to be close to each other
    const double Close = 0.3;          // seconds. A start known this well isn't moved
    const double MostOff = 3;          // seconds that a start can have been seen too late or too early

    Reading? _last, _pendingTimer;
    double _lastAt, _pendingTimerAt, _advancedAt, _restartAt;
    int? _shots, _kills, _runStart, _restartTimer, _lastMisses;
    (int Spm, double Since)? _odd; // an SPM far from the one before, which only counts if it stays
    int? _spm; // the last one that counted, of this run
    double _spmAt;
    int _dashes; // readings in a row in which the panel had none of what a run starts without
    bool _speeds; // the panel shows KPS or TTK at all
    (double At, int Timer)? _cleared; // when those began, or the timer went on again after that
    readonly List<double> _starts = new(); // of this run, as measured lately
    double? _ttk; // the last one read
    int _shotsAt; // the panel's timer when shots were last read, or before the panel wasn't read for a while
    bool _assumed; // the start of the run is a guess, until it was measured
    bool _joined; // the start was only measured, and never seen
    bool _stood; // the run was paused, so the time since its start is no longer the time it ran
    bool _unseen; // the panel wasn't read for a while, so this may be another run by now
    bool _placed; // RunSeconds can be trusted
    bool _followed; // shots were read since the panel is being read without a gap, so a drop is seen when it happens
    bool _waited; // the run was known before its first shot
    bool _still; // the timer stood still since the panel had dashes
    double _backAt; // when the panel was read again after a while
    (int? Shots, int? Kills, int? RunStart, double StartedAt, bool StartSeen, bool Assumed, bool Joined, bool Stood, bool Placed) _before; // the run before the one that waits

    /// <summary>The last reading showed that the run ended, paused or started over, so its sounds should stop.</summary>
    public bool Interrupted { get; private set; }

    /// <summary>The last reading was of a run that is going on, so what it says about that counts.</summary>
    public bool Going { get; private set; }

    /// <summary>The counters dropped, but only another reading makes it certain that the run started over.</summary>
    public bool Restarting => _restartTimer != null;

    /// <summary>The numbers of the run are gone from the panel, and the next one isn't certain yet.</summary>
    public bool Cleared { get; private set; }

    /// <summary>The SPM of the last reading, or null if that can't be right or wasn't readable. 0 while waiting for the first shot.</summary>
    public int? Spm { get; private set; }

    /// <summary>The accuracy of the last reading, in percent.</summary>
    public double? Accuracy { get; private set; }

    /// <summary>The misses of this run, each seen in two readings.</summary>
    public int Misses { get; private set; }

    /// <summary>The last reading made <see cref="Misses"/> go up.</summary>
    public bool Missed { get; private set; }

    /// <summary>The best SPM in this scenario, if known, which tells how fast SPM can change.</summary>
    public double? Best { get; set; }

    /// <summary>Time into the current run, or null while that isn't known, as its start wasn't seen.</summary>
    public int? RunSeconds => _last?.SessionSeconds - _runStart;

    /// <summary>
    /// Whether <see cref="RunSeconds"/> can be trusted. It can't if the run was going on already when it was first seen, or may be
    /// another one by now, until enough is read to work out when it started.
    /// </summary>
    public bool Placed => _placed && _runStart != null && !_unseen;

    /// <summary>The start of a run can be worked out from its kills and the time to kill, if the panel shows both.</summary>
    bool Measurable(Reading reading) => _speeds && (_kills > 0 || reading.Kills > 0);

    /// <summary>The run is going on without a shot so far.</summary>
    public bool Waiting { get; private set; }

    /// <summary>How many runs have started. Goes up when one does.</summary>
    public int Runs { get; private set; }

    /// <summary>When the current run started, on the clock given to <see cref="Feed"/>. It can be corrected during the run.</summary>
    public double RunStartedAt { get; private set; }

    /// <summary>That is the moment the game started it, seen or worked out, and not only when its first shots were seen.</summary>
    public bool StartSeen { get; private set; }

    /// <summary>When the panel's timer last went on. It stands still while a run is paused or over.</summary>
    public double AdvancedAt => _advancedAt;

    /// <param name="now">Any steadily increasing clock, in seconds.</param>
    public void Feed(Reading reading, double now)
    {
        Interrupted = Going = Missed = false;
        (Spm, Accuracy) = (null, null);
        if (!AcceptTimer(reading, now)) return;
        // When a run is restarted, the panel has dashes for shots, KPS and TTK until the first shot, for a moment next to an SPM such
        // as 80,053. Shots alone are often just not readable, and then the SPM goes on as before.
        _speeds |= reading.Kps != null || reading.Ttk != null;
        bool blank = reading is { Shots: null, Kills: null, Accuracy: null, Kps: null, Ttk: null };
        bool goesOn = _dashes == 0 && reading.Spm > 0 && reading.Spm <= _spm * 1.2;
        if (reading.Shots == null && !goesOn && (_shots != null && _speeds || blank) && (_dashes >= 2 || reading.Kps == null && reading.Ttk == null))
        {
            // After a run that ended, the timer stands still until the next one starts.
            bool still = now - Math.Max(_advancedAt, _backAt) >= FrozenAfter;
            if (++_dashes == 1) _still = false;
            if (_dashes == 1 || still) _cleared = null;
            _still |= still;
            if (now - _advancedAt < FrozenAfter) _cleared ??= (now, reading.SessionSeconds);
            if (_dashes == 2) Interrupted = Cleared = true;
            if (blank && _dashes >= 2 && (!Waiting || _still) && _cleared is { } cleared && reading.SessionSeconds > cleared.Timer) Wait(cleared.At, cleared.Timer);
            if (Waiting) StillTheSame(reading);
            if (Waiting && now - _advancedAt < FrozenAfter) (Going, Spm, _spm, _spmAt) = (true, 0, 0, now);
            return;
        }
        bool same = reading.Shots >= _shots && (Placed || (reading.Shots, reading.Kills) == (_shots, _kills));
        DetectRestart(reading, now);
        _dashes = 0;
        if (same) Cleared = false; // the panel was only covered

        if (now - _advancedAt >= FrozenAfter || _restartTimer != null)
        {
            // A restart isn't certain until the next reading, but a timer that stands still is.
            if (_restartTimer == null) Interrupted = true;
            _starts.Clear();
            _stood |= _advancedAt > RunStartedAt;
            return;
        }
        MeasureStart(reading, now);
        Missed = CountMisses(reading);
        (Going, Spm, Accuracy) = (true, Likely(reading.Spm, now), reading.Accuracy);
        if (Placed) Cleared = false;
    }

    /// <summary>
    /// A number close to the last one counts at once. A misread one is mostly far off, and is not seen twice. The game's own numbers
    /// are absurd for about half a second around a restart, but SPM is an average: the later in a run, the less it can change, even
    /// at four times the pace of the best run.
    /// </summary>
    int? Likely(int? read, double now)
    {
        if (read is not { } spm) return null;
        double most = RunSeconds is { } second ? 4 * Math.Max(Best ?? 0, 2000) * Math.Min(now - _spmAt, 1.5) / Math.Max(second, 1) : 0;
        bool Near(int? other) => Math.Abs(spm - other ?? int.MaxValue) <= Math.Max(Math.Max(spm, other ?? 0) * 0.2, most);
        if (!Near(_spm))
        {
            _odd = (spm, Near(_odd?.Spm) ? _odd!.Value.Since : now);
            if (now - _odd.Value.Since < (_spm != null ? 1.5 : 0.001)) return null;
        }
        (_odd, _spm, _spmAt) = (null, spm, now);
        return spm;
    }

    /// <returns>Whether there is a new miss, which two readings in a row agree on.</returns>
    bool CountMisses(Reading reading)
    {
        if (reading.Misses is not { } misses) return false;
        int sure = Math.Min(misses, _lastMisses ?? 0);
        _lastMisses = misses;
        if (sure <= Misses) return false;
        Misses = sure;
        return true;
    }

    bool AcceptTimer(Reading reading, double now)
    {
        if (_last == null || !Follows(_last, _lastAt, reading, now))
        {
            // Session reset, long gap or misread timer: believe it only if the next reading agrees.
            if (_pendingTimer == null || !Follows(_pendingTimer, _pendingTimerAt, reading, now))
            {
                _pendingTimer = reading;
                _pendingTimerAt = now;
                return false;
            }
            if (reading.SessionSeconds < _last?.SessionSeconds) StartRun(_pendingTimer.SessionSeconds, reading, _pendingTimerAt);
            _advancedAt = now;
            _starts.Clear();
            _followed = false;
            (_dashes, _cleared) = (0, null);
            _stood = _unseen = true;
            Interrupted = true;
        }
        else if (reading.SessionSeconds > _last.SessionSeconds)
        {
            _advancedAt = now;
        }
        if (now - _lastAt > MostOff)
        {
            _backAt = now;
            _followed = false;
            (_dashes, _cleared) = (0, null);
            _starts.Clear();
            _unseen = true;
        }
        _pendingTimer = null;
        _last = reading;
        _lastAt = now;
        return true;
    }

    void DetectRestart(Reading reading, double now)
    {
        if (reading.Shots is not { } shots) return;
        if (Waiting)
        {
            FirstShots(reading, shots, now);
            return;
        }
        if (_shots == null)
        {
            if (shots <= FreshRunShots && !(RanFor(reading) > FreshRunSeconds))
            {
                StartRun(reading.SessionSeconds, reading, now);
                _assumed = true;
                _placed = shots == 0 || reading.SessionSeconds <= FreshRunShots;
            }
        }
        else if (shots < _shots && !(_kills > 0 && reading.Kills >= _kills))
        {
            // Both counters agree on a drop. Wait for a second reading to rule out a misread, unless they were cleared before.
            if (_dashes >= 2)
            {
                bool guess = _cleared != null && SoFar(reading) == null;
                StartRun(guess ? _cleared!.Value.Timer : reading.SessionSeconds, reading, guess ? _cleared!.Value.At : now);
                _assumed = !StartSeen;
                StartSeen |= guess;
                return;
            }
            if (_restartTimer == null)
            {
                (_restartTimer, _restartAt) = (reading.SessionSeconds, now);
                return;
            }
            StartRun(_restartTimer.Value, reading, _restartAt);
        }
        else if (shots < _shots)
        {
            return; // kills contradict it: misread, keep the old count
        }
        _restartTimer = null;
        StillTheSame(reading);
        _followed = true;
        _shots = shots;
        _kills = reading.Kills ?? _kills;
    }

    /// <summary>
    /// Without kills the start can't be measured after looking away. But if the timer hardly went on, there was no time for another
    /// run, and one that began meanwhile can't have as many shots in a quarter of the time.
    /// </summary>
    void StillTheSame(Reading reading)
    {
        int went = reading.SessionSeconds - _shotsAt;
        if (_unseen && !Measurable(reading) && _runStart is { } began && !(reading.Shots < _shots && !Waiting) && (went is 0 or 1 || went > 0 && reading.Shots != null && 4 * went < _shotsAt - began)) _unseen = false;
        if (!_unseen) _shotsAt = reading.SessionSeconds;
    }

    /// <summary>A run has begun, as the timer goes on while the panel has nothing else to show until the first shot.</summary>
    void Wait(double at, int timer)
    {
        if (!Waiting) _before = (_shots, _kills, _runStart, RunStartedAt, StartSeen, _assumed, _joined, _stood, _placed);
        // Without anything seen before, the wait may have been going on for longer.
        bool sure = _shots != null || _still || Waiting || timer <= FreshRunShots;
        Runs++;
        (RunStartedAt, StartSeen, _runStart, _placed) = (at, sure, timer, sure);
        (Waiting, _waited, _assumed, _still, Cleared) = (true, true, true, false, false); // restarting again looks the same, so it is a guess until measured
        (_ttk, _restartTimer, _joined, _stood, _unseen) = (null, null, false, false, false);
        (Misses, _lastMisses) = (0, null);
        _shotsAt = timer;
        _starts.Clear();
    }

    void FirstShots(Reading reading, int shots, double now)
    {
        Waiting = false;
        _spm = null; // the 0 of the wait says nothing about the first real one
        if (_before.Shots > FreshRunShots && shots >= _before.Shots && reading.Kills >= _before.Kills)
        {
            // The panel was only covered: it is still the run before.
            Runs++;
            (_shots, _kills, _runStart, RunStartedAt, StartSeen, _assumed, _joined, _stood, _placed) = _before;
            _waited = false;
        }
        else
        {
            _stood = false; // the time to kill leaves out a pause too
            if (SoFar(reading) is { } ran)
            {
                (RunStartedAt, StartSeen, _runStart) = (now - ran, true, reading.SessionSeconds - (int)ran);
                (_assumed, _placed, _unseen) = (false, true, false);
            }
        }
        StillTheSame(reading);
        _shots = shots;
        _kills = reading.Kills ?? _kills;
    }

    /// <summary>
    /// How long a run has been going on when its first shot is seen, if that was a kill: the time to kill counts from the start.
    /// KPS has to agree, as a misread one would move the start far away.
    /// </summary>
    static double? SoFar(Reading reading) => reading is { Shots: 1, Ttk: > 0 and < 10 and var ttk, Kps: { } kps } && Math.Abs(1 / ttk - kps) < 0.1 ? ttk : null;

    /// <summary>
    /// How long the run has been going on: the time to kill is that divided by the kills. Rounding makes it wrong by
    /// 0.0005 s per kill. Null without a kill, or if KPS says something else.
    /// </summary>
    static double? RanFor(Reading reading) =>
        reading is { Kills: > 0 and var kills, Ttk: > 0 and var ttk } && !(Math.Abs(1 / ttk - reading.Kps ?? 0) > 0.1) ? kills * ttk : null;

    /// <summary>
    /// Finds out when the run started, also if that wasn't seen. The panel updates the time to kill about 3 times a second, and only
    /// then it is right. Kills can be updated before it, which is wrong by a whole kill, so most of the last ones have to agree.
    /// Misread kills can agree too, so a start that was seen only moves a little, and any other can be corrected again.
    /// </summary>
    void MeasureStart(Reading reading, double now)
    {
        bool updated = _ttk != null && reading.Ttk != null && reading.Ttk != _ttk;
        _ttk = reading.Ttk ?? _ttk;
        if (!updated || RanFor(reading) is not { } ran) return;
        _starts.Add(now - ran);
        if (_starts.Count > Measured) _starts.RemoveAt(0);
        double start = _starts.Order().ElementAt(_starts.Count / 2);
        if (_starts.Count(s => Math.Abs(s - start) <= Close) < Agreeing) return;

        double off = Math.Abs(start - RunStartedAt);
        // The panel's timer stands still during a pause like the run does, so in the same run they still agree after one.
        bool another = _unseen && Math.Abs(ran - RunSeconds ?? 0) > MostOff;
        bool known = _runStart != null && !another;
        _unseen = false;
        if (another)
        {
            (Misses, _lastMisses, _spm) = (reading.Misses ?? 0, null, null);
            Interrupted = true;
        }
        if (known && off <= Close) _assumed = false;
        if (known && (_stood || StartSeen && off <= Close || !_assumed && !_joined && off > MostOff)) return;
        if (!known) _stood = false; // pauses before now are left out of the measured time already
        if (!known || off > MostOff && !_waited)
        {
            Runs++;
        }
        if (!known || off > Close) _runStart = reading.SessionSeconds - (int)Math.Round(Math.Max(0, _advancedAt - start));
        (RunStartedAt, StartSeen, _assumed, _joined) = (start, true, false, _joined || !known || off > MostOff);
        (_placed, _waited) = (true, _waited && !another);
    }

    void StartRun(int sessionSeconds, Reading reading, double at)
    {
        Runs++;
        double soFar = SoFar(reading) ?? 0;
        (RunStartedAt, StartSeen) = (at - soFar, soFar > 0);
        _runStart = sessionSeconds - (int)soFar;
        _restartTimer = null;
        _starts.Clear();
        // Without kills it can't be measured, but after looking away it is still known if the timer hardly went on since the run before.
        (_placed, _waited, Waiting, Cleared) = (_followed || !Measurable(reading) && sessionSeconds - _shotsAt is >= 0 and <= 2, false, false, false);
        _shotsAt = reading.SessionSeconds;
        (_ttk, _assumed, _joined, _stood, _unseen) = (null, _unseen, false, false, false);
        _shots = reading.Shots;
        _kills = reading.Kills;
        (Misses, _lastMisses, _spm) = (0, null, null);
        Interrupted = true;
    }

    static bool Follows(Reading before, double beforeAt, Reading after, double now) =>
        after.SessionSeconds >= before.SessionSeconds
        && after.SessionSeconds <= before.SessionSeconds + (now - beforeAt) + TimerSlack;
}
