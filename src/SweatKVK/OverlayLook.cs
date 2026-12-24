namespace SweatKVK;

public enum OverlayStyle { Lines, Panel, Keys }

/// <summary>One of the user's overlays: how it looks, under its own URL.</summary>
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

    // Effects while the run is on pace for a new best.
    public bool Lead { get; set; } = true;
    public bool Glint { get; set; } = true;
    public bool Shine { get; set; }
    public bool Sparks { get; set; }
    public bool Pulse { get; set; }

    public string Url => Overlay.Address + (Id == 1 ? "" : Id);

    public OverlayLook Copy(int id, string name)
    {
        var copy = (OverlayLook)MemberwiseClone();
        (copy.Id, copy.Name) = (id, name);
        return copy;
    }
}