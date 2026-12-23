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
    const int FreshRunShots = 3;       // so few shots means we are seeing the start of a run

    Reading? _last, _pendingTimer;
    double _lastAt, _pendingTimerAt, _advancedAt, _restartAt;
    int? _shots, _kills, _runStart, _restartTimer;
    readonly Dictionary<Trigger, double> _holdsSince = new();
    readonly Dictionary<Trigger, double> _firedAt = new();
    readonly HashSet<Trigger> _looping = new(), _doubted = new();

    /// <summary>The looping triggers whose sound should be heard now.</summary>
    public IReadOnlyCollection<Trigger> Looping => _looping;

    /// <summary>The last reading showed that the run ended, paused or started over, so its sounds should stop.</summary>
    public bool Interrupted { get; private set; }

    /// <summary>How many triggers went off in this run.</summary>
    public int Fired => _firedAt.Count;

    /// <summary>Time into the current run, or null until a run's start has been seen.</summary>
    public int? RunSeconds => _last?.SessionSeconds - _runStart;

    /// <summary>How many runs have started. Goes up when one does.</summary>
    public int Runs { get; private set; }

    /// <summary>When the current run started, on the clock given to <see cref="Feed"/>.</summary>
    public double RunStartedAt { get; private set; }

    /// <summary>When the panel's timer last went on. It stands still while a run is paused or over.</summary>
    public double AdvancedAt => _advancedAt;

    /// <param name="now">Any steadily increasing clock, in seconds.</param>
    /// <returns>The triggers that go off now.</returns>
    public List<Trigger> Feed(Reading reading, double now, IEnumerable<Trigger> triggers, double? bestSpm = null)
    {
        var fired = new List<Trigger>();
        Interrupted = false;
        if (!AcceptTimer(reading, now)) return fired;
        DetectRestart(reading, now);

        if (now - _advancedAt >= FrozenAfter || _restartTimer != null)
        {
            // A restart isn't certain until the next reading, but a timer that stands still is.
            if (_restartTimer == null) Interrupt();
            _holdsSince.Clear();
            return fired;
        }
        var active = triggers.Where(t => t.Enabled).ToList();
        _looping.RemoveWhere(t => !t.Loop || !active.Contains(t) || RunSeconds is { } at && !t.Covers(at)); // also after switching profiles
        foreach (var trigger in active)
        {
            var holds = trigger.Holds(reading, bestSpm);
            if (holds == true) _doubted.Remove(trigger);
            if (holds == false)
            {
                if (_looping.Contains(trigger) && _doubted.Add(trigger)) continue; // a single misread number doesn't break the loop
                _holdsSince.Remove(trigger);
                _looping.Remove(trigger);
            }
            if (holds != true) continue; // unread is no evidence either way
            _holdsSince.TryAdd(trigger, now);
            if (now - _holdsSince[trigger] < Math.Max(1, trigger.HoldFor) || RunSeconds is not { } run || !trigger.Covers(run)) continue;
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
            // Both counters agree on a drop. Wait for a second reading to rule out a misread.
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

    void StartRun(int sessionSeconds, Reading reading, double at)
    {
        Runs++;
        RunStartedAt = at;
        _runStart = sessionSeconds;
        _restartTimer = null;
        _shots = reading.Shots;
        _kills = reading.Kills;
        Interrupt();
        _firedAt.Clear();
    }

    static bool Follows(Reading before, double beforeAt, Reading after, double now) =>
        after.SessionSeconds >= before.SessionSeconds
        && after.SessionSeconds <= before.SessionSeconds + (now - beforeAt) + TimerSlack;
}
