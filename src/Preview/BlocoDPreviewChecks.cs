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
    /// <summary>
    /// Backlog #19 (Bloco D) in the Temple scene: with the live world on, a fight hands its turns' time to the creatures
    /// outside it; their bodies walk the hexes they walked (not a teleport), end where the world state has them, and the
    /// fight's movement sees them there. Joiners (if any walk into sight) stand on the hex they joined from.
    /// </summary>
    private async Task CheckBlocoD()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? fileBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters, forced = _forceCombatAnimation,
            walking = _walkMode, inspection = _hud.InspectionVisible;
        ulong? seed = _combatSeed;

        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 1) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        async Task WaitWhile(Func<bool> condition, int maxMs = 8000)
        {
            ulong started = Time.GetTicksMsec();
            while (condition() && Time.GetTicksMsec() - started < (ulong)maxMs) await Frames();
        }
        Vector3 HexPoint(int hex) => Point(FalloutGrid.HexCenter(hex) - _layout!.Origin, Dimensions(PreviewKind.Critter).Y / 2);

        try
        {
            // Scripted checks keep the original frozen world; play turns the live world on (TemplePreview: LiveWorldRandom).
            Assert(_campaign.LiveWorldRandom == null, "#19: scripted checks must start with the live world off.");
            _checkingNavigation = true;
            _combatEncounters = false;
            _forceCombatAnimation = true;
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet(); CloseModularWindow();
            StartWithCharacter(PlayerCharacter.Neutral);
            _hud.SetInspectionVisible(false);
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            FinishDoorAnimations();

            int playerHex = _walker!.CurrentHex;
            PreviewObject foe = _layout.Objects
                .Where(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == _elevation && !_campaign.IsDefeated(_campaign.CurrentMap, o.Source.Key))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, playerHex)).First();

            _campaign.LiveWorldRandom = new SeededCombatRandom(19);
            _combatSeed = 19;
            StartCombat(new CombatEncounter(_campaign.Location, new[] { foe.Source.Key }, "player"));
            CombatSession fight = _combat ?? throw new InvalidDataException("#19: the fight did not open.");
            Assert(fight.WorldElapsed != null, "#19: the live world did not connect to the scene's fight.");
            int startRound = fight.Turn.Round;

            var walkedBefore = new HashSet<string>(StringComparer.Ordinal);
            (string Key, int[] Path, Vector3 Start)? witness = null;
            int seen = 0;
            for (int guard = 0; guard < 400 && witness == null && _combat == fight && fight.Turn.Round < startRound + 6; guard++)
            {
                await Frames();
                if (CombatAnimationBlocksInput) continue;
                // Bodies before the step: a witness must start its walk where it stood, not on its end hex.
                Dictionary<string, Vector3> before = _bodies.Where(p => GodotObject.IsInstanceValid(p.Value)).ToDictionary(p => p.Key, p => p.Value.Position, StringComparer.Ordinal);
                if (fight.Active is { IsPlayer: true }) ApplyCombatResult(fight.Execute(CombatActionProposal.EndTurn("player")));
                else RunEnemyTurn();
                foreach (WorldTimeElapsed elapsed in fight.Log.Skip(seen).OfType<WorldTimeElapsed>())
                {
                    Assert(!elapsed.Wandered.Any(k => fight.Combatants.Any(c => c.Id == k && !fight.Log.OfType<CombatantJoined>().Any(j => j.CombatantId == k))),
                        "#19: a fighter wandered as a bystander.");
                    foreach (var (key, path) in elapsed.Paths)
                    {
                        bool firstWalk = walkedBefore.Add(key);
                        if (witness != null || !firstWalk || path.Length < 2 || !before.TryGetValue(key, out Vector3 start)) continue;
                        if (!_bodies.TryGetValue(key, out StaticBody3D? body) || !body.IsVisibleInTree() || _campaign.IsDefeated(_campaign.CurrentMap, key)) continue;
                        witness = (key, path, start);
                    }
                }
                seen = fight.Log.Count;
            }
            Assert(witness != null, $"#19: no creature outside the fight walked 2+ hexes on this level within 6 rounds (walked: {string.Join(",", walkedBefore)}).");
            var (wKey, wPath, wStart) = witness!.Value;
            StaticBody3D wBody = _bodies[wKey];
            Vector3 end = HexPoint(wPath[^1]);
            // Not teleported: on the step's own frame the body still stands where it was.
            Assert(wBody.Position.DistanceTo(wStart) < .01f && wStart.DistanceTo(end) > .01f,
                $"#19: {wKey} jumped to its end hex instead of walking (at {wBody.Position}, start {wStart}, end {end}).");
            bool midway = false;
            await WaitWhile(() =>
            {
                midway |= wBody.Position.DistanceTo(wStart) > .05f && wBody.Position.DistanceTo(end) > .05f;
                return wBody.Position.DistanceTo(end) > .01f;
            }, (int)(wPath.Length * ScaledCombatStepSeconds * 1000) + 3000);
            Assert(midway, $"#19: {wKey} never stood between its start and end hexes: no walk was animated.");
            Assert(wBody.Position.DistanceTo(end) < .01f, $"#19: {wKey} did not finish its walk on hex {wPath[^1]} (at {wBody.Position}).");

            // The world state and the fight's navigation agree with the body.
            MapObject source = _campaign.Current.Map.ObjectLayers.SelectMany(l => l.Objects).Single(o => o.Key == wKey);
            int nowHex = _campaign.EffectiveObject(_campaign.CurrentMap, source).Header.Tile;
            // (Enemy turns may run while the check waits: the wanderer's latest walk is the one that counts.)
            int lastEnd = fight.Log.OfType<WorldTimeElapsed>().Where(e => e.Paths.ContainsKey(wKey)).Last().Paths[wKey][^1];
            Assert(nowHex == lastEnd, $"#19: {wKey} stands on {nowHex} in the world but walked to {lastEnd}.");
            if (_combat == fight && !fight.Combatants.Any(c => c.Id == wKey))
                Assert(fight.Movement.CritterAt(nowHex, fight.Get("player")) && !fight.Movement.Passable(nowHex, fight.Get("player")),
                    $"#19: the fight's movement does not see {wKey} on hex {nowHex}.");
            Assert(_layout!.Objects.Single(o => o.Source.Key == wKey).Source.Header.Tile == nowHex, "#19: the scene layout kept the wanderer's old hex.");

            // Joiners stand on the hex they joined from once their walks end.
            foreach (CombatantJoined joined in fight.Log.OfType<CombatantJoined>().Where(j => j.CombatantId != foe.Source.Key))
            {
                if (!_bodies.TryGetValue(joined.CombatantId, out StaticBody3D? jBody)) continue;
                CombatantState joiner = fight.Get(joined.CombatantId);
                if (!joiner.Alive || joiner.Hex != joined.Hex) continue;
                await WaitWhile(() => jBody.Position.DistanceTo(HexPoint(joined.Hex)) > .01f, 6000);
                Assert(jBody.Position.DistanceTo(HexPoint(joined.Hex)) < .01f, $"#19: joiner {joined.CombatantId} is not on its joining hex {joined.Hex}.");
            }
            int joins = fight.Log.OfType<CombatantJoined>().Count();

            // The initiative bar (#20) lists a joiner. The joining rule itself is proved in BlocoDTests; here a creature is
            // staged into the fight beside the player through the same entry point (CombatSession.TryJoinCombatant).
            Assert(_combat == fight, "#19: the fight ended before the initiative-bar check.");
            CombatantState dude = fight.Get("player"), model = fight.Get(foe.Source.Key);
            PreviewObject staged = _layout!.Objects.First(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == _elevation
                && !fight.Combatants.Any(c => c.Id == o.Source.Key) && !_campaign.IsDefeated(_campaign.CurrentMap, o.Source.Key) && _bodies.ContainsKey(o.Source.Key)
                // One that has not walked in this fight: a walk still playing would carry its body off the staged hex.
                && !fight.Log.OfType<WorldTimeElapsed>().Any(e => e.Paths.ContainsKey(o.Source.Key)));
            int joinHex = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(dude.Hex, d)).OfType<int>()
                .First(h => fight.Movement.Passable(h, dude) && !fight.Movement.CritterAt(h, dude));
            var newcomer = new CombatantState(staged.Source.Key, model.Name, model.Pid, model.Team, false, joinHex, model.Elevation, model.Stats, model.Weapon, model.HitPoints, model.Experience)
            { Ai = model.Ai, NaturalWeapon = model.NaturalWeapon };
            int logBefore = fight.Log.Count;
            Assert(fight.TryJoinCombatant(newcomer), "#19: the staged creature could not join the fight.");
            ApplyCombatEvents(fight.Log.Skip(logBefore).ToArray());
            await WaitWhile(() => CombatAnimationBlocksInput, 4000);
            await Frames(2);
            CombatInitiativeBar bar = _hud.InitiativeBar;
            Assert(bar.Visible && bar.PredictedNextRoundOrder.Contains(staged.Source.Key),
                $"#20/#19: the initiative bar does not list the joiner for the next round (next: {string.Join(",", bar.PredictedNextRoundOrder)}).");
            Assert(bar.FindChildren("NextRoundSlot_*", "", true, false).Count == bar.PredictedNextRoundOrder.Length,
                "#20/#19: the initiative bar's next-round row does not match its predicted order.");
            Assert(_bodies[staged.Source.Key].Position.DistanceTo(HexPoint(joinHex)) < .01f, $"#19: the joiner's body is not on its joining hex (at {_bodies[staged.Source.Key].Position}, hex {HexPoint(joinHex)}, combat point {CombatPoint(fight.Get(staged.Source.Key), joinHex)}).");
            DiscardCombat();
            GD.Print($"BLOCO_D_OK: live world during combat (#19): {wKey} walked {wPath.Length} hexes hex by hex during the fight, ended where the world and the fight's movement have it; frozen by default in scripted checks; natural joiners={joins}; staged joiner listed in the initiative bar's next round (#20).");
        }
        finally
        {
            _campaign.LiveWorldRandom = null;
            _forceCombatAnimation = forced;
            _combatEncounters = encounters;
            _combatSeed = seed;
            _checkingNavigation = checking;
            DiscardCombat();
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet(); CloseModularWindow();
            CheckpointFile.Write(CheckpointPath, baseline);
            LoadCheckpoint();
            if (fileBefore != null) File.WriteAllBytes(CheckpointPath, fileBefore);
            else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            _hud.SetInspectionVisible(inspection);
            if (_walkMode != walking) ToggleWalkMode();
            ResetWalker();
        }
    }
}
