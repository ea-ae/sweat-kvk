using System.Runtime.InteropServices;

namespace SweatKVK;

/// <summary>
/// Names and ids of running programs, taken from Windows' own process snapshot.
/// Unlike System.Diagnostics.Process, this never opens a handle to any of them.
/// </summary>
public class ProcessList
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct Entry
    {
        public uint Size, Usage, Id;
        public IntPtr HeapId;
        public uint ModuleId, Threads, ParentId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snapshot, ref Entry entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snapshot, ref Entry entry);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

    readonly List<(uint Id, string Name)> _items;

    public ProcessList(IEnumerable<(uint Id, string Name)> items) => _items = items.ToList();

    public static ProcessList Scan()
    {
        const uint processesOnly = 2;
        var snapshot = CreateToolhelp32Snapshot(processesOnly, 0);
        if (snapshot == new IntPtr(-1)) throw new System.ComponentModel.Win32Exception();
        try
        {
            var items = new List<(uint, string)>();
            var entry = new Entry { Size = (uint)Marshal.SizeOf<Entry>() };
            for (bool more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
                items.Add((entry.Id, entry.ExeFile));
            return new ProcessList(items);
        }
        finally { CloseHandle(snapshot); }
    }

    public HashSet<uint> KovaaksIds() => _items
        .Where(p => p.Name.StartsWith("FPSAimTrainer", StringComparison.OrdinalIgnoreCase))
        .Select(p => p.Id).ToHashSet();
}

/// <summary>
/// Copies pixels from the desktop while KovaaK's is the active window.
/// Never opens, hooks, or sends anything to any other program.
/// </summary>
public static class GameScreen
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);

    /// <summary>Screen area of the game, or null when it isn't the active window.</summary>
    public static Rectangle? ActiveArea(IReadOnlySet<uint> kovaaksIds)
    {
        var window = GetForegroundWindow();
        if (window == IntPtr.Zero) return null;
        GetWindowThreadProcessId(window, out var id);
        if (!kovaaksIds.Contains(id)) return null;

        var origin = Point.Empty;
        if (!GetClientRect(window, out var r) || !ClientToScreen(window, ref origin)) return null;
        return r.Right > 0 && r.Bottom > 0 ? new Rectangle(origin, new Size(r.Right, r.Bottom)) : null;
    }

    /// <summary>True when the capture came out black, as it can in exclusive fullscreen.</summary>
    public static bool IsBlack(Bitmap image)
    {
        for (int y = 0; y < 20; y++)
            for (int x = 0; x < 20; x++)
            {
                var c = image.GetPixel(x * (image.Width - 1) / 19, y * (image.Height - 1) / 19);
                if (c.R + c.G + c.B > 12) return false;
            }
        return true;
    }

    /// <summary>
    /// Copies part of the game's area. Returns null, discarding the pixels, if the game
    /// stopped being active or moved in the meantime.
    /// </summary>
    public static Bitmap? Capture(Rectangle area, Rectangle game, IReadOnlySet<uint> kovaaksIds)
    {
        var bitmap = new Bitmap(area.Width, area.Height);
        try
        {
            using (var g = Graphics.FromImage(bitmap)) g.CopyFromScreen(area.Location, Point.Empty, area.Size);
            if (ActiveArea(kovaaksIds) == game) return bitmap;
        }
        catch { bitmap.Dispose(); throw; }
        bitmap.Dispose();
        return null;
    }
}
