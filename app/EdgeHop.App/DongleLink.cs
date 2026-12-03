using System.Collections.Concurrent;
using System.IO.Ports;
using System.Security.Cryptography;
using EdgeHop.Core;
using Microsoft.Win32;

namespace EdgeHop.App;

/// <summary>One dongle in USB serial mode.</summary>
public sealed class DonglePort : IDisposable
{
    private readonly SerialPort _port;
    private readonly BlockingCollection<string> _replies = new();
    private readonly BlockingCollection<string> _outbox = new(4096);
    private readonly object _commandLock = new();
    private volatile bool _closed;

    public string PortName { get; }
    public event Action<string>? Event;   // lines starting with '!'
    public event Action? Lost;

    public DonglePort(string portName)
    {
        PortName = portName;
        _port = new SerialPort(portName, 115200) { DtrEnable = true, NewLine = "\n", ReadTimeout = -1, WriteTimeout = 500 };
        _port.Open();
        _port.DiscardInBuffer();
        new Thread(ReadLoop) { IsBackground = true, Name = "dongle-read" }.Start();
        new Thread(WriteLoop) { IsBackground = true, Name = "dongle-write" }.Start();
    }

    private void ReadLoop()
    {
        try
        {
            while (!_closed)
            {
                string line = _port.ReadLine().Trim();
                if (line.Length == 0) continue;
                if (line[0] == '!') Event?.Invoke(line);
                else _replies.Add(line);
            }
        }
        catch (Exception) { }
        Fail();
    }

    private void WriteLoop()
    {
        try
        {
            foreach (string line in _outbox.GetConsumingEnumerable()) _port.Write(line + "\n");
        }
        catch (Exception) { }
        Fail();
    }

    private void Fail()
    {
        if (_closed) return;
        _closed = true;
        Lost?.Invoke();
    }

    /// <summary>Queues an input command. Never blocks; drops the line if the dongle is not keeping up.</summary>
    public void Send(string line)
    {
        if (!_closed) _outbox.TryAdd(line);
    }

    /// <summary>Sends an admin command and returns its reply lines, the last one starting with OK or ERR.</summary>
    public List<string> Command(string line, int timeoutMs = 2000)
    {
        lock (_commandLock)
        {
            while (_replies.TryTake(out _)) { }
            Send(line);
            var result = new List<string>();
            var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (true)
            {
                int left = (int)(deadline - DateTime.UtcNow).TotalMilliseconds;
                if (left <= 0 || !_replies.TryTake(out var reply, left)) throw new TimeoutException($"The dongle on {PortName} did not answer.");
                result.Add(reply);
                if (reply.StartsWith("OK") || reply.StartsWith("ERR")) return result;
            }
        }
    }

    public void CommandOk(string line)
    {
        string last = Command(line)[^1];
        if (!last.StartsWith("OK")) throw new InvalidOperationException($"The dongle on {PortName} answered: {last}");
    }

    /// <summary>The fields of the ID reply: mac, role, channel, id, fw.</summary>
    public Dictionary<string, string> Identify()
    {
        string reply = Command("ID", 1000)[^1];
        return reply.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(2)
            .Select(kv => kv.Split('=', 2)).Where(kv => kv.Length == 2).ToDictionary(kv => kv[0], kv => kv[1]);
    }

    public void Dispose()
    {
        _closed = true;
        _outbox.CompleteAdding();
        try { _port.Close(); } catch (Exception) { }
    }
}

/// <summary>Finds the master dongle, keeps the connection alive and tracks which slaves are reachable.</summary>
public sealed class DongleManager : IDongle, IDisposable
{
    // The first two must match USB_VID / USB_PID_CDC in firmware/src/usb_dev.c. Windows registers the CDC
    // port under the MI_00 interface key when it enumerates the device as composite, and under the plain
    // key otherwise. The last is the built-in serial port of chips without a USB device controller
    // (ESP32-C6 master dongles). Other Espressif boards show up under it too, so every candidate is
    // asked for its ID before it is used.
    private static readonly string[] UsbIds = { @"VID_1209&PID_0001&MI_00", @"VID_1209&PID_0001", @"VID_303A&PID_1001&MI_00" };

    private readonly object _sync = new();
    private readonly HashSet<byte> _up = new();
    private readonly Dictionary<byte, int> _rssi = new();
    private readonly System.Threading.Timer _scanTimer;
    private DonglePort? _master;
    private bool _scanning;

    public event Action? Changed;  // connection or link state changed

    public DongleManager()
    {
        _scanTimer = new System.Threading.Timer(_ => Scan(), null, 0, 2000);
    }

    public bool MasterConnected { get { lock (_sync) return _master != null; } }
    public string MasterMac { get; private set; } = "";
    public int MasterChannel { get; private set; }

    public bool IsUp(byte slaveId) { lock (_sync) return _master != null && _up.Contains(slaveId); }
    public int? Rssi(byte slaveId) { lock (_sync) return _rssi.TryGetValue(slaveId, out int r) ? r : null; }

    public void Send(string line)
    {
        DonglePort? m;
        lock (_sync) m = _master;
        m?.Send(line);
    }

    /// <summary>Serial ports that belong to plugged-in EdgeHop dongles.</summary>
    private static List<string> CandidatePorts()
    {
        var present = new HashSet<string>(SerialPort.GetPortNames(), StringComparer.OrdinalIgnoreCase);
        var found = new List<string>();
        foreach (string usbId in UsbIds)
        {
            using var usb = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\USB\" + usbId);
            if (usb == null) continue;
            foreach (string instance in usb.GetSubKeyNames())
            {
                using var p = usb.OpenSubKey(instance + @"\Device Parameters");
                if (p?.GetValue("PortName") is string name && present.Contains(name)) found.Add(name);
            }
        }
        return found;
    }

