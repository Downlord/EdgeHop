using EdgeHop.Core;
using CoreScreen = EdgeHop.Core.Screen;

namespace EdgeHop.App;

/// <summary>Screen arrangement editor plus pairing and general settings.</summary>
public sealed class LayoutForm : Form
{
    private readonly Settings _settings;
    private readonly DongleManager _dongles;
    private readonly Action _apply;

    private readonly Panel _canvas = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(32, 34, 40) };
    private readonly Label _status = new() { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(6, 0, 0, 0) };
    private readonly TextBox _name = new();
    private readonly NumericUpDown _width = new() { Minimum = 320, Maximum = 16384, Increment = 10 };
    private readonly NumericUpDown _height = new() { Minimum = 200, Maximum = 16384, Increment = 10 };
    private readonly NumericUpDown _scale = new() { Minimum = 0.25m, Maximum = 4, DecimalPlaces = 2, Increment = 0.05m };
    private readonly ComboBox _kbd = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly CheckBox _wiggle = new() { Text = "Keep awake (wiggle)", AutoSize = true };
    private readonly Button _remove = new() { Text = "Remove slave", AutoSize = true };
    private readonly Button _pair = new() { Text = "Pair new slave…", AutoSize = true };
    private readonly Button _setupMaster = new() { Text = "Set up master dongle…", AutoSize = true };
    private readonly NumericUpDown _speed = new() { Minimum = 0.2m, Maximum = 5, DecimalPlaces = 2, Increment = 0.1m };
    private readonly ComboBox _wiggleMode = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _haUrl = new(), _haToken = new() { UseSystemPasswordChar = true }, _haEntity = new();

    private CoreScreen? _selected;
    private bool _loading, _dragging;
    private PointF _dragOffset;
    private double _zoom = 0.1, _originX, _originY;

    public LayoutForm(Settings settings, DongleManager dongles, Action apply)
    {
        _settings = settings;
        _dongles = dongles;
        _apply = apply;

        Text = "EdgeHop – screens and settings";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        ClientSize = new Size(1000, 600);
        MinimumSize = new Size(820, 520);
        StartPosition = FormStartPosition.CenterScreen;

        var side = new TableLayoutPanel { Dock = DockStyle.Right, Width = 300, ColumnCount = 2, Padding = new Padding(8), AutoScroll = true };
        side.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
        side.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        void Heading(string text) => side.SetColumnSpan(side.Controls[side.Controls.Add2(new Label { Text = text, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 10, 0, 4) })], 2);
        void Row(string label, Control c)
        {
            side.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left });
            c.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            side.Controls.Add(c);
        }
        void Wide(Control c) => side.SetColumnSpan(side.Controls[side.Controls.Add2(c)], 2);

        Heading("Selected slave");
        Row("Name", _name);
        Row("Width (px)", _width);
        Row("Height (px)", _height);
        Row("Size factor", _scale);
        Row("Keyboard", _kbd);
        Wide(_wiggle);
        Wide(_remove);
        Heading("Dongles");
        Wide(_pair);
        Wide(_setupMaster);
        Heading("Pointer");
        Row("Speed", _speed);
        Heading("Keep slaves awake");
        Row("Mode", _wiggleMode);
        Row("HA address", _haUrl);
        Row("HA token", _haToken);
        Row("HA entity", _haEntity);

        Controls.Add(_canvas);
        Controls.Add(side);
        Controls.Add(_status);

        _kbd.Items.AddRange(TypingLayouts.Names.Cast<object>().ToArray());
        _wiggleMode.Items.AddRange(new object[] { "Off", "On", "Follow Home Assistant" });
        _haUrl.PlaceholderText = "http://homeassistant.local:8123";
        _haEntity.PlaceholderText = "binary_sensor.office_occupancy";

        _loading = true;
        _speed.Value = (decimal)Math.Clamp(settings.PointerSpeed, 0.2, 5);
        _wiggleMode.SelectedIndex = (int)settings.Wiggle;
        _haUrl.Text = settings.HomeAssistantUrl;
        _haToken.Text = settings.HomeAssistantToken;
        _haEntity.Text = settings.HomeAssistantEntity;
        _loading = false;

        typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .SetValue(_canvas, true);
        _canvas.Paint += (_, e) => PaintCanvas(e.Graphics);
        _canvas.Resize += (_, _) => _canvas.Invalidate();
        _canvas.MouseDown += CanvasMouseDown;
        _canvas.MouseMove += CanvasMouseMove;
        _canvas.MouseUp += (_, _) => { if (_dragging) { _dragging = false; Commit(); } };

        _name.TextChanged += (_, _) => Edit(s => s.Name = _name.Text);
        _width.ValueChanged += (_, _) => Edit(s => s.Width = (int)_width.Value);
        _height.ValueChanged += (_, _) => Edit(s => s.Height = (int)_height.Value);
        _scale.ValueChanged += (_, _) => Edit(s => s.Scale = (double)_scale.Value);
        _kbd.SelectedIndexChanged += (_, _) => Edit(s => s.KeyboardLayout = (string)_kbd.SelectedItem!);
        _wiggle.CheckedChanged += (_, _) => Edit(s => s.Wiggle = _wiggle.Checked);
        _speed.ValueChanged += (_, _) => General(() => _settings.PointerSpeed = (double)_speed.Value);
        _wiggleMode.SelectedIndexChanged += (_, _) => General(() => _settings.Wiggle = (WiggleMode)_wiggleMode.SelectedIndex);
        _haUrl.Leave += (_, _) => General(() => _settings.HomeAssistantUrl = _haUrl.Text.Trim());
        _haToken.Leave += (_, _) => General(() => _settings.HomeAssistantToken = _haToken.Text.Trim());
        _haEntity.Leave += (_, _) => General(() => _settings.HomeAssistantEntity = _haEntity.Text.Trim());
        _remove.Click += (_, _) => RemoveSelected();
        _pair.Click += (_, _) => PairNew();
        _setupMaster.Click += (_, _) => SetupMaster();

        _dongles.Changed += OnDonglesChanged;
        FormClosed += (_, _) => _dongles.Changed -= OnDonglesChanged;
        Select(null);
        RefreshStatus();
    }

    private void OnDonglesChanged()
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke(() => { RefreshStatus(); _canvas.Invalidate(); });
    }

    private void RefreshStatus()
    {
        bool master = _dongles.MasterConnected;
        _status.Text = master
            ? $"Master dongle connected ({_dongles.MasterMac}, channel {_dongles.MasterChannel}). Drag the slave screens next to the edge they sit at."
            : "No master dongle found. Plug it in, or set up a new dongle as master.";
        _pair.Enabled = master;
        _setupMaster.Enabled = !master;
    }

    // ------------------------------------------------------------ editing

    private void Select(CoreScreen? s)
    {
        _selected = s;
        _loading = true;
        bool on = s != null;
        foreach (Control c in new Control[] { _name, _width, _height, _scale, _kbd, _wiggle, _remove }) c.Enabled = on;
        if (s != null)
        {
            _name.Text = s.Name;
            _width.Value = Math.Clamp(s.Width, _width.Minimum, _width.Maximum);
            _height.Value = Math.Clamp(s.Height, _height.Minimum, _height.Maximum);
            _scale.Value = Math.Clamp((decimal)s.Scale, _scale.Minimum, _scale.Maximum);
            _kbd.SelectedItem = TypingLayouts.Names.Contains(s.KeyboardLayout) ? s.KeyboardLayout : "us";
            _wiggle.Checked = s.Wiggle;
        }
        _loading = false;
        _canvas.Invalidate();
    }

    private void Edit(Action<CoreScreen> change)
    {
        if (_loading || _selected == null) return;
        change(_selected);
        Commit();
    }

    private void General(Action change)
    {
        if (_loading) return;
        change();
        Commit();
    }

    private void Commit()
    {
        _apply();
        _canvas.Invalidate();
    }

    private void RemoveSelected()
    {
        if (_selected == null) return;
        if (MessageBox.Show(this, $"Remove \"{_selected.Name}\" and unpair its dongle?", "EdgeHop", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
        try { _dongles.RemoveSlave(_selected.SlaveId); } catch (Exception) { /* master not connected: only forget it here */ }
        _settings.Layout.Screens.Remove(_selected);
        Select(null);
        Commit();
    }

    private void PairNew()
    {
        byte id = 1;
        while (_settings.Layout.SlaveById(id) != null) id++;
        if (MessageBox.Show(this,
                "Plug the new dongle into this PC by its USB port, next to the master dongle.\n\n" +
                "A dongle that was a slave before must be in pairing mode: hold its BOOT button for 3 seconds until the light blinks yellow.",
                "Pair new slave", MessageBoxButtons.OKCancel, MessageBoxIcon.Information) != DialogResult.OK) return;
        try
        {
            Cursor = Cursors.WaitCursor;
            string mac = _dongles.PairSlave(id);
            double right = _settings.Layout.Screens.Count == 0 ? 0 : _settings.Layout.Screens.Max(s => s.Right);
            double top = _settings.Layout.Masters.Select(s => s.Y).DefaultIfEmpty(0).Min();
            var screen = new CoreScreen { Name = "Slave " + id, SlaveId = id, Mac = mac, X = right, Y = top };
            _settings.Layout.Screens.Add(screen);
            Select(screen);
            Commit();
            MessageBox.Show(this, $"Paired as \"{screen.Name}\". Move the dongle to the slave PC now, then set its resolution and drag it into place.",
                "EdgeHop", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, e.Message, "Pairing failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally { Cursor = Cursors.Default; }
    }

    private void SetupMaster()
    {
        try
        {
            _dongles.SetupMaster(_settings.Channel);
            MessageBox.Show(this, "The dongle restarts as the master and connects in a few seconds.", "EdgeHop", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception e)
        {
            MessageBox.Show(this, e.Message, "Setup failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ------------------------------------------------------------ canvas

    private void UpdateView()
    {
        var screens = _settings.Layout.Screens;
        if (screens.Count == 0) return;
        if (_dragging) return;  // keep the view steady while dragging
        double l = screens.Min(s => s.X), t = screens.Min(s => s.Y), r = screens.Max(s => s.Right), b = screens.Max(s => s.Bottom);
        double w = r - l, h = b - t, margin = Math.Max(w, h) * 0.35;
        l -= margin; t -= margin; w += 2 * margin; h += 2 * margin;
        _zoom = Math.Min(_canvas.Width / w, _canvas.Height / h);
        _originX = l - (_canvas.Width / _zoom - w) / 2;
        _originY = t - (_canvas.Height / _zoom - h) / 2;
    }

    private RectangleF ToView(CoreScreen s) => new(
        (float)((s.X - _originX) * _zoom), (float)((s.Y - _originY) * _zoom),
        (float)(s.LayoutWidth * _zoom), (float)(s.LayoutHeight * _zoom));

    private void PaintCanvas(Graphics g)
    {
        UpdateView();
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var small = new Font(Font.FontFamily, 8f);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        foreach (var s in _settings.Layout.Screens)
        {
            var r = ToView(s);
            r.Inflate(-1.5f, -1.5f);
            bool up = !s.IsMaster && _dongles.IsUp(s.SlaveId);
            Color fill = s.IsMaster ? Color.FromArgb(70, 96, 150) : up ? Color.FromArgb(56, 128, 90) : Color.FromArgb(96, 98, 106);
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(s == _selected ? Color.White : Color.FromArgb(20, 20, 24), s == _selected ? 2.5f : 1f);
            g.FillRectangle(brush, r);
            g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
            string text = s.IsMaster ? $"{s.Name}\n{s.Width}×{s.Height}" : $"{s.Name}\n{s.Width}×{s.Height}\n{(up ? "connected" : "not reachable")}";
            g.DrawString(text, small, Brushes.White, r, center);
        }
    }

    private CoreScreen? HitTest(Point p) =>
        _settings.Layout.Screens.LastOrDefault(s => ToView(s).Contains(p));

    private void CanvasMouseDown(object? sender, MouseEventArgs e)
    {
        var hit = HitTest(e.Location);
        Select(hit is { IsMaster: false } ? hit : null);
        if (_selected != null && e.Button == MouseButtons.Left)
        {
            _dragging = true;
            var r = ToView(_selected);
            _dragOffset = new PointF(e.X - r.X, e.Y - r.Y);
        }
    }

    private void CanvasMouseMove(object? sender, MouseEventArgs e)
    {
        if (!_dragging || _selected == null) return;
        var s = _selected;
        double x = (e.X - _dragOffset.X) / _zoom + _originX, y = (e.Y - _dragOffset.Y) / _zoom + _originY;
        double snap = 14 / _zoom;

        // Snap to the edges of the other screens so neighbours touch exactly.
        double bestX = snap, bestY = snap, sx = x, sy = y;
        foreach (var o in _settings.Layout.Screens)
        {
            if (o == s) continue;
            foreach (double cx in new[] { o.Right, o.X - s.LayoutWidth, o.X, o.Right - s.LayoutWidth })
                if (Math.Abs(cx - x) < bestX) { bestX = Math.Abs(cx - x); sx = cx; }
            foreach (double cy in new[] { o.Bottom, o.Y - s.LayoutHeight, o.Y, o.Bottom - s.LayoutHeight })
                if (Math.Abs(cy - y) < bestY) { bestY = Math.Abs(cy - y); sy = cy; }
        }
        s.X = Math.Round(sx);
        s.Y = Math.Round(sy);
        _canvas.Invalidate();
    }
}

internal static class ControlCollectionExtensions
{
    /// <summary>Adds a control and returns its index.</summary>
    public static int Add2(this Control.ControlCollection controls, Control c)
    {
        controls.Add(c);
        return controls.Count - 1;
    }
}
