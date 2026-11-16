using System.Globalization;

namespace EdgeHop.Core;

/// <summary>The master dongle as the router sees it.</summary>
public interface IDongle
{
    /// <summary>Sends one input command line (see firmware/README.md).</summary>
    void Send(string line);
    bool IsUp(byte slaveId);
}

/// <summary>What the router needs from the master PC's desktop.</summary>
public interface IHost
{
    /// <summary>Hides the master cursor and moves it to a fixed spot. Returns that spot.</summary>
    (int x, int y) ParkCursor();
    /// <summary>Shows the master cursor again at the given position.</summary>
    void RestoreCursor(int x, int y);
}

/// <summary>
/// Decides which screen keyboard and mouse input belongs to, and forwards it to the active slave.
/// The input methods return true when the event must be hidden from the master PC.
/// </summary>
public sealed class Router
{
    private const int PointerIntervalMs = 4;      // at most 250 pointer packets per second
    private const int IdleIntervalMs = 1000;     // heartbeat to slaves that are not active

    private readonly object _sync = new();
    private readonly Settings _settings;
    private readonly IDongle _dongle;
    private readonly IHost _host;
    private readonly Func<long> _clock;

    private Screen? _active;                      // null = master
    private double _vx, _vy;                      // virtual cursor on the active slave, native pixels
    private (int x, int y) _park;
    private (int x, int y) _lastMaster;
    private byte _buttons, _masterButtons;
    private int _wheelAcc, _panAcc;
    private bool _pointerDirty;
    private long _lastPointerSend, _lastIdleSend = long.MinValue / 2;

    private byte _physMods;                       // modifiers physically held, whichever screen is active
    private byte _remoteMods;
    private readonly List<byte> _remoteKeys = new();
    private ushort _remoteConsumer;
    private string _lastKeyboardLine = "";
    private readonly HashSet<int> _localDown = new();   // keys that went down while the master was active
    private readonly HashSet<int> _swallowed = new();   // hotkey keys whose release must be hidden too
    private bool _wiggleOn;
    private readonly Dictionary<Screen, (double x, double y)> _lastPos = new();

    public Router(Settings settings, IDongle dongle, IHost host, Func<long> clockMs)
    {
        _settings = settings;
        _dongle = dongle;
        _host = host;
        _clock = clockMs;
    }

    /// <summary>Raised when the active screen or the lock state changed.</summary>
    public event Action? StateChanged;
    /// <summary>Raised when the "type clipboard" hotkey was pressed while a slave is active.</summary>
    public event Action? TypeClipboardRequested;

    public Screen? Active { get { lock (_sync) return _active; } }
    public bool Locked { get; private set; }

    private Layout Layout => _settings.Layout;
    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------ mouse

    public bool MouseMove(int x, int y)
    {
        lock (_sync)
        {
            if (_active == null)
            {
                if (Layout.MasterAt(x, y) != null) { _lastMaster = (x, y); return false; }
                if (Locked || _masterButtons != 0) return false;
                var from = Layout.MasterAt(_lastMaster.x, _lastMaster.y) ?? Layout.NearestMaster(x, y);
                if (from == null) return false;
                var target = Layout.Cross(from, x, y, s => !s.IsMaster && _dongle.IsUp(s.SlaveId));
                if (target == null) return false;
                var (nx, ny) = target.ToNative(Math.Clamp(x, from.X - 1, from.Right), Math.Clamp(y, from.Y - 1, from.Bottom));
                Enter(target, nx, ny);
                return true;
            }

            int dx = x - _park.x, dy = y - _park.y;
            if (dx != 0 || dy != 0) MoveRemote(dx * _settings.PointerSpeed, dy * _settings.PointerSpeed);
            return true;
        }
    }

