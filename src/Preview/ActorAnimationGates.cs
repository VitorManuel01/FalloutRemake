using System;
using System.Linq;
using FalloutRemake.Runtime.Combat;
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
        && player.IsPlaying() && (player.CurrentAnimation.ToString().StartsWith("Attack_", StringComparison.Ordinal)
            || IsPistolShotClip(player.CurrentAnimation.ToString()) || IsPackCycle(player.CurrentAnimation.ToString()));

    private string? PickAttackClip(ActorRig rig, bool preferHeavy = false, bool preferKick = false, bool burst = false)
    {
        if (rig.Player is not { } player || !IsInstanceValid(player)) return null;
        CombatWeapon? weapon = WeaponForRig(rig);
        if (weapon is { AttackType: FalloutRemake.Import.WeaponAttackType.Ranged, Throws: false })
        {
            if (Firearm(weapon) is { } profile && PistolHand(rig) is { } hand)
            {
                string? authored = !profile.TwoHanded && ActiveCombatCoverKind(rig) != FalloutRemake.Geometry.CoverKind.None
                    ? PistolHandedClip(player, CoverFirearmShootClip, hand) : null;
                string action = burst && profile.AutomaticRpm > 0 ? profile.Burst : profile.Shot;
                if (authored == null && PistolHandedClip(player, action, hand) is { } native
                    && player.GetAnimation(native).Length >= .20f)
                    authored = native;
                authored ??= PistolHandedClip(player, PistolShot, hand);
                if (authored != null)
                {
                    rig.LastAttackClip = authored;
                    return authored;
                }
            }
            string? rangedClip = ActiveCombatCoverKind(rig) != FalloutRemake.Geometry.CoverKind.None
                ? (player.HasAnimation(CoverFirearmShootClip) ? CoverFirearmShootClip : null)
                : (player.HasAnimation("Attack_Firearm_1") ? "Attack_Firearm_1"
                    : player.HasAnimation(CoverFirearmShootClip) ? CoverFirearmShootClip : null);
            if (rangedClip != null)
            {
                rig.LastAttackClip = rangedClip;
                return rangedClip;
            }
        }
        bool useKick = (preferKick || weapon?.Kick == true) && !(rig == _playerRig && PlayerArmed);
        string[] attacks = useKick
            ? new[] { "Attack_Kick_1", "Attack_Kick_Power", "Attack_Kick_Door" }
            : ((rig == _playerRig && PlayerArmed ? rig.Spec.SpearAttacks : null) ?? rig.Spec.Attacks);
        if (rig == _playerRig && PlayerArmed && SpearInLeftHand && attacks.Any(c => player.HasAnimation(c + "_L")))
            attacks = attacks.Select(c => c + "_L").ToArray();
        attacks = attacks.Where(c => player.HasAnimation(c)).ToArray();
        if (attacks.Length == 0 && useKick)
            attacks = rig.Spec.Attacks.Where(c => player.HasAnimation(c)).ToArray();
        if (attacks.Length == 0) return null;

        if (!preferHeavy)
        {
            string[] nonHeavy = attacks.Where(c => !c.Contains("Power", StringComparison.Ordinal)).ToArray();
            if (nonHeavy.Length >= 2) attacks = nonHeavy;
        }

        string chosen;
        if (preferHeavy && attacks.FirstOrDefault(c => c.Contains("Power", StringComparison.Ordinal)) is { } heavy)
        {
            chosen = heavy;
        }
        else if (attacks.Length == 1)
        {
            chosen = attacks[0];
        }
        else
        {
            string[] candidates = attacks.Where(c => c != rig.LastAttackClip).ToArray();
            if (candidates.Length == 0) candidates = attacks;
            uint idx = ++rig.AttackVarietyCounter;
            chosen = candidates[(int)(idx % candidates.Length)];
        }
        rig.LastAttackClip = chosen;
        return chosen;
    }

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
        && AttackClip(rig, node, targetId) is { } clip ? (float)(player.GetAnimation(clip).Length / EffectiveAnimationSpeed) : 0;
}
