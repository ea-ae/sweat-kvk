using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SweatKVK.Music;

public enum RunEvent
{
    Started,
    /// <summary>Its time is over.</summary>
    Ended,
    /// <summary>The same, with a new best.</summary>
    NewBest,
    Restarted, Waiting, Left,
    /// <summary>No other run will follow.</summary>
    Stopped,
}

/// <summary>When a change can happen. A beat is only for run events.</summary>
public enum At { Bar, Beat }

/// <summary>Bars are numbered from 1, as in written music.</summary>
public class Song
{
    public double Length { get; set; }
    /// <summary>When every beat comes, from the first one of bar 1 on, and the end of the last bar.</summary>
    public List<double> Beats { get; set; } = new();
    public int BeatsPerBar { get; set; } = 4;
    /// <summary>Bars in which the chords go round, counted from bar 1.</summary>
    public int BarsPerRound { get; set; } = 1;
    public List<string> Layers { get; set; } = new();

    [JsonIgnore] public int Bars => (Beats.Count - 1) / BeatsPerBar;

    /// <summary>Which beat comes at a time, counted from 0, or -1 if none does.</summary>
    public int BeatAt(double time) => Beats.FindIndex(b => Math.Abs(b - time) < 0.005);
}

/// <summary>A part of the song, for conditions and for the player.</summary>
public class Section
{
    /// <summary>Bars.</summary>
    public int First { get; set; }
    public int Last { get; set; }
    /// <summary>For the player, which may mix some parts of a song in another way. A bar has that of the first section it is in.</summary>
    public string Kind { get; set; } = "";
}

/// <summary>A place where the song can go on somewhere else, on any beat of a bar. It can go back too.</summary>
public class Jump
{
    /// <summary>Seconds in the song. The beat at the first is replaced by the one at the second.</summary>
    public double From { get; set; }
    public double To { get; set; }
    /// <summary>How good it sounds, from 0 to 100. Of the ways that fit, the one with the best jumps is taken.</summary>
    public double Rating { get; set; } = 100;
    /// <summary>Nobody has listened to it yet.</summary>
    public bool Provisional { get; set; }
    /// <summary>How often a loop can take it in a row, or null for any number.</summary>
    public int? Most { get; set; }

    [JsonIgnore] public int FromBeat { get; internal set; }
    [JsonIgnore] public int ToBeat { get; internal set; }
}

/// <summary>A sound on top of the song, or after it. What the kinds mean is up to the player.</summary>
public class Clip
{
    public string Kind { get; set; } = "";
    public double Volume { get; set; } = 1;
    /// <summary>Ranges of the song in seconds, one right after the other. If empty, it is made from where the song was.</summary>
    public List<double[]> Parts { get; set; } = new();
    /// <summary>For how many seconds its last sound rings out.</summary>
    public double Ring { get; set; }
}

public class Limits
{
    /// <summary>At least this.</summary>
    public double? From { get; set; }
    /// <summary>Less than this.</summary>
    public double? Below { get; set; }
    public double? Is { get; set; }

    public bool? Holds(double? value) => value == null ? null : !(value < From) && !(value >= Below) && (Is == null || value == Is);
}

/// <summary>What only the state machine knows, for the bar line of a change. Null means unknown.</summary>
/// <param name="RoundBar">Which bar of the round comes next, from 1.</param>
/// <param name="In">Whether it is in a section.</param>
public record Moment(double? Time, double? Remaining, int RoundBar, Func<string, bool> In);

/// <summary>Holds when all its parts do.</summary>
public class Condition
{
    public Limits? Intensity { get; set; }
    /// <summary>Seconds that the intensity has to have been like that.</summary>
    public double For { get; set; }
    public Limits? Time { get; set; }
    public Limits? Remaining { get; set; }
    public Limits? RoundBar { get; set; }
    /// <summary>The section that the song is in then.</summary>
    public string? In { get; set; }
    public List<Condition>? Any { get; set; }

    public IEnumerable<(string Name, Limits Limits)> Parts() => new[]
    {
        ("intensity", Intensity), ("time", Time), ("remaining", Remaining), ("roundBar", RoundBar),
    }.Where(p => p.Item2 != null).Select(p => (p.Item1, p.Item2!));

