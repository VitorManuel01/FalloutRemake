using System;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private int _reactionSideToggle;

    private static void AdvancePhysicalReaction(ActorRig rig, float dt)
    {
        if (dt <= 0) return;

        // Critically-damped style return-to-rest for displacement and rotational flinch/dodge.
        if (rig.ReactionOffset.LengthSquared() > 1e-6f || rig.ReactionVelocity.LengthSquared() > 1e-6f)
        {
            Vector3 accel = -rig.ReactionOffset * 95f - rig.ReactionVelocity * 16f;
            rig.ReactionVelocity += accel * dt;
            rig.ReactionOffset += rig.ReactionVelocity * dt;
            if (rig.ReactionOffset.LengthSquared() < 1e-6f && rig.ReactionVelocity.LengthSquared() < 1e-4f)
            {
                rig.ReactionOffset = Vector3.Zero;
                rig.ReactionVelocity = Vector3.Zero;
            }
        }

        if (rig.ReactionTilt.LengthSquared() > 1e-6f || rig.ReactionTiltVelocity.LengthSquared() > 1e-6f)
        {
            Vector3 tiltAccel = -rig.ReactionTilt * 110f - rig.ReactionTiltVelocity * 17f;
            rig.ReactionTiltVelocity += tiltAccel * dt;
            rig.ReactionTilt += rig.ReactionTiltVelocity * dt;
            if (rig.ReactionTilt.LengthSquared() < 1e-6f && rig.ReactionTiltVelocity.LengthSquared() < 1e-4f)
            {
                rig.ReactionTilt = Vector3.Zero;
                rig.ReactionTiltVelocity = Vector3.Zero;
            }
        }
    }

    private void TriggerHitReaction(Node3D defenderNode, Vector3 attackerWorldPos, int damage, int maxHp,
        HitLocation location, WeaponAttackType attackType, bool critical, DamageFlags flags)
    {
        if (!AnimateCombat || RigOf(defenderNode) is not { } rig || !IsInstanceValid(rig.Model)) return;

        Vector3 delta = defenderNode.GlobalPosition - attackerWorldPos;
        delta.Y = 0;
        Vector3 pushDir = delta.LengthSquared() > 1e-5f ? delta.Normalized() : Vector3.Back;

        // Convert world knockback direction into node-local XZ space for rig.Model.Position offset.
        Vector3 localPush = defenderNode.GlobalTransform.Basis.Inverse() * pushDir;
        localPush.Y = 0;
        if (localPush.LengthSquared() > 1e-5f) localPush = localPush.Normalized();

        Vector3 modelLocalPush = rig.Model.GlobalTransform.Basis.Inverse() * pushDir;
        bool hitFromBack = modelLocalPush.Z < -0.25f;
        string? hitClip = null;
        if (rig.Player is { } player && IsInstanceValid(player))
        {
            hitClip = (critical || (flags & (DamageFlags.KnockedDown | DamageFlags.KnockedOut)) != 0)
                ? FirstAnimation(player, "Hit_Stagger_Back", "Hit_Chest_Front", "Hit_React", "HitReact", "Hit_Reaction")
                : hitFromBack
                    ? FirstAnimation(player, "Hit_Chest_Back", "Hit_Chest_Front", "Hit_React", "HitReact", "Hit_Reaction")
                    : location switch
                    {
                        HitLocation.Head or HitLocation.Eyes => FirstAnimation(player, "Hit_Head_Front", "Hit_Chest_Front"),
                        HitLocation.LeftArm => FirstAnimation(player, "Hit_LeftArm_Front", "Hit_Chest_Front"),
                        HitLocation.RightArm => FirstAnimation(player, "Hit_RightArm_Front", "Hit_Chest_Front"),
                        HitLocation.LeftLeg => FirstAnimation(player, "Hit_LeftLeg_Front", "Hit_Chest_Front"),
                        HitLocation.RightLeg or HitLocation.Groin => FirstAnimation(player, "Hit_RightLeg_Front", "Hit_Chest_Front"),
                        _ => ((++_reactionSideToggle & 1) == 0)
                            ? FirstAnimation(player, "Hit_Chest_Front", "Hit_Stagger_Medium", "Hit_React", "HitReact", "Hit_Reaction")
                            : FirstAnimation(player, "Hit_Stagger_Medium", "Hit_React", "Hit_Chest_Front", "HitReact", "Hit_Reaction")
                    };
            hitClip ??= FirstAnimation(player, "Hit_React", "HitReact", "Hit_Reaction");
        }

        // Gentle procedural impulse when an authentic skeletal FO4 hit clip is playing; full impulse on creatures.
        float impulseScale = hitClip != null ? 0.35f : 1.0f;
        float severity = Mathf.Clamp((float)Math.Max(1, damage) / Math.Max(1, maxHp), 0.25f, 1.35f) * impulseScale;
        if (critical) severity = MathF.Min(1.6f * impulseScale, severity * 1.3f);
        if (attackType is WeaponAttackType.Throw or WeaponAttackType.Ranged) severity *= 1.05f;

        float knock = 0.14f * severity;
        rig.ReactionOffset = localPush * knock;
        rig.ReactionVelocity = localPush * (0.9f * severity);

        // Directional pitch/yaw/roll in model local axes (model faces -Z, so local +Z is backwards).
        float backPitch = 0.22f * severity;
        float yawTwist = 0f;
        float sideRoll = 0f;
        switch (location)
        {
            case HitLocation.Head or HitLocation.Eyes:
                backPitch = 0.34f * severity;
                sideRoll = ((++_reactionSideToggle & 1) == 0 ? 1f : -1f) * 0.12f * severity;
                break;
            case HitLocation.LeftArm:
                yawTwist = -0.30f * severity;
                sideRoll = -0.18f * severity;
                break;
            case HitLocation.RightArm:
                yawTwist = 0.30f * severity;
                sideRoll = 0.18f * severity;
                break;
            case HitLocation.LeftLeg or HitLocation.RightLeg or HitLocation.Groin:
                rig.ReactionOffset += new Vector3(0, -0.07f * severity, 0);
                backPitch = -0.18f * severity;
                sideRoll = (location == HitLocation.LeftLeg ? -0.15f : 0.15f) * severity;
                break;
            default:
                yawTwist = ((++_reactionSideToggle & 1) == 0 ? 1f : -1f) * 0.10f * severity;
                break;
        }
        if ((flags & (DamageFlags.KnockedDown | DamageFlags.KnockedOut)) != 0)
            backPitch = MathF.Max(backPitch, 0.45f * impulseScale);

        rig.ReactionTilt = new Vector3(backPitch, yawTwist, sideRoll);
        rig.ReactionTiltVelocity = new Vector3(backPitch * 3.5f, yawTwist * 3.5f, sideRoll * 3.5f);

        bool knockdown = (flags & (DamageFlags.KnockedDown | DamageFlags.KnockedOut)) != 0;
        if (rig.Player is { } hitPlayer && IsInstanceValid(hitPlayer))
        {
            string currentAnim = hitPlayer.IsPlaying() ? hitPlayer.CurrentAnimation.ToString() : "";
            bool busyWithPriorityClip = currentAnim.StartsWith("Attack_", StringComparison.Ordinal)
                || currentAnim.StartsWith("Equip_Spear", StringComparison.Ordinal)
                || currentAnim.StartsWith("Unequip_Spear", StringComparison.Ordinal)
                || IsPistolShotClip(currentAnim) || IsPistolActionClip(currentAnim)
                || currentAnim is "KnockedDown" or "GetUp";
            if (knockdown && hitPlayer.HasAnimation("KnockedDown"))
            {
                hitPlayer.ClearQueue();
                hitPlayer.SpeedScale = (float)EffectiveAnimationSpeed;
                if (currentAnim == "KnockedDown") hitPlayer.Stop();
                hitPlayer.Play("KnockedDown", 0.08);
            }
            else if (hitClip != null && !busyWithPriorityClip)
            {
                hitPlayer.SpeedScale = (float)EffectiveAnimationSpeed;
                if (currentAnim == hitClip) hitPlayer.Stop();
                hitPlayer.Play(hitClip, 0.06);
            }
        }
    }

    private void TriggerMissReaction(Node3D defenderNode, Vector3 attackerWorldPos, CombatantState defender,
        WeaponAttackType attackType, int roll, int chance)
    {
        if (!AnimateCombat || RigOf(defenderNode) is not { } rig || !IsInstanceValid(rig.Model)) return;

        Vector3 towardAttacker = attackerWorldPos - defenderNode.GlobalPosition;
        towardAttacker.Y = 0;
        Vector3 dir = towardAttacker.LengthSquared() > 1e-5f ? towardAttacker.Normalized() : Vector3.Forward;

        // Turn defender toward incoming attack for visual clarity.
        rig.Yaw = CreatureYaw(new GroundPoint(dir.X, dir.Z));

        bool isHuman = !defender.Pid.HasValue || defender.Pid == CameronPid;
        int margin = Math.Max(0, roll - chance);
        bool block = isHuman
            && attackType is WeaponAttackType.Unarmed or WeaponAttackType.Melee
            && margin <= Math.Max(10, defender.EffectiveArmorClass);

        if (block)
        {
            bool hasSpear = (rig == _playerRig && PlayerArmed) || WeaponForRig(rig)?.Pid == SpearPid;
            string? blockClip = rig.Player is { } bp && IsInstanceValid(bp)
                ? (hasSpear
                    ? FirstAnimation(bp, SpearInLeftHand ? "Block_2HM_L" : "Block_2HM", "Block_H2H", "Block", "Parry", "Hit_Block")
                    : FirstAnimation(bp, "Block_H2H", "Block", "Parry", "Hit_Block"))
                : null;
            float blockScale = blockClip != null ? 0.45f : 1.0f;

            // Compact guard brace / parry shift.
            Vector3 localBack = defenderNode.GlobalTransform.Basis.Inverse() * (-dir);
            localBack.Y = 0;
            if (localBack.LengthSquared() > 1e-5f) localBack = localBack.Normalized();
            rig.ReactionOffset = localBack * (0.06f * blockScale);
            rig.ReactionVelocity = localBack * (0.45f * blockScale);
            rig.ReactionTilt = new Vector3(-0.14f, -0.22f, 0.12f) * blockScale;
            rig.ReactionTiltVelocity = new Vector3(-0.6f, -1.2f, 0.6f) * blockScale;

            if (blockClip != null && rig.Player is { } blockPlayer && IsInstanceValid(blockPlayer)
                && !OneShot(rig, blockPlayer.CurrentAnimation.ToString()))
            {
                blockPlayer.SpeedScale = (float)EffectiveAnimationSpeed;
                blockPlayer.Play(blockClip, 0.08);
            }
            return;
        }

        // Lateral evade sidestep.
        int sign = (++_reactionSideToggle & 1) == 0 ? 1 : -1;
        string? dodgeClip = rig.Player is { } dp && IsInstanceValid(dp)
            ? FirstAnimation(dp, sign < 0 ? "Dodge_Left" : "Dodge_Right", "Dodge_Back", "Dodge", "Evade")
            : null;
        float dodgeScale = dodgeClip != null ? 0.45f : 1.0f;

        Vector3 lateralWorld = new Vector3(-dir.Z, 0, dir.X) * sign;
        Vector3 lateralLocal = defenderNode.GlobalTransform.Basis.Inverse() * lateralWorld;
        lateralLocal.Y = 0;
        if (lateralLocal.LengthSquared() > 1e-5f) lateralLocal = lateralLocal.Normalized();

        rig.ReactionOffset = lateralLocal * (0.21f * dodgeScale);
        rig.ReactionVelocity = lateralLocal * (1.4f * dodgeScale);
        rig.ReactionTilt = new Vector3(0.06f, sign * 0.24f, sign * 0.22f) * dodgeScale;
        rig.ReactionTiltVelocity = new Vector3(0.3f, sign * 1.3f, sign * 1.2f) * dodgeScale;

        if (dodgeClip != null && rig.Player is { } dodgePlayer && IsInstanceValid(dodgePlayer)
            && !OneShot(rig, dodgePlayer.CurrentAnimation.ToString()))
        {
            dodgePlayer.SpeedScale = (float)EffectiveAnimationSpeed;
            dodgePlayer.Play(dodgeClip, 0.08);
        }
    }

    private static string? FirstAnimation(AnimationPlayer player, params string[] names)
    {
        foreach (string name in names)
            if (player.HasAnimation(name)) return name;
        return null;
    }
}
