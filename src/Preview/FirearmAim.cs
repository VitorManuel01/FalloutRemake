using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private sealed record FirearmShot(Vector3 Target, bool Automatic, Action<Vector3> Release);
    private const string FirearmGripData = CharacterDirectory + "WeaponPackGrips_FO4.json";
    private const string SecondFirearmGripData = CharacterDirectory + "WeaponPack2Grips_FO4.json";
    private const string ThirdFirearmGripData = CharacterDirectory + "WeaponPack3Grips_FO4.json";
    private const string FourthFirearmGripData = CharacterDirectory + "WeaponPack4Grips_FO4.json";
    private const string FifthFirearmGripData = CharacterDirectory + "WeaponPack5Grips_FO4.json";
    private Dictionary<string, Dictionary<string, Dictionary<string, float[]>>>? _firearmFingerData;

    private (int Bone, Quaternion Rotation)[] LoadFirearmFingers(FirearmProfile profile, Skeleton3D skeleton, string hand)
    {
        if (profile.Grip == null) return Array.Empty<(int, Quaternion)>();
        if (_firearmFingerData == null)
        {
            _firearmFingerData = new();
            foreach (string path in new[]
                     { FirearmGripData, SecondFirearmGripData, ThirdFirearmGripData, FourthFirearmGripData, FifthFirearmGripData })
            {
                if (!Godot.FileAccess.FileExists(path)) continue;
                var loaded = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, float[]>>>>(
                    Godot.FileAccess.GetFileAsString(path));
                if (loaded == null) continue;
                foreach (var (folder, posesByHand) in loaded) _firearmFingerData[folder] = posesByHand;
            }
        }
        if (!_firearmFingerData.TryGetValue(profile.Presentation, out var poses) || !poses.TryGetValue(hand, out var fingers))
            return Array.Empty<(int, Quaternion)>();
        return fingers.Where(f => f.Value.Length == 4).Select(f => (
            Bone: skeleton.FindBone(f.Key), Rotation: new Quaternion(f.Value[0], f.Value[1], f.Value[2], f.Value[3]).Normalized()))
            .Where(f => f.Bone >= 0).ToArray();
    }

    private void ApplyHeldFirearmPose(ActorRig rig, PistolVisual visual, Skeleton3D skeleton)
    {
        bool inRight = visual.Model.GetParent() == visual.Right;
        if (!inRight && visual.Model.GetParent() != visual.Left || !visual.Model.Visible) return;
        if (visual.Shots.TryDequeue(out FirearmShot? shot))
        {
            visual.SolvedShot = shot;
            if (!shot.Automatic) visual.ReleasedAim = shot.Target;
        }
        AnimationPlayer? player = rig.Player;
        string clip = player?.CurrentAnimation.ToString() ?? "";
        bool firing = IsPistolShotClip(clip);
        int weaponBone = inRight ? visual.Right.BoneIdx : visual.Left.BoneIdx;
        Transform3D weapon = skeleton.GetBoneGlobalPose(weaponBone);
        if (visual.Profile.Grip is { } grip)
        {
            bool wieldedPose = IsPistolLoop(clip) || firing;
            bool leverCycle = visual.Profile.LeverAction && IsPackCycle(clip);
            ApplyFirearmGrip(visual, skeleton, weapon, grip, inRight, wieldedPose, leverCycle);
            if (wieldedPose)
                foreach (var (bone, rotation) in inRight ? visual.RightFingerPose : visual.LeftFingerPose)
                    skeleton.SetBonePoseRotation(bone, rotation);
        }
        if (visual.ChestBone < 0) return;
        Transform3D chest = skeleton.GetBoneGlobalPose(visual.ChestBone);
        // Keep the aim correction fixed after release so the authored shoulder and arm recoil survives.
        bool preserveRecoil = visual.Profile.BreakAction && firing;
        if (preserveRecoil && shot == null && visual.ShotAimCorrectionInWorld is { } releasedCorrection && player != null)
        {
            double length = player.CurrentAnimationLength;
            double recovery = Math.Min(.26, length * .4);
            float settle = Mathf.SmoothStep(0, 1, (float)((player.CurrentAnimationPosition - length + recovery) / recovery));
            // The combat facing can settle on another hex direction after the strike. Keep the recoil
            // relative to the released aim in world space while the lower body finishes that turn.
            Transform3D recoilingChest = skeleton.GlobalTransform.AffineInverse() * releasedCorrection * chest;
            skeleton.SetBoneGlobalPose(visual.ChestBone, recoilingChest.InterpolateWith(chest, settle));
            return;
        }

        CombatantState? hover = rig == _playerRig && !IsPistolActionClip(clip) && !firing
            ? HoveredFirearmTarget(rig) : null;
        // Hold the selected aim through automatic fire. Per-round hits and misses are
        // projectile results and must not move the shooter's chest between rounds.
        Vector3? target = shot?.Target ?? (firing ? visual.ReleasedAim ?? visual.AttackAim?.Invoke()
            : hover == null ? null : PistolTargetPoint(hover, HitLocation.Torso, null));
        if (visual.BurstAim is { } burstAim && (shot?.Automatic == true || firing))
            target = burstAim;
        if (target is not Vector3 point) return;

        Transform3D barrel = weapon * visual.Model.Transform * visual.LocalMuzzle;
        Vector3 bore = -barrel.Basis.Z.Normalized();
        Vector3 toTarget = skeleton.ToLocal(point) - chest.Origin;
        if (toTarget.LengthSquared() < 1e-6f) return;

        // Rotate the authored upper-body pose as a unit. Both wrists and the grip keep
        // their relative transforms while the actual, off-axis muzzle aims at the target.
        Vector3 muzzleOffset = barrel.Origin - chest.Origin;
        Vector3 eccentricity = muzzleOffset.Slide(bore);
        float distance = toTarget.Length();
        float forwardReach = muzzleOffset.Dot(bore);
        float minimumReach = Math.Max(0, forwardReach + .05f / skeleton.GlobalBasis.Z.Length());
        float aimReach = Mathf.Sqrt(Math.Max(0, distance * distance - eccentricity.LengthSquared()));
        Vector3 onBore = eccentricity + bore * Math.Max(minimumReach, aimReach);
        if (onBore.LengthSquared() < 1e-6f) return;
        var correction = new Basis(new Quaternion(onBore.Normalized(), toTarget.Normalized()));
        // At contact range bring the upper body and the gun back together, so the
        // target remains beyond the muzzle instead of producing a backwards tracer.
        Vector3 pivot = chest.Origin + toTarget.Normalized() * Math.Min(0, distance - onBore.Length());
        var correctedChest = new Transform3D(correction * chest.Basis, pivot);
        if (preserveRecoil && shot != null)
            visual.ShotAimCorrectionInWorld = skeleton.GlobalTransform * correctedChest * chest.AffineInverse();
        skeleton.SetBoneGlobalPose(visual.ChestBone, correctedChest);
    }

    private static void ApplyFirearmGrip(PistolVisual visual, Skeleton3D skeleton, Transform3D weapon, FirearmGrip grip,
        bool rightHand, bool useSupportHand, bool anchorAtSupport)
    {
        Basis side = rightHand ? Basis.Identity : PistolLateralReflection;
        Basis nifToModel = PistolGripBasis.Inverse();
        // The lever clip moves the trigger wrist away from its grip while the support wrist stays on the stock.
        int anchorWrist = skeleton.FindBone(rightHand != anchorAtSupport ? "RArm_Hand" : "LArm_Hand");
        Vector3 wristInSocket = weapon.AffineInverse() * skeleton.GetBoneGlobalPose(anchorWrist).Origin;
        Vector3 anchor = anchorAtSupport ? grip.SupportWrist : grip.PrimaryWrist;
        Basis mount = visual.Model.Basis;
        visual.Model.Position = wristInSocket - mount * (nifToModel * side * anchor);
        if (!useSupportHand || anchorAtSupport) return;

        Transform3D toSkeleton = weapon * visual.Model.Transform * new Transform3D(nifToModel, Vector3.Zero);
        BendFirearmSupportArm(skeleton, rightHand ? "LArm_" : "RArm_", toSkeleton * (side * grip.SupportWrist));
    }

    private static void BendFirearmSupportArm(Skeleton3D skeleton, string side, Vector3 contact)
    {
        int upper = skeleton.FindBone(side + "UpperArm");
        int forearm = skeleton.FindBone(side + "ForeArm1");
        int wrist = skeleton.FindBone(side + "Hand");
        if (upper < 0 || forearm < 0 || wrist < 0) return;
        Transform3D shoulder = skeleton.GetBoneGlobalPose(upper);
        Transform3D elbow = skeleton.GetBoneGlobalPose(forearm);
        Vector3 hand = skeleton.GetBoneGlobalPose(wrist).Origin;
        Vector3 upperArm = elbow.Origin - shoulder.Origin, lowerArm = hand - elbow.Origin;
        float upperLength = upperArm.Length(), lowerLength = lowerArm.Length();
        Vector3 reach = contact - shoulder.Origin;
        if (reach.LengthSquared() < 1e-4f || upperLength < .01f || lowerLength < .01f) return;
        Vector3 direction = reach.Normalized();
        float distance = Mathf.Clamp(reach.Length(), Mathf.Abs(upperLength - lowerLength) + .01f, upperLength + lowerLength - .01f);
        Vector3 bend = upperArm.Slide(direction);
        if (bend.LengthSquared() < 1e-4f) bend = lowerArm.Slide(direction);
        if (bend.LengthSquared() < 1e-4f) return;
        float elbowAlong = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2 * distance);
        float elbowAcross = Mathf.Sqrt(Math.Max(0, upperLength * upperLength - elbowAlong * elbowAlong));
        Vector3 newUpper = direction * elbowAlong + bend.Normalized() * elbowAcross;
        Vector3 newElbow = shoulder.Origin + newUpper, wristPosition = shoulder.Origin + direction * distance;
        var upperTurn = new Basis(new Quaternion(upperArm.Normalized(), newUpper.Normalized()));
        var lowerTurn = new Basis(new Quaternion((upperTurn * lowerArm).Normalized(), (wristPosition - newElbow).Normalized()));
        skeleton.SetBoneGlobalPose(upper, new Transform3D(upperTurn * shoulder.Basis, shoulder.Origin));
        skeleton.SetBoneGlobalPose(forearm, new Transform3D(lowerTurn * upperTurn * elbow.Basis, newElbow));
        // The forearm carries the wrist and fingers with it, preserving their authored local rotations.
    }

    private void SetFirearmAttackAim(Node3D node, Func<Vector3> aim, bool automatic)
    {
        if (RigOf(node)?.Pistol is { } visual)
        {
            visual.ReleasedAim = null;
            visual.AttackAim = aim;
            visual.BurstAim = automatic ? aim() : null;
            visual.ShotAimCorrectionInWorld = null;
        }
    }
}
