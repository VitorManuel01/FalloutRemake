using System;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>Original arrow and FRM wait sequence; the modern combat reticle keeps priority via its existing visibility state.</summary>
public partial class ClassicCursorPresentation : Node
{
    public bool Busy { get; private set; }
    public int FrameIndex { get; private set; }
    public bool WorldHidden { get; private set; }
    public bool WorldInteract { get; private set; }
    public bool WorldSkillTarget { get; private set; }
    private double _time;
    private bool _graphical;
    private bool _appliedOnce;
    public override void _Ready()
    {
        _graphical = DisplayServer.GetName() != "headless";
        if (!_graphical) return;
        var arrow = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/stdarrow");
        var hotspot = Hotspot(arrow.StableId, arrow.NativeSize);
        Input.SetCustomMouseCursor(arrow.Texture, Input.CursorShape.Arrow, hotspot);
        var hand = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/hand");
        Input.SetCustomMouseCursor(hand.Texture, Input.CursorShape.PointingHand, Hotspot(hand.StableId, hand.NativeSize));
        var cross = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/crossuse");
        Input.SetCustomMouseCursor(cross.Texture, Input.CursorShape.Cross, Hotspot(cross.StableId, cross.NativeSize));
    }
    private static Vector2 Hotspot(string id, Vector2 size)
    {
        var direction = ClassicInterfaceAssets.Metadata(id).GetProperty("directions")[0];
        return new(Math.Clamp(size.X / 2 - direction.GetProperty("xShift").GetInt32(), 0, size.X - 1),
            Math.Clamp(size.Y - 1 - direction.GetProperty("yShift").GetInt32(), 0, size.Y - 1));
    }
    public void SetBusy(bool busy)
    {
        Busy = busy; _time = 0; FrameIndex = 0; _appliedOnce = false;
        if (_graphical) Input.SetDefaultCursorShape(busy ? Input.CursorShape.Wait : Input.CursorShape.Arrow);
        if (busy) RefreshWait();
    }
    public void SetWorldState(bool hidden, bool interact, bool skillTarget = false)
    {
        bool changed = !_appliedOnce || WorldHidden != hidden || WorldInteract != interact || WorldSkillTarget != skillTarget;
        WorldHidden = hidden; WorldInteract = interact; WorldSkillTarget = skillTarget;
        if (!_graphical || Busy) return;
        var desiredMode = hidden ? Input.MouseModeEnum.Hidden : Input.MouseModeEnum.Visible;
        if (!changed && Input.MouseMode == desiredMode) return;
        _appliedOnce = true;
        Input.MouseMode = desiredMode;
        Input.SetDefaultCursorShape(skillTarget ? Input.CursorShape.Cross
            : interact ? Input.CursorShape.PointingHand : Input.CursorShape.Arrow);
    }
    public override void _Process(double delta)
    {
        if (!Busy) return;
        _time += delta;
        var data = ClassicInterfaceAssets.Metadata("vanilla:art/intrface/wait");
        int count = data.GetProperty("framesPerDirection").GetInt32(), fps = Math.Max(1, data.GetProperty("fps").GetInt32());
        int frame = (int)(_time * fps) % count;
        if (frame != FrameIndex) { FrameIndex = frame; RefreshWait(); }
    }
    private void RefreshWait()
    {
        if (!_graphical) return;
        var sprite = ClassicInterfaceAssets.GetAsset("vanilla:art/intrface/wait", FrameIndex);
        Input.SetCustomMouseCursor(sprite.Texture, Input.CursorShape.Wait, Hotspot(sprite.StableId, sprite.NativeSize));
    }
    public override void _ExitTree()
    {
        if (!_graphical) return;
        Input.SetCustomMouseCursor(null, Input.CursorShape.Arrow); Input.SetCustomMouseCursor(null, Input.CursorShape.PointingHand);
        Input.SetCustomMouseCursor(null, Input.CursorShape.Cross); Input.SetCustomMouseCursor(null, Input.CursorShape.Wait); Input.SetDefaultCursorShape(Input.CursorShape.Arrow);
    }
}
