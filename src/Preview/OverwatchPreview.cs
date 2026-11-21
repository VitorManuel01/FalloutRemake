using System;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private OverwatchWindow? _overwatchWindow;

    private void RefreshOverwatchHud()
    {
        if (_combat?.Active is not { PlayerControlled: true } actor)
        {
            _hud.Modular.SetOverwatch(false, "Disponível no turno de um combatente que você controla.");
            return;
        }
        CombatActionPreview preview = _combat.Preview(CombatActionProposal.Overwatch(actor.Id, new(actor.Rotation, 120)));
        _hud.Modular.SetOverwatch(preview.Status == CombatActionStatus.Ready, preview.Status == CombatActionStatus.Ready
            ? $"Overwatch · reserve {preview.ActionPointCost} AP e escolha a direção do disparo de reação"
            : OverwatchRefusal(preview.Status));
    }

    private void OpenOverwatch()
    {
        if (_combat is not { Active: { PlayerControlled: true } actor } fight || _layout == null
            || InspectorOpen || _calledShot?.Visible == true || CombatAnimationBlocksInput) return;
        if (_overwatchWindow != null) return;
        int round = fight.Turn.Round;
        CombatActionPreview Preview(OverwatchArc arc) => fight.Preview(CombatActionProposal.Overwatch(actor.Id, arc));
        var initial = Preview(new(actor.Rotation, 120));
        if (initial.Status != CombatActionStatus.Ready) { NavigationStatus(OverwatchRefusal(initial.Status)); return; }

        Vector3 ground = Point(FalloutGrid.HexCenter(actor.Hex) - _layout.Origin, 0);
        Vector2 center = _camera.UnprojectPosition(ground);
        Vector2 horizontal = _camera.UnprojectPosition(ground + Vector3.Right) - center;
        Vector2 depth = _camera.UnprojectPosition(ground + Vector3.Back) - center;
        float scale = Math.Max(1, Math.Max(horizontal.Length(), depth.Length()));
        Vector2 Project(GroundPoint direction) => ((float)direction.X * horizontal + (float)direction.Z * depth) / scale;

        GetTree().Root.GuiEmbedSubwindows = true;
        var dialog = new OverwatchWindow { Theme = _hud.GetChild<Control>(0).Theme, Transient = true, Exclusive = true };
        _overwatchWindow = dialog;
        _hud.AddChild(dialog);
        dialog.Configure(actor.Rotation, Project, Preview, OverwatchRefusal);
        dialog.Canceled += CloseOverwatch;
        dialog.CloseRequested += CloseOverwatch;
        dialog.Confirmed += () =>
        {
            if (_overwatchWindow != dialog) return;
            OverwatchArc arc = dialog.Selection;
            CloseOverwatch();
            if (_combat != fight || fight.Active != actor || fight.Turn.Round != round || CombatAnimationBlocksInput) return;
            ApplyCombatResult(fight.Execute(CombatActionProposal.Overwatch(actor.Id, arc)));
        };
        dialog.PopupCenteredClamped(new Vector2I(370, 288), .9f);
    }

    private void CloseOverwatch()
    {
        if (_overwatchWindow is not { } dialog) return;
        _overwatchWindow = null;
        dialog.Hide();
        dialog.QueueFree();
    }

    private static string OverwatchRefusal(CombatActionStatus status) => status == CombatActionStatus.OverwatchUnavailable
        ? "Overwatch exige uma arma em modo de disparo simples."
        : Refusal(status);

    private string OverwatchMessage(OverwatchArmed armed) =>
        $"{CombatName(armed.CombatantId)} entrou em Overwatch · {armed.ActionPointsReserved} AP · cone de {armed.Arc.AngleDegrees}°";

    private string OverwatchMessage(OverwatchTriggered reaction) =>
        $"{CombatName(reaction.CombatantId)} disparou em reação contra {CombatName(reaction.TargetId)}";
}
