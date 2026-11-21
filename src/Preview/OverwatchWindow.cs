using System;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class OverwatchWindow : ConfirmationDialog
{
    private static readonly string[] Directions = { "Nordeste", "Leste", "Sudeste", "Sudoeste", "Oeste", "Noroeste" };
    private readonly OptionButton _direction = new() { Name = "OverwatchDirection", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly OptionButton _angle = new() { Name = "OverwatchAngle", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
    private readonly Label _reserve = new() { Name = "OverwatchReserve", AutowrapMode = TextServer.AutowrapMode.WordSmart };
    private readonly Control _diagram = new() { CustomMinimumSize = new(0, 112), MouseFilter = Control.MouseFilterEnum.Ignore };
    private Func<GroundPoint, Vector2> _project = point => new((float)point.X, (float)point.Z);
    private Func<OverwatchArc, CombatActionPreview>? _preview;
    private Func<CombatActionStatus, string>? _refusal;

    public OverwatchArc Selection => new(_direction.Selected, _angle.GetSelectedId());

    public override void _Ready()
    {
        Name = "OverwatchWindow";
        Title = "Overwatch";
        OkButtonText = "Reservar AP e passar";
        CancelButtonText = "Cancelar";
        var content = new VBoxContainer { CustomMinimumSize = new(304, 0) };
        AddChild(content);
        content.AddChild(_diagram);
        var fields = new GridContainer { Columns = 2 };
        fields.AddThemeConstantOverride("h_separation", 12);
        content.AddChild(fields);
        fields.AddChild(new Label { Text = "Direção" });
        fields.AddChild(_direction);
        fields.AddChild(new Label { Text = "Abertura" });
        fields.AddChild(_angle);
        content.AddChild(_reserve);

        foreach (string direction in Directions) _direction.AddItem(direction);
        for (int angle = 60; angle <= 180; angle += 30) _angle.AddItem($"{angle}°", angle);
        _direction.ItemSelected += _ => UpdatePreview();
        _angle.ItemSelected += _ => UpdatePreview();
        _diagram.Draw += DrawArc;
    }

    internal void Configure(int facing, Func<GroundPoint, Vector2> project,
        Func<OverwatchArc, CombatActionPreview> preview, Func<CombatActionStatus, string> refusal)
    {
        _project = project;
        _preview = preview;
        _refusal = refusal;
        _direction.Select(facing);
        _angle.Select(2);
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (_preview == null) return;
        CombatActionPreview preview = _preview(Selection);
        GetOkButton().Disabled = preview.Status != CombatActionStatus.Ready;
        _reserve.Text = preview.Status == CombatActionStatus.Ready
            ? $"{preview.ActionPointCost} AP reservados · {preview.ActionPointsAfter} AP para defesa"
            : _refusal!(preview.Status);
        _diagram.QueueRedraw();
    }

    private void DrawArc()
    {
        Vector2 center = _diagram.Size / 2;
        const int segments = 24;
        const float radius = 48;
        OverwatchArc arc = Selection;
        double direction = arc.Direction * Math.PI / 3 - Math.PI / 6;
        double half = arc.AngleDegrees * Math.PI / 360;
        Vector2 Tip(double angle) => center + radius * _project(new GroundPoint(Math.Cos(angle), Math.Sin(angle)));
        var fan = new Vector2[segments + 2];
        fan[0] = center;
        for (int i = 0; i <= segments; i++) fan[i + 1] = Tip(direction - half + 2 * half * i / segments);
        _diagram.DrawColoredPolygon(fan, new Color("587b417b"));
        _diagram.DrawLine(center, Tip(direction), new Color("add479"), 2, antialiased: true);
        for (int i = 0; i < Directions.Length; i++)
            _diagram.DrawCircle(center + radius * _project(FalloutGrid.Facing(i)), 2, new Color("617657"));
        _diagram.DrawCircle(center, 4, new Color("c8e3a5"));
    }
}
