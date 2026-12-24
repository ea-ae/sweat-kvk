using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SweatKVK;

/// <summary>A named set of triggers that any number of scenarios can use.</summary>
public class Profile
{
    public string Name { get; set; } = "Default";
    /// <summary>Keybind that switches the scenario being played to this profile, or null for none.</summary>
    public string? Key { get; set; }
    public List<Trigger> Triggers { get; set; } = new() { new Trigger { Times = AlertSound.UsualTimes(AlertSound.Names[0]) } };
}

/// <summary>What a keybind can turn on and off.</summary>
public enum Switchable { Alerts, Music, Overlay }

public class Settings
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    public bool Enabled { get; set; } = true;
    public int Volume { get; set; } = 50;

    /// <summary>The first one is the default, used by every scenario that hasn't been given another.</summary>
    public List<Profile> Profiles { get; set; } = new() { new Profile() };
    /// <summary>Scenario name to profile name, for scenarios that don't use the default.</summary>
    public Dictionary<string, string> ScenarioProfiles { get; set; } = new();

    /// <summary>Game folder picked by hand, or null to find it through Steam.</summary>
    public string? GameFolder { get; set; }

    public static readonly int[] ReadChoices = { 100, 200, 300, 500 };
    /// <summary>Milliseconds between two readings of the screen.</summary>
    public int ReadEvery { get; set; } = ReadChoices[0];

    /// <summary>Keybind such as "Ctrl+F9" that turns alerts on or off, or null for none.</summary>
    public string? AlertsKey { get; set; }

    /// <summary>The same for dynamic music.</summary>
    public string? MusicKey { get; set; }

    /// <summary>The same for the overlay on the screen.</summary>
    public string? OverlayKey { get; set; }

    public bool MusicOn { get; set; }
    /// <summary>The song for dynamic music, as named in <see cref="Music.SongArchive"/>, or null for none.</summary>
    public string? Song { get; set; }

    /// <summary>The first one is the default, which can't be renamed or deleted.</summary>
    public List<OverlayLook> Overlays { get; set; } = new() { new OverlayLook() };
    /// <summary>The keybind has hidden all overlays on the screen.</summary>
    public bool ScreenHidden { get; set; }
    [JsonIgnore] public Profile Default => Profiles[0];

    public Profile ProfileFor(string? scenario) =>
        (scenario != null && ScenarioProfiles.TryGetValue(scenario, out var name) ? Find(name) : null) ?? Default;

    public Profile? Find(string name) => Profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Scenarios that were given this profile.</summary>
    public List<string> ScenariosUsing(Profile profile) =>
        ScenarioProfiles.Where(p => Find(p.Value) == profile).Select(p => p.Key).OrderBy(s => s).ToList();

    public void Assign(string scenario, Profile profile)
    {
        if (profile == Default) ScenarioProfiles.Remove(scenario);
        else ScenarioProfiles[scenario] = profile.Name;
    }

    /// <summary>Takes over keybinds from the settings used before, for profiles of the same name. They belong to a PC, not to an exported file.</summary>
    public void KeepKeys(Settings before)
    {
        (AlertsKey, MusicKey, OverlayKey) = (before.AlertsKey, before.MusicKey, before.OverlayKey);
        foreach (var profile in Profiles) profile.Key = before.Find(profile.Name)?.Key;
    }

    /// <summary>Gives a keybind to a profile, or to a switch if that is null, and takes it from whatever had it.</summary>
    /// <returns>What it was taken from, or null.</returns>
    public string? Bind(Hotkey? key, Profile? profile, Switchable which = Switchable.Alerts)
    {
        string? taken = null;
        if (key != null)
        {
            bool Taken(string? its, Switchable of) => (profile != null || which != of) && Hotkey.Parse(its) == key;
            if (Taken(AlertsKey, Switchable.Alerts)) (AlertsKey, taken) = (null, "Toggle alerts");
            if (Taken(MusicKey, Switchable.Music)) (MusicKey, taken) = (null, "Toggle music");
            if (Taken(OverlayKey, Switchable.Overlay)) (OverlayKey, taken) = (null, "Toggle on-screen overlay");
            foreach (var other in Profiles.Where(p => p != profile && Hotkey.Parse(p.Key) == key)) (other.Key, taken) = (null, other.Name);
        }
        if (profile != null) profile.Key = key?.ToString();
        else if (which == Switchable.Music) MusicKey = key?.ToString();
        else if (which == Switchable.Overlay) OverlayKey = key?.ToString();
        else AlertsKey = key?.ToString();
        return taken;
    }

    public Profile AddCopy(Profile source, string name)
    {
        var profile = new Profile { Name = name, Triggers = source.Triggers.Select(t => t.Copy()).ToList() };
        Profiles.Add(profile);
        return profile;
    }

    public void Rename(Profile profile, string name)
    {
        foreach (var scenario in ScenariosUsing(profile)) ScenarioProfiles[scenario] = name;
        profile.Name = name;
    }

    /// <summary>Its scenarios go back to the default.</summary>
    public void Delete(Profile profile)
    {
        if (profile == Default) return;
        foreach (var scenario in ScenariosUsing(profile)) ScenarioProfiles.Remove(scenario);
        Profiles.Remove(profile);
    }

    public OverlayLook AddOverlay(OverlayLook source, string name)
    {
        var overlay = source.Copy(Overlays.Max(o => o.Id) + 1, name);
        (overlay.ObsOn, overlay.ScreenOn) = (false, false); // or there would be two in the same place
        Overlays.Add(overlay);
        return overlay;
    }

    /// <summary>Gives an overlay the settings that a new one has. It stays on or off.</summary>
    public OverlayLook ResetOverlay(OverlayLook overlay)
    {
        var fresh = new OverlayLook { ObsOn = overlay.ObsOn, ScreenOn = overlay.ScreenOn }.Copy(overlay.Id, overlay.Name);
        return Overlays[Overlays.IndexOf(overlay)] = fresh;
    }

    /// <summary>Hides or shows the overlays on the screen. If there are none, the default goes there.</summary>
    public void ToggleScreen()
    {
        if (Overlays.Any(o => o.ScreenOn)) ScreenHidden = !ScreenHidden;
        else (Overlays[0].ScreenOn, ScreenHidden) = (true, false);
    }

    /// <summary>Takes over which overlays are on from the settings used before, as that belongs to a PC and not to an exported file.</summary>
    public void KeepOverlaysOn(Settings before)
    {
        ScreenHidden = before.ScreenHidden;
        foreach (var overlay in Overlays)
        {
            var same = before.Overlays.Find(o => o.Id == overlay.Id);
            (overlay.ObsOn, overlay.ScreenOn) = (same?.ObsOn ?? false, same?.ScreenOn ?? false);
        }
    }

    /// <summary>Holds settings.json and the sounds folder.</summary>
    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SweatKVK");
    static string FilePath => Path.Combine(Folder, "settings.json");

    public static Settings Load()
    {
        try { return Parse(File.ReadAllText(FilePath)); }
        catch (IOException) { return new(); } // first start
        catch (JsonException)
        {
            // Damaged, perhaps by editing it by hand. Keep it, since the next save writes a new one.
            File.Copy(FilePath, FilePath + ".damaged", true);
            return new();
        }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        // Written in full before it replaces the old one, so a crash can't leave half a file.
        File.WriteAllText(FilePath + ".new", ToJson());
        File.Move(FilePath + ".new", FilePath, true);
    }

    /// <summary>Copies a sound file next to the settings, so that it isn't lost when the original is moved, and can be exported.</summary>
    /// <returns>What to store in a trigger: a path within the settings folder.</returns>
    public static string KeepSound(string file)
    {
        Directory.CreateDirectory(Path.Combine(Folder, "sounds"));
        string name = Path.GetFileNameWithoutExtension(file), extension = Path.GetExtension(file);
        for (int i = 1; ; i++)
        {
            var kept = Path.Combine("sounds", i == 1 ? name + extension : $"{name} ({i}){extension}");
            var target = Path.Combine(Folder, kept);
            if (!File.Exists(target)) File.Copy(file, target);
            else if (!File.ReadAllBytes(target).AsSpan().SequenceEqual(File.ReadAllBytes(file))) continue; // another file of that name
            return kept;
        }
    }

    /// <summary>The full path for a trigger's sound file. Built-in names come out as files that don't exist.</summary>
    public static string SoundPath(string sound) => Path.Combine(Folder, sound);

    /// <summary>Writes the settings and all sound files into one zip.</summary>
    public void Export(string file)
    {
        using var zip = new ZipArchive(File.Create(file), ZipArchiveMode.Create);
        using (var writer = new StreamWriter(zip.CreateEntry("settings.json").Open())) writer.Write(ToJson());
        var sounds = Path.Combine(Folder, "sounds");
        if (!Directory.Exists(sounds)) return;
        foreach (var sound in Directory.GetFiles(sounds)) zip.CreateEntryFromFile(sound, "sounds/" + Path.GetFileName(sound));
    }

    /// <summary>Reads an exported zip and copies its sounds in. The caller saves the result.</summary>
    public static Settings Import(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var entry = zip.GetEntry("settings.json") ?? throw new InvalidDataException("There are no SweatKVK settings in it.");
        using var reader = new StreamReader(entry.Open());
        var settings = Parse(reader.ReadToEnd());

        // The file may come from someone else, so it only gets to write sound files, and only into the sounds folder.
        var sounds = Path.Combine(Folder, "sounds");
        foreach (var sound in zip.Entries.Where(e => e.FullName.StartsWith("sounds/") && SoundTypes.Contains(Path.GetExtension(e.Name).ToLowerInvariant())))
        {
            Directory.CreateDirectory(sounds);
            sound.ExtractToFile(Path.Combine(sounds, Path.GetFileName(sound.Name)), true);
        }
        return settings;
    }

    public static readonly string[] SoundTypes = { ".wav", ".mp3", ".m4a", ".flac", ".wma" };

    public static Settings Parse(string json)
    {
        var settings = JsonSerializer.Deserialize<Settings>(json, Json) ?? new();
        settings.Profiles = settings.Profiles?.Where(p => p?.Triggers != null).ToList() ?? new();
        settings.ScenarioProfiles ??= new();
        settings.ReadEvery = Math.Clamp(settings.ReadEvery, ReadChoices[0], ReadChoices[^1]);
        if (settings.Profiles.Count == 0) settings.Profiles.Add(new Profile());
        settings.Overlays = settings.Overlays?.Where(o => o != null).DistinctBy(o => o.Id).OrderBy(o => o.Id).ToList() ?? new();
        if (settings.Overlays.FirstOrDefault()?.Id != 1) settings.Overlays.Insert(0, new OverlayLook());
        return settings;
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}