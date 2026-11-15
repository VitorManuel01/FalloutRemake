using Godot;

namespace FalloutRemake.Preview;

/// <summary>Mechanical feedback when no approved pressed sprite exists. The supplied normal PNG is never edited.</summary>
public partial class MechanicalHudButton : TextureButton
{
    private Vector2 _up;
    public bool MoveOnPress { get; set; } = true;
    public bool TintOnPress { get; set; } = true;
    public bool MechanicallyPressed { get; private set; }
    public override void _Ready()
    {
        ButtonDown += Down;
        ButtonUp += Up;
        MouseExited += () => { if (!Input.IsMouseButtonPressed(MouseButton.Left)) Up(); };
        FocusExited += Up;
    }
    private void Down()
    {
        if (Disabled || MechanicallyPressed) return;
        _up = Position; MechanicallyPressed = true;
        if (MoveOnPress) Position = _up + new Vector2(1, 2);
        if (TintOnPress) Modulate = new Color(.76f, .76f, .76f, 1);
    }
    private void Up()
    {
        if (!MechanicallyPressed) return;
        Position = _up; Modulate = Colors.White; MechanicallyPressed = false;
    }
    public void ReleaseFeedback() => Up();
}