    private void MoveRemote(double dx, double dy)
    {
        var s = _active!;
        double nx = _vx + dx, ny = _vy + dy;
        bool inside = nx >= 0 && nx < s.Width && ny >= 0 && ny < s.Height;
        if (!inside && !Locked && _buttons == 0)
        {
            var (lx, ly) = s.ToLayout(nx, ny);
            var target = Layout.Cross(s, lx, ly, t => t.IsMaster || _dongle.IsUp(t.SlaveId));
            if (target != null)
            {
                double px = Math.Clamp(lx, s.X - 1, s.Right), py = Math.Clamp(ly, s.Y - 1, s.Bottom);
                var (ex, ey) = target.ToNative(px, py);
                if (target.IsMaster)
                {
                    Leave();
                    var (mx, my) = target.ToLayout(ex, ey);
                    _lastMaster = ((int)Math.Round(mx), (int)Math.Round(my));
                    _host.RestoreCursor(_lastMaster.x, _lastMaster.y);
                    StateChanged?.Invoke();
                }
                else
                {
                    Enter(target, ex, ey);
                }
                return;
            }
        }
        _vx = Math.Clamp(nx, 0, s.Width - 1);
        _vy = Math.Clamp(ny, 0, s.Height - 1);
        _pointerDirty = true;
        if (_clock() - _lastPointerSend >= PointerIntervalMs) SendPointer();
    }

    /// <param name="button">0 left, 1 right, 2 middle, 3 back, 4 forward</param>
    public bool MouseButton(int button, bool down)
    {
        byte bit = (byte)(1 << button);
        lock (_sync)
        {
            if (_active == null)
            {
                _masterButtons = down ? (byte)(_masterButtons | bit) : (byte)(_masterButtons & ~bit);
                return false;
            }
            // A button pressed on the master before a hotkey switch is released on the master.
            if (!down && (_masterButtons & bit) != 0) { _masterButtons &= (byte)~bit; return false; }
            _buttons = down ? (byte)(_buttons | bit) : (byte)(_buttons & ~bit);
            SendPointer();
            return true;
        }
    }

    /// <param name="delta">Windows wheel delta, 120 per notch</param>
    public bool Wheel(int delta, bool horizontal)
    {
        lock (_sync)
        {
            if (_active == null) return false;
            if (horizontal) _panAcc += delta; else _wheelAcc += delta;
            if (Math.Abs(_wheelAcc) >= 120 || Math.Abs(_panAcc) >= 120) SendPointer();
            return true;
        }
    }

    /// <summary>Sends a pointer update that was held back by the rate limit. Call every few milliseconds.</summary>
    public void FlushPointer()
    {
        lock (_sync)
        {
            if (_active != null && _pointerDirty && _clock() - _lastPointerSend >= PointerIntervalMs) SendPointer();
        }
    }

    private void SendPointer()
    {
        var s = _active!;
        int x = (int)Math.Round(_vx * 32767 / Math.Max(1, s.Width - 1));
        int y = (int)Math.Round(_vy * 32767 / Math.Max(1, s.Height - 1));
        int wheel = Math.Clamp(_wheelAcc / 120, -127, 127), pan = Math.Clamp(_panAcc / 120, -127, 127);
        _wheelAcc -= wheel * 120;
        _panAcc -= pan * 120;
        _dongle.Send(Inv($"M {s.SlaveId} {x} {y} {_buttons:X2} {wheel} {pan}"));
        _pointerDirty = false;
        _lastPointerSend = _clock();
    }

    // ------------------------------------------------------------ keyboard

    /// <param name="scanCode">scan code as reported by the low-level keyboard hook</param>
    public bool Key(int scanCode, bool extended, int virtualKey, bool down)
    {
        Action? after = null;
        bool swallow;
        lock (_sync) swallow = KeyLocked(scanCode, extended, virtualKey, down, ref after);
        after?.Invoke();
        return swallow;
    }

