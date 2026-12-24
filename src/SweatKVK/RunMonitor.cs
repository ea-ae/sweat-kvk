namespace SweatKVK;

/// <summary>
/// Decides when triggers go off: once per run unless they repeat, and never on a single odd OCR reading.
/// The panel's timer covers the whole session, so runs are told apart by the shot and kill
/// counters, which go back to zero when a run starts.
/// </summary>
public class RunMonitor
{
    const double TimerSlack = 2;       // seconds the panel timer may disagree with the real clock
    const double FrozenAfter = 1.6;    // timer unchanged this long means paused or finished
    const double Rest = 0.25;          // seconds after a miss was heard before another one is checked in a hurry
    const int FreshRunShots = 3;       // so few shots means we are seeing the start of a run

    Reading? _last, _pendingTimer;
    double _lastAt, _pendingTimerAt, _advancedAt, _restartAt;
    int? _shots, _kills, _runStart, _restartTimer, _lastMisses;
    int _misses; // of this run, seen in two readings
    int _dashes; // readings in a row in which the panel had none of what a run starts without
    bool _speeds; // the panel shows KPS or TTK at all
    (double At, int Timer)? _cleared; // when those began, if the run was going on until then
    readonly Dictionary<Trigger, double> _holdsSince = new();
    readonly Dictionary<Trigger, double> _firedAt = new();
    readonly HashSet<Trigger> _looping = new(), _doubted = new();

    /// <summary>The looping triggers whose sound should be heard now.</summary>
    public IReadOnlyCollection<Trigger> Looping => _looping;

    /// <summary>The last reading showed that the run ended, paused or started over, so its sounds should stop.</summary>
    public bool Interrupted { get; private set; }

    /// <summary>A trigger goes off if the next reading agrees, so that one should come right away.</summary>
    public bool Unsure { get; private set; }

    /// <summary>How many triggers went off in this run.</summary>
    public int Fired => _firedAt.Count;

    /// <summary>Time into the current run, or null until a run's start has been seen.</summary>
    public int? RunSeconds => _last?.SessionSeconds - _runStart;

    /// <summary>How many runs have started. Goes up when one does.</summary>
    public int Runs { get; private set; }

    /// <summary>When the current run started, on the clock given to <see cref="Feed"/>.</summary>
    public double RunStartedAt { get; private set; }

    /// <summary>That is the moment the game started it, and not only when its first shots were seen.</summary>
    public bool StartSeen { get; private set; }

    /// <summary>When the panel's timer last went on. It stands still while a run is paused or over.</summary>
    public double AdvancedAt => _advancedAt;

    /// <param name="now">Any steadily increasing clock, in seconds.</param>
    /// <returns>The triggers that go off now.</returns>
    public List<Trigger> Feed(Reading reading, double now, IEnumerable<Trigger> triggers, double? bestSpm = null)
    {
        var fired = new List<Trigger>();
        Interrupted = Unsure = false;
        bool ran = now - _advancedAt < FrozenAfter;
        if (!AcceptTimer(reading, now)) return fired;
        // When a run is restarted, the panel has dashes for shots, KPS and TTK until the first shot, for a moment next to an SPM such
        // as 80,053. Shots alone are often just not readable.
        _speeds |= reading.Kps != null || reading.Ttk != null;
        if (reading.Shots == null && _shots != null && _speeds && (_dashes >= 2 || reading.Kps == null && reading.Ttk == null))
        {
            if (++_dashes == 1) _cleared = ran ? (now, reading.SessionSeconds) : null;
            if (_dashes == 2) Interrupt();
            return fired;
        }
        DetectRestart(reading, now);
        _dashes = 0;

        if (now - _advancedAt >= FrozenAfter || _restartTimer != null)
        {
            // A restart isn't certain until the next reading, but a timer that stands still is.
            if (_restartTimer == null) Interrupt();
            _holdsSince.Clear();
            return fired;
        }
        bool missed = CountMisses(reading);
        var active = triggers.Where(t => t.Enabled).ToList();
        _looping.RemoveWhere(t => !t.Loop || !active.Contains(t) || RunSeconds is { } at && !t.Covers(at)); // also after switching profiles
        foreach (var trigger in active)
        {
            if (trigger.PerMiss)
            {
                if (RunSeconds is not { } second || !trigger.Covers(second)) continue;
                if (missed && _misses > trigger.Value)
                {
                    _firedAt[trigger] = now;
                    fired.Add(trigger);
                }
                if (reading.Misses > _misses && reading.Misses > trigger.Value && !(now - _firedAt.GetValueOrDefault(trigger, double.MinValue) < Rest)) Unsure = true;
                continue;
            }
            if (RunSeconds < trigger.KnownAfter) continue; // nothing is held yet, as a new run clears it
            var holds = trigger.Holds(reading, bestSpm);
            if (holds == true) _doubted.Remove(trigger);
            if (holds == false)
            {
                if (_looping.Contains(trigger) && _doubted.Add(trigger)) continue; // a single misread number doesn't break the loop
                _holdsSince.Remove(trigger);
                _looping.Remove(trigger);
            }
            if (holds != true) continue; // unread is no evidence either way
            bool first = _holdsSince.TryAdd(trigger, now);
            if (RunSeconds is not { } run || !trigger.Covers(run)) continue;
            double wait = Math.Max(trigger.CertainAfter, trigger.HoldFor);
            if (first && wait == 0 && !_firedAt.ContainsKey(trigger)) Unsure = true;
            if (first || now - _holdsSince[trigger] < wait) continue;
            if (trigger.Loop)
            {
                if (!_looping.Add(trigger)) continue;
            }
            double at = now;
            if (!trigger.Loop && _firedAt.TryGetValue(trigger, out var before))
            {
                if (!(now - before >= trigger.RepeatEvery)) continue;
                // Readings come a little late. Counting from when it was due keeps short intervals from getting longer.
                if (now - before - trigger.RepeatEvery < 0.5) at = before + trigger.RepeatEvery.Value;
            }
            _firedAt[trigger] = at;
            fired.Add(trigger);
        }
        return fired;
    }

