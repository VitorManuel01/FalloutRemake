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

public partial class TemplePreview
{
    private async Task CheckBlocoC()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? fileBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        string testCoverPrefPath = ProjectSettings.GlobalizePath("res://.local/combat-preferences-test.json");
        byte[]? coverPrefBefore = File.Exists(testCoverPrefPath) ? File.ReadAllBytes(testCoverPrefPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters, forced = _forceCombatAnimation,
            walking = _walkMode, inspection = _hud.InspectionVisible, checkCover = _checkingCombatPreferences;
        CombatPreferences prefBefore = _combatPreferences;
        ulong? seed = _combatSeed;

        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task WaitWhile(Func<bool> condition, int maxMs = 8000)
        {
            ulong started = Time.GetTicksMsec();
            while (condition() && Time.GetTicksMsec() - started < (ulong)maxMs)
                await Frames(1);
        }

        ulong FindD100Seed(Func<int, bool> predicate)
        {
            for (ulong s = 1; s < 10000; s++)
            {
                if (predicate(new SeededCombatRandom(s).Between(1, 100))) return s;
            }
            throw new InvalidDataException("Could not find seeded d100 roll matching predicate.");
        }

        try
        {
            _checkingNavigation = true;
            _combatEncounters = false;
            _forceCombatAnimation = true;
            _checkingCombatPreferences = false;
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet(); CloseModularWindow();
            StartWithCharacter(PlayerCharacter.Neutral);
            _hud.SetInspectionVisible(false);

            // 1. Verify shared human preset scene retains its 21 authored clips (custom cover clips stay per-instance).
            if (ResourceLoader.Load<PackedScene>("res://Assets/Characters/ChosenOne/PresetMale1.glb") is { } presetScene)
            {
                Node presetRoot = presetScene.Instantiate();
                try
                {
                    AnimationPlayer presetAnim = presetRoot.FindChildren("*", nameof(AnimationPlayer), true, false).OfType<AnimationPlayer>().Single();
                    Assert(presetAnim.GetAnimationList().Length == 21,
                        $"Shared PresetMale1.glb library count mutated (expected 21, got {presetAnim.GetAnimationList().Length}).");
                }
                finally { presetRoot.Free(); }
            }

            // Open first door so elevation-0 ants and locked metal door are reachable.
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            FinishDoorAnimations();

            CarriedItem spear = _campaign.Carried.First(c => c.Source.Header.Pid == SpearPid);
            _campaign.SetActiveHand(Hand.Left);
            Assert(_campaign.Wield(spear, Hand.Left, false) == HandStatus.Ready, "Failed to wield spear in Left hand.");
            Assert(_campaign.ToggleAttackMode(false) == HandStatus.Ready && _campaign.UsesSecondMode(Hand.Left) && _campaign.PlayerWeapon().Throws,
                "Failed to switch spear to Throw mode.");

            ulong hitSeed = FindD100Seed(r => r <= 5);
            ulong missSeed = FindD100Seed(r => r == 100);

            (PreviewObject Ant, int ThrowFrom, int FoeHex)? stageCritterThrow = null;
            PreviewObject[] elev0AllAnts = _layout.Objects.Where(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == 0).ToArray();
            Assert(elev0AllAnts.Length > 0, "Expected at least 1 Giant Ant on elevation 0.");
            foreach (PreviewObject candidateAnt in elev0AllAnts)
            {
                int candFoe = candidateAnt.Source.Header.Tile;
                foreach (int h in Enumerable.Range(1, 39999))
                {
                    if (!_navigation!.Walkable(h) || _navigation.IsExit(h) || h == candFoe) continue;
                    if (FalloutGrid.Distance(h, candFoe) is < 3 or > 5) continue;
                    if (OriginalStraightPath.FirstBlocked(h, candFoe, t => _navigation.ShotBlockersAt(t).Any(), nodeStep: 32) == null)
                    {
                        stageCritterThrow = (candidateAnt, h, candFoe);
                        break;
                    }
                }
                if (stageCritterThrow != null) break;
            }
            if (stageCritterThrow == null)
            {
                PreviewObject fallbackAnt = elev0AllAnts[0];
                foreach (int h in Enumerable.Range(1, 39999))
                {
                    if (!_navigation!.Walkable(h) || _navigation.IsExit(h)) continue;
                    int? f = FalloutGrid.Neighbor(h, 1);
                    for (int s = 0; s < 3 && f.HasValue; s++) f = FalloutGrid.Neighbor(f.Value, 1);
                    if (!f.HasValue || !_navigation.Walkable(f.Value) || _navigation.IsExit(f.Value)) continue;
                    if (OriginalStraightPath.FirstBlocked(h, f.Value, t => _navigation.ShotBlockersAt(t).Any(), nodeStep: 32) == null)
                    {
                        stageCritterThrow = (fallbackAnt, h, f.Value);
                        break;
                    }
                }
            }
            Assert(stageCritterThrow != null, "#8/#27: Could not stage an unblocked throw line on elevation 0.");
            PreviewObject antObj = stageCritterThrow!.Value.Ant;

            // 2. #8 & #27 (CritterHit): 3D flying spear follows parabolic arc and is cleanly recoverable with 0% break.
            {
                int foeHex = stageCritterThrow.Value.FoeHex;
                int throwFrom = stageCritterThrow.Value.ThrowFrom;
                _campaign.Current.Travel.Arrive(new(3, 0, throwFrom, 0));
                _walker = new HexWalker(_navigation!, throwFrom);
                _walkerNode!.Position = Point(_walker.Position - _layout.Origin, 0);
                _combatSeed = hitSeed;
                StartCombat(new CombatEncounter(_campaign.Location, new[] { antObj.Source.Key }, "player"));
                if (_combat!.Active is { IsPlayer: false }) { UpdateCombat(ScaledEnemyTurnDelay + 0.1); await WaitWhile(() => CombatAnimationBlocksInput); }
                _combat.Get(antObj.Source.Key).Hex = foeHex;
                _bodies[antObj.Source.Key].Position = CombatPoint(_combat.Get(antObj.Source.Key), foeHex);
                _combat.Get("player").ActionPoints = 10;

                ApplyCombatResult(_combat.Execute(CombatActionProposal.Attack("player", antObj.Source.Key)));
                Assert(_lastThrownFlight is { Used3DSpear: true, Impact: ThrownImpactKind.CritterHit, RestingPose: "ground_flat" }
                    && _lastThrownFlight.MidArcPos.Y > _lastThrownFlight.StartPos.Y,
                    $"#8: 3D spear critter-hit flight telemetry invalid: {_lastThrownFlight}");
                await WaitWhile(() => CombatAnimationBlocksInput, 4000);
                Node3D groundNode = _groundNodes.Single();
                Assert(groundNode.GetNodeOrNull<Node3D>("Spear3DModel") is { Visible: true }
                    && groundNode.GetMeta("uses_3d_spear").AsBool()
                    && groundNode.GetMeta("resting_pose").AsString() == "ground_flat",
                    "#8/#27: Ground node after hit throw missing visible Spear3DModel.");

                GroundItem groundSpear = _campaign.GroundItems.Single().Item;
                DiscardCombat();
                _campaign.Current.Travel.Arrive(new(3, 0, groundSpear.Place.Hex, 0));
                Assert(_campaign.PickUp(3, groundSpear, false) == ItemTakeStatus.Ready
                    && _campaign.Carried.Any(c => c.Source.Header.Pid == SpearPid),
                    "#27: Failed to recover spear from ground after critter hit.");
                RefreshGroundItems();
                spear = _campaign.Carried.First(c => c.Source.Header.Pid == SpearPid);
                _campaign.Wield(spear, Hand.Left, false);
                if (!_campaign.UsesSecondMode(Hand.Left)) _campaign.ToggleAttackMode(false);
            }

            // 3. #27 (ThinMetalWall vs ThickStoneWall): test embedded metal (door/iron arch) and ricochet stone wall + recovery.
            HexNavigation nav0 = _campaign.Current.Doors.Navigation(0);
            PreviewObject lockedDoor = _layout.Objects.Single(o => o.Source.Offset == LockedDoorOffset);
            int doorHex = lockedDoor.Source.Header.Tile;
            (int ActorHex, int TargetHex)? FindThrowLineToObstacle(int obstacleHex, Func<HexBlocker, bool> matchBlocker)
            {
                for (int d = 0; d < 6; d++)
                {
                    int? step1 = FalloutGrid.Neighbor(obstacleHex, d);
                    int? step2 = step1.HasValue ? FalloutGrid.Neighbor(step1.Value, d) : null;
                    int? step3 = step2.HasValue ? FalloutGrid.Neighbor(step2.Value, d) : null;
                    int? step4 = step3.HasValue ? FalloutGrid.Neighbor(step3.Value, d) : null;
                    if (!step1.HasValue || !step2.HasValue || !step4.HasValue) continue;
                    int actorHex = step4.Value, targetHex = step2.Value;
                    if (!nav0.Walkable(actorHex) || !nav0.Walkable(targetHex) || nav0.IsExit(actorHex) || nav0.IsExit(targetHex)) continue;
                    if (OriginalStraightPath.FirstBlocked(actorHex, targetHex, t => nav0.ShotBlockersAt(t).Any(), nodeStep: 32) != null) continue;
                    int beyond = OriginalStraightPath.TileBeyond(actorHex, targetHex, 8);
                    int? firstHit = OriginalStraightPath.FirstBlocked(targetHex, beyond, t => t != targetHex && nav0.ShotBlockersAt(t).Any(), nodeStep: 32);
                    if (firstHit == obstacleHex && nav0.ShotBlockersAt(obstacleHex).Any(matchBlocker))
                        return (actorHex, targetHex);
                }
                return null;
            }

            // 3a. ThinMetalWall witness (LockedDoorOffset closed door).
            var metalLine = FindThrowLineToObstacle(doorHex, b => b.IsDoor)
                ?? throw new InvalidDataException("Could not stage a throw line into the locked metal door.");
            {
                _campaign.Current.Travel.Arrive(new(3, 0, metalLine.ActorHex, 0));
                _walker = new HexWalker(nav0, metalLine.ActorHex);
                _walkerNode!.Position = Point(_walker.Position - _layout.Origin, 0);
                _combatSeed = missSeed;
                StartCombat(new CombatEncounter(_campaign.Location, new[] { antObj.Source.Key }, "player"));
                _combat!.Get(antObj.Source.Key).Hex = metalLine.TargetHex;
                _bodies[antObj.Source.Key].Position = CombatPoint(_combat.Get(antObj.Source.Key), metalLine.TargetHex);
                _combat.Get("player").ActionPoints = 10;
                ApplyCombatResult(_combat.Execute(CombatActionProposal.Attack("player", antObj.Source.Key)));
                Assert(_lastThrownFlight is { Used3DSpear: true, Impact: ThrownImpactKind.ThinMetalWall, RestingPose: "embedded_metal" },
                    $"#27: Thin metal wall throw did not classify/pose as embedded_metal: {_lastThrownFlight}");
                await WaitWhile(() => CombatAnimationBlocksInput, 4000);
                Node3D metalNode = _groundNodes.Single();
                Assert(metalNode.GetNodeOrNull<Node3D>("Spear3DModel") is { Visible: true }
                    && metalNode.GetMeta("resting_pose").AsString() == "embedded_metal",
                    "#27: Embedded metal ground spear visual/metadata missing.");
                GroundItem groundMetal = _campaign.GroundItems.Single().Item;
                int pickupHex = nav0.Walkable(groundMetal.Place.Hex) ? groundMetal.Place.Hex
                    : Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(groundMetal.Place.Hex, d)).OfType<int>().First(nav0.Walkable);
                DiscardCombat();
                _campaign.Current.Travel.Arrive(new(3, 0, pickupHex, 0));
                Assert(_campaign.PickUp(3, groundMetal, false) == ItemTakeStatus.Ready
                    && _campaign.Carried.Any(c => c.Source.Header.Pid == SpearPid),
                    "#27: Failed to recover spear embedded in thin metal door.");
                RefreshGroundItems();
                spear = _campaign.Carried.First(c => c.Source.Header.Pid == SpearPid);
                _campaign.Wield(spear, Hand.Left, false);
                if (!_campaign.UsesSecondMode(Hand.Left)) _campaign.ToggleAttackMode(false);
            }

            // 3b. ThickStoneWall witness (stone wall on elevation 0).
            (int WallHex, int ActorHex, int TargetHex)? stoneLine = null;
            foreach (PreviewObject wall in _layout.Objects.Where(o => o.Kind == PreviewKind.Wall && o.Source.Header.Elevation == 0
                && TempleArchitecture.ArtShape(ArtName("art/walls/walls.lst", o.Source.Header.Fid & 0xFFF)) is not (WallArtShape.ArchHalfX or WallArtShape.ArchHalfZ)))
            {
                if (FindThrowLineToObstacle(wall.Source.Header.Tile, b => b.FidType == 3) is { } found)
                {
                    stoneLine = (wall.Source.Header.Tile, found.ActorHex, found.TargetHex);
                    break;
                }
            }
            Assert(stoneLine != null, "Could not stage a throw line into an elevation-0 stone wall.");
            {
                _campaign.Current.Travel.Arrive(new(3, 0, stoneLine!.Value.ActorHex, 0));
                _walker = new HexWalker(nav0, stoneLine.Value.ActorHex);
                _walkerNode!.Position = Point(_walker.Position - _layout.Origin, 0);
                _combatSeed = missSeed;
                StartCombat(new CombatEncounter(_campaign.Location, new[] { antObj.Source.Key }, "player"));
                _combat!.Get(antObj.Source.Key).Hex = stoneLine.Value.TargetHex;
                _bodies[antObj.Source.Key].Position = CombatPoint(_combat.Get(antObj.Source.Key), stoneLine.Value.TargetHex);
                _combat.Get("player").ActionPoints = 10;
                ApplyCombatResult(_combat.Execute(CombatActionProposal.Attack("player", antObj.Source.Key)));
                Assert(_lastThrownFlight is { Used3DSpear: true, Impact: ThrownImpactKind.ThickStoneWall, RestingPose: "ricochet_stone_floor" },
                    $"#27: Thick stone wall throw did not classify/pose as ricochet_stone_floor: {_lastThrownFlight}");
                await WaitWhile(() => CombatAnimationBlocksInput, 4000);
                Node3D stoneNode = _groundNodes.Single();
                Assert(stoneNode.GetNodeOrNull<Node3D>("Spear3DModel") is { Visible: true }
                    && stoneNode.GetMeta("resting_pose").AsString() == "ricochet_stone_floor",
                    "#27: Stone wall ricochet spear visual/metadata missing.");
                GroundItem groundStone = _campaign.GroundItems.Single().Item;
                int pickupHex = nav0.Walkable(groundStone.Place.Hex) ? groundStone.Place.Hex
                    : Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(groundStone.Place.Hex, d)).OfType<int>().First(nav0.Walkable);
                DiscardCombat();
                _campaign.Current.Travel.Arrive(new(3, 0, pickupHex, 0));
                Assert(_campaign.PickUp(3, groundStone, false) == ItemTakeStatus.Ready
                    && _campaign.Carried.Any(c => c.Source.Header.Pid == SpearPid),
                    "#27: Failed to recover spear after thick stone wall ricochet.");
                RefreshGroundItems();
            }

