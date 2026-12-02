using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>
/// AI audit (02/12/2026) on the installed data: Jordan (acjordan), Feargus (aceric) and a villager (acvillgr) talk on their
/// own INT. Jordan's talk_p_proc offers the training (Node002), Node003 gives +10 Melee, LVAR 7 = 1 and 8 hours, then he
/// only floats 102; a ported training (saved flag) seeds LVAR 7. Feargus floats 101–103 with the well broken and 104,
/// then 104–106, once it is fixed (MVAR 4). A villager and a warrior (acwarior) open their Node001. A save/load keeps it all.
/// </summary>
public static class ArroyoVillageTalkReport
{
    const int JordanList = 213, FeargusList = 216, VillagerList = 9, WarriorList = 8;

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        ArroyoQuestProfile Quests(MapDocument map) => ArroyoQuestProfile.Create(map, data.Read);
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        foreach (string path in new[] { ScriptDialogueProfile.JordanProgram, ScriptDialogueProfile.FeargusProgram, ScriptDialogueProfile.VillagerProgram, ScriptDialogueProfile.WarriorProgram })
            if (profile.Program(path) == null) throw new InvalidOperationException($"{path} is not a verified speaker on these data.");
        WorldSession Fresh()
        {
            var w = new WorldSession(Load, ArroyoPrologue.Maps, 3, runtimePrototype: prototypes.Get, scriptProfile: () => profile, questProfile: Quests);
            // IN 6 and Melee 44 (untagged): Jordan's guard lets the offer through (IN >= 4, Melee >= 36).
            w.StartNewGame(PlayerCharacter.Create("Escolhido", new FalloutRemake.Runtime.Combat.Special(6, 6, 6, 5, 6, 6, 5), Array.Empty<CharacterTrait>(), new[] { 0, 14, 13 }, 25, 0));
            Travel(w, 126); Travel(w, ArroyoQuestProfile.VillageMap);
            var random = new Random(7); w.ScriptRandom = (min, max) => random.Next(min, max + 1);
            return w;
        }
        MapObject Bound(WorldSession w, string program)
        {
            var binding = w.Current.Map.ScriptBindings.First(b => b.Program.Path == program);
            return w.Current.Map.AllObjects.First(o => o.Header.Sid == binding.Sid && o.Header.Pid >> 24 == 1);
        }
        void Beside(WorldSession w, MapObject npc)
        {
            var nav = w.Current.Doors.Navigation(npc.Header.Elevation);
            int hex = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(npc.Header.Tile, d)).OfType<int>().First(nav.Walkable);
            w.Current.Travel.Arrive(new(w.CurrentMap, npc.Header.Elevation, hex, 0));
        }
        string Msg(int list, int id) => profile.Message(list, id);
        ScriptTalkView Talk(WorldSession w, MapObject npc)
        {
            Beside(w, npc);
            if (!w.HasScriptedDialogue(npc.Key)) throw new InvalidOperationException($"{npc.Key} does not talk on its INT.");
            return w.BeginScriptTalk(npc.Key, false) ?? throw new InvalidOperationException($"{npc.Key}: {w.CanBeginScriptTalk(npc.Key, false)}.");
        }
        void Settled(ScriptTalkView view, string who)
        {
            if (view.Stop != IntDialogueStop.Halted) throw new InvalidOperationException($"{who}'s talk stopped at {view.Stop}: {view.Problem}");
        }

        // 1. Jordan: the offer, the training, then only the float.
        var world = Fresh();
        MapObject jordan = Bound(world, ScriptDialogueProfile.JordanProgram);
        int melee = world.Sheet.Skill(CharacterSkill.MeleeWeapons);
        long time = world.GameTime;
        var offer = Talk(world, jordan);
        if (!offer.Open || offer.ReplyMessage != 103 || !offer.Options.SequenceEqual(new[] { Msg(JordanList, 104), Msg(JordanList, 105) }))
            throw new InvalidOperationException($"Jordan's Node002 diverged: {offer.Stop} {offer.ReplyMessage} [{string.Join(" | ", offer.Options)}] {offer.Problem}");
        // Node003's gsay_message (106) waits for the dude to go on; then 8 hours pass and Jordan says 107.
        var lesson = world.ChooseScriptTalk(0)!;
        if (lesson.Stop != IntDialogueStop.AwaitingMessage || lesson.ReplyMessage != 106)
            throw new InvalidOperationException($"Jordan's Node003 message diverged: {lesson.Stop} {lesson.ReplyMessage} {lesson.Problem}");
        var trained = world.ChooseScriptTalk(0)!;
        if (!trained.Open || trained.ReplyMessage != 107 || !trained.Options.SequenceEqual(new[] { Msg(JordanList, 108) }))
            throw new InvalidOperationException($"Jordan's Node003 diverged: {trained.Stop} {trained.ReplyMessage} [{string.Join(" | ", trained.Options)}] {trained.Problem}");
        var farewell = world.ChooseScriptTalk(0)!;
        Settled(farewell, "Jordan");
        int gained = world.Sheet.Skill(CharacterSkill.MeleeWeapons) - melee;
        long passed = world.GameTime - time;
        if (!world.JordanTrained || gained != ArroyoQuestProfile.JordanPoints || passed < ArroyoQuestProfile.JordanTicks)
            throw new InvalidOperationException($"Jordan's training diverged: trained {world.JordanTrained}, +{gained} Melee, {passed} ticks.");
        var again = Talk(world, jordan);
        Settled(again, "Jordan");
        if (again.Floats.SingleOrDefault()?.Text != Msg(JordanList, 102) || world.Sheet.Skill(CharacterSkill.MeleeWeapons) - melee != gained)
            throw new InvalidOperationException($"Jordan trained twice or did not float 102: [{string.Join(" | ", again.Floats.Select(f => f.Text))}].");

        // 2. A ported training (the saved flag, +10 Melee) seeds LVAR 7: his own talk only floats.
        var legacy = Fresh();
        MapObject legacyJordan = Bound(legacy, ScriptDialogueProfile.JordanProgram);
        int legacyMelee = legacy.Sheet.Skill(CharacterSkill.MeleeWeapons);
        Beside(legacy, legacyJordan);
        if (legacy.TrainWithJordan(false) is var ported && ported != JordanTrainingStatus.Ready) throw new InvalidOperationException($"The ported training failed: {ported}.");
        var seeded = Talk(legacy, legacyJordan);
        Settled(seeded, "Jordan (legacy)");
        if (seeded.Floats.SingleOrDefault()?.Text != Msg(JordanList, 102) || legacy.Sheet.Skill(CharacterSkill.MeleeWeapons) - legacyMelee != ArroyoQuestProfile.JordanPoints
            || legacy.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoQuestProfile.JordanTrainedLocal, ArroyoQuestProfile.VillageMap, legacyJordan.Header.Sid) != 1)
            throw new InvalidOperationException("The ported training was not carried into Jordan's LVAR 7.");

        // 3. Feargus: the broken well, then the fixed one (MVAR 4 from the saved repair).
        MapObject feargus = Bound(world, ScriptDialogueProfile.FeargusProgram);
        var broken = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            var view = Talk(world, feargus);
            Settled(view, "Feargus");
            broken.Add(view.Floats.Single().Text);
        }
        string[] grumbles = Enumerable.Range(101, 3).Select(id => Msg(FeargusList, id)).ToArray();
        if (broken.Any(t => !grumbles.Contains(t))) throw new InvalidOperationException($"Feargus with the well broken: [{string.Join(" | ", broken)}].");
        MapObject well = world.Current.Map.AllObjects.First(o => world.Current.Map.FindScriptBinding(o.Header.Sid)?.Program.Path == ArroyoQuestProfile.WellProgram);
        Beside(world, well);
        var repair = world.UseSkillOn(ArroyoQuestProfile.WellSkill, well.Key, false);
        if (repair.Status != PrologueSkillUseStatus.Ready || !world.WellRepaired) throw new InvalidOperationException($"The well was not repaired: {repair.Status}.");
        var thanks = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            var view = Talk(world, feargus);
            Settled(view, "Feargus");
            thanks.Add(view.Floats.Single().Text);
        }
        string[] grateful = Enumerable.Range(104, 3).Select(id => Msg(FeargusList, id)).ToArray();
        if (thanks[0] != grateful[0] || thanks.Any(t => !grateful.Contains(t)))
            throw new InvalidOperationException($"Feargus with the well fixed: [{string.Join(" | ", thanks)}].");

        // 4. A villager: Node001 (the season's line or 152) and the options; the last one leaves.
        MapObject villager = Bound(world, ScriptDialogueProfile.VillagerProgram);
        var greeting = Talk(world, villager);
        int[] seasons = { 152, 300, 301, 302, 303 };
        // Before day 90 the reply is message_str(152) (a string, no message number); later the season's 300-303.
        if (!greeting.Open || !seasons.Select(id => Msg(VillagerList, id)).Contains(greeting.Reply) || greeting.Options.Length < 3
            || !greeting.Options.TakeLast(3).SequenceEqual(new[] { 153, 154, 155 }.Select(id => Msg(VillagerList, id))))
            throw new InvalidOperationException($"The villager's Node001 diverged: {greeting.Stop} {greeting.ReplyMessage} [{string.Join(" | ", greeting.Options)}] {greeting.Problem}");
        var asked = world.ChooseScriptTalk(0)!;
        var nodes = new List<object> { new { greeting.Reply, greeting.Options }, new { asked.Reply, asked.Options } };
        for (int guard = 0; guard < 8 && asked.Open; guard++)
        {
            asked = world.ChooseScriptTalk(asked.Options.Length - 1)!;
            nodes.Add(new { asked.Reply, asked.Options });
        }
        Settled(asked, "The villager");

        // 4b. A warrior: Node001 (the season's line or 152) offers 153-155; each is answered (156, 180, 159) and left by
        // its goodbye (158, 182, 160 or "never mind").
        MapObject warrior = Bound(world, ScriptDialogueProfile.WarriorProgram);
        var hello = Talk(world, warrior);
        string[] questions = new[] { 153, 154, 155 }.Select(id => Msg(WarriorList, id)).ToArray();
        if (!hello.Open || !seasons.Select(id => Msg(WarriorList, id)).Contains(hello.Reply) || !hello.Options.SequenceEqual(questions))
            throw new InvalidOperationException($"The warrior's Node001 diverged: {hello.Stop} {hello.ReplyMessage} [{string.Join(" | ", hello.Options)}] {hello.Problem}");
        var warriorNodes = new List<object> { new { hello.Reply, hello.Options } };
        string[] expected = new[] { 156, 180, 159 }.Select(id => Msg(WarriorList, id)).ToArray();
        string[] goodbyes = new[] { 158, 160, 162, 166, 171, 182 }.Select(id => Msg(WarriorList, id)).ToArray();
        for (int question = 0; question < questions.Length; question++)
        {
            var opening = question == 0 ? hello : Talk(world, warrior);
            var answer = world.ChooseScriptTalk(question)!;
            warriorNodes.Add(new { Asked = opening.Options[question], answer.Reply, answer.Options });
            if (answer.Reply != expected[question])
                throw new InvalidOperationException($"The warrior answered \"{answer.Reply}\" to \"{questions[question]}\", not \"{expected[question]}\".");
            int leave = Array.FindIndex(answer.Options, goodbyes.Contains);
            if (leave < 0) throw new InvalidOperationException($"The warrior's answer offers no goodbye: [{string.Join(" | ", answer.Options)}].");
            Settled(world.ChooseScriptTalk(leave)!, "The warrior");
        }

        // 5. Save and load keep the training, Feargus's thanks and the villager's locals.
        var restored = WorldSession.Restore(Load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, runtimePrototype: prototypes.Get, scriptProfile: () => profile, questProfile: Quests);
        bool equal = CheckpointFile.Encode(restored.Capture(catalog.Source.Sha256)).SequenceEqual(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
        if (!equal || !restored.JordanTrained || restored.Sheet.Skill(CharacterSkill.MeleeWeapons) != world.Sheet.Skill(CharacterSkill.MeleeWeapons))
            throw new InvalidOperationException($"Save/load changed the village talks: equal {equal}, trained {restored.JordanTrained}.");

        return new
        {
            Status = "ARROYO_VILLAGE_TALK_OK",
            Jordan = new { jordan.Key, Offer = offer.Options, Lesson = lesson.Reply, Trained = trained.Reply, MeleeGained = gained, Hours = passed / PrologueWorldMap.TicksPerHour,
                Again = again.Floats.Select(f => f.Text).ToArray(), LegacySeeded = true },
            Feargus = new { feargus.Key, Broken = broken, Fixed = thanks },
            Villager = new { villager.Key, Nodes = nodes },
            Warrior = new { warrior.Key, Nodes = warriorNodes },
            RestoredEqual = equal,
        };
    }

    static void Travel(WorldSession world, int to)
    {
        MapObject exit = world.Current.Map.ObjectLayers.SelectMany(l => l.Objects)
            .Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017 && o.State.GetValueOrDefault("destinationMap", int.MinValue) == to
                && world.Current.Doors.Navigation(o.Header.Elevation).Walkable(o.Header.Tile)).OrderBy(o => o.Header.Tile).First();
        world.Current.Travel.Arrive(new(world.CurrentMap, exit.Header.Elevation, exit.Header.Tile, 0));
        if (world.UseExit(false).Status != ExitStatus.Ready) throw new InvalidOperationException($"Travel to {to} failed.");
    }
}
