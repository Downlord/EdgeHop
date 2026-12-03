using System.Diagnostics;
using System.Runtime.InteropServices;
using EdgeHop.Core;
using Microsoft.Win32;
using CoreScreen = EdgeHop.Core.Screen;
using WinScreen = System.Windows.Forms.Screen;

namespace EdgeHop.App;

/// <summary>The running application: tray icon, input hooks, dongle connection and timers.</summary>
public sealed class TrayApp : ApplicationContext
{
    [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
    [DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr icon);

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const int MaxClipboardChars = 10000, ConfirmClipboardChars = 1000;

    private readonly string _settingsPath = Settings.DefaultPath;
    private readonly Settings _settings;
    private readonly Control _ui = new();
    private readonly DongleManager _dongles = new();
    private readonly Router _router;
    private readonly InputHooks _hooks;
    private readonly NotifyIcon _tray = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly System.Threading.Timer _tick;
    private readonly Thread _flushThread;
    private volatile bool _exiting;
    private HomeAssistantWatcher? _ha;
    private string _haConfig = "";
    private LayoutForm? _form;
    private string _iconState = "";

    public TrayApp(WaitHandle showSignal)
    {
        // Set by a second start of EdgeHop.exe (see Program.Main).
        ThreadPool.RegisterWaitForSingleObject(showSignal, (_, _) => Post(ShowLayout), null, Timeout.Infinite, false);
        _ = _ui.Handle;  // create the handle on the UI thread so other threads can post to it
        _settings = Settings.Load(_settingsPath);
        RefreshMonitors();

        _router = new Router(_settings, _dongles, new CursorHost(_ui), () => _clock.ElapsedMilliseconds);
        _router.StateChanged += () => Post(UpdateTray);
        _router.TypeClipboardRequested += () => Post(TypeClipboard);
        _dongles.Changed += () => Post(UpdateTray);
        _hooks = new InputHooks(_router);

        _tray.ContextMenuStrip = new ContextMenuStrip();
        _tray.ContextMenuStrip.Opening += (_, _) => BuildMenu();
        _tray.DoubleClick += (_, _) => ShowLayout();
        _tray.Visible = true;
        UpdateTray();

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionEnding += OnSessionEnding;

        RestartHomeAssistant();
        _tick = new System.Threading.Timer(_ => Tick(), null, 100, 100);
        _flushThread = new Thread(FlushLoop) { IsBackground = true, Name = "pointer-flush" };
        _flushThread.Start();

        if (!_settings.Layout.Slaves.Any()) ShowLayout();
    }

    private void Post(Action action)
    {
        if (!_exiting && _ui.IsHandleCreated) _ui.BeginInvoke(action);
    }

    // ------------------------------------------------------------ timers

    private bool WiggleWanted() => _settings.Wiggle switch
    {
        WiggleMode.On => true,
        WiggleMode.FollowHomeAssistant => _ha?.Occupied == true,
        _ => false,
    };

    private void Tick()
    {
        if (_exiting) return;
        _router.WiggleOn = WiggleWanted();
        _router.Tick();
    }

    /// <summary>Sends rate-limited pointer updates on time. Runs at 1 ms timer resolution only while a slave is active.</summary>
    private void FlushLoop()
    {
        bool fine = false;
        while (!_exiting)
        {
            bool active = _router.Active != null;
            if (active != fine)
            {
                if (active) timeBeginPeriod(1); else timeEndPeriod(1);
                fine = active;
            }
            if (active) { Thread.Sleep(2); _router.FlushPointer(); }
            else Thread.Sleep(50);
        }
        if (fine) timeEndPeriod(1);
    }

    // ------------------------------------------------------------ system events

    private void RefreshMonitors()
    {
        var all = WinScreen.AllScreens;
        _settings.Layout.SetMasters(all.Select((s, i) => new CoreScreen
        {
            Name = all.Length == 1 ? "Master" : s.Primary ? "Master (main)" : "Master " + (i + 1),
            IsMaster = true,
            X = s.Bounds.X, Y = s.Bounds.Y, Width = s.Bounds.Width, Height = s.Bounds.Height,
        }));
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Post(() =>
    {
        _router.SwitchToMaster();
        RefreshMonitors();
        _form?.Invalidate(true);
    });

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        // Going to sleep: give input back to the master and stop keeping the slaves awake.
        if (e.Mode == PowerModes.Suspend) _router.Shutdown();
    }

    private void OnSessionEnding(object? sender, SessionEndingEventArgs e) => _router.Shutdown();

    // ------------------------------------------------------------ settings

    private void ApplySettings()
    {
        _settings.Save(_settingsPath);
        RestartHomeAssistant();
        UpdateTray();
    }

    private void RestartHomeAssistant()
    {
        bool wanted = _settings.Wiggle == WiggleMode.FollowHomeAssistant && _settings.HomeAssistantUrl != "" &&
                      _settings.HomeAssistantToken != "" && _settings.HomeAssistantEntity != "";
        string config = wanted ? $"{_settings.HomeAssistantUrl}|{_settings.HomeAssistantToken}|{_settings.HomeAssistantEntity}" : "";
        if (config == _haConfig) return;
        _haConfig = config;
        _ha?.Dispose();
        _ha = null;
        if (!wanted) return;
        try
        {
            _ha = new HomeAssistantWatcher(_settings.HomeAssistantUrl, _settings.HomeAssistantToken, _settings.HomeAssistantEntity);
            _ha.Start();
        }
        catch (UriFormatException) { _ha = null; }
    }

    private void ShowLayout()
    {
        if (_form is { IsDisposed: false })
        {
            if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
            _form.Activate();
            return;
        }
        _router.SwitchToMaster();
        _form = new LayoutForm(_settings, _dongles, ApplySettings);
        _form.Show();
    }

    // ------------------------------------------------------------ tray

    private void BuildMenu()
    {
        var menu = _tray.ContextMenuStrip!;
        menu.Items.Clear();
        var active = _router.Active;
        menu.Items.Add(new ToolStripMenuItem(_dongles.MasterConnected ? "Master dongle connected" : "Master dongle not found") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Master", null, (_, _) => _router.SwitchToMaster()) { Checked = active == null });
        foreach (var s in _settings.Layout.Slaves)
        {
            bool up = _dongles.IsUp(s.SlaveId);
            int? rssi = _dongles.Rssi(s.SlaveId);
            string text = s.Name + (up ? rssi is int r ? $"  ({r} dBm)" : "" : "  (not reachable)");
            menu.Items.Add(new ToolStripMenuItem(text, null, (_, _) => _router.SwitchToSlave(s)) { Checked = active == s, Enabled = up });
        }
        menu.Items.Add(new ToolStripSeparator());
        var wiggle = new ToolStripMenuItem("Keep slaves awake");
        foreach (var (mode, label) in new[] { (WiggleMode.Off, "Off"), (WiggleMode.On, "On"), (WiggleMode.FollowHomeAssistant, "Follow Home Assistant") })
        {
            wiggle.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => { _settings.Wiggle = mode; ApplySettings(); })
                { Checked = _settings.Wiggle == mode });
        }
        if (_settings.Wiggle == WiggleMode.FollowHomeAssistant)
            wiggle.DropDownItems.Add(new ToolStripMenuItem("Home Assistant: " + (_ha?.Status ?? "not configured")) { Enabled = false });
        menu.Items.Add(wiggle);
        menu.Items.Add(new ToolStripMenuItem("Screens and settings…", null, (_, _) => ShowLayout()));
        menu.Items.Add(new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleAutostart()) { Checked = AutostartEnabled() });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Exit", null, (_, _) => ExitThread()));
    }

    private void UpdateTray()
    {
        var active = _router.Active;
        bool connected = _dongles.MasterConnected;
        string state = !connected ? "off" : active != null ? "remote" : "idle";
        _tray.Text = !connected ? "EdgeHop – no master dongle"
            : active != null ? $"EdgeHop – controlling {active.Name}"
            : "EdgeHop" + (_router.Locked ? " – pointer locked to this screen" : "");
        if (state == _iconState) return;
        _iconState = state;
        Color color = state switch { "off" => Color.Gray, "remote" => Color.FromArgb(46, 160, 90), _ => Color.FromArgb(60, 110, 200) };
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(color);
            g.FillRectangle(brush, 2, 6, 12, 20);
            g.FillRectangle(brush, 18, 6, 12, 20);
            using var pen = new Pen(Color.White, 3) { EndCap = System.Drawing.Drawing2D.LineCap.ArrowAnchor };
            g.DrawLine(pen, 7, 16, 26, 16);
        }
        IntPtr handle = bmp.GetHicon();
        var old = _tray.Icon;
        _tray.Icon = (Icon)Icon.FromHandle(handle).Clone();
        DestroyIcon(handle);
        old?.Dispose();
    }

    private static bool AutostartEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue("EdgeHop") != null;
    }

    private static void ToggleAutostart()
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (key.GetValue("EdgeHop") != null) key.DeleteValue("EdgeHop");
        else key.SetValue("EdgeHop", "\"" + Environment.ProcessPath + "\"");
    }

    // ------------------------------------------------------------ clipboard typing

    private void TypeClipboard()
    {
        var target = _router.Active;
        if (target == null || _router.Typing || !Clipboard.ContainsText()) return;
        string text = Clipboard.GetText().Replace("\r\n", "\n").Replace('\r', '\n');
        if (text.Length == 0) return;
        if (text.Length > MaxClipboardChars)
        {
            _tray.ShowBalloonTip(4000, "EdgeHop", $"The clipboard text is longer than {MaxClipboardChars} characters and was not typed.", ToolTipIcon.Warning);
            return;
        }
        if (text.Length > ConfirmClipboardChars)
        {
            // The question has to be answered on the master, so go there and come back.
            _router.SwitchToMaster();
            var answer = MessageBox.Show($"Type {text.Length} characters on \"{target.Name}\"?", "EdgeHop", MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
            if (answer != DialogResult.OK) return;
            _router.SwitchToSlave(target);
            if (_router.Active != target) return;
        }
        Task.Run(() => TypeText(target, text));
    }

    private void TypeText(CoreScreen target, string text)
    {
        // Wait for the hotkey's own modifiers to be let go, or every character would become a shortcut.
        for (int i = 0; i < 150 && _router.ModifiersHeld; i++) Thread.Sleep(20);
        if (_router.ModifiersHeld) return;

        int skipped = 0;
        _router.TypingCancelled = false;
        _router.Typing = true;
        try
        {
            foreach (char c in text)
            {
                if (_router.TypingCancelled || _router.Active != target) break;
                var strokes = TypingLayouts.Encode(target.KeyboardLayout, c);
                if (strokes == null) { skipped++; continue; }
                foreach (var stroke in strokes)
                {
                    if (!_router.SendStroke(stroke, true)) break;
                    Thread.Sleep(8);
                    _router.SendStroke(stroke, false);
                    Thread.Sleep(8);
                }
            }
        }
        finally
        {
            _router.Typing = false;
        }
        if (skipped > 0)
            Post(() => _tray.ShowBalloonTip(4000, "EdgeHop", $"{skipped} character(s) cannot be typed with the \"{target.KeyboardLayout}\" keyboard layout and were skipped.", ToolTipIcon.Info));
    }

    // ------------------------------------------------------------ shutdown

    protected override void ExitThreadCore()
    {
        _router.Shutdown();
        _exiting = true;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionEnding -= OnSessionEnding;
        _tick.Dispose();
        _hooks.Dispose();
        _ha?.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        Thread.Sleep(100);  // let the last commands reach the dongle
        _dongles.Dispose();
        base.ExitThreadCore();
    }
}