            // 4. #21: Blue cover indicators (half_blue_shield / full_blue_shield) + crouch / wall-back / firearm-shoot animations.
            ChangeCoverPreference(true);
            Assert(_campaign.DirectionalCoverEnabled && _measuredArchitectureCover.Count > 0,
                "#21: Architectural cover profile did not build on Temple map.");
            var data = new GameData(_directory!);
            var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
            var gunData = WeaponPrototypeData.Read(prototypes.Get(8));
            var ammoData = AmmoPrototypeData.Read(prototypes.Get(29));
            var pistol = CombatWeapon.Primary("Pistola 10mm", gunData, ammoData, gunData.AmmoCapacity);

            // Find one Low (Half) cover witness and one Tall (Corner/Full) cover witness against an enemy.
            (int PlayerHex, int FoeHex, string SourceKey)? halfWitness = null;
            (int PlayerHex, int FoeHex, string SourceKey)? tallWitness = null;
            CombatCoverProfile archProfile = MeasuredCoverProfile()!;
            foreach (CoverSurface surface in archProfile.Surfaces)
            {
                if (halfWitness != null && surface.Height == CoverHeight.Low) continue;
                if (tallWitness != null && surface.Height == CoverHeight.Tall) continue;
                for (int d = 0; d < 6; d++)
                {
                    int? defenderHex = FalloutGrid.Neighbor(surface.Hex, (d + 3) % 6);
                    int? attackerHex = FalloutGrid.Neighbor(surface.Hex, d);
                    for (int step = 0; step < 3 && attackerHex.HasValue; step++) attackerHex = FalloutGrid.Neighbor(attackerHex.Value, d);
                    if (!defenderHex.HasValue || !attackerHex.HasValue || !nav0.Walkable(defenderHex.Value) || !nav0.Walkable(attackerHex.Value))
                        continue;
                    CoverResult cr = archProfile.Evaluate(attackerHex.Value, defenderHex.Value, 0);
                    if (surface.Height == CoverHeight.Low && cr.Kind == CoverKind.Half && cr.Sources.Contains(surface.SourceKey))
                    {
                        bool otherWallBlocks = OriginalStraightPath.FirstBlocked(defenderHex.Value, attackerHex.Value,
                            t => nav0.ShotBlockersAt(t).Any(b => !archProfile.Surfaces.Any(s => s.Hex == t && s.Height == CoverHeight.Low)), nodeStep: 32) != null;
                        if (!otherWallBlocks)
                            halfWitness ??= (defenderHex.Value, attackerHex.Value, surface.SourceKey);
                    }
                    else if (surface.Height == CoverHeight.Tall && cr.Kind is CoverKind.Full or CoverKind.Corner && cr.Sources.Contains(surface.SourceKey))
                    {
                        tallWitness ??= (defenderHex.Value, attackerHex.Value, surface.SourceKey);
                    }
                }
                if (halfWitness != null && tallWitness != null) break;
            }
            Assert(halfWitness != null && tallWitness != null,
                $"#21: Missing Half ({halfWitness != null}) or Tall ({tallWitness != null}) Temple cover witness.");

