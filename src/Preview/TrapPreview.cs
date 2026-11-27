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
    private ICombatRandom? _trapRandom;
    private Node3D? _trapPlates;
    private string _trapPlateState = "";
    // Maps whose trap programs match neither audited program (Vanilla, RPU): their traps stay off, the HUD says so.
    private readonly HashSet<string> _unauditedTrapMaps = new(StringComparer.Ordinal);
    private bool TrapsUnavailable => _campaign != null && _unauditedTrapMaps.Contains(_campaign.Current.Map.Source.Sha256);
    private ICombatRandom TrapRandom => _trapRandom ??= new SeededCombatRandom(_combatSeed ?? (ulong)DateTime.UtcNow.Ticks);

    // The audited trap profile of a map (Vanilla or RPU programs); programs that match neither leave the map without traps.
    private TempleTrapProfile TrapProfile(MapDocument map, Func<string, GameResource> read)
    {
        try
        {
            var profile = TempleTrapProfile.Create(map, read);
            _unauditedTrapMaps.Remove(map.Source.Sha256);
            return profile;
        }
        catch (InvalidDataException error)
        {
            _unauditedTrapMaps.Add(map.Source.Sha256);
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
        RefreshTrapPlates(); RefreshDoorAction(); RefreshTrapNavigation();
        return result.Stop;
    }

    private void RefreshTrapNavigation()
    {
        if (_doors == null || _walker == null) return;
        _navigationStale = true;
        if (!_walker.Moving) RebuildWalkerNavigation();
        ClearRouteHover();
    }

    // A combatant's step on a trap (sprtrp0.msg 102/103 and 104/105 for others), in the fight's log.
    private string TrapCombatText(TrapTriggered trap) => trap.Kind switch
    {
        TrapEventKind.Noticed => $"{CombatName(trap.CombatantId)} vê uma placa saliente e para",
        TrapEventKind.Avoided => $"{CombatName(trap.CombatantId)} pisa na placa com o passo leve e a lança não sai",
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
        RefreshTrapPlates(); ApplyCombatCorpses(); RefreshTrapNavigation();
    }

    // sprtrp0.msg / generic.msg, in the preview's language.
    private static string TrapText(TrapEvent e) => e.Kind switch
    {
        TrapEventKind.Noticed => e.Critical ? "Você vê uma placa saliente no chão · parece fazer parte de uma armadilha" : "Você vê uma placa saliente no chão",
        TrapEventKind.Avoided => "Com o passo leve você pisa na placa sem disparar a lança",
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
        // KLA-001 slice 38: Vic's trapped door beside the dude (use_skill_on_p_proc with Traps: find, then disarm).
        if (_doors != null && _walker != null && _doors.TemplateDoors.FirstOrDefault(p => p.Value.Script.NoticeVariable != null
                && _campaign.Current.Map.FindObject(p.Key) is { } d && d.Header.Elevation == _elevation && FalloutGrid.Distance(d.Header.Tile, _walker.CurrentHex) == 1).Key is { } doorKey)
        {
            DoorTrapResult door = _campaign.UseTrapsOnDoor(doorKey, moving);
            foreach (string line in door.Lines) _hud.Modular.AppendLog("exploration", line, repeat: true);
            NavigationStatus(door.Status == DoorTrapStatus.Ready ? string.Join(" · ", door.Lines) + $" · {_campaign.HitPoints}/{_campaign.MaxHitPoints} HP"
                : "Armadilhas: aproxime-se da porta e pare de andar.");
            if (_campaign.HitPoints <= 0) ResetWalker();
            RefreshDoorAction();
            return;
        }
        var traps = _campaign.Traps.Where(t => t.Plate == TrapPlate.Armed).Select(t => t.Trap).ToArray();
        if (TrapsUnavailable) { NavigationStatus("Armadilhas indisponíveis: os programas de armadilha destes dados não foram auditados."); return; }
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
        RefreshTrapPlates(); RefreshDoorAction(); RefreshTrapNavigation();
    }

    // The plates the scripts create on found (0x020005B7), disarmed (0x020005B8) and sprung (0x020005B9) traps of this elevation.
    private void RefreshTrapPlates()
    {
        if (_campaign == null || _layout == null || _world == null) return;
        var shown = _campaign.Traps.Where(t => t.Plate != TrapPlate.Hidden && t.Trap.Elevation == _elevation).ToArray();
        _hud.TrapAvailability(!TrapsUnavailable);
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
    /// TRAPS_OK: the audited profile (Vanilla or RPU programs) finds the 18 spear traps of arcaves.map elevation 1; next to the first one a scripted
    /// d10 notices it (the plate shows and the walk would halt), the disarm button uses Traps on it for 25 XP once, and the
    /// state survives a checkpoint round trip. Stepping onto a trap and the spear's damage are covered by TrapTests.
    /// </summary>
    private async Task CheckTraps()
    {
        bool checking = _checkingNavigation, traps = _trapsInChecks; _checkingNavigation = true; _trapsInChecks = true;
        ICombatRandom? random = _trapRandom;
        try
        {
            ResetWalker();
            var all = _campaign!.Traps;
            if (all.Count != 18 || all.Any(t => t.Trap.Elevation != 1 || t.Plate != TrapPlate.Hidden)) throw new InvalidDataException($"Expected 18 hidden traps on elevation 1, found {all.Count}.");
            TempleTrap trap = all[0].Trap;
            int beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(trap.Tile, d)).OfType<int>()
                .First(h => _campaign.Current.Travel.CanArrive(_campaign.Location with { Elevation = 1, Hex = h }));
            _campaign.Current.Travel.Arrive(_campaign.Location with { Elevation = 1, Hex = beside });
            ChangeElevation(1);
            // A d10 of 1 notices it; a d100 of 1 disarms it (no critical die before day 1).
            TrapResult noticed = _campaign.EnterTrapHex(new FixedRandom(1));
            if (!noticed.Stop || noticed.Events.All(e => e.Kind != TrapEventKind.Noticed)) throw new InvalidDataException("The trap beside the player was not noticed.");
            RefreshTrapPlates(); RefreshTrapNavigation();
            if (_trapPlates?.GetChildCount() is not > 0) throw new InvalidDataException("The armed plate is not shown.");
            if (!_navigation!.IsHazard(trap.Tile)) throw new InvalidDataException("Noticed armed trap was not marked in navigation.");
            HexRoute deliberate = _navigation.FindRoute(_walker!.CurrentHex, trap.Tile);
            if (deliberate.Status != RouteStatus.Ready || deliberate.Tiles[^1] != trap.Tile)
                throw new InvalidDataException("Deliberate route onto noticed trap failed.");
            int pastTrap = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(trap.Tile, d)).OfType<int>()
                .First(h => h != _walker.CurrentHex && _navigation.Walkable(h) && !_navigation.IsExit(h) && !_navigation.IsHazard(h) && _reachable!.Distance(h) >= 0);
            HexRoute safe = _navigation.FindRoute(_walker.CurrentHex, pastTrap);
            if (safe.Status != RouteStatus.Ready || safe.Tiles.Contains(trap.Tile))
                throw new InvalidDataException("Route past noticed armed trap did not avoid it.");
            // Real walk simulation: moving onto a hex near a hidden trap halts via StepOnTraps and refreshes _navigation/_reachable cleanly.
            if (!_walkMode) ToggleWalkMode();
            HexRoute liveSafe = RequestWalk(pastTrap);
            if (liveSafe.Status != RouteStatus.Ready || liveSafe.Tiles.Contains(trap.Tile))
                throw new InvalidDataException("RequestWalk past noticed armed trap did not avoid it.");
            StopWalking();
            PreviewGroundRoute(pastTrap);
            if (_hoverStatus != RouteStatus.Ready || _hoverPath.Contains(trap.Tile))
                throw new InvalidDataException("Hover preview past noticed armed trap did not avoid it.");
            PreviewGroundRoute(trap.Tile);
            if (_hoverStatus != RouteStatus.Ready || _hoverPath[^1] != trap.Tile)
                throw new InvalidDataException("Hover preview targeting noticed armed trap deliberately failed.");
            int xp = _campaign.Experience;
            var disarm = _campaign.DisarmTrap(trap.Sid, new FixedRandom(1), false);
            if (disarm.Events.Single().Kind != TrapEventKind.Disarmed || _campaign.Experience != xp + 25) throw new InvalidDataException("The disarm did not give 25 XP.");
            DisarmNearbyTrap();
            // Another found trap may lie beside the player too: the button then uses Traps on it, else it says why not.
            if (!_hud.NavigationStatusText.Contains("armadilha", StringComparison.OrdinalIgnoreCase) && !_hud.NavigationStatusText.StartsWith("Desarmar", StringComparison.Ordinal)) throw new InvalidDataException("The disarm button does not answer: " + _hud.NavigationStatusText);
            var saved = CheckpointFile.Decode(CheckpointFile.Encode(_campaign.Capture("catalog")));
            if (saved.Traps?.Any(t => t.Sid == trap.Sid && t.Noticed && t.Disarmed) != true) throw new InvalidDataException("The disarmed trap is not in the checkpoint.");

            // Verify live AdvanceWalker -> StepOnTraps -> halt -> RefreshTrapNavigation -> detour route from elevation 1 entry.
            ResetWalker();
            int entryHex = IsRpu ? 29096 : 29097;
            _campaign.Current.Travel.Arrive(new(3, 1, entryHex, 0));
            ChangeElevation(1);
            TempleTrap entryTrap = _campaign.Traps.OrderBy(t => FalloutGrid.Distance(entryHex, t.Trap.Tile)).First().Trap;
            _trapRandom = new FixedRandom(1);
            if (!_walkMode) ToggleWalkMode();
            if (RequestWalk(entryTrap.Tile).Status != RouteStatus.Ready) throw new InvalidDataException("Walk to elevation-1 entry trap failed.");
            for (int step = 0; step < 20 && _walker!.Moving; step++)
            {
                _checkingNavigation = false; AdvanceWalker(.25); _checkingNavigation = true;
            }
            if (_walker!.Moving || _walker.CurrentHex == entryTrap.Tile || !_navigation!.IsHazard(entryTrap.Tile))
                throw new InvalidDataException("Live walk did not halt and mark discovered trap as hazard.");
            int pastEntryTrap = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(entryTrap.Tile, d)).OfType<int>()
                .First(h => h != _walker.CurrentHex && _navigation.Walkable(h) && !_navigation.IsExit(h) && !_navigation.IsHazard(h) && _reachable!.Distance(h) >= 0);
            HexRoute liveDetour = RequestWalk(pastEntryTrap);
            if (liveDetour.Status != RouteStatus.Ready || liveDetour.Tiles.Contains(entryTrap.Tile))
                throw new InvalidDataException("Live walk past halted discovered trap did not detour around it.");
            StopWalking();
            await Task.CompletedTask;
            int seen = noticed.Events.Count(e => e.Kind == TrapEventKind.Noticed);
            string rules = string.Join("/", all.Select(t => t.Trap.Rules).Distinct());
            GD.Print($"TRAPS_OK: 18 audited spear traps ({rules}) on elevation 1; beside hex {trap.Tile} a d10 of 1 noticed {seen} within reach, {trap.Program} was disarmed for 25 XP and saved.");
            GD.Print($"TRAPS_QA_OK: {rules} trap discovery/disarm and saved state verified.");
        }
        finally { _trapRandom = random; _trapsInChecks = traps; _checkingNavigation = checking; ResetWalker(); }
    }

    private sealed class FixedRandom(int value) : ICombatRandom { public int Between(int min, int max) => Math.Clamp(value, min, max); }
}
