using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private const int Pistol10mmPid = 8;
    private const string PistolAnimationModel = CharacterDirectory + "Pistol_FO4_Anims.glb";
    private const string PistolAudio = "res://Assets/Audio/FO4/Pistol10mm/WPN_Pistol10mm_";
    private const string PistolDraw = "Pistol_Draw", PistolHolster = "Pistol_Holster", PistolReady = "Pistol_Ready",
        PistolAim = "Pistol_Aim", PistolWalk = "Pistol_Walk", PistolReload = "Pistol_Reload", PistolShot = "Attack_Firearm_1";
    private const float PistolWalkNaturalSpeed = 1.29f;
    // WeaponBehavior.hkx WPNEquip and WPNUnequip clip triggers.
    private const double Fo4WeaponDrawTime = .410;
    private const double Fo4StowBaseStateLead = .2333333;
    private static readonly string[] PistolClips =
        { PistolDraw, PistolHolster, PistolReady, PistolAim, PistolWalk, PistolReload, PistolShot, CoverFirearmShootClip };
    private static readonly string[] LongGunClips =
        { "LongGun_Draw", "LongGun_Holster", "LongGun_Ready", "LongGun_Aim", "LongGun_Walk" };
    // Invert the exporter conversion: NIF weapon sockets use +Y forward and +Z up; glTF is Y-up.
    private static readonly Basis PistolGripBasis = new(Vector3.Right, Mathf.Pi / 2);
    private static readonly Basis PistolLateralReflection = Basis.Identity.Scaled(new Vector3(-1, 1, 1));

    private sealed class PistolVisual(FirearmProfile profile, Node3D model, Node3D? magazine, Node3D? slide, Node3D? trigger, Node3D muzzle, Node3D? casing,
        BoneAttachment3D right, BoneAttachment3D left, Basis leftGripBasis, Node3D holster, BoneAttachment3D holsterAttachment,
        Node3D rightSupport, Node3D leftSupport,
        Skeleton3D skeleton)
    {
        public FirearmProfile Profile { get; } = profile;
        public Node3D Model { get; } = model;
        public Node3D? Magazine { get; } = magazine;
        public Node3D? Slide { get; } = slide;
        public Node3D? Trigger { get; } = trigger;
        public Node3D Muzzle { get; } = muzzle;
        public Node3D? Casing { get; } = casing;
        public BoneAttachment3D Right { get; } = right;
        public BoneAttachment3D Left { get; } = left;
        public Basis LeftGripBasis { get; } = leftGripBasis;
        // The Classic Holstered Weapons socket: the stowed, still equipped weapon rests here.
        public Node3D Holster { get; } = holster;
        public BoneAttachment3D HolsterAttachment { get; } = holsterAttachment;
        public Hand HolsterHand { get; set; } = Hand.Right;
        public bool InHand => Model.Visible && (Model.GetParent() == Right || Model.GetParent() == Left);
        public Node3D RightSupport { get; } = rightSupport;
        public Node3D LeftSupport { get; } = leftSupport;
        public Vector3 SlideRest { get; } = slide?.Position ?? Vector3.Zero;
        public Vector3 TriggerRest { get; } = trigger?.Rotation ?? Vector3.Zero;
        public Transform3D MagazineSeat { get; } = magazine?.Transform ?? Transform3D.Identity;
        public Skeleton3D NativeSkeleton { get; } = skeleton;
        public (int Bone, Quaternion Rotation)[] RightFingerPose { get; init; } = Array.Empty<(int, Quaternion)>();
        public (int Bone, Quaternion Rotation)[] LeftFingerPose { get; init; } = Array.Empty<(int, Quaternion)>();
        public int ChestBone { get; } = skeleton.FindBone("Chest");
        public Transform3D LocalMuzzle { get; } = model.GlobalTransform.AffineInverse() * muzzle.GlobalTransform;
        public Queue<FirearmShot> Shots { get; } = new();
        public FirearmShot? SolvedShot { get; set; }
        public bool ShotPending => Shots.Count > 0 || SolvedShot != null;
        public Vector3? ReleasedAim { get; set; }
        public Vector3? BurstAim { get; set; }
        public Transform3D? ShotAimCorrectionInWorld { get; set; }
        public Func<Vector3>? AttackAim { get; set; }
        public FirearmPoseModifier? PoseModifier { get; set; }
        public (Node3D Node, int Bone, Transform3D Neutral)[] NativeMechanisms { get; } = model.GetChildren().OfType<Node3D>()
            .Where(n => n.Name.ToString().StartsWith("Mechanism_", StringComparison.Ordinal)
                || profile.Presentation == "Rangemaster" && n == slide)
            .Select(n => (n, Enumerable.Range(0, skeleton.GetBoneCount()).FirstOrDefault(i => skeleton.GetBoneName(i)
                .Equals(n == slide ? "WeaponBolt" : n.Name.ToString()["Mechanism_".Length..], StringComparison.OrdinalIgnoreCase), -1), n.Transform)).ToArray();
        public Hand? ReadyHand { get; set; }
        public (string Clip, Hand Hand, bool Drawing)? Transfer { get; set; }
        public bool ReloadWasEmpty { get; set; }
    }

    private static string PistolClipBase(string clip) => clip.EndsWith("_L", StringComparison.Ordinal) ? clip[..^2] : clip;
    private static bool IsPistolStow(string clip) => PistolClipBase(clip) is PistolHolster or "LongGun_Holster";
    private static bool IsPistolTransfer(string clip) => IsPistolStow(clip) || PistolClipBase(clip) is PistolDraw or "LongGun_Draw";
    private static bool IsPistolActionClip(string clip) => IsPistolTransfer(clip) || PistolClipBase(clip) == PistolReload
        || IsPackReload(clip) || IsPackCycle(clip);
    private static bool IsPistolShotClip(string clip) => PistolClipBase(clip) is PistolShot or CoverFirearmShootClip || IsPackShot(clip);
    private static bool IsPistolLoop(string clip) => PistolClipBase(clip) is PistolReady or PistolAim or PistolWalk
        or "LongGun_Ready" or "LongGun_Aim" or "LongGun_Walk";

    private CombatWeapon? PistolWeapon(ActorRig rig) => rig == _playerRig ? EffectivePlayerWeapon : CombatantForRig(rig)?.Weapon;
    private Hand? PistolHand(ActorRig rig) => Firearm(PistolWeapon(rig)) == null ? null
        : rig == _playerRig ? EffectivePlayerHand : Hand.Right;

    private string? PistolStanceClip(ActorRig rig, string clip) =>
        rig.Pistol is { ReadyHand: { } hand } visual && rig.Player is { } player
            ? PistolHandedClip(player, visual.Profile.Stance(clip), hand) : null;

    private float? PistolAimYaw(ActorRig rig)
    {
        var target = HoveredFirearmTarget(rig);
        if (target == null || CombatNode(target) is not { } node) return null;
        Vector3 offset = node.GlobalPosition - rig.Node.GlobalPosition;
        return CreatureYaw(new GroundPoint(offset.X, offset.Z));
    }

    private CombatantState? HoveredFirearmTarget(ActorRig rig) =>
        rig.Pistol?.ReadyHand != null && _combat != null && _combatHoverKey.StartsWith("attack:", StringComparison.Ordinal)
            ? _combat.Combatants.FirstOrDefault(c => _combatHoverKey.StartsWith($"attack:{c.Id}:", StringComparison.Ordinal)) : null;

    private static string? PistolHandedClip(AnimationPlayer player, string clip, Hand hand)
    {
        string wanted = hand == Hand.Left ? clip + "_L" : clip;
        return player.HasAnimation(wanted) ? wanted : null;
    }

    private PistolVisual? AttachPistol(ActorRig rig)
    {
        if (Firearm(PistolWeapon(rig)) is not { } profile) return null;
        if (rig.Pistol?.Profile == profile) return rig.Pistol;
        if (!Mathf.IsEqualApprox(rig.Spec.Scale, HumanScale)
            || rig.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault() is not { } skeleton
            || skeleton.FindBone("Weapon") < 0 || skeleton.FindBone("WeaponLeft") < 0 || skeleton.FindBone("Chest") < 0
            || skeleton.FindBone("RArm_Hand") < 0 || skeleton.FindBone("LArm_Hand") < 0
            || skeleton.FindBone("RLeg_Thigh") < 0 || skeleton.FindBone("LLeg_Thigh") < 0
            || ActorScene(profile.Model) is not { } pistolScene)
            return null;

        var model = pistolScene.Instantiate<Node3D>();
        if (model.FindChild("PistolMuzzle", true, false) is not Node3D muzzle)
        {
            model.Free();
            return null;
        }
        if (rig.Pistol is { } previous)
        {
            previous.Model.Hide();
            previous.PoseModifier?.QueueFree();
            foreach (Node socket in new[] { previous.Right, previous.Left, previous.RightSupport, previous.LeftSupport, previous.HolsterAttachment })
                socket.QueueFree();
        }
        BoneAttachment3D Socket(string name, string bone)
        {
            var socket = new BoneAttachment3D { Name = name, BoneName = bone };
            skeleton.AddChild(socket);
            return socket;
        }
        var right = Socket("PistolRight", "Weapon");
        var left = Socket("PistolLeft", "WeaponLeft");
        var rightSupport = Socket("PistolRightSupport", "RArm_Hand");
        var leftSupport = Socket("PistolLeftSupport", "LArm_Hand");
        var holsterAttachment = Socket("PistolHolsterBone", profile.TwoHanded ? ChwRifleHolster.Bone : ChwPistolHolster.Bone);
        var holster = new Node3D { Name = "PistolHolsterSocket" };
        holsterAttachment.AddChild(holster);
        // The mirrored animation preserves the authored WeaponLeft rest axes. Match the
        // reflected Weapon socket by reflecting its lateral axis while keeping its front and top.
        Basis weaponRest = skeleton.GetBoneGlobalRest(skeleton.FindBone("Weapon")).Basis.Orthonormalized();
        Basis leftWeaponRest = skeleton.GetBoneGlobalRest(skeleton.FindBone("WeaponLeft")).Basis.Orthonormalized();
        Basis leftGrip = leftWeaponRest.Inverse() * PistolLateralReflection * weaponRest * PistolLateralReflection * PistolGripBasis;

        model.Name = profile.Folder;
        right.AddChild(model);
        model.Transform = new Transform3D(PistolGripBasis, Vector3.Zero);
        var visual = new PistolVisual(profile, model, model.FindChild("PistolMagazine", true, false) as Node3D,
            model.FindChild("PistolSlide", true, false) as Node3D, model.FindChild("PistolTrigger", true, false) as Node3D, muzzle,
            model.FindChild("PistolCasing", true, false) as Node3D, right, left, leftGrip, holster, holsterAttachment,
            rightSupport, leftSupport, skeleton)
        {
            RightFingerPose = LoadFirearmFingers(profile, skeleton, "right"),
            LeftFingerPose = LoadFirearmFingers(profile, skeleton, "left"),
        };
        var aimModifier = new FirearmPoseModifier { Name = "FirearmPose", ApplyPose = s => ApplyHeldFirearmPose(rig, visual, s) };
        skeleton.AddChild(aimModifier);
        visual.PoseModifier = aimModifier;
        // Bone attachments have received the solved pose when this callback runs.
        void ReleaseSolvedShot()
        {
            if (visual.SolvedShot is not { } shot) return;
            visual.SolvedShot = null;
            shot.Release(visual.Muzzle.GlobalPosition);
        }
        skeleton.SkeletonUpdated += ReleaseSolvedShot;
        aimModifier.TreeExiting += () => skeleton.SkeletonUpdated -= ReleaseSolvedShot;
        rig.Pistol = visual;
        model.Hide();
        return rig.Pistol;
    }

    // hand: the weapon is in that hand; otherwise it rests in the holster while still equipped (holstered), or is gone.
    private static void PlacePistol(PistolVisual visual, Hand? hand, bool holstered = false)
    {
        if (hand == null)
        {
            visual.Shots.Clear();
            visual.AttackAim = null;
            visual.ReleasedAim = null;
            visual.BurstAim = null;
            visual.ShotAimCorrectionInWorld = null;
            if (!holstered)
            {
                visual.Model.Hide();
                return;
            }
            visual.Holster.Transform = FirearmHolsterMount(visual.NativeSkeleton, visual.Profile.TwoHanded, visual.HolsterHand, out string bone);
            if (visual.HolsterAttachment.BoneName != bone) visual.HolsterAttachment.BoneName = bone;
        }
        Node3D socket = hand switch { Hand.Right => visual.Right, Hand.Left => visual.Left, _ => visual.Holster };
        if (visual.Model.GetParent() != socket)
        {
            visual.Model.Reparent(socket, false);
            visual.Model.Transform = hand == null ? Transform3D.Identity
                : new Transform3D(hand == Hand.Left ? visual.LeftGripBasis : PistolGripBasis, Vector3.Zero);
        }
        visual.Model.Show();
    }

    private void ShowPistolInHand(ActorRig rig, Hand hand)
    {
        if (AttachPistol(rig) is not { } visual) return;
        visual.ReadyHand = hand;
        visual.Transfer = null;
        PlacePistol(visual, hand);
    }

    private void UpdatePistol(ActorRig rig, bool defeated)
    {
        if (defeated)
        {
            rig.Pistol?.Model.Hide();
            return;
        }
        Hand? active = PistolHand(rig);
        if (active != null && AttachPistol(rig) == null || rig.Pistol == null) return;
        var visual = rig.Pistol!;
        if (active is { } equipped) visual.HolsterHand = equipped;
        if (rig.Player is not { } player) return;
        string current = player.IsPlaying() ? player.CurrentAnimation.ToString() : "";
        string baseClip = PistolClipBase(current);
        bool firing = IsPistolShotClip(current), reloading = baseClip == visual.Profile.Reload || baseClip == PistolReload;
        if (rig == _playerRig && PlayerArmed && !firing && !reloading)
        {
            visual.Transfer = null;
            visual.ReadyHand = null;
            visual.Model.Hide();
            return;
        }
        Hand? desired = (firing || reloading || IsPackCycle(baseClip) || visual.ShotPending) && visual.ReadyHand != null ? visual.ReadyHand
            : RigParticipatingInCombat(rig) ? active : null;
        bool moving = rig.Moving > 0;
        if (desired != visual.ReadyHand && (current.Length == 0 || !OneShot(rig, current)
            || IsPistolTransfer(baseClip)))
        {
            Hand? previous = visual.ReadyHand;
            visual.ReadyHand = desired;
            visual.Transfer = null;
            bool drawing = desired != null;
            if ((desired ?? previous) is { } hand && (desired == null || previous == null)
                && AnimateCombat && PistolHandedClip(player, visual.Profile.Stance(drawing ? PistolDraw : PistolHolster), hand) is { } clip)
            {
                if (drawing || !moving)
                {
                    visual.Transfer = (clip, hand, drawing);
                    player.SpeedScale = (float)EffectiveAnimationSpeed;
                    player.Play(clip, .12);
                    current = clip;
                    baseClip = PistolClipBase(clip);
                }
                string cue = drawing ? "EquipUp" : "EquipDown";
                PlaySfx(visual.Profile.TwoHanded ? visual.Profile.Audio(cue) : PistolAudio + cue + "_01.wav");
            }
        }
        Hand? displayed = visual.ReadyHand;
        if (visual.Transfer is { } transfer)
        {
            if (current == transfer.Clip && (transfer.Drawing || !moving))
            {
                double length = player.GetAnimation(current).Length;
                double position = player.CurrentAnimationPosition;
                bool showing = transfer.Drawing ? position >= Math.Min(length, Fo4WeaponDrawTime)
                    : position < length - Fo4StowBaseStateLead;
                displayed = showing ? transfer.Hand : null;
            }
            else visual.Transfer = null;
        }
        PlacePistol(visual, displayed, holstered: active != null);
        float now = (float)player.CurrentAnimationPosition;
        float release = PistolEvent(rig, baseClip, "HitFrame", .05f);
        float shotTime = now - release;
        if (visual.Profile.AutomaticRpm > 0 && baseClip == visual.Profile.Burst && shotTime >= 0)
            shotTime %= 60f / visual.Profile.AutomaticRpm;
        float cycle = firing
            ? Mathf.Clamp(1f - Mathf.Abs((shotTime - .028f) / .053f), 0f, 1f)
            : PistolWeapon(rig)?.Rounds == 0 ? 1f : 0f;
        float boltClose = ReloadCueTime(rig, visual.Profile, "BoltClose", 1.53f);
        if (reloading)
            cycle = now < boltClose
                ? Mathf.Max(visual.ReloadWasEmpty ? 1f : 0f, Mathf.Clamp((now - boltClose + .18f) / .18f, 0f, 1f))
                : Mathf.Clamp(1f - (now - boltClose) / .07f, 0f, 1f);
        if (visual.Slide is { } slide && visual.Profile.EjectsOnShot && visual.Profile.Presentation != "Rangemaster")
            slide.Position = visual.SlideRest + Vector3.Back * (2.9f * cycle);
        if (visual.Trigger is { } trigger)
            trigger.Rotation = visual.TriggerRest + Vector3.Right * (firing && Mathf.Abs(now - release) < .075f ? -.19f : 0f);
        if (visual.NativeMechanisms.Length > 0) AnimateNativeWeaponParts(rig, visual, baseClip, now);
        UpdatePistolMagazine(rig, visual, reloading ? now : -1f);
    }

    private static float PistolEvent(ActorRig rig, string clip, string name, float fallback) =>
        rig.Events.GetValueOrDefault(clip)?.GetValueOrDefault(name, fallback) ?? fallback;

    private static void UpdatePistolMagazine(ActorRig rig, PistolVisual visual, float time)
    {
        if (visual.Magazine is not { } magazine) return;
        float release = ReloadCueTime(rig, visual.Profile, "MagOut", .167f);
        float insert = ReloadCueTime(rig, visual.Profile, "MagIn", .9f);
        float takeAway = release + .23f, raise = insert - .22f;
        magazine.Visible = time < takeAway || time >= raise;
        magazine.Transform = visual.MagazineSeat;
        if (time < release || time >= insert || !magazine.Visible) return;
        Node3D support = visual.ReadyHand == Hand.Left ? visual.RightSupport : visual.LeftSupport;
        Vector3 carry = visual.Model.ToLocal(support.ToGlobal(new Vector3(6.6f, -1.5f, 0)));
        float weight = time < takeAway ? Mathf.SmoothStep(0, 1, (time - release) / (takeAway - release))
            : Mathf.SmoothStep(0, 1, (insert - time) / (insert - raise));
        magazine.Position = visual.MagazineSeat.Origin.Lerp(carry, weight);
    }

    private double PresentPistolReload(Node3D? node, CombatWeapon weapon, double delay, bool wasEmpty)
    {
        var profile = Firearm(weapon);
        if (profile == null || node == null || RigOf(node) is not { Player: { } player } rig
            || PistolHand(rig) is not { } hand || PistolHandedClip(player, profile.Reload, hand) is not { } clip)
        {
            if (AnimateCombat) SchedulePresentation(delay, () => PlaySfx(profile?.Audio("MagIn")
                ?? CombatSfxResolver.WeaponReload(weapon.SoundCode, SfxExists)));
            return 0;
        }
        double speed = EffectiveAnimationSpeed;
        double duration = player.GetAnimation(clip).Length / speed;
        SchedulePresentation(delay, () =>
        {
            if (!IsInstanceValid(player)) return;
            ShowPistolInHand(rig, hand);
            if (rig.Pistol is { } pistol) pistol.ReloadWasEmpty = wasEmpty;
            player.ClearQueue();
            player.SpeedScale = (float)speed;
            player.Play(clip, .10);
        });
        ScheduleFirearmActionSounds(rig, profile, profile.Reload, delay, profile.ReloadSounds ?? DefaultReloadSounds);
        return duration;
    }

    private void ScheduleFirearmActionSounds(ActorRig rig, FirearmProfile profile, string clip, double delay, IEnumerable<string> cues)
    {
        foreach (string cue in cues)
            foreach (float time in FirearmSoundTimes(rig, clip, cue))
                SchedulePresentation(delay + time / EffectiveAnimationSpeed, () => PlaySfx(profile.Audio(cue)));
    }

    private bool PlayerReloadAnimating => _playerRig?.Player is { } player && IsInstanceValid(player) && player.IsPlaying()
        && (PistolClipBase(player.CurrentAnimation.ToString()) == PistolReload || IsPackReload(player.CurrentAnimation.ToString()));

    private static Animation MirrorPistolClip(Animation source, Skeleton3D skeleton, string path)
    {
        var mirrored = (Animation)source.Duplicate(true);
        var reflection = PistolLateralReflection;
        string OtherSide(string name) => name switch
        {
            "Weapon" => "WeaponLeft", "WeaponLeft" => "Weapon",
            _ when name.StartsWith("RArm", StringComparison.Ordinal) || name.StartsWith("RLeg", StringComparison.Ordinal) => "L" + name[1..],
            _ when name.StartsWith("LArm", StringComparison.Ordinal) || name.StartsWith("LLeg", StringComparison.Ordinal) => "R" + name[1..],
            _ => name
        };
        for (int track = source.GetTrackCount() - 1; track >= 0; track--)
        {
            string trackPath = source.TrackGetPath(track).ToString();
            int colon = trackPath.LastIndexOf(':');
            if (colon < 0 || trackPath[..colon] != path) continue;
            string fromName = trackPath[(colon + 1)..], toName = OtherSide(fromName);
            int from = skeleton.FindBone(fromName), to = skeleton.FindBone(toName);
            if (from < 0 || to < 0) { mirrored.RemoveTrack(track); continue; }
            Transform3D fromRest = skeleton.GetBoneRest(from), toRest = skeleton.GetBoneRest(to);
            Basis fromGlobal = skeleton.GetBoneGlobalRest(from).Basis.Orthonormalized();
            Basis toGlobal = skeleton.GetBoneGlobalRest(to).Basis.Orthonormalized();
            Basis localReflection = toGlobal.Inverse() * reflection * fromGlobal;
            Basis fromParent = fromGlobal * fromRest.Basis.Orthonormalized().Inverse();
            Basis toParent = toGlobal * toRest.Basis.Orthonormalized().Inverse();
            mirrored.TrackSetPath(track, new NodePath($"{path}:{toName}"));
            for (int key = 0; key < source.TrackGetKeyCount(track); key++)
            {
                var value = source.TrackGetKeyValue(track, key);
                if (source.TrackGetType(track) == Animation.TrackType.Rotation3D)
                {
                    var delta = fromRest.Basis.Orthonormalized().Inverse() * new Basis(value.AsQuaternion());
                    Basis result = toRest.Basis.Orthonormalized() * localReflection * delta * localReflection.Inverse();
                    mirrored.TrackSetKeyValue(track, key, result.Orthonormalized().GetRotationQuaternion());
                }
                else if (source.TrackGetType(track) == Animation.TrackType.Position3D)
                    mirrored.TrackSetKeyValue(track, key, toRest.Origin + toParent.Inverse() * reflection * fromParent * (value.AsVector3() - fromRest.Origin));
            }
        }
        return mirrored;
    }
}