            // Unwield spear so player fights with 10mm pistol.
            _campaign.Unwield(Hand.Left, false);
            UpdatePlayerSpear();
            _campaign.Current.Travel.Arrive(new(3, 0, halfWitness!.Value.PlayerHex, 0));
            _walker = new HexWalker(nav0, halfWitness.Value.PlayerHex);
            _walkerNode!.Position = Point(_walker.Position - _layout.Origin, 0);
            _combatWeapon = NamedWeapon(pistol);
            _combatSeed = missSeed;
            _combat = _campaign.BeginCombat(new CombatEncounter(_campaign.Location, new[] { antObj.Source.Key }, "player"), pistol, new SeededCombatRandom(missSeed));
            AttachThrownClassifier(_combat);
            _combat.Get(antObj.Source.Key).Hex = halfWitness.Value.FoeHex;
            _bodies[antObj.Source.Key].Position = CombatPoint(_combat.Get(antObj.Source.Key), halfWitness.Value.FoeHex);
            OpenCombatView("#21 QA: cobertura meia e alta");
            await Frames(5);

            Assert(_coverIndicatorsLayer != null && _coverIndicatorsLayer.GetChildren().OfType<Sprite3D>()
                .Any(s => s.GetMeta("shield_type").AsString() == "half_blue_shield" && s.GetMeta("source_key").AsString() == halfWitness.Value.SourceKey),
                "#21: Half-cover blue shield Sprite3D indicator missing.");
            var coverPlayer = _playerRig!.Player!;
            await WaitWhile(() => coverPlayer.CurrentAnimation != CoverHalfIdleClip, 2500);
            string halfIdle = coverPlayer.CurrentAnimation.ToString();
            Assert(halfIdle == CoverHalfIdleClip, $"#21: Expected '{CoverHalfIdleClip}' behind Half cover, got '{halfIdle}'.");

