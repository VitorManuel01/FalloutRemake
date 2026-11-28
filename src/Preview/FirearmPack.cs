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

    private sealed record FirearmGrip(Vector3 PrimaryWrist, Vector3 SupportWrist);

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
            new Vector3(3.131f, 7.729f, -3.206f), new Vector3(-4.290f, 30.607f, -1.671f))),
        [10] = new(10, "Rangemaster", 1, TwoHanded: true, Grip: new(
            new Vector3(3.121f, 7.734f, -3.204f), new Vector3(-4.497f, 30.596f, -2.183f))),
        [18] = new(18, "DesertEagle", 1),
        [22] = new(22, "Alex14mm", 1),
    };

    private static FirearmProfile? Firearm(CombatWeapon? weapon) =>
        weapon?.Pid is int pid ? FirearmPack.GetValueOrDefault(pid) : null;

    // Classic Holstered Weapons v1.10 (ClassicHolsteredWeapons.dll, .rdata table at file offset 0x7D218): the node it
    // inserts under a skeleton bone, with the Euler angles (heading, attitude, bank; radians) and offset (game units) of
    // the weapon NIF root in that bone's space. Pistols: WeaponPistolUp under RLeg_Thigh; rifles: WeaponRifleBone under
    // Chest. Its Big Guns and melee sockets are unused here (Big Guns are off by default; the spear has its own back clips).
    private static readonly (string Bone, Vector3 Angles, Vector3 Offset) ChwPistolHolster =
        ("RLeg_Thigh", new(1.857521f, 1.570796f, 0f), new(8.335701f, -.659389f, 9.937208f));
    private static readonly (string Bone, Vector3 Angles, Vector3 Offset) ChwRifleHolster =
        ("Chest", new(-1.467466f, -1.231682f, 1.663497f), new(17.894257f, -12.836738f, 6.571038f));

    // The holstered weapon root in the holster bone's space. CHW fills the node's NiMatrix with F4SE SetEulerAngles
    // (rows of Ry(heading) Rz(attitude) Rx(bank)); the engine's in-memory NiMatrix is the transpose of the column-vector
    // rotation, so the rotation applied is Rx(-bank) Rz(-attitude) Ry(-heading). With it the pistol's barrel (NIF +Y)
    // runs down the thigh (+X) with its top facing forward; the untransposed matrix leaves it sticking out sideways.
    // The weapon's glTF axes are then mapped back to NIF as in the hand (PistolGripBasis). CHW only serves FO4's right-handed weapons: for the left hand the socket is reflected across the
    // body's lateral axis onto the opposite bone (LLeg_Thigh; Chest maps onto itself), as the mirrored "_L" draw is.
    private static Transform3D FirearmHolsterMount(Skeleton3D skeleton, bool longGun, Hand hand, out string bone)
    {
        var (source, angles, offset) = longGun ? ChwRifleHolster : ChwPistolHolster;
        bone = hand == Hand.Left && source.StartsWith("RLeg", StringComparison.Ordinal) ? "L" + source[1..] : source;
        Basis pose = new Basis(Vector3.Right, -angles.Z) * new Basis(Vector3.Back, -angles.Y)
            * new Basis(Vector3.Up, -angles.X) * PistolGripBasis;
        if (hand == Hand.Right) return new Transform3D(pose, offset);
        Basis from = skeleton.GetBoneGlobalRest(skeleton.FindBone(source)).Basis.Orthonormalized();
        Basis to = skeleton.GetBoneGlobalRest(skeleton.FindBone(bone)).Basis.Orthonormalized();
        Basis mirror = to.Inverse() * PistolLateralReflection * from;
        // A reflection on both sides keeps the model right-handed: its front and top follow, its side flips.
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