    /// <param name="heldFor">For how many seconds a condition's intensity has held.</param>
    /// <returns>Null when that depends on something unknown.</returns>
    public bool? Holds(double? intensity, Moment m, Func<Condition, double> heldFor) => All(
        Check(Intensity, intensity), For == 0 || heldFor(this) >= For, Check(Time, m.Time), Check(Remaining, m.Remaining),
        Check(RoundBar, m.RoundBar), In == null || m.In(In),
        Any == null ? true : !All(Any.Select(c => !c.Holds(intensity, m, heldFor)).ToArray()));

    static bool? Check(Limits? limits, double? value) => limits == null ? true : limits.Holds(value);

    static bool? All(params bool?[] parts) => parts.Contains(false) ? false : parts.Contains(null) ? null : true;
}

public class Transition
{
    /// <summary>A state's name, or "name.history" for the child of it that was last active. The state itself starts it over.</summary>
    public string To { get; set; } = "";
    /// <summary>Only after one of these run events, and before anything else.</summary>
    public List<RunEvent>? On { get; set; }
    public Condition When { get; set; } = new();
    public At At { get; set; }
    /// <summary>Bars that the state must have lasted. With 0 it can be passed through.</summary>
    public int Stay { get; set; } = 1;
    public string? Clip { get; set; }
    /// <summary>Seconds in which layers reach the new state's volumes, unless that state has its own. The default only avoids a click.</summary>
    public double Fade { get; set; } = 0.04;
    /// <summary>Where the song goes on, in seconds, instead of playing on. For what can't wait for a jump.</summary>
    public double? Land { get; set; }
    /// <summary>Seconds of silence before that, in which the clip can ring.</summary>
    public double Pause { get; set; }
    /// <summary>The reason, for people. {intensity} becomes its value.</summary>
    public string Why { get; set; } = "";

    [JsonIgnore] public int? LandBeat { get; internal set; }
}

/// <summary>Where the song should go, by jumps: to the end of the run, toward a section, or round a loop.</summary>
public class Goal
{
    /// <summary>The names of the jumps it may use.</summary>
    public List<string> Jumps { get; set; } = new();
    /// <summary>Beats that can end a run, in seconds in the song. One of them should come exactly then.</summary>
    public List<double>? To { get; set; }
    /// <summary>How much longer or shorter a beat may get for that: 0.03 is 3%. Without one it is the closest way, at the usual tempo.</summary>
    public double? Limit { get; set; }
    /// <summary>A section to get to as soon as possible, or to pass on the way to the end of the run.</summary>
    public string? Toward { get; set; }
    /// <summary>Only if it takes at most so many seconds until that section.</summary>
    public double? Within { get; set; }
    /// <summary>Only if at least so many seconds of the run are left there.</summary>
    public double Left { get; set; }
    /// <summary>The name of jumps that take turns, one each time.</summary>
    public string? Loop { get; set; }

    [JsonIgnore] public IReadOnlyList<int> ToBeats { get; internal set; } = Array.Empty<int>();
    [JsonIgnore] public IReadOnlyList<Jump> Ways { get; internal set; } = Array.Empty<Jump>();
}

/// <summary>A layer's volume that follows the intensity, on every bar line without a change.</summary>
public class Follow
{
    /// <summary>The volume at intensity 0, and what each point adds.</summary>
    public double From { get; set; }
    public double Per { get; set; }
    public double Least { get; set; }
    public double Most { get; set; } = 1;
    /// <summary>Seconds a change takes, and how small one isn't worth it.</summary>
    public double Over { get; set; } = 1;
    public double Ignore { get; set; } = 0.04;

    public double At(double intensity) => Math.Clamp(From + Per * intensity, Least, Most);
}

public class State
{
    /// <summary>What it is called for the user. Without one it isn't worth mentioning.</summary>
    public string? Title { get; set; }
    /// <summary>The music is over.</summary>
    public bool Silent { get; set; }
    /// <summary>Worked out again on every bar line: the first goal that can be reached counts. Without any, the song plays on. Its parent's if null.</summary>
    public List<Goal>? Route { get; set; }
    public Dictionary<string, double> Layers { get; set; } = new();
    /// <summary>Seconds in which a layer gets to its volume in this state.</summary>
    public Dictionary<string, double> Fades { get; set; } = new();
    public Dictionary<string, Follow> Follow { get; set; } = new();
    public Dictionary<string, State> Children { get; set; } = new();
    public string? Initial { get; set; }
    public List<Transition> Transitions { get; set; } = new();