            // Shoot firearm from cover and verify Cover_Firearm_Lean_Shoot plays.
            Assert(_combat.Preview(CombatActionProposal.Attack("player", antObj.Source.Key)).Status == CombatActionStatus.Ready,
                "#21: Staged half-cover shot was not Ready.");
            ApplyCombatResult(_combat.Execute(CombatActionProposal.Attack("player", antObj.Source.Key)));
            await Frames(1);
            string shootClip = coverPlayer.CurrentAnimation.ToString();
            Assert(PistolClipBase(shootClip) == CoverFirearmShootClip,
                $"#21: Expected '{CoverFirearmShootClip}' when shooting firearm from cover, got '{shootClip}'.");
            await WaitWhile(() => CombatAnimationBlocksInput, 4000);

            // Move player behind Tall wall cover and verify full_blue_shield + Cover_Tall_Wall_Back_Idle.
            _combat.Get("player").Hex = tallWitness!.Value.PlayerHex;
            _combat.Get(antObj.Source.Key).Hex = tallWitness.Value.FoeHex;
            _walkerNode!.Position = CombatPoint(_combat.Get("player"), tallWitness.Value.PlayerHex);
            _bodies[antObj.Source.Key].Position = CombatPoint(_combat.Get(antObj.Source.Key), tallWitness.Value.FoeHex);
            _playerRig.Last = _walkerNode.Position; _playerRig.Lag = Vector3.Zero; _playerRig.Moving = 0;
            RefreshCombatCoverIndicators();
            await Frames(5);
            Assert(_coverIndicatorsLayer != null && _coverIndicatorsLayer.GetChildren().OfType<Sprite3D>()
                .Any(s => s.GetMeta("shield_type").AsString() == "full_blue_shield" && s.GetMeta("source_key").AsString() == tallWitness.Value.SourceKey),
                "#21: Tall/full-cover blue shield Sprite3D indicator missing.");
            string tallIdle = coverPlayer.CurrentAnimation.ToString();
            Assert(tallIdle == CoverTallIdleClip, $"#21: Expected '{CoverTallIdleClip}' behind Tall cover, got '{tallIdle}'.");

