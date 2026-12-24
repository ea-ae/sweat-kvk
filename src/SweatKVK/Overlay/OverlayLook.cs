namespace SweatKVK;

public enum OverlayStyle { Lines, Panel, Keys }

/// <summary>
/// How SPM becomes a height. Automatic fits the graph to the run. Linear and Log do too, but the PB stays at one height. With
/// Fixed, which is logarithmic as well, nothing moves at all during a run.
/// </summary>
public enum OverlayScale { Automatic, Linear, Log, Fixed }

/// <summary>One of the user's overlays: how it looks, and whether it shows in OBS, on top of the game or both.</summary>
public class OverlayLook
{
    /// <summary>Part of the URL, so that it stays the same when the overlay is renamed. The default has 1.</summary>
    public int Id { get; set; } = 1;
    public string Name { get; set; } = "Default";
    public OverlayStyle Style { get; set; }
    /// <summary>Shows how the SPM went in the best run.</summary>
    public bool Pace { get; set; } = true;
    public bool Accuracy { get; set; } = true;
    /// <summary>The numbers stay where they are, instead of next to the ends of their lines.</summary>
    public bool FixedNumbers { get; set; }
    public OverlayScale Scale { get; set; }
    /// <summary>What version 1.5.0 saved instead. It is only read.</summary>
    public bool FixedScale { set { if (value) Scale = OverlayScale.Fixed; } }

    // Effects while the run is on pace for a new best.
    public bool Lead { get; set; } = true;
    public bool Glint { get; set; } = true;
    public bool Shine { get; set; }
    public bool Sparks { get; set; }
    public bool Pulse { get; set; }

    /// <summary>Shows it in OBS, under its URL.</summary>
    public bool ObsOn { get; set; }

    /// <summary>Shows it on top of the game.</summary>
    public bool ScreenOn { get; set; }
    public ScreenPlace ScreenPlace { get; set; } = ScreenPlace.Top;
    public ScreenSize ScreenSize { get; set; } = ScreenSize.Medium;
    /// <summary>Leaves it out of recordings and streams of the screen.</summary>
    public bool ScreenUncaptured { get; set; } = true;
    /// <summary>The percentage of a run after which it fades out on the screen until the end, or null for never. It never does in OBS.</summary>
    public int? ScreenFade { get; set; }

    [System.Text.Json.Serialization.JsonIgnore] public string Url => Overlay.Address + (Id == 1 ? "" : Id);

    public OverlayLook Copy(int id, string name)
    {
        var copy = (OverlayLook)MemberwiseClone();
        (copy.Id, copy.Name) = (id, name);
        return copy;
    }
}