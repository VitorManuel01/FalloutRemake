using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// CMP-001 on the installed data: Nagor's quest, Smoke joining in argarden (acdog), then two gecko fights with Smoke on
/// the dude's side, played by hand. The first one he survives (his HP, limbs and hex are kept and saved); in the second
/// he falls: acdog's destroy_p_proc (GVAR 191 = 4, MVAR 7 = 1) runs, his corpse lies there and gives no experience.
/// </summary>
public static class PartyReport
{
    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        if (!profile.SmokeVerified || !profile.GeckosVerified) throw new InvalidOperationException("acdog.int or argarden's geckos did not verify.");
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var packets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);
        var world = new WorldSession(Load, ArroyoPrologue.Maps, 3, aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        var random = new Random(11);
        world.ScriptRandom = (min, max) => random.Next(min, max + 1);
        ArroyoHostilityReport.Travel(world, 126); ArroyoHostilityReport.Travel(world, 4);
        SaveEqual Save() => new(world, Load, catalog.Source.Sha256, packets, prototypes, profile);

        // Nagor gives the quest (the prologue chain's path), then the dog waiting in argarden joins within 6 hexes.
        var nagorBinding = world.Current.Map.ScriptBindings.Single(b => b.Program.Path == ArroyoBratProfile.NagorProgram);
        MapObject nagor = world.Current.Map.AllObjects.Single(o => o.Header.Sid == nagorBinding.Sid);
        var talk = world.BeginScriptTalk(nagor.Key, false) ?? throw new InvalidOperationException("Nagor did not talk.");
        foreach (int choice in new[] { 1, 0, 0 }) { if (!talk.Open) break; talk = world.ChooseScriptTalk(Math.Min(choice, Math.Max(0, talk.Options.Length - 1))); }
        if (world.ActiveScriptTalk != null) world.AbandonScriptTalk();
        if (world.Smoke != SmokeStatus.Waiting) throw new InvalidOperationException($"Nagor's quest left Smoke {world.Smoke}.");
        ArroyoHostilityReport.Travel(world, 35);
        string smoke = world.SmokeKey ?? throw new InvalidOperationException("Smoke is not in argarden.");
        ArroyoHostilityReport.StandFacing(world, world.Current.Map.AllObjects.Single(o => o.Key == smoke));
        if (world.UpdateSmoke() is not { Status: SmokeStatus.Following } || world.PartyMembers().SingleOrDefault()?.Key != smoke)
            throw new InvalidOperationException($"Smoke did not join: {world.Smoke}, party {world.PartyMembers().Count}.");

        // 1. The Tough Lil Gecko attacks on sight; Smoke fights beside the dude on the nearest free hex.
        var tough = world.SpawnedCritters.First(g => g.Pid == ArroyoGeckoProfile.ToughPid);
        ArroyoHostilityReport.StandFacing(world, world.Current.Map.AllObjects.First(o => o.Key == tough.Key));
        var encounter = world.FindEncounter(world.Location) ?? throw new InvalidOperationException("The Tough Lil Gecko did not attack.");
        var fight = world.BeginCombat(encounter, world.PlayerWeapon(), new SeededCombatRandom(2));
        fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
        CombatantState ally = fight.Combatants.SingleOrDefault(c => c.PartyMember) ?? throw new InvalidOperationException("Smoke is not in the fight.");
        int startHex = ally.Hex;
        if (ally.Id != smoke || ally.Team != 0 || ally.IsPlayer || FalloutGrid.Distance(startHex, world.Location.Hex) != 1)
            throw new InvalidOperationException($"Smoke joined as {ally.Id} team {ally.Team} at {startHex}, dude at {world.Location.Hex}.");
        var first = Play(fight, ally, biteOnce: false, allyFinisherTarget: tough.Key);
        int xp0 = world.Experience;
        var firstStatus = world.CommitCombat(fight);
        int firstXp = world.Experience - xp0;
        if (fight.Log.OfType<CombatantDied>().SingleOrDefault(d => d.CombatantId == tough.Key) is not { Experience: 0 } death
            || death.KillerId != smoke || world.Defeated.Single(d => d.Key == tough.Key).PartyKiller != smoke)
            throw new InvalidOperationException("Smoke's kill was not recorded with zero XP.");
        SurvivingCritter? kept = world.Survivors.SingleOrDefault(s => s.Key == smoke);
        if (firstStatus != CombatCommitStatus.Ready || !ally.Alive || world.Smoke != SmokeStatus.Following || kept == null
            || kept.HitPoints != ally.HitPoints || kept.Hex != ally.Hex || world.EffectiveObject(35, world.Current.Map.AllObjects.Single(o => o.Key == smoke)).State["hp"] != ally.HitPoints)
            throw new InvalidOperationException($"Smoke's first fight diverged: {firstStatus}, alive {ally.Alive}, {world.Smoke}, kept {kept?.HitPoints}/{kept?.Hex} vs {ally.HitPoints}/{ally.Hex}.");
        var afterFirst = Save();
        if (!afterFirst.Equal || afterFirst.Restored.PartyMembers().SingleOrDefault()?.State["hp"] != ally.HitPoints)
            throw new InvalidOperationException("The save after Smoke's first fight did not restore equal.");

        // 2. A fight the dude starts beside a Little Gecko: Smoke bites it once and then holds; the gecko goes for him until he falls.
        MapObject little = world.Current.Map.AllObjects.Where(o => o.Header.Pid == ArroyoGeckoProfile.LittlePid && !world.IsDefeated(35, o.Key))
            .OrderBy(o => FalloutGrid.Distance(o.Header.Tile, world.Location.Hex)).First();
        ArroyoHostilityReport.StandFacing(world, little);
        var manual = world.FindManualEncounter(world.Location) ?? throw new InvalidOperationException("No manual encounter beside the Little Gecko.");
        var second = world.BeginCombat(manual, world.PlayerWeapon(), new SeededCombatRandom(9));
        second.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
        CombatantState fallen = second.Combatants.Single(c => c.PartyMember);
        int hpBefore = fallen.HitPoints;
        var secondPlay = Play(second, fallen, biteOnce: true);
        int xpBefore = world.Experience;
        var secondStatus = world.CommitCombat(second);
        int dog = world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoSmokeProfile.DogGlobal);
        int mvar7 = world.ScriptVariable(IntVariableScope.Map, SmokeDeathProfile.MapVariable, 35);
        int foeXp = second.Log.OfType<CombatantDied>().Where(d => d.CombatantId != smoke).Sum(d => d.Experience);
        if (secondStatus != CombatCommitStatus.Ready || fallen.Alive || dog != SmokeDeathProfile.DeadValue || mvar7 != 1 || world.Smoke != SmokeStatus.Dead
            || !world.IsDefeated(35, smoke) || world.HidesObject(35, smoke) || world.PartyMembers().Count != 0
            || second.Log.OfType<CombatantDied>().Single(d => d.CombatantId == smoke).Experience != 0 || world.Experience - xpBefore != foeXp)
            throw new InvalidOperationException($"Smoke's fall diverged: {secondStatus}, alive {fallen.Alive}, GVAR191 {dog}, MVAR7 {mvar7}, {world.Smoke}, "
                + $"hidden {world.HidesObject(35, smoke)}, XP {world.Experience - xpBefore} vs {foeXp}.");
        var afterFall = Save();
        if (!afterFall.Equal || afterFall.Restored.Smoke != SmokeStatus.Dead || !afterFall.Restored.IsDefeated(35, smoke))
            throw new InvalidOperationException("The save after Smoke's fall did not restore equal.");
        return new
        {
            Status = "PARTY_REPORT_OK",
            Smoke = smoke,
            First = new { Start = startHex, first.Turns, first.Bites, first.Refusals, End = new { ally.Hex, ally.HitPoints, ally.Stats.MaxHitPoints }, PartyKill = tough.Key, Experience = firstXp, Saved = afterFirst.Equal },
            Second = new { Before = hpBefore, secondPlay.Turns, secondPlay.Bites, DogGlobal = dog, Mvar7 = mvar7, Corpse = fallen.Hex, Experience = foeXp, Saved = afterFall.Equal },
        };
    }

    private sealed class SaveEqual
    {
        public WorldSession Restored { get; }
        public bool Equal { get; }
        public SaveEqual(WorldSession world, Func<int, MapDocument> load, string sha, IReadOnlyDictionary<int, AiPacket> packets, PrototypeCatalog prototypes, ScriptDialogueProfile profile)
        {
            Restored = WorldSession.Restore(load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(sha))), sha, 3,
                aiPackets: packets, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
            Equal = CheckpointFile.Encode(Restored.Capture(sha)).SequenceEqual(CheckpointFile.Encode(world.Capture(sha)));
        }
    }

    /// <summary>
    /// Plays the fight as a player would: the AI takes the foes' turns; Smoke (by hand) walks to the nearest foe that is after
    /// someone and bites it (once only with <paramref name="biteOnce"/>, then he holds); the dude strikes only after Smoke bit.
    /// Smoke's own turn is checked to be the player's: the AI refuses it and the dude's actions are refused to him.
    /// </summary>
    private static (int Turns, int Bites, string[] Refusals) Play(CombatSession fight, CombatantState ally, bool biteOnce, string? allyFinisherTarget = null)
    {
        int actions = 0, turns = 0, bites = 0;
        var refusals = new List<string>();
        while (!fight.Turn.Over && actions++ < 6000)
        {
            CombatantState actor = fight.Active!;
            if (!actor.PlayerControlled) { CombatAi.TakeTurn(fight); continue; }
            if (actor.WhoHitMe == "player" && actor.PartyMember) throw new InvalidOperationException("Smoke holds the dude as his danger.");
            if (actor.PartyMember && refusals.Count == 0)
            {
                turns++;
                try { CombatAi.TakeTurn(fight); throw new InvalidOperationException("The AI played Smoke's turn."); }
                catch (InvalidOperationException e) when (e.Message.Contains("never automated", StringComparison.Ordinal)) { refusals.Add("ai"); }
                foreach (var proposal in new[] { CombatActionProposal.OpenInventory(actor.Id), CombatActionProposal.LeaveCombat(actor.Id), CombatActionProposal.UndoMove(actor.Id) })
                    if (fight.Preview(proposal).Status is var status && status != CombatActionStatus.Ready) refusals.Add($"{proposal.Kind}:{status}");
                    else throw new InvalidOperationException($"Smoke may {proposal.Kind}.");
            }
            else if (actor.PartyMember) turns++;
            // Smoke holds after his one bite; the dude waits for Smoke's first bite and, in the fall, for Smoke to fall.
            bool holds = actor.PartyMember ? biteOnce && bites > 0
                : bites == 0 || biteOnce && ally.Alive || allyFinisherTarget != null && fight.Get(allyFinisherTarget).Alive;
            var target = holds ? null : actor.PartyMember && allyFinisherTarget != null && fight.Get(allyFinisherTarget) is { InFight: true } priority
                ? priority : fight.Combatants.Where(c => c.Team != 0 && c.InFight && (actor.PartyMember || c.WhoHitMe != null || c.Engaging))
                .OrderBy(c => FalloutGrid.Distance(c.Hex, actor.Hex)).ThenBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault();
            if (target == null) { fight.Execute(CombatActionProposal.EndTurn(actor.Id)); continue; }
            var attack = CombatActionProposal.Attack(actor.Id, target.Id);
            // Exercise a finishing bite without making a low-HP gecko flee before it enters the dog's reach.
            bool finishingBite = actor.PartyMember && allyFinisherTarget == target.Id && fight.Preview(attack).Status == CombatActionStatus.Ready;
            int beforeBite = target.HitPoints;
            if (finishingBite) target.HitPoints = 1;
            var result = fight.Execute(attack);
            if (finishingBite && target.Alive) target.HitPoints = beforeBite;
            if (result.Status == CombatActionStatus.Ready && actor.PartyMember) bites++;
            if (result.Status == CombatActionStatus.OutOfRange && fight.Movement.Path(actor, h => FalloutGrid.Distance(h, target.Hex) <= 1) is { Length: > 0 } path
                && actor.StepsAffordable(path.Length) is int steps and > 0)
                result = fight.Execute(CombatActionProposal.Move(actor.Id, path[steps - 1]));
            if (result.Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn(actor.Id));
        }
        if (!fight.Turn.Over) throw new InvalidOperationException("The party fight did not end.");
        if (bites == 0 || refusals.Count != 4) throw new InvalidOperationException($"Smoke never bit ({bites}) or his turn was not the player's ({string.Join(",", refusals)}).");
        return (turns, bites, refusals.ToArray());
    }
}
