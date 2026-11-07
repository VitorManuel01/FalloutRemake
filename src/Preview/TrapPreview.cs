using System;
using System.Collections.Generic;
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
/// The Temple's spear traps in the preview: each hex the walker enters runs the spatial scripts there (a noticed trap halts
/// the walk on that hex and shows its plate); "Desarmar" uses Traps on an armed plate beside the player. The landed spear
/// (PID 320) is not placed as an item. Scripted checks keep traps off unless a trap check turns them on.
/// </summary>
public partial class TemplePreview
{
    private bool _trapsInChecks;
    private SeededCombatRandom? _trapRandom;
    private Node3D? _trapPlates;
    private string _trapPlateState = "";
    private readonly HashSet<string> _unsupportedRpuTrapMaps = new(StringComparer.Ordinal);
    private bool RpuTrapsUnavailable => _campaign != null && _unsupportedRpuTrapMaps.Contains(_campaign.Current.Map.Source.Sha256);
    private ICombatRandom TrapRandom => _trapRandom ??= new SeededCombatRandom(_combatSeed ?? (ulong)DateTime.UtcNow.Ticks);

    // The audited trap profile of a map; trap programs that differ from the audited bytecode leave the map without traps.
    private TempleTrapProfile TrapProfile(MapDocument map, Func<string, GameResource> read)
    {
        try
        {
            var profile = TempleTrapProfile.Create(map, read);
            _unsupportedRpuTrapMaps.Remove(map.Source.Sha256);
            return profile;
        }
        catch (InvalidDataException error)
        {
            // Recognize an unavailable capability, never accept these different programs as Vanilla rules.
            if (TempleTrapDataCompatibility.IsKnownUnsupportedRpu(map, read))
            {
                _unsupportedRpuTrapMaps.Add(map.Source.Sha256);
                GD.Print($"TRAPS_RPU_UNAVAILABLE: map {map.Prefix.Header.MapIndex}; exact known RPU data; trap rules remain disabled until separately audited.");
                return TempleTrapProfile.None;
            }
            _unsupportedRpuTrapMaps.Remove(map.Source.Sha256);
            GD.PushWarning($"Armadilhas desativadas no mapa {map.Prefix.Header.MapIndex}: {error.Message}");
            return TempleTrapProfile.None;
        }
    }

    // Runs the traps of each hex the walk entered; true when one halted it there (or the spear killed).
    private bool StepOnTraps(int hex)
    {
        if (_campaign == null || InCombat || _test && !_trapsInChecks) return false;
        TrapResult result = _campaign.EnterTrapHex(TrapRandom);
        if (result.Lethal)
        {
            ResetWalker();
            NavigationStatus("Uma lança da armadilha atravessou você · a prévia voltou ao início do Templo.");
            GD.Print("TRAP_DEATH");
            return true;
        }
        if (result.Events.Length == 0) return false;
        if (result.Stop) _walker!.Halt(hex);
        NavigationStatus(string.Join(" · ", result.Events.Select(TrapText)) + $" · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP");
        RefreshTrapPlates(); RefreshDoorAction();
        return result.Stop;
    }

    // A combatant's step on a trap (sprtrp0.msg 102/103 and 104/105 for others), in the fight's log.
    private string TrapCombatText(TrapTriggered trap) => trap.Kind switch
    {
        TrapEventKind.Noticed => $"{CombatName(trap.CombatantId)} vê uma placa saliente e para",
        TrapEventKind.Dodged => $"{CombatName(trap.CombatantId)} aciona a armadilha e escapa da lança por pouco",
        TrapEventKind.Hit => $"Uma lança da armadilha atinge {CombatName(trap.CombatantId)}: {trap.Damage} de dano",
        _ => "Armadilha"
    };

    // What the traps did to wandering creatures: their plates show, a creature the spear killed lies as a corpse.
    private void ShowWanderTraps()
    {
        if (_campaign == null || _campaign.WanderTrapEvents.Count == 0) return;
        int hits = _campaign.WanderTrapEvents.Count(e => e.Event.Kind == TrapEventKind.Hit), seen = _campaign.WanderTrapEvents.Count(e => e.Event.Kind == TrapEventKind.Noticed);
        NavigationStatus(hits > 0 ? $"Uma criatura acionou uma armadilha de lança ({hits} {(hits == 1 ? "lança" : "lanças")})"
            : seen > 0 ? "Uma criatura parou diante de uma placa saliente" : "Uma criatura acionou uma armadilha e escapou da lança");
        RefreshTrapPlates(); ApplyCombatCorpses();
    }

