using System;
using Godot;

namespace FalloutRemake.Preview;

// Existing complex dialogs reserve a drawer below the shared native sprite canvas.
public partial class ClassicNativeDialogCanvas : NativeInterfaceCanvas
{
    private float _bottom;
    public ClassicNativeDialogCanvas(Window dialog, string role, float bottom = 48)
    {
        Role = role; _bottom = bottom; Name = "ClassicNativeCanvas";
        // AcceptDialog otherwise shrinks to the minimum of the hidden legacy containers after popup.
        Vector2 viewport = dialog.GetTree().Root.GetVisibleRect().Size;
        dialog.MinSize = new(Math.Min(dialog.Size.X, (int)viewport.X - 40), Math.Min(dialog.Size.Y, (int)viewport.Y - 40));
        AvailableRegion = () => new Rect2(8, 8, Math.Max(1, dialog.Size.X - 16), Math.Max(1, dialog.Size.Y - _bottom - 16));
    }
    public void SetBottomReserve(float bottom) { _bottom = bottom; FitWindow(); }
    public void Fit() => FitWindow();
    public static Control Overlay(Window dialog, string name)
    {
        var overlay = new Control { Name = name, MouseFilter = MouseFilterEnum.Ignore };
        dialog.AddChild(overlay); return overlay;
    }
    public void Place(Control control, Rect2 rect, int fontSize = 0)
    {
        if (control.GetParent() != this) control.Reparent(this, false);
        control.SetAnchorsPreset(LayoutPreset.TopLeft); control.CustomMinimumSize = Vector2.Zero;
        control.Position = rect.Position;
        if (fontSize > 0) { control.AddThemeFontSizeOverride("font_size", fontSize); control.AddThemeFontSizeOverride("normal_font_size", fontSize); }
        control.Size = rect.Size;
        control.ClipContents = true;
    }
    public static Button NativeButton(Control parent, string name, Rect2 rect, string text, string hint, Action action)
    {
        var button = new Button { Name = name, Text = text, Flat = true, Position = rect.Position, Size = rect.Size,
            TooltipText = hint, MouseDefaultCursorShape = CursorShape.PointingHand };
        ClassicUiFonts.Apply(button, 103); button.AddThemeColorOverride("font_color", ClassicUiFonts.Gold);
        parent.AddChild(button); button.Pressed += () => action(); return button;
    }
}
