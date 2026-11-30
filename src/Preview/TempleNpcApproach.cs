using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private int? TempleNpcApproachTarget()
    {
        if (_selected?.Source.Offset != CameronOffset || (_map?.Source.Sha256 != TempleBarrierEffectProposal.MapHash && !IsRpu)
            || _campaign?.CurrentMap != 3 || _campaign.Location.Elevation != 2 || _elevation != 2
            || _walker?.Moving != false || _navigation == null || _reachable == null || InspectorOpen || !VisibleObject(_selected)) return null;
        int actorHex = _selected.Source.Header.Tile;
        if (FalloutGrid.Distance(_walker.CurrentHex, actorHex) <= 1) return _walker.CurrentHex;
        return Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(actorHex, d))
            .Where(t => t.HasValue && _reachable.Distance(t.Value) >= 0 && !_navigation.IsExit(t.Value))
            .OrderBy(t => _reachable.Distance(t!.Value)).ThenBy(t => t).FirstOrDefault();
    }
    private void ApproachTempleNpc()
    {
        int? target = TempleNpcApproachTarget();
        if (!target.HasValue) { NavigationStatus("Sem caminho disponível até o NPC. Abra a porta final e use a elevação do personagem."); return; }
        if (target == _walker!.CurrentHex) { NavigationStatus("NPC ao alcance · use Conversa · ensaio para consultar o texto original."); return; }
        if (!_walkMode) ToggleWalkMode();
        RequestWalk(target.Value);
    }
    /// <summary>
    /// actemvil critter_p_proc on the scene: with game time running, 6 hexes from Cameron nothing opens; at 5 his talk opens
    /// by itself (LVAR 15 = 1) from where the dude stands; walking off and back does not open it again. The check starts and
    /// ends at the dude's checkpoint, so the following checks see the scene unchanged.
    /// </summary>
    private void CheckCameronGreeting(PreviewObject actor)
    {
        WorldCheckpoint baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        int startHex = _campaign.Location.Hex, cameron = actor.Source.Header.Tile;
        int At(int distance) => Enumerable.Range(0, 40000).Where(t => FalloutGrid.Distance(t, cameron) == distance && _reachable!.Distance(t) >= 0 && !_navigation!.IsExit(t))
            .OrderBy(_reachable!.Distance).ThenBy(t => t).First();
        void Walk(int target) { RequestWalk(target); CompleteReadabilityWalk(); if (_walker!.CurrentHex != target) throw new InvalidDataException($"Greeting walk to {target} failed."); }
        int far = At(TempleNpcDepartureProfile.GreetingDistance), near = At(TempleNpcDepartureProfile.GreetingDistance - 1);
        try
        {
            if (_speechWindow != null) throw new InvalidDataException("A conversation was open before the greeting check.");
            Walk(far); ApplyGameTime(10);
            if (_speechWindow != null || _campaign.CameronGreetingRequest != null) throw new InvalidDataException("Cameron greeted from 6 hexes.");
            Walk(near); ApplyGameTime(10);
            if (_speechWindow?.Visible != true || _selected?.Source.Key != actor.Source.Key || _campaign.CameronGreetingRequest != null)
                throw new InvalidDataException("Cameron did not open his talk from 5 hexes.");
            CloseSpeechConsultation();
            Walk(far); ApplyGameTime(10); Walk(near); ApplyGameTime(10);
            if (_speechWindow != null || _campaign.CameronGreetingRequest != null) throw new InvalidDataException("Cameron opened his talk twice.");
        }
        finally
        {
            if (_speechWindow != null) CloseSpeechConsultation();
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
        }
        if (_campaign.Location.Hex != startHex || _walker!.CurrentHex != startHex) throw new InvalidDataException("The greeting check did not restore the dude.");
        GD.Print($"CAMERON_GREETING_OK: nothing at {TempleNpcDepartureProfile.GreetingDistance} hexes ({far}), talk opened by itself at {TempleNpcDepartureProfile.GreetingDistance - 1} ({near}), once (LVAR 15), checkpoint restored.");
    }
    private async Task CheckTempleNpcApproach(int expected)
    {
        var actor = _layout!.Objects.Single(o => o.Source.Offset == CameronOffset); SelectObject(actor);
        var button = (Button)_hud.FindChild("NpcApproachAction", true, false);
        byte[] before = CheckpointFile.Encode(_campaign!.Capture(_mapCatalog!.Source.Sha256));
        int sourceHex = actor.Source.Header.Tile;
        if (button.Disabled || TempleNpcApproachTarget() != expected) throw new InvalidDataException("NPC approach unavailable with open gate.");
        int[] route = _navigation!.FindRoute(_walker!.CurrentHex, expected).Tiles;
        button.EmitSignal(Button.SignalName.Pressed);
        if (!_walker.Moving || !_walkMode || !_committedRoute.SequenceEqual(route) || !button.Disabled
            || route.Contains(sourceHex) || route.Any(_navigation.IsExit)
            || !before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))))
            throw new InvalidDataException("NPC approach skipped movement or changed state before walking.");
        _hud.NpcApproachRequested!();
        if (!_committedRoute.SequenceEqual(route)) throw new InvalidDataException("Busy approach replaced the route.");
        FrameRoute();
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "npc-route.png"));
        CompleteReadabilityWalk(); RefreshDoorAction();
        if (_walker.CurrentHex != expected || !button.Disabled || ((Button)_hud.FindChild("SpeechAction", true, false)).Disabled
            || _speechWindow != null || _campaign.CollectedCount != 2 || actor.Source.Header.Tile != sourceHex)
            throw new InvalidDataException("NPC arrival failed to stop adjacent or opened conversation automatically.");
        byte[] arrived = CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256));
        ApproachTempleNpc();
        if (_walker.Moving || !arrived.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))))
            throw new InvalidDataException("Nearby NPC approach changed the active world.");
        GD.Print("TEMPLE_NPC_APPROACH_OK: closed-gate refusal, selected source NPC, reachable adjacent target, exact route, no teleport, busy/repeated refusal, stop within one hex, no automatic conversation/items/XP/source changes verified.");
    }
}
