using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace SweatKVK;

public enum ScreenPlace { TopLeft, Top, TopRight, BottomLeft, Bottom, BottomRight }
public enum ScreenSize { Small, Medium, Large }

/// <summary>
/// Shows the page of the <see cref="Overlay"/> on top of the game, in a window of its own that lets every click through and
/// never takes the focus. Nothing is put into the game. Recordings of the screen leave it out if
/// the user wants that, and then so does our own reading.
/// </summary>
public sealed class ScreenOverlay : Form
{
    [StructLayout(LayoutKind.Sequential)] struct BlurBehind { public uint Flags; public bool Enable; public IntPtr Region; public bool Maximized; }

    [DllImport("dwmapi.dll")] static extern int DwmEnableBlurBehindWindow(IntPtr window, ref BlurBehind blur);
    [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr item);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr window, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);

    const int TopMostStyle = 0x8, ClickThrough = 0x20, NoTaskbar = 0x80, Layered = 0x80000, NoActivate = 0x08000000;

    readonly WebView2 _view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.Transparent };
    string _url = "";
    bool? _uncaptured;

    ScreenOverlay()
    {
        (FormBorderStyle, StartPosition, ShowInTaskbar, Text) = (FormBorderStyle.None, FormStartPosition.Manual, false, "SweatKVK overlay");
        AutoScaleMode = AutoScaleMode.None;
        Controls.Add(_view);
    }

    /// <exception cref="IOException">Windows lacks what is needed to show the page.</exception>
    public static async Task<ScreenOverlay> OpenAsync()
    {
        var overlay = new ScreenOverlay();
        try
        {
            var options = new CoreWebView2EnvironmentOptions("--disable-background-networking --disable-features=CalculateNativeWinOcclusion");
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SweatKVK", "Overlay");
            var environment = await CoreWebView2Environment.CreateAsync(null, folder, options);
            _ = overlay.Handle;
            await overlay._view.EnsureCoreWebView2Async(environment);
            overlay._view.CoreWebView2.Settings.IsReputationCheckingRequired = false; // the page is our own
            return overlay;
        }
        catch (Exception e) when (e is WebView2RuntimeNotFoundException or COMException or IOException or UnauthorizedAccessException or InvalidOperationException or DllNotFoundException or BadImageFormatException)
        {
            overlay.Dispose();
            throw new IOException(e is WebView2RuntimeNotFoundException ? "Needs Microsoft Edge WebView2 Runtime" : "Couldn't open the overlay: " + e.Message, e);
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var created = base.CreateParams;
            created.ExStyle |= TopMostStyle | ClickThrough | NoTaskbar | Layered | NoActivate;
            return created;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SetLayeredWindowAttributes(Handle, 0, 255, 2);
        // An empty region to blur makes Windows use the transparency of what is drawn.
        var blur = new BlurBehind { Flags = 3, Enable = true, Region = CreateRectRgn(0, 0, -1, -1) };
        DwmEnableBlurBehindWindow(Handle, ref blur);
        DeleteObject(blur.Region);
        _uncaptured = null; // a new window doesn't have it yet
    }

    protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(Color.Black); // which is transparent here

    /// <summary>Shows it over the game, or hides it.</summary>
    /// <param name="game">Null while the game isn't in front.</param>
    public void Follow(Rectangle? game, OverlayLook look)
    {
        if (game is not { } area)
        {
            if (Visible) Hide();
            return;
        }
        var url = $"{Overlay.Address}{look.Id}?screen";
        if (url != _url) _view.CoreWebView2.Navigate(_url = url);
        LeaveOut(look.ScreenUncaptured);
        var bounds = BoundsIn(area, look.ScreenPlace, look.ScreenSize);
        if (Bounds != bounds) Bounds = bounds;
        if (!Visible) Show();
    }

    /// <summary>Leaves it out of what captures the screen, or not.</summary>
    public void LeaveOut(bool uncaptured)
    {
        _ = Handle; // making it forgets what was set
        if (uncaptured != _uncaptured) SetWindowDisplayAffinity(Handle, uncaptured ? 0x11u : 0);
        _uncaptured = uncaptured;
    }

    public static Rectangle BoundsIn(Rectangle game, ScreenPlace place, ScreenSize size)
    {
        double height = game.Height * (size switch { ScreenSize.Small => 0.12, ScreenSize.Large => 0.22, _ => 0.16 }), margin = game.Height * 0.02;
        double width = height * Overlay.Width / Overlay.Height;
        double x = place is ScreenPlace.TopLeft or ScreenPlace.BottomLeft ? margin
            : place is ScreenPlace.TopRight or ScreenPlace.BottomRight ? game.Width - width - margin : (game.Width - width) / 2;
        double y = place <= ScreenPlace.TopRight ? margin : game.Height - height - margin;
        return new Rectangle(game.X + (int)Math.Round(x), game.Y + (int)Math.Round(y), (int)Math.Round(width), (int)Math.Round(height));
    }
}