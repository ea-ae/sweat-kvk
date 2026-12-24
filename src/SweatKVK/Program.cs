using System.Runtime.InteropServices;

namespace SweatKVK;

static class Program
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetLastActivePopup(IntPtr window);

    [STAThread]
    static void Main()
    {
        // Two at once would play every alert twice and overwrite each other's settings, so a second one only calls the first.
        using var called = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\SweatKVK opened again", out bool first);
        if (!first)
        {
            AllowSetForegroundWindow(-1); // Windows only lets the program that was just opened come to the front
            called.Set();
            return;
        }
        ApplicationConfiguration.Initialize();
        var form = new MainForm(Settings.Load());
        var waiting = ThreadPool.RegisterWaitForSingleObject(called, (_, _) =>
        {
            try { form.BeginInvoke(() => ComeToFront(form)); }
            catch (InvalidOperationException) { } // it is only just opening, or closing
        }, null, Timeout.Infinite, false);
        Application.Run(form);
        waiting.Unregister(null);
    }

    static void ComeToFront(Form form)
    {
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        SetForegroundWindow(GetLastActivePopup(form.Handle)); // the settings may be open on top of it
    }
}
