using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// PRL-02 real-data check of what follows a theft in Arroyo: the critter_p_proc rules each verified NPC follows, a caught
/// theft from a warrior (pickup_p_proc LVAR 5 = 2) that starts a fight with the village passive around it, the warrior's
/// damage_p_proc turning the village hostile (GVAR 7), destroy_p_proc karma, argarden's Make_Geckos and a gecko fight,
/// planting an item on a villager and stealing it back, and a save that restores all of it.
/// </summary>
public static class ArroyoHostilityReport
{
    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        if (!profile.GeckosVerified) throw new InvalidOperationException("argarden Make_Geckos / acgecko.int did not verify.");
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var packets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);
        var rules = ScriptDialogueProfile.Programs.Keys.Concat(ScriptDialogueProfile.SkillPrograms.Keys).Append(ScriptDialogueProfile.ElderProgram)
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => new { Program = p, Rule = profile.SkillProgram(p) is { } program ? ArroyoHostilityProfile.Verify(program) : null }).ToArray();
        // Hakunin: map 127 skipped, packet 4; RPU also attacks the thief he caught (LVAR 5 == 2 inside his sight block), Vanilla only on GVAR 7.
        // The Elder (both copies): caught → attack, GVAR 7 → attack, packet 3.
        bool rpu = profile.SkillProgram("scripts/ahhakun.int")?.Source.Sha256 == ScriptDialogueProfile.RpuPrograms["scripts/ahhakun.int"].Sha256;
        var hakunin = rules.Single(r => r.Program == "scripts/ahhakun.int").Rule;
        var elderRule = rules.Single(r => r.Program == ScriptDialogueProfile.ElderProgram).Rule;
        if (hakunin is not { FleesWhenWronged: false, SkipMap: 127, Packet: 4, Team: 1 } || hakunin.AttacksWhenCaught != rpu
            || elderRule is not { AttacksWhenCaught: true, FleesWhenWronged: false, SkipMap: null, Packet: 3, Team: 1 })
            throw new InvalidOperationException($"Hakunin or Elder rule diverged (RPU {rpu}): {hakunin} / {elderRule}.");
        // RPU's Klint (artemple): caught -> attack, GVAR 7 -> attack, team 1, packet 1; Vanilla's copy stays out (NoScript).
        var klintRule = profile.SkillProgram(ScriptDialogueProfile.KlintProgram) is { } klint ? ArroyoHostilityProfile.Verify(klint) : null;
        if (rpu ? klintRule is not { AttacksWhenCaught: true, FleesWhenWronged: false, SkipMap: null, Packet: 1, Team: 1 } : klintRule != null)
            throw new InvalidOperationException($"Klint rule diverged (RPU {rpu}): {klintRule}.");
        var world = new WorldSession(Load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        var dice = new Queue<int>();
        var random = new Random(11);
        world.ScriptRandom = (min, max) => dice.Count > 0 ? Math.Clamp(dice.Dequeue(), min, max) : random.Next(min, max + 1);
        Travel(world, 126);
        // RPU acklint map_enter_p_proc: the Skull Pole at 21303 moves to 19698 once GVAR 10 != 0 (the trial is not passed here).
        MapObject pole = world.Current.Map.AllObjects.Single(o => o.Header is { Pid: KlintTotemProfile.Pid, Tile: KlintTotemProfile.From, Elevation: 0 });
        bool klintBound = world.Current.Map.ScriptBindings.Any(b => b.Program.Path == ScriptDialogueProfile.KlintProgram);
        var yard = world.Current.Doors.Navigation(0);
        if (profile.KlintTotemVerified != rpu || !klintBound || world.KlintTotemMoved(126) || world.EffectiveObject(126, pole).Header.Tile != KlintTotemProfile.From
            || yard.Walkable(KlintTotemProfile.From) || !yard.Walkable(KlintTotemProfile.To) || KlintTotemProfile.Project(pole, 1).Header.Tile != KlintTotemProfile.To)
            throw new InvalidOperationException($"Klint's Skull Pole diverged (RPU {rpu}): verified {profile.KlintTotemVerified}, bound {klintBound}.");
        Travel(world, 4);
        var combatRandom = new SeededCombatRandom(5);

        // 1. Plant a carried item on a villager (success), then steal it back in the same window.
        MapObject villager = Bound(world, "scripts/acvillgr.int");
        StandBehind(world, villager);
        int karma0 = world.ScriptVariable(IntVariableScope.GameGlobal, 0);
        var plantBegin = world.BeginSteal(villager.Key, false);
        var plantable = world.PlantItems ?? throw new InvalidOperationException($"Theft on the villager did not open: {plantBegin.Status}.");
        var gift = plantable.OrderBy(p => p.Weight ?? long.MaxValue).First();
        dice.Clear(); foreach (int v in new[] { 1, 1 }) dice.Enqueue(v); // a critical steal roll: CE never rolls the catch
        var plant = world.PlantItem(gift.Item, 1);
        int planted = world.Areas.Sum(a => a.Items.Stored.Count(s => s.DestinationOwnerKey == villager.Key));
        var back = world.StealItems!.First(i => i.Key.StartsWith("stored:", StringComparison.Ordinal));
        dice.Clear(); foreach (int v in new[] { 1, 1 }) dice.Enqueue(v);
        var retake = world.StealItem(back.Key, back.Quantity);
        var plantEnd = world.EndSteal();
        if (plant.Status != StealMoveStatus.Planted || planted != 1 || retake.Status != StealMoveStatus.Stolen 
            || plantEnd.Caught || plantEnd.Experience != 30 || world.Areas.Sum(a => a.Items.Stored.Count(r => r.DestinationOwnerKey == villager.Key)) != 0)
            throw new InvalidOperationException($"Planting diverged: {plant.Status} {planted} {retake.Status} {plantEnd.Experience}.");

        // 1b. Caught by another villager (acvillgr): no attack (GVAR 7 is 0), it runs random(3,10) hexes away and LVAR 5 = 1.
        MapObject fleer = BoundAll(world, "scripts/acvillgr.int").Last();
        StandFacing(world, fleer);
        world.BeginSteal(fleer.Key, false);
        dice.Clear(); foreach (int v in new[] { 100, 100, 1, 100 }) dice.Enqueue(v);
        var fleeLoot = world.StealItems ?? Array.Empty<StealItemView>();
        StealMove spotted = fleeLoot.Length == 0 ? world.PlantItem(world.PlantItems!.OrderBy(p => p.Weight ?? long.MaxValue).First().Item, 1) : world.StealItem(fleeLoot[0].Key, 1);
        var spottedEnd = world.EndSteal();
        int fleeBefore = world.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoHostilityProfile.CaughtVariable, 4, fleer.Header.Sid);
        bool noAttack = world.FindEncounter(world.Location) == null;
        string[] fled = world.UpdateVillageFlight();
        int fleeAfter = world.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoHostilityProfile.CaughtVariable, 4, fleer.Header.Sid);
        int ranTo = world.EffectiveObject(4, fleer).Header.Tile;
        // The run itself is handed to the presentation: CE's path from the villager's hex to where it stands now (flag 1).
        CritterRun[] fleeRuns = world.TakeCritterRuns();
        if (fleeRuns.Length != 1 || fleeRuns[0] is not { Running: true, LeavesAtEnd: false } || fleeRuns[0].Key != fleer.Key
            || fleeRuns[0].From != fleer.Header.Tile || fleeRuns[0].Tiles()[^1] != ranTo || world.TakeCritterRuns().Length != 0)
            throw new InvalidOperationException($"Villager flight run diverged: {string.Join(" / ", fleeRuns.Select(r => $"{r.Key} {r.From}->{r.Tiles()[^1]} run {r.Running}"))}.");
        if (spotted.Status != StealMoveStatus.Caught || !spottedEnd.Caught || fleeBefore != ArroyoHostilityProfile.Caught || !noAttack
            || !fled.SequenceEqual(new[] { fleer.Key }) || fleeAfter != ArroyoHostilityProfile.Calm || ranTo == fleer.Header.Tile
            || FalloutGrid.Distance(ranTo, fleer.Header.Tile) is < ArroyoHostilityProfile.FleeMin or > ArroyoHostilityProfile.FleeMax
            || world.UpdateVillageFlight().Length != 0)
            throw new InvalidOperationException($"Villager flight diverged: {spotted.Status} LVAR5 {fleeBefore}->{fleeAfter}, attack {!noAttack}, fled {string.Join(",", fled)}, {fleer.Header.Tile}->{ranTo}.");

        // 2. Caught stealing from a warrior: pickup_p_proc sets LVAR 5 = 2; he attacks on sight, the village stands passive.
        // The spear stays planted on the villager; the dude takes something from a village container to plant on the warrior.
        MapObject warrior = Bound(world, "scripts/acwarior.int");
        StandFacing(world, warrior);
        var theft = world.BeginSteal(warrior.Key, false);
        var loot = world.StealItems ?? Array.Empty<StealItemView>();
        dice.Clear(); foreach (int v in new[] { 100, 100, 1, 100 }) dice.Enqueue(v); // steal roll fails, the catch roll succeeds
        // A warrior holds only his spear (hands are out of the window): the dude is caught planting instead.
        StealMove caught = loot.Length == 0 ? world.PlantItem(world.PlantItems!.OrderBy(p => p.Weight ?? long.MaxValue).First().Item, 1) : world.StealItem(loot[0].Key, 1);
        var theftEnd = world.EndSteal();
        int lvar = world.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoHostilityProfile.CaughtVariable, 4, warrior.Header.Sid);
        if (caught.Status != StealMoveStatus.Caught || !theftEnd.Caught || lvar != ArroyoHostilityProfile.Caught)
            throw new InvalidOperationException($"Caught theft diverged: {theft.Status} {caught.Status} LVAR5 {lvar}.");
        var encounter = world.FindEncounter(world.Location) ?? throw new InvalidOperationException("The warrior who caught the dude did not attack.");
        var fight = world.BeginCombat(encounter, world.PlayerWeapon(), combatRandom);
        int calm = world.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoHostilityProfile.CaughtVariable, 4, warrior.Header.Sid);
        int passiveAtStart = fight.Combatants.Count(c => c.Passive);
        fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
        var (actions, killed) = Fight(fight, world);
        int enemy = world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoHostilityProfile.EnemyGlobal);
        // Cameron (actemvil) in the village fight: GVAR 7 = 1 turns him hostile only on the RPU; Vanilla's stays passive.
        string cameronKey = Bound(world, "scripts/actemvil.int").Key;
        var cameronFought = fight.Combatants.SingleOrDefault(c => c.Id == cameronKey);
        if (enemy == 1 && (cameronFought == null || cameronFought.Passive == rpu))
            throw new InvalidOperationException($"Cameron in the hostile village: {(cameronFought == null ? "absent" : cameronFought.Passive ? "passive" : "hostile")} (RPU {rpu}).");
        var cameronInVillageFight = cameronFought == null ? null : new { cameronFought.Passive, cameronFought.Alive };
        int joinedHostile = fight.Combatants.Count(c => !c.IsPlayer && !c.Passive && c.Id != warrior.Key);
        string elderKey = ArroyoElderSource.Match(world.Current.Map)?.Key ?? throw new InvalidOperationException("The Elder is not on arvillag.");
        var elderCombatant = fight.Combatants.SingleOrDefault(c => c.Id == elderKey);
        var village = world.CommitCombat(fight);
        if (elderCombatant == null || village != CombatCommitStatus.Ready)
            throw new InvalidOperationException($"The Elder kept out of the village fight ({village}).");
        // 2b. With GVAR 7 = 1 the Elder's critter_p_proc attacks on sight; killing her runs destroy_p_proc and ends her dialogue.
        MapObject elder = world.Current.Map.AllObjects.First(o => o.Key == elderKey);
        bool elderAlive = !world.IsDefeated(4, elderKey);
        int karmaElder = world.ScriptVariable(IntVariableScope.GameGlobal, 0);
        if (elderAlive)
        {
            StandFacing(world, elder);
            var elderEncounter = world.FindEncounter(world.Location) ?? throw new InvalidOperationException("The Elder did not attack with GVAR 7 = 1.");
            var elderFight = world.BeginCombat(elderEncounter, world.PlayerWeapon(), combatRandom);
            elderFight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
            if (!elderEncounter.FoeKeys.Contains(elderKey) || elderEncounter.PassiveKeys?.Contains(elderKey) == true)
                throw new InvalidOperationException("The Elder was not a hostile foe of her own encounter.");
            for (int n = 0; !elderFight.Turn.Over && elderFight.Combatants.Single(c => c.Id == elderKey).Alive && n < 2000; n++)
            {
                var actor = elderFight.Active!;
                var her = elderFight.Combatants.Single(c => c.Id == elderKey);
                if (!actor.IsPlayer) { CombatAi.TakeTurn(elderFight); continue; }
                var hit = her.Alive ? elderFight.Execute(CombatActionProposal.Attack(actor.Id, her.Id)) : null;
                if (hit?.Status == CombatActionStatus.OutOfRange && actor.ActionPoints > 0
                    && elderFight.Movement.Path(actor, h => FalloutGrid.Distance(h, her.Hex) <= 1) is { Length: > 0 } path)
                    hit = elderFight.Execute(CombatActionProposal.Move(actor.Id, path[Math.Min(path.Length, actor.ActionPoints) - 1]));
                if (hit?.Status != CombatActionStatus.Ready)
                    elderFight.Execute(CombatActionProposal.EndTurn(actor.Id));
            }
            if (!elderFight.Turn.Over) Fight(elderFight, world); // the rest of the hostile village
            var elderCommit = world.CommitCombat(elderFight);
            if (elderCommit != CombatCommitStatus.Ready)
                throw new InvalidOperationException($"The Elder's fight did not commit: {elderCommit}, over {elderFight.Turn.Over}, her {elderFight.Combatants.Single(c => c.Id == elderKey).Alive}; "
                    + string.Join(" | ", elderFight.Log.TakeLast(12).Select(e => e.ToString())));
        }
        bool elderDead = world.IsDefeated(4, elderKey);
        var elderRoute = world.InspectArroyoElderApproach(false).Status;
        // RPU ahelder destroy_p_proc: GVAR 700 = -1 (Vanilla's leaves it); both take the karma of an adult kill.
        int elderGlobal = world.ScriptVariable(IntVariableScope.GameGlobal, 700), karmaDead = world.ScriptVariable(IntVariableScope.GameGlobal, 0);
        if (!elderDead || elderRoute != TempleWorldStatus.Unavailable || rpu && elderGlobal != -1 || elderAlive && karmaDead >= karmaElder)
            throw new InvalidOperationException($"The Elder's death diverged: dead {elderDead}, route {elderRoute}, GVAR 700 {elderGlobal}, karma {karmaElder}->{karmaDead}.");
        string[] deathLines = world.TakeDeathLines();
        int karma1 = world.ScriptVariable(IntVariableScope.GameGlobal, 0);
        if (!encounter.FoeKeys.Contains(warrior.Key) || encounter.PassiveKeys?.Contains(warrior.Key) != false || calm != ArroyoHostilityProfile.Calm || passiveAtStart == 0
            || enemy != 1 || joinedHostile == 0 || village != CombatCommitStatus.Ready || karma1 >= karma0 || !world.IsDefeated(4, warrior.Key))
            throw new InvalidOperationException($"Village fight diverged: start passive {passiveAtStart}, LVAR5 {calm}, GVAR7 {enemy}, joined {joinedHostile}, {village}, karma {karma0}->{karma1}.");

        // After the fight the spear is planted on a living villager and left there: the save keeps a stored row on a critter.
        MapObject survivor = world.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 1 && !world.IsDefeated(4, o.Key) && (o.Header.Flags & HexNavigation.Hidden) == 0
            && world.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/acvillgr.int")).OrderBy(o => o.Header.Tile).First();
        StandBehind(world, survivor);
        world.BeginSteal(survivor.Key, false);
        dice.Clear(); foreach (int v in new[] { 1, 1 }) dice.Enqueue(v);
        var left = world.PlantItem(world.PlantItems!.OrderBy(p => p.Weight ?? long.MaxValue).First().Item, 1);
        var leftEnd = world.EndSteal();
        if (left.Status != StealMoveStatus.Planted || world.Areas.Sum(a => a.Items.Stored.Count(r => r.DestinationOwnerKey == survivor.Key)) != 1)
            throw new InvalidOperationException($"Leaving a planted item diverged: {left.Status}.");

        // 3. argarden: Make_Geckos ran with the herbs on the first entry; the Tough Lil Gecko attacks, the Little ones stay passive.
        Travel(world, 35);
        var geckos = world.SpawnedCritters.ToArray();
        int little = world.ScriptVariable(IntVariableScope.Map, ArroyoGeckoProfile.LittleCounter, 35), tough = world.ScriptVariable(IntVariableScope.Map, ArroyoGeckoProfile.ToughCounter, 35);
        if (geckos.Count(g => g.Pid == ArroyoGeckoProfile.LittlePid) != little || geckos.Count(g => g.Pid == ArroyoGeckoProfile.ToughPid) != tough || little is < 4 or > 7 || tough != 1)
            throw new InvalidOperationException($"Make_Geckos diverged: {little} little, {tough} tough, {geckos.Length} spawned.");
        var toughGecko = geckos.First(g => g.Pid == ArroyoGeckoProfile.ToughPid);
        MapObject toughObject = world.Current.Map.AllObjects.First(o => o.Key == toughGecko.Key);
        StandFacing(world, toughObject);
        var geckoEncounter = world.FindEncounter(world.Location) ?? throw new InvalidOperationException("The Tough Lil Gecko did not attack on sight.");
        var geckoFight = world.BeginCombat(geckoEncounter, world.PlayerWeapon(), combatRandom);
        geckoFight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
        int geckoPassive = geckoFight.Combatants.Count(c => c.Passive);
        var (geckoActions, geckoKilled) = Fight(geckoFight, world);
        var geckoStatus = world.CommitCombat(geckoFight);
        int toughAfter = world.ScriptVariable(IntVariableScope.Map, ArroyoGeckoProfile.ToughCounter, 35);
        if (geckoStatus != CombatCommitStatus.Ready || !world.IsDefeated(35, toughGecko.Key) || toughAfter != 0 || geckoPassive == 0
            // A Little Gecko shares team 39: one that saw its teammate attacked joins (combatai notify), the others stay passive.
            || world.ScriptVariable(IntVariableScope.Map, ArroyoGeckoProfile.LittleCounter, 35) != geckos.Count(g => g.Pid == ArroyoGeckoProfile.LittlePid && !world.IsDefeated(35, g.Key)))
            throw new InvalidOperationException($"Gecko fight diverged: {geckoStatus}, tough counter {toughAfter}, passive {geckoPassive}, dead {string.Join(",", geckos.Where(g => world.IsDefeated(35, g.Key)).Select(g => g.Key + "/" + g.Pid))}; "
                + string.Join(" | ", geckoFight.Log.Where(e => e is AttackResolved or StrayHit or CombatantDied).Select(e => e.ToString())));

        // 4. The save restores the hostile village, the corpses, the geckos and their counters.
        var restored = WorldSession.Restore(Load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        bool equal = CheckpointFile.Encode(restored.Capture(catalog.Source.Sha256)).SequenceEqual(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
        if (!equal || restored.SpawnedCritters.Count != geckos.Length) throw new InvalidOperationException("The hostility save did not restore equal.");
        var refusal = Refusal(Load, catalog, profile, packets, prototypes);
        var strolls = Strolls(Load, catalog, profile, packets, prototypes);
        var mynoc = MynocReminder(Load, catalog, profile, packets, prototypes);
        var sneer = GeckoSneer(Load, profile, packets, prototypes);
        return new
        {
            Status = "ARROYO_HOSTILITY_OK",
            Rules = rules,
            KlintTotem = new { Verified = profile.KlintTotemVerified, From = KlintTotemProfile.From, To = KlintTotemProfile.To },
            KlintDeath = rpu ? KlintDeath(Load, packets, prototypes.Get, profile) : null,
            NpcKicks = rpu ? NpcKicks(Load, packets, prototypes.Get, profile, data.Read) : null,
            CameronGreeting = CameronGreeting(Load, catalog, packets, prototypes.Get, profile, data.Read),
            CameronTheft = CameronTheft(Load, packets, prototypes.Get, profile, rpu),
            BrahminBlow = BrahminBlow(Load, packets, prototypes.Get, profile),
            BrahminDrink = BrahminDrink(Load, catalog, packets, prototypes.Get, profile, rpu),
            TempleScorpionTails = TempleScorpionTails(Load, catalog, packets, prototypes.Get, profile, rpu),
            Strolls = strolls,
            MynocReminder = mynoc,
            GeckoSneer = sneer,
            Flight = new { Villager = fleer.Key, Caught = spotted, From = fleer.Header.Tile, To = ranTo, Lvar5 = new[] { fleeBefore, fleeAfter } },
            Refusal = refusal,
            Planting = new { Villager = villager.Key, Plant = plant, Retake = retake, End = plantEnd, LeftOn = survivor.Key, Left = left, LeftEnd = leftEnd },
            Theft = new { Warrior = warrior.Key, Begin = theft, Caught = caught, End = theftEnd },
            VillageFight = new { Foes = encounter.FoeKeys.Length, PassiveAtStart = passiveAtStart, JoinedHostile = joinedHostile, Actions = actions, Killed = killed,
                Enemy = enemy, Karma = new[] { karma0, karma1 }, Status = village.ToString(), Lines = deathLines,
                Elder = new { Key = elderKey, PassiveInVillageFight = elderCombatant.Passive, KilledThere = !elderAlive, Dead = elderDead, Route = elderRoute.ToString(),
                    Global700 = elderGlobal, Karma = new[] { karmaElder, karmaDead } } },
            Geckos = new { Spawned = geckos, Little = little, Tough = tough, Passive = geckoPassive, Actions = geckoActions, Killed = geckoKilled,
                Status = geckoStatus.ToString(), ToughAfter = toughAfter, Herbs = world.GroundItems.Count(g => g.SourceMap == 35) },
            RestoredEqual = equal,
            CameronInVillageFight = cameronInVillageFight,
        };
    }

    // The wander dice: the villagers' random(0,100) and the warriors' random(0,200) hit or not, directions turn one by one,
    // every other roll (timers, distances) takes its minimum.
    private sealed class StrollDice(bool hit) : ICombatRandom
    {
        private int _direction;
        public int Between(int min, int max) => (min, max) switch
        {
            (0, VillageWanderProfile.RollMax) => hit ? 1 : 0,
            (0, 200) when VillageWanderProfile.Warrior.RollMax == 200 => hit ? 1 : 0,
            (0, 5) => _direction++ % 6,
            _ => min,
        };
    }

    // The fight's dice with acgecko's random(0,100) forced to 1; every other roll as the seeded generator gives it.
    private sealed class SneerDice(ulong seed) : ICombatRandom
    {
        private readonly SeededCombatRandom _inner = new(seed);
        public int Between(int min, int max) => (min, max) == (0, 100) ? 1 : _inner.Between(min, max);
    }

    /// <summary>
    /// acgecko's combat_p_proc (WorldArgardenGeckoCombat): with random(0,100) at 1, every bite that hits shows "The gecko
    /// sneers at " and the last obj_name a script returned (CE's _strName; none yet in a fresh game: "&lt;Critter&gt;"); the
    /// dude's own hits show nothing.
    /// </summary>
    private static object GeckoSneer(Func<int, MapDocument> load, ScriptDialogueProfile profile, IReadOnlyDictionary<int, AiPacket> packets, PrototypeCatalog prototypes)
    {
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        Travel(world, 126); Travel(world, 4); Travel(world, 35);
        var tough = world.SpawnedCritters.First(g => g.Pid == ArroyoGeckoProfile.ToughPid);
        StandFacing(world, world.Current.Map.AllObjects.First(o => o.Key == tough.Key));
        var encounter = world.FindEncounter(world.Location) ?? throw new InvalidOperationException("The Tough Lil Gecko did not attack on sight.");
        var fight = world.BeginCombat(encounter, world.PlayerWeapon(), new SneerDice(9));
        fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
        // The dude waits a few rounds so the gecko bites, then the fight is played out.
        for (int guard = 0; guard < 400 && !fight.Turn.Over && fight.Log.OfType<AttackResolved>().Count(a => a.Hit && a.AttackerId == tough.Key) < 3; guard++)
        {
            if (fight.Active!.IsPlayer) fight.Execute(CombatActionProposal.EndTurn(fight.Active.Id)); else CombatAi.TakeTurn(fight);
        }
        Fight(fight, world);
        string expected = profile.Message(ArroyoGeckoProfile.Sid, 101) + "<Critter>";
        var hits = fight.Log.OfType<AttackResolved>().Where(a => a.Hit).ToArray();
        var remarks = fight.Log.OfType<CombatRemark>().ToArray();
        int geckoHits = hits.Count(a => world.SpawnedCritters.Any(g => g.Key == a.AttackerId));
        if (geckoHits == 0 || remarks.Length != geckoHits || remarks.Any(r => r.Text != expected || !world.SpawnedCritters.Any(g => g.Key == r.CombatantId)))
            throw new InvalidOperationException($"acgecko's sneer: {geckoHits} gecko hits, {remarks.Length} remarks ({string.Join(" | ", remarks.Select(r => r.Text).Distinct())}).");
        return new { GeckoHits = geckoHits, Remarks = remarks.Length, Line = expected, DudeHits = hits.Length - geckoHits };
    }

    /// <summary>
    /// Mynoc's bridge reminder (WorldArroyoMynoc): with his tile off screen nothing happens; on screen and seeing the dude he
    /// floats message 500 once, GVAR 531 (GVAR_TALKED_TO_ELDER) becomes 1 and the save keeps it, so he never repeats it.
    /// </summary>
    private static object MynocReminder(Func<int, MapDocument> load, MapCatalog catalog, ScriptDialogueProfile profile, IReadOnlyDictionary<int, AiPacket> packets, PrototypeCatalog prototypes)
    {
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        Travel(world, 126); Travel(world, 4); Travel(world, ArroyoMynoc.Map);
        MapObject mynoc = world.BridgeMynoc() ?? throw new InvalidOperationException("The bridge has no verified Mynoc.");
        var nav = world.Current.Doors.Navigation(mynoc.Header.Elevation);
        int beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(mynoc.Header.Tile, (mynoc.Header.Rotation + d) % 6)).OfType<int>()
            .First(h => nav.Walkable(h) && !nav.IsExit(h));
        world.Current.Travel.Arrive(new(ArroyoMynoc.Map, mynoc.Header.Elevation, beside, 0));
        int Talked(WorldSession w) => w.ScriptVariable(IntVariableScope.GameGlobal, ArroyoMynoc.TalkedToElder);
        if (world.MynocBridgeReminder(tileOnScreen: false) != null || Talked(world) != 0)
            throw new InvalidOperationException("Mynoc reminded the dude with his tile off screen.");
        WorldSession Reload(WorldSession w) => WorldSession.Restore(load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(w.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        string? line = world.MynocBridgeReminder(tileOnScreen: true);
        string expected = profile.Message(ArroyoMynoc.Messages, ArroyoMynoc.Reminder);
        if (line != expected || string.IsNullOrWhiteSpace(line) || Talked(world) != 1 || world.MynocBridgeReminder(tileOnScreen: true) != null)
            throw new InvalidOperationException($"Mynoc's reminder: \"{line}\" (expected \"{expected}\"), GVAR 531 = {Talked(world)}.");
        var restored = Reload(world);
        if (Talked(restored) != 1 || restored.MynocBridgeReminder(tileOnScreen: true) != null)
            throw new InvalidOperationException("The save lost GVAR 531 or let Mynoc repeat the reminder.");
        return new { Mynoc = mynoc.Key, Line = line, Global531 = 1, OffScreen = "silent", Repeats = false, KeptOnLoad = true };
    }

    /// <summary>
    /// A fresh village, game time passing:
    /// <list type="bullet">
    /// <item>acbrahmn: map_enter_p_proc's timer (1 s at its minimum) and every timed_event_p_proc after it walk the brahmins
    /// 3 hexes, hit or not;</item>
    /// <item>acvillgr (critter_p_proc roll, 1 in 101) and acwarior (1 in 201): with no hit they stay; with hits each walks
    /// (flag 0) along CE's path 3 hexes (random(3,7) at its minimum; a blocked hex is not entered, so the walk may end next
    /// to it), the villagers around home.</item>
    /// </list>
    /// The world keeps each where it stopped (a survivor) and the save restores it.
    /// </summary>
    private static object Strolls(Func<int, MapDocument> load, MapCatalog catalog, ScriptDialogueProfile profile, IReadOnlyDictionary<int, AiPacket> packets, PrototypeCatalog prototypes)
    {
        foreach (string path in new[] { VillageWanderProfile.Program, VillageWanderProfile.WarriorProgram, VillageWanderProfile.BrahminProgram })
            if (VillageWanderProfile.Rule(profile.SkillProgram(path) ?? throw new InvalidOperationException($"{path} is not loaded.")) == null)
                throw new InvalidOperationException($"{path}'s wander did not verify.");
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        Travel(world, 126); Travel(world, 4);
        MapObject[] Drawn(string program) => BoundAll(world, program).Where(v => (v.Header.Flags & HexNavigation.Hidden) == 0).ToArray();
        MapObject[] villagers = Drawn(VillageWanderProfile.Program), warriors = Drawn(VillageWanderProfile.WarriorProgram), brahmins = Drawn(VillageWanderProfile.BrahminProgram);
        MapObject[] all = villagers.Concat(warriors).Concat(brahmins).ToArray();
        void Check(CritterRun[] runs, int most)
        {
            foreach (CritterRun run in runs)
            {
                MapObject source = all.Single(v => v.Key == run.Key);
                int end = run.Tiles()[^1], stands = world.EffectiveObject(4, source).Header.Tile;
                if (run.Running || run.LeavesAtEnd || FalloutGrid.Distance(run.From, end) > most || end != stands)
                    throw new InvalidOperationException($"Stroll of {run.Key} diverged: {run.From}->{end} (stands {stands}), running {run.Running}.");
            }
        }
        bool Same(IEnumerable<string> a, IEnumerable<string> b) => a.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(b.OrderBy(k => k, StringComparer.Ordinal));
        // 1. No hits for 60 s: only the brahmins walk, each on its chain.
        var idle = world.AdvanceTime(600, new StrollDice(false));
        CritterRun[] chain = world.TakeCritterRuns();
        Check(chain, VillageWanderProfile.Brahmin.StepsMax + 1);
        if (brahmins.Length == 0 || chain.Length < brahmins.Length || chain.Any(r => !brahmins.Any(b => b.Key == r.Key))
            || !Same(idle.Wandered.Distinct(), brahmins.Select(b => b.Key)))
            throw new InvalidOperationException($"Brahmin chain diverged: {chain.Length} runs, wandered {string.Join(",", idle.Wandered)} of {brahmins.Length} brahmins.");
        // 2. Hits: the villagers and the warriors walk 3 hexes too (6 s covers the warriors' 3 s and the villagers' 5 s timers).
        var walked = world.AdvanceTime(60, new StrollDice(true));
        CritterRun[] runs = world.TakeCritterRuns();
        Check(runs, VillageWanderProfile.StepsMin + 1);
        string[] strolled = runs.Select(r => r.Key).Where(k => !brahmins.Any(b => b.Key == k)).Distinct().ToArray();
        int villagersMoved = strolled.Count(k => villagers.Any(v => v.Key == k)), warriorsMoved = strolled.Count(k => warriors.Any(w => w.Key == k));
        if (villagersMoved == 0 || warriors.Length == 0 || warriorsMoved == 0 || !Same(runs.Select(r => r.Key).Distinct(), walked.Wandered.Distinct()))
            throw new InvalidOperationException($"Strolls diverged: {villagersMoved}/{villagers.Length} villagers, {warriorsMoved}/{warriors.Length} warriors, {runs.Length} runs.");
        var restored = WorldSession.Restore(load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        bool equal = CheckpointFile.Encode(restored.Capture(catalog.Source.Sha256)).SequenceEqual(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
        if (!equal || runs.Concat(chain).GroupBy(r => r.Key).Any(g => restored.EffectiveObject(4, all.Single(v => v.Key == g.Key)).Header.Tile != world.EffectiveObject(4, all.Single(v => v.Key == g.Key)).Header.Tile))
            throw new InvalidOperationException("The strolled village did not restore equal.");
        return new
        {
            Villagers = villagers.Length, Strolled = villagersMoved, Warriors = warriors.Length, WarriorsStrolled = warriorsMoved,
            Brahmins = brahmins.Length, BrahminWalks = chain.Length, Hexes = runs.Select(r => $"{r.From}->{r.Tiles()[^1]}").ToArray(), RestoredEqual = equal
        };
    }

    /// <summary>
    /// A fresh village: an explosive blast kills a villager (destroy_p_proc runs; its damage_p_proc sees the explosion, not
    /// the dude, so GVAR 7 stays 0); the dude refuses Nagor (Node002a: GVAR 191 = 3) and Nagor leaves; argarden's Kill_Brat
    /// destroys Smoke (acdog destroy_p_proc: GVAR 191 = 4, MVAR 7 = 1) and leaves the boy and the gecko dead; the spear is
    /// looted from the boy and the save restores the scene.
    /// </summary>
    private static object Refusal(Func<int, MapDocument> load, MapCatalog catalog, ScriptDialogueProfile profile, IReadOnlyDictionary<int, AiPacket> packets, PrototypeCatalog prototypes)
    {
        if (!profile.BratVerified) throw new InvalidOperationException("Kill_Brat / acdog destroy_p_proc / acnagor departure did not verify.");
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        var random = new Random(23);
        var dice = new Queue<int>();
        world.ScriptRandom = (min, max) => dice.Count > 0 ? Math.Clamp(dice.Dequeue(), min, max) : random.Next(min, max + 1);
        Travel(world, 126); Travel(world, 4);
        // RPU Morlis: a caught theft while she keeps the flint (278) runs her pickup_p_proc's dialogue_system_enter with her
        // script global 8 set, and the talk it opens is Node017 ("What do you think you are doing, child?").
        object? morlisCaught = null;
        MapObject morlis = BoundAll(world, "scripts/acmorlis.int").First();
        bool rpuMorlis = world.Current.Map.ScriptBindings.Any(b => b.Sid == morlis.Header.Sid && b.Program.Sha256 == ScriptDialogueProfile.RpuPrograms["scripts/acmorlis.int"].Sha256);
        if (rpuMorlis)
        {
            StandFacing(world, morlis);
            world.BeginSteal(morlis.Key, false);
            var loot = world.StealItems ?? Array.Empty<StealItemView>();
            dice.Clear(); foreach (int v in new[] { 100, 100, 1, 100 }) dice.Enqueue(v);
            var move = loot.Length == 0 ? world.PlantItem(world.PlantItems!.First().Item, 1) : world.StealItem(loot[0].Key, 1);
            var end = world.EndSteal();
            string reply = end.Dialogue?.Reply ?? "";
            if (world.ActiveScriptTalk != null) world.AbandonScriptTalk();
            if (move.Status != StealMoveStatus.Caught || !end.Caught || !reply.StartsWith("What do you think you are doing", StringComparison.Ordinal))
                throw new InvalidOperationException($"RPU Morlis caught theft diverged: {move.Status}, dialogue '{reply}'.");
            // Her flint watch (critter_p_proc head): LVAR 9 = 1 once the flint (278) is gone, back to 0 when it returns.
            int Watch() => world.ScriptVariable(IntVariableScope.ScriptLocal, MorlisFlintProfile.WatchVariable, 4, morlis.Header.Sid);
            int watch0 = Watch();
            var begun = world.BeginSteal(morlis.Key, false);
            var flint = world.StealItems?.FirstOrDefault(i => i.Pid == MorlisFlintProfile.FlintPid);
            dice.Clear(); foreach (int v in new[] { 1, 1, 100, 100 }) dice.Enqueue(v);
            var stolen = flint == null ? null : world.StealItem(flint.Key, 1);
            world.EndSteal(); world.AdvanceTime(1);
            int watchGone = Watch();
            world.BeginSteal(morlis.Key, false);
            var back = world.PlantItems?.FirstOrDefault(p => p.Item.Source.Header.Pid == MorlisFlintProfile.FlintPid);
            dice.Clear(); foreach (int v in new[] { 1, 1, 100, 100 }) dice.Enqueue(v);
            var planted = back == null ? null : world.PlantItem(back.Item, 1);
            world.EndSteal(); world.AdvanceTime(1);
            int watchBack = Watch();
            if (world.ActiveScriptTalk != null) world.AbandonScriptTalk();
            if (stolen?.Status != StealMoveStatus.Stolen || planted == null || watch0 != 0 || watchGone != 1 || watchBack != 0)
                throw new InvalidOperationException($"RPU Morlis flint watch diverged: begin {begun.Status}, steal {stolen?.Status}, plant {planted?.Status}, LVAR9 {watch0}/{watchGone}/{watchBack}.");
            morlisCaught = new { Morlis = morlis.Key, Move = move.Status.ToString(), Reply = reply, FlintWatch = new[] { watch0, watchGone, watchBack }, Plant = planted.Status.ToString() };
        }
        // The blast: centred on the villager farthest from the dude.
        MapObject target = BoundAll(world, "scripts/acvillgr.int").OrderByDescending(o => FalloutGrid.Distance(o.Header.Tile, world.Location.Hex)).First();
        int karma0 = world.ScriptVariable(IntVariableScope.GameGlobal, 0), xp0 = world.Experience;
        var blast = world.ApplyExplosion(new ActorLocation(4, target.Header.Elevation, target.Header.Tile, 0), 0, 80, 80, 0, new SeededCombatRandom(1), out bool died);
        int karma1 = world.ScriptVariable(IntVariableScope.GameGlobal, 0), enemy = world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoHostilityProfile.EnemyGlobal);
        // _report_explosion (the dude is the source): the kill gives the villager's experience (PRO), nobody is left to fight.
        int villagerXp = CritterPrototypeData.Read(world.Current.Map.Prototypes.Single(p => p.Pid == target.Header.Pid)).Experience;
        if (died || !world.IsDefeated(4, target.Key) || !blast.Hits.Any(h => h.TargetId == target.Key && h.HitPoints == 0) || enemy != 0
            || world.Experience != xp0 + villagerXp || world.ExplosionEncounter() != null)
            throw new InvalidOperationException($"Explosion on a villager diverged: dead {world.IsDefeated(4, target.Key)}, GVAR7 {enemy}, XP {xp0}->{world.Experience} (+{villagerXp}), hits {string.Join(",", blast.Hits.Select(h => h.TargetId + ":" + h.Damage))}.");
        // A survivor: reactionSetValue(-3) writes its LVAR 0 (the reaction talk_p_proc reads); no damage_p_proc runs, so GVAR 7
        // stays 0; the fight _report_explosion requests opens with it attacking the dude.
        MapObject spared = BoundAll(world, "scripts/acvillgr.int").Where(o => o.Key != target.Key).OrderByDescending(o => FalloutGrid.Distance(o.Header.Tile, world.Location.Hex)).First();
        int reaction0 = world.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, spared.Header.Sid);
        var scratch = world.ApplyExplosion(new ActorLocation(4, spared.Header.Elevation, spared.Header.Tile, 0), 0, 0, 0, 0, new SeededCombatRandom(1), out bool died2);
        int reaction1 = world.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, spared.Header.Sid);
        CombatEncounter? provoked = world.ExplosionEncounter();
        if (died2 || world.IsDefeated(4, spared.Key) || reaction1 != -3 || world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoHostilityProfile.EnemyGlobal) != 0
            || provoked?.InitiatorKey != spared.Key || provoked.PassiveKeys?.Contains(spared.Key) == true)
            throw new InvalidOperationException($"Explosion survivor diverged: LVAR0 {reaction0}->{reaction1}, initiator {provoked?.InitiatorKey}.");
        // Nagor: option 0 ("no time"), then option 1 ("You do that.", Node002a).
        var binding = world.Current.Map.ScriptBindings.Single(b => b.Program.Path == ArroyoBratProfile.NagorProgram);
        MapObject nagor = world.Current.Map.AllObjects.Single(o => o.Header.Sid == binding.Sid);
        var talk = world.BeginScriptTalk(nagor.Key, false) ?? throw new InvalidOperationException("Nagor did not talk.");
        var replies = new List<string> { talk.Reply };
        foreach (int choice in new[] { 0, 1 }) { if (!talk.Open) break; talk = world.ChooseScriptTalk(choice); replies.Add(talk.Reply); }
        if (world.ActiveScriptTalk != null) world.AbandonScriptTalk();
        int refused = world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoBratProfile.DogGlobal);
        string? left = world.UpdateNagorDeparture();
        CritterRun[] nagorRuns = world.TakeCritterRuns();
        // acnagor runs him to 9114 (animate_move_obj_to_tile): he leaves only once a route gets him there. On RPU's
        // arvillag no route reaches 9114 from his hex, so (as CE's run that never starts) he stays in the village.
        var nagorNav = world.Current.Doors.NavigationForNpc(nagor.Header.Elevation, nagor.Key);
        bool reachable = nagor.Header.Tile == ArroyoBratProfile.NagorExitHex
            || OriginalPathfinder.FindPath(nagor.Header.Tile, ArroyoBratProfile.NagorExitHex, t => !nagorNav.Walkable(t)) != null;
        int[]? doorRoute = world.CritterRoute(nagor.Key, ArroyoBratProfile.NagorExitHex, out string[] routeDoors);
        // CE's pathfinder lets a biped through unlocked doors (canUseDoor): neither dataset's answer depends on a door.
        if ((doorRoute != null) != reachable || routeDoors.Length != 0)
            throw new InvalidOperationException($"Nagor's door-aware route differs: plain {reachable}, door-aware {doorRoute?.Length}, doors {string.Join(",", routeDoors)}.");
        if (refused != ArroyoBratProfile.Refused || (reachable ? left != nagor.Key || !world.HidesObject(4, nagor.Key) : left != null || world.HidesObject(4, nagor.Key))
            || world.UpdateNagorDeparture() != null)
            throw new InvalidOperationException($"Nagor refusal diverged: GVAR191 {refused}, left {left}, reachable {reachable}; {string.Join(" / ", replies)}.");
        // His run (flag 1) is handed to the presentation, which draws him to 9114 before he goes; none when he stays.
        bool nagorRunOk = !reachable || nagor.Header.Tile == ArroyoBratProfile.NagorExitHex ? nagorRuns.Length == 0
            : nagorRuns.Length == 1 && nagorRuns[0] is { Running: true, LeavesAtEnd: true } && nagorRuns[0].Key == nagor.Key
              && nagorRuns[0].From == nagor.Header.Tile && nagorRuns[0].Tiles()[^1] == ArroyoBratProfile.NagorExitHex;
        if (!nagorRunOk)
            throw new InvalidOperationException($"Nagor run diverged: {string.Join(" / ", nagorRuns.Select(r => $"{r.From}->{r.Tiles()[^1]}"))}, reachable {reachable}.");
        // argarden: Kill_Brat.
        Travel(world, 35);
        string smoke = world.SmokeKey ?? throw new InvalidOperationException("Smoke is not in argarden.");
        // acdog's follow move (animate_move_obj_to_tile, CE a5 = 0): toward the dude's own hex the run stops next to him.
        int smokeTile = world.EffectiveObject(35, world.Current.Map.AllObjects.Single(o => o.Key == smoke)).Header.Tile;
        int[] toDude = world.CritterMovePath(smoke, smokeTile, world.Location.Hex)
            ?? throw new InvalidOperationException($"Smoke has no path from {smokeTile} to the dude at {world.Location.Hex}.");
        int besideDude = new CritterRun(35, smoke, smokeTile, toDude, false, false).Tiles()[^1];
        if (FalloutGrid.Distance(besideDude, world.Location.Hex) != 1 || world.CritterMovePath(smoke, smokeTile, smokeTile) != null)
            throw new InvalidOperationException($"Smoke's follow move ends at {besideDude}, dude at {world.Location.Hex}.");
        var scene = world.SpawnedCritters.Where(c => c.Unscripted).ToArray();
        int dog = world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoBratProfile.DogGlobal);
        int mvar6 = world.ScriptVariable(IntVariableScope.Map, ArroyoBratProfile.SceneVariable, 35), mvar7 = world.ScriptVariable(IntVariableScope.Map, ArroyoBratProfile.DogDeadVariable, 35);
        // Vanilla: Kill_Brat destroys Smoke (GVAR 191 = 4, MVAR 7 = 1), so no second dog. RPU: it destroys none; acdog hides
        // Smoke while GVAR 191 == 3, and MVAR 7 still 0 adds the dog's corpse to the scene.
        bool rpu = world.Current.Map.ScriptBindings.Any(b => b.Program.Path == ArroyoSmokeProfile.Program && b.Program.Sha256 == ArroyoSmokeProfile.RpuHash);
        bool sceneOk = rpu
            ? dog == ArroyoBratProfile.Refused && mvar7 == 0 && !world.ScriptDestroyed(35, smoke) && world.ScriptHidden(35, smoke)
                && scene.Select(c => c.Pid).SequenceEqual(ArroyoBratProfile.CreatedPids)
            : dog == ArroyoBratProfile.DogDead && mvar7 == 1 && world.ScriptDestroyed(35, smoke) && world.Smoke == SmokeStatus.Dead
                && scene.Select(c => c.Pid).SequenceEqual(ArroyoBratProfile.CreatedPids.Take(2));
        if (!sceneOk || mvar6 != 1 || !scene.All(c => world.Defeated.Any(d => d.Key == c.Key && d.ByScript))
            || scene[0].Items?.SequenceEqual(new[] { ArroyoBratProfile.SpearPid }) != true)
            throw new InvalidOperationException($"Kill_Brat diverged: GVAR191 {dog}, MVAR6 {mvar6}, MVAR7 {mvar7}, scene {string.Join(",", scene.Select(c => $"{c.Pid:X8}@{c.Tile}"))}.");
        var boy = scene[0];
        var nav = world.Current.Doors.Navigation(0);
        int stand = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(boy.Tile, d)).OfType<int>().First(nav.Walkable);
        world.Current.Travel.Arrive(new(35, 0, stand, 0));
        var spear = world.Current.Items.Contents(boy.Key).Single();
        var take = world.TakeItem(boy.Key, spear.Source.Key, 1, false);
        if (take != ItemTakeStatus.Ready || !world.Carried.Any(c => c.Source.Key == spear.Source.Key)) throw new InvalidOperationException($"Looting the boy spear: {take}.");
        var restored = WorldSession.Restore(load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        bool equal = CheckpointFile.Encode(restored.Capture(catalog.Source.Sha256)).SequenceEqual(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
        if (!equal || restored.ScriptDestroyed(35, smoke) != world.ScriptDestroyed(35, smoke) || restored.HidesObject(4, nagor.Key) != reachable)
            throw new InvalidOperationException("The refusal save did not restore equal.");
        return new
        {
            MorlisCaught = morlisCaught,
            Explosion = new { Villager = target.Key, Hits = blast.Hits, Karma = new[] { karma0, karma1 }, Enemy = enemy, Experience = villagerXp,
                Survivor = new { spared.Key, Hits = scratch.Hits, Reaction = new[] { reaction0, reaction1 }, Initiator = provoked.InitiatorKey, Foes = provoked.FoeKeys.Length } },
            Nagor = new { nagor.Key, Replies = replies, DogGlobal = refused, Left = left, RouteTo9114 = reachable },
            KillBrat = new { Smoke = smoke, DogGlobal = dog, Mvar6 = mvar6, Mvar7 = mvar7, Scene = scene, Spear = spear.Source.Key, Take = take.ToString() },
            RestoredEqual = equal,
        };
    }

    // The player strikes the nearest combatant that is not passive; the AI plays the others.
    internal static (int Actions, int Killed) Fight(CombatSession fight, WorldSession world)
    {
        int actions = 0;
        var nav = world.Current.Doors.Navigation(world.Location.Elevation);
        while (!fight.Turn.Over && actions++ < 6000)
        {
            var actor = fight.Active!;
            if (!actor.IsPlayer) { CombatAi.TakeTurn(fight); continue; }
            var target = fight.Combatants.Where(c => KlamathTalkReport.Chased(c) && c.Alive && !c.Passive && (c.WhoHitMe != null || c.Engaging)).OrderBy(c => FalloutGrid.Distance(c.Hex, actor.Hex)).FirstOrDefault();
            if (target == null) { if (!KlamathTalkReport.EndCombatIfAllowed(fight, actor)) fight.Execute(CombatActionProposal.EndTurn(actor.Id)); continue; }
            var result = fight.Execute(CombatActionProposal.Attack(actor.Id, target.Id));
            if (result.Status == CombatActionStatus.OutOfRange
                && fight.Movement.Path(actor, h => FalloutGrid.Distance(h, target.Hex) <= 1) is { Length: > 0 } path && actor.ActionPoints > 0)
                result = fight.Execute(CombatActionProposal.Move(actor.Id, path[Math.Min(path.Length, actor.ActionPoints) - 1]));
            if (result.Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn(actor.Id));
        }
        if (!fight.Turn.Over) throw new InvalidOperationException("The fight did not end.");
        return (actions, fight.Combatants.Count(c => !c.IsPlayer && !c.Alive));
    }
    private static MapObject[] BoundAll(WorldSession world, string program)
    {
        var sids = world.Current.Map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
        return world.Current.Map.AllObjects.Where(o => sids.Contains(o.Header.Sid) && o.Header.Pid >> 24 == 1 && !world.IsDefeated(world.CurrentMap, o.Key)
            && (o.Header.Flags & HexNavigation.Hidden) == 0).OrderBy(o => o.Header.Tile).ToArray();
    }
    private static MapObject Bound(WorldSession world, string program)
    {
        var sids = world.Current.Map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
        return world.Current.Map.AllObjects.Where(o => sids.Contains(o.Header.Sid) && o.Header.Pid >> 24 == 1 && !world.IsDefeated(world.CurrentMap, o.Key)
            && (o.Header.Flags & HexNavigation.Hidden) == 0).OrderBy(o => o.Header.Tile).First();
    }
    // Behind the target (out of its front cone), or in front (where it sees the dude).
    private static void StandBehind(WorldSession world, MapObject target) => Stand(world, target, (target.Header.Rotation + 3) % 6);
    internal static void StandFacing(WorldSession world, MapObject target) => Stand(world, target, target.Header.Rotation);
    private static void Stand(WorldSession world, MapObject target, int preferred)
    {
        var nav = world.Current.Doors.Navigation(target.Header.Elevation);
        int hex = Enumerable.Range(0, 6).Select(d => (preferred + d) % 6).Select(d => FalloutGrid.Neighbor(target.Header.Tile, d)).OfType<int>().First(nav.Walkable);
        int facing = Enumerable.Range(0, 6).First(r => FalloutGrid.Neighbor(hex, r) == target.Header.Tile);
        world.Current.Travel.Arrive(new(world.CurrentMap, target.Header.Elevation, hex, facing));
    }
    /// <summary>
    /// RPU acklint: caught stealing, Klint attacks; killed by the dude, his destroy_p_proc (an adult) adds 1 to GVAR 5, takes
    /// 10 karma and 5 Arroyo reputation (GVAR 47). A fresh world, so the village fight of <see cref="Create"/> stays as it is.
    /// </summary>
    private static object KlintDeath(Func<int, MapDocument> load, IReadOnlyDictionary<int, AiPacket> packets, Func<int, Prototype> prototypes, ScriptDialogueProfile profile)
    {
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        var dice = new Queue<int>(); var random = new Random(11);
        world.ScriptRandom = (min, max) => dice.Count > 0 ? Math.Clamp(dice.Dequeue(), min, max) : random.Next(min, max + 1);
        Travel(world, 126);
        MapObject klint = Bound(world, ScriptDialogueProfile.KlintProgram);
        StandFacing(world, klint);
        world.BeginSteal(klint.Key, false);
        var loot = world.StealItems ?? Array.Empty<StealItemView>();
        dice.Clear(); foreach (int v in new[] { 100, 100, 1, 100 }) dice.Enqueue(v); // steal roll fails, the catch roll succeeds
        StealMove caught = loot.Length == 0 ? world.PlantItem(world.PlantItems!.OrderBy(p => p.Weight ?? long.MaxValue).First().Item, 1) : world.StealItem(loot[0].Key, 1);
        bool spotted = world.EndSteal().Caught;
        int Global(int index) => world.ScriptVariable(IntVariableScope.GameGlobal, index);
        int[] before = { Global(0), Global(47), Global(5) };
        var encounter = world.FindEncounter(world.Location) ?? throw new InvalidOperationException($"Klint did not attack the thief he caught ({caught.Status}).");
        var fight = world.BeginCombat(encounter, world.PlayerWeapon(), new SeededCombatRandom(5));
        fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
        for (int n = 0; !fight.Turn.Over && fight.Combatants.Single(c => c.Id == klint.Key).Alive && n < 2000; n++)
        {
            var actor = fight.Active!;
            var him = fight.Combatants.Single(c => c.Id == klint.Key);
            if (!actor.IsPlayer) { CombatAi.TakeTurn(fight); continue; }
            var hit = fight.Execute(CombatActionProposal.Attack(actor.Id, him.Id));
            if (hit.Status == CombatActionStatus.OutOfRange && actor.ActionPoints > 0
                && fight.Movement.Path(actor, h => FalloutGrid.Distance(h, him.Hex) <= 1) is { Length: > 0 } path)
                hit = fight.Execute(CombatActionProposal.Move(actor.Id, path[Math.Min(path.Length, actor.ActionPoints) - 1]));
            if (hit.Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn(actor.Id));
        }
        if (!fight.Turn.Over) Fight(fight, world);
        var commit = world.CommitCombat(fight);
        int[] after = { Global(0), Global(47), Global(5) };
        bool dead = world.IsDefeated(126, klint.Key);
        if (!spotted || commit != CombatCommitStatus.Ready || !dead || after[0] != before[0] - 10 || after[1] != before[1] - 5 || after[2] != before[2] + 1)
            throw new InvalidOperationException($"Klint's death diverged: caught {spotted}, {commit}, dead {dead}, karma/G47/G5 {string.Join(",", before)} -> {string.Join(",", after)}.");
        return new { Dead = dead, Karma = new[] { before[0], after[0] }, ArroyoReputation = new[] { before[1], after[1] }, Global5 = new[] { before[2], after[2] } };
    }
    /// <summary>
    /// CE _combat_attack on real art: Cameron's challenge (actemvil Node009, bare hands) against an invulnerable dude who
    /// only ends his turns; his punches turn into kicks on 1d4 = 1, since his art has ANIM_KICK_LEG, at the punch's 3 AP.
    /// </summary>
    private static object NpcKicks(Func<int, MapDocument> load, IReadOnlyDictionary<int, AiPacket> packets, Func<int, Prototype> prototypes,
        ScriptDialogueProfile profile, Func<string, GameResource> read)
    {
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        var temple = TempleNpcDepartureProfile.Create(world.Current.Map, read);
        world.Current.Travel.Arrive(new(3, 2, 13928, 0));
        var fight = world.BeginTempleDuel(temple, new SeededCombatRandom(5));
        fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: false);
        CombatantState him = fight.Combatants.Single(c => !c.IsPlayer);
        for (int n = 0; !fight.Turn.Over && n < 400 && fight.Log.OfType<AttackResolved>().Count(a => a.AttackerId == him.Id) < 40; n++)
        {
            if (!fight.Active!.IsPlayer) { CombatAi.TakeTurn(fight); continue; }
            fight.Execute(CombatActionProposal.EndTurn(fight.Active.Id));
        }
        var blows = fight.Log.OfType<AttackResolved>().Where(a => a.AttackerId == him.Id).ToArray();
        int kicks = blows.Count(b => b.Kick);
        if (him.Weapon.IsItem || him.CanKick != true || blows.Length < 20 || kicks == 0 || kicks == blows.Length || blows.Any(b => b.ActionPointsSpent != 3))
            throw new InvalidOperationException($"Cameron's kicks diverged: {him.Weapon.Name}, art {him.CanKick}, {kicks}/{blows.Length}.");
        world.AbandonCombat();
        return new { him.CanKick, Blows = blows.Length, Kicks = kicks };
    }
    /// <summary>
    /// actemvil critter_p_proc on the real Temple: with the dude 6 hexes from Cameron nothing happens; at 5 his talk is
    /// requested once (LVAR 15 = 1), not again after walking off and back, nor after a save. Counts the walkable hexes of
    /// elevations 0 and 1 within 5 of his tile, where CE (distance without elevation) would open it too.
    /// </summary>
    private static object CameronGreeting(Func<int, MapDocument> load, MapCatalog catalog, IReadOnlyDictionary<int, AiPacket> packets, Func<int, Prototype> prototypes,
        ScriptDialogueProfile profile, Func<string, GameResource> read)
    {
        TempleNpcDepartureProfile Temple(MapDocument map) => TempleNpcDepartureProfile.Create(map, read);
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile, templeProfile: Temple);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        var entry = world.Location;
        var temple = Temple(world.Current.Map);
        if (!temple.Greets) throw new InvalidOperationException("Cameron's greeting span did not verify.");
        int cameron = world.Current.Map.AllObjects.Single(o => o.Key == temple.ActorKey).Header.Tile;
        HexNavigation floor = world.Current.Doors.Navigation(2);
        int At(int distance) => Enumerable.Range(0, 40000).First(t => FalloutGrid.Distance(t, cameron) == distance && floor.Walkable(t) && world.Current.Travel.CanArrive(new(3, 2, t, 0)));
        int far = At(TempleNpcDepartureProfile.GreetingDistance), near = At(TempleNpcDepartureProfile.GreetingDistance - 1);
        world.Current.Travel.Arrive(new(3, 2, far, 0)); world.AdvanceTime(50, new SeededCombatRandom(1));
        if (world.CameronGreetingRequest != null) throw new InvalidOperationException("Cameron greeted from 6 hexes.");
        world.Current.Travel.Arrive(new(3, 2, near, 0)); world.AdvanceTime(50, new SeededCombatRandom(1));
        if (world.TakeCameronGreetingRequest() != temple.ActorKey) throw new InvalidOperationException("Cameron did not greet from 5 hexes.");
        world.Current.Travel.Arrive(new(3, 2, far, 0)); world.AdvanceTime(50, new SeededCombatRandom(1));
        world.Current.Travel.Arrive(new(3, 2, near, 0)); world.AdvanceTime(50, new SeededCombatRandom(1));
        if (world.CameronGreetingRequest != null) throw new InvalidOperationException("Cameron greeted twice.");
        var restored = WorldSession.Restore(load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile, templeProfile: Temple);
        restored.AdvanceTime(50, new SeededCombatRandom(1));
        if (restored.CameronGreetingRequest != null) throw new InvalidOperationException("The save forgot LVAR 15.");
        // Walkable hexes of the lower floors within range, and those reachable from where the dude walks there (elevation 0:
        // the map's start; elevation 1: beside its first ant), closed doors included as blockers.
        var start = new Dictionary<int, int> { [0] = entry.Hex, [1] = FalloutGrid.Neighbor(15686, 0)!.Value };
        int[] InRange(int e) => Enumerable.Range(0, 40000).Where(t => FalloutGrid.Distance(t, cameron) < TempleNpcDepartureProfile.GreetingDistance
            && world.Current.Doors.Navigation(e).Walkable(t)).ToArray();
        var lower = new[] { 0, 1 }.Select(e => new { Elevation = e, Walkable = InRange(e).Length,
            Reachable = InRange(e).Where(t => world.Current.Doors.Navigation(e).ReachableFrom(start[e]).Distance(t) >= 0).ToArray() }).ToArray();
        return new { temple.Greets, Cameron = cameron, Far = far, Near = near, LowerFloors = lower, Entry = new { entry.Hex, entry.Elevation } };
    }
    /// <summary>
    /// AI audit priority 8: zclscorp's destroy_p_proc in the Temple (arcaves) puts a tail in each radscorpion corpse: on the RPU
    /// the Small Scorpion Tail (591, the radscorpion PID 0x1000005), on Vanilla the Scorpion Tail (92). The ants (zclrat) get
    /// none. One tail taken survives save/load and the others are rebuilt from their corpses.
    /// </summary>
    private static object TempleScorpionTails(Func<int, MapDocument> load, MapCatalog catalog, IReadOnlyDictionary<int, AiPacket> packets,
        Func<int, Prototype> prototypes, ScriptDialogueProfile profile, bool rpu)
    {
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        int expected = rpu ? WorldSession.SmallScorpionTailPid : WorldSession.ScorpionTailPid;
        var scorpions = world.Current.Map.AllObjects.Where(o => ScorpionTails.Pid(world.Current.Map, o) != null).ToArray();
        if (scorpions.Length == 0 || scorpions.Any(o => ScorpionTails.Pid(world.Current.Map, o) != expected))
            throw new InvalidOperationException($"The Temple's zclscorp radscorpions did not verify ({scorpions.Length}).");
        var killed = world.DebugKillHostilesOnMap();
        ContainerItem[] Tails(WorldSession w, string key) => w.ContainerContents(key).Where(i => i.Source.Header.Pid is WorldSession.SmallScorpionTailPid
            or WorldSession.ScorpionTailPid && i.Quantity > 0).ToArray();
        var others = killed.Where(k => scorpions.All(s => s.Key != k)).ToArray();
        if (scorpions.Any(s => !killed.Contains(s.Key) || Tails(world, s.Key) is not [{ Quantity: 1 } tail] || tail.Source.Header.Pid != expected)
            || others.Length == 0 || others.Any(k => Tails(world, k).Length != 0))
            throw new InvalidOperationException("A Temple corpse did not hold exactly the tail its destroy_p_proc makes.");
        WorldSession Reload(WorldSession w) => WorldSession.Restore(load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(w.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile);
        world = Reload(world);
        if (scorpions.Any(s => Tails(world, s.Key).Length != 1)) throw new InvalidOperationException("Save/load lost a Temple scorpion tail.");
        var first = world.Defeated.First(d => d.Map == 3 && scorpions.Any(s => s.Key == d.Key));
        int beside = Enumerable.Range(0, 6).Select(r => FalloutGrid.Neighbor(first.Hex, r)).OfType<int>()
            .First(t => world.Current.Doors.Navigation(first.Elevation).Walkable(t) && world.Current.Travel.CanArrive(new(3, first.Elevation, t, 0)));
        world.Current.Travel.Arrive(new(3, first.Elevation, beside, 0));
        if (world.TakeItem(first.Key, Tails(world, first.Key).Single().Source.Key, 1, false) != ItemTakeStatus.Ready)
            throw new InvalidOperationException("The Temple scorpion tail could not be taken.");
        world = Reload(world);
        if (world.Carried.Count(c => c.Source.Header.Pid == expected) != 1 || Tails(world, first.Key).Length != 0
            || scorpions.Where(s => s.Key != first.Key).Any(s => Tails(world, s.Key).Length != 1))
            throw new InvalidOperationException("Save/load duplicated or lost the Temple scorpion tails.");
        return new { Pid = expected, Scorpions = scorpions.Length, OtherCorpses = others.Length, Taken = first.Key, Restored = true };
    }

    /// <summary>
    /// actemvil in arvillag: the dude caught stealing from Cameron (pickup_p_proc, LVAR 5 = 2) is attacked on sight, after
    /// Node013's float (actemvil.msg 160), and LVAR 5 goes back to 1. On a fresh village, GVAR 7 = 1 makes him hostile
    /// only on the RPU (Vanilla's critter_p_proc has no GVAR 7 branch): see the village fight's CameronInVillageFight.
    /// </summary>
    private static object CameronTheft(Func<int, MapDocument> load, IReadOnlyDictionary<int, AiPacket> packets, Func<int, Prototype> prototypes,
        ScriptDialogueProfile profile, bool rpu)
    {
        WorldSession Village()
        {
            var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile);
            world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
            Travel(world, 126); Travel(world, 4);
            return world;
        }
        var world = Village();
        var dice = new Queue<int>(); var random = new Random(11);
        world.ScriptRandom = (min, max) => dice.Count > 0 ? Math.Clamp(dice.Dequeue(), min, max) : random.Next(min, max + 1);
        MapObject cameron = Bound(world, "scripts/actemvil.int");
        StandFacing(world, cameron);
        if (world.FindEncounter(world.Location) != null) throw new InvalidOperationException("Cameron attacked before the theft.");
        world.BeginSteal(cameron.Key, false);
        var loot = world.StealItems ?? Array.Empty<StealItemView>();
        dice.Clear(); foreach (int v in new[] { 100, 100, 1, 100 }) dice.Enqueue(v); // steal roll fails, the catch roll succeeds
        StealMove move = loot.Length == 0 ? world.PlantItem(world.PlantItems!.OrderBy(p => p.Weight ?? long.MaxValue).First().Item, 1) : world.StealItem(loot[0].Key, 1);
        bool caught = world.EndSteal().Caught;
        int Lvar5() => world.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoHostilityProfile.CaughtVariable, 4, cameron.Header.Sid);
        int marked = Lvar5();
        var encounter = world.FindEncounter(world.Location);
        if (!caught || marked != ArroyoHostilityProfile.Caught || encounter == null || !encounter.FoeKeys.Contains(cameron.Key))
            throw new InvalidOperationException($"Cameron did not attack the thief he caught ({move.Status}, caught {caught}, LVAR 5 {marked}).");
        var fight = world.BeginCombat(encounter, world.PlayerWeapon(), new SeededCombatRandom(5));
        ScriptFloat[] floats = world.TakeScriptFloats();
        int calm = Lvar5();
        bool hostile = fight.Combatants.Single(c => c.Id == cameron.Key) is { Passive: false };
        world.AbandonCombat();
        if (calm != ArroyoHostilityProfile.Calm || !hostile || !floats.Any(f => f.Speaker == cameron.Key && f.Text.Length > 0))
            throw new InvalidOperationException($"Cameron's caught branch diverged: LVAR 5 {calm}, hostile {hostile}, floats {floats.Length}.");
        return new { Caught = caught, Lvar5 = new[] { marked, calm }, Float = floats.First(f => f.Speaker == cameron.Key).Text, Foes = encounter.FoeKeys.Length };
    }
    /// <summary>
    /// acbrahmn damage_p_proc (RPU and Vanilla): the dude's blow on a village brahmin sets GVAR 7 = 1, and the villagers whose
    /// critter_p_proc attacks on it join the fight against him.
    /// </summary>
    private static object BrahminBlow(Func<int, MapDocument> load, IReadOnlyDictionary<int, AiPacket> packets, Func<int, Prototype> prototypes,
        ScriptDialogueProfile profile)
    {
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        Travel(world, 126); Travel(world, 4);
        MapObject brahmin = Bound(world, VillageWanderProfile.BrahminProgram);
        // Beside the brahmin's footprint (a multihex critter: its neighbours are its own hexes).
        var near = world.Current.Doors.Navigation(brahmin.Header.Elevation);
        int beside = Enumerable.Range(0, 40000).Where(t => FalloutGrid.Distance(t, brahmin.Header.Tile) is 1 or 2 && near.Walkable(t))
            .OrderBy(t => FalloutGrid.Distance(t, brahmin.Header.Tile)).ThenBy(t => t).First();
        world.Current.Travel.Arrive(new(world.CurrentMap, brahmin.Header.Elevation, beside, 0));
        var manual = world.FindManualEncounter(world.Location);
        if (manual?.PassiveKeys?.Contains(brahmin.Key) != true || world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoHostilityProfile.EnemyGlobal) != 0)
            throw new InvalidOperationException("The brahmin is not a passive critter of a manual fight in the village.");
        var fight = world.BeginCombat(manual, world.PlayerWeapon(), new SeededCombatRandom(9));
        fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
        int passiveBefore = fight.Combatants.Count(c => c.Passive);
        bool hit = false;
        var statuses = new List<string>();
        for (int guard = 0; guard < 400 && !fight.Turn.Over && !hit; guard++)
        {
            var actor = fight.Active!;
            if (!actor.IsPlayer) { CombatAi.TakeTurn(fight); continue; }
            var target = fight.Get(brahmin.Key);
            var result = fight.Execute(CombatActionProposal.Attack(actor.Id, target.Id));
            if (result.Status == CombatActionStatus.OutOfRange
                && fight.Movement.Path(actor, h => FalloutGrid.Distance(h, target.Hex) <= 1) is { Length: > 0 } path && actor.ActionPoints > 0)
                result = fight.Execute(CombatActionProposal.Move(actor.Id, path[Math.Min(path.Length, actor.ActionPoints) - 1]));
            statuses.Add($"{result.Status}@{FalloutGrid.Distance(actor.Hex, target.Hex)}");
            if (result.Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn(actor.Id));
            hit = fight.Log.OfType<AttackResolved>().Any(a => a is { AttackerId: "player", Damage: > 0 } && a.TargetId == brahmin.Key);
        }
        if (!hit) throw new InvalidOperationException($"The dude never hurt the brahmin: over {fight.Turn.Over}, {string.Join(" ", statuses.Take(12))}, log {string.Join(" | ", fight.Log.OfType<AttackResolved>().Take(4))}.");
        // The brahmin dies at the first blow (one-hit cheat) and the fight ends; its damage_p_proc runs as the fight is applied.
        var (actions, killed) = Fight(fight, world);
        var status = world.CommitCombat(fight);
        int enemy = world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoHostilityProfile.EnemyGlobal);
        var revenge = world.FindManualEncounter(world.Location);
        string[] hostile = revenge?.FoeKeys.Where(k => revenge.PassiveKeys?.Contains(k) != true).ToArray() ?? Array.Empty<string>();
        string[] programs = hostile.Select(k => world.Current.Map.ScriptBindings.FirstOrDefault(b => b.Sid == world.Current.Map.AllObjects.First(o => o.Key == k).Header.Sid)?.Program.Path ?? "none").Distinct().OrderBy(p => p).ToArray();
        if (enemy != 1 || status != CombatCommitStatus.Ready || revenge == null || programs.Contains(VillageWanderProfile.BrahminProgram))
            throw new InvalidOperationException($"The brahmin's blow did not turn the village: GVAR 7 {enemy}, {status}, attackers {string.Join(",", programs)}.");
        return new { Brahmin = brahmin.Key, Enemy = enemy, PassiveBefore = passiveBefore, Killed = killed, Attackers = hostile.Length, Programs = programs };
    }

    /// <summary>
    /// acbrahmn use_obj_on_p_proc (ArroyoBrahminDrink): a Beer given to a village brahmin is drunk (one unit) and the brahmin lies
    /// down; it no longer strolls; a second Beer is drunk with no new fall; the save keeps it down; an entry to the map stands it
    /// up on the RPU (map_enter_p_proc's animate_stand_obj), while the Vanilla one stays down.
    /// </summary>
    private static object BrahminDrink(Func<int, MapDocument> load, MapCatalog catalog, IReadOnlyDictionary<int, AiPacket> packets, Func<int, Prototype> prototypes,
        ScriptDialogueProfile profile, bool rpu)
    {
        const int BeerPid = 124;
        var world = new WorldSession(load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        Travel(world, 126); Travel(world, 4);
        MapObject brahmin = Bound(world, VillageWanderProfile.BrahminProgram);
        Prototype beer = prototypes(BeerPid);
        var source = new MapObject($"grant:script:4:{brahmin.Key}:{BeerPid}", -1, 0, 0, brahmin.ContainerElevation,
            new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, beer.Fid, 0, brahmin.Header.Elevation, beer.Pid, 0, 0, 0, 0, -1, -1),
            0, 0, 0, beer.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
        world.Current.Items.GrantScriptItem(brahmin.Key, source, beer, 2);
        int Beers(WorldSession w) => w.Carried.Where(c => c.Source.Header.Pid == BeerPid).Sum(c => c.Quantity);
        CarriedItem Beer(WorldSession w) => w.Carried.First(c => c.Source.Header.Pid == BeerPid && c.Quantity > 0);
        if (!world.AcceptsItemUse(brahmin.Key) || world.BrahminLying(brahmin.Key) || Beers(world) != 2)
            throw new InvalidOperationException("The brahmin does not take items, or the dude holds no Beer.");
        // A carried item that is not one of its drinks: the script does not override (nothing happens).
        var other = world.Carried.FirstOrDefault(c => c.Source.Header.Pid != BeerPid && c.Quantity > 0);
        var refused = other == null ? null : world.UseItemOnScenery(other, brahmin.Key, false);
        var first = world.UseItemOnScenery(Beer(world), brahmin.Key, false);
        string[] falls = world.TakeBrahminDrinks();
        if (refused is { Status: SceneryItemUseStatus.Ready } || first.Status != SceneryItemUseStatus.Ready || !world.BrahminLying(brahmin.Key)
            || Beers(world) != 1 || !falls.SequenceEqual(new[] { brahmin.Key }))
            throw new InvalidOperationException($"The brahmin did not drink and lie down: {refused?.Status}, {first.Status}, lying {world.BrahminLying(brahmin.Key)}, beers {Beers(world)}.");
        var second = world.UseItemOnScenery(Beer(world), brahmin.Key, false);
        if (second.Status != SceneryItemUseStatus.Ready || Beers(world) != 0 || world.TakeBrahminDrinks().Length != 0)
            throw new InvalidOperationException("A lying brahmin did not drink the second Beer without a new fall.");
        // timed_event_p_proc's prone check: it stays on its hex while the others stroll.
        var dice = new SeededCombatRandom(17);
        int tile = world.EffectiveObject(4, brahmin).Header.Tile;
        var moved = new HashSet<string>(StringComparer.Ordinal);
        for (int t = 0; t < 2 * 600; t += 10) foreach (string key in world.AdvanceTime(10, dice).Wandered) moved.Add(key);
        if (moved.Contains(brahmin.Key) || world.EffectiveObject(4, brahmin).Header.Tile != tile || moved.Count == 0)
            throw new InvalidOperationException($"The lying brahmin strolled (or nobody did): {string.Join(",", moved)}.");
        var restored = WorldSession.Restore(load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, aiPackets: packets, runtimePrototype: prototypes, scriptProfile: () => profile);
        if (!restored.BrahminLying(brahmin.Key) || Beers(restored) != 0)
            throw new InvalidOperationException("The save did not keep the brahmin down or the Beer drunk.");
        var exit = world.Current.Map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017)
            .Select(o => o.State.GetValueOrDefault("destinationMap", int.MinValue)).First(d => d is not (4 or int.MinValue) && ArroyoPrologue.Maps.Contains(d));
        Travel(world, exit); Travel(world, 4);
        bool lyingAfterEntry = world.BrahminLying(brahmin.Key);
        if (lyingAfterEntry == rpu)
            throw new InvalidOperationException($"Re-entering the village: lying {lyingAfterEntry} (RPU stands it up, Vanilla does not).");
        return new { Brahmin = brahmin.Key, Drinks = new[] { first.Status.ToString(), second.Status.ToString() }, Refused = refused?.Status.ToString(),
            StrollersMoved = moved.Count, KeptOnLoad = true, ViaMap = exit, LyingAfterEntry = lyingAfterEntry };
    }

    internal static void Travel(WorldSession world, int to)
    {
        MapObject exit = world.Current.Map.ObjectLayers.SelectMany(l => l.Objects)
            .Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017 && o.State.GetValueOrDefault("destinationMap", int.MinValue) == to
                && world.Current.Doors.Navigation(o.Header.Elevation).Walkable(o.Header.Tile)).OrderBy(o => o.Header.Tile).First();
        world.Current.Travel.Arrive(new(world.CurrentMap, exit.Header.Elevation, exit.Header.Tile, 0));
        if (world.UseExit(false).Status != ExitStatus.Ready) throw new InvalidOperationException($"Travel to {to} failed.");
    }
}
