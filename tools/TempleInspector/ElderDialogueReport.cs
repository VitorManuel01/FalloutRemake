using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.TempleInspector;

/// <summary>
/// The Arroyo Elder's whole prologue dialogue through her own ahelder.int on the installed data: the first talk and its
/// Node015 delivery (her 152 caps and Vic's canteen), the repeat talk with the Temple/Klamath branch (Node009–Node012, which
/// marks Klamath known), a talk after 90 days (Node017), a low-Intelligence dude (Node002), a falling reaction that reaches
/// Node003, a save made on the detached consultation that continues on the script, and save/load of each.
/// </summary>
public static class ElderDialogueReport
{
    private sealed record Step(string Reply, string[] Options, int Chosen, string Stop);

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        if (profile.Program(ScriptDialogueProfile.ElderProgram) == null) throw new InvalidOperationException("ahelder.int is not the audited copy.");
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        WorldSession NewWorld(Special special)
        {
            var world = new WorldSession(Load, ArroyoPrologue.Maps, 3, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
            world.StartNewGame(PlayerCharacter.Create("Escolhido", special, Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
            var random = new Random(5); world.ScriptRandom = (min, max) => random.Next(min, max + 1);
            Travel(world, 4); // the Temple exit: the first-entry reward and its neutral globals (the detached consultation needs them)
            return world;
        }
        var normal = new Special(5, 6, 5, 7, 5, 7, 5);

        // 1. First talk: Node001 → "Is there anything I can do?" (Node015: the caps and the canteen) → Node016.
        var world = NewWorld(normal);
        string elder = ArroyoElderSource.Match(world.Current.Map)?.Key ?? throw new InvalidOperationException("The Elder is not in arvillag.");
        int sid = world.Current.Map.AllObjects.Single(o => o.Key == elder).Header.Sid;
        int Local(WorldSession w, int i) => w.ScriptVariable(IntVariableScope.ScriptLocal, i, 4, sid);
        int Global(WorldSession w, int i) => w.ScriptVariable(IntVariableScope.GameGlobal, i);
        int Caps(WorldSession w) => w.Carried.Where(c => c.Source.Header.Pid == 41).Sum(c => c.Quantity);
        int caps0 = Caps(world);
        var opening = world.BeginScriptTalk(elder, false)!; world.AbandonScriptTalk();
        var mood = opening.HeadReaction is int headReaction ? TalkingHeadMoodRules.Initial(headReaction) : (CameronHeadMood?)null;
        // Node001: "trying to get me killed?" BAD (51), "Of course." GOOD (49), "think about it" NEUTRAL (50).
        if (opening.HeadReaction == null || !opening.OptionReactions.SequenceEqual(new[] { 51, 49, 50 }))
            throw new InvalidOperationException($"Elder Talking Head opening diverged: LVAR0 {opening.HeadReaction}, reactions {string.Join(",", opening.OptionReactions)}.");
        var first = Talk(world, elder, 1, 2, 0);
        int caps1 = Caps(world);
        bool canteen = world.Carried.Any(c => c.Source.Header.Pid == 267);
        if (first[0].Reply.Length == 0 || caps1 - caps0 != 152 || !canteen || Local(world, 7) != 1 || Local(world, 4) != 1
            || Global(world, 531) != 1 || Global(world, 452) != 2 || Global(world, 619) != 1)
            throw new InvalidOperationException($"First Elder talk diverged: caps {caps0}->{caps1}, canteen {canteen}, LVAR7 {Local(world, 7)}, GVAR531 {Global(world, 531)}; {Dump(first)}");

        // 2. Repeat talk: Node004 → Node009 ("What do you need?": LVAR 10 lies past her block) → Klamath (Node011 marks it)
        // → Node009 → GECK (Node010) → Node009 → Vault 13 (Node012) → Node016.
        bool klamath0 = world.ScriptVariable(IntVariableScope.GameGlobal, 0) == int.MinValue;
        var repeat = Talk(world, elder, 0, 1, 0, 0, 0, 2, 1, 0);
        if (repeat.Count < 8 || !repeat[1].Options.Any() || world.KnownAreas.Contains(2) != true)
            throw new InvalidOperationException($"Repeat Elder talk diverged: Klamath known {world.KnownAreas.Contains(2)}; {Dump(repeat)}");

        // 3. After 90 days her talk_p_proc opens Node017 (the time reminder).
        world.AdvanceTime(91 * 864000);
        var late = Talk(world, elder, 0);
        var restored = Restore(world, Load, catalog, prototypes, profile);

        // 4. Intelligence 3: Node002 hands over the canteen alone (LVAR 8), no caps.
        var dull = NewWorld(new Special(5, 6, 5, 7, 3, 7, 7));
        int dullCaps = Caps(dull);
        var simple = Talk(dull, elder, 0, 0);
        if (!dull.Carried.Any(c => c.Source.Header.Pid == 267) || Caps(dull) != dullCaps || Local(dull, 8) != 1 || Local(dull, 7) != 0)
            throw new InvalidOperationException($"Low-IN Elder talk diverged: {Dump(simple)}");

        // 5. A falling reaction: Node001 → Node008 (-10), then Node004 → Node013 (-20) until LVAR 1 < 0 opens Node003.
        var rude = NewWorld(normal);
        var rudeTalks = new List<object> { Dump(Talk(rude, elder, 2, 0)) };
        for (int i = 0; i < 4 && Local(rude, 1) >= 0; i++) rudeTalks.Add(Dump(Talk(rude, elder, 1, 0)));
        int reaction = Local(rude, 1);
        var cold = Talk(rude, elder, 0);
        if (reaction >= 0) throw new InvalidOperationException($"Reaction never fell below 0: LVAR1 {reaction}.");

        // 6. A real Temple run reaches Arroyo; there the detached consultation (CONT-007) commits the quest, the save keeps
        // it, and the first talk through the script continues from it: Node004 without Node015, no second delivery.
        var legacy = TempleRunAudit.ToArroyo(data, () => profile) ?? throw new InvalidOperationException("The Temple run did not reach Arroyo.");
        MapObject source = legacy.Current.Map.AllObjects.Single(o => o.Key == elder);
        var nav = legacy.Current.Doors.Navigation(0);
        int stand = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(source.Header.Tile, d)).OfType<int>().First(h => nav.Walkable(h) && !nav.IsExit(h));
        legacy.Current.Travel.Arrive(new(4, 0, stand, 0));
        // The consultation's option offsets: Node001 "Of course." (105), then Node015's farewell (162); RPU's copy has its own.
        bool rpuVillage = legacy.Current.Map.Source.Sha256 == ArroyoRewardProfile.RpuMapHash;
        legacy.CommitElderQuestDialogue(rpuVillage ? new[] { 10960, 16468 } : new[] { 11836, 17934 });
        int legacyCaps = Caps(legacy);
        var legacyCatalog = new MapCatalog(data.Read("data/maps.txt"));
        var legacySave = WorldSession.Restore(id => legacyCatalog.Load(data, id), new[] { 3, 4, 126 }, CheckpointFile.Decode(CheckpointFile.Encode(legacy.Capture(legacyCatalog.Source.Sha256))),
            legacyCatalog.Source.Sha256, 3, runtimePrototype: prototypes.Get, scriptProfile: () => profile,
            templeProfile: map => TempleNpcDepartureProfile.Create(map, data.Read), arroyoProfile: map => ArroyoRewardProfile.Create(map, data.Read),
            premade: path => CharacterFile.Read(data.Read(path)));
        var continued = Talk(legacySave, elder, 2, 0, 1);
        if (!legacySave.ElderItemsDelivered || Caps(legacySave) != legacyCaps || Local(legacySave, 7) != 1 || Local(legacySave, 4) != 1
            || continued[0].Options.Length != 3 || legacySave.ScriptVariable(IntVariableScope.GameGlobal, 531) != 1)
            throw new InvalidOperationException($"Legacy Elder continuation diverged: caps {legacyCaps}->{Caps(legacySave)}, LVAR7 {Local(legacySave, 7)}; {Dump(continued)}");

        return new
        {
            Status = "ELDER_DIALOGUE_OK",
            Elder = elder,
            Head = new { Lvar0 = opening.HeadReaction, Mood = mood?.ToString(), Reactions = opening.OptionReactions },
            First = new { Steps = first, Caps = new[] { caps0, caps1 }, Canteen = canteen },
            Repeat = new { Steps = repeat, KlamathKnown = world.KnownAreas.Contains(2) },
            AfterNinetyDays = late,
            LowIntelligence = simple,
            FallingReaction = new { Talks = rudeTalks, Lvar1 = reaction, Node003 = cold },
            LegacyContinuation = continued,
            RestoredEqual = true,
            Klamath0 = klamath0,
        };
    }

    // One talk following the option indices given ([More] counts as option 0); every node it shows must be supported.
    private static List<Step> Talk(WorldSession world, string npc, params int[] choices)
    {
        var view = world.BeginScriptTalk(npc, false) ?? throw new InvalidOperationException($"The Elder did not talk: {world.CanBeginScriptTalk(npc, false)}.");
        var steps = new List<Step>();
        int c = 0;
        while (view.Open)
        {
            int choice = c < choices.Length ? choices[c++] : -1;
            steps.Add(new(view.Reply, view.Options, choice, view.Stop.ToString()));
            if (choice < 0) { world.AbandonScriptTalk(); throw new InvalidOperationException($"Talk still open after its path: {Dump(steps)}"); }
            view = world.ChooseScriptTalk(view.Stop == IntDialogueStop.AwaitingMessage ? 0 : Math.Min(choice, view.Options.Length - 1))!;
        }
        steps.Add(new(view.Reply, view.Options, -1, view.Stop.ToString()));
        if (view.Stop == IntDialogueStop.Unsupported) throw new InvalidOperationException($"Elder talk unsupported: {view.Problem}; {Dump(steps)}");
        return steps;
    }
    private static string Dump(List<Step> steps) => string.Join(" | ", steps.Select(s => $"[{s.Stop}] {s.Reply} {{{string.Join(" / ", s.Options)}}} → {s.Chosen}"));
    private static WorldSession Restore(WorldSession world, Func<int, MapDocument> load, MapCatalog catalog, PrototypeCatalog prototypes, ScriptDialogueProfile profile)
    {
        var restored = WorldSession.Restore(load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        if (!CheckpointFile.Encode(restored.Capture(catalog.Source.Sha256)).SequenceEqual(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))))
            throw new InvalidOperationException("The Elder save did not restore equal.");
        return restored;
    }
    private static void Travel(WorldSession world, int to)
    {
        MapObject exit = world.Current.Map.ObjectLayers.SelectMany(l => l.Objects)
            .Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017 && o.State.GetValueOrDefault("destinationMap", int.MinValue) == to
                && world.Current.Doors.Navigation(o.Header.Elevation).Walkable(o.Header.Tile)).OrderBy(o => o.Header.Tile).First();
        world.Current.Travel.Arrive(new(world.CurrentMap, exit.Header.Elevation, exit.Header.Tile, 0));
        if (world.UseExit(false).Status != ExitStatus.Ready) throw new InvalidOperationException($"Travel to {to} failed.");
    }
}