            DiscardCombat();
            Assert(_coverIndicatorsLayer == null || _coverIndicatorsLayer.GetChildCount() == 0,
                "#21: Cover indicators were not cleared when combat ended.");

            // 5. #28: Live Godot CombatAi tactical verification (AimBlocked lateral reposition + strict AP).
            {
                PreviewObject[] elev0Ants = _layout.Objects.Where(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == 0).Take(2).ToArray();
                Assert(elev0Ants.Length == 2, "#28: Expected at least 2 ants on elevation 0.");
                (int PlayerHex, int FoeHex)? tacticalWitness = null;
                static IEnumerable<int> HexesWithinRadius(int center, int radius, HexNavigation nav)
                {
                    var visited = new HashSet<int> { center };
                    var frontier = new Queue<(int Hex, int Dist)>();
                    frontier.Enqueue((center, 0));
                    while (frontier.Count > 0)
                    {
                        var (h, dist) = frontier.Dequeue();
                        if (dist > 0 && nav.Walkable(h) && !nav.IsExit(h)) yield return h;
                        if (dist >= radius) continue;
                        for (int d = 0; d < 6; d++)
                        {
                            if (FalloutGrid.Neighbor(h, d) is int n && visited.Add(n))
                                frontier.Enqueue((n, dist + 1));
                        }
                    }
                }
                static bool CanSidestepClearInThreeSteps(int start, int target, int allyHex, HexNavigation nav)
                {
                    var visited = new HashSet<int> { start };
                    var queue = new Queue<(int Hex, int Steps)>();
                    queue.Enqueue((start, 0));
                    while (queue.Count > 0)
                    {
                        var (cur, steps) = queue.Dequeue();
                        if (steps > 0 && OriginalStraightPath.FirstBlocked(cur, target, t => nav.ShotBlockersAt(t).Any(), nodeStep: 32) == null)
                            return true;
                        if (steps >= 3) continue;
                        for (int d = 0; d < 6; d++)
                        {
                            if (FalloutGrid.Neighbor(cur, d) is int n && n != target && n != allyHex
                                && nav.Walkable(n) && !nav.IsExit(n) && visited.Add(n))
                                queue.Enqueue((n, steps + 1));
                        }
                    }
                    return false;
                }
                int allyTile = elev0Ants[1].Source.Header.Tile;
                foreach (CoverSurface surface in archProfile.Surfaces.Where(s => s.Height == CoverHeight.Tall))
                {
                    int[] near = HexesWithinRadius(surface.Hex, 2, nav0).Where(h => h != allyTile).ToArray();
                    foreach (int candPlayer in near)
                    {
                        foreach (int candFoe in HexesWithinRadius(surface.Hex, 3, nav0))
                        {
                            if (candFoe == candPlayer || candFoe == allyTile) continue;
                            if (FalloutGrid.Distance(candFoe, candPlayer) is < 2 or > 6) continue;
                            if (OriginalStraightPath.FirstBlocked(candFoe, candPlayer, t => nav0.ShotBlockersAt(t).Any(), nodeStep: 32) == null)
                                continue;
                            if (CanSidestepClearInThreeSteps(candFoe, candPlayer, allyTile, nav0))
                            {
                                tacticalWitness = (candPlayer, candFoe);
                                break;
                            }
                        }
                        if (tacticalWitness != null) break;
                    }
                    if (tacticalWitness != null) break;
                }
                Assert(tacticalWitness != null, "#28: Could not stage an AimBlocked pillar/wall-edge witness with a 1-3 step sidestep.");
                int pHex = tacticalWitness!.Value.PlayerHex;
                int fHex = tacticalWitness.Value.FoeHex;
                _campaign.Current.Travel.Arrive(new(3, 0, pHex, 0));
                _walker = new HexWalker(nav0, pHex);
                _walkerNode!.Position = Point(_walker.Position - _layout.Origin, 0);
                var baseFight = _campaign.BeginCombat(new CombatEncounter(_campaign.Location, new[] { elev0Ants[0].Source.Key, elev0Ants[1].Source.Key }, elev0Ants[0].Source.Key),
                    pistol, new SeededCombatRandom(missSeed));
                CombatantState basePlayer = baseFight.Get("player");
                CombatantState baseG = baseFight.Get(elev0Ants[0].Source.Key);
                CombatantState baseAlly = baseFight.Get(elev0Ants[1].Source.Key);
                var gunnerStats = baseG.Stats with { MaxActionPoints = 8, CombatSkills = Enumerable.Repeat(95, 6).ToArray() };
                var gunnerState = new CombatantState(baseG.Id, baseG.Name, baseG.Pid, baseG.Team, false, fHex, baseG.Elevation, gunnerStats, pistol, baseG.HitPoints, baseG.Experience)
                {
                    Ai = new AiPacket("Gunner", 99, 30, 0, 0, 50, 0, 40, 1000000, 0, -1, -1, -1, -1, -1, -1, -1),
                    NaturalWeapon = CombatWeapon.Unarmed()
                };
                var allyState = new CombatantState(baseAlly.Id, baseAlly.Name, baseAlly.Pid, baseAlly.Team, false, baseAlly.Hex, baseAlly.Elevation, baseAlly.Stats, baseAlly.Weapon, baseAlly.HitPoints, baseAlly.Experience)
                {
                    Ai = baseAlly.Ai,
                    NaturalWeapon = baseAlly.NaturalWeapon
                };
                var playerState = new CombatantState(basePlayer.Id, basePlayer.Name, basePlayer.Pid, basePlayer.Team, true, pHex, basePlayer.Elevation, basePlayer.Stats, pistol, basePlayer.HitPoints, basePlayer.Experience);
                var tacticalFight = new CombatSession(new[] { gunnerState, playerState, allyState }, nav0, new SeededCombatRandom(missSeed), gunnerState.Id, cover: MeasuredCoverProfile());
                _combat = tacticalFight;
                AttachThrownClassifier(_combat);
                CombatantState g = tacticalFight.Get(gunnerState.Id);
                Assert(tacticalFight.Preview(CombatActionProposal.Attack(g.Id, "player")).Status == CombatActionStatus.AimBlocked,
                    "#28: Staged tactical witness did not begin in AimBlocked state.");
                _bodies[g.Id].Position = CombatPoint(g, fHex);
                int gBefore = g.Hex;
                OpenCombatView("#28 QA: IA tática natural");
                CombatEvent[] aiTurn = CombatAi.TakeTurn(tacticalFight);
                ApplyCombatEvents(aiTurn);
                await WaitWhile(() => CombatAnimationBlocksInput, 4000);
                Assert(aiTurn.OfType<CombatantMoved>().Any(m => m.CombatantId == g.Id) && g.Hex != gBefore,
                    "#28: Blocked ranged AI did not reposition laterally to clear line of fire.");
                Assert(aiTurn.OfType<AttackResolved>().Any(a => a.AttackerId == g.Id),
                    "#28: Repositioned AI did not fire after unblocking shot.");
                int spent = aiTurn.OfType<CombatantMoved>().Where(m => m.CombatantId == g.Id).Sum(m => m.ActionPointsSpent)
                    + aiTurn.OfType<AttackResolved>().Where(a => a.AttackerId == g.Id).Sum(a => a.ActionPointsSpent);
                Assert(spent <= 8, $"#28: AI spent {spent} AP > MaxActionPoints 8.");
                DiscardCombat();
            }

            GD.Print("BLOCO_C_OK: 3D spear trajectory (#8), metal embed vs stone ricochet & 0%-break recovery (#27), blue half/full cover shields and crouch/wall-back/firearm-shoot clips (#21), and natural tactical AI (#28) verified.");
        }
        finally
        {
            _forceCombatAnimation = forced;
            _combatEncounters = encounters;
            _combatSeed = seed;
            _checkingNavigation = checking;
            _combatPreferences = prefBefore;
            _checkingCombatPreferences = checkCover;
            DiscardCombat();
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet(); CloseModularWindow();
            CheckpointFile.Write(CheckpointPath, baseline);
            LoadCheckpoint();
            if (fileBefore != null) File.WriteAllBytes(CheckpointPath, fileBefore);
            else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            if (coverPrefBefore != null) File.WriteAllBytes(testCoverPrefPath, coverPrefBefore);
            else if (File.Exists(testCoverPrefPath)) File.Delete(testCoverPrefPath);
            RestoreCombatPreferences();
            ApplyCombatCover();
            _hud.SetInspectionVisible(inspection);
            if (_walkMode != walking) ToggleWalkMode();
            ResetWalker();
        }
    }
}