    // sprtrp0.msg / generic.msg, in the preview's language.
    private static string TrapText(TrapEvent e) => e.Kind switch
    {
        TrapEventKind.Noticed => "Você vê uma placa saliente no chão",
        TrapEventKind.Dodged => "Você aciona a armadilha e escapa por pouco da lança disparada da parede",
        TrapEventKind.Hit => $"Uma lança disparada da parede atinge você: {e.Damage} de dano",
        TrapEventKind.Disarmed => $"Você desarma a armadilha · ganha {e.Experience} pontos de experiência",
        TrapEventKind.DisarmFailed => "Você não consegue desarmar a armadilha",
        TrapEventKind.SetOff => "Você dispara a armadilha sem querer",
        _ => "Armadilha"
    };

    private void DisarmNearbyTrap()
    {
        if (_campaign == null) return;
        if (InCombat) { NavigationStatus("Desarmar: indisponível durante o combate."); return; }
        bool moving = _walker?.Moving == true;
        var traps = _campaign.Traps.Where(t => t.Plate == TrapPlate.Armed).Select(t => t.Trap).ToArray();
        if (RpuTrapsUnavailable) { NavigationStatus("Armadilhas indisponíveis neste perfil RPU."); return; }
        TempleTrap? ready = traps.FirstOrDefault(t => _campaign.CanDisarmTrap(t.Sid, moving) == TrapUseStatus.Ready);
        if (ready == null)
        {
            NavigationStatus(traps.Length == 0 ? "Desarmar: nenhuma armadilha encontrada por perto."
                : moving ? "Desarmar: pare de andar primeiro." : "Desarmar: aproxime-se da placa (a um hex dela).");
            return;
        }
        TrapResult result = _campaign.DisarmTrap(ready.Sid, TrapRandom, moving);
        if (result.Lethal)
        {
            ResetWalker();
            NavigationStatus("Você dispara a armadilha e a lança atravessa você · a prévia voltou ao início do Templo.");
            GD.Print("TRAP_DEATH");
            return;
        }
        NavigationStatus(string.Join(" · ", result.Events.Select(TrapText)) + $" · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP");
        RefreshTrapPlates(); RefreshDoorAction();
    }

    // The plates the scripts create on found (0x020005B7), disarmed (0x020005B8) and sprung (0x020005B9) traps of this elevation.
    private void RefreshTrapPlates()
    {
        if (_campaign == null || _layout == null || _world == null) return;
        var shown = _campaign.Traps.Where(t => t.Plate != TrapPlate.Hidden && t.Trap.Elevation == _elevation).ToArray();
        _hud.TrapAvailability(!RpuTrapsUnavailable);
        string state = $"{_elevation}|" + string.Join(",", shown.Select(t => $"{t.Trap.Sid}:{t.Plate}"));
        if (_trapPlates != null && IsInstanceValid(_trapPlates) && state == _trapPlateState) return;
        if (_trapPlates != null && IsInstanceValid(_trapPlates)) _trapPlates.QueueFree();
        _trapPlateState = state;
        _trapPlates = new Node3D { Name = "TrapPlates" }; _world.AddChild(_trapPlates);
        using var resources = new ResourceScope();
        foreach (var (trap, plate) in shown)
        {
            Color color = plate switch { TrapPlate.Armed => new Color("b8452e"), TrapPlate.Disarmed => new Color("7d8a74"), _ => new Color("4a4038") };
            _trapPlates.AddChild(new MeshInstance3D
            {
                Name = $"TrapPlate_{trap.Sid:X8}", Position = Point(FalloutGrid.HexCenter(trap.Tile) - _layout.Origin, .03f),
                Mesh = resources.Own(new CylinderMesh { TopRadius = .32f, BottomRadius = .36f, Height = .05f, RadialSegments = 6 }),
                MaterialOverride = resources.Own(new StandardMaterial3D { AlbedoColor = color, Roughness = .8f })
            });
        }
    }

