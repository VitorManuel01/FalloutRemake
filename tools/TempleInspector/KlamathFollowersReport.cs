using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// AI audit priority 5, real RPU data (<see cref="KlamathFollowers"/>): Torr's Canyon rescue (set_critter by GVAR 391,
/// Node002 → Node003 → Node940, critter_p_proc's escort and leave_player near 19450) and Yellow fed with dried meat
/// (Node920 → Node002, team 0 for the visit, critter_p_proc's following), each through save/load.
/// </summary>
public static class KlamathFollowersReport
{
    const int RescueQuest = 391, TorrMissing = 71, Karma = 0, Reputation = 48, DriedMeat = 284, YellowGift = 298;

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var packets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);
        if (profile.Program(KlamathFollowers.TorrProgram)?.Source.Sha256 != KlamathMerchants.RpuPrograms[KlamathFollowers.TorrProgram].Sha256
            || profile.Program(KlamathTownsfolk.Yellow) is not { } yellowProgram || !KlamathFollowers.IsVerifiedYellow(yellowProgram))
            return new { Status = "KLAMATH_FOLLOWERS_NOT_PINNED" };

        WorldSession Seeded(WorldSession w, int seed)
        {
            var dice = new Random(seed);
            w.ScriptRandom = (min, max) => dice.Next(min, max + 1);
            return w;
        }
        WorldSession Fresh()
        {
            var w = new WorldSession(Load, PrologueWorldMap.CampaignMaps, 3, runtimePrototype: prototypes.Get, aiPackets: packets, scriptProfile: () => profile);
            w.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(10, 5, 5, 1, 4, 10, 5), new[] { CharacterTrait.HeavyHanded },
                new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Unarmed, CharacterSkill.Speech }, 25, 0));
            Seeded(w, 41);
            if (w.LoadMapFromScript(PrologueWorldMap.Downtown).Status != ExitStatus.Ready) throw new InvalidOperationException("Could not reach Downtown.");
            return w;
        }
        WorldCheckpoint Save(WorldSession w) => CheckpointFile.Decode(CheckpointFile.Encode(w.Capture(catalog.Source.Sha256)));
        WorldSession Reload(WorldCheckpoint saved, int map, int seed = 43) => Seeded(WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, saved,
            catalog.Source.Sha256, 3, runtimePrototype: prototypes.Get, aiPackets: packets, scriptProfile: () => profile), seed);
        int Global(WorldSession w, int index) => w.ScriptVariable(IntVariableScope.GameGlobal, index);
        int Local(WorldSession w, MapObject npc, int index) => w.ScriptVariable(IntVariableScope.ScriptLocal, index, w.CurrentMap, npc.Header.Sid);
        MapObject Actor(WorldSession w, string program) => w.Current.Map.AllObjects.Single(o => o.Header.Pid >> 24 == 1
            && w.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == program));
        MapObject Live(WorldSession w, MapObject source) => w.EffectiveObject(w.CurrentMap, source);
        bool Hidden(WorldSession w, MapObject source) => (Live(w, source).Header.Flags & HexNavigation.Hidden) != 0;
        int Count(WorldSession w, int pid) => w.Carried.Where(i => i.Source.Header.Pid == pid).Sum(i => i.Quantity);
        void Place(WorldSession w, int hex) => w.Current.Travel.Arrive(new(w.CurrentMap, 0, hex, 0));
        // critter_p_proc runs at the townsfolk cadence; a few seconds of game time give it many calls.
        string[] Pass(WorldSession w, int ticks, int seed)
        {
            var dice = new SeededCombatRandom((ulong)seed);
            var moved = new HashSet<string>(StringComparer.Ordinal);
            for (int t = 0; t < ticks; t += 10) foreach (string key in w.AdvanceTime(10, dice).Wandered) moved.Add(key);
            return moved.ToArray();
        }
        // A free hex next to the critter.
        void StandBy(WorldSession w, MapObject npc)
        {
            var nav = w.Current.Doors.Navigation(0);
            int tile = Live(w, npc).Header.Tile;
            int hex = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(tile, d)).OfType<int>().First(h => nav.Walkable(h) && !nav.IsExit(h));
            Place(w, hex);
        }
        ScriptTalkView Talk(WorldSession w, MapObject npc, params string[] nodes)
        {
            StandBy(w, npc);
            var view = w.BeginScriptTalk(npc.Key, false) ?? throw new InvalidOperationException($"Could not talk to {npc.Key}: {w.CanBeginScriptTalk(npc.Key, false)}.");
            foreach (string node in nodes)
            {
                int choice = Array.IndexOf(view.OptionProcedureNames, node);
                if (!view.Open || choice < 0)
                    throw new InvalidOperationException($"{npc.Key} did not offer {node}: {view.Stop} {view.Problem}; options {string.Join(", ", view.OptionProcedureNames)}.");
                view = w.ChooseScriptTalk(choice) ?? throw new InvalidOperationException($"The talk with {npc.Key} vanished after {node}.");
            }
            return view;
        }
        void Close(WorldSession w, ScriptTalkView view)
        {
            for (int guard = 0; guard < 12 && view.Open; guard++)
            {
                int bye = view.Stop == IntDialogueStop.AwaitingChoice ? Math.Max(0, Array.IndexOf(view.OptionProcedureNames, "Node999")) : 0;
                view = w.ChooseScriptTalk(bye) ?? throw new InvalidOperationException("A talk vanished while closing it.");
            }
            if (view.Open || view.Problem != null || w.CanBeginScriptTalk("-", false) == ScriptTalkStatus.AlreadyTalking) throw new InvalidOperationException($"A talk did not close: {view.Stop} {view.Problem}.");
        }
        // A walkable hex at a distance from `center` within [min, max], that is also farther than `away` from `other`.
        int Spot(WorldSession w, int center, int min, int max, int other = -1, int away = 0)
        {
            var nav = w.Current.Doors.Navigation(0);
            int torrTile = w.Location.Hex; // beside Torr (his own hex blocks)
            return Enumerable.Range(0, 40000).Where(h => HexNavigation.Valid(h) && nav.Walkable(h) && !nav.IsExit(h) && !nav.IsHazard(h)
                    && FalloutGrid.Distance(h, center) >= min && FalloutGrid.Distance(h, center) <= max
                    && (other < 0 || FalloutGrid.Distance(h, other) > away))
                .OrderBy(h => FalloutGrid.Distance(h, center)).ThenBy(h => h)
                .First(h => nav.FindRoute(h, torrTile).Status == RouteStatus.Ready);
        }

        // 1. Before anyone asks for the rescue (GVAR 391 == 0), set_critter hides the Canyon Torr: no talk, no walk.
        var world = Fresh();
        if (world.LoadMapFromScript(PrologueWorldMap.Canyon).Status != ExitStatus.Ready) throw new InvalidOperationException("Could not reach the Canyon.");
        MapObject torr = Actor(world, KlamathFollowers.TorrProgram);
        int torrHome = torr.Header.Tile;
        if (!Hidden(world, torr) || world.CanBeginScriptTalk(torr.Key, false) == ScriptTalkStatus.Ready || Global(world, RescueQuest) != 0)
            throw new InvalidOperationException("The Canyon Torr is drawn or talks before the rescue was asked.");
        Pass(world, 300, 5);
        if (Live(world, torr).Header.Tile != torrHome) throw new InvalidOperationException("The hidden Canyon Torr moved.");

        // 2. Torr goes missing (GVAR 71 = 1) on the Duntons' rustling route (Dunton's Node975, Torr's Node018 → Node930 on the
        // Grazing, as --klamath-talk-report runs it); back in Downtown Ardin's Node950 (or Maida's Node991) asks for the rescue.
        world = Fresh();
        Rustle(world);
        var asked = AskRescue(world);

        // 3. On the Canyon he stands where the MAP has him, set_critter sets MVAR 4 = 1, and his talk reaches Node940.
        if (world.LoadMapFromScript(PrologueWorldMap.Canyon).Status != ExitStatus.Ready) throw new InvalidOperationException("Could not reach the Canyon after the rescue was asked.");
        torr = Actor(world, KlamathFollowers.TorrProgram);
        if (Hidden(world, torr) || Live(world, torr).Header.Tile != torrHome
            || world.ScriptVariable(IntVariableScope.Map, KlamathFollowers.TorrPresent, PrologueWorldMap.Canyon) != 1)
            throw new InvalidOperationException("The Canyon Torr is not shown with GVAR 391 == 1 (or MVAR 4 is not 1).");
        var talk = Talk(world, torr, "Node003", "Node940");
        Close(world, talk);
        if (Local(world, torr, KlamathFollowers.TorrEscorting) != 1) throw new InvalidOperationException("Torr's Node940 did not set LVAR 10 = 1.");

        // 4. The dude walks off (but stays 14+ hexes from 19450): Torr runs after him, to within 5 hexes; a load keeps it.
        int away = Spot(world, KlamathFollowers.TorrHomeHex, KlamathFollowers.TorrHomeDistance + 4, KlamathFollowers.TorrHomeDistance + 12,
            Live(world, torr).Header.Tile, KlamathFollowers.TorrFollowDistance + 3);
        Place(world, away);
        world.TakeCritterRuns();
        string[] moved = Pass(world, 60, 7);
        int followed = Live(world, torr).Header.Tile;
        var runs = world.TakeCritterRuns().Where(r => r.Key == torr.Key).ToArray();
        if (!moved.Contains(torr.Key) || runs.Length == 0 || !runs.All(r => r.Running)
            || FalloutGrid.Distance(followed, world.Location.Hex) > KlamathFollowers.TorrFollowDistance + 1)
            throw new InvalidOperationException($"Torr did not run after the dude: at {followed}, dude at {world.Location.Hex}, {runs.Length} runs.");
        var escortSave = Save(world);
        var loaded = Reload(escortSave, PrologueWorldMap.Canyon);
        if (Hidden(loaded, torr) || Live(loaded, torr).Header.Tile != followed || Local(loaded, torr, KlamathFollowers.TorrEscorting) != 1)
            throw new InvalidOperationException("Save/load lost Torr's escort (visibility, position or LVAR 10).");

        // 5. Within 14 hexes of 19450 he leaves the player: float 600, GVAR 391 = 2, GVAR 71 = 0, LVAR 10 = 0, 200 XP,
        // +5 Klamath reputation, +50 karma. He stays drawn this visit and stops following.
        world = loaded;
        int xp0 = world.Experience, karma0 = Global(world, Karma), town0 = Global(world, Reputation);
        // tile_distance(dude, 19450) < 14: at 14 he keeps escorting, at 13 he leaves.
        int edge = Spot(world, KlamathFollowers.TorrHomeHex, KlamathFollowers.TorrHomeDistance, KlamathFollowers.TorrHomeDistance);
        Place(world, edge);
        Pass(world, 30, 8);
        if (Global(world, RescueQuest) != KlamathFollowers.RescueAsked || Local(world, torr, KlamathFollowers.TorrEscorting) != 1 || world.Experience != xp0)
            throw new InvalidOperationException("Torr left the player 14 hexes from 19450.");
        int home = Spot(world, KlamathFollowers.TorrHomeHex, KlamathFollowers.TorrHomeDistance - 1, KlamathFollowers.TorrHomeDistance - 1);
        Place(world, home);
        world.TakeScriptFloats(); world.TakeTownsfolkRemarks();
        Pass(world, 30, 9);
        var floats = world.TakeScriptFloats().Where(f => f.Speaker == torr.Key).Select(f => f.Text).ToArray();
        if (Global(world, RescueQuest) != KlamathFollowers.RescueDone || Global(world, TorrMissing) != 0
            || Local(world, torr, KlamathFollowers.TorrEscorting) != 0 || world.Experience - xp0 != 200
            || Global(world, Karma) - karma0 != 50 || Global(world, Reputation) - town0 != 5 || floats.Length != 1)
            throw new InvalidOperationException($"leave_player did not run once: GVAR 391={Global(world, RescueQuest)}, LVAR 10={Local(world, torr, KlamathFollowers.TorrEscorting)}, "
                + $"XP +{world.Experience - xp0}, karma +{Global(world, Karma) - karma0}, town +{Global(world, Reputation) - town0}, floats {floats.Length}.");
        int handedOver = Live(world, torr).Header.Tile;
        var far = Spot(world, KlamathFollowers.TorrHomeHex, KlamathFollowers.TorrHomeDistance + 4, KlamathFollowers.TorrHomeDistance + 12,
            handedOver, KlamathFollowers.TorrFollowDistance + 3);
        Place(world, far);
        Pass(world, 60, 11);
        if (Hidden(world, torr) || Live(world, torr).Header.Tile != handedOver || world.Experience - xp0 != 200)
            throw new InvalidOperationException("Torr vanished, kept following or paid again after leave_player.");

        // 6. map_enter_p_proc (on a load and on the next entry) runs set_critter with GVAR 391 == 2: he is gone.
        var after = Reload(Save(world), PrologueWorldMap.Canyon);
        bool hiddenOnLoad = Hidden(after, torr);
        if (after.LoadMapFromScript(PrologueWorldMap.Downtown).Status != ExitStatus.Ready
            || after.LoadMapFromScript(PrologueWorldMap.Canyon).Status != ExitStatus.Ready || !hiddenOnLoad || !Hidden(after, torr))
            throw new InvalidOperationException("Torr stays on the Canyon after the rescue ended (load or re-entry).");

        // 7. Yellow fed with dried meat: Node001 → Node920 → Node002.
        var yellowResult = FeedYellow(Fresh());

        return new
        {
            Status = "KLAMATH_FOLLOWERS_OK",
            Torr = new
            {
                Key = torr.Key, MapHex = torrHome, HiddenBeforeRescue = true, Asked = asked,
                Escort = new { DudeAt = away, TorrAt = followed, Runs = runs.Length, SavedAndLoaded = true },
                LeavePlayer = new { DudeAt = home, Float = floats[0], Experience = 200, Karma = 50, Reputation = 5, TorrStaysAt = handedOver },
                HiddenOnLoad = hiddenOnLoad, HiddenOnReentry = true,
            },
            Yellow = yellowResult,
        };

        void Rustle(WorldSession w)
        {
            MapObject buck = w.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 1
                && w.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && b.Program.Path == "scripts/kcdunton.int")).OrderBy(o => o.Header.Tile).First();
            var offer = Talk(w, buck, "Node003", "Node006", "Node010", "Node975");
            if (offer.MapLoad != ExitStatus.Ready || w.CurrentMap != PrologueWorldMap.Grazing)
                throw new InvalidOperationException($"Dunton's Node975 did not take the dude to the Grazing: {offer.Stop} {offer.Problem}.");
            if (w.FindEncounter(w.Location) is { } scorpions)
            {
                var fight = w.BeginCombat(scorpions, w.PlayerWeapon(), new SeededCombatRandom(3));
                fight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
                ArroyoHostilityReport.Fight(fight, w);
                if (w.CommitCombat(fight) != CombatCommitStatus.Ready) throw new InvalidOperationException("The Grazing scorpion fight did not commit.");
            }
            Close(w, Talk(w, Actor(w, KlamathFollowers.TorrProgram), "Node018"));
            if (Global(w, TorrMissing) != 1) throw new InvalidOperationException("Torr's Node930 did not set GVAR 71 = 1.");
            Pass(w, 30, 3);
            if (w.LoadMapFromScript(PrologueWorldMap.Downtown).Status != ExitStatus.Ready) throw new InvalidOperationException("Could not return to Downtown.");
        }

        object AskRescue(WorldSession w)
        {
            // Breadth-first over the two askers' options until an option calls the rescue node.
            foreach (var (program, node) in new[] { (ScriptDialogueProfile.ArdinProgram, "Node950"), ("scripts/kcmaida.int", "Node991") })
            {
                var start = Save(w);
                var queue = new Queue<int[]>();
                queue.Enqueue(Array.Empty<int>());
                for (int tried = 0; queue.Count > 0 && tried < 600; tried++)
                {
                    int[] path = queue.Dequeue();
                    var probe = Reload(start, PrologueWorldMap.Downtown);
                    MapObject npc = Actor(probe, program);
                    StandBy(probe, npc);
                    var view = probe.BeginScriptTalk(npc.Key, false);
                    foreach (int choice in path)
                        view = view is { Open: true } && choice < view.Options.Length ? probe.ChooseScriptTalk(choice) : null;
                    if (view is not { Open: true }) continue;
                    int target = Array.IndexOf(view.OptionProcedureNames, node);
                    if (target >= 0)
                    {
                        Close(probe, probe.ChooseScriptTalk(target)!);
                        if (Global(probe, RescueQuest) != KlamathFollowers.RescueAsked)
                            throw new InvalidOperationException($"{program} {node} did not set GVAR 391 = 1.");
                        world = probe;
                        return new { Program = program, Node = node, Path = path.Append(target).ToArray() };
                    }
                    if (path.Length < 7)
                        for (int i = 0; i < view.Options.Length; i++) queue.Enqueue(path.Append(i).ToArray());
                }
            }
            throw new InvalidOperationException("No Maida or Ardin route reached the rescue (Node991 / Node950).");
        }

        object FeedYellow(WorldSession w)
        {
            MapObject yellow = Actor(w, KlamathTownsfolk.Yellow);
            var meat = w.DebugGrantableItems().FirstOrDefault(i => i.Pid == DriedMeat)
                ?? throw new InvalidOperationException("No dried meat (PID 284) lies in a Downtown container.");
            if (w.DebugGrantItem(meat.OwnerKey, meat.ItemKey, 1) != ItemTakeStatus.Ready) throw new InvalidOperationException("Could not take a dried meat.");
            int meat0 = Count(w, DriedMeat), gift0 = Count(w, YellowGift), town0 = Global(w, Reputation);
            var view = Talk(w, yellow, "Node920");
            Close(w, view);
            if (Local(w, yellow, KlamathFollowers.YellowFed) != 1 || Count(w, DriedMeat) != meat0 - 1 || Count(w, YellowGift) != gift0 + 1
                || Global(w, Reputation) != town0 + 3 || Live(w, yellow).State.GetValueOrDefault("team", -1) != 0)
                throw new InvalidOperationException($"Yellow's Node002 did not run: LVAR 7={Local(w, yellow, KlamathFollowers.YellowFed)}, meat {Count(w, DriedMeat)}, "
                    + $"gift {Count(w, YellowGift)}, town {Global(w, Reputation)}, team {Live(w, yellow).State.GetValueOrDefault("team", -1)}.");
            // Fed, he talks Node005 (a float) and stays out of the dude's fights while on team 0.
            if (w.FindManualEncounter(w.Location) is { } fight && fight.FoeKeys.Contains(yellow.Key))
                throw new InvalidOperationException("Yellow on the dude's team is a foe of a manual fight.");

            var nav = w.Current.Doors.Navigation(0);
            int from = Live(w, yellow).Header.Tile;
            int far = Enumerable.Range(0, 40000).Where(h => HexNavigation.Valid(h) && nav.Walkable(h) && !nav.IsExit(h) && !nav.IsHazard(h)
                    && FalloutGrid.Distance(h, from) is >= 10 and <= 14)
                .OrderBy(h => h).First(h => nav.FindRoute(h, w.Location.Hex).Status == RouteStatus.Ready);
            Place(w, far);
            w.TakeCritterRuns();
            Pass(w, 60, 13);
            int now = Live(w, yellow).Header.Tile;
            var runs = w.TakeCritterRuns().Where(r => r.Key == yellow.Key).ToArray();
            if (runs.Length == 0 || FalloutGrid.Distance(now, w.Location.Hex) > KlamathFollowers.YellowFollowDistance + 1)
                throw new InvalidOperationException($"Fed Yellow did not run after the dude: at {now}, dude at {w.Location.Hex}.");

            // map_enter_p_proc on the load writes team 51 back; LVAR 7 still makes him follow.
            var loaded = Reload(Save(w), PrologueWorldMap.Downtown);
            if (Live(loaded, yellow).Header.Tile != now || Local(loaded, yellow, KlamathFollowers.YellowFed) != 1
                || Live(loaded, yellow).State.GetValueOrDefault("team", -1) == 0)
                throw new InvalidOperationException("Save/load lost Yellow's position or LVAR 7, or kept team 0.");
            int again = Enumerable.Range(0, 40000).Where(h => HexNavigation.Valid(h) && nav.Walkable(h) && !nav.IsExit(h) && !nav.IsHazard(h)
                    && FalloutGrid.Distance(h, now) is >= 10 and <= 14)
                .OrderBy(h => h).First(h => nav.FindRoute(h, loaded.Location.Hex).Status == RouteStatus.Ready);
            Place(loaded, again);
            Pass(loaded, 60, 17);
            int last = Live(loaded, yellow).Header.Tile;
            if (FalloutGrid.Distance(last, loaded.Location.Hex) > KlamathFollowers.YellowFollowDistance + 1)
                throw new InvalidOperationException($"Yellow stopped following after a load: at {last}, dude at {loaded.Location.Hex}.");
            // Still on team 0 in this visit (w was never reloaded): a fight he perceives the dude in takes him in on the dude's
            // side (CE _combatai_notify_friends), playing his own turns; the commit keeps him standing or fallen.
            var target = w.DebugKlamathTrainingTargets().Where(o => o.Key != yellow.Key).FirstOrDefault()
                ?? throw new InvalidOperationException("No Downtown townsfolk to fight beside Yellow.");
            var training = w.DebugKlamathTrainingEncounter(target.Key) ?? throw new InvalidOperationException("No fight against the townsfolk.");
            var dice = new KlamathTalkReport.FightDice();
            var yellowFight = w.BeginCombat(training, w.PlayerWeapon(), dice);
            yellowFight.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: true);
            var ally = yellowFight.Combatants.SingleOrDefault(c => c.Id == yellow.Key);
            if (ally is not { Team: 0, Passive: false, PartyMember: false, IsPlayer: false } || ally.Ai?.Number != 21)
                throw new InvalidOperationException($"Fed Yellow did not join the fight on the dude's side: {ally?.Team} {ally?.Passive} {ally?.Ai?.Number}.");
            int actions = KlamathTalkReport.FightToCompletion(yellowFight, dice, (_, foes) => foes.Where(c => c.Team != 0 && !c.Passive).OrderBy(c => c.Id == target.Key ? 0 : 1).FirstOrDefault());
            int yellowTurns = yellowFight.Log.OfType<TurnStarted>().Count(t => t.CombatantId == yellow.Key);
            if (!yellowFight.Turn.Over || w.CommitCombat(yellowFight) != CombatCommitStatus.Ready || yellowTurns == 0
                || (ally.Alive ? w.IsDefeated(PrologueWorldMap.Downtown, yellow.Key) : !w.IsDefeated(PrologueWorldMap.Downtown, yellow.Key)))
                throw new InvalidOperationException($"The fight beside Yellow did not commit him: over {yellowFight.Turn.Over}, {yellowTurns} turn(s), alive {ally.Alive}.");
            // Opened out of his perception, he waits out of the fight; at a round's sequence once he perceives the dude
            // (_combatai_notify_friends) he joins.
            int yellowHex = Live(w, yellow).Header.Tile;
            int remote = Enumerable.Range(0, 40000).Where(h => HexNavigation.Valid(h) && nav.Walkable(h) && !nav.IsExit(h) && !nav.IsHazard(h)
                    && FalloutGrid.Distance(h, yellowHex) is >= 32 and <= 36)
                .OrderBy(h => h).First(h => nav.FindRoute(h, yellowHex).Status == RouteStatus.Ready || nav.FindRoute(h, w.Location.Hex).Status == RouteStatus.Ready);
            Place(w, remote);
            var remoteTarget = w.DebugKlamathTrainingTargets().Where(o => o.Key != yellow.Key).FirstOrDefault()
                ?? throw new InvalidOperationException("No Downtown townsfolk to fight apart from Yellow.");
            var remoteDice = new KlamathTalkReport.FightDice();
            var remoteFight = w.BeginCombat(w.DebugKlamathTrainingEncounter(remoteTarget.Key)!, w.PlayerWeapon(), remoteDice);
            remoteFight.Cheats = new CombatCheats(PlayerInvulnerable: true);
            var waiting = remoteFight.Combatants.SingleOrDefault(c => c.Id == yellow.Key);
            if (waiting is not { Team: 0, Passive: true }) throw new InvalidOperationException($"Yellow far off joined at once: {waiting?.Passive}.");
            int dudeTurns = 0;
            for (int guard = 0; guard < 300 && !remoteFight.Turn.Over && waiting.Passive; guard++)
            {
                var actor = remoteFight.Active!;
                if (!actor.IsPlayer) { CombatAi.TakeTurn(remoteFight); continue; }
                dudeTurns++;
                if (remoteFight.Movement.Path(actor, h => FalloutGrid.Distance(h, waiting.Hex) <= 3) is { Length: > 0 } toward
                    && actor.StepsAffordable(toward.Length) is int steps and > 0)
                    remoteFight.Execute(CombatActionProposal.Move(actor.Id, toward[steps - 1]));
                remoteFight.Execute(CombatActionProposal.EndTurn(actor.Id));
            }
            if (waiting.Passive) throw new InvalidOperationException($"Yellow never joined as the dude came near ({dudeTurns} turns, {FalloutGrid.Distance(remoteFight.Get("player").Hex, waiting.Hex)} hexes).");
            w.AbandonCombat();

            return new { Key = yellow.Key, Fed = true, TeamWhileFed = 0, DudeAt = far, YellowAt = now, Runs = runs.Length, AfterLoad = new { DudeAt = again, YellowAt = last },
                LateJoin = new { From = remote, DudeTurns = dudeTurns },
                Fight = new { Against = target.Key, Actions = actions, YellowTurns = yellowTurns, YellowAlive = ally.Alive } };
        }
    }
}
