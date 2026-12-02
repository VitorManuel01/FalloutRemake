using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// KLA-001 slice 4: runs the Klamath conversations (Maida, Sajag, Slim, the Duntons, Torr) on their RPU INT. For every
/// speaker on every Klamath map it explores the option paths breadth-first from a fresh session (bounded by depth and
/// count) and fails on any Unsupported stop. It then checks the effects the paths reach: gdialog_barter requests, any move
/// (only Sajag's room, move_to + 8 hours), load_map(14, 13) with the Grazing entry consuming GVAR_LOAD_MAP_INDEX, and save/load after each.
/// For the RPU this also runs caught theft, combat, corpse looting, Sulik's orders and Torr's Grazing quest through WorldSession.
/// With no audited copy (Vanilla) every speaker must stay silent (NoScript).
/// </summary>
public static class KlamathTalkReport
{
    public const int MaxDepth = 7, MaxPaths = 400, MaxTalks = 2, Again = -1;

    private sealed record Speaker(string Program, int Map, string Npc, string Name, string Status, bool Funded = false, int Paths = 0, bool Exhausted = false,
        IReadOnlyDictionary<string, int>? Stops = null, int Replies = 0, int BarterRequests = 0, int SajagRoom = 0, int GrazingLoads = 0,
        int[]? FirstGrazingPath = null, IReadOnlyDictionary<int, int[]>? Experience = null);

    // Deterministic hit and damage rolls without changing actors' HP, damage rules or action points.
    internal sealed class FightDice : ICombatRandom
    {
        private bool _nextHit;
        public CombatActionResult Attack(CombatSession fight, CombatActionProposal attack) => WithHit(() => fight.Execute(attack));
        public CombatEvent[] AiTurnWithHit(CombatSession fight) => WithHit(() => CombatAi.TakeTurn(fight));

        private T WithHit<T>(Func<T> action)
        {
            _nextHit = true;
            try { return action(); }
            finally { _nextHit = false; }
        }
        public int Between(int min, int max)
        {
            if ((min, max) != (1, 100)) return max;
            if (!_nextHit) return max;
            _nextHit = false;
            return min;
        }
    }

    /// <summary>
    /// The dude's End Combat button (CE combatAttemptEnd), taken as a player would once nobody is left to strike: it works when
    /// every foe wants to stop (fleeing, disengaging, out of sight). Returns whether the fight ended.
    /// </summary>
    internal static bool EndCombatIfAllowed(CombatSession fight, CombatantState player) =>
        fight.Preview(CombatActionProposal.LeaveCombat(player.Id)).Status == CombatActionStatus.Ready
        && fight.Execute(CombatActionProposal.LeaveCombat(player.Id)).Status == CombatActionStatus.Ready;

    /// <summary>A foe past its max_dist that disengages (CE stays in the list when it also flees or engages): no longer chased.</summary>
    internal static bool Chased(CombatantState c) => !c.IsPlayer && c.InFight && !c.Disengaging;

    internal static int FightToCompletion(CombatSession fight, FightDice dice,
        Func<CombatantState, IEnumerable<CombatantState>, CombatantState?> pickTarget)
    {
        int actions = 0;
        while (!fight.Turn.Over && actions++ < 500)
        {
            var actor = fight.Active!;
            if (!actor.IsPlayer) { CombatAi.TakeTurn(fight); continue; }
            var target = pickTarget(actor, fight.Combatants.Where(Chased));
            if (target == null && EndCombatIfAllowed(fight, actor)) continue;
            if (target != null)
            {
                var attack = dice.Attack(fight, CombatActionProposal.Attack(actor.Id, target.Id));
                if (attack.Status == CombatActionStatus.Ready) continue;
                if (attack.Status is CombatActionStatus.OutOfRange or CombatActionStatus.AimBlocked
                    && fight.Movement.Path(actor, t => FalloutGrid.Distance(t, target.Hex) <= CombatSession.Range(actor)) is { Length: > 0 } path
                    && actor.StepsAffordable(path.Length) is int steps and > 0
                    && fight.Execute(CombatActionProposal.Move(actor.Id, path[steps - 1])).Status == CombatActionStatus.Ready) continue;
            }
            fight.Execute(CombatActionProposal.EndTurn(actor.Id));
        }
        return actions;
    }

