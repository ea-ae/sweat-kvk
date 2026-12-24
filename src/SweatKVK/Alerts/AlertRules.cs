namespace SweatKVK;

/// <summary>Decides when triggers go off: once per run unless they repeat, and never on a single odd OCR reading.</summary>
public class AlertRules
{
    const double Rest = 0.25; // seconds after a miss was heard before another one is checked in a hurry

    readonly Dictionary<Trigger, double> _holdsSince = new();
    readonly Dictionary<Trigger, double> _firedAt = new();
    readonly HashSet<Trigger> _looping = new(), _doubted = new();
    int _runs;

    /// <summary>The looping triggers whose sound should be heard now.</summary>
    public IReadOnlyCollection<Trigger> Looping => _looping;

    /// <summary>A trigger goes off if the next reading agrees, so that one should come right away.</summary>
    public bool Unsure { get; private set; }

    /// <summary>How many triggers went off in this run.</summary>
    public int Fired => _firedAt.Count;

    /// <summary>Call when the game is no longer being read. Conditions then have to hold anew.</summary>
    public void Interrupt()
    {
        _holdsSince.Clear();
        _looping.Clear();
        _doubted.Clear();
    }

    /// <summary>Call after the monitor got the reading.</summary>
    /// <returns>The triggers that go off now.</returns>
    public List<Trigger> Feed(RunMonitor run, Reading reading, double now, IEnumerable<Trigger> triggers)
    {
        var fired = new List<Trigger>();
        Unsure = false;
        if (run.Interrupted) Interrupt();
        if (run.Restarting) _holdsSince.Clear();
        if (run.Runs != _runs)
        {
            _runs = run.Runs;
            _firedAt.Clear();
        }
        if (!run.Going || run.Waiting) return fired;
        var likely = reading with { Spm = run.Spm };
        var active = triggers.Where(t => t.Enabled).ToList();
        _looping.RemoveWhere(t => !t.Loop || !active.Contains(t) || run.RunSeconds is { } at && !t.Covers(at)); // also after switching profiles
        foreach (var trigger in active)
        {
            if (trigger.PerMiss)
            {
                if (run.RunSeconds is not { } second || !trigger.Covers(second)) continue;
                if (run.Missed && run.Misses > trigger.Value)
                {
                    _firedAt[trigger] = now;
                    fired.Add(trigger);
                }
                if (reading.Misses > run.Misses && reading.Misses > trigger.Value && !(now - _firedAt.GetValueOrDefault(trigger, double.MinValue) < Rest)) Unsure = true;
                continue;
            }
            if (run.RunSeconds < trigger.KnownAfter) continue; // nothing is held yet, as a new run clears it
            var holds = trigger.Holds(likely, run.Best);
            if (holds == true) _doubted.Remove(trigger);
            if (holds == false)
            {
                if (_looping.Contains(trigger) && _doubted.Add(trigger)) continue; // a single misread number doesn't break the loop
                _holdsSince.Remove(trigger);
                _looping.Remove(trigger);
            }
            if (holds != true) continue; // unread is no evidence either way
            bool first = _holdsSince.TryAdd(trigger, now);
            if (run.RunSeconds is not { } into || !trigger.Covers(into)) continue;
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
}
