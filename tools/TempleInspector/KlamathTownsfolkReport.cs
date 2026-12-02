using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// KLA-001 real-data check of how Downtown's townsfolk answer the dude (<see cref="KlamathTownsfolkProfile"/>): the rule each
/// pinned RPU script verifies to; a citizen killed in a fight runs its damage_p_proc (GVAR 68 = 1, LVAR 5 = 1) and its
/// destroy_p_proc (karma, the town's opinion GVAR 48); the town then hostile, a bar girl attacks on sight (kcbgirl); a
/// citizen who catches the dude stealing (pickup_p_proc, LVAR 4 = 2) runs 3..10 hexes away and marks LVAR 4 = 1.
/// </summary>
public static class KlamathTownsfolkReport
{
    static readonly IReadOnlyDictionary<string, (int Team, int Packet, KlamathTownsfolkReaction Reaction, int Variable)> Expected =
        new Dictionary<string, (int, int, KlamathTownsfolkReaction, int)>
        {
            [KlamathTownsfolk.Citizen] = (43, 24, KlamathTownsfolkReaction.Flees, 4),
            [KlamathTownsfolk.Child] = (43, 15, KlamathTownsfolkReaction.Flees, 4),
            [KlamathTownsfolk.BuckhornCustomer] = (43, 24, KlamathTownsfolkReaction.Flees, 4),
            [KlamathTownsfolk.GoldenGeckoCustomer] = (50, 13, KlamathTownsfolkReaction.Flees, 4),
            [KlamathTownsfolk.Bob] = (43, 24, KlamathTownsfolkReaction.AttacksWhenCaught, 5),
            [KlamathTownsfolk.Aldo] = (43, 33, KlamathTownsfolkReaction.AttacksWhenCaught, 5),
            [KlamathTownsfolk.Yellow] = (51, 21, KlamathTownsfolkReaction.AttacksWhenCaught, 5),
            [KlamathTownsfolk.Trapper] = (43, 24, KlamathTownsfolkReaction.AttacksWhenCaught, 4),
            [KlamathTownsfolk.BarGirl] = (43, 14, KlamathTownsfolkReaction.AttacksWhenTownHostile, 0),
            [KlamathTownsfolk.Jenny] = (43, 14, KlamathTownsfolkReaction.AttacksWhenTownHostile, 5),
            [KlamathTownsfolk.Sally] = (43, 24, KlamathTownsfolkReaction.AttacksWhenHurt, 5),
            [KlamathTownsfolk.Sulvan] = (120, 24, KlamathTownsfolkReaction.AttacksWhenProvoked, 5),
            [ScriptDialogueProfile.ArdinProgram] = (43, 17, KlamathTownsfolkReaction.AttacksWhenCaught, 5),
        };

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var packets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);

        // The townsfolk scripts are pinned to their RPU copies: another installation (Vanilla) leaves them out of fights.
        if (profile.Program(KlamathTownsfolk.Citizen) == null)
            return new { Status = "KLAMATH_TOWNSFOLK_NOT_PINNED", Rules = Array.Empty<object>() };

        // 1. Each pinned script's rule.
        var rules = Expected.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e =>
        {
            IntProgram program = profile.Program(e.Key) ?? throw new InvalidOperationException($"{e.Key} is not a pinned program here.");
            KlamathTownsfolkRule rule = KlamathTownsfolkProfile.Verify(program) ?? throw new InvalidOperationException($"{e.Key} did not verify.");
            if ((rule.Team, rule.Packet, rule.Reaction, rule.Variable) != e.Value || rule.Reaction == KlamathTownsfolkReaction.Flees && rule.SecondVariable != 5)
                throw new InvalidOperationException($"{e.Key}: {rule} differs from {e.Value}.");
            return new { Program = e.Key, rule.Team, rule.Packet, Reaction = rule.Reaction.ToString(), rule.Variable, rule.SecondVariable };
        }).ToArray();

        WorldSession Fresh()
        {
            var w = new WorldSession(Load, PrologueWorldMap.CampaignMaps, 3, runtimePrototype: prototypes.Get, aiPackets: packets, scriptProfile: () => profile);
            w.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(10, 5, 5, 1, 4, 10, 5), new[] { CharacterTrait.HeavyHanded },
                new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Unarmed, CharacterSkill.Speech }, 25, 0));
            var dice = new Random(29);
            w.ScriptRandom = (min, max) => dice.Next(min, max + 1);
            if (w.LoadMapFromScript(PrologueWorldMap.Downtown).Status != ExitStatus.Ready) throw new InvalidOperationException("Could not reach Downtown.");
            return w;
        }

        // 2. A citizen struck down: damage_p_proc, then destroy_p_proc; the fighters are the scripts' teams and packets.
        var world = Fresh();
        MapObject citizen = Bound(world, KlamathTownsfolk.Citizen).First();
        Stand(world, citizen);
        int karma0 = world.ScriptVariable(IntVariableScope.GameGlobal, 0), town0 = world.ScriptVariable(IntVariableScope.GameGlobal, 48);
        var manual = world.FindManualEncounter(world.Location) ?? throw new InvalidOperationException("No fight could be opened beside the citizen.");
        var fight = world.BeginCombat(manual, world.PlayerWeapon(), new SeededCombatRandom(7));
        fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
        CombatantState struck = fight.Get(citizen.Key);
        var townsfolk = fight.Combatants.Where(c => !c.IsPlayer).Select(c => (c, Rule(world, profile, c.Id))).Where(t => t.Item2 != null)
            .Select(t => (t.c, t.Item2!)).ToArray();
        if (struck.Team != 43 || struck.Ai?.Number != 24 || townsfolk.Any(t => t.c.Team != t.Item2.Team || t.c.Ai?.Number != t.Item2.Packet))
            throw new InvalidOperationException($"A townsfolk fights with another team or packet: {string.Join(", ", townsfolk.Select(t => $"{t.c.Id} {t.c.Team}/{t.c.Ai?.Number}"))}.");
        Kill(fight, struck);
        int hostile = world.ScriptVariable(IntVariableScope.GameGlobal, KlamathTownsfolkProfile.HostileGlobal);
        int hurt = world.ScriptVariable(IntVariableScope.ScriptLocal, 5, PrologueWorldMap.Downtown, citizen.Header.Sid);
        Finish(fight);
        var commit = world.CommitCombat(fight);
        int karma1 = world.ScriptVariable(IntVariableScope.GameGlobal, 0), town1 = world.ScriptVariable(IntVariableScope.GameGlobal, 48);
        if (hostile != 1 || hurt != 1 || commit != CombatCommitStatus.Ready || !world.IsDefeated(PrologueWorldMap.Downtown, citizen.Key) || karma1 >= karma0 || town1 >= town0)
            throw new InvalidOperationException($"The citizen's death diverged: GVAR 68 {hostile}, LVAR 5 {hurt}, {commit}, karma {karma0}->{karma1}, town {town0}->{town1}.");

        // 3. The town hostile (GVAR 68 = 1): a bar girl who sees the dude attacks him.
        MapObject girl = Bound(world, KlamathTownsfolk.BarGirl).First();
        Stand(world, girl);
        var girlFight = world.FindEncounter(world.Location);
        if (girlFight == null || !girlFight.FoeKeys.Contains(girl.Key) || girlFight.PassiveKeys?.Contains(girl.Key) == true)
            throw new InvalidOperationException("The bar girl did not attack the dude once GVAR 68 was set.");

        // 4. A fresh town: a citizen catches the dude stealing (LVAR 4 = 2), does not attack, and runs 3..10 hexes away.
        var calm = Fresh();
        MapObject watcher = Bound(calm, KlamathTownsfolk.Citizen).First();
        Stand(calm, watcher);
        var dice = new Queue<int>(new[] { 100, 100, 1, 100 });
        var steadyRolls = new Random(31);
        calm.ScriptRandom = (min, max) => dice.Count > 0 ? Math.Clamp(dice.Dequeue(), min, max) : steadyRolls.Next(min, max + 1);
        var begin = calm.BeginSteal(watcher.Key, false);
        var loot = calm.StealItems ?? Array.Empty<StealItemView>();
        StealMove spotted = loot.Length > 0 ? calm.StealItem(loot[0].Key, 1) : calm.PlantItem(calm.PlantItems!.OrderBy(p => p.Weight ?? long.MaxValue).First().Item, 1);
        var end = calm.EndSteal();
        int caught = calm.ScriptVariable(IntVariableScope.ScriptLocal, 4, PrologueWorldMap.Downtown, watcher.Header.Sid);
        bool attacked = calm.FindEncounter(calm.Location)?.FoeKeys.Contains(watcher.Key) == true;
        string[] fled = calm.UpdateVillageFlight();
        int after = calm.ScriptVariable(IntVariableScope.ScriptLocal, 4, PrologueWorldMap.Downtown, watcher.Header.Sid);
        int ranTo = calm.Survivors.FirstOrDefault(s => s.Key == watcher.Key)?.Hex ?? watcher.Header.Tile;
        if (spotted.Status != StealMoveStatus.Caught || !end.Caught || caught != KlamathTownsfolkProfile.Caught || attacked || !fled.Contains(watcher.Key)
            || after != KlamathTownsfolkProfile.Calm || FalloutGrid.Distance(ranTo, watcher.Header.Tile) is < ArroyoHostilityProfile.FleeMin or > ArroyoHostilityProfile.FleeMax)
            throw new InvalidOperationException($"The citizen's flight diverged: {begin.Status} {spotted.Status} LVAR 4 {caught}->{after}, attack {attacked}, fled {string.Join(",", fled)}, {watcher.Header.Tile}->{ranTo}.");

        // 5. John Sullivan's pickup_p_proc (hcsulvan @2010): every catch floats a line and adds 1 to LVAR 7; from the second
        // catch on (LVAR 7 >= 1 before it) he attacks the thief (attack_complex), which opens a fight he starts.
        var gym = Fresh();
        MapObject sullivan = Bound(gym, KlamathTownsfolk.Sulvan).First();
        Stand(gym, sullivan);
        var sullivanDice = new Queue<int>();
        var sullivanRolls = new Random(37);
        gym.ScriptRandom = (min, max) => sullivanDice.Count > 0 ? Math.Clamp(sullivanDice.Dequeue(), min, max) : sullivanRolls.Next(min, max + 1);
        (int Lvar7, bool Attacks) Catch()
        {
            gym.BeginSteal(sullivan.Key, false);
            var goods = gym.StealItems ?? Array.Empty<StealItemView>();
            foreach (int v in new[] { 100, 100, 1, 100 }) sullivanDice.Enqueue(v); // the steal roll fails, the catch roll succeeds
            StealMove move = goods.Length > 0 ? gym.StealItem(goods[0].Key, 1) : gym.PlantItem(gym.PlantItems!.OrderBy(p => p.Weight ?? long.MaxValue).First().Item, 1);
            var theft = gym.EndSteal();
            sullivanDice.Clear();
            if (move.Status != StealMoveStatus.Caught || !theft.Caught) throw new InvalidOperationException($"Sullivan did not catch the dude: {move.Status}.");
            return (gym.ScriptVariable(IntVariableScope.ScriptLocal, 7, PrologueWorldMap.Downtown, sullivan.Header.Sid),
                gym.FindEncounter(gym.Location) is { } attack && attack.InitiatorKey == sullivan.Key);
        }
        var firstCatch = Catch();
        var secondCatch = Catch();
        if (firstCatch != (1, false) || secondCatch != (2, true))
            throw new InvalidOperationException($"Sullivan's catches diverged: first {firstCatch}, second {secondCatch}.");

        return new
        {
            Status = "KLAMATH_TOWNSFOLK_OK",
            Sullivan = new { sullivan.Key, First = new { firstCatch.Lvar7, firstCatch.Attacks }, Second = new { secondCatch.Lvar7, secondCatch.Attacks } },
            Rules = rules,
            CitizenDeath = new { citizen.Key, Townsfolk = townsfolk.Length, Hostile = hostile, Karma = new[] { karma0, karma1 }, Town = new[] { town0, town1 } },
            BarGirl = new { girl.Key, Initiator = girlFight.InitiatorKey, Foes = girlFight.FoeKeys.Length },
            Flight = new { watcher.Key, From = watcher.Header.Tile, To = ranTo, Lvar4 = new[] { caught, after } },
            OriginalReconstruction = "verified",
        };
    }

    static KlamathTownsfolkRule? Rule(WorldSession world, ScriptDialogueProfile profile, string key) =>
        world.Current.Map.FindObject(key) is { Header.Sid: not -1 } critter && world.Current.Map.FindScriptBinding(critter.Header.Sid) is { } binding
            && profile.Program(binding.Program.Path) is { } program ? KlamathTownsfolkProfile.Verify(program) : null;

    static void Kill(CombatSession fight, CombatantState target)
    {
        for (int guard = 0; guard < 400 && target.Alive && !fight.Turn.Over; guard++)
        {
            var actor = fight.Active!;
            if (!actor.IsPlayer) { CombatAi.TakeTurn(fight); continue; }
            var result = fight.Execute(CombatActionProposal.Attack(actor.Id, target.Id));
            if (result.Status == CombatActionStatus.OutOfRange && actor.ActionPoints > 0
                && fight.Movement.Path(actor, h => FalloutGrid.Distance(h, target.Hex) <= 1) is { Length: > 0 } path)
                result = fight.Execute(CombatActionProposal.Move(actor.Id, path[Math.Min(path.Length, actor.ActionPoints) - 1]));
            if (result.Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn(actor.Id));
        }
        if (target.Alive) throw new InvalidOperationException($"{target.Id} was not struck down.");
    }

    // The rest of the fight: the dude strikes whoever engages him and otherwise waits for the others to break off.
    static void Finish(CombatSession fight)
    {
        for (int guard = 0; guard < 6000 && !fight.Turn.Over; guard++)
        {
            var actor = fight.Active!;
            if (!actor.IsPlayer) { CombatAi.TakeTurn(fight); continue; }
            var foe = fight.Combatants.Where(c => KlamathTalkReport.Chased(c) && c.Alive && !c.Passive && (c.WhoHitMe != null || c.Engaging))
                .OrderBy(c => FalloutGrid.Distance(c.Hex, actor.Hex)).FirstOrDefault();
            if (foe == null) { if (!KlamathTalkReport.EndCombatIfAllowed(fight, actor)) fight.Execute(CombatActionProposal.EndTurn(actor.Id)); continue; }
            var result = fight.Execute(CombatActionProposal.Attack(actor.Id, foe.Id));
            if (result.Status == CombatActionStatus.OutOfRange && actor.ActionPoints > 0
                && fight.Movement.Path(actor, h => FalloutGrid.Distance(h, foe.Hex) <= 1) is { Length: > 0 } path)
                result = fight.Execute(CombatActionProposal.Move(actor.Id, path[Math.Min(path.Length, actor.ActionPoints) - 1]));
            if (result.Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn(actor.Id));
        }
        if (!fight.Turn.Over) throw new InvalidOperationException("The fight did not end.");
    }

    static MapObject[] Bound(WorldSession world, string program)
    {
        var sids = world.Current.Map.ScriptBindings.Where(b => b.Program.Path == program).Select(b => b.Sid).ToHashSet();
        return world.Current.Map.AllObjects.Where(o => sids.Contains(o.Header.Sid) && o.Header.Pid >> 24 == 1 && !world.IsDefeated(world.CurrentMap, o.Key)
            && (o.Header.Flags & HexNavigation.Hidden) == 0).OrderBy(o => o.Header.Tile).ToArray();
    }

    // In front of the critter, where it sees the dude.
    static void Stand(WorldSession world, MapObject target)
    {
        var nav = world.Current.Doors.Navigation(target.Header.Elevation);
        int hex = Enumerable.Range(0, 6).Select(d => (target.Header.Rotation + d) % 6).Select(d => FalloutGrid.Neighbor(target.Header.Tile, d)).OfType<int>().First(nav.Walkable);
        int facing = Enumerable.Range(0, 6).First(r => FalloutGrid.Neighbor(hex, r) == target.Header.Tile);
        world.Current.Travel.Arrive(new(world.CurrentMap, target.Header.Elevation, hex, facing));
    }
}
