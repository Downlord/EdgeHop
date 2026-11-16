using System.Text.Json.Serialization;

namespace EdgeHop.Core;

/// <summary>One screen in the arrangement: a monitor of the master PC or the single monitor of a slave.</summary>
public sealed class Screen
{
    public string Name { get; set; } = "";
    public bool IsMaster { get; set; }
    /// <summary>Dongle id of the slave (1-250). 0 for master monitors.</summary>
    public byte SlaveId { get; set; }
    /// <summary>MAC address of the paired dongle, for display only.</summary>
    public string Mac { get; set; } = "";

    /// <summary>Position in layout space. Layout space is the master's virtual desktop, in pixels.</summary>
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Native resolution in pixels.</summary>
    public int Width { get; set; } = 1920;
    public int Height { get; set; } = 1080;
    /// <summary>Layout units per native pixel. Lets a 4K slave sit next to a 1080p master edge to edge.</summary>
    public double Scale { get; set; } = 1.0;

    public string KeyboardLayout { get; set; } = "de";
    public bool Wiggle { get; set; } = true;

    [JsonIgnore] public double LayoutWidth => Width * Scale;
    [JsonIgnore] public double LayoutHeight => Height * Scale;
    [JsonIgnore] public double Right => X + LayoutWidth;
    [JsonIgnore] public double Bottom => Y + LayoutHeight;

    public bool Contains(double lx, double ly) => lx >= X && lx < Right && ly >= Y && ly < Bottom;

    /// <summary>Layout point to native pixel position, clamped onto the screen.</summary>
    public (double x, double y) ToNative(double lx, double ly) =>
        (Math.Clamp((lx - X) / Scale, 0, Width - 1), Math.Clamp((ly - Y) / Scale, 0, Height - 1));

    public (double x, double y) ToLayout(double nx, double ny) => (X + nx * Scale, Y + ny * Scale);
}

public sealed class Layout
{
    public List<Screen> Screens { get; set; } = new();

    [JsonIgnore] public IEnumerable<Screen> Masters => Screens.Where(s => s.IsMaster);
    [JsonIgnore] public IEnumerable<Screen> Slaves => Screens.Where(s => !s.IsMaster);

    public Screen? SlaveById(byte id) => Screens.FirstOrDefault(s => !s.IsMaster && s.SlaveId == id);

    public Screen? MasterAt(double lx, double ly) => Masters.FirstOrDefault(s => s.Contains(lx, ly));

    /// <summary>The master monitor closest to a layout point.</summary>
    public Screen? NearestMaster(double lx, double ly)
    {
        Screen? best = null;
        double bestDist = double.MaxValue;
        foreach (var s in Masters)
        {
            double dx = lx < s.X ? s.X - lx : lx >= s.Right ? lx - s.Right + 1 : 0;
            double dy = ly < s.Y ? s.Y - ly : ly >= s.Bottom ? ly - s.Bottom + 1 : 0;
            double d = dx * dx + dy * dy;
            if (d < bestDist) { bestDist = d; best = s; }
        }
        return best;
    }

    /// <summary>
    /// The pointer on <paramref name="from"/> tried to move to a layout point outside of it.
    /// Returns the screen it lands on, or null when nothing accepted by <paramref name="accept"/> lies beyond that edge.
    /// </summary>
    public Screen? Cross(Screen from, double lx, double ly, Func<Screen, bool> accept)
    {
        // Probe just beyond the edge that was crossed, so only direct neighbours count.
        double px = Math.Clamp(lx, from.X - 1, from.Right);
        double py = Math.Clamp(ly, from.Y - 1, from.Bottom);
        foreach (var s in Screens)
        {
            if (s != from && accept(s) && s.Contains(px, py)) return s;
        }
        return null;
    }

    /// <summary>Replaces the master monitors with the ones Windows currently reports; slaves are kept.</summary>
    public void SetMasters(IEnumerable<Screen> monitors)
    {
        Screens.RemoveAll(s => s.IsMaster);
        Screens.InsertRange(0, monitors);
    }
}
