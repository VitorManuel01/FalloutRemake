using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private string PistolCheckClip => _playerRig!.Player!.CurrentAnimation.ToString();

    private async Task CheckPistolHolstered(CarriedItem pistol)
    {
        await FramesF(2);
        Assert(_campaign!.HeldCarried(Hand.Right)?.Source.Key == pistol.Source.Key
            && _playerRig?.Pistol is { Model.Visible: true } visual && visual.Model.GetParent() == visual.Holster,
            "The equipped firearm did not appear in its holster.");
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
        void CaptureLaunch(Node node)
        {
            if (node is not Node3D shot || shot.Name != "PistolShotFx") return;
            effect = shot;
            muzzleGap = _world.ToGlobal(shot.Position).DistanceTo(visual.Muzzle.GlobalPosition);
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
        _manualTargetMode = false;
        await FramesF(2);
        await WaitWhileF(() => PistolCheckClip == holster + "_L", 3500);
        Assert(visual.ReadyHand == null && visual.Model.GetParent() == visual.Holster, "The firearm did not return to its holster.");
        if (_capture != null) await Capture(_capture);
        GD.Print($"PISTOL_PRESENTATION_OK: PID {visual.Profile.Pid} {visual.Profile.Folder}; holster, draw, aim, muzzle tracer, correct casing behavior, source sounds, reload and both hands.");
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
        void CaptureLaunch(Node node)
        {
            if (node.HasMeta("firearm_shot")) tracers++;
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
        await WaitWhileF(() => CombatAnimationBlocksInput, 3000);
        GD.Print($"SMG_BURST_OK: {burst.RoundsFired} RPU rounds, {tracers} muzzle tracers and the native automatic sound.");
        return burst.RoundsFired;
    }

    private void AssertNativePistolUpright(PistolVisual visual)
    {
        Vector3 weaponUp = visual.Model.GlobalBasis.Y.Normalized();
        Vector3 forward = -visual.Model.GlobalBasis.Z.Normalized();
        float muzzleLength = (visual.Muzzle.GlobalPosition - visual.Model.GlobalPosition).Dot(forward);
        Assert(weaponUp.Dot(Vector3.Up) > .25f && muzzleLength > 0,
            $"Native weapon orientation in {visual.ReadyHand}: up {weaponUp}, muzzle {muzzleLength} forward of the grip.");
    }
}
