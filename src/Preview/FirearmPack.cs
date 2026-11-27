using System;
using System.Collections.Generic;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private const string PackAnimationModel = CharacterDirectory + "WeaponPack_FO4_Anims.glb";
    private const string LongGunAnimationModel = CharacterDirectory + "WeaponPackLongGuns_FO4_Anims.glb";

    private sealed record FirearmGrip(Vector3 PrimaryWrist, Vector3 SupportWrist, Quaternion SupportRotation);

    private sealed record FirearmProfile(int Pid, string Folder, int FireVariants, bool EjectsOnShot = true,
        bool TwoHanded = false, int AutomaticRpm = 0, FirearmGrip? Grip = null)
    {
        public string Model => $"res://Assets/Weapons/WeaponPack/{Folder}.glb";
        public string Reload => Folder + "_Reload";
        public string Shot => Folder + "_Shot";
        public string Burst => Folder + "_Burst";
        public string Audio(string cue) => $"res://Assets/Audio/FO4/WeaponPack/{Folder}/{cue}.wav";
        public string Fire(int variant) => Audio($"Fire{1 + (uint)variant % (uint)FireVariants}");
        public string Stance(string pistolClip) => TwoHanded ? "LongGun_" + pistolClip["Pistol_".Length..] : pistolClip;
    }

    private static readonly Dictionary<int, FirearmProfile> FirearmPack = new()
    {
        [8] = new(8, "Mothman6520", 3, EjectsOnShot: false),
        // Vault 13 AnimsF4CW10mmSMG uses the rifle pose in third person. The contacts
        // come from FO4 SubmachineGun/Player/WPNAssemblyPose.hkx, cross-checked against
        // C1PH3RR's WD_10mmSMG clips. Rangemaster ships its own third-person assembly pose.
        [9] = new(9, "Vault13SMG", 1, TwoHanded: true, AutomaticRpm: 540, Grip: new(
            new Vector3(3.131f, 7.729f, -3.206f), new Vector3(-4.290f, 30.607f, -1.671f),
            new Quaternion(-.716f, -.206f, .093f, .661f).Normalized())),
        [10] = new(10, "Rangemaster", 1, TwoHanded: true, Grip: new(
            new Vector3(3.121f, 7.734f, -3.204f), new Vector3(-4.497f, 30.596f, -2.183f),
            new Quaternion(-.717f, -.205f, .097f, .659f).Normalized())),
        [18] = new(18, "DesertEagle", 1),
        [22] = new(22, "Alex14mm", 1),
    };

    private static FirearmProfile? Firearm(CombatWeapon? weapon) =>
        weapon?.Pid is int pid ? FirearmPack.GetValueOrDefault(pid) : null;

    private static Transform3D FirearmHolsterMount(Skeleton3D skeleton, bool longGun, Hand hand, out string bone)
    {
        // The right-side sockets from Classic Holstered Weapons v1.10 in native bone space.
        // The plugin composes its Euler values Y, Z, X before attaching the NIF weapon.
        bone = longGun ? "Chest" : hand == Hand.Right ? "RLeg_Thigh" : "LLeg_Thigh";
        string sourceBone = longGun ? "Chest" : "RLeg_Thigh";
        Vector3 angles = longGun ? new(-1.467466f, -1.231682f, 1.663497f) : new(1.857521f, 1.570796f, 0);
        Vector3 offset = longGun ? new(17.894257f, -12.836738f, 6.571038f) : new(8.335701f, -.659389f, 9.937208f);
        Basis pose = new Basis(Vector3.Up, angles.X) * new Basis(Vector3.Back, angles.Y)
            * new Basis(Vector3.Right, angles.Z) * PistolGripBasis;
        if (hand == Hand.Right) return new Transform3D(pose, offset);
        Basis source = skeleton.GetBoneGlobalRest(skeleton.FindBone(sourceBone)).Basis;
        Basis destination = skeleton.GetBoneGlobalRest(skeleton.FindBone(bone)).Basis.Inverse();
        Basis mirror = destination * PistolLateralReflection * source;
        return new Transform3D(mirror * pose * PistolLateralReflection, mirror * offset);
    }

    private static bool IsPackReload(string clip) =>
        PistolClipBase(clip) is var name && name != PistolReload && name.EndsWith("_Reload", StringComparison.Ordinal);

    private static bool IsPackShot(string clip) => PistolClipBase(clip) is var name
        && (name.EndsWith("_Shot", StringComparison.Ordinal) || name.EndsWith("_Burst", StringComparison.Ordinal));

    private static float ReloadCueTime(ActorRig rig, FirearmProfile profile, string cue, float fallback)
    {
        if (!rig.Events.TryGetValue(profile.Reload, out var events)) return fallback;
        foreach (var (name, time) in events)
            if (name.StartsWith("SoundPlay.", StringComparison.OrdinalIgnoreCase) && name.EndsWith(cue, StringComparison.OrdinalIgnoreCase))
                return time;
        return fallback;
    }

    private static void AnimateNativeWeaponParts(ActorRig rig, PistolVisual visual, string clip, float time)
    {
        var skeleton = visual.NativeSkeleton;
        // Compare the part's pose and rest in the animated Weapon bone's own space.
        int root = skeleton.FindBone("Weapon");
        Transform3D restToWeapon = skeleton.GetBoneGlobalRest(root).AffineInverse();
        Transform3D poseToWeapon = skeleton.GetBoneGlobalPose(root).AffineInverse();
        Transform3D gltfToNif = new(PistolGripBasis, Vector3.Zero);
        Transform3D nifToGltf = gltfToNif.AffineInverse();
        bool animated = IsPackShot(clip) || IsPackReload(clip);
        foreach (var (node, part, rest) in visual.NativeMechanisms)
        {
            if (part < 0) continue;
            string boneName = skeleton.GetBoneName(part);
            if (animated)
            {
                Transform3D neutral = restToWeapon * skeleton.GetBoneGlobalRest(part);
                Transform3D posed = poseToWeapon * skeleton.GetBoneGlobalPose(part);
                node.Transform = nifToGltf * posed * neutral.AffineInverse() * gltfToNif * rest;
            }
            else node.Transform = rest;
            float shown = PistolEvent(rig, clip, "UnCullBone." + boneName, float.PositiveInfinity);
            float hidden = PistolEvent(rig, clip, "CullBone." + boneName, float.PositiveInfinity);
            node.Visible = !animated || time < hidden || time >= shown;
            // The spare speedloader enters only during the authored reload sequence.
            if (boneName == "WeaponMagazineChild3")
                node.Visible = IsPackReload(clip) && time >= ReloadCueTime(rig, visual.Profile, "BoltOpen", .9f)
                    && time < ReloadCueTime(rig, visual.Profile, "BoltClose", 3.8f);
        }
    }
}
