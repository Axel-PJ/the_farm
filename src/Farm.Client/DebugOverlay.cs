using Farm.Protocol.Client;
using Godot;

namespace Farm.Client;

/// <summary>
/// Frame-time counter for debugging, hidden by default and toggled with F3. It measures wall-clock time between frames
/// (not the engine's smoothed delta), also while hidden, so the figures are meaningful as soon as it opens.
/// </summary>
public partial class DebugOverlay : CanvasLayer
{
    private const double RefreshSeconds = 0.25;

    private readonly FrameTimeStats _stats = new();
    private readonly Label _label = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private ulong _lastUsec;
    private double _sinceRefresh;

    public override void _Ready()
    {
        Layer = 10; // above the HUD
        Visible = false;
        _label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterTop, margin: 8);
        _label.GrowHorizontal = Control.GrowDirection.Both;
        AddChild(_label);
    }

    public override void _Process(double delta)
    {
        var now = Time.GetTicksUsec();
        if (_lastUsec != 0) _stats.Add((now - _lastUsec) / 1e6);
        _lastUsec = now;
        if (!Visible || (_sinceRefresh += delta) < RefreshSeconds) return;
        _sinceRefresh = 0;
        _label.Text = _stats.Text();
    }

    public override void _UnhandledKeyInput(InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true, Echo: false, Keycode: Key.F3 }) return;
        Visible = !Visible;
        if (Visible) _label.Text = _stats.Text();
    }
}
