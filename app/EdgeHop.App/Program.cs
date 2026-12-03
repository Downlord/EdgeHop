namespace EdgeHop.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var single = new Mutex(true, "EdgeHop.SingleInstance", out bool first);
        using var showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName);
        if (!first)
        {
            // Already running in the tray: ask that instance to open its window, and let it take the focus.
            AllowSetForegroundWindow(-1);
            showSignal.Set();
            return;
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "EdgeHop", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new TrayApp(showSignal));
    }

    private const string ShowSignalName = "EdgeHop.ShowWindow";

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