    /// <summary>Option and call steps from each procedure to <paramref name="target"/> (procedure index to distance).</summary>
    internal static Dictionary<int, int> StaticDistance(IntProgram program, string target)
    {
        var edges = new Dictionary<int, HashSet<int>>();
        foreach (var procedure in program.Procedures)
        {
            var code = program.ProcedureInstructions(procedure.Index).ToArray();
            for (int k = 2; k < code.Length; k++)
            {
                int? to = code[k].Opcode == 0x8005 && code[k - 1].Opcode == 0xC001 ? code[k - 1].OperandBits
                    : code[k].Opcode is 0x8121 or 0x811F && code[k - 2].Opcode == 0xC001 ? code[k - 2].OperandBits : null;
                if (to is int t && t >= 0 && t < program.Procedures.Count)
                {
                    if (!edges.TryGetValue(t, out var from)) edges[t] = from = new HashSet<int>();
                    from.Add(procedure.Index);
                }
            }
        }
        int goal = program.Procedures.First(p => p.Name == target).Index;
        var distance = new Dictionary<int, int> { [goal] = 0 };
        var queue = new Queue<int>();
        queue.Enqueue(goal);
        while (queue.Count > 0)
        {
            int at = queue.Dequeue();
            if (!edges.TryGetValue(at, out var froms)) continue;
            foreach (int from in froms)
                if (distance.TryAdd(from, distance[at] + 1)) queue.Enqueue(from);
        }
        return distance;
    }

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        int audited = KlamathMerchants.RpuPrograms.Keys.Count(path => profile.Program(path) != null);
        if (audited is not (0 or 5)) throw new InvalidOperationException($"Only {audited} of the 5 Klamath programs are audited.");
        var speakers = new List<Speaker>();
        int saves = 0;

        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var aiPackets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);
        var partyMembers = PartyMemberCatalog.Read(data.Read("data/party.txt").Bytes);
        // Reproducible script rolls (random, do_check, roll_vs_skill): the sessions the report opens draw from one seeded
        // sequence, so the paths still meet both outcomes of a roll (Slim's barter) and every run meets the same ones.
        var rolls = new Random(20261125);
        WorldSession Seeded(WorldSession w) { w.ScriptRandom = (min, max) => rolls.Next(min, max + 1); return w; }
        WorldSession Fresh(int map) => Seeded(new(Load, PrologueWorldMap.CampaignMaps, map, runtimePrototype: prototypes.Get, aiPackets: aiPackets,
            scriptProfile: () => profile, partyMembers: partyMembers));
        // Downtown's unscripted containers that hold caps (RPU: two, 56 + 45): the dude walks next to each and takes them,
        // as a player would, so the paths that cost money (Sajag's room, his drinks) can run.
        // Walks the dude next to a tile, opening only unlocked doors (no lockpicks: their XP would mix in).
        var doorsOpened = new List<int>(); int[] fundingDoors = Array.Empty<int>();
        bool WalkNextTo(WorldSession world, int tile) => WalkTo(world, Enumerable.Range(0, 6)
            .Select(r => FalloutGrid.Neighbor(tile, r)).OfType<int>().ToArray());

        bool WalkTo(WorldSession world, int[] targets)
        {
            for (int guard = 0; guard < 20 && !targets.Contains(world.Location.Hex); guard++)
            {
                HexRoute? Best(HexNavigation nav) => targets.Select(t => nav.FindRoute(world.Location.Hex, t))
                    .Where(r => r.Status == RouteStatus.Ready).OrderBy(r => r.Tiles.Length).FirstOrDefault();
                int elevation = world.Location.Elevation;
                if (Best(world.Current.Doors.Navigation(elevation)) is { } direct) { world.Current.Travel.MoveTo(direct.Tiles[^1]); break; }
                var openable = new HexNavigation(world.Current.Map.AllObjects, elevation, o => world.Current.Doors.Get(o.Key) is DoorState door
                    ? !door.IsLocked && !door.Scripted || world.Current.Doors.TemplateDoors.TryGetValue(o.Key, out var t) && !door.IsLocked && !t.TrapArmed
                        ? new(door.Flags | DoorSession.OpenDoorMask, door.OpenFlags | 1) : new(door.Flags, door.OpenFlags)
                    : new ObjectTraversalState(o.Header.Flags, o.State.TryGetValue("openFlags", out int f) ? f : null));
                if (Best(openable) is not { } route) break;
                int index = Array.FindIndex(route.Tiles, t => world.Current.Map.AllObjects.Any(o => o.Header.Tile == t && o.Header.Elevation == elevation
                    && world.Current.Doors.Get(o.Key) is { IsOpen: false }));
                if (index <= 0) break;
                var closed = world.Current.Map.AllObjects.First(o => o.Header.Tile == route.Tiles[index] && o.Header.Elevation == elevation
                    && world.Current.Doors.Get(o.Key) is { IsOpen: false });
                world.Current.Travel.MoveTo(route.Tiles[index - 1]);
                if (world.Current.Doors.Toggle(closed.Key, world.Location.Hex, elevation, false) != DoorUseStatus.Ready) break;
                doorsOpened.Add(closed.Header.Tile);
            }
            return targets.Contains(world.Location.Hex);
        }
        ActorLocation WalkExit(WorldSession world, int destination)
        {
            int elevation = world.Location.Elevation;
            var grids = world.Current.Map.AllObjects.Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017
                && o.Header.Elevation == elevation && o.State.GetValueOrDefault("destinationMap", -1) == destination)
                .Select(o => o.Header.Tile).Distinct().ToArray();
            if (grids.Length == 0 || !WalkTo(world, grids) || world.UseExit(false) is not { Status: ExitStatus.Ready, Destination: { } arrival }
                || world.CurrentMap != destination)
                throw new InvalidOperationException($"Could not take the on-foot exit to map {destination}.");
            return arrival;
        }
        int CollectOpenCaps(WorldSession world)
        {
            int taken = 0;
            int elevation = world.Location.Elevation;
            foreach (var box in world.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 0 && o.Header.Sid == -1 && o.Header.Elevation == elevation
                && HexNavigation.Valid(o.Header.Tile) && o.Inventory.Any(e => e.Object.Header.Pid == 41)).OrderBy(o => o.Header.Tile))
            {
                if (!WalkNextTo(world, box.Header.Tile)) continue;
                foreach (var caps in box.Inventory.Where(e => e.Object.Header.Pid == 41))
                    if (world.TakeItem(box.Key, caps.Object.Key, caps.Quantity, false) == ItemTakeStatus.Ready) taken += caps.Quantity;
            }
            return taken;
        }
        int fundedCaps = 0, guidedRoom = 0;
        byte[]? fundedSave = null;
        WorldSession Funded(int map)
        {
            if (fundedSave != null)
                return Seeded(WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(fundedSave), catalog.Source.Sha256,
                    PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile));
            var world = Fresh(map);
            fundedCaps = CollectOpenCaps(world); fundingDoors = doorsOpened.ToArray();
            fundedSave = CheckpointFile.Encode(world.Capture(catalog.Source.Sha256));
            return world;
        }
        void Saved(WorldSession world, string what)
        {
            var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
            var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, checkpoint, catalog.Source.Sha256, PrologueWorldMap.Downtown,
                runtimePrototype: prototypes.Get, scriptProfile: () => profile);
            if (loaded.CurrentMap != world.CurrentMap || loaded.Location != world.Location || loaded.GameTime != world.GameTime
                || loaded.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal)
                    != world.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal))
                throw new InvalidOperationException($"Save/load changed the Klamath talk state after {what}.");
            saves++;
        }

        object GrazingQuest()
        {
            const int downtown = PrologueWorldMap.Downtown, grazing = PrologueWorldMap.Grazing;
            const int quest = 182, loadIndex = KlamathMerchants.LoadMapIndexGlobal, karma = 0, reputation = 48, deadBrahmin = 74;
            const int enabled = 4, killed = 5, numbered = 19;
            var world = Fresh(3);
            world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(10, 5, 5, 1, 4, 10, 5), new[] { CharacterTrait.HeavyHanded },
                new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Unarmed, CharacterSkill.Speech }, 25, 0));
            if (world.LoadMapFromScript(downtown).Status != ExitStatus.Ready)
                throw new InvalidOperationException("Could not stage the Grazing quest at the Downtown entrance.");
            var spear = world.Carried.Single(c => c.Source.Header.Pid == WorldSession.StartingSpearPid);
            world.SetActiveHand(Hand.Right);
            if (world.Wield(spear, Hand.Right, false) != HandStatus.Ready)
                throw new InvalidOperationException("Could not equip the Temple spear for the Grazing quest.");

            var town = world.Current.Map;
            var torr = town.AllObjects.Single(o => o.Header.Pid >> 24 == 1
                && town.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/kctorr.int"));
            if (!WalkNextTo(world, torr.Header.Tile)) throw new InvalidOperationException("No route to Torr in Downtown.");
            int Global(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
            int Map(int index) => world.ScriptVariable(IntVariableScope.Map, index, grazing);
            int beforeXp = world.Experience, beforeKarma = Global(karma), beforeRep = Global(reputation);
            long beforeTime = world.GameTime;
            var view = world.BeginScriptTalk(torr.Key, false);
            var route = new List<string>();
            for (int step = 0; step < 3 && view is { Open: true }; step++)
            {
                if (view.Stop == IntDialogueStop.AwaitingChoice && view.OptionProcedureNames.Length > 0)
                    route.Add(view.OptionProcedureNames[0]);
                view = world.ChooseScriptTalk(0);
            }
            if (!route.Contains("Node020", StringComparer.OrdinalIgnoreCase) || view?.MapLoad != ExitStatus.Ready
                || world.Location != profile.GrazingStart || Global(quest) != 1 || Global(loadIndex) != 0 || world.GameTime != beforeTime + 9000
                || Map(enabled) != 1 || Map(killed) != 0 || Map(numbered) != 7)
                throw new InvalidOperationException($"Torr's Node020 did not initialize the Grazing quest ({string.Join(", ", route)} / {view?.Stop} {view?.Problem}, "
                    + $"G182={Global(quest)}, G27={Global(loadIndex)}, M4={Map(enabled)}, M5={Map(killed)}, M19={Map(numbered)}, ticks={world.GameTime - beforeTime}).");
            var arrival = world.Location;
            var field = world.Current.Map;
            var fieldTorr = field.AllObjects.Single(o => o.Header.Pid >> 24 == 1
                && field.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/kctorr.int"));
            var onGuard = world.EffectiveObject(grazing, fieldTorr);
            if (onGuard.Header.Tile != 17701 || onGuard.Header.Rotation != 3 || (onGuard.Header.Flags & HexNavigation.Hidden) != 0)
                throw new InvalidOperationException("Torr was not placed beside the herd when his quest started.");
            var scorpions = field.AllObjects.Where(o => o.Header.Pid == WorldSession.RadscorpionPid && o.Header.Elevation == arrival.Elevation)
                .ToDictionary(o => o.Key, StringComparer.Ordinal);
            if (scorpions.Count != 7) throw new InvalidOperationException("The RPU Grazing map does not contain seven scorpions.");
            int expectedCombatXp = scorpions.Count * CritterPrototypeData.Read(prototypes.Get(WorldSession.RadscorpionPid)).Experience;

            WorldSession Reload(WorldSession source, string phase)
            {
                var bytes = CheckpointFile.Encode(source.Capture(catalog.Source.Sha256));
                var restored = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(bytes), catalog.Source.Sha256,
                    source.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                if (!bytes.SequenceEqual(CheckpointFile.Encode(restored.Capture(catalog.Source.Sha256))))
                    throw new InvalidOperationException($"The Grazing checkpoint changed during save/load after {phase}.");
                saves++;
                return restored;
            }
            world = Reload(world, "Torr's arrival");
            if (world.EffectiveObject(grazing, fieldTorr).Header.Tile != onGuard.Header.Tile)
                throw new InvalidOperationException("The Grazing arrival save changed Torr's guard position.");
            // KLA-001 slice 33: kcscorp's scorpions walk on zclrat's timers while they do not see the dude; kcscorpa's stay.
            object ScorpionWalk()
            {
                var probe = Reload(world, "a fork for the scorpions' walk");
                string Program(MapObject o) => field.ScriptBindings.Single(b => b.Sid == o.Header.Sid).Program.Path;
                var start = scorpions.Values.ToDictionary(o => o.Key, o => probe.EffectiveObject(grazing, o).Header.Tile, StringComparer.Ordinal);
                var random = new SeededCombatRandom(0x5C0);
                var walked = new HashSet<string>(StringComparer.Ordinal);
                for (int second = 0; second < 30; second++)
                {
                    var step = probe.AdvanceTime(PoisonRules.TicksPerSecond, random);
                    if (step.Died || probe.InCombat) throw new InvalidOperationException("Waiting in the Grazing hurt the dude or opened a fight.");
                    walked.UnionWith(step.Wandered.Where(scorpions.ContainsKey));
                }
                var moved = scorpions.Values.Where(o => probe.EffectiveObject(grazing, o).Header.Tile != start[o.Key]).ToArray();
                var timers = probe.WanderTimers.Keys.Where(scorpions.ContainsKey).ToArray();
                if (moved.Length == 0 || moved.Any(o => Program(o) != "scripts/kcscorp.int")
                    || timers.Any(k => Program(scorpions[k]) != "scripts/kcscorp.int")
                    || timers.Length != scorpions.Values.Count(o => Program(o) == "scripts/kcscorp.int"))
                    throw new InvalidOperationException($"The Grazing scorpions did not walk as kcscorp's timed event ({moved.Length} moved, {timers.Length} timers).");
                var reloaded = Reload(probe, "the scorpions' walk");
                if (scorpions.Values.Any(o => reloaded.EffectiveObject(grazing, o).Header.Tile != probe.EffectiveObject(grazing, o).Header.Tile))
                    throw new InvalidOperationException("Save/load moved the walking scorpions.");
                return new { Walkers = timers.Length, Moved = moved.Length, Stayed = scorpions.Count - timers.Length, Restored = true };
            }
            object scorpionWalk = ScorpionWalk();
            var abandoned = Reload(world, "isolating an exit before any kills");
            var abandonedReturn = WalkExit(abandoned, downtown);
            abandoned = Reload(abandoned, "the incomplete Grazing mission");
            if (abandoned.ScriptVariable(IntVariableScope.GameGlobal, quest) != 3 || abandoned.Experience != beforeXp
                || abandoned.ScriptVariable(IntVariableScope.GameGlobal, karma) != beforeKarma
                || abandoned.ScriptVariable(IntVariableScope.GameGlobal, reputation) != beforeRep
                || abandoned.ScriptVariable(IntVariableScope.GameGlobal, deadBrahmin) != 0
                || abandoned.ScriptVariable(IntVariableScope.Map, killed, grazing) != 0)
                throw new InvalidOperationException("Leaving Grazing before any scorpion kills did not save a failure without a reward.");

            var herdLoss = Reload(world, "isolating a brahmin death");
            var herd = field.ObjectLayers.SelectMany(l => l.Objects).Where(o => field.ScriptBindings.Any(b => b.Sid == o.Header.Sid
                && b.Program.Path == "scripts/kcbrahmn.int")).OrderBy(o => FalloutGrid.Distance(arrival.Hex, o.Header.Tile)).ToArray();
            if (herd.Length != 4) throw new InvalidOperationException("The RPU Grazing map does not contain four brahmin.");
            // A multihex brahmin blocks its six neighboring hexes in exploration. Start the fight at its footprint's edge.
            var victim = herd.FirstOrDefault(o => WalkTo(herdLoss, Enumerable.Range(0, 6)
                .Select(d => FalloutGrid.Neighbor(o.Header.Tile, d)).OfType<int>()
                .SelectMany(tile => Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(tile, d))).OfType<int>().Distinct().ToArray()));
            if (victim == null || herdLoss.FindManualEncounter(herdLoss.Location) is not { } manual)
                throw new InvalidOperationException("Could not reach a brahmin for the Grazing failure check.");
            var herdDice = new FightDice();
            var herdFight = herdLoss.BeginCombat(manual, herdLoss.PlayerWeapon(), herdDice);
            FightToCompletion(herdFight, herdDice, (actor, targets) => targets.Where(c => c.Id == victim.Key || !c.Passive && scorpions.ContainsKey(c.Id))
                .OrderBy(c => c.Id == victim.Key ? 0 : 1).ThenBy(c => FalloutGrid.Distance(actor.Hex, c.Hex)).FirstOrDefault());
            if (!herdFight.Log.OfType<CombatantDied>().Any(d => d.CombatantId == victim.Key && d.KillerId == "player")
                || herdLoss.CommitCombat(herdFight) != CombatCommitStatus.Ready)
                throw new InvalidOperationException("The player could not kill a brahmin in the Grazing fight.");
            herdLoss = Reload(herdLoss, "the brahmin death");
            if (!herdLoss.IsDefeated(grazing, victim.Key) || herdLoss.ScriptVariable(IntVariableScope.GameGlobal, deadBrahmin) != 1
                || herdLoss.ScriptVariable(IntVariableScope.GameGlobal, 76) != 1 || herdLoss.ScriptVariable(IntVariableScope.Map, 18, grazing) != 1)
                throw new InvalidOperationException("The Grazing checkpoint lost the brahmin body or its script effects.");
            int herdLossXp = herdLoss.Experience;
            WalkExit(herdLoss, downtown);
            if (herdLoss.ScriptVariable(IntVariableScope.GameGlobal, quest) != 3 || herdLoss.Experience != herdLossXp)
                throw new InvalidOperationException("The Grazing exit did not persist the failure after the brahmin death.");

            var victories = new List<object>();
            var scorpionKills = new HashSet<string>(StringComparer.Ordinal);
            const int maxEncounters = 12;
            int combatXp = 0;
            for (int guard = 0; scorpionKills.Count < scorpions.Count && guard < maxEncounters; guard++)
            {
                var encounter = world.FindEncounter(world.Location);
                if (encounter == null)
                {
                    var approach = scorpions.Values.Where(o => !world.IsDefeated(grazing, o.Key))
                        .SelectMany(o => Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(world.EffectiveObject(grazing, o).Header.Tile, d)))
                        .OfType<int>().Distinct().ToArray();
                    if (!WalkTo(world, approach)) throw new InvalidOperationException("No route to the remaining Grazing scorpions.");
                    encounter = world.FindEncounter(world.Location);
                }
                if (encounter == null || !scorpions.ContainsKey(encounter.InitiatorKey))
                    throw new InvalidOperationException("A visible Grazing scorpion did not initiate combat.");
                var dice = new FightDice();
                var fight = world.BeginCombat(encounter, world.PlayerWeapon(), dice);
                int actions = FightToCompletion(fight, dice, (actor, targets) => targets.Where(c => !c.Passive && scorpions.ContainsKey(c.Id))
                    .OrderBy(c => FalloutGrid.Distance(actor.Hex, c.Hex)).FirstOrDefault());
                var dead = fight.Log.OfType<CombatantDied>().ToArray();
                if (!fight.Turn.Over || dead.Length == 0 || dead.Any(d => d.KillerId != "player" || !scorpions.ContainsKey(d.CombatantId))
                    || world.CommitCombat(fight) != CombatCommitStatus.Ready)
                    throw new InvalidOperationException($"Grazing combat did not record clean scorpion kills ({actions} actions, {dead.Length} deaths). "
                        + string.Join(" | ", fight.Log.Where(e => e is CombatantFleeing or CombatantDied or AttackResolved).TakeLast(8)));
                foreach (var death in dead)
                    if (!scorpionKills.Add(death.CombatantId) || !world.IsDefeated(grazing, death.CombatantId))
                        throw new InvalidOperationException("A Grazing scorpion death was duplicated or did not become a corpse in the world.");
                combatXp += dead.Sum(d => d.Experience);
                victories.Add(new { encounter.InitiatorKey, Actions = actions, Defeated = dead.Select(d => d.CombatantId).ToArray(), Kills = scorpionKills.Count });
                if (Map(killed) != scorpionKills.Count || Map(numbered) != 7 || Global(quest) != 1 || Global(deadBrahmin) != 0)
                    throw new InvalidOperationException($"Grazing counter diverged after combat ({scorpionKills.Count} kills, M5={Map(killed)}, M19={Map(numbered)}, "
                        + $"G182={Global(quest)}, G74={Global(deadBrahmin)}).");
                if (victories.Count == 1) world = Reload(world, "the first scorpion fight");
            }
            if (scorpionKills.Count != scorpions.Count || combatXp != expectedCombatXp || world.Experience != beforeXp + combatXp
                || world.Defeated.Count(d => d.Map == grazing) != scorpions.Count)
                throw new InvalidOperationException("The Grazing fight ledger does not account for exactly seven scorpion kills and combat XP.");

            world = Reload(world, "clearing the Grazing field before leaving");
            // KLA-001 slice 33: destroy_p_proc put a Small Scorpion Tail (PID 591, the radscorpion PID) in every corpse.
            const int tailPid = 591;
            ContainerItem[] Tails(string key) => world.ContainerContents(key).Where(i => i.Source.Header.Pid == tailPid && i.Quantity > 0).ToArray();
            if (scorpions.Keys.Any(k => Tails(k) is not [{ Quantity: 1 }]))
                throw new InvalidOperationException("A Grazing scorpion corpse did not hold its tail after save/load.");
            string firstBody = scorpions.Keys.OrderBy(k => k, StringComparer.Ordinal).First();
            var tail = Tails(firstBody).Single();
            if (!WalkNextTo(world, world.Defeated.Single(d => d.Map == grazing && d.Key == firstBody).Hex)
                || world.TakeItem(firstBody, tail.Source.Key, 1, false) != ItemTakeStatus.Ready)
                throw new InvalidOperationException("The scorpion tail could not be taken from its corpse.");
            world = Reload(world, "a scorpion tail taken from its corpse");
            if (world.Carried.Count(c => c.Source.Header.Pid == tailPid) != 1 || Tails(firstBody).Length != 0
                || scorpions.Keys.Where(k => k != firstBody).Any(k => Tails(k).Length != 1))
                throw new InvalidOperationException("Save/load duplicated or lost the scorpion tails.");
            var tails = new { Pid = tailPid, Corpses = scorpions.Count, Taken = firstBody, Restored = true };
            var returnToTown = WalkExit(world, downtown);
            void Completed()
            {
                if (Global(quest) != 2 || Global(deadBrahmin) != 0 || Global(karma) != beforeKarma + 50
                    || Global(reputation) != beforeRep + 3 || Global(41) != 1 || Map(killed) != 7 || Map(numbered) != 7
                    || world.Experience != beforeXp + combatXp + 250 || world.Defeated.Count(d => d.Map == grazing) != scorpions.Count)
                    throw new InvalidOperationException($"Leaving the Grazing field did not award the scripted outcome exactly once "
                        + $"(G182={Global(quest)}, karma={Global(karma)}, reputation={Global(reputation)}, quest XP={world.Experience - beforeXp - combatXp}).");
            }
            Completed();
            world = Reload(world, "returning to Downtown with the quest completed");
            Completed();
            // Replaying the exit with a deliberately staged second map arrival tests the map script's one-shot guard.
            if (world.LoadMapFromScript(grazing, arrival).Status != ExitStatus.Ready)
                throw new InvalidOperationException("Could not stage the repeated-exit check after completing the Grazing quest.");
            WalkExit(world, downtown);
            Completed();
            return new { Status = "TORR_GRAZING_OK", Dialogue = route, Arrival = arrival, TorrAt = onGuard.Header.Tile, TorrRotation = onGuard.Header.Rotation, EntryTicks = 9000,
                Victories = victories, Kills = scorpionKills.Count, ScorpionWalk = scorpionWalk, Tails = tails, BrahminLost = Global(deadBrahmin), CombatExperience = combatXp, QuestExperience = 250,
                Karma = Global(karma), Reputation = Global(reputation), Outcome = Global(quest), Return = returnToTown, Restored = true, RepeatedExitRewarded = false,
                EarlyExit = new { Return = abandonedReturn, Outcome = 3, QuestExperience = 0, Restored = true },
                BrahminKilledByPlayer = new { Body = victim.Key, Outcome = 3, QuestExperience = 0, Restored = true } };
        }

        object? grazingQuest = audited == 5 ? GrazingQuest() : null;

        object DuntonRustling()
        {
            const int downtown = PrologueWorldMap.Downtown, grazing = PrologueWorldMap.Grazing;
            const int rustling = 179, quest = 102, paid = 181, herd = 77, suspicion = 76, guardQuest = 182;
            const int caps = 41, dryMeat = 284, karma = 0, reputation = 48, torrPresent = 4;
            var world = Fresh(3);
            world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(10, 5, 5, 1, 4, 10, 5), new[] { CharacterTrait.HeavyHanded },
                new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Unarmed, CharacterSkill.Speech }, 25, 0));
            if (world.LoadMapFromScript(downtown).Status != ExitStatus.Ready)
                throw new InvalidOperationException("Could not stage the rustling report at the Downtown entrance.");
            var spear = world.Carried.Single(c => c.Source.Header.Pid == WorldSession.StartingSpearPid);
            world.SetActiveHand(Hand.Right);
            if (world.Wield(spear, Hand.Right, false) != HandStatus.Ready)
                throw new InvalidOperationException("Could not equip the Temple spear for the rustling route.");

            MapObject[] Actors(WorldSession w, string program) => w.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 1
                && w.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == program))
                .OrderBy(o => o.Header.Tile).ToArray();
            int Global(WorldSession w, int index) => w.ScriptVariable(IntVariableScope.GameGlobal, index);
            int Map(WorldSession w, int index) => w.ScriptVariable(IntVariableScope.Map, index, grazing);
            int Count(WorldSession w, int pid) => w.Carried.Where(i => i.Source.Header.Pid == pid).Sum(i => i.Quantity);
            ScriptTalkView Begin(WorldSession w, MapObject npc)
            {
                var actor = w.EffectiveObject(w.CurrentMap, npc);
                if ((actor.Header.Flags & HexNavigation.Hidden) != 0 || !WalkNextTo(w, actor.Header.Tile))
                    throw new InvalidOperationException($"Could not reach the rustling speaker at hex {actor.Header.Tile}.");
                return w.BeginScriptTalk(npc.Key, false)
                    ?? throw new InvalidOperationException($"Could not begin the rustling conversation: {w.CanBeginScriptTalk(npc.Key, false)}.");
            }
            ScriptTalkView Choose(WorldSession w, ScriptTalkView view, string node)
            {
                int choice = Array.IndexOf(view.OptionProcedureNames, node);
                if (!view.Open || choice < 0)
                    throw new InvalidOperationException($"Rustling did not offer {node}: {view.Stop} {view.Problem}; choices {string.Join(", ", view.OptionProcedureNames)}.");
                return w.ChooseScriptTalk(choice) ?? throw new InvalidOperationException($"Rustling conversation vanished after {node}.");
            }
            ScriptTalkView Close(WorldSession w, ScriptTalkView view)
            {
                for (int messages = 0; view.Stop == IntDialogueStop.AwaitingMessage && messages < 10; messages++)
                    view = w.ChooseScriptTalk(0) ?? throw new InvalidOperationException("Rustling dialogue vanished after its message.");
                if (view.Stop == IntDialogueStop.AwaitingChoice) view = Choose(w, view, "Node999");
                if (view.Stop != IntDialogueStop.Halted)
                    throw new InvalidOperationException($"Rustling dialogue did not finish: {view.Stop} {view.Problem}.");
                return view;
            }
            WorldSession Reload(WorldSession w, string stage)
            {
                var bytes = CheckpointFile.Encode(w.Capture(catalog.Source.Sha256));
                var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(bytes), catalog.Source.Sha256,
                    w.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                if (!bytes.SequenceEqual(CheckpointFile.Encode(loaded.Capture(catalog.Source.Sha256))))
                    throw new InvalidOperationException($"The rustling checkpoint changed after {stage}.");
                saves++;
                return loaded;
            }

            const string duntons = "scripts/kcdunton.int";
            var buck = Actors(world, duntons).First();
            int beforeXp = world.Experience, beforeKarma = Global(world, karma), beforeRep = Global(world, reputation);
            int beforeCaps = Count(world, caps), beforeMeat = Count(world, dryMeat);
            long beforeTime = world.GameTime;
            var talk = Begin(world, buck);
            string[] accept = { "Node003", "Node006", "Node010", "Node975" };
            foreach (string node in accept) talk = Choose(world, talk, node);
            if (talk is not { Stop: IntDialogueStop.Halted, MapLoad: ExitStatus.Ready } || world.Location != profile.GrazingStart
                || world.GameTime != beforeTime + 9000 || Global(world, rustling) != 1 || Global(world, quest) != 1
                || Global(world, KlamathMerchants.LoadMapIndexGlobal) != 0 || Global(world, guardQuest) != 0
                || Map(world, torrPresent) != 1 || world.Experience != beforeXp)
                throw new InvalidOperationException($"Dunton's Node975 did not begin the rustling job and load Grazing: {talk.Stop} {talk.Problem}.");
            var atGrazing = world.Location;
            world = Reload(world, "Dunton's arrival");

            var abandoned = Reload(world, "isolating a rustling attempt left incomplete");
            var failedArrival = WalkExit(abandoned, downtown);
            if (Global(abandoned, quest) != 3 || Global(abandoned, suspicion) != 1 || Global(abandoned, paid) != 0
                || abandoned.Experience != beforeXp || Count(abandoned, caps) != beforeCaps || Count(abandoned, dryMeat) != beforeMeat)
                throw new InvalidOperationException("Leaving the initial rustling job did not fail without a payout.");
            abandoned = Reload(abandoned, "abandoning the rustling job");

            int combatXp = 0;
            if (world.FindEncounter(world.Location) is { } encounter)
            {
                var dice = new FightDice();
                var fight = world.BeginCombat(encounter, world.PlayerWeapon(), dice);
                int actions = FightToCompletion(fight, dice, (actor, targets) => targets.Where(c => !c.Passive && c.Pid == WorldSession.RadscorpionPid)
                    .OrderBy(c => FalloutGrid.Distance(actor.Hex, c.Hex)).FirstOrDefault());
                var deaths = fight.Log.OfType<CombatantDied>().ToArray();
                if (!fight.Turn.Over || deaths.Length == 0 || deaths.Any(d => d.KillerId != "player"
                    || fight.Combatants.Single(c => c.Id == d.CombatantId).Pid != WorldSession.RadscorpionPid)
                    || world.CommitCombat(fight) != CombatCommitStatus.Ready)
                    throw new InvalidOperationException($"The opening rustling encounter did not end in ordinary scorpion kills ({actions} actions).");
                combatXp = deaths.Sum(d => d.Experience);
            }

            var torr = Actors(world, "scripts/kctorr.int").Single();
            talk = Choose(world, Begin(world, torr), "Node018");
            if (talk is not { Stop: IntDialogueStop.AwaitingMessage, ReplyMessage: 300 })
                throw new InvalidOperationException($"Torr did not acknowledge the warning in Node018: {talk.Stop} {talk.Problem}.");
            Close(world, talk);
            if (Global(world, quest) != 2 || Global(world, herd) != 1 || Global(world, 184) != 1 || Global(world, 71) != 1
                || Global(world, guardQuest) != 3 || Global(world, suspicion) != 0 || Global(world, karma) != beforeKarma - 10
                || Global(world, reputation) != beforeRep - 8 || Global(world, paid) != 0 || world.Experience != beforeXp + combatXp)
                throw new InvalidOperationException("Torr's Node930 did not resolve the rustling bluff without a payout.");

            const int stepTicks = 10;
            int startingGuardTile = world.EffectiveObject(grazing, torr).Header.Tile;
            world = Reload(world, "the pending first rustling timer");
            world.AdvanceTime(stepTicks - 1);
            if (Map(world, torrPresent) != 1 || world.TakeCritterRuns().Any(r => r.Key == torr.Key))
                throw new InvalidOperationException("Torr's first timer fired before ten ticks.");
            world.AdvanceTime(1);
            var flight = world.TakeCritterRuns().SingleOrDefault(r => r.Key == torr.Key);
            if (flight is not { Running: true } || flight.From != startingGuardTile || flight.Steps.Length == 0
                || Map(world, torrPresent) != 1 || (world.EffectiveObject(grazing, torr).Header.Flags & HexNavigation.Hidden) != 0)
                throw new InvalidOperationException("Torr did not run on the first timed event or hid before the second.");
            world = Reload(world, "between Torr's first and second rustling timers");
            world.AdvanceTime(stepTicks - 1);
            if (Map(world, torrPresent) != 1 || (world.EffectiveObject(grazing, torr).Header.Flags & HexNavigation.Hidden) != 0)
                throw new InvalidOperationException("Torr's second timer fired before twenty ticks.");
            world.AdvanceTime(1);
            if (Map(world, torrPresent) != 0 || (world.EffectiveObject(grazing, torr).Header.Flags & HexNavigation.Hidden) == 0)
                throw new InvalidOperationException("Torr did not leave the Grazing field before the player's return to Downtown.");
            var fieldHerd = Actors(world, "scripts/kcbrahmn.int");
            if (fieldHerd.Length != 4 || fieldHerd.Any(o => world.IsDefeated(grazing, o.Key)) || Global(world, 74) != 0)
                throw new InvalidOperationException("The successfully rustled herd was counted as dead.");
            world = Reload(world, "Torr leaving before the return");

            // KLA-001 slice 25: the brothers who saw Torr diverted stay for this visit (kcdunton decides at map_enter);
            // their talk (var 10 = 3 on map 14) reaches Node008 with GVAR 77 = 1 and pays the cut in the Grazing
            // (Node985 → Node009). Back in Downtown neither brother pays again, and kladwtwn still fills the pen.
            object fieldCut;
            {
                var field = Reload(world, "isolating the cut paid in the Grazing");
                var brothers = Actors(field, duntons);
                if (brothers.Length == 0 || brothers.Any(o => (field.EffectiveObject(grazing, o).Header.Flags & HexNavigation.Hidden) != 0))
                    throw new InvalidOperationException("The Duntons left the Grazing as soon as Torr was diverted.");
                Close(field, Choose(field, Begin(field, brothers[0]), "Node985"));
                if (Global(field, paid) != 1 || Global(field, guardQuest) != 3 || Global(field, herd) != 1 || Count(field, caps) != beforeCaps + 50
                    || Count(field, dryMeat) != beforeMeat + 5 || field.Experience != beforeXp + combatXp + 150 || Global(field, karma) != beforeKarma - 70)
                    throw new InvalidOperationException($"The Duntons did not pay the cut in the Grazing: G181={Global(field, paid)}, caps={Count(field, caps) - beforeCaps}.");
                field = Reload(field, "the cut paid in the Grazing");
                var back = WalkExit(field, downtown);
                foreach (var npc in Actors(field, duntons))
                {
                    var again = Begin(field, npc);
                    if (again.OptionProcedureNames.Contains("Node985")) throw new InvalidOperationException("A Downtown Dunton paid again after the Grazing cut.");
                    Close(field, again);
                }
                int pen = field.SpawnedCritters.Count(c => c.Map == downtown && c.Pid == KlamathGrazing.RustledBrahminPid);
                if (Count(field, caps) != beforeCaps + 50 || field.Experience != beforeXp + combatXp + 150 || Global(field, herd) != 2 || pen != 4)
                    throw new InvalidOperationException("Downtown after the Grazing cut changed the payout or left the pen empty.");
                field = Reload(field, "Downtown after the Grazing cut");
                fieldCut = new { Speaker = brothers[0].Key, Payout = "Node008 → Node985 → Node009", Caps = 50, DryMeat = 5, Experience = 150,
                    Return = back, PenBrahmin = pen, RepeatedPayout = false, Restored = true };
            }

            var returned = WalkExit(world, downtown);
            if (Global(world, quest) != 2 || Global(world, herd) != 2 || Global(world, suspicion) != 0 || Global(world, paid) != 0
                || world.Experience != beforeXp + combatXp
                || fieldHerd.Any(o => (world.EffectiveObject(grazing, o).Header.Flags & HexNavigation.Hidden) == 0))
                throw new InvalidOperationException("Downtown map entry did not acknowledge the stolen herd without awarding the payout.");
            world = Reload(world, "the stolen herd returned to Downtown");
            // KLA-001 slice 25: kladwtwn @9738 created 4 - GVAR 74 brahmin in the pen; the save kept them as created critters.
            var penHerd = world.SpawnedCritters.Where(c => c.Map == downtown).ToArray();
            if (penHerd.Length != KlamathGrazing.HerdSize || penHerd.Any(c => c.Pid != KlamathGrazing.RustledBrahminPid || !c.Unscripted)
                || penHerd.Any(c => world.Current.Map.AllObjects.All(o => o.Key != c.Key)))
                throw new InvalidOperationException($"Downtown's pen holds {penHerd.Length} rustled brahmin instead of {KlamathGrazing.HerdSize}.");
            var localDuntons = Actors(world, duntons);
            Close(world, Choose(world, Begin(world, localDuntons[0]), "Node985"));

            void Paid()
            {
                if (Global(world, paid) != 1 || Global(world, quest) != 2 || Global(world, herd) != 2 || Global(world, suspicion) != 0
                    || Count(world, caps) != beforeCaps + 50 || Count(world, dryMeat) != beforeMeat + 5
                    || world.Experience != beforeXp + combatXp + 150 || Global(world, karma) != beforeKarma - 70 || Global(world, reputation) != beforeRep - 8)
                    throw new InvalidOperationException($"Dunton's payout did not settle once: G181={Global(world, paid)}, caps={Count(world, caps)}, "
                        + $"meat={Count(world, dryMeat)}, XP={world.Experience - beforeXp - combatXp}, karma={Global(world, karma)}.");
            }
            Paid();
            world = Reload(world, "collecting Dunton's payment");
            foreach (var npc in localDuntons)
            {
                talk = Begin(world, npc);
                if (talk.OptionProcedureNames.Contains("Node985"))
                    throw new InvalidOperationException("A Dunton offered payment again after GVAR 181 was set.");
                Close(world, talk);
                Paid();
            }
            world = Reload(world, "reopening both Duntons after their payment");
            Paid();
            return new { Status = "DUNTON_RUSTLING_OK", Accept = accept, Arrival = atGrazing, Bluff = "Node018", Completion = "Node930",
                Payout = "Node985 → Node009", PaidCaps = 50, DryMeat = 5, QuestExperience = 150, CombatExperience = combatXp,
                Outcome = Global(world, quest), Karma = Global(world, karma), Reputation = Global(world, reputation), Return = returned,
                BrahminRustled = fieldHerd.Length, PenBrahmin = penHerd.Select(c => new { c.Key, c.Tile }).ToArray(), FieldCut = fieldCut,
                Timers = new { RunAtTicks = stepTicks, HiddenAtTicks = 2 * stepTicks, FlightFrom = flight.From, FlightTo = flight.Tiles()[^1], Restored = true },
                EarlyExit = new { Return = failedArrival, Outcome = Global(abandoned, quest), Paid = Global(abandoned, paid), Restored = true },
                Restored = true, RepeatedPayout = false };
        }

        object? duntonRustling = audited == 5 ? DuntonRustling() : null;

        object SulikRecruitment()
        {
            const int downtown = PrologueWorldMap.Downtown, caves = PrologueWorldMap.RatCaves;
            const int capsPid = 41, price = 350, released = 235, metSulik = 716, townReputation = 48;
            const string maidaProgram = "scripts/kcmaida.int", sulikProgram = "scripts/kcsulik.int";
            var map = Load(downtown);
            MapObject Npc(string program) => map.AllObjects.Single(o => o.Header.Pid >> 24 == 1
                && map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == program));
            var maida = Npc(maidaProgram);
            var sulik = Npc(sulikProgram);
            int Caps(WorldSession w) => w.Carried.Where(c => c.Source.Header.Pid == capsPid).Sum(c => c.Quantity);
            int Global(WorldSession w, int index) => w.ScriptVariable(IntVariableScope.GameGlobal, index);
            int Local(WorldSession w, MapObject npc, int index) => w.ScriptVariable(IntVariableScope.ScriptLocal, index, downtown, npc.Header.Sid);

            ScriptTalkView Begin(WorldSession w, MapObject npc)
            {
                if (!WalkNextTo(w, w.EffectiveObject(w.CurrentMap, npc).Header.Tile))
                    throw new InvalidOperationException($"No route to {profile.CritterName(map, npc)}.");
                return w.BeginScriptTalk(npc.Key, false)
                    ?? throw new InvalidOperationException($"Could not talk to {profile.CritterName(map, npc)}: {w.CanBeginScriptTalk(npc.Key, false)}.");
            }
            ScriptTalkView Acknowledge(WorldSession w, ScriptTalkView view)
            {
                for (int step = 0; view.Stop == IntDialogueStop.AwaitingMessage && step < 12; step++)
                    view = w.ChooseScriptTalk(0) ?? throw new InvalidOperationException("Missing continuation after dialogue message.");
                return view;
            }
            bool Pick(WorldSession w, ref ScriptTalkView view, params string[] choices)
            {
                view = Acknowledge(w, view);
                if (view.Stop != IntDialogueStop.AwaitingChoice) return false;
                int index = Array.FindIndex(view.OptionProcedureNames, n => choices.Contains(n, StringComparer.OrdinalIgnoreCase));
                if (index < 0) return false;
                view = w.ChooseScriptTalk(index) ?? throw new InvalidOperationException($"No response to {choices[0]}.");
                return true;
            }
            void Finish(WorldSession w, ScriptTalkView view, string program)
            {
                var code = profile.Program(program)!;
                var distance = StaticDistance(code, "Node999");
                var picked = new Dictionary<int, int>();
                for (int step = 0; view.Open && step < 24; step++)
                {
                    int choice = view.Stop == IntDialogueStop.AwaitingChoice && view.OptionProcedures.Length != 0
                        ? Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => picked.GetValueOrDefault(view.OptionProcedures[i]))
                            .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First() : 0;
                    if (view.Stop == IntDialogueStop.AwaitingChoice && choice < view.OptionProcedures.Length)
                    {
                        int proc = view.OptionProcedures[choice];
                        picked[proc] = picked.GetValueOrDefault(proc) + 1;
                    }
                    view = w.ChooseScriptTalk(choice) ?? throw new InvalidOperationException($"{program}: no continuation after choice {choice}.");
                }
                if (view.Stop != IntDialogueStop.Halted)
                    throw new InvalidOperationException($"{program}: dialogue did not finish ({view.Stop}, {view.Problem}).");
            }
            string[] Pay(WorldSession w, bool requireOffer)
            {
                var view = Begin(w, maida);
                var path = new List<string>();
                foreach (var choice in new[] { "Node005", "Node013", "Node014", "Node015", "Node016", "Node017", "Node018", "Node945|Node955", "barter_for_sulik" })
                {
                    var offered = choice.Split('|');
                    if (!Pick(w, ref view, offered))
                    {
                        if (requireOffer) throw new InvalidOperationException($"Maida did not offer {choice} after {string.Join(" → ", path)}: {string.Join(", ", view.OptionProcedureNames)}.");
                        break;
                    }
                    path.Add(choice);
                }
                Finish(w, view, maidaProgram);
                return path.ToArray();
            }
            WorldSession Reload(WorldSession w, string stage)
            {
                var bytes = CheckpointFile.Encode(w.Capture(catalog.Source.Sha256));
                var restored = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(bytes), catalog.Source.Sha256,
                    w.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile, partyMembers: partyMembers);
                if (!CheckpointFile.Encode(restored.Capture(catalog.Source.Sha256)).SequenceEqual(bytes))
                    throw new InvalidOperationException($"Sulik recruitment: checkpoint changed after {stage}.");
                saves++;
                return restored;
            }

            var poor = Funded(downtown);
            int poorCaps = Caps(poor), poorExperience = poor.Experience, poorRep = Global(poor, townReputation);
            Pay(poor, requireOffer: true);
            if (Caps(poor) != poorCaps || poor.Experience != poorExperience || Global(poor, released) != 0
                || Global(poor, townReputation) != poorRep || Local(poor, maida, 11) != 0 || poor.PartyMembers().Any(o => o.Key == sulik.Key))
                throw new InvalidOperationException("Maida's insufficient-funds response changed cash, XP, reputation or recruitment.");

            // Authentic caps sources. This isolated scenario stages cross-map arrivals, including the Rat Caves ladder
            // destination from level 1, then takes the native chest items and uses the Elder's actual Node015 grant.
            var world = Fresh(3);
            ArroyoHostilityReport.Travel(world, 126);
            ArroyoHostilityReport.Travel(world, 4);
            var elder = ArroyoElderSource.Match(world.Current.Map) ?? throw new InvalidOperationException("The RPU Elder was not found.");
            var elderTalk = world.BeginScriptTalk(elder.Key, false);
            foreach (int choice in new[] { 1, 2, 0 })
            {
                if (elderTalk is not { Open: true }) throw new InvalidOperationException("The Elder's reward dialogue stopped early.");
                elderTalk = world.ChooseScriptTalk(choice);
            }
            int elderCaps = Caps(world);
            var ladder = Load(caves).AllObjects.Single(o => o.Header.Tile == 14918 && o.State.ContainsKey("destinationBuiltTile"));
            int built = ladder.State["destinationBuiltTile"];
            var caveArrival = new ActorLocation(caves, (built >> 29) & 7, built & 0x3FFFFFF, 0);
            if (elderCaps != 152 || world.LoadMapFromScript(caves, caveArrival).Status != ExitStatus.Ready)
                throw new InvalidOperationException("Could not collect the Elder's 152 caps or enter the Rat Caves funding fixture.");
            int caveCaps = CollectOpenCaps(world);
            if (caveCaps != 109 || world.LoadMapFromScript(downtown).Status != ExitStatus.Ready)
                throw new InvalidOperationException($"Expected 109 native Rat Caves caps before entering Downtown, got {caveCaps}.");
            int downtownCaps = CollectOpenCaps(world), beforeCaps = Caps(world), beforeXp = world.Experience, beforeRep = Global(world, townReputation);
            if (downtownCaps != 101 || beforeCaps != elderCaps + caveCaps + downtownCaps || beforeCaps <= price)
                throw new InvalidOperationException($"Real map funding yielded {beforeCaps} caps, including {downtownCaps} from Downtown.");

            string[] payment = Pay(world, requireOffer: true);
            void Paid(WorldSession w, int? expectedReputation = null)
            {
                if (Caps(w) != beforeCaps - price || w.Experience != beforeXp + 500 || Global(w, released) != 1
                    || Global(w, townReputation) != (expectedReputation ?? beforeRep + 10) || Local(w, maida, 11) != 1)
                    throw new InvalidOperationException($"Sulik payment diverged: {Caps(w)} caps, {w.Experience - beforeXp} XP, GVAR 235={Global(w, released)}, "
                        + $"GVAR 48={Global(w, townReputation)}, Maida LVAR 11={Local(w, maida, 11)}.");
            }
            Paid(world);
            if (world.PartyMembers().Any(m => m.Key == sulik.Key) || Global(world, metSulik) != 0)
                throw new InvalidOperationException("Maida's payment recruited Sulik before speaking to him.");
            world = Reload(world, "payment before recruitment");
            string[] repeat = Pay(world, requireOffer: false);
            Paid(world);

            var recruitment = Begin(world, sulik);
            string[] join = { "Node044", "Node052", "Node053", "Node800" };
            foreach (string op in join)
                if (!Pick(world, ref recruitment, op))
                    throw new InvalidOperationException($"Sulik did not offer {op}: {recruitment.Stop} {recruitment.Problem} or {string.Join(", ", recruitment.OptionProcedureNames)}.");
            Finish(world, recruitment, sulikProgram);
            Paid(world);
            void Recruited(WorldSession w)
            {
                if (w.PartyMembers().Count(o => o.Key == sulik.Key) != 1 || w.CompanionEquipmentMembers().Count(o => o.Key == sulik.Key) != 1
                    || Global(w, metSulik) != 1 || Local(w, sulik, 11) != 0 || Local(w, sulik, 12) != 6 || Local(w, sulik, 13) != 43
                    || !w.CompanionItems(sulik.Key).Where(i => i.OwnerKey == sulik.Key).Select(i => (i.Source.Header.Pid, i.Quantity))
                        .OrderBy(i => i.Pid).SequenceEqual(new[] { (6, 1), (74, 1) }))
                    throw new InvalidOperationException("Sulik's Node800 did not enroll one companion with the verified state and native gear.");
            }
            Recruited(world);

            var item = world.Carried.Single(c => c.Source.Header.Pid == WorldSession.StartingSpearPid);
            bool Matches(CarriedItem c) => c.Map == item.Map && c.OwnerKey == item.OwnerKey && c.Source.Key == item.Source.Key;
            if (world.GiveCompanionItem(sulik.Key, item, 1) != ItemTakeStatus.Ready || world.Carried.Any(Matches)
                || world.CompanionItems(sulik.Key).Where(Matches).Sum(c => c.Quantity) != 1)
                throw new InvalidOperationException("Giving Sulik the starting spear did not move one original unit into his bag.");
            world = Reload(world, "bag transfer");
            Recruited(world);
            Paid(world);
            if (world.Carried.Any(Matches)) throw new InvalidOperationException("Reload left a duplicate spear with the player.");

            // Equip the original sledgehammer and carry the player's spear in Sulik's separate bag through both exits.
            var club = world.CompanionItems(sulik.Key).Single(i => i.OwnerKey == sulik.Key && i.Source.Header.Pid == 6);
            if (world.EquipCompanionWeapon(sulik.Key, club) != HandStatus.Ready || world.CompanionWeapon(sulik.Key) is not { } equipped)
                throw new InvalidOperationException("Sulik could not equip his own sledgehammer before travelling.");
            var itemsBeforeTravel = world.CompanionItems(sulik.Key).Select(i => (i.Map, i.OwnerKey, i.Source.Key, i.Quantity))
                .OrderBy(i => i.Key, StringComparer.Ordinal).ToArray();
            MapObject TravellingFollower(WorldSession w)
            {
                Recruited(w);
                var follower = w.PartyMembers().Single(m => m.Key == sulik.Key);
                var projected = w.ExtraPartyActors(PrologueWorldMap.Mall);
                bool downtownHidden = (w.EffectiveObject(downtown, sulik).Header.Flags & HexNavigation.Hidden) != 0;
                if (follower.Header.Pid != sulik.Header.Pid || follower.Header.Elevation != w.Location.Elevation
                    || !HexNavigation.Valid(follower.Header.Tile) || w.Carried.Any(Matches)
                    || (w.CurrentMap == downtown ? projected.Length != 0 || downtownHidden
                        : projected.Length != 1 || projected[0].Key != sulik.Key || !downtownHidden)
                    || !w.CompanionItems(sulik.Key).Select(i => (i.Map, i.OwnerKey, i.Source.Key, i.Quantity))
                        .OrderBy(i => i.Key, StringComparer.Ordinal).SequenceEqual(itemsBeforeTravel)
                    || w.CompanionWeapon(sulik.Key) != equipped)
                    throw new InvalidOperationException($"Sulik's world identity, bag or equipped weapon changed on map {w.CurrentMap}.");
                return follower;
            }
            int WalkAwayFrom(WorldSession w, int tile)
            {
                var navigation = w.Current.Doors.Navigation(w.Location.Elevation);
                var reachable = navigation.ReachableFrom(w.Location.Hex);
                int target = Enumerable.Range(0, 40000).Where(t => !navigation.IsExit(t) && reachable.Distance(t) is >= 12 and <= 18)
                    .OrderByDescending(t => FalloutGrid.Distance(t, tile)).ThenBy(t => t)
                    .First(t => FalloutGrid.Distance(t, tile) is > 9 and <= 18);
                w.Current.Travel.MoveTo(target);
                return target;
            }
            (int Before, int After) Wound(WorldSession w)
            {
                // Isolate the combat health path without pretending a bomb was acquired or placed in the campaign.
                int experience = w.Experience;
                var encounter = w.FindManualEncounter(w.Location) ?? throw new InvalidOperationException("No manual encounter for the Sulik health fixture.");
                var fight = w.BeginCombat(encounter, w.PlayerWeapon(), new SeededCombatRandom(17));
                var ally = fight.Combatants.SingleOrDefault(c => c.Id == sulik.Key && c.PartyMember)
                    ?? throw new InvalidOperationException($"Sulik was missing from the manual fight on map {w.CurrentMap}.");
                if (ally.Weapon.Pid != club.Source.Header.Pid) throw new InvalidOperationException("Sulik's equipped weapon was missing in combat.");
                int before = ally.HitPoints;
                var explosion = fight.ApplyExplosion(ally.Hex, 0, 8, 8).OfType<ExplosionTriggered>().Single();
                int after = ally.HitPoints;
                if (after <= 0 || after >= before || explosion.Hits.Length != 1 || explosion.Hits[0].TargetId != sulik.Key
                    || fight.Execute(CombatActionProposal.LeaveCombat("player")).Status != CombatActionStatus.Ready
                    || w.CommitCombat(fight) != CombatCommitStatus.Ready || w.Experience != experience
                    || TravellingFollower(w).State.GetValueOrDefault("hp") != after)
                    throw new InvalidOperationException($"Sulik's controlled combat damage did not commit on map {w.CurrentMap}: HP {before} → {after}.");
                return (before, after);
            }
            const int mall = PrologueWorldMap.Mall;
            var downtownHealth = Wound(world);
            var mallArrival = WalkExit(world, mall);
            var mallFollower = TravellingFollower(world);
            int followerOnArrival = mallFollower.Header.Tile;
            if (FalloutGrid.Distance(mallArrival.Hex, followerOnArrival) is < 1 or > 4
                || mallFollower.State.GetValueOrDefault("hp") != downtownHealth.After)
                throw new InvalidOperationException("Sulik did not arrive near the player in the Mall with the same health.");
            int destination = WalkAwayFrom(world, followerOnArrival);
            int followerAfterWalk = TravellingFollower(world).Header.Tile;
            var walked = world.TakeCritterRuns().SingleOrDefault(r => r.Key == sulik.Key);
            int followingDistance = FalloutGrid.Distance(world.Location.Hex, followerAfterWalk);
            if (followerAfterWalk == followerOnArrival || followingDistance is < 1 or > 9
                || walked is not { Running: false, LeavesAtEnd: false } || walked.Tiles()[^1] != followerAfterWalk)
                throw new InvalidOperationException($"Sulik did not follow the player's Mall walk ({followerOnArrival} → {followerAfterWalk}, distance {followingDistance}).");
            var mallHealth = Wound(world);
            int followerBeforeSave = TravellingFollower(world).Header.Tile;
            if (mallHealth.Before != downtownHealth.After)
                throw new InvalidOperationException("Sulik's Mall combat restarted with different HP from his Downtown fight.");

            var mallSave = world.Capture(catalog.Source.Sha256);
            var row = mallSave.Companions?.Single(s => s.Key == sulik.Key && s.Map == downtown && s.Position?.Map == mall)
                ?? throw new InvalidOperationException("Sulik's checkpoint lost its Downtown identity or separate Mall placement.");
            void RefuseTamperedCompanion(SavedCompanionEquipment wrong, string description)
            {
                var bytes = CheckpointFile.Encode(mallSave with { Companions = new[] { wrong } });
                try
                {
                    WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(bytes), catalog.Source.Sha256,
                        world.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                }
                catch (InvalidDataException e) when (e.Message.Contains("Checkpoint companion", StringComparison.Ordinal)) { return; }
                throw new InvalidOperationException($"Sulik's checkpoint accepted {description}.");
            }
            RefuseTamperedCompanion(row with { Map = mall }, "the Mall as the source of his original identity");
            RefuseTamperedCompanion(row with { Position = row.Position! with { Map = caves } }, "a position outside the travelling route");

            world = Reload(world, "Mall walk with Sulik");
            var followerFromSave = TravellingFollower(world);
            if (world.CurrentMap != mall || world.Location.Hex != destination || followerFromSave.Header.Tile != followerBeforeSave
                || followerFromSave.State.GetValueOrDefault("hp") != mallHealth.After)
                throw new InvalidOperationException("The Mall save changed Sulik's position or health.");

            var sameTalk = Begin(world, sulik);
            if (!Pick(world, ref sameTalk, "Node1002") || !Pick(world, ref sameTalk, "Node1100")
                || !Pick(world, ref sameTalk, "Node999") || sameTalk.Stop != IntDialogueStop.Halted
                || Local(world, sulik, 11) != 0)
                throw new InvalidOperationException("Sulik could not take back the wait order in the same conversation.");
            TravellingFollower(world);
            Paid(world);

            // Park Sulik from the real companion menu. The same actor and his ledgers remain in the Mall while the
            // player walks away, opens combat without him and takes both exit grids around a save in Downtown.
            var order = Begin(world, sulik);
            var parkedActor = TravellingFollower(world);
            int waitTick = checked((int)world.GameTime);
            if (!order.Options.Contains("I need you to wait here until I come back.", StringComparer.Ordinal) || !Pick(world, ref order, "Node1002"))
                throw new InvalidOperationException($"The Mall companion menu did not offer Node1002: {order.Stop} {order.Problem}.");
            if (!Pick(world, ref order, "Node999") || order.Stop != IntDialogueStop.Halted)
                throw new InvalidOperationException($"Sulik's wait command did not finish: {order.Stop} {order.Problem}.");
            var parkedAt = new ActorLocation(mall, parkedActor.Header.Elevation, parkedActor.Header.Tile, parkedActor.Header.Rotation);
            StoredItem[] Custody(WorldCheckpoint saved) => saved.Areas.SelectMany(a => a.Stored ?? Array.Empty<StoredItem>())
                .Where(i => i.DestinationMap == downtown && i.DestinationOwnerKey == $"party:{sulik.Key}")
                .OrderBy(i => i.ItemKey, StringComparer.Ordinal).ToArray();
            var parkedCustody = Custody(mallSave);
            void Parked(WorldSession w, int? expectedReputation = null)
            {
                Paid(w, expectedReputation);
                var parked = w.ExtraPartyActors(mall).SingleOrDefault();
                var effective = parked == null ? null : w.EffectiveObject(mall, parked);
                var checkpoint = w.Capture(catalog.Source.Sha256);
                var state = checkpoint.Companions?.SingleOrDefault();
                if (effective == null || effective.Key != sulik.Key || effective.Header.Pid != sulik.Header.Pid
                    || new ActorLocation(mall, effective.Header.Elevation, effective.Header.Tile, effective.Header.Rotation) != parkedAt
                    || effective.State.GetValueOrDefault("hp") != mallHealth.After || !w.HidesObject(downtown, sulik.Key)
                    || w.PartyMembers().Any(m => m.Key == sulik.Key) || w.CompanionEquipmentMembers().Any(m => m.Key == sulik.Key)
                    || Local(w, sulik, 11) != waitTick || Local(w, sulik, 12) != 6 || Local(w, sulik, 13) != 43
                    || state == null || state.Map != downtown || state.Key != sulik.Key || state.Position != parkedAt || state.Weapon != equipped
                    || !parkedCustody.SequenceEqual(Custody(checkpoint)) || w.Carried.Any(Matches))
                    throw new InvalidOperationException($"Waiting Sulik changed position, health, party status or custody on map {w.CurrentMap}.");
            }
            Parked(world);
            world.TakeCritterRuns();
            int waitWalk = WalkAwayFrom(world, parkedAt.Hex);
            if (world.TakeCritterRuns().Any(r => r.Key == sulik.Key))
                throw new InvalidOperationException("Waiting Sulik tried to follow the player's walk.");
            Parked(world);

            var withoutSulik = world.FindManualEncounter(world.Location)
                ?? throw new InvalidOperationException("No Mall encounter for the waiting companion roster check.");
            var waitingFight = world.BeginCombat(withoutSulik, world.PlayerWeapon(), new SeededCombatRandom(17));
            if (waitingFight.Combatants.Any(c => c.Id == sulik.Key)
                || waitingFight.Execute(CombatActionProposal.LeaveCombat("player")).Status != CombatActionStatus.Ready
                || world.CommitCombat(waitingFight) != CombatCommitStatus.Ready)
                throw new InvalidOperationException("The ordinary Mall fight included the waiting companion or refused to end.");
            Parked(world);
            var exitWithoutSulik = WalkExit(world, downtown);
            world.AdvanceTime(600);
            Parked(world);
            world = Reload(world, "Sulik waiting in the Mall while the player is in Downtown");
            Parked(world);
            var returnToWaiting = WalkExit(world, mall);
            Parked(world);

            // Exercise the lower reputation refusal in an isolated checkpoint fixture. The primary return remains
            // the ordinary state reached through the two exits, with its original reputation.
            const int refusedReputation = -15;
            var waitingCheckpoint = world.Capture(catalog.Source.Sha256);
            var script = waitingCheckpoint.Script ?? throw new InvalidOperationException("The waiting save lacks its script state.");
            var refusalCheckpoint = waitingCheckpoint with
            {
                Script = script with
                {
                    Globals = script.Globals.Where(g => g.Index != townReputation)
                        .Append(new SavedScriptVar(townReputation, refusedReputation)).ToArray()
                }
            };
            var refused = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps,
                CheckpointFile.Decode(CheckpointFile.Encode(refusalCheckpoint)), catalog.Source.Sha256,
                world.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
            var refusal = Begin(refused, sulik);
            if (!Pick(refused, ref refusal, "Node1100") || !Pick(refused, ref refusal, "Node999") || refusal.Stop != IntDialogueStop.Halted)
                throw new InvalidOperationException($"Sulik did not finish the reputation refusal: {refusal.Stop} {refusal.Problem}.");
            Parked(refused, refusedReputation);

            order = Begin(world, sulik);
            if (!order.Options.Contains("Let's go.", StringComparer.Ordinal) || !Pick(world, ref order, "Node1100"))
                throw new InvalidOperationException($"Waiting Sulik did not offer Node1100: {order.Stop} {order.Problem}.");
            if (!Pick(world, ref order, "Node999") || order.Stop != IntDialogueStop.Halted)
                throw new InvalidOperationException($"Sulik's resume command did not finish: {order.Stop} {order.Problem}.");
            var resumed = TravellingFollower(world);
            if (resumed.Header.Tile != parkedAt.Hex || resumed.State.GetValueOrDefault("hp") != mallHealth.After)
                throw new InvalidOperationException("Returning to the party changed Sulik's parked tile or health.");
            Paid(world);
            world.TakeCritterRuns();
            int resumedWalk = WalkAwayFrom(world, parkedAt.Hex);
            int resumedTile = TravellingFollower(world).Header.Tile;
            if (resumedTile == parkedAt.Hex || FalloutGrid.Distance(resumedWalk, resumedTile) is < 1 or > 9
                || !world.TakeCritterRuns().Any(r => r.Key == sulik.Key && r.Tiles()[^1] == resumedTile))
                throw new InvalidOperationException("Sulik did not follow normal walking after rejoining via Node1100.");

            var downtownReturn = WalkExit(world, downtown);
            var returnedFollower = TravellingFollower(world);
            int returnDistance = FalloutGrid.Distance(downtownReturn.Hex, returnedFollower.Header.Tile);
            if (returnDistance is < 1 or > 4 || returnedFollower.State.GetValueOrDefault("hp") != mallHealth.After)
                throw new InvalidOperationException("Returning to Downtown changed Sulik's health or left him away from the player.");

            // AI audit, Sulik's consumables (KlamathSulikHealing): the party menu's Node1001 by skill (no item), with a Stimpak of
            // his bag, and held by map_update_p_proc's flag (global 2) once he is hurt to his chem_use threshold.
            object SulikHealing(WorldSession w)
            {
                const int stimpakPid = 40, minute = 600;
                string key = sulik.Key;
                Prototype stimpak = prototypes.Get(stimpakPid);
                int max = DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototypes.Get(KlamathSulik.Pid))).MaxHitPoints;
                int Hp(WorldSession x) => x.EffectiveObject(x.CurrentMap, x.PartyMembers().Single(m => m.Key == key)).State.GetValueOrDefault("hp", max);
                int Bag(WorldSession x) => x.CompanionItems(key).Where(i => i.Source.Header.Pid == stimpakPid).Sum(i => i.Quantity);
                int chem = w.CombatControl(key)!.ChemUse, threshold = chem switch { 1 => 60, 2 => 30, 3 or 4 => 50, _ => -1 };
                bool Hurt(WorldSession x) => threshold >= 0 && 100 * Hp(x) / max <= threshold;
                void Hit(WorldSession x)
                {
                    var encounter = x.FindManualEncounter(x.Location) ?? throw new InvalidOperationException("No manual encounter for Sulik's wound.");
                    var fight = x.BeginCombat(encounter, x.PlayerWeapon(), new SeededCombatRandom(17));
                    var ally = fight.Combatants.Single(c => c.Id == key && c.PartyMember);
                    fight.ApplyExplosion(ally.Hex, 0, 8, 8);
                    if (!ally.Alive || fight.Execute(CombatActionProposal.LeaveCombat("player")).Status != CombatActionStatus.Ready
                        || x.CommitCombat(fight) != CombatCommitStatus.Ready)
                        throw new InvalidOperationException("Sulik's healing fixture wound did not commit.");
                }
                void GiveStimpak(WorldSession x)
                {
                    MapObject owner = x.Current.Map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && o.Header.Sid != -1 && o.Key != key);
                    var source = new MapObject($"grant:script:{x.CurrentMap}:{owner.Key}:{stimpakPid}", -1, 0, 0, owner.ContainerElevation,
                        new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, stimpak.Fid, 0, owner.Header.Elevation, stimpak.Pid, 0, 0, 0, 0, -1, -1),
                        0, 0, 0, stimpak.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
                    x.Current.Items.GrantScriptItem(owner.Key, source, stimpak, 1);
                    var carried = x.Carried.First(c => c.Source.Header.Pid == stimpakPid);
                    if (x.GiveCompanionItem(key, carried, 1) != ItemTakeStatus.Ready) throw new InvalidOperationException("The Stimpak did not reach Sulik's bag.");
                }
                // One Node1001 from the party menu; the game time and HP it changed.
                (long Ticks, int Before, int After) Heal(WorldSession x)
                {
                    var view = Begin(x, sulik);
                    long t0 = x.GameTime; int before = Hp(x);
                    if (!Pick(x, ref view, "Node1001")) throw new InvalidOperationException($"Sulik's menu did not offer Node1001 at {before}/{max} HP: {string.Join(", ", view.OptionProcedureNames)}.");
                    Finish(x, view, sulikProgram);
                    return (x.GameTime - t0, before, Hp(x));
                }
                var drug = DrugPrototypeData.Read(stimpak);
                bool rolled = drug.Stats[0] == DrugPrototypeData.RandomStat;
                int stimMin = drug.Immediate[0], stimMax = rolled ? drug.Immediate[1] : drug.Immediate[0];

                // 1. The skill branch (no item, no flag): an hour for Doctor or 15 minutes for First Aid, 10–25 or 5–15 HP.
                while (Hp(w) == max) Hit(w);
                if (Hurt(w)) throw new InvalidOperationException($"Sulik starts the healing fixture at his chem_use threshold ({Hp(w)}/{max}).");
                var skillRuns = new List<object>();
                int firstBefore = Hp(w);
                for (int attempt = 0; attempt < 40 && Hp(w) < max; attempt++) // the roll is random: a low First Aid may miss many times
                {
                    var (ticks, before, after) = Heal(w);
                    (int lo, int hi) = ticks == 36000 ? (10, 25) : ticks == 9000 ? (5, 15) : throw new InvalidOperationException($"Node1001 by skill took {ticks} ticks.");
                    int gain = after - before;
                    if (gain != 0 && (gain < Math.Min(lo, max - before) || gain > Math.Min(hi, max - before)))
                        throw new InvalidOperationException($"Node1001 by skill healed {gain} HP ({before}/{max}, {ticks} ticks).");
                    skillRuns.Add(new { Ticks = ticks, Before = before, After = after });
                    if (gain > 0) break;
                }
                if (skillRuns.Count == 0 || Hp(w) == firstBefore) throw new InvalidOperationException("Node1001 never healed Sulik by skill.");
                w = Reload(w, "Sulik healed by skill");

                // 2. A Stimpak of his bag: one unit leaves it, no time passes, its HP land with the talk.
                while (Hp(w) == max) Hit(w);
                if (Hurt(w)) throw new InvalidOperationException("Sulik reached his chem_use threshold before the Stimpak step.");
                GiveStimpak(w);
                var stim = Heal(w);
                if (stim.Ticks != 0 || Bag(w) != 0 || stim.After - stim.Before < Math.Min(stimMin, max - stim.Before) || stim.After - stim.Before > Math.Min(stimMax, max - stim.Before))
                    throw new InvalidOperationException($"Sulik's Stimpak: {stim.Ticks} ticks, bag {Bag(w)}, HP {stim.Before} → {stim.After} (range {stimMin}–{stimMax}).");
                w = Reload(w, "Sulik used a Stimpak");

                // 3. map_update_p_proc: at the threshold a game minute makes him take the Stimpak himself (no talk) and raises
                // global 2, under which Node1001's skill branch skips its game_time_advance; Node1001 then clears the flag.
                var wounds = 0;
                if (threshold >= 0)
                {
                    while (!Hurt(w)) { Hit(w); wounds++; }
                    GiveStimpak(w);
                    int unaided = Hp(w);
                    w.AdvanceTime(minute);
                    int auto = Hp(w) - unaided;
                    if (Bag(w) != 0 || auto < Math.Min(stimMin, max - unaided) || auto > Math.Min(stimMax, max - unaided))
                        throw new InvalidOperationException($"map_update_p_proc at {unaided}/{max} HP: bag {Bag(w)}, healed {auto} (range {stimMin}–{stimMax}).");
                    while (Hp(w) == max) Hit(w);
                    var quiet = Heal(w);
                    if (quiet.Ticks != 0) throw new InvalidOperationException($"Node1001 under map_update_p_proc's flag advanced {quiet.Ticks} ticks.");
                    (long Ticks, int Before, int After)? timed = null;
                    if (Hp(w) < max && !Hurt(w))
                    {
                        timed = Heal(w);
                        if (timed.Value.Ticks is not (36000 or 9000)) throw new InvalidOperationException($"Node1001 after the cleared flag advanced {timed.Value.Ticks} ticks.");
                    }
                    w = Reload(w, "Sulik's own Stimpak");
                    return new { Status = "SULIK_HEALING_OK", MaxHitPoints = max, ChemUse = chem, Threshold = threshold, Skill = skillRuns,
                        Stimpak = new { stim.Before, stim.After, Range = new[] { stimMin, stimMax } },
                        MapUpdate = new { Wounds = wounds, Before = unaided, After = unaided + auto, QuietTicks = quiet.Ticks, TimedTicks = timed?.Ticks } };
                }
                return new { Status = "SULIK_HEALING_OK", MaxHitPoints = max, ChemUse = chem, Threshold = threshold, Skill = skillRuns,
                    Stimpak = new { stim.Before, stim.After, Range = new[] { stimMin, stimMax } }, MapUpdate = (object?)null };
            }

            var stored = world.CompanionItems(sulik.Key).Single(Matches);
            if (stored.Quantity != 1 || world.TakeCompanionItem(sulik.Key, stored, 1) != ItemTakeStatus.Ready)
                throw new InvalidOperationException("The saved spear could not be returned from Sulik's bag.");
            world = Reload(world, "bag return");
            Finish(world, Begin(world, sulik), sulikProgram);
            Recruited(world);
            Paid(world);
            if (world.Carried.Where(Matches).Sum(c => c.Quantity) != 1 || world.CompanionItems(sulik.Key).Any(Matches))
                throw new InvalidOperationException("The returned spear did not survive save/load as a single unit.");
            var combatControl = CombatControl(world);
            var healing = SulikHealing(world);
            return new { Status = "SULIK_RECRUITMENT_OK", CombatControl = combatControl, Healing = healing, Sulik = sulik.Key, Funds = new { Elder = elderCaps, RatCaves = caveCaps, Downtown = downtownCaps },
                InsufficientCaps = poorCaps, BeforeCaps = beforeCaps, PaidCaps = price, AfterCaps = Caps(world), Payment = payment, Repeat = repeat,
                Join = join, Experience = world.Experience - beforeXp, Global235 = Global(world, released), Global716 = Global(world, metSulik),
                KlamathReputation = Global(world, townReputation), BagItem = item.Source.Header.Pid, Restored = true,
                Travel = new { Status = "SULIK_TRAVEL_OK", MallArrival = mallArrival, MallWalk = destination, FollowerOnArrival = followerOnArrival,
                    FollowerAfterWalk = followerAfterWalk, FollowingDistance = followingDistance, Returned = downtownReturn, FollowerOnReturn = returnedFollower.Header.Tile,
                    ReturnDistance = returnDistance, DowntownHitPoints = new[] { downtownHealth.Before, downtownHealth.After },
                    MallHitPoints = new[] { mallHealth.Before, mallHealth.After }, EquippedPid = club.Source.Header.Pid, RestoredInMall = true,
                    TamperedCompanionRejected = true },
                Wait = new { Status = "SULIK_WAIT_RESUME_OK", WaitProcedure = "Node1002", ResumeProcedure = "Node1100", WaitTick = waitTick,
                    Parked = parkedAt, WalkWhileWaiting = waitWalk, ExitWithoutSulik = exitWithoutSulik, ReturnToWaiting = returnToWaiting,
                    WalkAfterResume = resumedWalk, SulikAfterResumeWalk = resumedTile, HitPoints = mallHealth.After, CombatRosterExcluded = true,
                    SameCustody = true, RestoredInDowntown = true, RefusedAtReputation = refusedReputation } };
        }

        object? sulikRecruitment = profile.Program(KlamathSulik.Program) == null ? null : SulikRecruitment();

        // Combat Control (game_dialog.cc): Sulik's disposition buttons and Custom window as party.txt offers them, the save, and
        // a fight with the companions-by-AI preference where his packet plays his turns.
        object CombatControl(WorldSession world)
        {
            string key = world.PartyMembers().Single(m => m.Header.Pid == KlamathSulik.Pid).Key;
            var own = world.CombatControl(key) ?? throw new InvalidOperationException("Sulik has no Combat Control.");
            if (own.Options == null || own.Disposition is < 0 or > 4) throw new InvalidOperationException($"Sulik's party.txt entry or packet is missing ({own.Packet}).");
            int custom = own.Packet + own.Disposition;
            bool coward = world.SetCompanionDisposition(key, 1);
            if (coward || !world.SetCompanionDisposition(key, 4) || world.CombatControl(key)!.Packet != custom - 4)
                throw new InvalidOperationException("Sulik's disposition buttons did not follow party.txt (coward off, berserk on).");
            if (world.SetCompanionCustom(key, CombatControlOption.Distance, AiPacket.StayClose))
                throw new InvalidOperationException("The Custom window changed a packet other than the custom one.");
            if (!world.SetCompanionDisposition(key, 0) || world.CombatControl(key)!.Packet != custom)
                throw new InvalidOperationException("The Custom button did not pick the custom packet.");
            // Run-away "coward" (0) is not in Sulik's list; "never" (5) is, and keeps min_hp 0.
            if (world.SetCompanionCustom(key, CombatControlOption.RunAwayMode, 0) || !world.SetCompanionCustom(key, CombatControlOption.RunAwayMode, 5)
                || !world.SetCompanionCustom(key, CombatControlOption.Distance, AiPacket.StayClose)
                || !world.SetCompanionCustom(key, CombatControlOption.AttackWho, AiPacket.Closest))
                throw new InvalidOperationException("Sulik's Custom window did not follow party.txt.");
            bool noPreference = world.SetCompanionCustom(key, CombatControlOption.BestWeapon, 0);
            var set = world.CombatControl(key)!;
            if (set is not { RunAwayMode: 5, Distance: AiPacket.StayClose, AttackWho: AiPacket.Closest } || set.BestWeapon != (noPreference ? 0 : own.BestWeapon))
                throw new InvalidOperationException("Sulik's Custom values were not kept.");
            var saved = world.Capture(catalog.Source.Sha256);
            var row = saved.Companions!.Single(c => c.Key == key);
            if (row.Ai is not { Custom: { RunAwayMode: 5, MinHitPoints: 0 } } ai || ai.Packet != custom)
                throw new InvalidOperationException("Sulik's Combat Control was not saved.");
            WorldSession Restore(WorldCheckpoint checkpoint) => WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps,
                CheckpointFile.Decode(CheckpointFile.Encode(checkpoint)), catalog.Source.Sha256, world.InitialMap, runtimePrototype: prototypes.Get,
                aiPackets: aiPackets, scriptProfile: () => profile, partyMembers: partyMembers);
            var restored = Restore(saved);
            if (restored.CombatControl(key) != set) throw new InvalidOperationException("Sulik's Combat Control changed after save/load.");
            string? Refused(SavedCompanionAi wrong)
            {
                try { Restore(saved with { Companions = saved.Companions!.Select(c => c.Key == key ? c with { Ai = wrong } : c).ToArray() }); return null; }
                catch (InvalidDataException e) when (e.Message.Contains("Combat Control", StringComparison.Ordinal)) { return e.Message; }
            }
            if (Refused(ai with { Packet = custom - 1 }) == null || Refused(ai with { Custom = ai.Custom! with { RunAwayMode = 0, MinHitPoints = 0 } }) == null)
                throw new InvalidOperationException("A Combat Control Sulik cannot choose was restored.");
            // The preference: his packet plays his turns.
            restored.CompanionsAutomated = true;
            var encounter = restored.FindManualEncounter(restored.Location) ?? throw new InvalidOperationException("No manual encounter for Sulik's AI fight.");
            var fight = restored.BeginCombat(encounter, restored.PlayerWeapon(), new SeededCombatRandom(17));
            var ally = fight.Combatants.Single(c => c.Id == key);
            if (ally is not { AutoTurns: true, PlayerControlled: false, DudeParty: true } || ally.Ai?.Number != custom || ally.Ai.Distance != AiPacket.StayClose)
                throw new InvalidOperationException("Sulik did not fight with his custom packet under the AI preference.");
            int guard = 0, aiTurns = 0;
            while (!fight.Turn.Over && guard++ < 40)
            {
                if (fight.Active!.IsPlayer)
                {
                    if (aiTurns > 0) { fight.Execute(CombatActionProposal.LeaveCombat("player")); break; }
                    fight.Execute(CombatActionProposal.EndTurn("player"));
                    continue;
                }
                if (fight.Active == ally) aiTurns++;
                CombatAi.TakeTurn(fight);
            }
            if (aiTurns == 0) throw new InvalidOperationException("Sulik's AI never played a turn.");
            return new { Packet = own.Packet, OwnDisposition = own.Disposition, Custom = custom, Berserk = custom - 4, CowardOffered = coward,
                NoPreferenceOffered = noPreference, Saved = ai, AiFight = new { ally.AutoTurns, Packet = ally.Ai.Number, AiTurns = aiTurns } };
        }

        (object Report, WorldSession Loaded) MerchantFight(WorldSession world, string program, MapObject npc)
        {
            int mapId = world.CurrentMap;
            string label = $"{program} on map {mapId}, {npc.Key}";
            var merchant = world.EffectiveObject(mapId, npc);
            if (world.Location.Elevation != merchant.Header.Elevation || !WalkNextTo(world, merchant.Header.Tile))
                throw new InvalidOperationException($"{label}: no route to the merchant at {merchant.Header.Tile}/{merchant.Header.Elevation} from {world.Location.Hex}/{world.Location.Elevation}.");
            var box = world.MerchantBox(world.Current.Map, npc);
            var boxBefore = box == null ? Array.Empty<ContainerItem>() : world.ContainerContents(box.Key).Where(i => i.Quantity > 0).ToArray();
            if (box != null && boxBefore.Length == 0) throw new InvalidOperationException($"{label}: no stock in the box before combat.");
            int Local(int index) => world.ScriptVariable(IntVariableScope.ScriptLocal, index, mapId, npc.Header.Sid);
            int Global(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
            var before = profile.GlobalDefaults.Keys.ToDictionary(i => i, Global);
            bool dunton = program == "scripts/kcdunton.int";
            int? weaponPid = program switch { "scripts/kcmaida.int" => 4, "scripts/kcsajag.int" => 5, "scripts/kcdunton.int" => 234, _ => null };
            if (world.FindEncounter(world.Location) is { } early && early.FoeKeys.Contains(npc.Key))
                throw new InvalidOperationException($"{label}: joined a fight before the theft.");

            var opened = world.BeginSteal(npc.Key, false);
            if (opened.Status != SkillScriptStatus.Ready || world.StealItems is not { } inventory)
                throw new InvalidOperationException($"{label}: opening Steal yielded {opened.Status} ({opened.Problem}).");
            var theftDice = new Queue<int>(new[] { 100, 100, 1, 100 });
            world.ScriptRandom = (min, max) => Math.Clamp(theftDice.TryDequeue(out int roll) ? roll : max, min, max);
            StealMove caught;
            bool attemptedPlant = inventory.Length == 0;
            if (attemptedPlant)
            {
                var plantable = world.PlantItems?.OrderBy(i => i.Weight ?? long.MaxValue).FirstOrDefault()
                    ?? throw new InvalidOperationException($"{label}: no carried item for a planting attempt against the empty merchant.");
                caught = world.PlantItem(plantable.Item);
            }
            else
            {
                if (boxBefore.Any(b => inventory.Any(i => i.Key == b.Key)))
                    throw new InvalidOperationException($"{label}: the theft window exposed the box's inventory.");
                caught = world.StealItem(inventory[0].Key);
            }
            var theft = world.EndSteal();
            int caughtLocal = Local(5);
            if (caught.Status != StealMoveStatus.Caught || !theft.Caught || theft.Experience != 0
                || (dunton ? Global(204) != 1 : caughtLocal != 2)
                || Global(68) != before.GetValueOrDefault(68) || Local(6) != 0)
                throw new InvalidOperationException($"{label}: pickup_p_proc failed after theft {caught.Status}, LVAR 5={caughtLocal}, GVAR 204={Global(204)}.");

            var encounter = world.FindEncounter(world.Location) ?? throw new InvalidOperationException($"{label}: the caught theft started no combat.");
            if (!encounter.FoeKeys.Contains(npc.Key) || encounter.PassiveKeys?.Contains(npc.Key) == true
                || (!dunton && encounter.InitiatorKey != npc.Key))
                throw new InvalidOperationException($"{label}: wrong encounter initiator or passive merchant ({encounter.InitiatorKey}).");
            world.SetActiveHand(Hand.Right);
            var spear = world.Carried.FirstOrDefault(i => i.Source.Header.Pid == WorldSession.StartingSpearPid);
            if (spear != null && world.Wield(spear, Hand.Right, false) != HandStatus.Ready)
                throw new InvalidOperationException($"{label}: the carried spear could not be wielded.");
            var dice = new FightDice();
            var fight = world.BeginCombat(encounter, world.PlayerWeapon(), dice);
            int markedLocal = Local(5);
            if (fight.Active?.Id != encounter.InitiatorKey || (!dunton && markedLocal != 1))
                throw new InvalidOperationException($"{label}: combat did not begin on a hostile turn, LVAR 5={markedLocal}.");
            var enemy = fight.Combatants.Single(c => c.Id == npc.Key);
            // map_enter_p_proc writes trait 6 (team) and 5 (AI packet). Check the live combatant against those operands.
            (int team, int packet) = program switch
            {
                "scripts/kcmaida.int" => (43, 17),
                "scripts/kcsajag.int" => (50, 13),
                "scripts/kcdunton.int" => (mapId == PrologueWorldMap.Grazing ? 35 : 50, 126),
                "scripts/kcslim.int" => (43, 24),
                "scripts/kctorr.int" => (mapId == PrologueWorldMap.Grazing ? 2 : 43, 34),
                _ => throw new InvalidOperationException($"{label}: merchant has no verified combat traits."),
            };
            if (enemy.Team != team || enemy.Ai?.Number != packet)
                throw new InvalidOperationException($"{label}: combat uses team {enemy.Team}/packet {enemy.Ai?.Number}, expected {team}/{packet}.");
            int? drawn = enemy.Weapon.Pid;
            if (weaponPid.HasValue && drawn != weaponPid)
                throw new InvalidOperationException($"{label}: expected equipped PID {weaponPid}, got {drawn}.");

            int actions = FightToCompletion(fight, dice, (actor, targets) => targets.Where(c => !c.Passive)
                .OrderBy(c => c.Id == npc.Key ? 0 : 1).ThenBy(c => FalloutGrid.Distance(c.Hex, actor.Hex)).FirstOrDefault());
            var attacks = fight.Log.OfType<AttackResolved>().ToArray();
            var kills = fight.Log.OfType<CombatantDied>().Where(e => e.KillerId == "player").ToArray();
            if (!fight.Turn.Over || !attacks.Any(a => a.AttackerId == encounter.InitiatorKey && a.TargetId == "player")
                || !attacks.Any(a => a.AttackerId == "player" && a.TargetId == npc.Key && a.Damage > 0)
                || !kills.Any(k => k.CombatantId == npc.Key))
                throw new InvalidOperationException($"{label}: fight did not end in a player kill after a merchant attack ({actions} actions, {enemy.HitPoints} HP). "
                    + string.Join(" | ", fight.Log.Where(e => e is CombatantFleeing or CombatantDied or AttackResolved).TakeLast(12)));

            var commit = world.CommitCombat(fight);
            if (commit != CombatCommitStatus.Ready || !world.IsDefeated(mapId, npc.Key))
                throw new InvalidOperationException($"{label}: commit {commit} did not leave a corpse.");
            var expectedGlobals = new SortedDictionary<int, int>
            {
                [0] = before.GetValueOrDefault(0) + (dunton ? 5 : -10) * kills.Length,
                [4] = before.GetValueOrDefault(4) + (dunton ? kills.Length : 0),
                [5] = before.GetValueOrDefault(5) + (dunton ? 0 : kills.Length),
                [7] = before.GetValueOrDefault(7),
                [48] = before.GetValueOrDefault(48) + (dunton ? 2 : -5) * kills.Length,
            };
            for (int i = 37; i <= 45; i++) expectedGlobals[i] = i == 41 ? 1 : 0;
            if (dunton) { expectedGlobals[188] = 1; expectedGlobals[204] = 1; }
            else if (program == "scripts/kctorr.int")
            {
                expectedGlobals[70] = 1; expectedGlobals[75] = 1; expectedGlobals[102] = 3; expectedGlobals[203] = 1;
                if (mapId == PrologueWorldMap.Downtown) expectedGlobals[68] = 1;
            }
            else
            {
                expectedGlobals[68] = 1;
                if (Local(6) != 1) throw new InvalidOperationException($"{label}: damage_p_proc left LVAR 6={Local(6)}.");
            }
            foreach (int index in before.Keys.Concat(expectedGlobals.Keys).Distinct())
            {
                int expected = expectedGlobals.GetValueOrDefault(index, before.GetValueOrDefault(index));
                if (Global(index) != expected) throw new InvalidOperationException($"{label}: GVAR {index}={Global(index)}, expected {expected}.");
            }

            var bodies = world.Defeated.Where(d => d.Map == mapId).Select(d => d.Key).ToArray();
            string lootOwner = npc.Key;
            if (box != null)
            {
                var keys = boxBefore.Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
                var holders = bodies.Where(k => world.ContainerContents(k).Any(i => keys.Contains(i.Key))).ToArray();
                if (holders.Length != 1 || world.ContainerContents(box.Key).Any(i => i.Quantity > 0))
                    throw new InvalidOperationException($"{label}: the box has {holders.Length} corpse holders or was not emptied.");
                lootOwner = holders[0];
                var transfer = world.ContainerContents(lootOwner).Where(i => keys.Contains(i.Key)).ToDictionary(i => i.Key, i => i.Quantity);
                if (boxBefore.Any(i => transfer.GetValueOrDefault(i.Key) != i.Quantity))
                    throw new InvalidOperationException($"{label}: box items changed quantity or disappeared on death.");
            }

            WorldSession Reload(WorldSession source, string stage)
            {
                var encoded = CheckpointFile.Encode(source.Capture(catalog.Source.Sha256));
                var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(encoded), catalog.Source.Sha256,
                    source.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                if (!encoded.SequenceEqual(CheckpointFile.Encode(loaded.Capture(catalog.Source.Sha256)))
                    || !world.Defeated.SequenceEqual(loaded.Defeated)
                    || expectedGlobals.Any(e => loaded.ScriptVariable(IntVariableScope.GameGlobal, e.Key) != e.Value)
                    || bodies.Any(key => !source.ContainerContents(key).Select(i => (i.Key, i.Quantity))
                        .SequenceEqual(loaded.ContainerContents(key).Select(i => (i.Key, i.Quantity)))))
                    throw new InvalidOperationException($"{label}: save/load changed the checkpoint, the body, its inventory or the globals after {stage}.");
                saves++;
                return loaded;
            }
            var restored = Reload(world, "combat");
            int corpse = restored.ContainerContents(lootOwner).Sum(i => i.Quantity);
            int Loot(string owner, ContainerItem line)
            {
                int corpseHex = restored.Defeated.Single(d => d.Map == mapId && d.Key == owner).Hex;
                if (!WalkNextTo(restored, corpseHex)) throw new InvalidOperationException($"{label}: the corpse is out of reach after load.");
                int pid = line.Source.Header.Pid;
                int Carried(WorldSession w) => w.Carried.Where(i => i.Source.Header.Pid == pid).Sum(i => i.Quantity);
                int prior = Carried(restored);
                var took = restored.TakeItem(owner, line.Key, 1, false);
                if (took != ItemTakeStatus.Ready || Carried(restored) != prior + 1
                    || restored.ContainerContents(owner).Where(i => i.Key == line.Key).Sum(i => i.Quantity) != line.Quantity - 1)
                    throw new InvalidOperationException($"{label}: looting PID {pid} from the saved body yielded {took} without moving one unit.");
                restored = Reload(restored, $"looting PID {pid}");
                if (Carried(restored) != prior + 1) throw new InvalidOperationException($"{label}: looted PID {pid} did not survive save/load.");
                return pid;
            }
            var line = restored.ContainerContents(lootOwner).FirstOrDefault(i => i.Quantity > 0
                && restored.Current.Items.BoxStockOwner(i.Key) == box?.Key);
            int? looted = line == null ? null : Loot(lootOwner, line);
            if (looted == null && box != null) throw new InvalidOperationException($"{label}: the corpse lacked lootable box stock.");
            int? lootedWeapon = null;
            if (weaponPid.HasValue && npc.Inventory.All(i => i.Object.Header.Pid != weaponPid))
            {
                var weapon = restored.ContainerContents(npc.Key).SingleOrDefault(i => i.Quantity > 0 && i.Source.Header.Pid == weaponPid
                    && restored.Current.Items.BoxStockOwner(i.Key) == npc.Key)
                    ?? throw new InvalidOperationException($"{label}: generated weapon PID {weaponPid} was missing from the saved body.");
                lootedWeapon = Loot(npc.Key, weapon);
            }
            return (new { Program = program, Map = mapId, Npc = npc.Key, Tile = npc.Header.Tile, AttemptedPlant = attemptedPlant,
                VisibleTheftPids = inventory.Select(i => i.Pid).ToArray(), Lvar5 = new[] { caughtLocal, markedLocal },
                Encounter = encounter.InitiatorKey, Team = enemy.Team, AiPacket = enemy.Ai?.Number, WeaponPid = drawn, Actions = actions, Kills = kills.Length, Globals = expectedGlobals,
                BoxBefore = boxBefore.Sum(i => i.Quantity), Corpse = corpse, Looted = looted, LootedWeapon = lootedWeapon, Restored = true }, restored);
        }

        IEnumerable<(string Program, int Map, MapObject Npc)> BoundSpeakers()
        {
            foreach (string program in KlamathMerchants.RpuPrograms.Keys)
            foreach (int mapId in PrologueWorldMap.KlamathMaps)
            {
                MapDocument map;
                try { map = Load(mapId); } catch (InvalidDataException) { continue; }
                var sids = map.ScriptBindings.Where(b => string.Equals(b.Program.Path, program, StringComparison.OrdinalIgnoreCase)).Select(b => b.Sid).ToHashSet();
                foreach (var npc in map.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid)))
                    yield return (program, mapId, npc);
            }
        }

        var boundSpeakers = BoundSpeakers().ToArray();
        var merchantFights = new List<object>();
        var inaccessibleFights = new List<object>();
        if (audited == 5)
        {
            var foughtPrograms = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (program, mapId, npc) in boundSpeakers)
            {
                if (!HexNavigation.Valid(npc.Header.Tile) || (npc.Header.Flags & HexNavigation.Hidden) != 0)
                    continue; // Scripted copies with no physical placement are not Steal targets.
                // The scenario starts at the real map entry with the Temple starting kit, which provides a plantable
                // item for an empty target. Everything after arrival uses the ordinary WorldSession gameplay paths.
                var world = Fresh(3);
                world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(10, 5, 5, 1, 3, 10, 6), new[] { CharacterTrait.HeavyHanded },
                    new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Unarmed, CharacterSkill.Speech }, 25, 0));
                ActorLocation? entry = mapId == PrologueWorldMap.Grazing ? profile.GrazingStart : null;
                if (world.LoadMapFromScript(mapId, entry).Status != ExitStatus.Ready)
                    throw new InvalidOperationException($"Cannot enter map {mapId} for {program}'s fight.");
                var placed = world.EffectiveObject(mapId, npc);
                bool hidden = (placed.Header.Flags & HexNavigation.Hidden) != 0;
                if (hidden || world.Location.Elevation != placed.Header.Elevation || !WalkNextTo(world, placed.Header.Tile))
                {
                    inaccessibleFights.Add(new { Program = program, Map = mapId, Npc = npc.Key, placed.Header.Tile, placed.Header.Elevation,
                        Entry = entry ?? world.Location, Reason = hidden ? "Hidden in this quest state" : "No route beside the placed critter from this entry" });
                    continue;
                }
                merchantFights.Add(MerchantFight(world, program, npc).Report);
                foughtPrograms.Add(program);
            }
            if (foughtPrograms.Count != audited)
                throw new InvalidOperationException("A Klamath program has no tested combat case: "
                    + string.Join(", ", KlamathMerchants.RpuPrograms.Keys.Except(foughtPrograms)));
        }

        foreach (var (program, mapId, npc) in boundSpeakers)
        {
            var map = Load(mapId);
            foreach (bool funded in mapId == PrologueWorldMap.Downtown && audited == 5 ? new[] { false, true } : new[] { false })
            {
                if (audited == 0)
                {
                    var silent = Fresh(mapId).CanBeginScriptTalk(npc.Key, false);
                    if (silent != ScriptTalkStatus.NoScript) throw new InvalidOperationException($"{program} talks without an audited copy ({silent}).");
                    speakers.Add(new(program, mapId, npc.Key, profile.CritterName(map, npc), silent.ToString()));
                    continue;
                }
                // AI audit priority 5: the RPU Canyon Torr is hidden by set_critter until GVAR 391 == 1 (Maida / Ardin);
                // --klamath-followers-report asks for the rescue and runs his Canyon talk and escort.
                if (mapId == PrologueWorldMap.Canyon && program == "scripts/kctorr.int"
                    && Fresh(mapId) is var unasked && (unasked.EffectiveObject(mapId, npc).Header.Flags & HexNavigation.Hidden) != 0)
                {
                    var refused = unasked.CanBeginScriptTalk(npc.Key, false);
                    if (refused == ScriptTalkStatus.Ready) throw new InvalidOperationException("The hidden Canyon Torr talks before the rescue was asked.");
                    speakers.Add(new(program, mapId, npc.Key, profile.CritterName(map, npc), "HiddenUntilRescueAsked"));
                    continue;
                }
                var stops = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var replies = new HashSet<int>();
                int paths = 0, barter = 0, moved = 0, loads = 0; int[]? departure = null;
                var experience = new SortedDictionary<int, int[]>();
                var queue = new Queue<int[]>();
                queue.Enqueue(Array.Empty<int>());
                while (queue.Count > 0 && paths < MaxPaths)
                {
                    int[] path = queue.Dequeue(); paths++;
                    var world = funded ? Funded(mapId) : Fresh(mapId);
                    var start = world.Location; long time = world.GameTime; int xp = world.Experience;
                    ScriptTalkView view = world.BeginScriptTalk(npc.Key, false)
                        ?? throw new InvalidOperationException($"{program} on map {mapId} refused: {world.CanBeginScriptTalk(npc.Key, false)}.");
                    // -1 starts the next conversation with the same speaker once the last one has ended (met-before branches).
                    foreach (int choice in path)
                        if (choice == Again && view.Stop == IntDialogueStop.Halted && world.CurrentMap == mapId)
                            view = world.BeginScriptTalk(npc.Key, false) ?? throw new InvalidOperationException($"{program}: the next talk refused.");
                        else if (view.Open) view = world.ChooseScriptTalk(choice) ?? throw new InvalidOperationException($"{program}: the talk vanished.");
                    if (view.Stop == IntDialogueStop.Unsupported)
                        throw new InvalidOperationException($"{program} on map {mapId}, path [{string.Join(",", path)}]: {view.Problem}");
                    stops[view.Stop.ToString()] = stops.GetValueOrDefault(view.Stop.ToString()) + 1;
                    if (view.ReplyMessage >= 0) replies.Add(view.ReplyMessage);
                    if (view.Stop == IntDialogueStop.Halted && world.Experience > xp) experience.TryAdd(world.Experience - xp, path);
                    if (view.BarterRequest != null && view.Open) barter++;
                    if (view.Stop == IntDialogueStop.Halted && world.CurrentMap == mapId && world.Location.Hex != start.Hex)
                    {
                        // Sajag's Node950: 20 caps, the room at 15712 on the dude's elevation, 8 hours (game_ticks(28800)).
                        if (program != "scripts/kcsajag.int" || world.Location.Hex != 15712 || world.Location.Elevation != start.Elevation
                            || world.GameTime - time != 288000)
                            throw new InvalidOperationException($"{program}: unexpected move to {world.Location.Hex} (+{world.GameTime - time} ticks).");
                        if (moved++ == 0) Saved(world, "Sajag's room");
                    }
                    if (view.MapLoad != null)
                    {
                        if (view.MapLoad != ExitStatus.Ready || world.CurrentMap != KlamathMerchants.GrazingMap || world.Location.Hex != 17704
                            || world.Location.Elevation != 0 || world.Location.Rotation != 1
                            || world.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal) != 0)
                            throw new InvalidOperationException($"{program}: load_map did not reach the Grazing start ({view.MapLoad}, {world.Location}).");
                        if (loads++ == 0) { Saved(world, $"{program} load_map"); departure = path; }
                    }
                    if (view.Open && path.Length < MaxDepth)
                        for (int i = 0; i < Math.Max(1, view.Options.Length); i++) queue.Enqueue(path.Append(i).ToArray());
                    else if (view.Stop == IntDialogueStop.Halted && world.CurrentMap == mapId && path.Count(c => c == Again) < MaxTalks - 1 && path.Length < MaxDepth)
                        queue.Enqueue(path.Append(Again).ToArray());
                }
                speakers.Add(new(program, mapId, npc.Key, profile.CritterName(map, npc), "Ready", funded, paths, queue.Count == 0, stops, replies.Count, barter, moved, loads, departure, experience));
            }
        }

        // KLA-001 slice 21: Downtown's townsfolk, every talk path up to MaxDepth from the funded session (two talks in a row),
        // with what each path left behind: XP, known world map areas and the game globals it changed.
        var townsfolk = new List<object>();
        int[]? denPath = null; string? jennyKey = null; int[]? bathPath = null; string? sallyKey = null;
        foreach (string program in KlamathTownsfolk.Programs.OrderBy(p => p, StringComparer.Ordinal))
        {
            bool audit = profile.Program(program) != null;
            foreach (int mapId in PrologueWorldMap.KlamathMaps)
            {
                MapDocument map;
                try { map = Load(mapId); } catch (InvalidDataException) { continue; }
                var sids = map.ScriptBindings.Where(b => string.Equals(b.Program.Path, program, StringComparison.OrdinalIgnoreCase)).Select(b => b.Sid).ToHashSet();
                foreach (var npc in map.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid)))
                {
                    if (!audit)
                    {
                        var silent = Fresh(mapId).CanBeginScriptTalk(npc.Key, false);
                        if (silent != ScriptTalkStatus.NoScript) throw new InvalidOperationException($"{program} talks without an audited copy ({silent}).");
                        townsfolk.Add(new { Program = program, Map = mapId, Npc = npc.Key, Status = silent.ToString() });
                        continue;
                    }
                    var stops = new SortedDictionary<string, int>(StringComparer.Ordinal);
                    var replies = new HashSet<int>();
                    var experience = new SortedDictionary<int, int[]>();
                    var areas = new SortedDictionary<int, int[]>();
                    var globals = new SortedDictionary<int, int[]>();
                    int paths = 0, spoken = 0;
                    var queue = new Queue<int[]>();
                    queue.Enqueue(Array.Empty<int>());
                    while (queue.Count > 0 && paths < MaxPaths)
                    {
                        int[] path = queue.Dequeue(); paths++;
                        var world = mapId == PrologueWorldMap.Downtown ? Funded(mapId) : Fresh(mapId);
                        int xp = world.Experience;
                        var known = world.KnownAreas.ToHashSet();
                        var before = Enumerable.Range(0, 700).ToDictionary(i => i, i => world.ScriptVariable(IntVariableScope.GameGlobal, i));
                        ScriptTalkView view = world.BeginScriptTalk(npc.Key, false)
                            ?? throw new InvalidOperationException($"{program} on map {mapId} refused: {world.CanBeginScriptTalk(npc.Key, false)}.");
                        foreach (int choice in path)
                            if (choice == Again && view.Stop == IntDialogueStop.Halted && world.CurrentMap == mapId)
                                view = world.BeginScriptTalk(npc.Key, false) ?? throw new InvalidOperationException($"{program}: the next talk refused.");
                            else if (view.Open) view = world.ChooseScriptTalk(choice) ?? throw new InvalidOperationException($"{program}: the talk vanished.");
                        if (view.Stop == IntDialogueStop.Unsupported)
                            throw new InvalidOperationException($"{program} on map {mapId}, path [{string.Join(",", path)}]: {view.Problem}");
                        stops[view.Stop.ToString()] = stops.GetValueOrDefault(view.Stop.ToString()) + 1;
                        if (view.ReplyMessage >= 0) replies.Add(view.ReplyMessage);
                        if (view.Lines.Any(l => l.Length > 0) || view.ReplyMessage >= 0) spoken++;
                        if (view.Stop == IntDialogueStop.Halted)
                        {
                            if (world.Experience > xp) experience.TryAdd(world.Experience - xp, path);
                            foreach (int area in world.KnownAreas.Where(a => !known.Contains(a))) areas.TryAdd(area, path);
                            foreach (var (index, value) in before) if (world.ScriptVariable(IntVariableScope.GameGlobal, index) != value) globals.TryAdd(index, path);
                            // Sally's Node018-020 set_map_var(16, 1): the bath girls rate the dude next (slice 23).
                            if (program == KlamathTownsfolk.Sally && bathPath == null && world.CurrentMap == mapId
                                && world.ScriptVariable(IntVariableScope.Map, 16, mapId) == 1) { bathPath = path; sallyKey = npc.Key; }
                        }
                        if (view.Open && path.Length < MaxDepth)
                            for (int i = 0; i < Math.Max(1, view.Options.Length); i++) queue.Enqueue(path.Append(i).ToArray());
                        else if (view.Stop == IntDialogueStop.Halted && world.CurrentMap == mapId && path.Count(c => c == Again) < MaxTalks - 1 && path.Length < MaxDepth)
                            queue.Enqueue(path.Append(Again).ToArray());
                    }
                    // A float-only speaker (citizens, children, customers, trappers) still says something: its float_msg line.
                    if (spoken == 0) throw new InvalidOperationException($"{program} ({npc.Key}) said nothing on any path.");
                    if (program == KlamathTownsfolk.Jenny && areas.TryGetValue(1, out int[]? den)) { denPath = den; jennyKey = npc.Key; }
                    townsfolk.Add(new { Program = program, Map = mapId, Npc = npc.Key, Name = profile.CritterName(map, npc), Status = "Ready", Paths = paths,
                        Exhausted = queue.Count == 0, Stops = stops, Replies = replies.Count, Spoken = spoken, Experience = experience, KnownAreas = areas, Globals = globals });
                }
            }
        }

        // Jenny's mark_area_known(0, 1, 1): the Den (city.txt area 1) is known, and a save keeps it.
        object? denKnown = null;
        if (profile.Program(KlamathTownsfolk.Jenny) != null)
        {
            if (KlamathTownsfolk.Programs.Any(p => profile.Program(p) == null))
                throw new InvalidOperationException("Only part of Downtown's townsfolk is audited.");
            if (denPath == null || jennyKey == null) throw new InvalidOperationException("No path of Jenny's talk marked the Den known.");
            var world = Funded(PrologueWorldMap.Downtown);
            var view = world.BeginScriptTalk(jennyKey, false)!;
            foreach (int choice in denPath)
                if (choice == Again && view.Stop == IntDialogueStop.Halted) view = world.BeginScriptTalk(jennyKey, false)!;
                else if (view.Open) view = world.ChooseScriptTalk(choice)!;
            if (!world.KnownAreas.Contains(1)) throw new InvalidOperationException("Replaying Jenny's path did not mark the Den known.");
            var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
                catalog.Source.Sha256, PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
            if (!loaded.KnownAreas.Contains(1)) throw new InvalidOperationException("Save/load forgot the Den Jenny named.");
            saves++;
            denKnown = new { Speaker = jennyKey, Path = denPath, Restored = true };
        }

        // KLA-001 slice 23: the townsfolk between talks (WorldKlamathAmbient). Game time passes in 10-tick steps, as the
        // walker's, with seeded rolls: the citizens and Yellow stroll from where they stand and a save keeps where they
        // stopped; next to a bath girl and to a customer of each bar the dude hears their float_msg remarks; after Sally's
        // path that sets MVAR 16 the bath girl next to him rates him (rate_dude) and clears it.
        // KLA-001 slice 28: Klamath's bulletin board (ksbboard.int RPU, scenery): its use_p_proc talks through the interpreter.
        object? bulletinBoard = null;
        if (audited == 5)
        {
            const int boardList = 265, notedSmiley = 465;
            var downtownMap = Load(PrologueWorldMap.Downtown);
            var boardSid = downtownMap.ScriptBindings.Single(b => b.Program.Path == "scripts/ksbboard.int").Sid;
            var board = downtownMap.AllObjects.Single(o => o.Header.Pid >> 24 == 2 && o.Header.Sid == boardSid);
            WorldSession Reader(int iq)
            {
                var world = Fresh(3);
                world.StartNewGame(PlayerCharacter.Create("Escolhido", iq < 4 ? new Special(10, 5, 5, 4, 3, 10, 3) : new Special(10, 5, 5, 4, 6, 7, 3),
                    new[] { CharacterTrait.HeavyHanded }, new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Unarmed, CharacterSkill.Speech }, 25, 0));
                if (world.LoadMapFromScript(PrologueWorldMap.Downtown, null).Status != ExitStatus.Ready || !world.HasScriptedUse(board.Key))
                    throw new InvalidOperationException("The bulletin board did not run its RPU use_p_proc in Downtown.");
                return Seeded(world);
            }
            string Msg(int id) => profile.Message(boardList, id);
            var read = Reader(6);
            var first = read.BeginScriptUse(board.Key, false) ?? throw new InvalidOperationException("The bulletin board refused its use_p_proc.");
            if (first.Stop != IntDialogueStop.AwaitingChoice || first.ReplyMessage != 110
                || !first.Options.SequenceEqual(new[] { 120, 130, 140, 150, 160, 170, 180, 190 }.Select(Msg)))
                throw new InvalidOperationException($"The bulletin board opened {first.Stop} {first.Problem} {first.ReplyMessage}: {string.Join(" / ", first.Options)}.");
            read.ChooseScriptTalk(first.Options.Length - 1);
            if (read.ActiveScriptTalk != null) throw new InvalidOperationException("Walking away from the bulletin board left the talk open.");
            var notices = new List<object>();
            for (int i = 0; i < first.Options.Length - 1; i++)
            {
                var world = Reader(6);
                int xp = world.Experience;
                var view = world.BeginScriptUse(board.Key, false)!;
                string node = view.OptionProcedureNames[i];
                view = world.ChooseScriptTalk(i)!;
                int reply = view.ReplyMessage;
                for (int step = 0; view is { Open: true } && step < 4; step++) view = world.ChooseScriptTalk(view.Options.Length - 1)!;
                int noted = world.ScriptVariable(IntVariableScope.GameGlobal, notedSmiley);
                if (view.Stop != IntDialogueStop.Halted || reply < 200 || Msg(reply).StartsWith("[msg", StringComparison.Ordinal)
                    || world.Experience != xp || noted != (node == "Node004" ? 1 : 0))
                    throw new InvalidOperationException($"Bulletin board {node} ended {view.Stop} {view.Problem} (reply {reply}, GVAR {notedSmiley} = {noted}).");
                if (node == "Node004")
                {
                    var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
                    var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, checkpoint, catalog.Source.Sha256, world.InitialMap,
                        runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                    saves++;
                    if (loaded.ScriptVariable(IntVariableScope.GameGlobal, notedSmiley) != 1 || !loaded.HasScriptedUse(board.Key))
                        throw new InvalidOperationException("Save/load lost Smiley's notice or the bulletin board.");
                }
                notices.Add(new { Option = first.Options[i], Node = node, Reply = reply, SetsGvar465 = noted == 1 });
            }
            var dim = Reader(3);
            var simple = dim.BeginScriptUse(board.Key, false)!;
            if (simple.ReplyMessage != 430 || !simple.Options.SequenceEqual(new[] { 440, 450 }.Select(Msg)))
                throw new InvalidOperationException($"The bulletin board did not open Node009 for IQ 3: {simple.ReplyMessage}.");
            var torr = dim.ChooseScriptTalk(0)!;
            if (torr.ReplyMessage != 460) throw new InvalidOperationException($"The IQ 3 board did not show the Torr drawing: {torr.ReplyMessage}.");
            bulletinBoard = new { Board = board.Key, board.Header.Tile, board.Header.Pid, Options = first.Options.Length, Notices = notices,
                LowIntelligence = new { Reply = simple.ReplyMessage, Options = simple.Options.Length, Torr = torr.ReplyMessage } };
        }

        // KLA-001 slice 34: Whiskey Bob's still (kstill.int) and the Trapping Caves' loose Firewood (item routing extended).
        object? stillQuest = null;
        if (audited == 5)
        {
            const int trapping = 13, firewood = 286, errand = 198, stillList = 296, reputationGlobal = 48, karmaGlobal = 0;
            WorldSession Copy(WorldSession w)
            {
                var copy = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(w.Capture(catalog.Source.Sha256))),
                    catalog.Source.Sha256, w.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                saves++;
                return Seeded(copy);
            }
            int G(WorldSession w, int i) => w.ScriptVariable(IntVariableScope.GameGlobal, i);
            // Bob's Node013 (GVAR 458 = hour, GVAR 198 = 1), breadth-first over his choices from the funded Downtown session.
            WorldSession? Asked()
            {
                var code = profile.Program(KlamathTownsfolk.Bob)!;
                int goal = code.Procedures.First(pr => pr.Name == "Node013").Index;
                var distance = StaticDistance(code, "Node013");
                var start = Funded(PrologueWorldMap.Downtown);
                string bob = start.Current.Map.AllObjects.First(o => o.Header.Pid >> 24 == 1
                    && start.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == KlamathTownsfolk.Bob)).Key;
                // Depth-first, the statically closest options first.
                var queue = new Stack<int[]>(); queue.Push(Array.Empty<int>());
                for (int tried = 0; queue.Count > 0 && tried < 2000; tried++)
                {
                    int[] path = queue.Pop();
                    var w = Copy(start); w.ScriptRandom = (min, _) => min;
                    var view = w.BeginScriptTalk(bob, false)!;
                    foreach (int c in path) view = view.Open ? w.ChooseScriptTalk(c) ?? view : view;
                    if (!view.Open || path.Length >= 10) continue;
                    if (view.Stop == IntDialogueStop.AwaitingChoice && Array.IndexOf(view.OptionProcedures, goal) is int at and >= 0)
                    {
                        view = w.ChooseScriptTalk(at)!;
                        for (int s = 0; view is { Open: true } && s < 8; s++)
                            view = w.ChooseScriptTalk(view.Stop == IntDialogueStop.AwaitingMessage || view.Options.Length == 0 ? 0 : view.Options.Length - 1)!;
                        return G(w, errand) == 1 ? w : null;
                    }
                    int count = view.Stop == IntDialogueStop.AwaitingChoice ? view.OptionProcedures.Length : 1;
                    foreach (int i in Enumerable.Range(0, count).OrderByDescending(i => view.Stop == IntDialogueStop.AwaitingChoice
                        ? distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue) : 0))
                        queue.Push(path.Append(i).ToArray());
                }
                return null;
            }
            WorldSession AtStill(WorldSession w)
            {
                if (w.LoadMapFromScript(trapping, null).Status != ExitStatus.Ready) throw new InvalidOperationException("Could not stage the Trapping Caves for the still.");
                return w;
            }
            MapObject Still(WorldSession w) => w.Current.Map.AllObjects.Single(o => o.Header.Pid >> 24 == 2
                && w.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/kstill.int"));
            MapObject[] Wood(WorldSession w) => w.Current.Map.AllObjects.Where(o => o.Header.Pid == firewood && HexNavigation.Valid(o.Header.Tile))
                .OrderBy(o => o.Header.Tile).ToArray();
            CarriedItem PickWood(WorldSession w, MapObject log)
            {
                if (!w.Current.Items.IsFloorItem(log.Key) || !WalkNextTo(w, log.Header.Tile) || w.TakeItem(log.Key, log.Key, 1, false) != ItemTakeStatus.Ready
                    || w.Current.Items.FloorItemPresent(log.Key) || (w.EffectiveObject(trapping, log).Header.Flags & HexNavigation.Hidden) == 0)
                    throw new InvalidOperationException($"The loose Firewood at {log.Header.Tile} could not be picked up from the floor.");
                return w.Carried.Single(c => c.Source.Key == log.Key);
            }
            SceneryItemUse Fuel(WorldSession w, CarriedItem wood)
            {
                var still = Still(w);
                if (!WalkNextTo(w, still.Header.Tile) || !w.AcceptsItemUse(still.Key)) throw new InvalidOperationException("No route to the still, or it runs no use_obj_on_p_proc.");
                return w.UseItemOnScenery(wood, still.Key, false);
            }
            string StillLine(int id) => profile.Message(stillList, id);
            // Before Bob asks: msg 160, the wood stays.
            var early = AtStill(Funded(PrologueWorldMap.Downtown));
            var earlyWood = PickWood(early, Wood(early)[0]);
            var notAsked = Fuel(early, earlyWood);
            if (notAsked.Status != SceneryItemUseStatus.Ready || !notAsked.Lines.SequenceEqual(new[] { StillLine(160) }) || !early.Carried.Any(c => c.Source.Key == earlyWood.Source.Key))
                throw new InvalidOperationException($"The still before Bob's errand: {notAsked.Status} {string.Join(" | ", notAsked.Lines)} {notAsked.Problem}.");
            var asked = Asked() ?? throw new InvalidOperationException("No route through Whiskey Bob's talk reached Node013.");
            var late = Copy(asked);
            var world = AtStill(asked);
            int xp = world.Experience, rep = G(world, reputationGlobal), karma = G(world, karmaGlobal);
            var logs = Wood(world);
            var wood = PickWood(world, logs[0]);
            world = Copy(world);
            if (world.Carried.Count(c => c.Source.Key == wood.Source.Key) != 1 || world.Current.Items.FloorItemPresent(logs[0].Key))
                throw new InvalidOperationException("Save/load returned the picked Firewood to the floor or lost it.");
            var fueled = Fuel(world, world.Carried.Single(c => c.Source.Key == wood.Source.Key));
            if (fueled.Status != SceneryItemUseStatus.Ready || G(world, errand) != 2 || fueled.Experience != 100 || world.Experience != xp + 100
                || G(world, reputationGlobal) != rep + 5 || G(world, karmaGlobal) != karma + 10 || world.Carried.Any(c => c.Source.Header.Pid == firewood)
                || !fueled.Lines.Any(l => l.StartsWith(StillLine(110), StringComparison.Ordinal)))
                throw new InvalidOperationException($"Fueling the still: {fueled.Status} G198={G(world, errand)} XP+{fueled.Experience} {string.Join(" | ", fueled.Lines)} {fueled.Problem}.");
            world = Copy(world);
            if (G(world, errand) != 2 || world.Carried.Any(c => c.Source.Header.Pid == firewood) || world.Current.Items.FloorItemPresent(logs[0].Key))
                throw new InvalidOperationException("Save/load changed the fueled still or brought the Firewood back.");
            // The second log: no more room (msg 140), and it stays carried.
            var second = PickWood(world, logs[1]);
            var full = Fuel(world, second);
            if (!full.Lines.SequenceEqual(new[] { StillLine(140) }) || !world.Carried.Any(c => c.Source.Key == second.Source.Key) || G(world, errand) != 2)
                throw new InvalidOperationException($"The fueled still took more wood: {string.Join(" | ", full.Lines)}.");
            // More than 24 hours after Bob asked: the whiskey goes bad (GVAR 198 = 3, msg 130), the wood is used up.
            late = AtStill(late);
            late.AdvanceTime(25 * 36000);
            var lateWood = PickWood(late, Wood(late)[0]);
            int lateXp = late.Experience;
            var spoiled = Fuel(late, lateWood);
            if (!spoiled.Lines.SequenceEqual(new[] { StillLine(130) }) || G(late, errand) != 3 || late.Experience != lateXp
                || late.Carried.Any(c => c.Source.Key == lateWood.Source.Key))
                throw new InvalidOperationException($"The late still: {string.Join(" | ", spoiled.Lines)} G198={G(late, errand)}.");
            stillQuest = new { Still = Still(world).Key, Firewood = logs.Select(l => l.Key).ToArray(), NotAsked = StillLine(160), Fueled = fueled.Lines,
                Experience = 100, Reputation = 5, Karma = 10, Full = StillLine(140), Late = StillLine(130), Restored = true };
        }

        // KLA-001 slice 36: the Mall's Nuka-Cola machine (zinuke.int, run natively): restock at entry, caps, the Luck and
        // Agility checks, the flying bottle and its landing on the floor.
        object? nukaMachine = null;
        if (audited == 5)
        {
            const int caps = 41, nuka = 106;
            var world = Funded(PrologueWorldMap.Downtown);
            var nukaRolls = new Queue<int>();
            world.ScriptRandom = (min, max) => nukaRolls.Count > 0 ? Math.Clamp(nukaRolls.Dequeue(), min, max) : min;
            nukaRolls.Enqueue(22); nukaRolls.Enqueue(2);   // the restock: 22 bottles, the next one two weeks on
            WalkExit(world, PrologueWorldMap.Mall);
            if (world.CurrentMap != PrologueWorldMap.Mall || world.NukaStock != 22) throw new InvalidOperationException($"The Nuka-Cola machine did not restock at the Mall entry ({world.NukaStock}).");
            var machine = world.Current.Map.AllObjects.Single(o => o.Header.Pid >> 24 == 2
                && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/zinuke.int"));
            // The machine stands in the Mall's back, reached through the Rat Caves ladders (the travel report walks it there,
            // audit section 42). Fixture: the dude is placed on a free hex beside it, skipping the trip through the caves.
            var navM = world.Current.Doors.Navigation(0);
            int[] besideMachine = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(machine.Header.Tile, d)).OfType<int>().Where(navM.Walkable).ToArray();
            bool reachable = besideMachine.Any(h => navM.ReachableFrom(world.Location.Hex).Distance(h) >= 0);
            if (besideMachine.Length == 0 || !world.AcceptsItemUse(machine.Key)) throw new InvalidOperationException("No free hex beside the Nuka-Cola machine.");
            if (!reachable) world.Current.Travel.Arrive(world.Location with { Hex = besideMachine[0] });
            else if (!WalkNextTo(world, machine.Header.Tile)) throw new InvalidOperationException("No route to the Nuka-Cola machine.");
            string Msg(int id) => profile.Message(1273, id);
            int Caps() => world.Carried.Where(c => c.Source.Header.Pid == caps).Sum(c => c.Quantity);
            int Bottles() => world.Carried.Where(c => c.Source.Header.Pid == nuka).Sum(c => c.Quantity);
            CarriedItem Coin() => world.Carried.First(c => c.Source.Header.Pid == caps);
            SceneryItemUse Use(params int[] next) { foreach (int r in next) nukaRolls.Enqueue(r); return world.UseItemOnScenery(Coin(), machine.Key, false); }
            int startCaps = Caps(), hp = world.HitPoints, luck = world.Sheet.Effective.Luck, agility = world.Sheet.Effective.Agility;
            if (luck >= 10 || agility >= 10) throw new InvalidOperationException("The Nuka-Cola checks need a dude who can fail them.");
            // Luck passes: a bottle into the bag.
            var good = Use(1);
            if (!good.Lines.SequenceEqual(new[] { Msg(101), Msg(102) }) || Bottles() != 1 || Caps() != startCaps - 1 || world.NukaStock != 21)
                throw new InvalidOperationException($"The machine's good bottle: {string.Join(" | ", good.Lines)} bottles {Bottles()} caps {Caps()} stock {world.NukaStock}.");
            // Luck fails, Agility passes: the dodge, the bottle three hexes past the dude.
            int from = world.Location.Hex;
            var dodged = Use(10, 1);
            int past = OriginalPathfinder.TileInDirection(from, OriginalStraightPath.RotationTo(machine.Header.Tile, from), 3);
            GroundItem? Landed(int hex) => world.GroundItems.Select(g => g.Item).FirstOrDefault(g => g.Place.Hex == hex && g.ItemKey.EndsWith($":spawn:{nuka}", StringComparison.Ordinal));
            if (!dodged.Lines.SequenceEqual(new[] { Msg(101), Msg(104) }) || Landed(past) == null || Bottles() != 1 || world.HitPoints != hp)
                throw new InvalidOperationException($"The dodged bottle: {string.Join(" | ", dodged.Lines)} at {past}.");
            // Both fail: "Dooohhhh!", 2 damage and the bottle on the dude's hex, which the dude picks up.
            var hit = Use(10, 10, 2);
            var onDude = Landed(world.Location.Hex);
            if (!hit.Lines.SequenceEqual(new[] { Msg(101), Msg(103) }) || world.HitPoints != hp - 2 || onDude == null || hit.Died)
                throw new InvalidOperationException($"The bottle that hit: {string.Join(" | ", hit.Lines)} HP {world.HitPoints}/{hp}.");
            if (world.PickUp(PrologueWorldMap.Mall, onDude, false) != ItemTakeStatus.Ready || Bottles() != 2)
                throw new InvalidOperationException("The bottle on the dude's hex could not be picked up.");
            // Another item does nothing; the machine keeps its stock.
            var other = world.UseItemOnScenery(world.Carried.First(c => c.Source.Header.Pid == nuka), machine.Key, false);
            if (other.Lines.Length != 0 || world.NukaStock != 19) throw new InvalidOperationException("The machine took something other than caps.");
            var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
                catalog.Source.Sha256, world.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
            saves++;
            if (loaded.NukaStock != 19 || loaded.Carried.Where(c => c.Source.Header.Pid == nuka).Sum(c => c.Quantity) != 2
                || loaded.GroundItems.All(g => g.Item.Place.Hex != past) || loaded.HitPoints != hp - 2)
                throw new InvalidOperationException("Save/load changed the machine's stock, the bottles or the dodged one on the floor.");
            // Emptied: msg 106 and no caps taken; it waits for its restock tick.
            world = Seeded(loaded);
            world.ScriptRandom = (min, max) => min;
            for (int guard = 0; world.NukaStock > 0 && guard < 30; guard++) world.UseItemOnScenery(world.Carried.First(c => c.Source.Header.Pid == caps), machine.Key, false);
            int emptyCaps = world.Carried.Where(c => c.Source.Header.Pid == caps).Sum(c => c.Quantity);
            var empty = world.UseItemOnScenery(world.Carried.First(c => c.Source.Header.Pid == caps), machine.Key, false);
            if (world.NukaStock != 0 || !empty.Lines.SequenceEqual(new[] { Msg(106) }) || world.Carried.Where(c => c.Source.Header.Pid == caps).Sum(c => c.Quantity) != emptyCaps)
                throw new InvalidOperationException("The empty machine did not refuse the caps with message 106.");
            nukaMachine = new { Machine = machine.Key, Reachable = reachable, Restocked = 22, NextRestockWeeks = 2, Good = good.Lines, Dodged = dodged.Lines, Landing = past, Hit = hit.Lines,
                Damage = 2, Empty = Msg(106), Restored = true };
        }

        // KLA-001 slice 38: Vic's door (kivicdor.int, RPU): its trap (noticed, set off, found, disarmed) and its lock (picked
        // once for XP, locked again by start at every load).
        object? vicDoor = null;
        if (audited == 5)
        {
            WorldSession Door(out string key, out MapObject source)
            {
                var w = Fresh(PrologueWorldMap.Downtown);
                var pair = w.Current.Doors.TemplateDoors.Single(p => p.Value.Script.Program == TemplateDoorProfile.VicDoorProgram);
                key = pair.Key; source = w.Current.Map.FindObject(key)!;
                if (!pair.Value.Locked || !pair.Value.TrapArmed || !w.Current.Doors.Get(key)!.IsLocked) throw new InvalidOperationException("Vic's door did not start locked and trapped.");
                if (!WalkNextTo(w, source.Header.Tile)) throw new InvalidOperationException("No route beside Vic's door.");
                return w;
            }
            string Msg(int id) => profile.Message(13, id);
            WorldSession Reload(WorldSession w)
            {
                saves++;
                return Seeded(WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(w.Capture(catalog.Source.Sha256))),
                    catalog.Source.Sha256, w.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile));
            }
            // Using it with a failed Traps roll sets the trap off: 10..20 damage, the trap spent, the door still locked.
            var boom = Door(out string key, out MapObject door);
            boom.ScriptRandom = (min, max) => max;
            int hp = boom.HitPoints;
            var toggled = boom.Current.Doors.Toggle(key, boom.Location.Hex, door.Header.Elevation, false);
            var boomLines = boom.TakeDoorLines();
            int damage = hp - boom.HitPoints;
            if (toggled != DoorUseStatus.Ready || damage != 20 || boomLines.Single() != Msg(166) + 20 + Msg(167)
                || boom.Current.Doors.TemplateDoors[key].TrapArmed || !boom.Current.Doors.Get(key)!.IsLocked || boom.Current.Doors.Get(key)!.IsOpen)
                throw new InvalidOperationException($"Vic's trap: {toggled}, {damage} damage: {string.Join(" | ", boomLines)}.");
            if (boom.Current.Doors.Toggle(key, boom.Location.Hex, door.Header.Elevation, false) != DoorUseStatus.Locked)
                throw new InvalidOperationException("Vic's door did not say locked once its trap was spent.");
            boom = Reload(boom);
            if (boom.Current.Doors.TemplateDoors[key].TrapArmed || boom.HitPoints != hp - 20) throw new InvalidOperationException("Save/load re-armed Vic's trap or healed the dude.");
            // A passed roll notices it: msg 204, the trap still armed.
            var notice = Door(out _, out _);
            notice.ScriptRandom = (min, _) => min;
            if (notice.Current.Doors.Toggle(key, notice.Location.Hex, door.Header.Elevation, false) != DoorUseStatus.Ready
                || !notice.TakeDoorLines().SequenceEqual(new[] { Msg(204) }) || !notice.Current.Doors.TemplateDoors[key].TrapArmed || notice.HitPoints != hp)
                throw new InvalidOperationException("Noticing Vic's trap changed more than message 204.");
            // The Traps skill: finds it (25 XP once), then disarms it; afterwards there is nothing to find.
            var disarm = Door(out _, out _);
            disarm.ScriptRandom = (min, _) => min;
            int xp = disarm.Experience;
            var found = disarm.UseTrapsOnDoor(key, false);
            var disarmed = disarm.UseTrapsOnDoor(key, false);
            var nothing = disarm.UseTrapsOnDoor(key, false);
            if (found.Lines.First() != Msg(194) || found.Experience != 25 || disarmed.Lines.Single() != Msg(196) || disarmed.Experience != 0
                || nothing.Lines.Single() != Msg(195) || disarm.Current.Doors.TemplateDoors[key].TrapArmed || disarm.Experience != xp + 25)
                throw new InvalidOperationException($"Vic's trap with the Traps skill: {string.Join(" | ", found.Lines.Concat(disarmed.Lines).Concat(nothing.Lines))}.");
            // Lockpick at -20: unlocked with 45 XP once; a load locks it again (start), and a second pick gives no XP.
            int beforePick = disarm.Experience;
            var picked = disarm.Current.Doors.UseLockpick(key, disarm.Location.Hex, door.Header.Elevation, false, request =>
                request.Modifier == -20 ? SkillRollOutcome.Success : throw new InvalidOperationException($"Vic's lock rolled at {request.Modifier}."));
            if (picked.ExperienceAwarded != 45 || disarm.Experience != beforePick + 45 || disarm.Current.Doors.Get(key)!.IsLocked
                || disarm.Current.Doors.Toggle(key, disarm.Location.Hex, door.Header.Elevation, false) != DoorUseStatus.Ready || !disarm.Current.Doors.Get(key)!.IsOpen)
                throw new InvalidOperationException($"Picking Vic's lock: {picked.Status} XP {picked.ExperienceAwarded}.");
            disarm.Current.Doors.Toggle(key, disarm.Location.Hex, door.Header.Elevation, false);
            var loaded = Reload(disarm);
            if (!loaded.Current.Doors.Get(key)!.IsLocked || loaded.Current.Doors.TemplateDoors[key].TrapArmed || loaded.Experience != beforePick + 45)
                throw new InvalidOperationException("A load did not lock Vic's door again, or changed its trap or the XP.");
            var again = loaded.Current.Doors.UseLockpick(key, loaded.Location.Hex, door.Header.Elevation, false, _ => SkillRollOutcome.Success);
            if (again.ExperienceAwarded != 0 || loaded.Experience != beforePick + 45 || loaded.Current.Doors.Get(key)!.IsLocked)
                throw new InvalidOperationException("Picking Vic's door again gave XP again.");
            vicDoor = new { Door = key, door.Header.Tile, SetOff = new { Damage = damage, Line = boomLines.Single() }, Noticed = Msg(204),
                Found = 25, Disarmed = Msg(196), Picked = 45, RelockedOnLoad = true, Restored = true };
        }

        // ktsmoke.int: Downtown's one spatial (a closed room with a stove); walking in shows message 100 of list 740 once
        // (LVAR 0), also after a save.
        object? woodsmoke = null;
        if (audited == 5)
        {
            var w = Fresh(PrologueWorldMap.Downtown);
            if (w.KlamathTriggerSpatials is not [{ Elevation: 0, Radius: > 0 } smoke])
                throw new InvalidOperationException($"Expected one ktsmoke spatial in Downtown, found {w.KlamathTriggerSpatials.Count}.");
            string line = profile.Message(KlamathTrigger.MessageList, KlamathTrigger.Message);
            int[] room = Enumerable.Range(0, 40000).Where(h => FalloutGrid.Distance(h, smoke.Tile) <= smoke.Radius && w.Current.Doors.Navigation(0).Walkable(h)).ToArray();
            string[] Enter(WorldSession at, int[] targets) => WalkTo(at, targets) && at.EnterTriggerHex() ? at.TakeTriggerLines() : at.TakeTriggerLines();
            if (line.StartsWith("[msg", StringComparison.Ordinal) || room.Length < 2) throw new InvalidOperationException("ktsmoke has no line or no floor.");
            if (Enter(w, room) is not [{ } smelled] || smelled != line || !room.Contains(w.Location.Hex))
                throw new InvalidOperationException($"Walking into the woodsmoke room showed [{(room.Contains(w.Location.Hex) ? "" : "not reached")}].");
            int first = w.Location.Hex;
            if (Enter(w, room.Where(h => h != first).ToArray()).Length != 0) throw new InvalidOperationException("ktsmoke showed its line twice.");
            saves++;
            var loaded = Seeded(WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(w.Capture(catalog.Source.Sha256))),
                catalog.Source.Sha256, w.InitialMap, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile));
            if (Enter(loaded, new[] { first }).Length != 0) throw new InvalidOperationException("After save/load ktsmoke showed its line again.");
            woodsmoke = new { smoke.Sid, smoke.Tile, smoke.Radius, Reached = first, Line = line, Once = true, RepeatedAfterLoad = false };
        }

        // zswsign.int: Downtown's Wanted Signs show only with GVAR 1 (childkiller) >= 2 or karma <= -500, as map_enter_p_proc
        // sets them; a later entry evaluates them again.
        object? wantedSigns = null;
        if (audited == 5)
        {
            WorldSession With(params (int Index, int Value)[] globals)
            {
                var start = Fresh(PrologueWorldMap.Downtown).Capture(catalog.Source.Sha256);
                var script = start.Script ?? throw new InvalidOperationException("The Downtown save lacks its script state.");
                var fixture = start with { Script = script with { Globals = script.Globals.Where(g => globals.All(f => f.Index != g.Index))
                    .Concat(globals.Select(f => new SavedScriptVar(f.Index, f.Value))).ToArray() } };
                return Seeded(WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(fixture)),
                    catalog.Source.Sha256, PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile));
            }
            var fresh = Fresh(PrologueWorldMap.Downtown);
            MapObject[] signs = fresh.Current.Map.AllObjects.Where(o => fresh.Current.Map.FindScriptBinding(o.Header.Sid)?.Program.Path == KlamathSign.Program).ToArray();
            bool Shown(WorldSession w) => signs.All(o => (w.EffectiveObject(PrologueWorldMap.Downtown, o).Header.Flags & HexNavigation.Hidden) == 0);
            bool Hidden(WorldSession w) => signs.All(o => (w.EffectiveObject(PrologueWorldMap.Downtown, o).Header.Flags & HexNavigation.Hidden) != 0);
            if (signs.Length != 2 || !Hidden(fresh)) throw new InvalidOperationException($"Downtown's {signs.Length} Wanted Signs did not start hidden.");
            var nearlyEvil = With((KlamathSign.KarmaGlobal, -499));
            var evil = With((KlamathSign.KarmaGlobal, -500));
            var childkiller = With((KlamathSign.ChildkillerGlobal, 2));
            if (!Hidden(nearlyEvil) || !Shown(evil) || !Shown(childkiller) || !Hidden(With((KlamathSign.ChildkillerGlobal, 1))))
                throw new InvalidOperationException("The Wanted Signs did not follow karma -500 and GVAR 1 >= 2.");
            if (evil.LoadMapFromScript(PrologueWorldMap.Mall).Status != ExitStatus.Ready || evil.LoadMapFromScript(PrologueWorldMap.Downtown).Status != ExitStatus.Ready
                || !Shown(evil))
                throw new InvalidOperationException("Entering Downtown again hid the Wanted Signs of an evil dude.");
            wantedSigns = new { Signs = signs.Select(o => o.Header.Tile).ToArray(), HiddenAtStart = true, KarmaShown = -500, ChildkillerShown = 2 };
        }

        // KLA-001: each Klamath map's map_update_p_proc, run by MapLight on its own bytecode: per month group and elevation,
        // the minutes where the light level changes. Fails if a pinned script is missing or leaves the light subset.
        object? mapLight = null;
        if (audited == 5 && profile.ReadProgram is { } readLight)
        {
            var schedules = new List<object>();
            foreach (var (map, pinned) in MapLight.Scripts.OrderBy(p => p.Key))
            {
                IntProgram program = readLight(pinned.Program);
                if (program.Source.Size != pinned.Size || program.Source.Sha256 != pinned.Sha256)
                    throw new InvalidOperationException($"{pinned.Program} is not the pinned RPU copy.");
                foreach (int elevation in new[] { 0, 1 })
                {
                    var byMonth = new Dictionary<string, List<int>>();
                    for (int month = 1; month <= 12; month++)
                    {
                        var changes = new List<string>();
                        int? last = null;
                        for (int minute = 0; minute < 1440; minute++)
                        {
                            int hour = minute / 60 * 100 + minute % 60;
                            int level = MapLight.Run(program, month, hour, elevation)
                                ?? throw new InvalidOperationException($"{pinned.Program} map_update_p_proc set no light at month {month}, {hour:D4}.");
                            if (level != last) { changes.Add($"{hour:D4}={level}"); last = level; }
                        }
                        string key = string.Join(" ", changes);
                        if (!byMonth.TryGetValue(key, out var months)) byMonth[key] = months = new List<int>();
                        months.Add(month);
                    }
                    schedules.Add(new { Map = map, Elevation = elevation, Schedules = byMonth.Select(p => new { Months = p.Value, Changes = p.Key }).ToArray() });
                }
            }
            // The session: Downtown at the start (25 July, 08:24) is in full daylight; a save fourteen hours later (22:24) is
            // at night, level 49, and keeps 49/100 of CE's intensity range; the Rat Caves are always at 49 and keep all.
            var morning = Fresh(PrologueWorldMap.Downtown);
            var startSave = morning.Capture(catalog.Source.Sha256);
            var nightSave = startSave with { Combat = startSave.Combat! with { GameTime = CriticalRules.GameStartTicks + 14 * 36000 } };
            var night = Seeded(WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(nightSave)),
                catalog.Source.Sha256, PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile));
            saves++;
            var caves = Fresh(11);
            if (morning.MapLightLevel != 100 || morning.MapLightFactor != 1f || night.MapLightLevel != 49
                || Math.Abs(night.MapLightFactor - MapLight.Intensity(49)) > 1e-6f || caves.MapLightLevel != 49 || caves.MapLightFactor != 1f)
                throw new InvalidOperationException($"Klamath light: morning {morning.MapLightLevel}/{morning.MapLightFactor}, night {night.MapLightLevel}/{night.MapLightFactor}, caves {caves.MapLightLevel}/{caves.MapLightFactor}.");
            mapLight = new { Start = new { Month = MapLight.Month(CriticalRules.GameStartTicks), Hour = MapLight.Hour(CriticalRules.GameStartTicks) },
                Night = MapLight.Intensity(49), Day = MapLight.Intensity(100), Cavern = MapLight.Intensity(50),
                Session = new { MorningLevel = 100, NightLevel = 49, NightFactor = night.MapLightFactor, CavesFactor = 1f }, Maps = schedules };
        }

        object? ambient = null;
        if (KlamathTownsfolk.Programs.All(p => profile.Program(p) != null))
        {
            var dice = new SeededCombatRandom(20261125);
            string[] Pass(WorldSession world, int minutes, Func<bool>? until = null)
            {
                var moved = new HashSet<string>(StringComparer.Ordinal);
                for (int t = 0; t < minutes * 600 && until?.Invoke() != true; t += 10)
                    foreach (string key in world.AdvanceTime(10, dice).Wandered) moved.Add(key);
                return moved.OrderBy(k => k, StringComparer.Ordinal).ToArray();
            }
            MapObject[] Speakers(WorldSession world, string program)
            {
                var sids = world.Current.Map.ScriptBindings.Where(b => string.Equals(b.Program.Path, program, StringComparison.OrdinalIgnoreCase)).Select(b => b.Sid).ToHashSet();
                return world.Current.Map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid))
                    .Select(o => world.EffectiveObject(world.CurrentMap, o)).ToArray();
            }
            int Tile(WorldSession world, string key) => world.EffectiveObject(world.CurrentMap, world.Current.Map.AllObjects.First(o => o.Key == key)).Header.Tile;
            var strolls = new List<object>();
            object? duntonDay = null;
            foreach (int mapId in new[] { PrologueWorldMap.Downtown, PrologueWorldMap.Mall })
            {
                var world = Fresh(mapId);
                // AI audit priority 8: Downtown's Duntons (their day between 18100 and 17926) and Torr (around 23893) walk too.
                var walkers = new[] { KlamathTownsfolk.Citizen, KlamathTownsfolk.Yellow, KlamathTownsfolk.Child, KlamathMerchants.DuntonProgram, KlamathMerchants.TorrProgram }
                    .SelectMany(p => Speakers(world, p).Select(o => (Program: p, o.Key, From: o.Header.Tile))).ToArray();
                // Slice 27: the Mall's zclrat rodents also walk on their own timers (WorldWander, checked by the travel report).
                var rats = Speakers(world, "scripts/zclrat.int").Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
                string[] moved = Pass(world, 30).Where(k => !rats.Contains(k)).ToArray();
                var stopped = walkers.Select(w => (w.Program, w.Key, w.From, To: Tile(world, w.Key))).ToArray();
                string ProgramOf(string key) => world.Current.Map.ScriptBindings.FirstOrDefault(b => b.Sid == world.Current.Map.AllObjects.First(o => o.Key == key).Header.Sid)?.Program.Path ?? "none";
                if (moved.Any(k => walkers.All(w => w.Key != k)))
                    throw new InvalidOperationException($"Someone other than the citizens, the children, Yellow, the Duntons and Torr strolled on map {mapId}: {string.Join(",", moved.Where(k => walkers.All(w => w.Key != k)).Select(ProgramOf))}.");
                // Morning (the game starts at 08:00): the Duntons end in the 18100 area; Torr within 7 (+1 for a blocked hex) of 23893.
                if (mapId == PrologueWorldMap.Downtown)
                {
                    var duntonsMorning = stopped.Where(s => s.Program == KlamathMerchants.DuntonProgram).ToArray();
                    var torrs = stopped.Where(s => s.Program == KlamathMerchants.TorrProgram).ToArray();
                    if (duntonsMorning.Length != 2 || duntonsMorning.Any(d => KlamathDuntons.Area(d.To) != 2)
                        || torrs.Any(t => t.From != t.To && FalloutGrid.Distance(t.To, KlamathAmbient.TorrAnchor) > KlamathAmbient.StepsMax + 1))
                        throw new InvalidOperationException($"Duntons/Torr diverged: {string.Join(",", duntonsMorning.Select(d => $"{d.From}->{d.To}"))} / {string.Join(",", torrs.Select(t => $"{t.From}->{t.To}"))}.");
                    // 22:00: the evening area around 17926.
                    var evening = Fresh(mapId);
                    var late = evening.Capture(catalog.Source.Sha256);
                    late = late with { Combat = late.Combat! with { GameTime = CriticalRules.GameStartTicks + 14 * 36000 } };
                    evening = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(late)),
                        catalog.Source.Sha256, mapId, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                    Pass(evening, 10);
                    // The evening area is the Golden Gecko's floor: the run there crosses the two closed zimtldor doors, which
                    // the Duntons open on the way as CE's _obj_use_door does (template doors with the trap off fall to the
                    // engine's default use, DoorSession.CritterCanOpen), and the doors stay open.
                    var nightRoutes = duntonsMorning.Select(d => (d.Key, Tile: Tile(evening, d.Key))).ToArray();
                    if (nightRoutes.Any(r => KlamathDuntons.Area(r.Tile) != 1))
                        throw new InvalidOperationException($"The Duntons did not go to the 17926 area after 16:00: {string.Join(" ", nightRoutes.Select(r => r.Tile))}.");
                    var closedAtStart = Fresh(mapId).Current.Doors;
                    var openedDoors = evening.Current.Map.AllObjects.Where(o => evening.Current.Doors.Get(o.Key) is { IsOpen: true }
                        && closedAtStart.Get(o.Key) is { IsOpen: false }).Select(o => evening.Current.Doors.Get(o.Key)!).ToArray();
                    // The Duntons' route from the counter crosses the zimtldor doors at 19100 and 19124 (other townsfolk open the
                    // doors on their own strolls too, the same rule).
                    string? Program(DoorState d) => evening.Current.Map.ScriptBindings.FirstOrDefault(b => b.Sid == d.Source.Header.Sid)?.Program.Path;
                    if (new[] { 19100, 19124 }.Any(t => !openedDoors.Any(d => d.Source.Header.Tile == t && Program(d) == "scripts/zimtldor.int")))
                        throw new InvalidOperationException($"The Duntons did not open the zimtldor doors on their way: {string.Join(",", openedDoors.Select(d => d.Source.Header.Tile))}.");
                    var duntonsNight = nightRoutes.Select(r => r.Tile).ToArray();
                    int evenLocal = evening.ScriptVariable(IntVariableScope.ScriptLocal, KlamathDuntons.TargetVariable, PrologueWorldMap.Downtown,
                        evening.Current.Map.AllObjects.First(o => o.Key == duntonsMorning[0].Key).Header.Sid);
                    if (KlamathDuntons.Area(evenLocal) != 1 && FalloutGrid.Distance(evenLocal, KlamathDuntons.Evening) > KlamathDuntons.RunMax)
                        throw new InvalidOperationException($"gettarget did not aim at 17926 after 16:00: LVAR 5 = {evenLocal}.");
                    // trespass.int (KlamathTrespass): the spatial behind the Duntons' counter turns MVAR 17 on for 3 seconds; a
                    // Dunton in the 18100 area that sees the dude then raises the alarm (line 600, GVAR 204 = 1). stuff.int sits
                    // on the store's shelves, a scripted container the remake does not open (ScriptRequired), so it never signals.
                    WorldSession Copy(WorldSession source) => WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps,
                        CheckpointFile.Decode(CheckpointFile.Encode(source.Capture(catalog.Source.Sha256))), catalog.Source.Sha256, mapId,
                        runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                    int Alarm(WorldSession w) => w.ScriptVariable(IntVariableScope.Map, KlamathDuntons.AlarmVariable, mapId);
                    if (world.TrespassSpatials is not [{ Tile: 18093, Elevation: 0, Radius: 2 } spatial]
                        || world.TrespassStuff is not [{ Header.Pid: 151 } shelves] || world.Current.Items.ContainerStatus(shelves.Key) != ItemTakeStatus.Ready)
                        throw new InvalidOperationException($"trespass/stuff moved: {string.Join(",", world.TrespassSpatials)} / {string.Join(",", world.TrespassStuff.Select(o => o.Header.Tile))}.");
                    int[] inside = Enumerable.Range(0, 40000).Where(t => FalloutGrid.Distance(t, spatial.Tile) <= spatial.Radius).ToArray();
                    // The spatial is the Duntons' storeroom, behind the locked door at 17896: the dude picks it (a success, as a
                    // player would after some tries) and walks in.
                    bool BreakIn(WorldSession w)
                    {
                        var storeDoor = w.Current.Map.AllObjects.First(o => o.Header.Tile == 17896 && w.Current.Doors.Get(o.Key) != null);
                        if (!WalkNextTo(w, storeDoor.Header.Tile)) return false;
                        if (w.Current.Doors.Get(storeDoor.Key)!.IsLocked
                            && w.Current.Doors.UseLockpick(storeDoor.Key, w.Location.Hex, 0, false, _ => SkillRollOutcome.Success).Status != DoorUseStatus.Ready) return false;
                        if (!w.Current.Doors.Get(storeDoor.Key)!.IsOpen && w.Current.Doors.Toggle(storeDoor.Key, w.Location.Hex, 0, false) != DoorUseStatus.Ready) return false;
                        return WalkTo(w, inside);
                    }
                    var caught = Copy(world);
                    caught.TakeTownsfolkLines();
                    if (!BreakIn(caught) || Alarm(caught) != 0) throw new InvalidOperationException($"The dude did not reach the trespass spatial: at {caught.Location.Hex}.");
                    caught.EnterTriggerHex();
                    if (Alarm(caught) != 1) throw new InvalidOperationException("The trespass spatial did not set MVAR 17.");
                    var alarmLines = new List<string>();
                    // Whether a Dunton is looking within the 3 seconds depends on where their strolls left them (one random
                    // stream for every script, as in CE): the dude keeps moving inside the storeroom, each step onto a hex of
                    // the spatial signalling again (spatial_p_proc), for up to a minute.
                    int[] room = inside.Where(t => caught.Current.Doors.Navigation(0).Walkable(t)).ToArray();
                    for (int step = 0; step < 20 && caught.ScriptVariable(IntVariableScope.GameGlobal, KlamathDuntons.HostileGlobal) != 1; step++)
                    {
                        if (step > 0)
                        {
                            caught.Current.Travel.Arrive(new(mapId, 0, room[step % room.Length], 0));
                            caught.EnterTriggerHex();
                        }
                        for (int t = 0; t < KlamathTrespass.SignalTicks && caught.ScriptVariable(IntVariableScope.GameGlobal, KlamathDuntons.HostileGlobal) != 1; t += 10)
                        {
                            caught.AdvanceTime(10, dice);
                            alarmLines.AddRange(caught.TakeTownsfolkLines());
                        }
                    }
                    Pass(caught, 1);
                    alarmLines.AddRange(caught.TakeTownsfolkLines());
                    string alarmText = profile.Message(KlamathDuntons.AlarmList, KlamathDuntons.AlarmMessage);
                    if (caught.ScriptVariable(IntVariableScope.GameGlobal, KlamathDuntons.HostileGlobal) != 1 || Alarm(caught) != 0 || !alarmLines.Contains(alarmText))
                        throw new InvalidOperationException($"The Duntons did not raise the alarm on the trespasser: GVAR 204 {caught.ScriptVariable(IntVariableScope.GameGlobal, KlamathDuntons.HostileGlobal)}, MVAR 17 {Alarm(caught)}.");
                    // The store's shelves (stuff.int): opening them next to them runs use_p_proc, the same 3-second signal; the
                    // Duntons at the counter see the dude and raise the alarm. Taking the jerky still works (no override).
                    var shopper = Copy(world);
                    shopper.TakeTownsfolkLines();
                    if (!WalkNextTo(shopper, shelves.Header.Tile) || shopper.UseContainer(shelves.Key, false) != ItemTakeStatus.Ready || Alarm(shopper) != 1)
                        throw new InvalidOperationException($"Opening the stuff.int shelves did not signal: at {shopper.Location.Hex}, {shopper.Current.Items.ContainerStatus(shelves.Key)}, MVAR 17 {Alarm(shopper)}.");
                    var jerky = shopper.Current.Items.Contents(shelves.Key).Single(i => i.Quantity > 0);
                    if (shopper.TakeItem(shelves.Key, jerky.Source.Key, 1, false) != ItemTakeStatus.Ready || jerky.Source.Header.Pid != 284)
                        throw new InvalidOperationException("The jerky on the stuff.int shelves could not be taken.");
                    var shopperLines = new List<string>();
                    Pass(shopper, 1, () => { shopperLines.AddRange(shopper.TakeTownsfolkLines()); return shopper.ScriptVariable(IntVariableScope.GameGlobal, KlamathDuntons.HostileGlobal) == 1; });
                    shopperLines.AddRange(shopper.TakeTownsfolkLines());
                    bool shelvesAlarm = shopper.ScriptVariable(IntVariableScope.GameGlobal, KlamathDuntons.HostileGlobal) == 1 && shopperLines.Contains(alarmText);
                    if (!shelvesAlarm) throw new InvalidOperationException("The Duntons did not see the dude at their shelves.");
                    var shelvesSaved = Copy(shopper);
                    int Left(WorldSession w) => w.Current.Items.Contents(shelves.Key).Where(c => c.Source.Key == jerky.Source.Key).Sum(c => c.Quantity);
                    if (Left(shopper) != jerky.Quantity - 1 || Left(shelvesSaved) != jerky.Quantity - 1 || !shelvesSaved.Current.Items.Carried.Any(c => c.Source.Key == jerky.Source.Key))
                        throw new InvalidOperationException($"A save did not keep the jerky taken from the shelves: {jerky.Quantity} -> {Left(shopper)} / {Left(shelvesSaved)}.");
                    // At night the Duntons are at the bar: the switch goes off after 3 seconds with no alarm; a save with it on
                    // loads with a full timer.
                    var unseen = Copy(evening);
                    if (!BreakIn(unseen)) throw new InvalidOperationException($"The dude did not reach the trespass spatial at night: at {unseen.Location.Hex}.");
                    unseen.EnterTriggerHex();
                    var reloaded = Copy(unseen);
                    int litAfterLoad = Alarm(reloaded);
                    foreach (var w in new[] { unseen, reloaded })
                    {
                        w.AdvanceTime(20, dice);
                        if (Alarm(w) != 1) throw new InvalidOperationException("MVAR 17 went off before 3 seconds.");
                        w.AdvanceTime(10, dice);
                        if (Alarm(w) != 0 || w.ScriptVariable(IntVariableScope.GameGlobal, KlamathDuntons.HostileGlobal) != 0)
                            throw new InvalidOperationException($"MVAR 17 did not go off after 3 seconds at night ({Alarm(w)}).");
                    }
                    var trespass = new { Spatial = $"{spatial.Tile}/r{spatial.Radius}", Shelves = shelves.Header.Tile, ShelvesAlarm = shelvesAlarm, AlarmLine = alarmText,
                        Hostile = 1, NightOffAfterTicks = KlamathTrespass.SignalTicks, LitAfterLoad = litAfterLoad };
                    duntonDay = new { Morning = duntonsMorning.Select(d => d.To).ToArray(), Night = duntonsNight, NightTarget = evenLocal, Trespass = trespass,
                        OpenedDoors = openedDoors.Select(d => $"PID {d.Source.Header.Pid:X8} hex {d.Source.Header.Tile} {Program(d) ?? "unscripted"}").ToArray(), Torr = torrs.Select(t => $"{t.From}->{t.To}").ToArray() };
                }
                if (!stopped.Any(s => s.From != s.To)
                    || walkers.Any(w => w.Program == KlamathTownsfolk.Yellow) && !stopped.Any(s => s.Program == KlamathTownsfolk.Yellow && s.From != s.To))
                    throw new InvalidOperationException($"The townsfolk of map {mapId} did not stroll in 30 minutes.");
                var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
                    catalog.Source.Sha256, mapId, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                if (stopped.Any(s => Tile(loaded, s.Key) != s.To))
                    throw new InvalidOperationException($"Save/load moved the townsfolk of map {mapId} back.");
                saves++;
                strolls.Add(new { Map = mapId, Walkers = walkers.Length, Moved = stopped.Count(s => s.From != s.To),
                    YellowMoved = stopped.Count(s => s.Program == KlamathTownsfolk.Yellow && s.From != s.To),
                    ChildrenMoved = stopped.Count(s => s.Program == KlamathTownsfolk.Child && s.From != s.To) });
            }

            var remarks = new List<object>();
            foreach (string program in new[] { KlamathTownsfolk.BarGirl, KlamathTownsfolk.BuckhornCustomer, KlamathTownsfolk.GoldenGeckoCustomer })
            {
                var world = Fresh(PrologueWorldMap.Downtown);
                var speaker = Speakers(world, program).FirstOrDefault(o => WalkNextTo(world, o.Header.Tile))
                    ?? throw new InvalidOperationException($"No route next to any {program} speaker.");
                var own = Speakers(world, program).Select(o => o.Key).ToHashSet();
                var heard = new List<(string Speaker, string Line)>();
                Pass(world, 60, () => { heard.AddRange(world.TakeTownsfolkRemarks()); return heard.Any(h => own.Contains(h.Speaker)); });
                if (!heard.Any(h => own.Contains(h.Speaker))) throw new InvalidOperationException($"Next to {speaker.Key} ({program}) the dude heard nothing in an hour.");
                var remark = heard.First(h => own.Contains(h.Speaker));
                // The same float_msg is queued as a balloon over the head of whoever floated it.
                var balloon = world.TakeScriptFloats().FirstOrDefault(f => f.Speaker == remark.Speaker && remark.Line.Contains(f.Text, StringComparison.Ordinal))
                    ?? throw new InvalidOperationException($"{remark.Speaker} ({program}) floated \"{remark.Line}\" without a balloon.");
                remarks.Add(new { Program = program, Speaker = remark.Speaker, Line = remark.Line, BalloonColor = balloon.Color });
            }

            if (bathPath == null || sallyKey == null) throw new InvalidOperationException("No path of Sally's talk set MVAR 16.");
            WorldSession AfterSally()
            {
                var world = Funded(PrologueWorldMap.Downtown);
                var view = world.BeginScriptTalk(sallyKey, false)!;
                foreach (int choice in bathPath)
                    if (choice == Again && view.Stop == IntDialogueStop.Halted) view = world.BeginScriptTalk(sallyKey, false)!;
                    else if (view.Open) view = world.ChooseScriptTalk(choice)!;
                if (view.Stop != IntDialogueStop.Halted || world.ScriptVariable(IntVariableScope.Map, 16, PrologueWorldMap.Downtown) != 1)
                    throw new InvalidOperationException("Replaying Sally's path did not leave MVAR 16 set.");
                return world;
            }
            object rating;
            {
                var world = AfterSally();
                var girl = Speakers(world, KlamathTownsfolk.BarGirl).FirstOrDefault(o => WalkNextTo(world, o.Header.Tile))
                    ?? throw new InvalidOperationException("No route next to a bath girl after Sally's talk.");
                var heard = new List<string>();
                Pass(world, 10, () => { heard.AddRange(world.TakeTownsfolkLines());
                    return world.ScriptVariable(IntVariableScope.Map, 16, PrologueWorldMap.Downtown) == 0; });
                heard.AddRange(world.TakeTownsfolkLines());
                if (world.ScriptVariable(IntVariableScope.Map, 16, PrologueWorldMap.Downtown) != 0 || heard.Count == 0)
                    throw new InvalidOperationException("The bath girl did not rate the dude after Sally's talk.");
                var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
                    catalog.Source.Sha256, PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                if (loaded.ScriptVariable(IntVariableScope.Map, 16, PrologueWorldMap.Downtown) != 0) throw new InvalidOperationException("Save/load brought MVAR 16 back.");
                saves++;
                rating = new { Sally = sallyKey, Path = bathPath, Girl = girl.Key, Line = heard[0], Cleared = true };
            }
            // KLA-001 slice 24: kchild by the town's opinion (GVAR 48). At 0 (the start) a child the dude steps next to runs
            // farther off and floats Node901 there; at 10 (a fixture, as after Sulik's debt is paid) it floats Node903 next to
            // him and, once he walks 8 hexes away, runs back next to him and floats again; a save keeps where it stopped.
            string Kid(WorldSession world, List<(string Speaker, string Line)> heard, string key, int minutes)
            {
                Pass(world, minutes, () => { heard.AddRange(world.TakeTownsfolkRemarks()); return heard.Any(h => h.Speaker == key); });
                var line = heard.FirstOrDefault(h => h.Speaker == key).Line;
                heard.Clear();
                return line;
            }
            var kids = Speakers(Fresh(PrologueWorldMap.Downtown), KlamathTownsfolk.Child).Select(o => o.Key).ToArray();
            if (kids.Length == 0) throw new InvalidOperationException("Downtown has no kchild critter.");
            object? wary = null;
            foreach (string key in kids)
            {
                var world = Fresh(PrologueWorldMap.Downtown);
                if (!WalkNextTo(world, Tile(world, key))) continue;
                int from = Tile(world, key);
                var heard = new List<(string Speaker, string Line)>();
                if (Kid(world, heard, key, 10) is not { } line) continue;
                int to = Tile(world, key);
                if (FalloutGrid.Distance(to, world.Location.Hex) < KlamathAmbient.WaryDistance)
                    throw new InvalidOperationException($"The wary child {key} floated without keeping away.");
                wary = new { Child = key, From = from, To = to, Distance = FalloutGrid.Distance(to, world.Location.Hex), Line = line };
                break;
            }
            if (wary == null) throw new InvalidOperationException("No child kept away from the dude at GVAR 48 = 0.");

            const int liked = 10;
            WorldSession Liked()
            {
                var start = Fresh(PrologueWorldMap.Downtown).Capture(catalog.Source.Sha256);
                var script = start.Script ?? throw new InvalidOperationException("The Downtown save lacks its script state.");
                var fixture = start with { Script = script with { Globals = script.Globals.Where(g => g.Index != KlamathAmbient.ReputationGlobal)
                    .Append(new SavedScriptVar(KlamathAmbient.ReputationGlobal, liked)).ToArray() } };
                return Seeded(WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(fixture)),
                    catalog.Source.Sha256, PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile));
            }
            object? follows = null;
            foreach (string key in kids)
            {
                var world = Liked();
                if (world.ScriptVariable(IntVariableScope.GameGlobal, KlamathAmbient.ReputationGlobal) != liked
                    || !WalkNextTo(world, Tile(world, key))) continue;
                var heard = new List<(string Speaker, string Line)>();
                if (Kid(world, heard, key, 10) is not { } first) continue;
                int near = Tile(world, key);
                if (!WalkTo(world, Enumerable.Range(0, 6).Select(d => OriginalPathfinder.TileInDirection(near, d, 8)).ToArray())) continue;
                int left = world.Location.Hex;
                if (Kid(world, heard, key, 10) is not { } second) continue;
                int caught = Tile(world, key);
                if (caught == near || FalloutGrid.Distance(caught, left) > KlamathAmbient.NearDistance)
                    throw new InvalidOperationException($"The child {key} floated again without running after the dude.");
                var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
                    catalog.Source.Sha256, PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                if (Tile(loaded, key) != caught) throw new InvalidOperationException("Save/load moved the following child back.");
                saves++;
                follows = new { Child = key, Reputation = liked, First = first, Near = near, DudeLeftTo = left, Caught = caught,
                    Distance = FalloutGrid.Distance(caught, left), Second = second };
                break;
            }
            if (follows == null) throw new InvalidOperationException("No child tagged along at GVAR 48 = 10.");

            // Jenny: after Sally's path leaves MVAR 16 set, stepping within 3 hexes opens her talk on its own
            // (dialogue_system_enter); her talk_p_proc clears MVAR 16, so she does not ask again.
            object jennyTalk;
            {
                var world = AfterSally();
                var jenny = Speakers(world, KlamathTownsfolk.Jenny).FirstOrDefault(o => WalkNextTo(world, o.Header.Tile))
                    ?? throw new InvalidOperationException("No route next to Jenny after Sally's talk.");
                Pass(world, 10, () => world.TownsfolkTalkRequest != null);
                if (world.TakeTownsfolkTalkRequest() != jenny.Key) throw new InvalidOperationException("Jenny did not open her talk after Sally's.");
                var view = world.BeginScriptTalk(jenny.Key, false) ?? throw new InvalidOperationException("Jenny's requested talk did not begin.");
                if (!view.Open) throw new InvalidOperationException($"Jenny's requested talk did not open a dialogue ({view.Stop}).");
                string reply = view.Reply;
                int replies = 0;
                for (; replies < 40 && view.Open; replies++) view = world.ChooseScriptTalk(0)!;
                if (view.Stop != IntDialogueStop.Halted || world.ScriptVariable(IntVariableScope.Map, 16, PrologueWorldMap.Downtown) != 0)
                    throw new InvalidOperationException($"Jenny's talk ended {view.Stop} with MVAR 16 = {world.ScriptVariable(IntVariableScope.Map, 16, PrologueWorldMap.Downtown)}.");
                Pass(world, 5);
                if (world.TownsfolkTalkRequest != null) throw new InvalidOperationException("Jenny asked to talk again with MVAR 16 cleared.");
                jennyTalk = new { Jenny = jenny.Key, Reply = reply, Choices = replies, Cleared = true };
            }
            ambient = new { Strolls = strolls, DuntonDay = duntonDay, Remarks = remarks, Rating = rating, Children = new { Wary = wary, Follows = follows }, Jenny = jennyTalk };
        }

        // Guided runs: the option that is statically closest to a target procedure (option and call edges of the INT), with
        // up to three conversations in a row, from the funded Downtown session. They report what each target gave.
        var guided = new List<object>();
        if (audited == 5)
            foreach (var (program, target) in new[] { ("scripts/kcsajag.int", "Node950"), ("scripts/kcsajag.int", "Node013"),
                ("scripts/kcdunton.int", "Node009"), ("scripts/kcdunton.int", "Node902"), ("scripts/kcmaida.int", "node020") })
            {
                var code = profile.Program(program)!;
                var distance = StaticDistance(code, target);
                int goal = code.Procedures.First(p => p.Name == target).Index;
                var downtown = Load(PrologueWorldMap.Downtown);
                var sids = downtown.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                foreach (var npc in downtown.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid)).Take(1))
                {
                    var world = Funded(PrologueWorldMap.Downtown);
                    int xp = world.Experience; var start = world.Location; long time = world.GameTime; var route = new List<string>();
                    bool reached = false;
                    for (int talk = 0; talk < 3 && !reached && world.CurrentMap == PrologueWorldMap.Downtown; talk++)
                    {
                        var view = world.BeginScriptTalk(npc.Key, false);
                        for (int step = 0; view is { Open: true } && step < 16; step++)
                        {
                            int pick = view.Stop == IntDialogueStop.AwaitingMessage || view.OptionProcedures.Length == 0 ? 0
                                : Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => route.Count(r => r == code.Procedures[view.OptionProcedures[i]].Name))
                                    .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First();
                            if (view.Stop == IntDialogueStop.AwaitingChoice && pick < view.OptionProcedures.Length)
                            {
                                route.Add(code.Procedures[view.OptionProcedures[pick]].Name);
                                reached |= view.OptionProcedures[pick] == goal;
                            }
                            view = world.ChooseScriptTalk(pick);
                        }
                        if (view?.Stop == IntDialogueStop.Unsupported) throw new InvalidOperationException($"{program} guided to {target}: {view.Problem}");
                        route.Add("|");
                    }
                    bool moved = world.CurrentMap == PrologueWorldMap.Downtown && world.Location.Hex != start.Hex;
                    if (moved)
                    {
                        if (program != "scripts/kcsajag.int" || world.Location.Hex != 15712 || world.GameTime - time < 288000)
                            throw new InvalidOperationException($"{program}: unexpected move to {world.Location} after {target}.");
                        guidedRoom++;
                        Saved(world, "Sajag's room (guided)");
                    }
                    guided.Add(new { Program = program, Target = target, Reached = reached, Experience = world.Experience - xp, Moved = moved,
                        Route = string.Join(" ", route) });
                }
            }

        if (audited == 5)
        {
            // Each merchant's barter request and both Grazing departures must be reachable within the explored paths.
            int Sum(string program, Func<Speaker, int> field) => speakers.Where(s => s.Program == program).Sum(field);
            foreach (string merchant in new[] { "scripts/kcmaida.int", "scripts/kcsajag.int", "scripts/kcslim.int", "scripts/kcdunton.int" })
                if (Sum(merchant, s => s.BarterRequests) == 0) throw new InvalidOperationException($"{merchant}: no gdialog_barter request reached.");
            // Sajag's room (Node950) and the quest XP nodes are gated by state a fresh session lacks (Klamath reputation,
            // 350 caps, quest steps): the guided runs report how far they get; KlamathTests covers move_to itself.
            if (fundedCaps != 101) throw new InvalidOperationException($"The Downtown containers gave {fundedCaps} caps, not 56 + 45.");
            if (Sum("scripts/kcdunton.int", s => s.GrazingLoads) == 0 || Sum("scripts/kctorr.int", s => s.GrazingLoads) == 0)
                throw new InvalidOperationException("A Grazing departure was not reached.");
        }
        // KLA-001 4b: the boxes' restock read from their pinned RPU bytecode, and what the MAP puts in each box.
        var boxes = KlamathMerchants.BoxPrograms.Select(pair =>
        {
            var downtownMap = Load(PrologueWorldMap.Downtown);
            var box = KlamathMerchants.Box(downtownMap, pair.Key);
            BoxRestockScript? restock = null;
            try { restock = KlamathBoxRestock.Match(IntProgram.Read(data.Read(pair.Value))); } catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { }
            if (audited == 5 && restock == null) throw new InvalidOperationException($"{pair.Value}: the restock does not match its audited shape.");
            return new
            {
                Variable = pair.Key, Program = pair.Value, Box = box?.Key, Tile = box?.Header.Tile, Restock = restock?.Items, restock?.PeriodTicks,
                QuestOverlap = restock?.Items.Where(i => restock.QuestPids.Contains(i.Pid)).Select(i => i.Pid).ToArray(),
                MapContents = box?.Inventory.GroupBy(e => e.Object.Header.Pid).ToDictionary(g => g.Key, g => g.Sum(e => e.Quantity)),
            };
        }).ToArray();
        // KLA-001 4b: the restock a new Downtown session runs, then a real trade with each merchant: a guided talk up to its
        // gdialog_barter procedure, the barter screen's market (box goods included), buying one box item, selling it back.
        var trades = new List<object>();
        object? corpseCheck = null, boxPlacement = null, surplusCheck = null;
        object? restocked = null;
        if (audited == 5)
        {
            var start = Fresh(PrologueWorldMap.Downtown);
            var downtownMap = Load(PrologueWorldMap.Downtown);
            restocked = KlamathMerchants.BoxPrograms.Select(pair =>
            {
                var box = KlamathMerchants.Box(downtownMap, pair.Key)!;
                var script = KlamathBoxRestock.Match(IntProgram.Read(data.Read(pair.Value)))!;
                var held = start.ContainerContents(box.Key).GroupBy(i => i.Source.Header.Pid).ToDictionary(g => g.Key, g => g.Sum(i => i.Quantity));
                foreach (var item in script.Items)
                {
                    int have = held.GetValueOrDefault(item.Pid);
                    if (have != 0 && (have < item.Min || have > item.Max) || have == 0 && item.Chance == 100 && item.Min > 0)
                        throw new InvalidOperationException($"{pair.Value}: PID {item.Pid} restocked to {have}, outside {item.Min}..{item.Max} at {item.Chance}%.");
                }
                int next = start.ScriptVariable(IntVariableScope.ScriptLocal, KlamathBoxRestock.NextRestockLocal, PrologueWorldMap.Downtown, box.Header.Sid);
                if (next != start.GameTime + script.PeriodTicks) throw new InvalidOperationException($"{pair.Value}: next restock at {next}.");
                return new { Program = pair.Value, Units = held.Values.Sum(), Pids = held.Count, NextRestock = next };
            }).ToArray();
            Saved(start, "the first restock");

            foreach (var (program, procedure) in new[] { ("scripts/kcmaida.int", "maida_barter"), ("scripts/kcsajag.int", "sajagbarter"),
                ("scripts/kcdunton.int", "duntonbarter"), ("scripts/kcslim.int", "slimbarter") })
            {
                int mapId = program == "scripts/kcslim.int" ? PrologueWorldMap.Mall : PrologueWorldMap.Downtown;
                var map = Load(mapId);
                var code = profile.Program(program)!;
                var distance = StaticDistance(code, procedure);
                var sids = map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                var npc = map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid));
                var world = mapId == PrologueWorldMap.Downtown ? Funded(mapId) : Fresh(mapId);
                doorsOpened.Clear();
                if (!WalkNextTo(world, world.EffectiveObject(mapId, npc).Header.Tile)) { trades.Add(new { Program = program, Reached = false, Route = "no walk" }); continue; }
                int[] doors = doorsOpened.ToArray();
                ScriptTalkView? view = null; var route = new List<string>();
                for (int talk = 0; talk < 3 && view?.BarterRequest == null; talk++)
                {
                    view = world.BeginScriptTalk(npc.Key, false);
                    for (int step = 0; view is { Open: true } && view.BarterRequest == null && step < 16; step++)
                    {
                        int pick = view.Stop == IntDialogueStop.AwaitingMessage || view.OptionProcedures.Length == 0 ? 0
                            : Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => route.Count(r => r == code.Procedures[view.OptionProcedures[i]].Name))
                                .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First();
                        if (view.Stop == IntDialogueStop.AwaitingChoice && pick < view.OptionProcedures.Length) route.Add(code.Procedures[view.OptionProcedures[pick]].Name);
                        view = world.ChooseScriptTalk(pick);
                    }
                    if (view?.Stop == IntDialogueStop.Unsupported) throw new InvalidOperationException($"{program} towards {procedure}: {view.Problem}");
                }
                if (view?.BarterRequest == null || !view.Open) { trades.Add(new { Program = program, Reached = false, Route = string.Join(" ", route) }); continue; }
                var market = world.InspectBarter(npc.Key, false) ?? throw new InvalidOperationException($"{program}: the barter request opened no market.");
                var box = world.MerchantBox(map, npc);
                var boxLines = market.Stock.Where(l => box != null && l.Owner == box.Key).ToArray();
                if (box != null && boxLines.Length == 0) throw new InvalidOperationException($"{program}: the market shows none of the box's goods.");
                // Buy the cheapest box item (any item for Slim) with caps the dude carries, then sell it back.
                var want = (boxLines.Length > 0 ? boxLines : market.Stock).Where(l => l.Source.Header.Pid != 41).OrderBy(l => l.Cost).FirstOrDefault();
                var caps = market.Player.FirstOrDefault(l => l.Source.Header.Pid == 41);
                string bought = "-", soldBack = "-";
                if (want != null && caps != null)
                {
                    var status = world.CommitBarter(market, new[] { new BarterOffer(caps.Key, caps.Quantity) }, new[] { new BarterOffer(want.Key, 1) }, false);
                    bought = status.ToString();
                    if (status == BarterTradeStatus.Ready)
                    {
                        if (box != null && world.Current.Items.BoxStockQuantity(want.Key) != (want.Quantity - 1))
                            throw new InvalidOperationException($"{program}: buying left {world.Current.Items.BoxStockQuantity(want.Key)} in the box, not {want.Quantity - 1}.");
                        Saved(world, $"{program} purchase");
                        var again = world.InspectBarter(npc.Key, false)!;
                        var mine = again.Player.First(l => l.Source.Key == want.Source.Key);
                        var back = world.CommitBarter(again, new[] { new BarterOffer(mine.Key, 1) }, Array.Empty<BarterOffer>(), false);
                        soldBack = back.ToString();
                        if (back == BarterTradeStatus.Ready && box != null && world.Current.Items.BoxStockQuantity(want.Key) != want.Quantity)
                            throw new InvalidOperationException($"{program}: selling back did not return the unit to the box.");
                    }
                }
                trades.Add(new { Program = program, Reached = true, Doors = doors, Modifier = view.BarterRequest, Lines = market.Stock.Length, BoxLines = boxLines.Length,
                    Item = want?.Source.Header.Pid, Bought = bought, SoldBack = soldBack, Route = string.Join(" ", route) });
            }
            if (trades.Count(t => (bool)t.GetType().GetProperty("Reached")!.GetValue(t)!) == 0) throw new InvalidOperationException("No merchant barter was reached.");

            // KLA-001: the three boxes stand outside the playable area: from the dude's entry no neighbour hex of any of them is
            // reachable, even with every door open and the critters ignored. Their lock (LVAR 0) never meets the player, and
            // their goods leave only by barter or by the merchant's corpse.
            {
                var map = Load(PrologueWorldMap.Downtown);
                var probe = Fresh(PrologueWorldMap.Downtown);
                var everyDoorOpen = new HexNavigation(map.AllObjects.Where(o => o.Header.Pid >> 24 != 1), 0, o => probe.Current.Doors.Get(o.Key) is DoorState d
                    ? new(d.Flags | DoorSession.OpenDoorMask, d.OpenFlags | 1)
                    : new ObjectTraversalState(o.Header.Flags, o.State.TryGetValue("openFlags", out int f) ? f : null));
                var reach = everyDoorOpen.ReachableFrom(probe.Location.Hex);
                var placed = KlamathMerchants.BoxPrograms.Select(pair => KlamathMerchants.Box(map, pair.Key)!)
                    .Select(b => new { b.Header.Tile, Reachable = Enumerable.Range(0, 6).Select(r => FalloutGrid.Neighbor(b.Header.Tile, r)).OfType<int>()
                        .Count(t => reach.Distance(t) >= 0) }).ToArray();
                if (placed.Any(b => b.Reachable != 0) || reach.Count < 1000)
                    throw new InvalidOperationException("A Klamath box is reachable from the town: " + string.Join(", ", placed.Select(b => $"{b.Tile}:{b.Reachable}")));
                // The merchants' own MAP goods against their box's list: a talk moves them there, so the surplus may destroy them.
                var goods = new[] { "scripts/kcmaida.int", "scripts/kcsajag.int", "scripts/kcdunton.int" }.Select(program =>
                {
                    var bound = map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                    var npc = map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && bound.Contains(o.Header.Sid));
                    var merchantBox = probe.MerchantBox(map, npc)!;
                    var listed = KlamathBoxRestock.Match(IntProgram.Read(data.Read(map.ScriptBindings.First(b => b.Sid == merchantBox.Header.Sid).Program.Path)))!
                        .Items.Select(i => i.Pid).ToHashSet();
                    return new { Program = program, Goods = npc.Inventory.Select(e => new { e.Object.Header.Pid, e.Quantity }).ToArray(),
                        Listed = npc.Inventory.Where(e => listed.Contains(e.Object.Header.Pid)).Select(e => e.Object.Header.Pid).ToArray() };
                }).ToArray();
                if (!goods.Single(g => g.Program == "scripts/kcsajag.int").Listed.Order().SequenceEqual(new[] { 29, 299 }) || goods.Count(g => g.Listed.Length != 0) != 1)
                    throw new InvalidOperationException("The merchants' own goods on their box's list changed: " + System.Text.Json.JsonSerializer.Serialize(goods));
                boxPlacement = new { Boxes = placed, TownHexes = reach.Count, MerchantGoods = goods };
            }

            // The restock's surplus destroys goods the player sold and the merchant's own: five units of PID 284 bought from Dunton
            // and sold to Maida exceed Buckner's box (2..4); a talk with Sajag moves his PIDs 29 and 299 to his box. With every
            // random() at its minimum, two days on the restock leaves Buckner's box 2 of them (none of its own) and Sajag's
            // box none of 29 and 299 (target 0): the surplus took the box's own units first, then the sold, then Sajag's.
            {
                var map = Load(PrologueWorldMap.Downtown);
                MapObject Merchant(string program)
                {
                    var bound = map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                    return map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && bound.Contains(o.Header.Sid));
                }
                ScriptTalkView? ToBarter(WorldSession world, string program, string procedure, MapObject npc)
                {
                    var code = profile.Program(program)!;
                    var distance = StaticDistance(code, procedure);
                    if (!WalkNextTo(world, world.EffectiveObject(PrologueWorldMap.Downtown, npc).Header.Tile)) return null;
                    ScriptTalkView? view = null; var route = new List<string>();
                    for (int talk = 0; talk < 3 && view?.BarterRequest == null; talk++)
                    {
                        view = world.BeginScriptTalk(npc.Key, false);
                        for (int step = 0; view is { Open: true } && view.BarterRequest == null && step < 16; step++)
                        {
                            int pick = view.Stop == IntDialogueStop.AwaitingMessage || view.OptionProcedures.Length == 0 ? 0
                                : Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => route.Count(r => r == code.Procedures[view.OptionProcedures[i]].Name))
                                    .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First();
                            if (view.Stop == IntDialogueStop.AwaitingChoice && pick < view.OptionProcedures.Length) route.Add(code.Procedures[view.OptionProcedures[pick]].Name);
                            view = world.ChooseScriptTalk(pick);
                        }
                    }
                    return view is { Open: true, BarterRequest: not null } ? view : null;
                }
                void EndTalk(WorldSession world, ScriptTalkView view, string program)
                {
                    var code = profile.Program(program)!;
                    var distance = StaticDistance(code, "Node999");
                    var route = new List<string>();
                    for (int step = 0; view.Open && step < 30; step++)
                    {
                        int pick = view.Stop == IntDialogueStop.AwaitingMessage || view.OptionProcedures.Length == 0 ? 0
                            : Enumerable.Range(0, view.OptionProcedures.Length).OrderBy(i => route.Count(r => r == code.Procedures[view.OptionProcedures[i]].Name))
                                .ThenBy(i => distance.GetValueOrDefault(view.OptionProcedures[i], int.MaxValue)).First();
                        if (view.Stop == IntDialogueStop.AwaitingChoice && pick < view.OptionProcedures.Length) route.Add(code.Procedures[view.OptionProcedures[pick]].Name);
                        view = world.ChooseScriptTalk(pick)!;
                    }
                    if (view.Open) throw new InvalidOperationException($"{program}'s talk did not end: {string.Join(" ", route)}.");
                }
                const int pid = 284, sold = 5;
                var world = Funded(PrologueWorldMap.Downtown);
                var dunton = Merchant("scripts/kcdunton.int");
                var duntonView = ToBarter(world, "scripts/kcdunton.int", "duntonbarter", dunton) ?? throw new InvalidOperationException("Dunton's barter was not reached.");
                var market = world.InspectBarter(dunton.Key, false)!;
                var line = market.Stock.First(l => l.Source.Header.Pid == pid);
                var caps = market.Player.Where(l => l.Source.Header.Pid == 41).ToArray();
                // The fewest caps Dunton takes for the five units (an overpayment would be lost, as in the CE barter screen).
                int price = Enumerable.Range(1, caps.Sum(c => c.Quantity)).FirstOrDefault(c => BarterRules.Evaluate(new[] { (41, caps[0].Cost, caps[0].Weight, c) },
                    new[] { (pid, line.Cost, line.Weight, sold) }, market.Pricing, market.Weight, market.Capacity).Status == BarterTradeStatus.Ready);
                if (price == 0) throw new InvalidOperationException($"{caps.Sum(c => c.Quantity)} caps do not buy {sold} units of PID {pid} from Dunton.");
                var payment = new List<BarterOffer>();
                for (int i = 0, due = price; due > 0; i++) { int part = Math.Min(due, caps[i].Quantity); payment.Add(new BarterOffer(caps[i].Key, part)); due -= part; }
                var bought = world.CommitBarter(market, payment, new[] { new BarterOffer(line.Key, sold) }, false);
                if (bought != BarterTradeStatus.Ready) throw new InvalidOperationException($"Buying from Dunton: {bought}.");
                EndTalk(world, duntonView, "scripts/kcdunton.int");
                var maida = Merchant("scripts/kcmaida.int");
                var box = world.MerchantBox(map, maida)!;
                var stockKey = $"grant:script:{PrologueWorldMap.Downtown}:{box.Key}:{pid}";
                int Units(WorldSession w) => w.ContainerContents(box.Key).Where(l => l.Source.Header.Pid == pid).Sum(l => l.Quantity);
                int Carried(WorldSession w) => w.Carried.Where(c => c.Source.Header.Pid == pid).Sum(c => c.Quantity);
                int stock = world.Current.Items.BoxStockQuantity(stockKey);
                var maidaView = ToBarter(world, "scripts/kcmaida.int", "maida_barter", maida) ?? throw new InvalidOperationException("Maida's barter was not reached.");
                var sell = world.InspectBarter(maida.Key, false)!;
                var mine = sell.Player.First(l => l.Source.Header.Pid == pid);
                var gave = world.CommitBarter(sell, new[] { new BarterOffer(mine.Key, sold) }, Array.Empty<BarterOffer>(), false);
                if (gave != BarterTradeStatus.Ready || Units(world) != stock + sold || Carried(world) != 0)
                    throw new InvalidOperationException($"Selling to Maida: {gave}, box {Units(world)} (stock {stock} + {sold}), carried {Carried(world)}.");
                EndTalk(world, maidaView, "scripts/kcmaida.int");
                var sajag = Merchant("scripts/kcsajag.int");
                var sajagBox = world.MerchantBox(map, sajag)!;
                int Sajags(WorldSession w) => w.ContainerContents(sajagBox.Key).Where(l => l.Source.Header.Pid is 29 or 299).Sum(l => l.Quantity);
                int sajagsBefore = Sajags(world);
                if (!WalkNextTo(world, world.EffectiveObject(PrologueWorldMap.Downtown, sajag).Header.Tile)) throw new InvalidOperationException("Sajag is out of reach.");
                EndTalk(world, world.BeginScriptTalk(sajag.Key, false)!, "scripts/kcsajag.int");
                if (Sajags(world) != sajagsBefore + 2) throw new InvalidOperationException("Sajag's talk did not move his goods to his box.");
                Saved(world, "goods sold to Buckner's box and Sajag's in his");
                int NextRestock(WorldSession w, MapObject b) => w.ScriptVariable(IntVariableScope.ScriptLocal, KlamathBoxRestock.NextRestockLocal, PrologueWorldMap.Downtown, b.Header.Sid);
                int next = Math.Max(NextRestock(world, box), NextRestock(world, sajagBox));
                var exits = map.AllObjects.Where(o => o.Header.Elevation == world.Location.Elevation && o.Header.Pid is >= 0x05000010 and <= 0x05000017
                    && world.Current.Travel.InspectExitAt(o.Header.Elevation, o.Header.Tile).Status == ExitStatus.WorldMap).Select(o => o.Header.Tile).ToArray();
                if (!WalkTo(world, exits) || !world.OpenWorldMap(false)) throw new InvalidOperationException("Could not walk to the Downtown world-map exit.");
                world.AdvanceTime(next - (int)world.GameTime + 1);
                world.ScriptRandom = (min, _) => min;
                var arrival = world.EnterWorldMapArea(PrologueWorldMap.KlamathArea, PrologueWorldMap.Downtown)
                    ?? throw new InvalidOperationException("Could not re-enter Downtown from the world map.");
                if (world.OnWorldMap) throw new InvalidOperationException("Downtown arrival did not leave the world map.");
                int left = Units(world), own = world.Current.Items.BoxStockQuantity(stockKey);
                if (left != 2 || own != 0 || Carried(world) != 0 || Sajags(world) != 0 || NextRestock(world, box) <= next || NextRestock(world, sajagBox) <= next)
                    throw new InvalidOperationException($"After the restock Buckner's box holds {left} (restock's own {own}), the dude {Carried(world)}, Sajag's box {Sajags(world)}.");
                var reloaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
                    catalog.Source.Sha256, PrologueWorldMap.Downtown, runtimePrototype: prototypes.Get, aiPackets: aiPackets, scriptProfile: () => profile);
                if (Units(reloaded) != left || Carried(reloaded) != 0 || reloaded.Current.Items.BoxStockQuantity(stockKey) != 0 || Sajags(reloaded) != 0)
                    throw new InvalidOperationException("Save/load changed the restocked boxes.");
                saves++;
                // Fight on the restored state, then check that the earlier restock's destruction survives the death.
                var combat = MerchantFight(reloaded, "scripts/kcsajag.int", sajag);
                if (combat.Loaded.ContainerContents(sajag.Key).Any(l => l.Source.Header.Pid is 29 or 299 && l.Quantity > 0))
                    throw new InvalidOperationException("A destroyed good came back in Sajag's corpse.");
                surplusCheck = new { Pid = pid, Price = price, RestockOwnBefore = stock, Sold = sold, AfterRestock = left, DestroyedSold = sold - left,
                    DestroyedOwn = stock, SajagGoodsBefore = sajagsBefore + 2, SajagGoodsAfter = 0, WorldMapReturn = arrival, Combat = combat.Report };
            }

            // A finished talk moves Sajag's own goods to his box; later Steal cannot reach any box goods.
            {
                var map = Load(PrologueWorldMap.Downtown);
                const string program = "scripts/kcsajag.int";
                var sids = map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
                var sajag = map.AllObjects.First(o => o.Header.Pid >> 24 == 1 && sids.Contains(o.Header.Sid));
                var world = Funded(PrologueWorldMap.Downtown);
                var box = world.MerchantBox(map, sajag)!;
                int own = sajag.Inventory.Sum(e => e.Quantity), boxBefore = world.ContainerContents(box.Key).Sum(l => l.Quantity);
                if (!WalkNextTo(world, world.EffectiveObject(PrologueWorldMap.Downtown, sajag).Header.Tile))
                    throw new InvalidOperationException("Sajag is out of reach before the conversation.");
                var view = world.BeginScriptTalk(sajag.Key, false)!;
                for (int step = 0; view.Open && step < 20; step++) view = world.ChooseScriptTalk(view.OptionProcedureNames.ToList().FindIndex(n => n == "Node999") is int bye and >= 0 ? bye : 0)!;
                if (view.Stop != IntDialogueStop.Halted) throw new InvalidOperationException($"Sajag's talk did not end ({view.Stop}).");
                int mine = world.ContainerContents(sajag.Key).Sum(l => l.Quantity), boxAfter = world.ContainerContents(box.Key).Sum(l => l.Quantity);
                if (mine != 0 || boxAfter != boxBefore + own) throw new InvalidOperationException($"After the talk Sajag holds {mine} and the box {boxAfter} (was {boxBefore} + {own}).");
                Saved(world, "Sajag's goods in the box");
                corpseCheck = new { Own = own, BoxBefore = boxBefore, BoxAfterTalk = boxAfter, Combat = MerchantFight(world, program, sajag).Report };
            }

        }
        return new { Status = "KLAMATH_TALK_OK", Townsfolk = townsfolk, BulletinBoard = bulletinBoard, StillQuest = stillQuest, NukaMachine = nukaMachine, VicDoor = vicDoor, Woodsmoke = woodsmoke, WantedSigns = wantedSigns, MapLight = mapLight, Ambient = ambient, DenKnown = denKnown, TorrGrazing = grazingQuest, DuntonRustling = duntonRustling, Sulik = sulikRecruitment,
            BoxPlacement = boxPlacement, Surplus = surplusCheck, MerchantCorpse = corpseCheck, MerchantFights = merchantFights,
            InaccessibleFights = inaccessibleFights,
            FundingDoors = fundingDoors, Restocked = restocked, Trades = trades, Boxes = boxes, FundedCaps = fundedCaps, Guided = guided, AuditedPrograms = audited,
            profile.GrazingStart, Saves = saves, Speakers = speakers };
    }
}
