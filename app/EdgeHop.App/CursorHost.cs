using System.Runtime.InteropServices;
using EdgeHop.Core;
using WinScreen = System.Windows.Forms.Screen;

namespace EdgeHop.App;

/// <summary>
/// Parks the master's cursor in the middle of the primary monitor while a slave is active,
/// under a small, almost invisible window whose cursor is blank, so the cursor disappears.
/// </summary>
public sealed class CursorHost : IHost
{
    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    private sealed class Cover : Form
    {
        public Cover()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            Opacity = 0.01;
            BackColor = Color.Black;
            using var bmp = new Bitmap(32, 32);
            Cursor = new Cursor(bmp.GetHicon());
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TOPMOST = 0x8;
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }
    }

    private readonly Control _ui;
    private readonly Cover _cover = new();
    private volatile bool _parked;

    /// <param name="ui">any control created on the UI thread, used to get back onto it</param>
    public CursorHost(Control ui)
    {
        _ui = ui;
    }

    public (int x, int y) ParkCursor()
    {
        var b = (WinScreen.PrimaryScreen ?? WinScreen.AllScreens[0]).Bounds;
        int x = b.Left + b.Width / 2, y = b.Top + b.Height / 2;
        _parked = true;
        SetCursorPos(x, y);
        _ui.BeginInvoke(() =>
        {
            if (!_parked) return;  // already back on the master
            _cover.Bounds = new Rectangle(x - 100, y - 100, 200, 200);
            _cover.Show();
            SetCursorPos(x, y);    // makes Windows pick up the blank cursor of the cover
        });
        return (x, y);
    }

    public void RestoreCursor(int x, int y)
    {
        _parked = false;
        SetCursorPos(x, y);
        _ui.BeginInvoke(() => { if (!_parked) _cover.Hide(); });
    }
}
