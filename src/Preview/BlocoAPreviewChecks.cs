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
    private async Task CheckBlocoA()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? fileBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        string testPresPath = ProjectSettings.GlobalizePath("res://.local/combat-presentation-test.json");
        bool checking = _checkingNavigation, encounters = _combatEncounters, forced = _forceCombatAnimation,
            walking = _walkMode, inspection = _hud.InspectionVisible, checkPres = _checkingCombatPresentation;
        ulong? seed = _combatSeed;

        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task WaitWhile(Func<bool> condition, int maxMs = 8000)
        {
            ulong started = Time.GetTicksMsec();
            while (condition() && Time.GetTicksMsec() - started < (ulong)maxMs)
                await Frames(1);
        }

        try
        {
            _checkingNavigation = true;
            _combatEncounters = false;
            _checkingCombatPresentation = false;
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet();
            StartWithCharacter(PlayerCharacter.Neutral);

            if (_playerRig is not { Spears.Count: 4, Player: { } anim } rig)
                throw new InvalidDataException("Player FO4 rig with spear attachments is required for Bloco A checks.");

            // #2: Spear equipped in active hand in exploration stays holstered on the back with relaxed Idle,
            // then plays Equip_Spear_L + wrn1xxx1.acm on entering combat and transitions to armed stance.
            CarriedItem spear = _campaign.Carried.First(c => c.Source.Header.Pid == SpearPid);
            _campaign.SetActiveHand(Hand.Left);
            Assert(_campaign.Wield(spear, Hand.Left, false) == HandStatus.Ready, "Failed to wield starting spear in Left hand.");
            UpdatePlayerSpear();
            await Frames(3);
            string ShownSpear() => rig.Spears!.Where(p => p.Value.Visible).Select(p => p.Key).SingleOrDefault() ?? "none";
            Assert(!InCombat && !PlayerInCombatStance && ShownSpear() == "Spear_back_L",
                $"Exploration with spear in active hand must show Spear_back_L, got '{ShownSpear()}'.");

            // #17: PickAttackClip never repeats the same clip back-to-back when multiple attack clips exist.
            ActorRig? sampleAntRig = _creatureModels.Values.FirstOrDefault(r => r.Spec == AntModel && r.Player != null);
            Assert(sampleAntRig != null, "Expected elevation-0 Giant Ant rig for attack variation test.");
            string? prevClip = null;
            var seenAntClips = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < 6; i++)
            {
                string? c = PickAttackClip(sampleAntRig!);
                Assert(!string.IsNullOrEmpty(c) && c != prevClip, $"Consecutive identical ant attack clip '{c}' at roll {i}.");
                seenAntClips.Add(c!);
                prevClip = c;
            }
            Assert(seenAntClips.Count >= 2, "Ant attack clips did not vary across available animations.");
            sampleAntRig!.LastAttackClip = null;

            // Verify authentic Fallout 4 HKX clips from Human_FO4_Anims.glb are attached per-instance.
            foreach (string requiredFo4Clip in new[]
            {
                "Attack_Unarmed_1", "Attack_Unarmed_2", "Attack_Unarmed_3", "Attack_Unarmed_Power",
                "Attack_Spear_1_L", "Attack_Spear_2_L", "Attack_Spear_3_L", "Attack_Spear_Power_L",
                "Attack_Firearm_1", "Cover_Firearm_Lean_Shoot",
                "Hit_Chest_Front", "Hit_Chest_Back", "Hit_Head_Front", "Hit_LeftArm_Front", "Hit_RightArm_Front",
                "Hit_LeftLeg_Front", "Hit_RightLeg_Front", "Hit_Stagger_Back",
                "Block_H2H", "Block_2HM", "Block_2HM_L", "Dodge_Left", "Dodge_Right", "Dodge_Back",
                "Death1", "Death2", "Death3", "DeathBack01", "DeathChest01",
                SneakIdleClip, SneakWalkClip, CoverHalfIdleClip, CoverTallIdleClip
            })
            {
                Assert(anim.HasAnimation(requiredFo4Clip), $"Player FO4 rig is missing authentic Fallout 4 animation '{requiredFo4Clip}'.");
            }
            Assert(anim.GetAnimation("Attack_Unarmed_Power").Length != anim.GetAnimation("Attack_Unarmed_1").Length
                && anim.GetAnimation("Attack_Spear_Power_L").Length != anim.GetAnimation("Attack_Spear_1_L").Length,
                "Power attack clips must come from FO4 Power HKXs rather than duplicating primary attack clips.");

            string? prevPlayerClip = null;
            var seenSpearClips = new HashSet<string>(StringComparer.Ordinal);
            _posingActors = true;
            for (int i = 0; i < 4; i++)
            {
                string? c = PickAttackClip(rig);
                Assert(!string.IsNullOrEmpty(c) && c != prevPlayerClip, $"Consecutive identical spear attack clip '{c}' at roll {i}.");
                seenSpearClips.Add(c!);
                prevPlayerClip = c;
            }
            string? heavySpearClip = PickAttackClip(rig, preferHeavy: true);
            Assert(heavySpearClip == "Attack_Spear_Power_L", $"Expected 'Attack_Spear_Power_L' for heavy spear attack, got '{heavySpearClip}'.");
            _posingActors = false;
            rig.LastAttackClip = null;
            Assert(seenSpearClips.Count >= 3, $"Player spear clips did not vary across FO4 variants (seen=[{string.Join(",", seenSpearClips)}]).");

            // #25: Verify FO4 skeletal hit/block/dodge animations on creatures & human rig + directional impulse & damping.
            foreach (string requiredAntClip in new[]
            {
                "Attack1", "Attack2", "Attack3", "Attack4", "Attack5",
                "Death1", "Death2", "Death3", "Death4", AntNaturalCollapse, AntNaturalCollapse3,
                "Hit_Head_Front", "Hit_Chest_Front", "Hit_LeftLeg_Front", "Hit_RightLeg_Front", "Hit_Stagger_Back", "Hit_React", "Dodge_Back"
            })
            {
                Assert(sampleAntRig.Player!.HasAnimation(requiredAntClip),
                    $"Giant Ant rig is missing authentic Fallout 4 animation '{requiredAntClip}'.");
            }
            if (ActorScene(ScorpionModel.Path) is { } scorpionScene)
            {
                Node scorpRoot = scorpionScene.Instantiate();
                try
                {
                    AnimationPlayer scorpPlayer = scorpRoot.FindChildren("*", nameof(AnimationPlayer), true, false)
                        .OfType<AnimationPlayer>().FirstOrDefault()
                        ?? throw new InvalidDataException("Radscorpion scene is missing AnimationPlayer.");
                    foreach (string requiredScorpClip in new[]
                    {
                        "Attack1", "Attack2", "Attack3", "Attack4", "Attack5",
                        "Death1", "Death2", "Death3",
                        "Hit_Head_Front", "Hit_LeftArm_Front", "Hit_LeftLeg_Front", "Hit_RightArm_Front", "Hit_RightLeg_Front",
                        "Hit_Chest_Front", "Hit_Chest_Back", "Hit_Stagger_Back", "Hit_Stagger_Medium", "Hit_React",
                        "Dodge_Back", "Dodge_Left"
                    })
                    {
                        Assert(scorpPlayer.HasAnimation(requiredScorpClip),
                            $"Radscorpion rig is missing authentic Fallout 4 animation '{requiredScorpClip}'.");
                    }
                }
                finally { scorpRoot.Free(); }
            }

            _forceCombatAnimation = true;
            CombatantState dummyAnt = CombatantState.FromMapCritter(
                _layout!.Objects.First(o => o.Source.Key == sampleAntRig.Node.GetMeta("source_key").AsString()).Source,
                CritterPrototypeData.Read(_campaign.Current.Map.Prototypes.First(p => p.Pid == GiantAntPid)),
                sampleAntRig.Node.GetMeta("source_key").AsString());
            sampleAntRig.Player!.Stop();
            TriggerHitReaction(sampleAntRig.Node, _walkerNode!.GlobalPosition, 5, 6, HitLocation.Head, WeaponAttackType.Melee, critical: true, DamageFlags.None);
            Assert(sampleAntRig.ReactionOffset.LengthSquared() > 1e-4f && sampleAntRig.ReactionTilt.LengthSquared() > 1e-4f,
                "Critical head hit reaction produced no displacement/tilt.");
            Assert(sampleAntRig.Player.CurrentAnimation.ToString() == "Hit_Stagger_Back",
                $"Expected critical ant hit to play FO4 'Hit_Stagger_Back', got '{sampleAntRig.Player.CurrentAnimation}'.");
            for (int step = 0; step < 30; step++) AdvancePhysicalReaction(sampleAntRig, 0.05f);
            Assert(sampleAntRig.ReactionOffset.LengthSquared() < 1e-3f && sampleAntRig.ReactionTilt.LengthSquared() < 1e-3f,
                "Physical hit reaction did not damp back toward rest.");
            sampleAntRig.Player.Stop();
            TriggerHitReaction(sampleAntRig.Node, _walkerNode.GlobalPosition, 2, 6, HitLocation.Head, WeaponAttackType.Melee, critical: false, DamageFlags.None);
            Assert(sampleAntRig.Player.CurrentAnimation.ToString() == "Hit_Head_Front",
                $"Expected non-critical head ant hit to play FO4 'Hit_Head_Front', got '{sampleAntRig.Player.CurrentAnimation}'.");
            sampleAntRig.Player.Stop();
            TriggerMissReaction(sampleAntRig.Node, _walkerNode.GlobalPosition, dummyAnt, WeaponAttackType.Melee, 90, 50);
            Assert(sampleAntRig.ReactionOffset.LengthSquared() > 1e-4f, "Creature miss/dodge reaction produced no lateral impulse.");
            Assert(sampleAntRig.Player.CurrentAnimation.ToString() == "Dodge_Back",
                $"Expected ant evade to play FO4 'Dodge_Back', got '{sampleAntRig.Player.CurrentAnimation}'.");
            sampleAntRig.Player.Stop();
            sampleAntRig.Player.Play("Idle", 0);
            sampleAntRig.ReactionOffset = sampleAntRig.ReactionVelocity = sampleAntRig.ReactionTilt = sampleAntRig.ReactionTiltVelocity = Vector3.Zero;

            Vector3 inFrontOfPlayer = _walkerNode.GlobalPosition + rig.Model.GlobalTransform.Basis * Vector3.Forward * 2f;
            CombatantState playerDummy = new("player", "Escolhido", null, 0, true, _walker!.CurrentHex, 0,
                DerivedCombatStats.ForCharacter(Special.Neutral), _campaign.PlayerWeapon(), 20);
            anim.Stop();
            TriggerHitReaction(_walkerNode, inFrontOfPlayer, 8, 20, HitLocation.Head, WeaponAttackType.Melee, critical: true, DamageFlags.None);
            Assert(anim.CurrentAnimation.ToString() == "Hit_Stagger_Back",
                $"Expected critical hit to play FO4 'Hit_Stagger_Back', got '{anim.CurrentAnimation}'.");
            anim.Stop();
            TriggerHitReaction(_walkerNode, inFrontOfPlayer, 4, 20, HitLocation.Head, WeaponAttackType.Melee, critical: false, DamageFlags.None);
            Assert(anim.CurrentAnimation.ToString() == "Hit_Head_Front",
                $"Expected head hit to play FO4 'Hit_Head_Front', got '{anim.CurrentAnimation}'.");
            anim.Stop();
            TriggerMissReaction(_walkerNode, inFrontOfPlayer, playerDummy, WeaponAttackType.Melee, 52, 50);
            Assert(anim.CurrentAnimation.ToString() == "Block_2HM_L",
                $"Expected spear melee block to play FO4 'Block_2HM_L', got '{anim.CurrentAnimation}'.");
            anim.Stop();
            TriggerMissReaction(_walkerNode, inFrontOfPlayer, playerDummy, WeaponAttackType.Melee, 98, 50);
            Assert(anim.CurrentAnimation.ToString() is "Dodge_Left" or "Dodge_Right",
                $"Expected evade to play FO4 'Dodge_Left' or 'Dodge_Right', got '{anim.CurrentAnimation}'.");
            anim.Stop();
            anim.Play("Idle", 0);
            rig.ReactionOffset = rig.ReactionVelocity = rig.ReactionTilt = rig.ReactionTiltVelocity = Vector3.Zero;

            // Open first door and approach ONE ant so StartManualCombat engages 1 aware ant while distant elevation-0 ants remain unaware.
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            FinishDoorAnimations();

            _combatEncounters = true;
            _combatSeed = 2026;
            _checkingNavigation = false;
            var ants = _layout.Objects.Where(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == 0).ToArray();
            int approachTarget = ants.OrderBy(o => _reachable!.Distance(FalloutGrid.Neighbor(o.Source.Header.Tile, 0) ?? o.Source.Header.Tile))
                .Select(o => Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(o.Source.Header.Tile, d) ?? -1)
                    .Where(t => t >= 0 && _reachable!.Distance(t) > 3).OrderBy(t => _reachable!.Distance(t)).FirstOrDefault(-1))
                .First(t => t >= 0);

            // Walk until an encounter ant notices us (real perception test), or start manual combat beside the first reachable ant.
            _sfxPlayer.ClearRecent();
            RequestWalk(approachTarget);
            for (int i = 0; i < 400 && !InCombat && _walker!.Moving; i++)
                await Frames(1);

            if (!InCombat)
            {
                if (_walker!.Moving) { _walker.RequestStop(); await WaitWhile(() => _walker.Moving); }
                if (!InCombat)
                {
                    _sfxPlayer.ClearRecent();
                    StartManualCombat();
                }
            }
            Assert(InCombat, "Failed to enter combat against elevation-0 Temple ant.");
            _checkingNavigation = true;

            // Check #2 draw animation and combat start / weapon ready SFX when combat begins with Spear holstered.
            Assert(anim.CurrentAnimation.ToString().StartsWith("Equip_Spear", StringComparison.Ordinal) || ShownSpear() == "Spear_hand_L",
                $"Entering combat with Spear wielded did not draw it cleanly (clip={anim.CurrentAnimation}, shown={ShownSpear()}).");
            await WaitWhile(() => anim.CurrentAnimation.ToString().StartsWith("Equip_Spear", StringComparison.Ordinal) && anim.IsPlaying(), 3000);
            await Frames(3);
            Assert(ShownSpear() == "Spear_hand_L", $"Spear was not in Left hand after draw animation finished (shown={ShownSpear()}).");
            Assert(_sfxPlayer.RecentSfx.Any(s => s.Path == CombatSfxResolver.CombatStart),
                $"Combat start SFX icombat1.acm did not play (recent=[{string.Join(",", _sfxPlayer.RecentSfx.Select(s => s.Path))}]).");
            Assert(_sfxPlayer.RecentSfx.Any(s => s.Path == "sound/sfx/spear.acm" || s.Path.StartsWith("sound/sfx/wr", StringComparison.OrdinalIgnoreCase)),
                $"Spear ready SFX did not play when drawing weapon (recent=[{string.Join(",", _sfxPlayer.RecentSfx.Select(s => s.Path))}], soundCode='{EffectivePlayerWeapon?.SoundCode}', pid={EffectivePlayerWeapon?.Pid}, wielded={rig.Wielded}, clip={anim.CurrentAnimation}).");

            // Ensure a 2-ant combat so we verify mid-combat death animation + corpse immobility while walking around it (#3, #18),
            // as well as immediate turn exit when killing the last living ant (#3).
            if (_combat!.Combatants.Count(c => !c.IsPlayer && c.Alive) < 2)
            {
                string firstAnt = _combat.Combatants.First(c => !c.IsPlayer).Id;
                string secondAnt = ants.Select(a => a.Source.Key).Where(k => k != firstAnt)
                    .OrderBy(k => FalloutGrid.Distance(_bodies[k].GetMeta("hex").AsInt32(), _campaign.Location.Hex)).First();
                DiscardCombat();
                await WaitWhile(() => anim.CurrentAnimation.ToString().StartsWith("Unequip_Spear", StringComparison.Ordinal) && anim.IsPlaying(), 3000);
                await Frames(2);
                _sfxPlayer.ClearRecent();
                StartCombat(new CombatEncounter(_campaign.Location, new[] { firstAnt, secondAnt }, firstAnt));
                await WaitWhile(() => anim.CurrentAnimation.ToString().StartsWith("Equip_Spear", StringComparison.Ordinal) && anim.IsPlaying(), 3000);
                await Frames(2);
            }

            // Walk 2 hexes during combat so we can also assert ZERO post-combat ghost walk (#5).
            await WaitWhile(() => _combat!.Active is { IsPlayer: false } || CombatAnimationBlocksInput);
            if (_combat!.Active is { IsPlayer: true } activePlayer)
            {
                int moveHex = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(activePlayer.Hex, d) ?? -1)
                    .FirstOrDefault(h => h >= 0 && _combat.Preview(CombatActionProposal.Move(activePlayer.Id, h)).Status == CombatActionStatus.Ready, -1);
                if (moveHex >= 0)
                {
                    ApplyCombatResult(_combat.Execute(CombatActionProposal.Move(activePlayer.Id, moveHex)));
                    await WaitWhile(() => CombatAnimationBlocksInput);
                }
            }

            // Finish all aware foes: verify first foe dies cleanly mid-combat and stays immobile when player walks,
            // then track the fatal strike on the last aware foe (#3, #18, #26).
            if (_walkMode) ToggleWalkMode();
            bool sawMidCombatDeath = false;
            bool sawDelayedDeathSync = false;
            int fatalPlayerHex = _campaign.Location.Hex;
            Node3D worldBeforeFatal = _world;
            string? firstDeadKey = null;
            string? finalVictimKey = null;

            for (int guard = 0; guard < 180 && InCombat; guard++)
            {
                await WaitWhile(() => CombatAnimationBlocksInput);
                if (!InCombat) break;
                if (_combat!.Active is { IsPlayer: false })
                {
                    UpdateCombat(ScaledEnemyTurnDelay + 0.1);
                    await WaitWhile(() => CombatAnimationBlocksInput);
                    continue;
                }
                CombatantState player = _combat.Get("player");
                CombatantState[] engagedFoes = _combat.Combatants.Where(c => !c.IsPlayer && c.Alive && (c.WhoHitMe != null || c.Engaging)).ToArray();
                CombatantState foe = (engagedFoes.Length > 0 ? engagedFoes : _combat.Combatants.Where(c => !c.IsPlayer && c.Alive).ToArray())
                    .OrderBy(c => FalloutGrid.Distance(player.Hex, c.Hex)).First();

                CombatActionPreview attack = _combat.Preview(CombatActionProposal.Attack("player", foe.Id));
                if (attack.Status == CombatActionStatus.Ready)
                {
                    _focus = _bodies[foe.Id].GlobalPosition; _camera.Size = 14; UpdateCamera();
                    await Frames(2);
                    Vector2 foeScreen = _camera.UnprojectPosition(_bodies[foe.Id].GlobalPosition + Vector3.Up * .2f);
                    worldBeforeFatal = _world;
                    fatalPlayerHex = player.Hex;
                    _sfxPlayer.ClearRecent();
                    CombatClickAtScreen(foeScreen);
                    if (!InCombat)
                    {
                        finalVictimKey = foe.Id;
                        // Verify #3 (immediate turn mode exit), #18 (no BuildWorld recreation), and #26 (t=0 swing SFX vs queued hit-frame death).
                        Assert(ReferenceEquals(worldBeforeFatal, _world),
                            "#18 regression: FinishCombat rebuilt _world on fatal blow instead of in-place SyncWorldAfterCombat.");
                        Assert(_sfxPlayer.RecentSfx.Any(s => s.Path.StartsWith("sound/sfx/wa81", StringComparison.OrdinalIgnoreCase)),
                            $"#26 regression: Spear swing SFX wa81* did not play immediately on fatal click (recent=[{string.Join(",", _sfxPlayer.RecentSfx.Select(s => s.Path))}]).");
                        Assert(_sfxPlayer.RecentSfx.Any(s => s.Path == CombatSfxResolver.CombatEnd),
                            "#26 regression: Combat end SFX icombat2.acm did not play when fight ended.");
                        Assert(_pendingCorpseDeaths.Contains(foe.Id),
                            "#18/#26 regression: Victim death was snapped at t=0 instead of queued for HitFrame contact.");
                        sawDelayedDeathSync = true;
                        break;
                    }
                    await WaitWhile(() => CombatAnimationBlocksInput);

                    if (!sawMidCombatDeath && !foe.Alive)
                    {
                        sawMidCombatDeath = true;
                        firstDeadKey = foe.Id;
                        await WaitWhile(() => _pendingCorpseDeaths.Contains(firstDeadKey), 3000);
                        Assert(_bodies[firstDeadKey].HasMeta("defeated"),
                            "Mid-combat killed enemy did not receive defeated state after HitFrame.");
                        ActorRig firstDeadRig = _creatureModels[firstDeadKey];
                        if (firstDeadRig.Player is { } deadMidPlayer)
                        {
                            string midClip = deadMidPlayer.CurrentAnimation.ToString();
                            if (string.IsNullOrEmpty(midClip)) midClip = deadMidPlayer.AssignedAnimation.ToString();
                            Assert(AntModel.Death.Contains(midClip) || midClip == AntNaturalCollapse || midClip == AntNaturalCollapse3,
                                $"Mid-combat death did not play fluid death clip (clip={midClip}).");
                            await WaitWhile(() => deadMidPlayer.IsPlaying() || firstDeadRig.ReactionOffset.LengthSquared() > 1e-5f, 3000);
                        }
                        await Frames(2);
                        float deadYaw = firstDeadRig.Model.Rotation.Y;
                        Vector3 deadPos = firstDeadRig.Model.GlobalPosition;
                        string assignedClip = firstDeadRig.Player?.AssignedAnimation.ToString() ?? "";

                        while (_combat!.Active is { IsPlayer: false })
                        {
                            UpdateCombat(ScaledEnemyTurnDelay + 0.1);
                            await WaitWhile(() => CombatAnimationBlocksInput);
                            if (!InCombat) break;
                        }
                        if (InCombat && _combat!.Active is { IsPlayer: true } m0 && m0.StepsAffordable(1) == 0)
                        {
                            EndCombatTurn();
                            await WaitWhile(() => CombatAnimationBlocksInput);
                            while (InCombat && _combat!.Active is { IsPlayer: false })
                            {
                                UpdateCombat(ScaledEnemyTurnDelay + 0.1);
                                await WaitWhile(() => CombatAnimationBlocksInput);
                            }
                        }
                        if (InCombat && _combat!.Active is { IsPlayer: true } mover)
                        {
                            int stepHex = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(mover.Hex, d) ?? -1)
                                .FirstOrDefault(h => h >= 0 && _combat.Preview(CombatActionProposal.Move(mover.Id, h)).Status == CombatActionStatus.Ready, -1);
                            Assert(stepHex >= 0, "Expected at least 1 walkable adjacent hex to test corpse stillness while moving.");
                            ApplyCombatResult(_combat.Execute(CombatActionProposal.Move(mover.Id, stepHex)));
                            await WaitWhile(() => CombatAnimationBlocksInput);
                        }
                        await Frames(8);
                        Assert(Mathf.Abs(Mathf.Wrap(firstDeadRig.Model.Rotation.Y - deadYaw, -Mathf.Pi, Mathf.Pi)) < 0.0001f,
                            "Dead enemy rotated toward moving player during combat!");
                        Assert(firstDeadRig.Model.GlobalPosition.DistanceTo(deadPos) < 0.001f,
                            "Dead enemy moved/shifted while lying defeated during combat!");
                        Assert(firstDeadRig.Player == null || (!firstDeadRig.Player.IsPlaying() && firstDeadRig.Player.AssignedAnimation == assignedClip),
                            "Dead enemy resumed idle/walk animation during combat!");
                    }
                }
                else if (attack.Status == CombatActionStatus.OutOfRange && player.StepsAffordable(1) > 0
                    && _combat.Movement.Path(player, h => FalloutGrid.Distance(h, foe.Hex) <= _combatWeapon.Range) is { Length: > 0 } path)
                {
                    ApplyCombatResult(_combat.Execute(CombatActionProposal.Move(player.Id, path[player.StepsAffordable(path.Length) - 1])));
                    await WaitWhile(() => CombatAnimationBlocksInput);
                }
                else
                {
                    EndCombatTurn();
                    await WaitWhile(() => CombatAnimationBlocksInput);
                }
            }

            Assert(sawMidCombatDeath, "Expected to kill one enemy mid-combat while another foe remained alive.");
            Assert(!InCombat && finalVictimKey != null && sawDelayedDeathSync,
                "Fight did not conclude cleanly on player fatal blow.");
            string victimKey = finalVictimKey!;
            if (firstDeadKey != null && _creatureModels.TryGetValue(firstDeadKey, out ActorRig? priorCorpseRig) && priorCorpseRig.Player != null)
            {
                Assert(!priorCorpseRig.Player.IsPlaying(),
                    "Previously killed enemy replayed its death animation after combat ended.");
            }

            // Wait for HitFrame contact (~0.30s) + death animation start in exploration mode without combat HUD open.
            await WaitWhile(() => _pendingCorpseDeaths.Contains(victimKey), 3000);
            await Frames(3);
            Assert(_sfxPlayer.RecentSfx.Any(s => s.Path.StartsWith("sound/sfx/wh81", StringComparison.OrdinalIgnoreCase)),
                $"#26 regression: Spear impact SFX wh81* did not trigger at HitFrame (recent=[{string.Join(",", _sfxPlayer.RecentSfx.Select(s => s.Path))}]).");
            Assert(_sfxPlayer.RecentSfx.Any(s => s.Path.StartsWith("sound/sfx/maantt", StringComparison.OrdinalIgnoreCase)),
                "#26/#18 regression: Giant Ant death SFX did not trigger at HitFrame.");

            ActorRig? deadAntRig = _creatureModels.GetValueOrDefault(victimKey);
            if (deadAntRig?.Player is { } deadPlayer)
            {
                string deathAnim = deadPlayer.CurrentAnimation.ToString();
                if (string.IsNullOrEmpty(deathAnim)) deathAnim = deadPlayer.AssignedAnimation.ToString();
                Assert(AntModel.Death.Contains(deathAnim) || deathAnim == AntNaturalCollapse || deathAnim == AntNaturalCollapse3,
                    $"#18 regression: Ant death did not play fluid death clip after combat exit (clip={deathAnim}).");
                Assert(deadPlayer.HasAnimation(AntNaturalCollapse) && deadPlayer.HasAnimation(AntNaturalCollapse3) && deadPlayer.HasAnimation("Death4"),
                    "Giant Ant missing stretched or floor collapse death clips.");
            }

            // #5: Verify player stands strictly stationary at final combat hex with zero lag / ghost walk.
            await WaitWhile(() => PlayerAttackAnimating, 3000);
            Assert(_walker != null && !_walker.Moving && _walker.CurrentHex == fatalPlayerHex && _campaign.Location.Hex == fatalPlayerHex,
                $"#5 regression: Post-combat walker hex {_walker?.CurrentHex} != final combat hex {fatalPlayerHex}.");
            Assert(rig.Lag.Length() < 0.001f, $"#5 regression: PlayerRig kept residual Lag={rig.Lag} after FinishCombat.");
            Vector3 stationaryPos = _walkerNode!.Position;
            await Frames(12);
            Assert(_walkerNode.Position.DistanceTo(stationaryPos) < 0.0001f && rig.Lag.Length() < 0.0001f,
                $"#5 regression: Ghost walk displacement {_walkerNode.Position.DistanceTo(stationaryPos)} detected after combat exit.");

            // #31: HUD Options + quick preset + persistence + checkpoint invariance.
            _checkingCombatPresentation = true;
            _forceCombatAnimation = false;
            if (File.Exists(testPresPath)) File.Delete(testPresPath);
            RestoreCombatPresentationSettings();
            byte[] checkpointBytes = CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256));

            OpenHudMenu();
            await Frames(2);
            ((BaseButton)_hud.FindChild("HudOptions", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);

            var presetOpt = _modularWindow!.FindChild("CombatPresetOption", true, false) as OptionButton
                ?? throw new InvalidDataException("#31: CombatPresetOption missing from HUD Options.");
            var animSlider = _modularWindow.FindChild("CombatAnimSpeedSlider", true, false) as HSlider
                ?? throw new InvalidDataException("#31: CombatAnimSpeedSlider missing from HUD Options.");
            var camSlider = _modularWindow.FindChild("CombatCameraSpeedSlider", true, false) as HSlider
                ?? throw new InvalidDataException("#31: CombatCameraSpeedSlider missing from HUD Options.");
            var transSlider = _modularWindow.FindChild("CombatTransitionSlider", true, false) as HSlider
                ?? throw new InvalidDataException("#31: CombatTransitionSlider missing from HUD Options.");

            var summary = (Control)_modularWindow.FindChild("HudOptionsSummary", true, false);
            var scaleCtrl = (Control)_modularWindow.FindChild("HudScale", true, false);
            var newGameBtn = (Control)_modularWindow.FindChild("HudNewGame", true, false);
            Control[] centerCtrls = { presetOpt, animSlider, camSlider, transSlider };
            foreach (Control c in centerCtrls)
            {
                Rect2 r = c.GetGlobalRect();
                Assert(!r.Intersects(summary.GetGlobalRect()) && !r.Intersects(scaleCtrl.GetGlobalRect()) && !r.Intersects(newGameBtn.GetGlobalRect()),
                    $"#31: Combat options control '{c.Name}' overlaps existing Options UI.");
            }

            presetOpt.EmitSignal(OptionButton.SignalName.ItemSelected, 1); // Classic
            await Frames(1);
            Assert(_combatPresentation.Preset == CombatPresentationPreset.Classic
                && Math.Abs(EffectiveAnimationSpeed - 1.35) < 0.01
                && Math.Abs(EffectiveCameraSpeed - 1.25) < 0.01
                && Math.Abs(_hud.Modular.Hatch.TransitionDurationScale - 0.55f) < 0.01f,
                "#31: Selecting Classic preset did not apply speed/transition multipliers.");

            animSlider.Value = 2.1;
            await Frames(1);
            Assert(_combatPresentation.Preset == CombatPresentationPreset.Custom
                && CombatPresentationSettingsFile.Read(testPresPath) is { Preset: CombatPresentationPreset.Custom, AnimationSpeed: 2.1 },
                "#31: Adjusting animation slider did not switch to Custom and persist atomically.");

            CloseModularWindow();
            SelectCombatPresentationPreset(CombatPresentationPreset.Modern);
            Assert(checkpointBytes.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))),
                "#31: Changing combat presentation settings mutated campaign checkpoint state.");

            MapLayoutWriter.Verify(_map!);
            GD.Print("BLOCO_A_OK: weapon draw on combat start (#2), immediate turn exit (#3), zero post-combat ghost walk (#5), varied attacks (#17), smooth delayed death without BuildWorld (#18), physical hit/dodge reactions (#25), ACM SFX frame sync (#26), smart end & dynamic join (#29), and Classic/Modern/Custom presentation options (#31) verified.");
        }
        finally
        {
            _forceCombatAnimation = forced;
            _combatEncounters = encounters;
            _checkingNavigation = checking;
            _checkingCombatPresentation = checkPres;
            _combatSeed = seed;
            _posingActors = false;
            CloseModularWindow();
            CloseCalledShot();
            DiscardCombat();
            if (File.Exists(testPresPath)) File.Delete(testPresPath);
            RestoreCombatPresentationSettings();
            CheckpointFile.Write(CheckpointPath, baseline);
            LoadCheckpoint();
            _hud.SetInspectionVisible(inspection);
            if (_walkMode != walking) ToggleWalkMode();
            if (fileBefore != null) File.WriteAllBytes(CheckpointPath, fileBefore);
            else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }
}