    private void Scan()
    {
        lock (_sync)
        {
            if (_master != null || _scanning) return;
            _scanning = true;
        }
        try
        {
            foreach (string name in CandidatePorts())
            {
                DonglePort? port = null;
                try
                {
                    port = new DonglePort(name);
                    var id = port.Identify();
                    if (id.GetValueOrDefault("role") != "master") { port.Dispose(); continue; }
                    Adopt(port, id);
                    return;
                }
                catch (Exception)
                {
                    port?.Dispose();
                }
            }
        }
        finally
        {
            lock (_sync) _scanning = false;
        }
    }

    private void Adopt(DonglePort port, Dictionary<string, string> id)
    {
        port.Event += OnEvent;
        port.Lost += () => OnLost(port);
        var up = new List<byte>();
        foreach (string line in port.Command("PEER LIST"))
        {
            string[] f = line.Split(' ');
            if (f.Length == 4 && f[0] == "PEER" && f[3] == "UP" && byte.TryParse(f[1], out byte pid)) up.Add(pid);
        }
        lock (_sync)
        {
            _master = port;
            MasterMac = id.GetValueOrDefault("mac", "");
            MasterChannel = int.TryParse(id.GetValueOrDefault("channel"), out int ch) ? ch : 0;
            _up.Clear();
            foreach (byte b in up) _up.Add(b);
        }
        Changed?.Invoke();
    }

    private void OnLost(DonglePort port)
    {
        lock (_sync)
        {
            if (_master != port) return;
            _master = null;
            _up.Clear();
            _rssi.Clear();
        }
        port.Dispose();
        Changed?.Invoke();
    }

    private void OnEvent(string line)
    {
        // "!L <id> UP|DOWN"  and  "!S <id> <rssi> <leds> <flags>"
        string[] f = line.Split(' ');
        if (f.Length < 3 || !byte.TryParse(f[1], out byte id)) return;
        if (f[0] == "!L")
        {
            lock (_sync)
            {
                if (f[2] == "UP") _up.Add(id);
                else { _up.Remove(id); _rssi.Remove(id); }
            }
            Changed?.Invoke();
        }
        else if (f[0] == "!S" && int.TryParse(f[2], out int rssi))
        {
            lock (_sync) _rssi[id] = rssi;
        }
    }

    /// <summary>Opens the plugged-in dongles that are not the master (new ones, or slaves in pairing mode).</summary>
    private List<(DonglePort port, Dictionary<string, string> id)> OpenOthers()
    {
        var list = new List<(DonglePort, Dictionary<string, string>)>();
        string? masterPort;
        lock (_sync) masterPort = _master?.PortName;
        foreach (string name in CandidatePorts())
        {
            if (string.Equals(name, masterPort, StringComparison.OrdinalIgnoreCase)) continue;
            DonglePort? port = null;
            try
            {
                port = new DonglePort(name);
                list.Add((port, port.Identify()));
            }
            catch (Exception)
            {
                port?.Dispose();
            }
        }
        return list;
    }

    /// <summary>Keeps the background scan away from the ports while a setup step uses them.</summary>
    private void PauseScan()
    {
        while (true)
        {
            lock (_sync)
            {
                if (!_scanning) { _scanning = true; return; }
            }
            Thread.Sleep(50);
        }
    }

    private void ResumeScan() { lock (_sync) _scanning = false; }

    private (DonglePort port, Dictionary<string, string> id) SingleOther(string what)
    {
        var others = OpenOthers();
        if (others.Count == 1) return others[0];
        foreach (var o in others) o.port.Dispose();
        throw new InvalidOperationException(others.Count == 0
            ? $"No dongle to {what} was found. Plug it in by its USB port. A dongle that is already a slave must first be put into pairing mode: hold its BOOT button for 3 seconds."
            : $"More than one dongle to {what} is plugged in. Leave only one connected.");
    }

    /// <summary>Turns the single plugged-in unconfigured dongle into the master.</summary>
    public void SetupMaster(int channel)
    {
        if (MasterConnected) throw new InvalidOperationException("A master dongle is already connected.");
        PauseScan();
        try
        {
            var (port, _) = SingleOther("set up as master");
            using (port)
            {
                port.CommandOk($"ROLE MASTER {channel}");
                port.Command("REBOOT");
            }
        }
        finally { ResumeScan(); }
    }

    /// <summary>Pairs the single plugged-in non-master dongle as a slave. Returns its MAC address.</summary>
    public string PairSlave(byte id)
    {
        DonglePort? master;
        lock (_sync) master = _master;
        if (master == null) throw new InvalidOperationException("Connect the master dongle first.");
        var (port, info) = SingleOther("pair");
        using (port)
        {
            if (info.GetValueOrDefault("hid") == "0")
                throw new InvalidOperationException("This dongle's chip cannot act as a USB keyboard and mouse, so it can only be a master. A slave needs an ESP32-S3 board.");
            string mac = info.GetValueOrDefault("mac") ?? throw new InvalidOperationException("The dongle did not report its address.");
            string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            master.CommandOk($"PEER ADD {id} {mac} {key}");
            port.CommandOk($"PROV SLAVE {MasterMac} {key} {MasterChannel} {id}");
            port.Command("REBOOT");
            return mac;
        }
    }

    public void RemoveSlave(byte id)
    {
        DonglePort? master;
        lock (_sync) master = _master;
        master?.Command($"PEER DEL {id}");
    }

    public void Dispose()
    {
        _scanTimer.Dispose();
        lock (_sync) { _master?.Dispose(); _master = null; }
    }
}
