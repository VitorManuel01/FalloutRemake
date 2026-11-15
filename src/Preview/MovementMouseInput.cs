using System;
using System.Linq;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private int? _lastMovementClickHex;
    private ulong _lastMovementClickTime;
    private void HandleMovementClick(Vector2 screen, bool doubleClick)
    {
        if (InCombat) { CombatClickAtScreen(screen); return; }
        int? hex = GroundHexAtScreen(screen);
        ulong now = Time.GetTicksMsec();
        bool sameTargetDoubleClick = hex.HasValue && _lastMovementClickHex == hex && now - _lastMovementClickTime <= 500;
        _lastMovementClickHex = hex; _lastMovementClickTime = now;
        if ((doubleClick || sameTargetDoubleClick) && hex.HasValue && _walker?.Moving == true
            && _walker.RemainingRoute.LastOrDefault(-1) == hex.Value)
        { CancelFriendlyInteraction(); SetPlayerRunning(true); return; }
        WalkAtScreen(screen);
        if (doubleClick && _walker?.Moving == true && hex.HasValue && _walker.RemainingRoute.LastOrDefault(-1) == hex.Value) SetPlayerRunning(true);
    }
    private bool CombatAnimationBlocksInput => PlayerAttackAnimating || Time.GetTicksMsec() < _combatBusyUntil;
}
