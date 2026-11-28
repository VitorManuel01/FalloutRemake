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
        bool wasRunning = _playerRunRequested && !InCombat;
        int? hex = GroundHexAtScreen(screen);
        ulong now = Time.GetTicksMsec();
        bool sameTargetDoubleClick = hex.HasValue && _lastMovementClickHex == hex && now - _lastMovementClickTime <= 500;
        bool run = wasRunning || doubleClick || sameTargetDoubleClick;
        _lastMovementClickHex = hex; _lastMovementClickTime = now;
        if ((doubleClick || sameTargetDoubleClick) && hex.HasValue && _walker?.Moving == true
            && _walker.RemainingRoute.LastOrDefault(-1) == hex.Value)
        { CancelFriendlyInteraction(); SetPlayerRunning(true); return; }
        WalkAtScreen(screen, run);
        if (run && _walker?.Moving == true) SetPlayerRunning(true);
    }
    private bool CombatAnimationBlocksInput => CombatAnimationCoreBusy || VatsQueueBusy;
    /// <summary>An attack, reload or presentation still playing (the VATS queue waits on this, not on itself).</summary>
    private bool CombatAnimationCoreBusy => PlayerAttackAnimating || PlayerReloadAnimating
        || Time.GetTicksMsec() < _combatBusyUntil || _presentationQueue.Count > 0;
}
