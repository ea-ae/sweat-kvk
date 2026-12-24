using SweatKVK;

/// <summary>A run with the alert rules on top, fed together like in the app.</summary>
class WatchedRun
{
    readonly RunMonitor _run = new();
    readonly AlertRules _rules = new();

    public List<Trigger> Feed(Reading reading, double now, IEnumerable<Trigger> triggers, double? best = null)
    {
        _run.Best = best;
        _run.Feed(reading, now);
        return _rules.Feed(_run, reading, now, triggers);
    }

    public void Interrupt() => _rules.Interrupt();
    public IReadOnlyCollection<Trigger> Looping => _rules.Looping;
    public bool Unsure => _rules.Unsure;
    public int Fired => _rules.Fired;
    public bool Interrupted => _run.Interrupted;
    public int? RunSeconds => _run.RunSeconds;
    public int Runs => _run.Runs;
    public double RunStartedAt => _run.RunStartedAt;
    public bool StartSeen => _run.StartSeen;
}
