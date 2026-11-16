namespace EdgeHop.Core;

/// <summary>Translation from what Windows reports for a key to USB HID usages.</summary>
public static class KeyMap
{
    public const byte ModLCtrl = 0x01, ModLShift = 0x02, ModLAlt = 0x04, ModLWin = 0x08;
    public const byte ModRCtrl = 0x10, ModRShift = 0x20, ModRAlt = 0x40, ModRWin = 0x80;

    // PS/2 set 1 scan code -> HID keyboard usage. Physical keys, so independent of the keyboard language.
    private static readonly Dictionary<int, byte> Plain = new()
    {
        [0x01] = 0x29, [0x02] = 0x1E, [0x03] = 0x1F, [0x04] = 0x20, [0x05] = 0x21, [0x06] = 0x22, [0x07] = 0x23,
        [0x08] = 0x24, [0x09] = 0x25, [0x0A] = 0x26, [0x0B] = 0x27, [0x0C] = 0x2D, [0x0D] = 0x2E, [0x0E] = 0x2A,
        [0x0F] = 0x2B, [0x10] = 0x14, [0x11] = 0x1A, [0x12] = 0x08, [0x13] = 0x15, [0x14] = 0x17, [0x15] = 0x1C,
        [0x16] = 0x18, [0x17] = 0x0C, [0x18] = 0x12, [0x19] = 0x13, [0x1A] = 0x2F, [0x1B] = 0x30, [0x1C] = 0x28,
        [0x1D] = 0xE0, [0x1E] = 0x04, [0x1F] = 0x16, [0x20] = 0x07, [0x21] = 0x09, [0x22] = 0x0A, [0x23] = 0x0B,
        [0x24] = 0x0D, [0x25] = 0x0E, [0x26] = 0x0F, [0x27] = 0x33, [0x28] = 0x34, [0x29] = 0x35, [0x2A] = 0xE1,
        [0x2B] = 0x31, [0x2C] = 0x1D, [0x2D] = 0x1B, [0x2E] = 0x06, [0x2F] = 0x19, [0x30] = 0x05, [0x31] = 0x11,
        [0x32] = 0x10, [0x33] = 0x36, [0x34] = 0x37, [0x35] = 0x38, [0x36] = 0xE5, [0x37] = 0x55, [0x38] = 0xE2,
        [0x39] = 0x2C, [0x3A] = 0x39, [0x3B] = 0x3A, [0x3C] = 0x3B, [0x3D] = 0x3C, [0x3E] = 0x3D, [0x3F] = 0x3E,
        [0x40] = 0x3F, [0x41] = 0x40, [0x42] = 0x41, [0x43] = 0x42, [0x44] = 0x43, [0x45] = 0x53, [0x46] = 0x47,
        [0x47] = 0x5F, [0x48] = 0x60, [0x49] = 0x61, [0x4A] = 0x56, [0x4B] = 0x5C, [0x4C] = 0x5D, [0x4D] = 0x5E,
        [0x4E] = 0x57, [0x4F] = 0x59, [0x50] = 0x5A, [0x51] = 0x5B, [0x52] = 0x62, [0x53] = 0x63, [0x54] = 0x46,
        [0x56] = 0x64, [0x57] = 0x44, [0x58] = 0x45,
    };

    // Scan codes with the "extended" flag.
    private static readonly Dictionary<int, byte> Extended = new()
    {
        [0x1C] = 0x58, [0x1D] = 0xE4, [0x35] = 0x54, [0x36] = 0xE5, [0x37] = 0x46, [0x38] = 0xE6, [0x45] = 0x53,
        [0x47] = 0x4A, [0x48] = 0x52, [0x49] = 0x4B, [0x4B] = 0x50, [0x4D] = 0x4F, [0x4F] = 0x4D, [0x50] = 0x51,
        [0x51] = 0x4E, [0x52] = 0x49, [0x53] = 0x4C, [0x5B] = 0xE3, [0x5C] = 0xE7, [0x5D] = 0x65,
    };

    // Windows virtual key -> HID consumer usage (media and browser keys).
    private static readonly Dictionary<int, ushort> ConsumerKeys = new()
    {
        [0xAD] = 0x00E2, [0xAE] = 0x00EA, [0xAF] = 0x00E9, [0xB0] = 0x00B5, [0xB1] = 0x00B6, [0xB2] = 0x00B7,
        [0xB3] = 0x00CD, [0xA6] = 0x0224, [0xA7] = 0x0225, [0xA8] = 0x0227, [0xAC] = 0x0223, [0xB4] = 0x018A,
        [0xB7] = 0x0192,
    };

