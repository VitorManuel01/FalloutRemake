using System.Collections.Generic;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private readonly CombatTargetPresentation _combatTargets = new();
    private string? _hoveredCombatEnemy;
    private Vector2 _attackReticleScreen;
    private readonly Dictionary<string, Vector3> _combatEnemyPositions = new();
    private readonly Dictionary<string, ulong> _combatMovingUntil = new();

    private void ClearCombatTargetPresentation()
    {
        _hoveredCombatEnemy = null; _combatEnemyPositions.Clear(); _combatMovingUntil.Clear(); _combatTargets.Clear();
    }
    private void SetCombatHoverTarget(string? id, Vector2 screen)
    {
        if (id != null && id != _hoveredCombatEnemy) _hud.Modular.AppendLog("look", $"Você vê {CombatName(id)}.");
        if (id == null) _combatTargets.SetReticleBadge(null, null, Colors.White);
        _hoveredCombatEnemy = id; _attackReticleScreen = screen; RefreshCombatTargets();
    }
    private void RefreshCombatTargets()
    {
        if (!_combatTargets.IsNodeReady()) return;
        if (_combat == null || InspectorOpen) { ClearCombatTargetPresentation(); return; }
        var highlighted = new Dictionary<string, Node3D>();
        ulong now = Time.GetTicksMsec();
        bool canAim = !_walkMode && _combat.Active?.IsPlayer == true && !CombatAnimationBlocksInput;
        if (!canAim) { _hoveredCombatEnemy = null; _combatTargets.SetReticleBadge(null, null, Colors.White); }
        foreach (var fighter in _combat.Combatants)
        {
            if (fighter.IsPlayer || IsSmileyCombatAlly(fighter) || !fighter.Alive || !_bodies.TryGetValue(fighter.Id, out var body)) continue;
            var rig = _creatureModels.GetValueOrDefault(fighter.Id);
            Vector3 position = rig?.Model.GlobalPosition ?? body.GlobalPosition;
            if (_combatEnemyPositions.TryGetValue(fighter.Id, out Vector3 previous) && position.DistanceSquaredTo(previous) > 1e-6f)
                _combatMovingUntil[fighter.Id] = now + 150;
            _combatEnemyPositions[fighter.Id] = position;
            bool walking = rig?.Moving > 0 || _combatMovingUntil.GetValueOrDefault(fighter.Id) > now;
            if (walking || fighter.Id == _hoveredCombatEnemy) highlighted[fighter.Id] = body;
        }
        _combatTargets.ShowTargets(highlighted, canAim && _hoveredCombatEnemy != null, _attackReticleScreen);
    }
}