    [JsonIgnore] public string Name { get; internal set; } = "";
    [JsonIgnore] public State? Parent { get; internal set; }
    /// <summary>The state itself, its parent and so on.</summary>
    [JsonIgnore]
    public IEnumerable<State> Up
    {
        get { for (var state = this; state != null; state = state.Parent) yield return state; }
    }

    [JsonIgnore] public string Path => string.Join(" > ", Up.Reverse().Select(s => s.Name));

    /// <summary>The state that is entered with this one.</summary>
    [JsonIgnore] public State Leaf => Initial == null ? this : Children[Initial].Leaf;
}

/// <summary>A part that can be played without drums and bass, which are missing in quiet.wav.</summary>
public class QuietPart
{
    public double From { get; set; }
    public double To { get; set; }
    /// <summary>How much energy it has then.</summary>
    public double Energy { get; set; }
    /// <summary>Drums and bass leave when less than this is wanted.</summary>
    public double Below { get; set; }
    [JsonIgnore] public int FromBeat { get; internal set; }
    [JsonIgnore] public int ToBeat { get; internal set; }
}

/// <summary>What <see cref="Follower"/> needs to know about the song. Times are seconds in it.</summary>
public class FollowerSettings
{
    /// <summary>From which second on, and how much, from 0 to 100. With a third number it changes evenly to that until the next.</summary>
    public List<double[]> Energy { get; set; } = new();
    public List<QuietPart> Quiet { get; set; } = new();
    /// <summary>Its own jumps. The names are only for people.</summary>
    public Dictionary<string, List<Jump>> Jumps { get; set; } = new();
    /// <summary>Where it can start from silence. The one with the closest energy counts.</summary>
    public List<double> Starts { get; set; } = new();
    /// <summary>Where it goes on after a restart, unless the energy is below calm. Then it just plays on.</summary>
    public double Verse { get; set; }
    public double Calm { get; set; }
    /// <summary>The song has to jump away from here at the latest.</summary>
    public double Leave { get; set; }
    /// <summary>The song's own best hit.</summary>
    public double Hit { get; set; }
    /// <summary>A section in which no ending fits. The song has to get out of it first, so near the end it isn't entered.</summary>
    public string? NoEnd { get; set; }
    /// <summary>Other bar lines where the song can end with a hit. Only sections and bars of the round count.</summary>
    public Condition HitOn { get; set; } = new();
}

/// <summary>Which part of a song belongs to which situation. Only data; docs/music.md describes it.</summary>
public class Preset
{
    const string History = ".history";

