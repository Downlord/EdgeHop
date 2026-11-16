using EdgeHop.Core;
using Xunit;

namespace EdgeHop.Tests;

public class RouterTests
{
    private sealed class FakeDongle : IDongle
    {
        public readonly List<string> Lines = new();
        public readonly HashSet<byte> Down = new();
        public void Send(string line) => Lines.Add(line);
        public bool IsUp(byte slaveId) => !Down.Contains(slaveId);
        public string? Last(char type) => Lines.LastOrDefault(l => l[0] == type);
    }

    private sealed class FakeHost : IHost
    {
        public (int x, int y)? Restored;
        public bool Parked;
        public (int x, int y) ParkCursor() { Parked = true; return (960, 540); }
        public void RestoreCursor(int x, int y) { Parked = false; Restored = (x, y); }
    }

    private readonly FakeDongle _dongle = new();
    private readonly FakeHost _host = new();
    private readonly Settings _settings = new();
    private long _now;
    private readonly Router _router;

    // Master 1920x1080 at the origin, slave 1 to the right, slave 2 (4K, scaled to half) to the left.
    public RouterTests()
    {
        _settings.Layout.Screens.Add(new Screen { Name = "Master", IsMaster = true, Width = 1920, Height = 1080 });
        _settings.Layout.Screens.Add(new Screen { Name = "Right", SlaveId = 1, X = 1920, Width = 1920, Height = 1080 });
        _settings.Layout.Screens.Add(new Screen { Name = "Left", SlaveId = 2, X = -1920, Width = 3840, Height = 2160, Scale = 0.5 });
        _router = new Router(_settings, _dongle, _host, () => _now);
        _router.MouseMove(1000, 500);
    }

    private void EnterRight() => Assert.True(_router.MouseMove(1925, 500));

    [Fact]
    public void Moving_inside_the_master_is_not_touched()
    {
        Assert.False(_router.MouseMove(500, 500));
        Assert.Null(_router.Active);
        Assert.Empty(_dongle.Lines);
    }

    [Fact]
    public void Crossing_the_right_edge_enters_the_right_slave_at_the_same_height()
    {
        EnterRight();
        Assert.Equal("Right", _router.Active!.Name);
        Assert.True(_host.Parked);
        // x = left edge, y = 500 of 1079 scaled to 0..32767
        Assert.Equal($"M 1 0 {(int)Math.Round(500 * 32767.0 / 1079)} 00 0 0", _dongle.Last('M'));
        Assert.Equal("H 1 1", _dongle.Last('H'));
    }

    [Fact]
    public void Crossing_to_a_scaled_slave_maps_the_position_proportionally()
    {
        Assert.True(_router.MouseMove(-3, 540));
        Assert.Equal("Left", _router.Active!.Name);
        // Enters at the slave's right edge, at half height of 2160.
        var parts = _dongle.Last('M')!.Split(' ');
        Assert.Equal("2", parts[1]);
        Assert.InRange(int.Parse(parts[2]), 32750, 32767);
        Assert.InRange(int.Parse(parts[3]), 16300, 16500);
    }

    [Fact]
    public void An_edge_without_a_neighbour_does_nothing()
    {
        Assert.False(_router.MouseMove(1000, -5));
        Assert.Null(_router.Active);
    }

    [Fact]
    public void A_slave_whose_link_is_down_is_not_entered()
    {
        _dongle.Down.Add(1);
        Assert.False(_router.MouseMove(1925, 500));
        Assert.Null(_router.Active);
    }

    [Fact]
    public void Dragging_with_a_button_held_does_not_switch()
    {
        _router.MouseButton(0, true);
        Assert.False(_router.MouseMove(1925, 500));
        _router.MouseButton(0, false);
        Assert.True(_router.MouseMove(1925, 500));
    }

    [Fact]
    public void Movement_on_the_slave_is_relative_to_the_parked_cursor()
    {
        EnterRight();
        _now += 10;
        Assert.True(_router.MouseMove(960 + 100, 540 + 20));
        var parts = _dongle.Last('M')!.Split(' ');
        Assert.Equal((int)Math.Round(100 * 32767.0 / 1919), int.Parse(parts[2]));
        Assert.Equal((int)Math.Round(520 * 32767.0 / 1079), int.Parse(parts[3]));
    }