    /// <summary>HID keyboard usage for a key event, or 0 if the key is unknown.</summary>
    public static byte ToUsage(int scanCode, bool extended, int virtualKey)
    {
        // Pause and Num Lock share a scan code; the virtual key tells them apart.
        if (virtualKey == 0x13) return 0x48;
        if (virtualKey == 0x90) return 0x53;
        return (extended ? Extended : Plain).TryGetValue(scanCode & 0xFF, out var u) ? u : (byte)0;
    }

    /// <summary>HID consumer usage for a media key, or 0 if it is not one.</summary>
    public static ushort ToConsumer(int virtualKey) => ConsumerKeys.TryGetValue(virtualKey, out var u) ? u : (ushort)0;

    /// <summary>Modifier bit for a modifier usage (0xE0-0xE7), or 0.</summary>
    public static byte ModifierBit(byte usage) => usage is >= 0xE0 and <= 0xE7 ? (byte)(1 << (usage - 0xE0)) : (byte)0;
}

/// <summary>One key press needed to type a character: modifier bits plus key usage.</summary>
public readonly record struct Stroke(byte Mod, byte Usage);

/// <summary>Character to key press tables for typing text on a slave, per keyboard language of that slave.</summary>
public static class TypingLayouts
{
    private const byte Shift = KeyMap.ModLShift, AltGr = KeyMap.ModRAlt;
    private static readonly Stroke Space = new(0, 0x2C);

    public static readonly IReadOnlyList<string> Names = new[] { "de", "us" };

    private static readonly Dictionary<string, Dictionary<char, Stroke[]>> Tables = new()
    {
        ["us"] = BuildUs(),
        ["de"] = BuildDe(),
    };

    /// <summary>Key presses for one character, or null if the layout cannot produce it.</summary>
    public static Stroke[]? Encode(string layout, char c) =>
        Tables.TryGetValue(layout, out var t) && t.TryGetValue(c, out var s) ? s : null;

    private static void Add(Dictionary<char, Stroke[]> t, string chars, byte mod, params byte[] usages)
    {
        for (int i = 0; i < chars.Length; i++) t[chars[i]] = new[] { new Stroke(mod, usages[i]) };
    }

    private static void AddRange(Dictionary<char, Stroke[]> t, string chars, byte mod, byte firstUsage)
    {
        for (int i = 0; i < chars.Length; i++) t[chars[i]] = new[] { new Stroke(mod, (byte)(firstUsage + i)) };
    }

    private static Dictionary<char, Stroke[]> Common()
    {
        var t = new Dictionary<char, Stroke[]>();
        AddRange(t, "abcdefghijklmnopqrstuvwxyz", 0, 0x04);
        AddRange(t, "ABCDEFGHIJKLMNOPQRSTUVWXYZ", Shift, 0x04);
        AddRange(t, "1234567890", 0, 0x1E);
        t[' '] = new[] { Space };
        t['\n'] = new[] { new Stroke(0, 0x28) };
        t['\t'] = new[] { new Stroke(0, 0x2B) };
        return t;
    }

    private static Dictionary<char, Stroke[]> BuildUs()
    {
        var t = Common();
        AddRange(t, "!@#$%^&*()", Shift, 0x1E);
        AddRange(t, "-=[]\\", 0, 0x2D);
        AddRange(t, "_+{}|", Shift, 0x2D);
        AddRange(t, ";'`,./", 0, 0x33);
        AddRange(t, ":\"~<>?", Shift, 0x33);
        return t;
    }

    private static Dictionary<char, Stroke[]> BuildDe()
    {
        var t = Common();
        // Y and Z are swapped on QWERTZ.
        t['z'] = new[] { new Stroke(0, 0x1C) }; t['Z'] = new[] { new Stroke(Shift, 0x1C) };
        t['y'] = new[] { new Stroke(0, 0x1D) }; t['Y'] = new[] { new Stroke(Shift, 0x1D) };
        Add(t, "!\"§$%&/()=", Shift, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27);
        Add(t, "ß+#,.-<", 0, 0x2D, 0x30, 0x31, 0x36, 0x37, 0x38, 0x64);
        Add(t, "?*';:_>", Shift, 0x2D, 0x30, 0x31, 0x36, 0x37, 0x38, 0x64);
        Add(t, "üöä", 0, 0x2F, 0x33, 0x34);
        Add(t, "ÜÖÄ°", Shift, 0x2F, 0x33, 0x34, 0x35);
        Add(t, "²³{[]}\\@€~|µ", AltGr, 0x1F, 0x20, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x14, 0x08, 0x30, 0x64, 0x10);
        // Dead keys: press the accent, then space to get the bare character.
        t['^'] = new[] { new Stroke(0, 0x35), Space };
        t['´'] = new[] { new Stroke(0, 0x2E), Space };
        t['`'] = new[] { new Stroke(Shift, 0x2E), Space };
        return t;
    }
}