    /// <summary>
    /// TRAPS_OK: the audited profile finds the 18 spear traps of arcaves.map elevation 1; next to the first one a scripted
    /// d10 notices it (the plate shows and the walk would halt), the disarm button uses Traps on it for 25 XP once, and the
    /// state survives a checkpoint round trip. Stepping onto a trap and the spear's damage are covered by TrapTests.
    /// </summary>
    private async Task CheckTraps()
    {
        bool checking = _checkingNavigation, traps = _trapsInChecks; _checkingNavigation = true; _trapsInChecks = true;
        SeededCombatRandom? random = _trapRandom;
        try
        {
            ResetWalker();
            var all = _campaign!.Traps;
            if (RpuTrapsUnavailable)
            {
                byte[] before = CheckpointFile.Encode(_campaign.Capture("catalog"));
                var action = _hud.FindChild("DisarmTrapAction", true, false) as Button;
                TrapResult result = _campaign.EnterTrapHex(new FixedRandom(1));
                DisarmNearbyTrap();
                if (all.Count != 0 || action?.Disabled != true || !action.Text.Contains("indisponíveis")
                    || result.Events.Length != 0 || result.Stop || result.Lethal
                    || !_hud.NavigationStatusText.Contains("indisponíveis")
                    || !before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture("catalog"))))
                    throw new InvalidDataException("Known unsupported RPU traps were simulated, hidden in UI or changed the checkpoint.");
                GD.Print("TRAPS_RPU_UNSUPPORTED_OK: exact RPU map/catalog/18 programs recognized as unavailable; disabled HUD action, no trap events or checkpoint effects; Vanilla audit unchanged.");
                GD.Print("TRAPS_QA_OK: RPU capability explicitly unavailable; no claim of playable traps.");
                return;
            }
            if (all.Count != 18 || all.Any(t => t.Trap.Elevation != 1 || t.Plate != TrapPlate.Hidden)) throw new InvalidDataException($"Expected 18 hidden traps on elevation 1, found {all.Count}.");
            TempleTrap trap = all[0].Trap;
            int beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(trap.Tile, d)).OfType<int>()
                .First(h => _campaign.Current.Travel.CanArrive(_campaign.Location with { Elevation = 1, Hex = h }));
            _campaign.Current.Travel.Arrive(_campaign.Location with { Elevation = 1, Hex = beside });
            ChangeElevation(1);
            // A d10 of 1 notices it; a d100 of 1 disarms it (no critical die before day 1).
            TrapResult noticed = _campaign.EnterTrapHex(new FixedRandom(1));
            if (!noticed.Stop || noticed.Events.All(e => e.Kind != TrapEventKind.Noticed)) throw new InvalidDataException("The trap beside the player was not noticed.");
            RefreshTrapPlates();
            if (_trapPlates?.GetChildCount() is not > 0) throw new InvalidDataException("The armed plate is not shown.");
            int xp = _campaign.Experience;
            var disarm = _campaign.DisarmTrap(trap.Sid, new FixedRandom(1), false);
            if (disarm.Events.Single().Kind != TrapEventKind.Disarmed || _campaign.Experience != xp + 25) throw new InvalidDataException("The disarm did not give 25 XP.");
            DisarmNearbyTrap();
            // Another found trap may lie beside the player too: the button then uses Traps on it, else it says why not.
            if (!_hud.NavigationStatusText.Contains("armadilha", StringComparison.OrdinalIgnoreCase) && !_hud.NavigationStatusText.StartsWith("Desarmar", StringComparison.Ordinal)) throw new InvalidDataException("The disarm button does not answer: " + _hud.NavigationStatusText);
            var saved = CheckpointFile.Decode(CheckpointFile.Encode(_campaign.Capture("catalog")));
            if (saved.Traps?.Any(t => t.Sid == trap.Sid && t.Noticed && t.Disarmed) != true) throw new InvalidDataException("The disarmed trap is not in the checkpoint.");
            await Task.CompletedTask;
            int seen = noticed.Events.Count(e => e.Kind == TrapEventKind.Noticed);
            GD.Print($"TRAPS_OK: 18 audited spear traps on elevation 1; beside hex {trap.Tile} a d10 of 1 noticed {seen} within reach, {trap.Program} was disarmed for 25 XP and saved.");
            GD.Print("TRAPS_QA_OK: Vanilla trap discovery/disarm and saved state verified.");
        }
        finally { _trapRandom = random; _trapsInChecks = traps; _checkingNavigation = checking; ResetWalker(); }
    }

    private sealed class FixedRandom(int value) : ICombatRandom { public int Between(int min, int max) => Math.Clamp(value, min, max); }
}