    private bool KeyLocked(int scanCode, bool extended, int virtualKey, bool down, ref Action? after)
    {
        // Windows adds a fake left Ctrl in front of AltGr. The slave must not see it.
        if (scanCode == 0x21D) return _active != null;

        byte usage = KeyMap.ToUsage(scanCode, extended, virtualKey);
        ushort consumer = KeyMap.ToConsumer(virtualKey);
        int keyId = usage != 0 ? usage : 0x1000 | virtualKey;
        byte modBit = KeyMap.ModifierBit(usage);
        if (modBit != 0) _physMods = down ? (byte)(_physMods | modBit) : (byte)(_physMods & ~modBit);

        if (down)
        {
            if (_swallowed.Contains(keyId)) return true;  // auto-repeat of a hotkey
            if (modBit == 0 && usage != 0 && TryHotkey(usage, ref after)) { _swallowed.Add(keyId); return true; }
        }
        else if (_swallowed.Remove(keyId)) return true;

        if (_active == null)
        {
            if (down) _localDown.Add(keyId); else _localDown.Remove(keyId);
            return false;
        }

        // While text is being typed for the user, real keys would garble it. Escape cancels.
        if (Typing)
        {
            if (down && usage == 0x29) TypingCancelled = true;
            return true;
        }

        // Keys held since before the switch belong to the master: hide their repeats, pass their release.
        if (_localDown.Contains(keyId))
        {
            if (down) return true;
            _localDown.Remove(keyId);
            return false;
        }

        if (consumer != 0)
        {
            ushort value = down ? consumer : (ushort)0;
            if (value != _remoteConsumer && (down || _remoteConsumer == consumer))
            {
                _remoteConsumer = value;
                _dongle.Send(Inv($"C {_active.SlaveId} {value:X}"));
            }
            return true;
        }
        if (usage == 0) return true;

        if (modBit != 0) _remoteMods = down ? (byte)(_remoteMods | modBit) : (byte)(_remoteMods & ~modBit);
        else if (!down) _remoteKeys.Remove(usage);
        else if (!_remoteKeys.Contains(usage) && _remoteKeys.Count < 6) _remoteKeys.Add(usage);
        SendKeyboard();
        return true;
    }

    private void SendKeyboard()
    {
        string line = Inv($"K {_active!.SlaveId} {_remoteMods:X2}") + string.Concat(_remoteKeys.Select(k => Inv($" {k:X2}")));
        if (line == _lastKeyboardLine) return;  // auto-repeat: the slave repeats on its own
        _lastKeyboardLine = line;
        _dongle.Send(line);
    }

    private bool TryHotkey(byte usage, ref Action? after)
    {
        if (_settings.BackToMaster.Matches(_physMods, usage)) { SwitchToMasterLocked(); return true; }
        if (_settings.ToggleLock.Matches(_physMods, usage))
        {
            Locked = !Locked;
            after = StateChanged;
            return true;
        }
        if (_active != null && _settings.TypeClipboard.Matches(_physMods, usage)) { after = TypeClipboardRequested; return true; }
        if (_active != null && _settings.SendCtrlAltDel.Matches(_physMods, usage))
        {
            _dongle.Send(Inv($"K {_active.SlaveId} 05 4C"));
            _lastKeyboardLine = "";
            SendKeyboard();
            return true;
        }
        // Jump: same modifiers as JumpModifiers, digit keys 1-9 (usages 0x1E-0x26).
        if (usage is >= 0x1E and <= 0x26 && new Hotkey
            { Ctrl = _settings.JumpModifiers.Ctrl, Alt = _settings.JumpModifiers.Alt, Shift = _settings.JumpModifiers.Shift,
              Win = _settings.JumpModifiers.Win, Usage = usage }.Matches(_physMods, usage))
        {
            int n = usage - 0x1E;  // 0 = master, 1.. = slaves in layout order
            if (n == 0) { SwitchToMasterLocked(); return true; }
            var slave = Layout.Slaves.ElementAtOrDefault(n - 1);
            if (slave == null) return false;
            SwitchToSlaveLocked(slave);
            return true;
        }
        return false;
    }

    // ------------------------------------------------------------ switching

    public void SwitchToMaster() { lock (_sync) SwitchToMasterLocked(); }

    public void SwitchToSlave(Screen slave) { lock (_sync) SwitchToSlaveLocked(slave); }

    private void SwitchToMasterLocked()
    {
        if (_active == null) return;
        Leave();
        _host.RestoreCursor(_lastMaster.x, _lastMaster.y);
        StateChanged?.Invoke();
    }