    [Fact]
    public void Pointer_updates_are_rate_limited_and_flushed()
    {
        EnterRight();
        int before = _dongle.Lines.Count;
        _router.MouseMove(970, 540);  // same millisecond as the enter packet
        Assert.Equal(before, _dongle.Lines.Count);
        _now += 4;
        _router.FlushPointer();
        Assert.Equal(before + 1, _dongle.Lines.Count);
    }

    [Fact]
    public void Moving_back_over_the_left_edge_returns_to_the_master()
    {
        EnterRight();
        _now += 10;
        Assert.True(_router.MouseMove(960 - 50, 540));
        Assert.Null(_router.Active);
        Assert.Equal((1919, 500), _host.Restored);
        Assert.Contains("R 1", _dongle.Lines);
    }

    [Fact]
    public void Keys_go_to_the_slave_as_full_state_and_are_hidden_from_the_master()
    {
        EnterRight();
        Assert.True(_router.Key(0x2A, false, 0xA0, true));   // left shift
        Assert.True(_router.Key(0x1E, false, 0x41, true));   // A
        Assert.Equal("K 1 02 04", _dongle.Last('K'));
        Assert.True(_router.Key(0x1E, false, 0x41, false));
        Assert.Equal("K 1 02", _dongle.Last('K'));
    }

    [Fact]
    public void Auto_repeat_is_not_forwarded()
    {
        EnterRight();
        _router.Key(0x1E, false, 0x41, true);
        int count = _dongle.Lines.Count;
        _router.Key(0x1E, false, 0x41, true);
        Assert.Equal(count, _dongle.Lines.Count);
    }

    [Fact]
    public void Keys_on_the_master_are_left_alone()
    {
        Assert.False(_router.Key(0x1E, false, 0x41, true));
        Assert.False(_router.Key(0x1E, false, 0x41, false));
        Assert.Empty(_dongle.Lines);
    }

    [Fact]
    public void A_key_held_while_crossing_is_released_on_the_master_not_on_the_slave()
    {
        _router.Key(0x1E, false, 0x41, true);
        EnterRight();
        Assert.True(_router.Key(0x1E, false, 0x41, true));    // repeat hidden
        Assert.False(_router.Key(0x1E, false, 0x41, false));  // release reaches the master
        Assert.Null(_dongle.Last('K'));
    }

    [Fact]
    public void The_fake_ctrl_of_AltGr_is_dropped()
    {
        EnterRight();
        Assert.True(_router.Key(0x21D, false, 0xA2, true));
        Assert.True(_router.Key(0x38, true, 0xA5, true));     // right alt
        Assert.Equal("K 1 40", _dongle.Last('K'));
    }

    [Fact]
    public void Media_keys_use_the_consumer_report()
    {
        EnterRight();
        Assert.True(_router.Key(0, true, 0xAF, true));
        Assert.Equal("C 1 E9", _dongle.Last('C'));
        _router.Key(0, true, 0xAF, false);
        Assert.Equal("C 1 0", _dongle.Last('C'));
    }

    [Fact]
    public void Jump_hotkey_switches_and_is_hidden_including_its_release()
    {
        _router.Key(0x1D, false, 0xA2, true);                 // ctrl
        _router.Key(0x38, false, 0xA4, true);                 // alt
        Assert.True(_router.Key(0x03, false, 0x32, true));    // 2 = first slave
        Assert.Equal("Right", _router.Active!.Name);
        Assert.True(_router.Key(0x03, false, 0x32, false));
        Assert.True(_router.Key(0x02, false, 0x31, true));    // 1 = master
        Assert.Null(_router.Active);
    }

    [Fact]
    public void Lock_hotkey_keeps_the_pointer_on_the_current_screen()
    {
        Assert.True(_router.Key(0x46, false, 0x91, true));
        _router.Key(0x46, false, 0x91, false);
        Assert.True(_router.Locked);
        Assert.False(_router.MouseMove(1925, 500));
    }

