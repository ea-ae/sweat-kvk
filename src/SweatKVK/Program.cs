using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SweatKVK;

static class Program
{
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);

    [STAThread]
    static void Main()
    {
        // Two at once would play every alert twice and overwrite each other's settings.
        using var only = new Mutex(false, @"Local\SweatKVK", out bool first);
        if (!first)
        {
            ShowOther();
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(Settings.Load()));
    }

    /// <summary>Brings the one that is open to the front.</summary>
    static void ShowOther()
    {
        const int restore = 9;
        using var self = Process.GetCurrentProcess();
        foreach (var other in Process.GetProcessesByName(self.ProcessName))
        {
            using (other)
            {
                if (other.Id == self.Id || other.MainWindowHandle == IntPtr.Zero) continue;
                if (IsIconic(other.MainWindowHandle)) ShowWindow(other.MainWindowHandle, restore);
                SetForegroundWindow(GetLastActivePopup(other.MainWindowHandle)); // its settings may be open
                return;
            }
        }
    }
}
