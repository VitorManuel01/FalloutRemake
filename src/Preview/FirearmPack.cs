using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private const string PackAnimationModel = CharacterDirectory + "WeaponPack_FO4_Anims.glb";
    private const string LongGunAnimationModel = CharacterDirectory + "WeaponPackLongGuns_FO4_Anims.glb";
    private const string SecondWeaponPackAnimationModel = CharacterDirectory + "WeaponPack2_FO4_Anims.glb";
    private const string ThirdWeaponPackAnimationModel = CharacterDirectory + "WeaponPack3_FO4_Anims.glb";
    private const string FourthWeaponPackAnimationModel = CharacterDirectory + "WeaponPack4_FO4_Anims.glb";
    private const string FifthWeaponPackAnimationModel = CharacterDirectory + "WeaponPack5_FO4_Anims.glb";
    private static readonly string[] FirearmAnimationModels =
        { PackAnimationModel, LongGunAnimationModel, SecondWeaponPackAnimationModel, ThirdWeaponPackAnimationModel,
            FourthWeaponPackAnimationModel, FifthWeaponPackAnimationModel };

    private sealed record FirearmGrip(Vector3 PrimaryWrist, Vector3 SupportWrist);

    private sealed record FirearmProfile(int Pid, string Folder, int FireVariants, bool EjectsOnShot = true,
        bool TwoHanded = false, int AutomaticRpm = 0, FirearmGrip? Grip = null,
        string[]? ReloadSounds = null, bool CycleAfterShot = false, bool EjectsDuringCycle = false, int BurstRecordingRounds = 0,
        bool BreakAction = false, bool LeverAction = false, string? SharedPresentation = null,
        bool WeaponSpaceReload = false, float BurstShotVolumeDb = 0f)
    {
        public string Model => $"res://Assets/Weapons/WeaponPack/{Folder}.glb";
        public string Presentation => SharedPresentation ?? Folder;
        public string Reload => Presentation + "_Reload";
        public string Shot => Presentation + "_Shot";
        public string Burst => Presentation + "_Burst";
        public string Cycle => Presentation + "_Chamber";
        public string Audio(string cue) => $"res://Assets/Audio/FO4/WeaponPack/{Presentation}/{cue}.wav";
        public string Fire(int variant) => Audio($"Fire{1 + (uint)variant % (uint)FireVariants}");
        public string Stance(string pistolClip) => TwoHanded ? "LongGun_" + pistolClip["Pistol_".Length..] : pistolClip;
    }

    private static readonly FirearmProfile RedRyder = new(161, "RedRyder", 1, EjectsOnShot: false, TwoHanded: true,
        CycleAfterShot: true, LeverAction: true,
        Grip: new(new Vector3(4.729f, -5.289f, -.217f), new Vector3(-4.379f, 22.175f, -2.243f)),
        ReloadSounds: new[] { "ReloadStart", "MagIn", "BoltOpen", "BoltClose" });

    private static readonly FirearmProfile Rangemaster = new(10, "Rangemaster", 1, TwoHanded: true,
        Grip: new(new Vector3(3.121f, 7.734f, -3.204f), new Vector3(-4.497f, 30.596f, -2.183f)));

    private static readonly Dictionary<int, FirearmProfile> FirearmPack = new()
    {
        [8] = new(8, "Mothman6520", 3, EjectsOnShot: false),
        // Vault 13 AnimsF4CW10mmSMG uses the rifle pose in third person. The contacts
        // come from FO4 SubmachineGun/Player/WPNAssemblyPose.hkx, cross-checked against
        // C1PH3RR's WD_10mmSMG clips. Rangemaster ships its own third-person assembly pose.
        [9] = new(9, "Vault13SMG", 1, TwoHanded: true, AutomaticRpm: 540, BurstRecordingRounds: 10, Grip: new(
            new Vector3(3.131f, 7.729f, -3.206f), new Vector3(-4.290f, 30.607f, -1.671f))),
        [10] = Rangemaster,
        [18] = new(18, "DesertEagle", 1),
        [22] = new(22, "Alex14mm", 1),
        [23] = new(23, "R91", 1, TwoHanded: true, AutomaticRpm: 647, BurstRecordingRounds: 8,
            Grip: new(new Vector3(5.015f, -4.639f, -.802f), new Vector3(-5.359f, 22.803f, -2.692f))),
        [94] = new(94, "CaravanShotgun", 1, EjectsOnShot: false, TwoHanded: true, BreakAction: true,
            Grip: new(new Vector3(4.897f, -3.780f, -.422f), new Vector3(-4.741f, 21.709f, -1.873f)),
            ReloadSounds: new[] { "Raise", "ActionOpen", "ShellInsert", "ActionClose", "ReturnGrab" }),
        [122] = new(122, "MauserC96", 4,
            Grip: new(new Vector3(3.173f, -5.850f, -3.292f), new Vector3(-4.725f, -3.954f, -7.346f))),
        [143] = new(143, "DKS501", 1, EjectsOnShot: false, TwoHanded: true, CycleAfterShot: true, EjectsDuringCycle: true,
            Grip: new(new Vector3(4.752f, -4.651f, -.296f), new Vector3(-5.274f, 15.745f, -2.815f))),
        [161] = RedRyder,
        [162] = RedRyder with { Pid = 162, Folder = "RedRyderLE", SharedPresentation = "RedRyder" },
        [241] = new(241, "Pistol223", 2, EjectsOnShot: false,
            Grip: new(new Vector3(3.054f, -8.244f, -5.666f), new Vector3(-4.874f, -6.326f, -9.735f)),
            ReloadSounds: new[] { "BoltOpen", "MagIn", "BoltClose", "Charge" }),
        [242] = new(242, "CityKiller", 1, TwoHanded: true, AutomaticRpm: 396, BurstRecordingRounds: 3,
            Grip: new(new Vector3(5.015f, -4.639f, -.802f), new Vector3(-5.359f, 22.803f, -2.692f)),
            ReloadSounds: new[] { "MagOut", "MagIn", "BoltOpen", "BoltClose" }),
        [261] = RedRyder with { Pid = 261 },
        [268] = new(268, "CAWS", 1, TwoHanded: true, AutomaticRpm: 450,
            Grip: new(new Vector3(3.488f, 8.362f, -4.032f), new Vector3(-5.230f, 29.210f, -.447f)),
            ReloadSounds: new[] { "MagOut", "MagIn", "BoltOpen", "BoltClose" }),
        [283] = new(283, "TommyGun", 1, TwoHanded: true, AutomaticRpm: 660, BurstRecordingRounds: 10,
            Grip: new(new Vector3(3.131f, 7.729f, -3.206f), new Vector3(-4.290f, 30.607f, -1.671f)),
            ReloadSounds: new[] { "MagOut", "MagIn", "BoltOpen", "BoltClose" }, WeaponSpaceReload: true),
        [287] = Rangemaster with { Pid = 287, Folder = "RangemasterScoped", SharedPresentation = "Rangemaster" },
        // The P90 mod speeds up its 450 RPM automatic clip by the receiver's 1.66 multiplier.
        [296] = new(296, "P90c", 1, TwoHanded: true, AutomaticRpm: 747,
            Grip: new(new Vector3(3.121f, 7.734f, -3.204f), new Vector3(-6.230f, 18.933f, -5.463f)),
            ReloadSounds: new[] { "MagRelease", "MagOut", "MagIn", "MagHit", "BoltBack", "BoltForward", "Lower1" },
            WeaponSpaceReload: true, BurstShotVolumeDb: -4f),
        [299] = new(299, "PipeRifle", 3, EjectsOnShot: false, TwoHanded: true,
            Grip: new(new Vector3(4.703f, -8.788f, -2.638f), new Vector3(-4.982f, 13.075f, -4.283f)),
            ReloadSounds: new[] { "BoltOpen", "MagIn", "BoltClose" }, WeaponSpaceReload: true),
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

    private static bool IsPackCycle(string clip) => PistolClipBase(clip).EndsWith("_Chamber", StringComparison.Ordinal);

    private static readonly string[] DefaultReloadSounds = { "Safety", "BoltOpen", "MagOut", "Charge", "MagIn", "BoltClose" };
    private static readonly string[] FirearmCycleSounds = { "BoltOpen", "BoltClose" };

    private static IEnumerable<float> FirearmSoundTimes(ActorRig rig, string clip, string cue)
    {
        if (!rig.Events.TryGetValue(clip, out var events)) yield break;
        foreach (var (name, time) in events)
        {
            if (!name.StartsWith("SoundPlay.", StringComparison.OrdinalIgnoreCase)) continue;
            if (FirearmAnimationEventName(name).EndsWith(cue, StringComparison.OrdinalIgnoreCase)) yield return time;
        }
    }

    private static string FirearmAnimationEventName(string name) => name.IndexOf('#') is int i and >= 0 ? name[..i] : name;

    private static float ReloadCueTime(ActorRig rig, FirearmProfile profile, string cue, float fallback)
    {
        return FirearmSoundTimes(rig, profile.Reload, cue).FirstOrDefault(fallback);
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
        // The shared firing clip has unrelated internal magazine tracks. A break action opens only on reload.
        bool reloading = IsPackReload(clip);
        bool weaponSpaceReload = visual.Profile.WeaponSpaceReload;
        bool animated = reloading || !weaponSpaceReload && !visual.Profile.BreakAction && (IsPackShot(clip) || IsPackCycle(clip));
        foreach (var (node, part, rest) in visual.NativeMechanisms)
        {
            if (part < 0) continue;
            string boneName = skeleton.GetBoneName(part);
            bool partAnimated = animated && (visual.Profile.Folder != "Pistol223" || reloading || boneName == "WeaponExtra1");
            if (partAnimated)
            {
                Transform3D posed = poseToWeapon * skeleton.GetBoneGlobalPose(part);
                if (weaponSpaceReload)
                {
                    // These reload tracks are authored directly in the model's weapon space.
                    node.Transform = nifToGltf * posed * gltfToNif;
                }
                else
                {
                    Transform3D neutral = restToWeapon * skeleton.GetBoneGlobalRest(part);
                    Transform3D delta = posed * neutral.AffineInverse();
                    if (visual.Profile.LeverAction && visual.Profile.SharedPresentation != null && boneName == "WeaponExtra3")
                    {
                        // The LE's lever has its own pivot. Apply the shared rotation about that pivot.
                        Vector3 offset = (gltfToNif * rest).Origin - neutral.Origin;
                        delta.Origin += offset - delta.Basis * offset;
                    }
                    node.Transform = nifToGltf * delta * gltfToNif * rest;
                }
            }
            else node.Transform = rest;
            node.Visible = !animated || NativeFirearmPartVisible(rig, clip, boneName, time);
            // The spare speedloader enters only during the authored reload sequence.
            if (visual.Profile.Folder == "Mothman6520" && boneName == "WeaponMagazineChild3")
                node.Visible = IsPackReload(clip) && time >= ReloadCueTime(rig, visual.Profile, "BoltOpen", .9f)
                    && time < ReloadCueTime(rig, visual.Profile, "BoltClose", 3.8f);
            if (visual.Profile.Folder == "PipeRifle" && boneName == "WeaponMagazine")
                node.Visible = reloading;
        }
    }

    private static bool NativeFirearmPartVisible(ActorRig rig, string clip, string bone, float time)
    {
        if (!rig.Events.TryGetValue(clip, out var events)) return true;
        string hideEvent = "CullBone." + bone, showEvent = "UnCullBone." + bone;
        float last = float.NegativeInfinity;
        bool visible = true;
        foreach (var (name, at) in events)
        {
            if (at < last || at > time) continue;
            string eventName = FirearmAnimationEventName(name);
            if (eventName.Equals(hideEvent, StringComparison.OrdinalIgnoreCase)) visible = false;
            else if (eventName.Equals(showEvent, StringComparison.OrdinalIgnoreCase)) visible = true;
            else continue;
            last = at;
        }
        return visible;
    }
}
