using System;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    /// <summary>
    /// CMP-001 in the prologue check (argarden, Smoke following): the Tough Lil Gecko attacks on sight and Smoke fights
    /// beside the dude, drawn on his combat hex. His turn is the player's: waiting leaves it (and his AP) untouched, Space
    /// ends it. After the fight he is a survivor and follows on from where he stood.
    /// </summary>
    private async Task CheckPartyFight(PreviewObject smoke, StaticBody3D dogBody)
    {
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        string dogKey = smoke.Source.Key;
        var tough = _campaign!.SpawnedCritters.FirstOrDefault(g => g.Pid == ArroyoGeckoProfile.ToughPid && !_campaign.IsDefeated(35, g.Key));
        Assert(tough != null, "argarden has no living Tough Lil Gecko for the party fight.");
        int toughHex = _campaign.EffectiveObject(35, _campaign.Current.Map.AllObjects.First(o => o.Key == tough!.Key)).Header.Tile;
        bool encounters = _combatEncounters; _combatEncounters = true;
        try
        {
            var reach = _navigation!.ReachableFrom(_walker!.CurrentHex);
            int side = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(toughHex, d)).OfType<int>()
                .Where(t => reach.Distance(t) >= 0).OrderBy(reach.Distance).First();
            RequestWalk(side);
            for (int i = 0; i < 400 && _combat == null; i++) { _walker.Advance(0.1); UpdateWalkerPosition(); CheckEncounter(); await Frames(1); }
            Assert(_combat?.Combatants.SingleOrDefault(c => c.PartyMember)?.Id == dogKey, "Smoke did not join the gecko fight beside the dude.");
            CombatantState ally = _combat!.Get(dogKey);
            int allyAp = -1, rounds = 0;
            for (int i = 0; i < 900 && _combat is { Turn.Over: false }; i++)
            {
                await Frames(1);
                if (CombatAnimationBlocksInput) continue;
                if (_combat.Active is { IsPlayer: true }) { rounds++; EndCombatTurn(); continue; }
                // Headless frames outrun the AI's turn delay: the foes' turns are played through the same entry point.
                if (_combat.Active is { PlayerControlled: false }) { RunEnemyTurn(); continue; }
                if (_combat.Active != ally) continue;
                allyAp = ally.ActionPoints;
                // A delay far past the AI's: UpdateCombat would hand any automated turn to the AI now.
                UpdateCombat(60); await Frames(4);
                Assert(_combat.Active == ally && ally.ActionPoints == allyAp, "The AI played Smoke's turn.");
                var overwatch = (Button)_hud.Modular.FindChild("HudOverwatch", true, false);
                Assert(overwatch.Disabled && overwatch.TooltipText.Contains("disparo simples"), "Smoke can arm Overwatch without a firearm.");
                Assert(VisibleObject(smoke) && dogBody.Visible
                    && dogBody.Position.DistanceTo(Point(FalloutGrid.HexCenter(ally.Hex) - _layout!.Origin, dogBody.Position.Y)) < 1e-3f,
                    $"Smoke is not drawn on his combat hex {ally.Hex}.");
                var fight = _combat;
                var undoButton = (Button)_hud.Modular.FindChild("HudUndoMove", true, false);
                CombatantState dude = fight.Get("player");
                var dudePose = (dude.Hex, dude.Rotation, dude.ActionPoints, _travel!.Location);
                int origin = ally.Hex, facing = ally.Rotation;
                Vector3 bodyOrigin = dogBody.Position;
                bool PerceivesFoe(int hex, int rot, CombatantState foe)
                {
                    if (!CritterSight.WithinPerception(hex, rot, false, ally.Perception, foe.Hex, inCombat: true, default)) return false;
                    var obstruction = fight.LineOfFire.First(hex, foe.Hex, ally, ally, applyCover: false);
                    return (obstruction == null || obstruction.Combatant == foe)
                        && fight.SightWalls?.FullyOccludesBody(hex, foe.Hex, ally.Elevation) != true;
                }
                bool NewlyPerceivesFoe(int candidateHex)
                {
                    int candidateRot = OriginalStraightPath.RotationTo(origin, candidateHex);
                    return fight.Combatants.Any(foe => foe.InFight && foe.Team != ally.Team
                        && !PerceivesFoe(origin, facing, foe)
                        && PerceivesFoe(candidateHex, candidateRot, foe));
                }
                int[] readySteps = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(origin, (facing + d) % 6)).OfType<int>()
                    .Where(hex => !fight.Movement.IsHazard(hex)
                        && fight.Preview(CombatActionProposal.Move(ally.Id, hex)) is { Status: CombatActionStatus.Ready, Path.Length: 1 })
                    .ToArray();
                int step = readySteps.FirstOrDefault(hex => !NewlyPerceivesFoe(hex));
                if (step == 0)
                {
                    if (readySteps.Length > 0 && rounds < 3) { EndCombatTurn(); continue; }
                    step = readySteps[0];
                }
                ulong waitStarted = Time.GetTicksMsec();
                while (!_hud.Modular.Hatch.AnimationComplete && Time.GetTicksMsec() - waitStarted < 5000) await Frames(1);
                Assert(undoButton.IsVisibleInTree() && undoButton.Disabled, "A new ally turn exposed an old undo.");
                for (int move = 0; move < 2; move++)
                {
                    ApplyCombatResult(fight.Execute(CombatActionProposal.Move(ally.Id, step)));
                    Assert(ally.Hex == step && ally.ActionPoints < allyAp && !undoButton.Disabled
                        && _hud.Modular.ContainsScreenPoint(undoButton.GetGlobalRect().GetCenter()),
                        $"Smoke's move did not enable the HUD action (hex={ally.Hex}/{step}, ap={ally.ActionPoints}/{allyAp}, disabled={undoButton.Disabled}, undoStatus={fight.Preview(CombatActionProposal.UndoMove(ally.Id)).Status}, blocked={UndoMoveInputBlocked}).");
                    if (move == 0)
                    {
                        using var key = new InputEventKey { Pressed = true, PhysicalKeycode = Key.Z };
                        _UnhandledInput(key);
                    }
                    else undoButton.EmitSignal(Button.SignalName.Pressed);
                    Assert(ally.Hex == origin && ally.Rotation == facing && ally.ActionPoints == allyAp && undoButton.Disabled
                        && dogBody.Position.IsEqualApprox(bodyOrigin) && _hud.Modular.LitActionPoints == Math.Min(allyAp, 10)
                        && dudePose == (dude.Hex, dude.Rotation, dude.ActionPoints, _travel.Location),
                        "Undo did not restore Smoke's combat pose and AP independently of the Escolhido.");
                }
                GD.Print("CMP001_PARTY_UNDO_OK: Smoke walked and used Z and the HUD to restore his own pose and AP.");
                EndCombatTurn();
                Assert(_combat.Active != ally || _combat.Turn.Over, "Space did not end Smoke's turn.");
                break;
            }
            Assert(allyAp >= 0, $"Smoke's turn never came ({rounds} turn(s) of the dude; fight {(_combat == null ? "closed" : $"over {_combat.Turn.Over}, active {_combat.Active?.Id}, order {string.Join(",", _combat.Turn.Order)}, busy {CombatAnimationBlocksInput}")}; "
                + $"ally {ally.HitPoints} HP in fight {ally.InFight}).");
            DebugKillHostiles();
            for (int i = 0; i < 400 && _combat != null; i++) { await Frames(1); if (!CombatAnimationBlocksInput && _combat?.Turn.Over == true) FinishCombat(); }
            SurvivingCritter? kept = _campaign.Survivors.FirstOrDefault(s => s.Key == dogKey);
            Assert(_combat == null && _campaign.Smoke == SmokeStatus.Following && kept != null && kept.Hex == ally.Hex && kept.HitPoints == ally.HitPoints,
                $"The party fight did not commit Smoke ({_campaign.Smoke}, kept {kept?.Hex}/{kept?.HitPoints}).");
            await Frames(2);
            Assert(_smokeFollow?.Key == dogKey && VisibleObject(smoke) && dogBody.Visible, "Smoke did not follow on after the fight.");
            GD.Print($"CMP001_PARTY_FIGHT_OK: Smoke fought beside the dude from hex {ally.Hex} ({ally.HitPoints}/{ally.Stats.MaxHitPoints} HP, {allyAp} AP held for the player), then followed on.");
        }
        finally { _combatEncounters = encounters; }
    }
}
