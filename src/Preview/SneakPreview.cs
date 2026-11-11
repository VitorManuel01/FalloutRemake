using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// The Sneak mode in the preview: the HUD button (and the original's key 1) toggles it and shows the SNEAK indicator; as in
/// the original, nothing tells whether the last roll worked. Game time rolls the sneak events with a source of their own,
/// and a change of the roll makes the creatures look again.
/// </summary>
public partial class TemplePreview
{
    private readonly ICombatRandom _sneakRandom = new SeededCombatRandom((ulong)DateTime.UtcNow.Ticks ^ 0x5EA4);

    private void ToggleSneakMode()
    {
        if (_campaign == null) return;
        SneakToggleStatus status = _campaign.ToggleSneak(_sneakRandom);
        if (status == SneakToggleStatus.InCombat) { NavigationStatus("Furtividade: não pode ser ligada ou desligada durante o combate."); return; }
        // The creatures look again at once: leaving the mode beside one gives the dude away.
        _encounterCheckedHex = -1;
        _hud.SneakMode(_campaign.Sneaking);
        NavigationStatus(_campaign.Sneaking ? "Modo furtivo ligado · as criaturas percebem você de mais perto, se a perícia Furtividade funcionar"
            : "Modo furtivo desligado");
    }

    /// <summary>
    /// SNEAK_OK: in the loaded Temple, a hex where an encounter creature sees the player stops being seen with a working
    /// sneak (CE isWithinPerception); the mode shows in the HUD and in the checkpoint, and turning it off is seen again.
    /// </summary>
    private async Task CheckSneak()
    {
        bool checking = _checkingNavigation; _checkingNavigation = true;
        try
        {
            ResetWalker();
            if (_campaign!.Sneaking || _campaign.Capture("catalog").Sneak != null) throw new InvalidDataException("The Sneak mode starts on.");
            var critters = _campaign.Current.Map.ObjectLayers.Where(l => l.Elevation == 0).SelectMany(l => l.Objects)
                .Where(o => WorldSession.EncounterPids.Contains(o.Header.Pid) && HexNavigation.Valid(o.Header.Tile)).ToArray();
            (string Key, int Hex, int Distance)? found = null;
            foreach (MapObject critter in critters)
            {
                foreach (int hex in Enumerable.Range(0, 40000).Where(h => FalloutGrid.Distance(h, critter.Header.Tile) is >= 3 and <= 12))
                {
                    var place = _campaign.Location with { Elevation = 0, Hex = hex };
                    if (!_campaign.Current.Travel.CanArrive(place)) continue;
                    _campaign.Current.Travel.Arrive(place);
                    if (_campaign.FindEncounter(_campaign.Location) is not { } seen) continue;
                    _campaign.ToggleSneak(new FixedRandom(1));
                    bool hidden = _campaign.FindEncounter(_campaign.Location) == null;
                    if (hidden) { found = (seen.InitiatorKey, hex, FalloutGrid.Distance(hex, critter.Header.Tile)); break; }
                    _campaign.ToggleSneak(new FixedRandom(1));
                }
                if (found != null) break;
            }
            if (found is not var (key, spot, distance)) throw new InvalidDataException("No Temple creature loses a sneaking player it would otherwise see.");
            _hud.SneakMode(_campaign.Sneaking);
            var button = _hud.FindChild("SneakAction", true, false) as Button;
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(_campaign.Capture("catalog")));
            if (button?.Text.Contains("SNEAK") != true || saved.Sneak is not { Working: true }) throw new InvalidDataException("The Sneak mode is not shown or not saved.");
            ToggleSneakMode();
            if (_campaign.Sneaking || button.Text.Contains("SNEAK") || _campaign.FindEncounter(_campaign.Location) == null)
                throw new InvalidDataException("Leaving the Sneak mode did not give the player away.");
            await Task.CompletedTask;
            GD.Print($"SNEAK_OK: {key} sees the player at hex {spot} ({distance} hexes) but not with a working sneak; the mode shows in the HUD, is saved, and leaving it is seen again.");
        }
        finally { if (_campaign?.Sneaking == true) _campaign.ToggleSneak(new FixedRandom(1)); _hud.SneakMode(false); _checkingNavigation = checking; ResetWalker(); }
    }
}
