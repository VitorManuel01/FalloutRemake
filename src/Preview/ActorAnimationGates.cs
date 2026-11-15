using System;
using System.Linq;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private const float RunSpeedMultiplier = 1.7f;
    private bool _playerRunRequested;

    // The navigation controller requests a run; combat never inherits it from exploration.
    private bool PlayerRunning => _playerRunRequested && !InCombat && _walker?.Moving == true;
    private void SetPlayerRunning(bool run) => _playerRunRequested = run && !InCombat;

    // Use this before committing another combat action, together with the existing queued-tween busy gate.
    // Querying the actual clip also covers attacks whose length exceeds the old fixed .85 second delay.
    private bool PlayerAttackAnimating => _playerRig?.Player is { } player && IsInstanceValid(player)
        && player.IsPlaying() && player.CurrentAnimation.ToString().StartsWith("Attack_", StringComparison.Ordinal);

    private string? AttackClip(ActorRig rig, Node3D node, string targetId)
    {
        if (rig.Player is not { } player || !IsInstanceValid(player)) return null;
        string[] attacks = (rig == _playerRig && PlayerArmed ? rig.Spec.SpearAttacks : null) ?? rig.Spec.Attacks;
        if (rig == _playerRig && PlayerArmed && SpearInLeftHand && attacks.Any(c => player.HasAnimation(c + "_L")))
            attacks = attacks.Select(c => c + "_L").ToArray();
        attacks = attacks.Where(c => player.HasAnimation(c)).ToArray();
        return attacks.Length == 0 ? null : attacks[(int)((uint)(node.Name + targetId).GetHashCode() % attacks.Length)];
    }

    private float CreatureAttackAnimationSeconds(Node3D node, string targetId) => RigOf(node) is { Player: { } player } rig
        && AttackClip(rig, node, targetId) is { } clip ? (float)player.GetAnimation(clip).Length : 0;
}
