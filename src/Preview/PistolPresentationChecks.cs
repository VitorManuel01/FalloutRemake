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
            "The equipped 10 mm model did not appear in its holster.");
        Assert(_playerRig!.Player!.HasAnimation(PistolReload)
            && _playerRig.Player.HasAnimation(PistolReload + "_L"), "The rig did not load both reload clips.");
    }

    private async Task CheckPistolDrawn(string target)
    {
        double until = Time.GetTicksMsec() + 2200;
        bool drew = false;
        do
        {
            await FramesF(1);
            drew |= PistolCheckClip == PistolDraw;
        } while (Time.GetTicksMsec() < until && PistolCheckClip != PistolReady);
        PistolVisual visual = _playerRig!.Pistol!;
        Assert(drew && visual.ReadyHand == Hand.Right && visual.Model.GetParent() == visual.Right,
            "The draw did not move the 10 mm to the right-hand socket.");
        _combatHoverKey = $"attack:{target}:test";
        await FramesF(2);
        Assert(PistolCheckClip == PistolAim, $"The 10 mm is not playing the aimed pose ({PistolCheckClip}).");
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
        Assert(PistolCheckClip == PistolShot || PistolCheckClip == CoverFirearmShootClip,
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
        Assert(effect != null && effect.FindChild("SpentCasing", false, false) != null, "A live shot produced no muzzle effects or spent casing.");
        Assert(effect!.FindChild("Tracer", false, false) is MeshInstance3D && muzzleGap < .005f,
            $"The tracer started {muzzleGap} world units from the pistol muzzle.");
        Assert(_sfxPlayer.RecentSfx.Any(s => s.Path == PistolFireSound),
            "The shot did not play the sample from Fallout 4's WPNPistol10mmFirePlayer.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "pistol-shot.png"));
        await WaitWhileF(() => CombatAnimationBlocksInput, 2000);
        Assert(!fight.Turn.Over, "The training target must survive the test shot to exercise the player's reload action.");
        ReloadActiveWeapon();
        await FramesF(1);
        Assert(fight.Get("player").Weapon.Rounds == fullMagazine && PistolCheckClip == PistolReload && PlayerReloadAnimating,
            $"The HUD reload did not fill the magazine and start the authored clip ({PistolCheckClip}).");
        Assert(CombatAnimationBlocksInput, "The reload can be interrupted by a second combat action.");
        await WaitWhileF(() => PistolCheckClip == PistolReload && visual.Magazine.Visible, 1000);
        Assert(PistolCheckClip == PistolReload && !visual.Magazine.Visible, "The magazine was not removed during reload.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "pistol-reload.png"));
        await WaitWhileF(() => PlayerReloadAnimating, 3300);
        Assert(!PlayerReloadAnimating && visual.Magazine.Visible
            && visual.Magazine.Transform.IsEqualApprox(visual.MagazineSeat) && visual.Slide.Position.IsEqualApprox(visual.SlideRest),
            "The new magazine or the slide did not return to the ready position.");
        Assert(new[] { "MagOut", "MagIn", "BoltClose" }.All(cue => _sfxPlayer.RecentSfx.Any(s => s.Path == PistolAudio + $"Reload_{cue}_01.wav")),
            "The authored reload did not play its three original Fallout 4 sounds.");
    }

    private async Task CheckLeftPistolDraw(CarriedItem pistol)
    {
        await FramesF(2);
        await WaitWhileF(() => PistolCheckClip == PistolHolster, 2800);
        Assert(_campaign!.Wield(pistol, Hand.Left, false) == HandStatus.Ready, "The 10 mm could not be moved to the left hand.");
        _campaign.SetActiveHand(Hand.Left);
        _manualTargetMode = true;
        await FramesF(2);
        Assert(PistolCheckClip == PistolDraw + "_L", "Left-handed draw did not start the mirrored clip.");
        await WaitWhileF(() => PistolCheckClip != PistolReady + "_L", 2800);
        PistolVisual visual = _playerRig!.Pistol!;
        Assert(visual.ReadyHand == Hand.Left && visual.Model.GetParent() == visual.Left
            && PistolCheckClip == PistolReady + "_L", "The 10 mm did not follow the left-hand equipped pose.");
        AssertNativePistolUpright(visual);
        _manualTargetMode = false;
        await FramesF(2);
        await WaitWhileF(() => PistolCheckClip == PistolHolster + "_L", 3500);
        Assert(visual.ReadyHand == null && visual.Model.GetParent() == visual.Holster, "The 10 mm did not return to its holster.");
        if (_capture != null) await Capture(_capture);
        GD.Print("PISTOL_PRESENTATION_OK: RPU holster, draw, aimed pose, muzzle tracer and casing, normal HUD reload and magazine cycle, left-hand rig.");
        GD.Print("PISTOL_FO4_NATIVE_OK: original model upright in both hands; native shot and three reload samples played.");
    }

    private void AssertNativePistolUpright(PistolVisual visual)
    {
        var sight = visual.Model.GetNode<Node3D>("PistolSight");
        Vector3 up = Vector3.Up.Slide((-visual.Muzzle.GlobalBasis.Z).Normalized()).Normalized();
        float sightHeight = (sight.GlobalPosition - visual.Muzzle.GlobalPosition).Dot(up);
        float magazineHeight = (visual.Magazine.GlobalPosition - visual.Muzzle.GlobalPosition).Dot(up);
        Assert(sightHeight > 0 && magazineHeight < 0,
            $"Native 10 mm orientation in {visual.ReadyHand}: sight {sightHeight}, magazine {magazineHeight} relative to the muzzle.");
    }
}
