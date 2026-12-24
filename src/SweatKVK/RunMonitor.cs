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
    const double FreshRunSeconds = 5;  // unless it has been going on for longer than this
    const int Measured = 8, Agreeing = 6; // how many of the last measured starts have to be close to each other
    const double Close = 0.3;          // seconds. A start known this well isn't moved
    const double MostOff = 3;          // seconds that a start can have been seen too late or too early

    Reading? _last, _pendingTimer;
    double _lastAt, _pendingTimerAt, _advancedAt, _restartAt;
    int? _shots, _kills, _runStart, _restartTimer, _lastMisses;
    int _misses; // of this run, seen in two readings
    int _dashes; // readings in a row in which the panel had none of what a run starts without
    bool _speeds; // the panel shows KPS or TTK at all
    (double At, int Timer)? _cleared; // when those began, or the timer went on again after that
    readonly List<double> _starts = new(); // of this run, as measured lately
    double? _ttk; // the last one read
    bool _assumed; // the start of the run is a guess, until it was measured
    bool _joined; // the start was only measured, and never seen
    bool _stood; // the run was paused, so the time since its start is no longer the time it ran
    bool _unseen; // the panel wasn't read for a while, so this may be another run by now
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

    /// <summary>Time into the current run, or null while that isn't known, as its start wasn't seen.</summary>
    public int? RunSeconds => _last?.SessionSeconds - _runStart;

    /// <summary>How many runs have started. Goes up when one does.</summary>
    public int Runs { get; private set; }

    /// <summary>When the current run started, on the clock given to <see cref="Feed"/>. It can be corrected during the run.</summary>
    public double RunStartedAt { get; private set; }

    /// <summary>That is the moment the game started it, seen or worked out, and not only when its first shots were seen.</summary>
    public bool StartSeen { get; private set; }

    /// <summary>When the panel's timer last went on. It stands still while a run is paused or over.</summary>
    public double AdvancedAt => _advancedAt;

    /// <param name="now">Any steadily increasing clock, in seconds.</param>
    /// <returns>The triggers that go off now.</returns>
    public List<Trigger> Feed(Reading reading, double now, IEnumerable<Trigger> triggers, double? bestSpm = null)
    {
        var fired = new List<Trigger>();
        Interrupted = Unsure = false;
        if (!AcceptTimer(reading, now)) return fired;
        // When a run is restarted, the panel has dashes for shots, KPS and TTK until the first shot, for a moment next to an SPM such
        // as 80,053. Shots alone are often just not readable.
        _speeds |= reading.Kps != null || reading.Ttk != null;
        if (reading.Shots == null && _shots != null && _speeds && (_dashes >= 2 || reading.Kps == null && reading.Ttk == null))
        {
            // After a run that ended, the timer stands still until the next one starts.
            if (++_dashes == 1 || now - _advancedAt >= FrozenAfter) _cleared = null;
            if (now - _advancedAt < FrozenAfter) _cleared ??= (now, reading.SessionSeconds);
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
            _starts.Clear();
            _stood |= _advancedAt > RunStartedAt;
            return fired;
        }
        MeasureStart(reading, now);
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
            _starts.Clear();
            _stood = _unseen = true;
            Interrupt();
        }
        else if (reading.SessionSeconds > _last.SessionSeconds)
        {
            _advancedAt = now;
        }
        if (now - _lastAt > MostOff)
        {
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
        if (_shots == null)
        {
            if (shots <= FreshRunShots && !(RanFor(reading) > FreshRunSeconds))
            {
                StartRun(reading.SessionSeconds, reading, now);
                _assumed = true;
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
            (_misses, _lastMisses) = (reading.Misses ?? 0, null);
            Interrupt();
        }
        if (known && off <= Close) _assumed = false;
        if (known && (_stood || StartSeen && off <= Close || !_assumed && !_joined && off > MostOff)) return;
        if (!known) _stood = false; // pauses before now are left out of the measured time already
        if (!known || off > MostOff)
        {
            Runs++;
            _firedAt.Clear();
        }
        if (!known || off > Close) _runStart = reading.SessionSeconds - (int)Math.Round(Math.Max(0, _advancedAt - start));
        (RunStartedAt, StartSeen, _assumed, _joined) = (start, true, false, _joined || !known || off > MostOff);
    }

    void StartRun(int sessionSeconds, Reading reading, double at)
    {
        Runs++;
        double soFar = SoFar(reading) ?? 0;
        (RunStartedAt, StartSeen) = (at - soFar, soFar > 0);
        _runStart = sessionSeconds - (int)soFar;
        _restartTimer = null;
        _starts.Clear();
        (_ttk, _assumed, _joined, _stood, _unseen) = (null, _unseen, false, false, false);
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
