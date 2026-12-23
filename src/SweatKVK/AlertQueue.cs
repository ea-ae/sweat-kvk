namespace SweatKVK;

/// <summary>Gives alerts their turn, so that different ones going off together are all heard, and none lags behind the run.</summary>
public class AlertQueue
{
    /// <summary>So little left of a sound may be cut off by the same one starting again.</summary>
    public static readonly TimeSpan Tail = TimeSpan.FromSeconds(0.3);

    static readonly TimeSpan Pause = TimeSpan.FromSeconds(0.1), Longest = TimeSpan.FromSeconds(5);

    readonly Dictionary<Trigger, DateTime> _ends = new();
    DateTime _busyUntil;
    Trigger? _last;

    /// <returns>How long to wait before playing it, or null to leave it out.</returns>
    public TimeSpan? Add(Trigger trigger, TimeSpan length, DateTime now)
    {
        if (_ends.TryGetValue(trigger, out var ends) && ends - now > Tail) return null; // still waiting or playing
        var start = _busyUntil > now && _last != trigger ? _busyUntil : now;
        if (start - now > Longest) return null; // by then it would be old news
        _ends[trigger] = start + length;
        _busyUntil = start + length + Pause;
        _last = trigger;
        return start - now;
    }

    public void Clear()
    {
        _ends.Clear();
        _busyUntil = default;
        _last = null;
    }
}