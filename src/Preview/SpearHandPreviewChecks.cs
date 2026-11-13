using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    /// <summary>
    /// The spear in either hand of the player model (FO4 pipeline): the Temple spear wielded in the left hand draws with
    /// Equip_Spear_L (back -> left hand at AttachHand), idles and strikes with the "_L" clips; switching to the empty
    /// right hand holsters it with Unequip_Spear_L (left hand -> back at AttachBack, then gone); wielded in the right hand
    /// it draws with Equip_Spear and uses the authored right-hand clips. Clips are advanced by hand; the world is reset.
    /// </summary>
    private async Task CheckSpearHands()
    {
        bool checking = _checkingNavigation; _checkingNavigation = true;
        byte[]? checkpointBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        try
        {
            ResetWalker();
            if (_playerRig is not { Spears.Count: 4, Player: { } anim } rig)
                throw new InvalidDataException("The player model carries no embedded spears (Spear_hand/_L, Spear_back/_L).");
            _posingActors = true;              // the frame loop leaves the rig alone: the check drives the clips
            UpdatePlayerSpear();               // the fresh rig learns the hands as they are (unarmed), as the frame loop would
            var spear = _campaign!.Current.Map.ObjectLayers.SelectMany(l => l.Objects)
                .SelectMany(o => o.Inventory.Select(e => (Owner: o, Item: e.Object))).First(p => p.Item.Header.Pid == SpearPid);
            _campaign.Current.Items.Restore(new[] { new TakenItem(spear.Owner.Key, spear.Item.Key, 1) });
            CarriedItem item = _campaign.Carried.Single(c => c.Source.Key == spear.Item.Key);
            string Shown() => rig.Spears!.Where(p => p.Value.Visible).Select(p => p.Key).SingleOrDefault() ?? "none";
            string Clip() => anim.CurrentAnimation.ToString();
            void Tick(double seconds) { anim.Advance(seconds); UpdateRig(rig, (float)seconds, false); UpdatePlayerSpear(); }
            void Expect(bool ok, string what) { if (!ok) throw new InvalidDataException($"{what} (clip {Clip()}, spear {Shown()})"); }
            async Task Shot(string name)
            {
                if (_capture == null || _walkerNode == null) return;
                _focus = _walkerNode.Position; _camera.Size = 3.0f; UpdateCamera();
                anim.Pause(); await Capture(Path.ChangeExtension(_capture, name)); anim.Play();
            }
            async Task Draw(Hand hand)
            {
                string sfx = hand == Hand.Left ? "_L" : "", draw = "Equip_Spear" + sfx;
                _campaign.SetActiveHand(hand);
                Expect(_campaign.Wield(item, hand, false) == HandStatus.Ready, $"The spear did not go into the {hand} hand");
                UpdatePlayerSpear();
                Expect(Clip() == draw && Shown() == "Spear_back" + sfx, $"Wielding in the {hand} hand did not start {draw} from the back");
                Tick(rig.Events[draw]["AttachHand"] + .05);
                Expect(Shown() == "Spear_hand" + sfx, $"{draw} did not move the spear into the {hand} hand at AttachHand");
                await Shot($"spear-{hand.ToString().ToLowerInvariant()}-draw.png");
                Tick(anim.GetAnimation(draw).Length); Tick(.05);
                Expect(Clip() == "Combat_Spear_Idle" + sfx && Shown() == "Spear_hand" + sfx, $"After {draw} the {hand} hand does not hold the spear stance");
                await Shot($"spear-{hand.ToString().ToLowerInvariant()}-idle.png");
                CreatureAttack(_walkerNode!, "player");
                Expect(Clip().StartsWith("Attack_Spear_") && Clip().EndsWith("_L") == (hand == Hand.Left), $"The {hand} hand did not strike with its own spear clip");
                Tick(.3);
                await Shot($"spear-{hand.ToString().ToLowerInvariant()}-attack.png");
                Tick(anim.GetAnimation(Clip()).Length); Tick(.05);
            }

            await Draw(Hand.Left);
            // X to the empty right hand: the left hand's spear is holstered on the back.
            _campaign.SetActiveHand(Hand.Right); UpdatePlayerSpear();
            Expect(Clip() == "Unequip_Spear_L" && Shown() == "Spear_hand_L", "Leaving the left hand did not start Unequip_Spear_L with the spear in hand");
            Tick(rig.Events["Unequip_Spear_L"]["AttachBack"] + .05);
            Expect(Shown() == "Spear_back_L", "Unequip_Spear_L did not put the spear on the back at AttachBack");
            await Shot("spear-left-holster.png");
            Tick(anim.GetAnimation("Unequip_Spear_L").Length); Tick(.05);
            Expect(Shown() == "none", "The holstered spear is still shown");

            await Draw(Hand.Right);
            GD.Print("SPEAR_HANDS_OK: left hand drew with Equip_Spear_L (back -> left hand at AttachHand), idled with Combat_Spear_Idle_L and struck with "
                + "Attack_Spear_*_L; X to the empty right hand holstered it with Unequip_Spear_L (left hand -> back at AttachBack, then hidden); "
                + "the right hand drew with Equip_Spear, idled with Combat_Spear_Idle and struck with Attack_Spear_*.");
        }
        finally
        {
            _posingActors = false; _checkingNavigation = checking;
            if (checkpointBefore != null) File.WriteAllBytes(CheckpointPath, checkpointBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            ResetWalker();
        }
    }
}