    [Fact]
    public void Buttons_and_wheel_are_forwarded()
    {
        EnterRight();
        Assert.True(_router.MouseButton(1, true));
        Assert.EndsWith(" 02 0 0", _dongle.Last('M'));
        Assert.True(_router.Wheel(-240, false));
        Assert.EndsWith(" 02 -2 0", _dongle.Last('M'));
        Assert.True(_router.Wheel(120, true));
        Assert.EndsWith(" 02 0 1", _dongle.Last('M'));
    }

    [Fact]
    public void Tick_sends_heartbeats_and_falls_back_when_the_link_drops()
    {
        EnterRight();
        _router.Tick();
        _dongle.Lines.Clear();
        _router.Tick();
        Assert.Equal("H 1 1", _dongle.Lines.Single());
        _now += 1000;
        _router.Tick();
        Assert.Equal(new[] { "H 1 1", "H 2 0" }, _dongle.Lines.TakeLast(2));  // idle slave gets a slow heartbeat
        _dongle.Down.Add(1);
        _router.Tick();
        Assert.Null(_router.Active);
        Assert.False(_host.Parked);
    }

    [Fact]
    public void Wiggle_is_granted_every_second_and_revoked_at_once()
    {
        _settings.Layout.Screens[2].Wiggle = false;
        _router.WiggleOn = true;
        Assert.Contains("H 1 2", _dongle.Lines);
        Assert.Contains("H 2 0", _dongle.Lines);
        _dongle.Lines.Clear();
        _now += 900; _router.Tick();
        Assert.Empty(_dongle.Lines);
        _now += 100; _router.Tick();
        Assert.Equal(new[] { "H 1 2", "H 2 0" }, _dongle.Lines);
        _router.WiggleOn = false;
        Assert.Contains("H 1 0", _dongle.Lines);
    }

    [Fact]
    public void Shutdown_returns_to_the_master_and_stops_wiggle()
    {
        _router.WiggleOn = true;
        EnterRight();
        _router.Shutdown();
        Assert.Null(_router.Active);
        Assert.Equal(new[] { "H 1 0", "H 2 0" }, _dongle.Lines.TakeLast(2));
        Assert.False(_router.WiggleOn);
    }
}

public class KeyMapTests
{
    [Theory]
    [InlineData(0x1E, false, 0x41, 0x04)]   // A
    [InlineData(0x1C, false, 0x0D, 0x28)]   // Enter
    [InlineData(0x1C, true, 0x0D, 0x58)]    // keypad Enter
    [InlineData(0x48, true, 0x26, 0x52)]    // arrow up
    [InlineData(0x48, false, 0x68, 0x60)]   // keypad 8
    [InlineData(0x45, false, 0x13, 0x48)]   // Pause
    [InlineData(0x45, true, 0x90, 0x53)]    // Num Lock
    [InlineData(0x56, false, 0xE2, 0x64)]   // ISO key next to left shift
    public void Scan_codes_map_to_usages(int scan, bool ext, int vk, byte usage) =>
        Assert.Equal(usage, KeyMap.ToUsage(scan, ext, vk));

    [Fact]
    public void German_layout_types_special_characters()
    {
        Assert.Equal(new[] { new Stroke(KeyMap.ModRAlt, 0x14) }, TypingLayouts.Encode("de", '@'));
        Assert.Equal(new[] { new Stroke(0, 0x1C) }, TypingLayouts.Encode("de", 'z'));
        Assert.Equal(new[] { new Stroke(KeyMap.ModLShift, 0x24) }, TypingLayouts.Encode("de", '/'));
        Assert.Equal(2, TypingLayouts.Encode("de", '^')!.Length);
        Assert.Null(TypingLayouts.Encode("us", 'ä'));
    }

    [Fact]
    public void Us_layout_types_special_characters()
    {
        Assert.Equal(new[] { new Stroke(KeyMap.ModLShift, 0x1F) }, TypingLayouts.Encode("us", '@'));
        Assert.Equal(new[] { new Stroke(0, 0x38) }, TypingLayouts.Encode("us", '/'));
    }
}