    /// <returns>Whether there is a new miss, which two readings in a row agree on.</returns>
    bool CountMisses(Reading reading)
    {
        if (reading.Misses is not { } misses) return false;
        int sure = Math.Min(misses, _lastMisses ?? 0);
        _lastMisses = misses;
        if (sure <= _misses) return false;
        _misses = sure;
        return true;
    }

    /// <summary>Call when the game is no longer being read. Conditions then have to hold anew.</summary>
    public void Interrupt()
    {
        Interrupted = true;
        _holdsSince.Clear();
        _looping.Clear();
        _doubted.Clear();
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
            Interrupt();
        }
        else if (reading.SessionSeconds > _last.SessionSeconds)
        {
            _advancedAt = now;
        }
        _pendingTimer = null;
        _last = reading;
        _lastAt = now;
        return true;
    }

    void DetectRestart(Reading reading, double now)
    {
        if (reading.Shots is not { } shots) return;
        if (_shots == null)
        {
            if (shots <= FreshRunShots) StartRun(reading.SessionSeconds, reading, now);
        }
        else if (shots < _shots && !(_kills > 0 && reading.Kills >= _kills))
        {
            // Both counters agree on a drop. Wait for a second reading to rule out a misread, unless they were cleared before.
            if (_dashes >= 2)
            {
                bool guess = _cleared != null && SoFar(reading) == null;
                StartRun(guess ? _cleared!.Value.Timer : reading.SessionSeconds, reading, guess ? _cleared!.Value.At : now);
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
        _shots = shots;
        _kills = reading.Kills ?? _kills;
    }

    /// <summary>
    /// How long a run has been going on when its first shot is seen, if that was a kill: the time to kill counts from the start.
    /// KPS has to agree, as a misread one would move the start far away.
    /// </summary>
    static double? SoFar(Reading reading) => reading is { Shots: 1, Ttk: > 0 and < 10 and var ttk, Kps: { } kps } && Math.Abs(1 / ttk - kps) < 0.1 ? ttk : null;

    void StartRun(int sessionSeconds, Reading reading, double at)
    {
        Runs++;
        double soFar = SoFar(reading) ?? 0;
        (RunStartedAt, StartSeen) = (at - soFar, soFar > 0);
        _runStart = sessionSeconds - (int)soFar;
        _restartTimer = null;
        _shots = reading.Shots;
        _kills = reading.Kills;
        (_misses, _lastMisses) = (0, null);
        Interrupt();
        _firedAt.Clear();
    }

    static bool Follows(Reading before, double beforeAt, Reading after, double now) =>
        after.SessionSeconds >= before.SessionSeconds
        && after.SessionSeconds <= before.SessionSeconds + (now - beforeAt) + TimerSlack;
}
