using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.TempleInspector;

/// <summary>
/// PRL-02 on the installed data: talks to Morlis, Nagor and Mynoc through the bounded INT interpreter along scripted
/// paths (option choices), reporting every node, what each conversation committed, and a save/load of the result.
/// </summary>
public static class PrologueDialogueReport
{
    private static readonly (string Name, string Script, int Map, int[] Path)[] Talks =
    {
        ("Nagor", "scripts/acnagor.int", 4, new[] { 0, 0, 0, 0, 0, 0 }),
        ("Morlis", "scripts/acmorlis.int", 4, new[] { 0, 0, 0, 0, 0, 0 }),
        ("Mynoc", "scripts/acmynoc.int", 5, new[] { 0, 0, 0, 0, 0, 0 }),
        ("Smoke", "scripts/acdog.int", 35, Array.Empty<int>()),
        ("Hakunin", "scripts/ahhakun.int", 4, new[] { 0, 0, 0, 0, 0, 0 }),
        ("Lucas", "scripts/acfist.int", 4, new[] { 0, 0, 0, 0, 0, 0 }),
        ("Plants", "scripts/acsporpl.int", 4, Array.Empty<int>()),
        ("Herbs", "scripts/argarden.int", 35, Array.Empty<int>()),
        ("Klint", "scripts/acklint.int", 126, new[] { 0, 0, 0, 0, 0, 0 }),
    };
    public static object Create(GameData data, string? only = null, int[]? path = null, int seed = 7)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var world = new WorldSession(Load, ArroyoPrologue.Maps, 3, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        // PE 6: Mynoc offers the spear only above Perception 5 (acmynoc Node001); CH 7 + tagged Speech = 55 opens Morlis's Speech option (> 50).
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new FalloutRemake.Runtime.Combat.Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(), new[] { 4, 14, 13 }, 25, 0));
        Travel(world, 126); Travel(world, 4); // the Temple start carries artemple's starting spear
        var random = new Random(seed); world.ScriptRandom = (min, max) => random.Next(min, max + 1);
        var results = new List<object>();
        // Default: the audited quest chain (Mynoc asks for flint, Morlis yields it to Speech, Mynoc sharpens the spear, Nagor's Smoke quest).
        bool chain = only == null, trade = only == "trade";
        if (chain) only = "Mynoc:3,0,0;Morlis:0,0,0,1,0;Mynoc:0,0,0,0;Nagor:1,0,0;Smoke:0;Nagor:0;Hakunin:0,0,2,0;Lucas:0,0,0,0,0;Plants:0;Hakunin:0,0,0,0,0,0";
        // The herb chain: plants with the plain spear, Hakunin's reward, argarden's herbs, his mixing, then Morlis's trade.
        if (trade) { only = "Mynoc:3,0,0;Hakunin:0,0,2,0;Plants:0;Hakunin:0,0,0,0,0,0;Herbs:0;Hakunin:3,0,0,0,0;Morlis:0,0,0,1,0,0"; random = new Random(3); world.ScriptRandom = (min, max) => random.Next(min, max + 1); seed = 3; }
        // "Science@acsporpl;Steal@acnagor" uses the Skilldex on the first object bound to that script (beside it).
        if (only != null && only.Contains('@'))
        {
            foreach (string step in only.Split(';'))
            {
                var parts = step.Split('@');
                var binding = world.Current.Map.ScriptBindings.FirstOrDefault(b => b.Program.Path == $"scripts/{parts[1]}.int");
                MapObject? target = binding == null ? null : world.Current.Map.AllObjects.FirstOrDefault(o => o.Header.Sid == binding.Sid);
                if (target == null) { results.Add(new { Step = step, Status = "no target" }); continue; }
                var nav = world.Current.Doors.Navigation(target.Header.Elevation);
                int beside = Enumerable.Range(0, 6).Select(d => FalloutRemake.Geometry.FalloutGrid.Neighbor(target.Header.Tile, d)).OfType<int>().FirstOrDefault(nav.Walkable);
                if (beside == 0) { results.Add(new { Step = step, Status = "no walkable hex beside the target" }); continue; }
                world.Current.Travel.Arrive(new(world.CurrentMap, target.Header.Elevation, beside, 0));
                if (parts[0] == "Science") { results.Add(new { Step = step, Result = world.UseScience(target.Key, false) }); continue; }
                var begin = world.BeginSteal(target.Key, false);
                var items = world.StealItems;
                var moves = new List<StealMove>();
                foreach (var item in items ?? Array.Empty<StealItemView>()) { var move = world.StealItem(item.Key, item.Quantity); moves.Add(move); if (move.Status == StealMoveStatus.Caught) break; }
                var end = world.EndSteal();
                results.Add(new { Step = step, Begin = begin, Items = items, Moves = moves, End = end, Carried = world.Carried.Select(c => $"{c.Source.Header.Pid} x{c.Quantity}").ToArray(),
                    Karma = world.ScriptVariable(IntVariableScope.GameGlobal, 0) });
            }
            only = "";
        }
        // "Mynoc:3,0,0;Morlis:0,0" runs those talks in order along those option paths.
        var plan = only == "" ? Array.Empty<(string Name, string Script, int Map, int[] Path)>() : only != null && only.Contains(':')
            ? only.Split(';').Select(step => { var parts = step.Split(':'); var t = Talks.Single(x => x.Name.Equals(parts[0], StringComparison.OrdinalIgnoreCase));
                return (t.Name, t.Script, t.Map, Path: parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray()); }).ToArray()
            : Talks.Where(t => only == null || t.Name.Equals(only, StringComparison.OrdinalIgnoreCase)).Select(t => (t.Name, t.Script, t.Map, Path: path ?? t.Path)).ToArray();
        foreach (var talk in plan)
        {
            if (world.CurrentMap != talk.Map) Travel(world, talk.Map);
            if (talk.Name == "Smoke")
            {
                // Walk next to the waiting dog in argarden, then return to the village: acdog joins, then goes home.
                var dog = world.Current.Map.AllObjects.Single(o => o.Key == world.SmokeKey);
                var before = world.Smoke;
                var nav = world.Current.Doors.Navigation(dog.Header.Elevation);
                int near = Enumerable.Range(0, 6).Select(d => FalloutRemake.Geometry.FalloutGrid.Neighbor(dog.Header.Tile, d)).OfType<int>().First(nav.Walkable);
                world.Current.Travel.Arrive(new(35, dog.Header.Elevation, near, 0));
                var joined = world.UpdateSmoke();
                Travel(world, 4);
                var home = world.UpdateSmoke();
                results.Add(new { talk.Name, Before = before.ToString(), Joined = joined, Home = home, After = world.Smoke.ToString(),
                    Dog = world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoSmokeProfile.DogGlobal) });
                continue;
            }
            if (talk.Name == "Plants") { results.Add(FightPlants(world, seed)); continue; }
            if (talk.Name == "Herbs")
            {
                // argarden's map_enter placed its herbs on this entry; pick every one up, then return to the village.
                var lying = world.GroundItems.Where(g => g.SourceMap == 35 && g.Item.Place.Map == 35).ToArray();
                var picked = new List<string>();
                foreach (var (map, row) in lying)
                {
                    var herbNav = world.Current.Doors.Navigation(row.Place.Elevation);
                    int stand = herbNav.Walkable(row.Place.Hex) ? row.Place.Hex : Enumerable.Range(0, 6)
                        .Select(d => FalloutRemake.Geometry.FalloutGrid.Neighbor(row.Place.Hex, d)).OfType<int>().FirstOrDefault(herbNav.Walkable);
                    if (stand == 0) { picked.Add($"{row.ItemKey}: no hex"); continue; }
                    world.Current.Travel.Arrive(new(35, row.Place.Elevation, stand, 0));
                    picked.Add($"{world.GroundSource(map, row)?.Header.Pid} @{row.Place.Hex}: {world.PickUp(map, row, false)}");
                }
                Travel(world, 4);
                results.Add(new { talk.Name, Lying = lying.Length, Picked = picked, Carried = world.Carried.Select(c => $"{c.Source.Header.Pid} x{c.Quantity}").ToArray() });
                continue;
            }
            var binding = world.Current.Map.ScriptBindings.Single(b => b.Program.Path == talk.Script);
            MapObject npc = world.Current.Map.AllObjects.Single(o => o.Header.Sid == binding.Sid);
            int xp = world.Experience;
            var nodes = new List<object>();
            ScriptTalkView? view = world.BeginScriptTalk(npc.Key, false);
            if (view == null) { results.Add(new { talk.Name, Status = world.CanBeginScriptTalk(npc.Key, false).ToString() }); continue; }
            nodes.Add(view);
            foreach (int choice in talk.Path)
            {
                if (!view!.Open) break;
                view = world.ChooseScriptTalk(Math.Min(choice, Math.Max(0, view.Options.Length - 1)));
                nodes.Add(view);
            }
            if (world.ActiveScriptTalk != null) world.AbandonScriptTalk();
            results.Add(new { talk.Name, npc.Key, Nodes = nodes, XpGained = world.Experience - xp,
                Carried = world.Carried.Select(c => $"{c.Source.Header.Pid} x{c.Quantity}").ToArray() });
        }
        var restored = WorldSession.Restore(Load, ArroyoPrologue.Maps, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256))),
            catalog.Source.Sha256, 3, runtimePrototype: prototypes.Get, scriptProfile: () => profile);
        bool equal = CheckpointFile.Encode(restored.Capture(catalog.Source.Sha256)).SequenceEqual(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
        int[] carried = world.Carried.Select(c => c.Source.Header.Pid).OrderBy(p => p).ToArray();
        if (chain && (!equal || world.ScriptExperience != 250 || world.ScriptVariable(IntVariableScope.GameGlobal, 183) != 3
            || world.ScriptVariable(IntVariableScope.GameGlobal, 191) != 5 || world.Smoke != SmokeStatus.Home || !carried.Where(p => p != 273).SequenceEqual(new[] { 280 })
            || world.ScriptVariable(IntVariableScope.GameGlobal, 9) != 7 || world.ScriptVariable(IntVariableScope.GameGlobal, 8) != 2
            || world.Carried.Where(c => c.Source.Header.Pid == 273).Sum(c => c.Quantity) != 2 || world.Sheet.Skill(CharacterSkill.Unarmed) < 55))
            throw new InvalidOperationException($"Prologue dialogue chain diverged: XP {world.ScriptExperience}, spear {world.ScriptVariable(IntVariableScope.GameGlobal, 183)}, dog {world.ScriptVariable(IntVariableScope.GameGlobal, 191)}, carried {string.Join(",", carried)}, plants {world.ScriptVariable(IntVariableScope.GameGlobal, 9)}, unarmed {world.Sheet.Skill(CharacterSkill.Unarmed)}, save {equal}.");
        int Count(int pid) => world.Carried.Where(c => c.Source.Header.Pid == pid).Sum(c => c.Quantity);
        if (trade && (!equal || Count(278) != 1 || Count(273) < 1 || Count(271) != 0 || world.ScriptVariable(IntVariableScope.GameGlobal, 183) != 1))
            throw new InvalidOperationException($"Herb chain diverged: flint {Count(278)}, powder {Count(273)}, xander {Count(271)}, spear {world.ScriptVariable(IntVariableScope.GameGlobal, 183)}, save {equal}.");
        return new
        {
            Status = chain ? "PROLOGUE_DIALOGUE_CHAIN_OK" : trade ? "PROLOGUE_HERB_CHAIN_OK" : "PROLOGUE_DIALOGUE_REPORT", Results = results,
            Saved = world.Capture(catalog.Source.Sha256).Script,
            RestoredEqual = equal,
        };
    }
    // Fights arvillag's two Spore Plants with the real AI (they never move; reach 2 with Long Limbs), one encounter each.
    private static object FightPlants(WorldSession world, int seed)
    {
        var random = new SeededCombatRandom((ulong)seed);
        // The Chosen One fights with a spear: Mynoc's sharpened one when the chain made it, else the starting spear.
        var spear = world.Carried.Where(c => c.Source.Header.Pid is 280 or 7).OrderByDescending(c => c.Source.Header.Pid).FirstOrDefault();
        string wielded = spear == null ? "none" : $"{spear.Source.Header.Pid}:{world.Wield(spear, Hand.Right, false)}";
        world.SetActiveHand(Hand.Right);
        var fights = new List<object>();
        int xp = world.Experience;
        for (int guard = 0; guard < 4; guard++)
        {
            MapObject? plant = world.Current.Map.AllObjects.Where(o => o.Header.Pid == WorldSession.SporePlantPid && !world.IsDefeated(4, o.Key))
                .OrderBy(o => o.Header.Tile).FirstOrDefault();
            if (plant == null) break;
            // Between fights the Chosen One rests to full health (Pip-Boy "until healed"), as a player would.
            if (world.HitPoints < world.MaxHitPoints) world.RestUntilHealed(false);
            var nav = world.Current.Doors.Navigation(plant.Header.Elevation);
            int near = Enumerable.Range(0, 6).Select(d => FalloutRemake.Geometry.FalloutGrid.Neighbor(plant.Header.Tile, d)).OfType<int>().First(nav.Walkable);
            world.Current.Travel.Arrive(new(4, plant.Header.Elevation, near, 0));
            var encounter = world.FindEncounter(world.Location) ?? throw new InvalidOperationException("The plant beside the player did not notice it.");
            var fight = world.BeginCombat(encounter, world.PlayerWeapon(), random);
            int actions = 0, plantMoves = 0; var statuses = new Dictionary<string, int>();
            var startHexes = fight.Combatants.Where(c => !c.IsPlayer).ToDictionary(c => c.Id, c => c.Hex);
            while (!fight.Turn.Over && actions++ < 4000)
            {
                var actor = fight.Active!;
                if (!actor.IsPlayer) { FalloutRemake.Runtime.Combat.CombatAi.TakeTurn(fight); continue; }
                var target = fight.Combatants.Where(c => !c.IsPlayer && c.Alive && !c.Passive).OrderBy(c => FalloutRemake.Geometry.FalloutGrid.Distance(c.Hex, actor.Hex)).First();
                var result = fight.Execute(CombatActionProposal.Attack(actor.Id, target.Id));
                if (result.Status == CombatActionStatus.OutOfRange)
                {
                    int beside = Enumerable.Range(0, 6).Select(d => FalloutRemake.Geometry.FalloutGrid.Neighbor(target.Hex, d)).OfType<int>()
                        .Where(nav.Walkable).OrderBy(h => FalloutRemake.Geometry.FalloutGrid.Distance(h, actor.Hex)).First();
                    result = fight.Execute(CombatActionProposal.Move(actor.Id, beside));
                }
                statuses[result.Status.ToString()] = statuses.GetValueOrDefault(result.Status.ToString()) + 1;
                if (result.Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn(actor.Id));
            }
            plantMoves += fight.Combatants.Count(c => !c.IsPlayer && startHexes.TryGetValue(c.Id, out int h) && h != c.Hex);
            var status = world.CommitCombat(fight);
            fights.Add(new { Plant = plant.Key, Status = status.ToString(), Actions = actions, PlantMoves = plantMoves, world.HitPoints, Lines = world.TakeDeathLines() });
            if (status != CombatCommitStatus.Ready || plantMoves != 0)
                throw new InvalidOperationException($"Plant fight failed: {status}, plant moves {plantMoves}, player {string.Join(",", statuses.Select(p => p.Key + "=" + p.Value))}, weapon {wielded} {world.PlayerWeapon().Name} {world.PlayerWeapon().MinDamage}-{world.PlayerWeapon().MaxDamage} r{world.PlayerWeapon().Range}; "
                    + string.Join(" | ", fight.Log.Select(e => e.ToString()).Where(e => e!.Contains("Attack") || e.Contains("Hit") || e.Contains("Died")).Take(14)));
        }
        return new { Name = "Plants", Wielded = wielded, Fights = fights, XpGained = world.Experience - xp,
            Counter = world.ScriptVariable(FalloutRemake.Import.IntVariableScope.Map, 1, 4), Quest = world.ScriptVariable(FalloutRemake.Import.IntVariableScope.GameGlobal, 9) };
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