    private void SwitchToSlaveLocked(Screen slave)
    {
        if (slave == _active || slave.IsMaster || !_dongle.IsUp(slave.SlaveId)) return;
        var pos = _lastPos.TryGetValue(slave, out var p) ? p : (slave.Width / 2.0, slave.Height / 2.0);
        Enter(slave, pos.Item1, pos.Item2);
    }

    private void Enter(Screen slave, double nx, double ny)
    {
        if (_active != null) Leave();
        else _park = _host.ParkCursor();
        _active = slave;
        _vx = Math.Clamp(nx, 0, slave.Width - 1);
        _vy = Math.Clamp(ny, 0, slave.Height - 1);
        _buttons = 0;
        _wheelAcc = _panAcc = 0;
        _remoteMods = 0;
        _remoteKeys.Clear();
        _remoteConsumer = 0;
        _lastKeyboardLine = "";
        SendPointer();
        SendHeartbeat(slave, true);
        StateChanged?.Invoke();
    }

    /// <summary>Releases everything on the active slave and makes the master active. The caller restores the cursor.</summary>
    private void Leave()
    {
        var s = _active!;
        _lastPos[s] = (_vx, _vy);
        _dongle.Send(Inv($"R {s.SlaveId}"));
        SendHeartbeat(s, false);
        _active = null;
        _buttons = 0;
        _pointerDirty = false;
    }

    // ------------------------------------------------------------ timers

    /// <summary>Keep-awake wiggle for the slaves. Turning it off tells them right away.</summary>
    public bool WiggleOn
    {
        get { lock (_sync) return _wiggleOn; }
        set
        {
            lock (_sync)
            {
                if (_wiggleOn == value) return;
                _wiggleOn = value;
                _lastIdleSend = _clock();
                foreach (var s in Layout.Slaves) SendHeartbeat(s, s == _active);
            }
        }
    }

    private void SendHeartbeat(Screen slave, bool active)
    {
        int flags = (active ? 1 : 0) | (_wiggleOn && slave.Wiggle ? 2 : 0);
        _dongle.Send(Inv($"H {slave.SlaveId} {flags:X}"));
    }

    /// <summary>Call every 100 ms: heartbeats for the active and the idle slaves, and fallback when a link drops.</summary>
    public void Tick()
    {
        lock (_sync)
        {
            if (_active != null)
            {
                if (_dongle.IsUp(_active.SlaveId)) SendHeartbeat(_active, true);
                else SwitchToMasterLocked();
            }
            // Idle slaves get a slow heartbeat: it renews the wiggle grant, reports signal strength,
            // and notices a replugged dongle before the pointer is sent there.
            if (_clock() - _lastIdleSend >= IdleIntervalMs)
            {
                _lastIdleSend = _clock();
                foreach (var s in Layout.Slaves)
                    if (s != _active) SendHeartbeat(s, false);
            }
        }
    }

    /// <summary>Stops everything, for example before the master PC goes to sleep.</summary>
    public void Shutdown()
    {
        lock (_sync)
        {
            SwitchToMasterLocked();
            _wiggleOn = false;
            foreach (var s in Layout.Slaves) SendHeartbeat(s, false);
        }
    }

    // ------------------------------------------------------------ typing

    public bool ModifiersHeld { get { lock (_sync) return _physMods != 0; } }
    /// <summary>Set while clipboard text is being typed on a slave.</summary>
    public volatile bool Typing;
    public volatile bool TypingCancelled;

    /// <summary>Presses and releases one key on the active slave. Returns false if no slave is active.</summary>
    public bool SendStroke(Stroke stroke, bool press)
    {
        lock (_sync)
        {
            if (_active == null) return false;
            _dongle.Send(press ? Inv($"K {_active.SlaveId} {stroke.Mod:X2} {stroke.Usage:X2}") : Inv($"K {_active.SlaveId} 00"));
            _lastKeyboardLine = "";
            return true;
        }
    }
}