    static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, // a typo would otherwise do nothing, silently
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false) },
    };

    public string Name { get; set; } = "";
    public Song Song { get; set; } = new();
    public Dictionary<string, Section> Sections { get; set; } = new();
    /// <summary>By name. Those of the same name do the same at different places.</summary>
    public Dictionary<string, List<Jump>> Jumps { get; set; } = new();
    public Dictionary<string, Clip> Clips { get; set; } = new();
    public Dictionary<string, State> States { get; set; } = new();
    public string Initial { get; set; } = "";
    /// <summary>The beat that the song starts from when there was silence, in seconds.</summary>
    public double Start { get; set; }

    public FollowerSettings? Follower { get; set; }

    [JsonIgnore] public int StartBeat { get; private set; }

    readonly Dictionary<string, State> _all = new();

    /// <summary>Every state of the tree by name.</summary>
    [JsonIgnore] public IReadOnlyDictionary<string, State> AllStates => _all;

    /// <summary>The state that a transition names, before going down to its initial child.</summary>
    /// <param name="lastActive">Which child each state had last.</param>
    public State Target(Transition transition, IReadOnlyDictionary<State, State> lastActive)
    {
        if (!transition.To.EndsWith(History)) return _all[transition.To];
        var parent = _all[transition.To[..^History.Length]];
        return lastActive.TryGetValue(parent, out var child) ? child : parent;
    }

    public static Preset Load(string file) => Parse(File.ReadAllText(file));

    /// <exception cref="InvalidDataException">Says what is wrong, and where.</exception>
    public static Preset Parse(string json)
    {
        Preset preset;
        try { preset = JsonSerializer.Deserialize<Preset>(json, Json) ?? throw new InvalidDataException("The preset is empty"); }
        catch (JsonException e)
        {
            var reason = e.Message.Contains("could not be mapped") ? "unknown field"
                : e.Message.Contains("could not be converted") ? "not a possible value" : e.Message.Split(" Path:")[0];
            throw new InvalidDataException($"{e.Path?.TrimStart('$', '.')} (line {e.LineNumber + 1}): {reason}", e);
        }
        preset.Check();
        return preset;
    }

    static void Require([DoesNotReturnIf(false)] bool ok, string place, string problem)
    {
        if (!ok) throw new InvalidDataException($"{place}: {problem}");
    }

    void Check()
    {
        CheckSong();
        foreach (var (name, section) in Sections)
        {
            Require(section != null, $"sections.{name}", "is empty");
            Require(section.First >= 1 && section.First <= section.Last && section.Last <= Song.Bars, $"sections.{name}",
                $"first and last have to be bars from 1 to {Song.Bars}, in that order");
        }
        foreach (var (name, clip) in Clips)
        {
            Require(clip != null, $"clips.{name}", "is empty");
            Require(clip.Volume >= 0, $"clips.{name}.volume", "can't be negative");
            Require(clip.Ring >= 0, $"clips.{name}.ring", "can't be negative");
            Require(clip.Parts.All(p => p is { Length: 2 } && p[0] >= 0 && p[0] < p[1] && p[1] <= Song.Length), $"clips.{name}.parts", "each has to be a from and a to within the song");
        }

        CheckJumps("jumps", Jumps);
        StartBeat = CheckBeat("start", Start);
        if (Follower != null) CheckFollower("follower", Follower);

        Require(States.Count > 0, "states", "there are none");
        AddStates("states", States, null);
        CheckInitial("initial", Initial, States);
        foreach (var (name, state) in States) CheckState($"states.{name}", state);
        Require(!_all[Initial].Leaf.Silent, "initial", $"\"{Initial}\" is silent");
    }

    void CheckSong()
    {
        Require(Song.Length > 0, "song.length", "has to be above 0");
        Require(Song.BeatsPerBar > 0, "song.beatsPerBar", "has to be above 0");
        Require(Song.BarsPerRound > 0, "song.barsPerRound", "has to be above 0");
        Require(Song.Beats.Count > Song.BeatsPerBar && Song.Beats.Count % Song.BeatsPerBar == 1, "song.beats", "there have to be whole bars, and the end of the last one");
        for (int i = 0; i < Song.Beats.Count; i++)
            Require(Song.Beats[i] >= (i == 0 ? 0 : Song.Beats[i - 1] + 0.01) && Song.Beats[i] <= Song.Length, $"song.beats[{i}]",
                "has to be after the beat before it and within the song");
    }

    void CheckFollower(string place, FollowerSettings f)
    {
        Require(f.Energy.Count > 0, $"{place}.energy", "there is none");
        for (int i = 0; i < f.Energy.Count; i++)
            Require(f.Energy[i] is { Length: 2 or 3 } e && e.Skip(1).All(v => v is >= 0 and <= 100) && (i == 0 || e[0] > f.Energy[i - 1][0]), $"{place}.energy[{i}]",
                "has to be a time after the one before it, and one or two values from 0 to 100");
        CheckJumps($"{place}.jumps", f.Jumps);
        Require(f.Starts.Count > 0, $"{place}.starts", "there are none");
        for (int i = 0; i < f.Starts.Count; i++) CheckBeat($"{place}.starts[{i}]", f.Starts[i]);
        CheckBarLine($"{place}.verse", f.Verse);
        CheckBarLine($"{place}.hit", f.Hit);
        int leave = CheckBeat($"{place}.leave", f.Leave);
        Require(f.Jumps.Values.SelectMany(j => j).Any(j => j.FromBeat == leave), $"{place}.leave", "no jump leaves there");
        if (f.NoEnd != null) CheckSection($"{place}.noEnd", f.NoEnd);
        CheckCondition($"{place}.hitOn", f.HitOn);
        for (int i = 0; i < f.Quiet.Count; i++)
        {
            var (part, at) = (f.Quiet[i], $"{place}.quiet[{i}]");
            Require(part != null, at, "is empty");
            CheckBarLine($"{at}.from", part.From);
            CheckBarLine($"{at}.to", part.To);
            (part.FromBeat, part.ToBeat) = (Song.BeatAt(part.From), Song.BeatAt(part.To));
            Require(part.FromBeat < part.ToBeat, at, "has to end after it starts");
            Require(part.Energy is >= 0 and <= 100 && part.Below is >= 0 and <= 100, at, "energy and below have to be from 0 to 100");
        }
        if (f.Quiet.Count > 0) Require(Clips.ContainsKey("quiet end"), "clips", "quiet parts need a \"quiet end\"");
        foreach (var name in new[] { "last hit", "new best", "restart hit" }) Require(Clips.ContainsKey(name), "clips", $"the follower needs a \"{name}\"");
    }

    void CheckBarLine(string place, double time) => Require(CheckBeat(place, time) % Song.BeatsPerBar == 0, place, "has to be the first beat of a bar");

    void CheckJumps(string place, Dictionary<string, List<Jump>> all)
    {
        foreach (var (name, jumps) in all)
        {
            Require(jumps is { Count: > 0 }, $"{place}.{name}", "there are none");
            for (int i = 0; i < jumps.Count; i++) CheckJump($"{place}.{name}[{i}]", jumps[i]);
        }
    }

    void CheckJump(string place, Jump? jump)
    {
        Require(jump != null, place, "is empty");
        (jump.FromBeat, jump.ToBeat) = (CheckBeat($"{place}.from", jump.From), CheckBeat($"{place}.to", jump.To));
        Require(jump.FromBeat != jump.ToBeat && (jump.ToBeat - jump.FromBeat) % Song.BeatsPerBar == 0, place, "has to land on the same beat of another bar");
        Require(jump.Most is null or > 0, $"{place}.most", "has to be above 0");
        Require(jump.Rating is >= 0 and <= 100, $"{place}.rating", "has to be from 0 to 100");
    }

    int CheckBeat(string place, double time)
    {
        int beat = Song.BeatAt(time);
        Require(beat >= 0, place, "there is no beat at that time");
        return beat;
    }

    void AddStates(string place, Dictionary<string, State> states, State? parent)
    {
        foreach (var (name, state) in states)
        {
            Require(state != null, $"{place}.{name}", "is empty");
            Require(name != "" && !name.Contains('.'), $"{place}.{name}", "a name can't be empty or have a dot in it");
            Require(_all.TryAdd(name, state), $"{place}.{name}", "there is another state of that name");
            (state.Name, state.Parent) = (name, parent);
            AddStates($"{place}.{name}.children", state.Children, state);
        }
    }

    static void CheckInitial(string place, string? initial, Dictionary<string, State> from) =>
        Require(initial != null && from.ContainsKey(initial), place, $"has to be one of {string.Join(", ", from.Keys)}");

    void CheckSection(string place, string name) => Require(Sections.ContainsKey(name), place, $"there is no section \"{name}\"");

    void CheckLayer(string place, string layer) => Require(Song.Layers.Contains(layer), place, $"\"{layer}\" isn't one of song.layers");

    void CheckState(string place, State state)
    {
        Require(!state.Silent || state.Children.Count == 0, $"{place}.silent", "can't have children");
        for (int i = 0; i < state.Route?.Count; i++) CheckGoal($"{place}.route[{i}]", state.Route[i]);
        foreach (var (layer, volume) in state.Layers)
        {
            CheckLayer($"{place}.layers", layer);
            Require(volume is >= 0 and <= 1, $"{place}.layers.{layer}", "has to be from 0 to 1");
        }
        foreach (var (layer, seconds) in state.Fades)
        {
            CheckLayer($"{place}.fades", layer);
            Require(seconds >= 0, $"{place}.fades.{layer}", "can't be negative");
        }
        foreach (var (layer, follow) in state.Follow)
        {
            CheckLayer($"{place}.follow", layer);
            Require(follow is { Least: >= 0, Most: <= 1, Over: >= 0 } && follow.Least <= follow.Most, $"{place}.follow.{layer}",
                "least and most have to be from 0 to 1, in that order, and over can't be negative");
        }

        if (state.Children.Count > 0) CheckInitial($"{place}.initial", state.Initial, state.Children);
        else Require(state.Initial == null, $"{place}.initial", "there are no children");
        for (int i = 0; i < state.Transitions.Count; i++) CheckTransition($"{place}.transitions[{i}]", state.Transitions[i]);
        foreach (var (name, child) in state.Children) CheckState($"{place}.children.{name}", child);
    }

    void CheckGoal(string place, Goal? goal)
    {
        Require(goal != null, place, "is empty");
        Require((goal.Loop != null) != (goal.To != null || goal.Toward != null), place, "needs a loop, or else to or toward");
        foreach (var name in goal.Jumps.Append(goal.Loop)) Require(name == null || Jumps.ContainsKey(name), place, $"there are no jumps \"{name}\"");
        goal.Ways = goal.Jumps.SelectMany(name => Jumps[name]).ToList();
        Require(goal.To is not { Count: 0 }, $"{place}.to", "there are none");
        if (goal.To != null) goal.ToBeats = goal.To.Select((time, i) => CheckBeat($"{place}.to[{i}]", time)).ToList();
        if (goal.Toward != null) CheckSection($"{place}.toward", goal.Toward);
        Require(goal.Within == null || goal.Toward != null, $"{place}.within", "needs a toward");
        Require(goal.Limit is null or >= 0 and < 1, $"{place}.limit", "has to be from 0 to below 1");
    }

    void CheckTransition(string place, Transition? transition)
    {
        Require(transition != null, place, "is empty");
        bool history = transition.To.EndsWith(History);
        var name = history ? transition.To[..^History.Length] : transition.To;
        Require(_all.TryGetValue(name, out var target), $"{place}.to", $"there is no state \"{name}\"");
        Require(!history || target.Children.Count > 0, $"{place}.to", $"\"{name}\" has no children to go back to");
        Require(transition.Stay >= 0, $"{place}.stay", "can't be negative");
        if (transition.Land is { } land)
        {
            transition.LandBeat = CheckBeat($"{place}.land", land);
            Require(transition.At == At.Bar && transition.LandBeat % Song.BeatsPerBar == 0, $"{place}.land", "has to be the first beat of a bar, from a bar line");
        }
        Require(transition.Pause == 0 || transition.Pause > 0 && transition.Land != null, $"{place}.pause", "can't be negative, and needs a land");
        Require(transition.Fade >= 0, $"{place}.fade", "can't be negative");
        Require(transition.Clip == null || Clips.ContainsKey(transition.Clip), $"{place}.clip", $"there is no clip \"{transition.Clip}\"");
        Require(transition.On is null || transition.On.Count > 0 && !transition.On.Contains(RunEvent.Waiting), $"{place}.on", "needs run events, and waiting isn't one to go by");
        Require(transition.At == At.Bar || transition.On != null && target.Silent, $"{place}.at", "a beat is only for run events that end the music");
        CheckCondition($"{place}.when", transition.When);
    }

    void CheckCondition(string place, Condition? condition)
    {
        Require(condition != null, place, "is empty");
        foreach (var (name, limits) in condition.Parts())
        {
            Require(limits.From != null || limits.Below != null || limits.Is != null, $"{place}.{name}", "needs from, below or is");
            Require(!(limits.From >= limits.Below), $"{place}.{name}", "nothing is from there and below that");
        }
        if (condition.In != null) CheckSection($"{place}.in", condition.In);
        Require(condition.For >= 0, $"{place}.for", "can't be negative");
        Require(condition.For == 0 || condition.Intensity != null, $"{place}.for", "needs an intensity that holds");
        if (condition.Any == null) return;
        Require(condition.Any.Count > 0, $"{place}.any", "there are none");
        for (int i = 0; i < condition.Any.Count; i++) CheckCondition($"{place}.any[{i}]", condition.Any[i]);
    }
}
