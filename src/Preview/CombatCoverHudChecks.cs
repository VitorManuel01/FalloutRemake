using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _coverHudTest;

    // Deliberately ordinary misses: no critical failures, damage or target death in this reversible QA.
    private sealed class CoverHudRandom : ICombatRandom
    {
        public int Calls { get; private set; }
        public int Between(int min, int max) { Calls++; return Math.Clamp(90, min, max); }
    }

    private async Task CheckCombatCoverHud()
    {
        if (_campaign?.CurrentMap != 4 || _directory == null || _mapCatalog == null || _layout == null)
            throw new InvalidDataException("Cover HUD QA requires Arroyo and original data.");
        CheckMeasuredNatureCover();
        var world = _campaign;
        var location = world.Location;
        var preference = _combatPreferences;
        var weaponBefore = _combatWeapon;
        bool checking = _checkingNavigation;
        byte[] before = CheckpointFile.Encode(world.Capture(_mapCatalog.Source.Sha256));
        var data = new GameData(_directory);
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var weaponData = WeaponPrototypeData.Read(prototypes.Get(8));
        var ammoData = AmmoPrototypeData.Read(prototypes.Get(29));
        var weapon = CombatWeapon.Primary("Pistola 10mm [carga de QA]", weaponData, ammoData, weaponData.AmmoCapacity);
        var nav = world.Current.Doors.Navigation(_elevation);
        var source = world.Current.Map.ObjectLayers.SelectMany(l => l.Objects)
            .First(o => ((o.Header.Pid >> 24) & 0xF) == 1 && o.Header.Elevation == _elevation
                && (o.Header.Flags & HexNavigation.Hidden) == 0 && o.State.GetValueOrDefault("team", 1) != 0
                && _bodies.ContainsKey(o.Key));
        var reports = new List<object>();
        try
        {
            _checkingNavigation = true;
            ChangeCoverPreference(true);
            (MeasuredNatureCover Row, int From, int Target)? witness = null;
            // Only the QA combatant moves; the original MAP, keys, offsets and measured rock stay intact.
            foreach (var row in _measuredNatureCover.Where(r => r.Model == "RockS01" && r.Surface.Elevation == _elevation))
            {
                for (int direction = 0; direction < 6 && witness == null; direction++)
                {
                    int? target = FalloutGrid.Neighbor(row.Surface.Hex, (direction + 3) % 6), from = target;
                    for (int step = 0; step < 5 && from.HasValue; step++) from = FalloutGrid.Neighbor(from.Value, direction);
                    if (!from.HasValue || !target.HasValue || !nav.Walkable(from.Value) || !nav.Walkable(target.Value)
                        || nav.IsExit(from.Value) || nav.IsExit(target.Value)) continue;
                    world.Current.Travel.Arrive(location with { Hex = from.Value });
                    var probe = world.BeginCombat(new(world.Location, new[] { source.Key }, "player"), weapon, new CoverHudRandom());
                    probe.Get(source.Key).Hex = target.Value;
                    var preview = probe.Preview(CombatActionProposal.Attack("player", source.Key));
                    if (preview.Status == CombatActionStatus.Ready && preview.ToHit?.Cover == CoverKind.Half
                        && probe.CoverAt(probe.Get("player"), probe.Get(source.Key)).Sources.Contains(row.Surface.SourceKey))
                        witness = (row, from.Value, target.Value);
                    world.AbandonCombat();
                }
                if (witness != null) break;
            }
            if (witness is not { } scene) throw new InvalidDataException("No ready WorldSession shot through measured RockS01.");
            int? classicRaw = null;
            foreach (bool enabled in new[] { false, true })
            {
                world.Current.Travel.Arrive(location with { Hex = scene.From });
                BuildWorld();
                var choice = (CheckButton)_hud.FindChild("DirectionalCoverAction", true, false);
                choice.EmitSignal(BaseButton.SignalName.Toggled, enabled);
                if (world.DirectionalCoverEnabled != enabled || choice.ButtonPressed != enabled)
                    throw new InvalidDataException("QA did not use the actual HUD opt-in signal.");
                var random = new CoverHudRandom();
                _combatWeapon = NamedWeapon(weapon);
                _combat = world.BeginCombat(new(world.Location, new[] { source.Key }, "player"), weapon, random);
                var player = _combat.Get("player");
                var foe = _combat.Get(source.Key);
                foe.Hex = scene.Target;
                _bodies[source.Key].Position = CombatPoint(foe, foe.Hex);
                _walkerNode!.Position = CombatPoint(player, player.Hex);
                var rock = scene.Row.Surface;
                _world.AddChild(new Label3D { Text = $"ROCHA MEDIDA\nRockS01 · hex {rock.Hex}",
                    Position = Point(new GroundPoint(rock.Center.X, rock.Center.Z) - _layout!.Origin, 1.5f),
                    FontSize = 24, PixelSize = .01f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled,
                    NoDepthTest = true, Modulate = new Color("f0d07a") });
                OpenCombatView("ENSAIO QA · alvo reposicionado e pistola fornecida somente nesta luta; resultado descartado");
                RefreshCoverChoice();
                _focus = (_walkerNode.Position + _bodies[source.Key].Position) / 2;
                _camera.Size = 18;
                UpdateCamera();
                var action = CombatActionProposal.Attack("player", source.Key);
                int ap = player.ActionPoints, rounds = player.Weapon.Rounds;
                int rngBefore = random.Calls;
                var preview = _combat.Preview(action);
                var hit = preview.ToHit ?? throw new InvalidDataException("Missing hit breakdown.");
                var expectedStatus = enabled ? CombatActionStatus.Ready : CombatActionStatus.AimBlocked;
                if (preview.Status != expectedStatus || random.Calls != rngBefore || player.ActionPoints != ap
                    || player.Weapon.Rounds != rounds || !choice.Disabled)
                    throw new InvalidDataException($"Prediction invalid: {preview.Status}, RNG {rngBefore}/{random.Calls}, AP {ap}/{player.ActionPoints}, ammo {rounds}/{player.Weapon.Rounds}, choice disabled {choice.Disabled}.");
                if (!enabled) classicRaw = hit.Raw;
                if (enabled ? hit.Cover != CoverKind.Half || hit.CoverPenalty != 20 || hit.CoverArmorClassBonus != 10
                        || classicRaw - hit.Raw != 30
                    : hit.Cover != CoverKind.None || hit.CoverPenalty != 0 || hit.CoverArmorClassBonus != 0)
                    throw new InvalidDataException("On/off predictions do not match measured half-cover modifiers.");
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                Vector2 screen = _camera.UnprojectPosition(_bodies[source.Key].GlobalPosition);
                if (EnemyAtScreen(screen)?.Id != source.Key) throw new InvalidDataException("Screen picking missed QA target.");
                _combatHoverKey = "";
                CombatHoverAtScreen(screen);
                string hover = _hud.CombatPreviewText;
                if (!hover.Contains($"{hit.Chance}%") || !hover.Contains($"{preview.ActionPointCost} AP")
                    || enabled != hover.Contains("meia cobertura") || enabled != hover.Contains("− 20 cobertura"))
                    throw new InvalidDataException("Actual HUD hover differs from domain hit/AP/cover breakdown: " + hover);
                if (_capture != null) await Capture(Path.ChangeExtension(_capture, enabled ? "cover-on.png" : "cover-off.png"));
                int priorAttacks = _combat.Log.OfType<AttackResolved>().Count();
                CombatClickAtScreen(screen);
                if (_combat == null) throw new InvalidDataException("QA attack unexpectedly closed the fight.");
                var resolved = _combat.Log.OfType<AttackResolved>().Skip(priorAttacks).SingleOrDefault();
                var spent = _combat.Log.OfType<AmmoSpent>().SingleOrDefault();
                if (enabled ? resolved?.Chance != hit.Chance || player.ActionPoints != ap - preview.ActionPointCost
                        || player.Weapon.Rounds != rounds - 1 || spent?.Rounds != 1 || spent.Left != rounds - 1 || random.Calls == rngBefore
                    : resolved != null || spent != null || player.ActionPoints != ap || player.Weapon.Rounds != rounds || random.Calls != rngBefore)
                    throw new InvalidDataException("HUD click resolved with different chance/AP/ammunition or consumed a blocked shot.");
                if (enabled && _capture != null) await Capture(Path.ChangeExtension(_capture, "cover-fired.png"));
                reports.Add(new { Enabled = enabled, Status = preview.Status.ToString(), Prediction = hit, Hover = hover, preview.ActionPointCost,
                    ApBefore = ap, ApAfter = player.ActionPoints, RoundsBefore = rounds, RoundsAfter = player.Weapon.Rounds,
                    ResolvedChance = resolved?.Chance, RngCalls = random.Calls });
                GD.Print($"{(enabled ? "COV_HUD_HALF_OK" : "COV_HUD_CLASSIC_OK")}: {preview.Status}, hover/click {hit.Chance}%, raw {hit.Raw}, AP {ap}->{player.ActionPoints}, rounds {rounds}->{player.Weapon.Rounds}; original PRO 8/29; no campaign commit.");
                DiscardCombat();
            }
            File.WriteAllText(ProjectSettings.GlobalizePath("res://.local/cov001-hud-" + world.Current.Map.Source.Sha256[..12] + ".json"),
                JsonSerializer.Serialize(new { Map = 4, MapHash = world.Current.Map.Source.Sha256, WeaponPid = 8, AmmoPid = 29,
                    OriginalTargetKey = source.Key, OriginalTargetHex = source.Header.Tile, QaTargetHex = scene.Target,
                    QaPlayerHex = scene.From, Rock = scene.Row, ControlledQa = true, CampaignCombatCommitted = false, Shots = reports },
                    new JsonSerializerOptions { WriteIndented = true }));
        }
        finally
        {
            DiscardCombat();
            world.AbandonCombat();
            world.Current.Travel.Arrive(location);
            _combatPreferences = preference;
            _combatWeapon = weaponBefore;
            BuildWorld();
            _checkingNavigation = checking;
        }
        if (!before.SequenceEqual(CheckpointFile.Encode(world.Capture(_mapCatalog.Source.Sha256))))
            throw new InvalidDataException("Controlled HUD QA changed campaign checkpoint state.");
        GD.Print("COV_HUD_ATTACK_OK: real WorldSession BeginCombat, measured rock, HUD on/off hover and click agree on chance/AP/ammo; staged target and supplied gun discarded; campaign checkpoint unchanged. No natural encounter, acquisition or weapon custody claim.");
    }
}
