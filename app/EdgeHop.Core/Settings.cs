using System.Text.Json;
using System.Text.Json.Serialization;

namespace EdgeHop.Core;

public sealed class Hotkey
{
    public bool Ctrl { get; set; }
    public bool Alt { get; set; }
    public bool Shift { get; set; }
    public bool Win { get; set; }
    /// <summary>HID keyboard usage of the key. 0 disables the hotkey.</summary>
    public byte Usage { get; set; }

    public Hotkey() { }
    public Hotkey(bool ctrl, bool alt, byte usage) { Ctrl = ctrl; Alt = alt; Usage = usage; }

    public bool Matches(byte mods, byte usage) =>
        Usage != 0 && usage == Usage &&
        Ctrl == ((mods & (KeyMap.ModLCtrl | KeyMap.ModRCtrl)) != 0) &&
        Alt == ((mods & (KeyMap.ModLAlt | KeyMap.ModRAlt)) != 0) &&
        Shift == ((mods & (KeyMap.ModLShift | KeyMap.ModRShift)) != 0) &&
        Win == ((mods & (KeyMap.ModLWin | KeyMap.ModRWin)) != 0);
}

public enum WiggleMode { Off, On, FollowHomeAssistant }

public sealed class Settings
{
    public Layout Layout { get; set; } = new();
    /// <summary>WiFi channel (1-13) used when the master dongle is set up.</summary>
    public int Channel { get; set; } = 6;
    /// <summary>Multiplier for pointer movement on slaves.</summary>
    public double PointerSpeed { get; set; } = 1.0;

    /// <summary>Jump to screen n: this hotkey's modifiers plus the digits 1-9 (1 = master).</summary>
    public Hotkey JumpModifiers { get; set; } = new(true, true, 0x1E);
    public Hotkey BackToMaster { get; set; } = new(true, true, 0x4A);      // Ctrl+Alt+Home
    public Hotkey ToggleLock { get; set; } = new(false, false, 0x47);      // Scroll Lock
    public Hotkey TypeClipboard { get; set; } = new(true, true, 0x19);     // Ctrl+Alt+V
    public Hotkey SendCtrlAltDel { get; set; } = new(true, true, 0x4D);    // Ctrl+Alt+End

    public WiggleMode Wiggle { get; set; } = WiggleMode.Off;
    public string HomeAssistantUrl { get; set; } = "";
    public string HomeAssistantToken { get; set; } = "";
    public string HomeAssistantEntity { get; set; } = "";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "EdgeHop", "settings.json");

    public static Settings Load(string path)
    {
        try
        {
            if (File.Exists(path)) return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings();
        }
        catch (JsonException) { }
        catch (IOException) { }
        return new Settings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}
