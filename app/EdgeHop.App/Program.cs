namespace EdgeHop.App;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var single = new Mutex(true, "EdgeHop.SingleInstance", out bool first);
        if (!first) return;  // already running in the tray

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            MessageBox.Show(e.Exception.Message, "EdgeHop", MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Run(new TrayApp());
    }
}
