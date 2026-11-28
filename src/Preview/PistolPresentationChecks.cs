using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private string PistolCheckClip => _playerRig!.Player!.CurrentAnimation.ToString();

    private async Task CheckPistolStowed(CarriedItem pistol)
    {
        await FramesF(2);
        Assert(_campaign!.HeldCarried(Hand.Right)?.Source.Key == pistol.Source.Key
            && _playerRig?.Pistol is { ReadyHand: null } visual && IsHolstered(visual, Hand.Right),
            "The equipped firearm did not rest in its holster when stowed.");
        await AssertFirearmHolster(_playerRig!.Pistol!, Hand.Right);
        string reload = FirearmPack[pistol.Source.Header.Pid].Reload;
        Assert(_playerRig!.Player!.HasAnimation(reload)
            && _playerRig.Player.HasAnimation(reload + "_L"), "The rig did not load both reload clips.");
    }

    private async Task CheckPistolDrawn(string target)
    {
        var profile = _playerRig!.Pistol!.Profile;
        string draw = profile.Stance(PistolDraw), ready = profile.Stance(PistolReady), aim = profile.Stance(PistolAim);
        double until = Time.GetTicksMsec() + 2200;
        bool drew = false;
        do
        {
            await FramesF(1);
            drew |= PistolCheckClip == draw;
        } while (Time.GetTicksMsec() < until && PistolCheckClip != ready);
        PistolVisual visual = _playerRig!.Pistol!;
        Assert(drew && visual.ReadyHand == Hand.Right && visual.Model.GetParent() == visual.Right,
            "The draw did not move the firearm to the right-hand socket.");
        _combatHoverKey = $"attack:{target}:test";
        await FramesF(2);
        Assert(PistolCheckClip == aim, $"The firearm is not playing the aimed pose ({PistolCheckClip}).");
        AssertNativePistolUpright(visual);
        var foe = _combat!.Get(target);
        Vector3 torso = PistolTargetPoint(foe, HitLocation.Torso, null);
        Assert(MuzzleAlignment(visual, torso - visual.Muzzle.GlobalPosition) > .9995f,
            "The aimed animation does not point the bore at the target torso.");
        await AssertNativeFirearmGrip(visual, Hand.Right);
        _focus = (visual.Muzzle.GlobalPosition + torso) * .5f;
        _camera.Size = 5.4f;
        UpdateCamera();
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "pistol-aim.png"));
    }

    private async Task CheckPistolFireAndReload(CombatSession fight, int fullMagazine)
    {
        Assert(IsPistolShotClip(PistolCheckClip),
            $"A successful RPU shot did not play a firearm clip ({PistolCheckClip}).");
        var visual = _playerRig!.Pistol!;
        Node3D? effect = null;
        float muzzleGap = float.PositiveInfinity;
        float alignment = -1;
        void CaptureLaunch(Node node)
        {
            if (node is not Node3D shot || shot.Name != "PistolShotFx") return;
            effect = shot;
            muzzleGap = _world.ToGlobal(shot.Position).DistanceTo(visual.Muzzle.GlobalPosition);
            alignment = MuzzleAlignment(visual, shot.GetMeta("firearm_direction").AsVector3());
        }
        ulong shotDeadline = Time.GetTicksMsec() + 1500;
        _world.ChildEnteredTree += CaptureLaunch;
        try
        {
            while (effect == null && Time.GetTicksMsec() < shotDeadline) await FramesF(1);
        }
        finally { _world.ChildEnteredTree -= CaptureLaunch; }
        Assert(effect != null && (effect.FindChild("SpentCasing", false, false) != null) == visual.Profile.EjectsOnShot,
            "Casing presentation disagreed with the firearm action.");
        Assert(effect!.FindChild("Tracer", false, false) is MeshInstance3D && muzzleGap < .005f,
            $"The tracer started {muzzleGap} world units from the pistol muzzle.");
        Assert(alignment > .9995f, $"The bore and tracer differ at the release frame (cosine {alignment}).");
        Assert(_sfxPlayer.RecentSfx.Any(s => Enumerable.Range(0, visual.Profile.FireVariants)
            .Any(variant => s.Path == visual.Profile.Fire(variant))), "The shot did not play the source firearm sample.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "pistol-shot.png"));
        await WaitWhileF(() => CombatAnimationBlocksInput, 2000);
        Assert(!fight.Turn.Over, "The training target must survive the test shot to exercise the player's reload action.");
        ReloadActiveWeapon();
        await FramesF(1);
        string reload = visual.Profile.Reload;
        Assert(fight.Get("player").Weapon.Rounds == fullMagazine && PistolCheckClip == reload && PlayerReloadAnimating,
            $"The HUD reload did not fill the magazine and start the authored clip ({PistolCheckClip}).");
        Assert(CombatAnimationBlocksInput, "The reload can be interrupted by a second combat action.");
        if (visual.Magazine is { } mag)
        {
            await WaitWhileF(() => PistolCheckClip == reload && mag.Visible, 2500);
            Assert(PistolCheckClip == reload && !mag.Visible, "The magazine was not removed during reload.");
        }
        else
        {
            var (cylinder, bone, rest) = visual.NativeMechanisms.Single(m =>
                visual.NativeSkeleton.GetBoneName(m.Bone) == "WeaponMagazineChild1");
            await WaitWhileF(() => PistolCheckClip == reload && cylinder.Transform.IsEqualApprox(rest), 1850);
            Assert(PistolCheckClip == reload && !cylinder.Transform.IsEqualApprox(rest), "The native cylinder did not move during reload.");
        }
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "pistol-reload.png"));
        await WaitWhileF(() => PlayerReloadAnimating, 7000);
        Assert(!PlayerReloadAnimating && (visual.Magazine == null || visual.Magazine.Visible
            && visual.Magazine.Transform.IsEqualApprox(visual.MagazineSeat)), "Reload did not return the weapon to its ready position.");
        Assert(new[] { "MagOut", "MagIn", "BoltClose" }.All(cue => _sfxPlayer.RecentSfx.Any(s => s.Path == visual.Profile.Audio(cue))),
            "The authored reload did not play its source sounds.");
    }

    private async Task CheckLeftPistolDraw(CarriedItem pistol)
    {
        var profile = FirearmPack[pistol.Source.Header.Pid];
        string holster = profile.Stance(PistolHolster), draw = profile.Stance(PistolDraw), ready = profile.Stance(PistolReady);
        await FramesF(2);
        await WaitWhileF(() => PistolCheckClip == holster, 2800);
        Assert(_campaign!.Wield(pistol, Hand.Left, false) == HandStatus.Ready, "The firearm could not be moved to the left hand.");
        _campaign.SetActiveHand(Hand.Left);
        _manualTargetMode = true;
        await FramesF(2);
        Assert(PistolCheckClip == draw + "_L", "Left-handed draw did not start the mirrored clip.");
        await WaitWhileF(() => PistolCheckClip != ready + "_L", 2800);
        PistolVisual visual = _playerRig!.Pistol!;
        Assert(visual.ReadyHand == Hand.Left && visual.Model.GetParent() == visual.Left
            && PistolCheckClip == ready + "_L", "The firearm did not follow the left-hand equipped pose.");
        AssertNativePistolUpright(visual);
        await AssertNativeFirearmGrip(visual, Hand.Left);
        _manualTargetMode = false;
        await FramesF(2);
        Assert(PistolCheckClip == holster + "_L" && visual.Model.Visible && visual.Model.GetParent() == visual.Left,
            "The stow animation did not lower the weapon in the hand.");
        await WaitWhileF(() => PistolCheckClip == holster + "_L", 3500);
        Assert(visual.ReadyHand == null && IsHolstered(visual, Hand.Left), "The stowed left-hand firearm did not reach its holster.");
        await AssertFirearmHolster(visual, Hand.Left);
        await CheckStowLocomotion(visual, ready + "_L", run: false);
        await CheckStowLocomotion(visual, ready + "_L", run: true);
        if (_capture != null) await Capture(_capture);
        GD.Print($"PISTOL_PRESENTATION_OK: PID {visual.Profile.Pid} {visual.Profile.Folder}; Classic Holstered Weapons socket in both hands, holster, draw, aim, muzzle tracer, correct casing behavior, source sounds, reload and both hands.");
    }

    private async Task CheckStowLocomotion(PistolVisual visual, string ready, bool run)
    {
        _manualTargetMode = true;
        await WaitWhileF(() => PistolCheckClip != ready, 2800);
        Assert(PistolCheckClip == ready && visual.Model.Visible, "The locomotion fixture did not reach the armed stance.");
        _manualTargetMode = false;
        await FramesF(2);
        Assert(IsPistolStow(PistolCheckClip), "The locomotion fixture did not start lowering the firearm.");

        int startHex = _walker!.CurrentHex;
        int target = Enumerable.Range(0, 40000).First(h => FalloutGrid.Distance(startHex, h) is >= 2 and <= 4
            && _navigation!.Walkable(h) && !_navigation.IsExit(h) && IsHexInPlayableBounds(h)
            && _navigation.FindRoute(startHex, h) is { Status: RouteStatus.Ready, Tiles.Length: <= 5 } route
            && !PathWaitsForOpeningDoor(route.Tiles));
        Vector3 start = _walkerNode!.Position;
        bool wasCheckingNavigation = _checkingNavigation;
        _checkingNavigation = false; // This fixture needs the normal HexWalker frame updates.
        try
        {
            Assert(RequestWalk(target, preserveRun: run).Status == RouteStatus.Ready, "Could not start moving while stowing.");
            await WaitWhileF(() => _walkerNode.Position.DistanceTo(start) < .01f, 450);
            Assert(_walkerNode.Position.DistanceTo(start) >= .01f, "The movement fixture did not advance the HexWalker.");
            string clip = PistolCheckClip;
            bool gait = run ? clip == "RunForward" : _playerRig!.Spec.Walk.Contains(clip);
            Assert(_walker.Moving && gait && IsHolstered(visual, visual.HolsterHand) && visual.Transfer == null,
                $"The {(run ? "run" : "walk")} slid during weapon stow (clip {clip}).");
            await WaitWhileF(() => _walker.Moving, 4500);
            Assert(_walker.CurrentHex == target && !_walker.Moving, "The movement fixture did not finish its route.");
            GD.Print($"FIREARM_STOW_LOCOMOTION_OK: PID {visual.Profile.Pid} {(run ? "run" : "walk")} ({clip}).");
        }
        finally { _checkingNavigation = wasCheckingNavigation; }
    }

    private async Task<int> CheckSmgBurst(CombatSession fight, string target, int loaded)
    {
        ToggleAttackMode();
        Assert(fight.Get("player").Weapon.Burst, "Changing the SMG attack mode did not select burst fire.");
        var profile = _playerRig!.Pistol!.Profile;
        var result = fight.Execute(CombatActionProposal.Attack("player", target));
        var burst = result.Events.OfType<BurstFired>().Single();
        Assert(result.Status == CombatActionStatus.Ready && burst.RoundsFired == 10
            && result.Events.OfType<AmmoSpent>().Any(e => e.Left == loaded - burst.RoundsFired),
            "The SMG burst did not use the RPU round count.");
        int tracers = 0;
        float alignment = 1;
        string worstPose = "";
        void CaptureLaunch(Node node)
        {
            if (!node.HasMeta("firearm_shot")) return;
            tracers++;
            var visual = _playerRig.Pistol!;
            Vector3 direction = node.GetMeta("firearm_direction").AsVector3();
            float dot = MuzzleAlignment(visual, direction);
            if (dot < alignment)
            {
                alignment = dot;
                worstPose = $"shot={tracers}, clip={PistolCheckClip}, socket={visual.Model.GetParent().Name}, "
                    + $"bore={-visual.Muzzle.GlobalBasis.Z.Normalized()}, tracer={direction}, "
                    + $"origin gap={visual.Muzzle.GlobalPosition.DistanceTo(((Node3D)node).GlobalPosition)}";
            }
        }
        _world.ChildEnteredTree += CaptureLaunch;
        try
        {
            ApplyCombatResult(result);
            Assert(PistolCheckClip == profile.Burst, "The SMG burst did not play the FO4 two-handed automatic clip.");
            await WaitWhileF(() => tracers < burst.RoundsFired, 2300);
        }
        finally { _world.ChildEnteredTree -= CaptureLaunch; }
        Assert(tracers == burst.RoundsFired && _sfxPlayer.RecentSfx.Any(s => s.Path == profile.Audio("Burst")),
            $"The SMG emitted {tracers} tracers or missed its native automatic sound for {burst.RoundsFired} rounds.");
        Assert(alignment > .9995f, $"A burst tracer deviated from the muzzle (cosine {alignment}; {worstPose}).");
        await WaitWhileF(() => CombatAnimationBlocksInput, 3000);
        GD.Print($"SMG_BURST_OK: {burst.RoundsFired} RPU rounds, {tracers} muzzle tracers and the native automatic sound.");
        return burst.RoundsFired;
    }

    private static bool IsHolstered(PistolVisual visual, Hand hand) => visual.Model.Visible && !visual.InHand
        && visual.Model.GetParent() == visual.Holster && visual.HolsterHand == hand
        && visual.HolsterAttachment.BoneName == (visual.Profile.TwoHanded ? "Chest" : hand == Hand.Right ? "RLeg_Thigh" : "LLeg_Thigh");

    // The Classic Holstered Weapons socket on the body: a pistol hangs muzzle down on the outer side of the wielding
    // hand's thigh; a long gun rests behind the chest, on the wielding hand's side of the spine.
    private async Task AssertFirearmHolster(PistolVisual visual, Hand hand)
    {
        await FramesF(1);
        var skeleton = visual.NativeSkeleton;
        Vector3 Bone(string name) => skeleton.ToGlobal(skeleton.GetBoneGlobalPose(skeleton.FindBone(name)).Origin);
        Vector3 rightThigh = Bone("RLeg_Thigh"), leftThigh = Bone("LLeg_Thigh"), chest = Bone("Chest");
        Vector3 right = (rightThigh - leftThigh) with { Y = 0 };
        right = right.Normalized();
        Vector3 forward = Vector3.Up.Cross(right);
        Vector3 grip = visual.Model.GlobalPosition, muzzle = visual.Muzzle.GlobalPosition;
        Vector3 hips = (rightThigh + leftThigh) * .5f;
        float halfHip = right.Dot(rightThigh - hips);
        float side = (hand == Hand.Right ? 1 : -1) * right.Dot(grip - hips) / halfHip;
        Vector3 thigh = hand == Hand.Right ? rightThigh : leftThigh;
        string pose = $"{visual.Profile.Folder} {hand}: side {side:0.00} half-hips, front {forward.Dot(grip - chest):0.000}, "
            + $"grip below thigh joint {thigh.Y - grip.Y:0.000}, muzzle-grip {muzzle - grip}";
        GD.Print($"FIREARM_HOLSTER_POSE: {pose}");
        if (visual.Profile.TwoHanded)
            Assert(forward.Dot(grip - chest) < 0 && forward.Dot(muzzle - chest) < 0, $"The long gun is not on the back ({pose}).");
        else
            Assert(side > 1 && (muzzle - grip).Normalized().Y < -.8f && grip.Y < thigh.Y && Mathf.Abs(forward.Dot(grip - thigh)) < 2 * halfHip,
                $"The pistol does not hang on the {hand} thigh ({pose}).");
        if (_capture == null) return;
        _focus = visual.Profile.TwoHanded ? chest : grip;
        _camera.Size = 2.4f;
        UpdateCamera();
        await Capture(Path.ChangeExtension(_capture, $"holster-{hand.ToString().ToLowerInvariant()}.png"));
    }

    private void AssertNativePistolUpright(PistolVisual visual)
    {
        Vector3 weaponUp = visual.Model.GlobalBasis.Y.Normalized();
        Vector3 forward = -visual.Model.GlobalBasis.Z.Normalized();
        float muzzleLength = (visual.Muzzle.GlobalPosition - visual.Model.GlobalPosition).Dot(forward);
        Assert(weaponUp.Dot(Vector3.Up) > .25f && muzzleLength > 0,
            $"Native weapon orientation in {visual.ReadyHand}: up {weaponUp}, muzzle {muzzleLength} forward of the grip.");
    }

    private static float MuzzleAlignment(PistolVisual visual, Vector3 trajectory) =>
        (-visual.Muzzle.GlobalBasis.Z).Normalized().Dot(trajectory.Normalized());

    private async Task AssertNativeFirearmGrip(PistolVisual visual, Hand hand)
    {
        if (visual.Profile.Grip is not { } grip) return;
        Basis modelSpace = PistolGripBasis.Inverse() * (hand == Hand.Right ? Basis.Identity : PistolLateralReflection);
        Node3D main = hand == Hand.Right ? visual.RightSupport : visual.LeftSupport;
        Node3D support = hand == Hand.Right ? visual.LeftSupport : visual.RightSupport;
        float mainGap = visual.Model.ToGlobal(modelSpace * grip.PrimaryWrist).DistanceTo(main.GlobalPosition);
        float supportGap = visual.Model.ToGlobal(modelSpace * grip.SupportWrist).DistanceTo(support.GlobalPosition);
        Assert(mainGap < .005f && supportGap < .04f, $"The native grip is off in {hand}: primary {mainGap}, support {supportGap}.");
        var fingers = hand == Hand.Right ? visual.RightFingerPose : visual.LeftFingerPose;
        Assert(fingers.Length == 30, $"The assembly pose was not loaded for both hands in {hand} stance.");
        var skeleton = visual.NativeSkeleton;
        bool matched = false;
        void SamplePose() => matched = fingers.All(f => Math.Abs(skeleton.GetBonePoseRotation(f.Bone).Dot(f.Rotation)) > .99995f);
        skeleton.SkeletonUpdated += SamplePose;
        try { await FramesF(2); }
        finally { skeleton.SkeletonUpdated -= SamplePose; }
        Assert(matched, $"The visible grip did not use the native finger pose in {hand} stance.");
    }
}
