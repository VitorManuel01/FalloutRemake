using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>Backlog Bloco F: save slots (#9) and whole-world persistence that resumes without replaying events (#30).</summary>
internal static class BlocoFTests
{
    private const int AntPid = 0x0100017E;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    private static int Walk(int from, int direction, int steps)
    {
        for (int i = 0; i < steps; i++) from = FalloutGrid.Neighbor(from, direction)!.Value;
        return from;
    }

    private static MapDocument AntMap()
    {
        MapDocument baseMap = WorldTests.Map(3, 126);
        int player = baseMap.Prefix.Header.EnteringTile;
        var objects = baseMap.ObjectLayers[0].Objects.Concat(new[]
        {
            CombatTests.Critter(Walk(player, 1, 12), AntPid, 6, 1, "map3:ant-a"),
            CombatTests.Critter(Walk(player, 4, 14), AntPid, 6, 1, "map3:ant-b"),
            CombatTests.Critter(Walk(player, 2, 16), AntPid, 6, 1, "map3:ant-c")
        }).ToArray();
        return baseMap with
        {
            ObjectLayers = new[] { baseMap.ObjectLayers[0] with { Objects = objects, DeclaredCount = objects.Length } },
            Prototypes = new[] { CombatTests.AntPrototype() }
        };
    }

    /// <summary>The live state a save must carry: where everything stands, what is carried, the clocks and the queued events.</summary>
    internal static string Fingerprint(WorldSession world)
    {
        var areas = world.Areas.Select(a => new
        {
            Map = a.Items.MapId,
            Location = a.Travel.Location,
            Doors = a.Doors.Capture().Doors,
            Objects = a.Map.ObjectLayers.SelectMany(l => l.Objects).Select(o => world.EffectiveObject(a.Items.MapId, o))
                .Select(o => new { o.Key, o.Header.Tile, o.Header.Elevation, o.Header.Rotation, o.Header.Flags, o.Header.Frame,
                    State = o.State.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}").ToArray(),
                    Inventory = o.Inventory.Select(i => $"{i.Object.Key}x{i.Quantity}").ToArray() })
                .ToArray()
        }).ToArray();
        return JsonSerializer.Serialize(new
        {
            world.CurrentMap, world.Location, world.GameTime, world.HitPoints, world.Experience, Crippled = (int)world.PlayerCrippled,
            Poison = world.Poison.ToString(),
            Carried = world.Carried.Select(c => $"{c.Map}:{c.Source.Key}x{c.Quantity}").ToArray(),
            Defeated = world.Defeated.Select(d => d.ToString()).ToArray(),
            Survivors = world.Survivors.Select(s => s.ToString()).ToArray(),
            Wander = world.WanderTimers.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}={p.Value}").ToArray(),
            Drugs = world.DrugBonus.Select(b => b.ToString()).Concat(world.DrugEvents.Select(e => e.ToString())).ToArray(),
            Areas = areas
        });
    }

    /// <summary>Names the parts of two fingerprints that differ (top level, and per area).</summary>
    internal static string Diff(string a, string b)
    {
        using JsonDocument x = JsonDocument.Parse(a), y = JsonDocument.Parse(b);
        var parts = new List<string>();
        foreach (JsonProperty p in x.RootElement.EnumerateObject())
        {
            JsonElement other = y.RootElement.GetProperty(p.Name);
            if (p.Value.GetRawText() == other.GetRawText()) continue;
            if (p.Name != "Areas") { parts.Add($"{p.Name}: {Short(p.Value.GetRawText())} vs {Short(other.GetRawText())}"); continue; }
            var xa = p.Value.EnumerateArray().ToArray(); var ya = other.EnumerateArray().ToArray();
            for (int i = 0; i < Math.Min(xa.Length, ya.Length); i++)
                foreach (JsonProperty q in xa[i].EnumerateObject())
                    if (q.Value.GetRawText() != ya[i].GetProperty(q.Name).GetRawText())
                    {
                        string detail = q.Name != "Objects" ? "" : string.Join(" | ", q.Value.EnumerateArray().Zip(ya[i].GetProperty(q.Name).EnumerateArray())
                            .Where(z => z.First.GetRawText() != z.Second.GetRawText()).Take(2).Select(z => Short(z.First.GetRawText()) + " vs " + Short(z.Second.GetRawText())));
                        parts.Add($"area {i} {q.Name} {detail}");
                    }
        }
        return string.Join("; ", parts);
        static string Short(string s) => s.Length <= 220 ? s : s[..220] + "…";
    }

    private static WorldSession Restore(MapDocument map, WorldCheckpoint saved) =>
        WorldSession.Restore(_ => map, new[] { 3, 126 }, saved, "catalog");

    public static void Run(Action<string, Action> check)
    {
        check("Healing Powder's PE -1 acts at once in a fight (PE, Sequence, ranged aim) and a reversal due mid-fight lands at that round's end", () =>
        {
            const long Restore = HealingDrugProfile.RestoreMinutes * 600L;
            // A dose in the fight: PE and Sequence drop on the spot; the reversal is queued on the fight's clock.
            var world = WorldDrugTests.World(carried: 2);
            var fight = WorldDrugTests.Hurt(world, 9, 99, 99, 1, 11);
            CombatantState hero = fight.Get("player");
            int pe = hero.Stats.Special.Perception, sequence = hero.Stats.Sequence, perception = hero.Perception;
            fight.Execute(CombatActionProposal.UseHealing("player"));
            Assert(hero.Stats.Special.Perception == pe - 1 && hero.Perception == perception - 1 && hero.Stats.Sequence == sequence - 2,
                $"The dose did not lower PE/Sequence at once (PE {pe} -> {hero.Stats.Special.Perception}, Sequence {sequence} -> {hero.Stats.Sequence}).");
            Assert(fight.PlayerDrugEvents.Single() is { Stat: 1, Amount: 1 } q && q.DueTick == fight.GameTime + Restore, "The in-fight reversal was not queued.");
            WorldDrugTests.Win(fight);
            Assert(world.CommitCombat(fight) == CombatCommitStatus.Ready && world.Sheet.Effective.Perception == pe - 1 && world.DrugEvents.Count == 1,
                "The world did not keep the in-fight dose's penalty.");

            // A dose taken before the fight whose 360 minutes run out during it: PE comes back at the end of the round it falls in.
            var early = WorldDrugTests.World(carried: 2);
            var first = WorldDrugTests.Hurt(early, 99, 1, 11); WorldDrugTests.Win(first); early.CommitCombat(first);
            Assert(early.UseDrug(early.Carried.First(), new CombatTests.Scripted(8), false).Status == DrugUseStatus.Ready, "Dose refused.");
            long due = early.DrugEvents.Single().DueTick;
            early.AdvanceTime((int)(due - early.GameTime) - 20);
            int basePe = early.Character.Effective.Perception;
            Assert(early.Sheet.Effective.Perception == basePe - 1, "The pre-fight dose's penalty is not acting.");
            var later = early.BeginCombat(new CombatEncounter(early.Location, new[] { "map3:far-ant" }, "player"), WorldCombatTests.Spear(), new SeededCombatRandom(3));
            CombatantState dude = later.Get("player");
            Assert(dude.Stats.Special.Perception == basePe - 1 && later.PlayerDrugEvents.Single().DueTick == due, "The fight did not start with the queued reversal.");
            int seq = dude.Stats.Sequence;
            for (int guard = 0; guard < 40 && later.GameTime < due && !later.Turn.Over; guard++)
                if (later.Active?.IsPlayer == true) later.Execute(CombatActionProposal.EndTurn("player")); else CombatAi.TakeTurn(later);
            Assert(later.GameTime >= due && dude.Stats.Special.Perception == basePe && dude.Stats.Sequence == seq + 2 && later.PlayerDrugEvents.Count == 0,
                $"The reversal due mid-fight did not land (PE {dude.Stats.Special.Perception}, clock {later.GameTime} vs due {due}).");
        });

        check("Healing Powder's PE -1 lasts 360 game minutes per dose (CE drug bonus stat + queued DRUG event), in and out of fights, and saves", () =>
        {
            const long Restore = HealingDrugProfile.RestoreMinutes * 600L;
            var world = WorldDrugTests.World(carried: 3);
            var fight = WorldDrugTests.Hurt(world, 9, 99, 99, 1, 11);
            HealingUsed inFight = fight.Execute(CombatActionProposal.UseHealing("player")).Events.OfType<HealingUsed>().Single();
            WorldDrugTests.Win(fight);
            int pe = world.Character.Effective.Perception, sequence = world.Sheet.Sequence;
            Assert(world.CommitCombat(fight) == CombatCommitStatus.Ready, "The fight with a dose did not commit.");
            Assert(world.Sheet.Effective.Perception == pe - 1 && world.Sheet.Sequence == sequence - 2 && world.DrugBonus[1] == -1,
                $"A dose taken in combat left PE at {world.Sheet.Effective.Perception} (base {pe}).");
            Assert(world.DrugEvents.Single() is { Pid: HealingDrugProfile.Pid, Stat: 1, Amount: 1 } e && e.DueTick == inFight.GameTime + Restore,
                "The combat dose's PE did not come back 360 minutes after it was taken.");
            Assert(world.Character.Effective.Perception == pe && world.Character.Capture().Special.SequenceEqual(world.Sheet.Capture().Special),
                "The drug changed the saved character instead of a bonus stat.");

            // A second dose outside combat stacks; each comes back on its own clock.
            world.AdvanceTime(1000);
            long second = world.GameTime;
            Assert(world.UseDrug(world.Carried.First(), new CombatTests.Scripted(8), false).Status == DrugUseStatus.Ready, "Second dose refused.");
            Assert(world.Sheet.Effective.Perception == pe - 2 && world.DrugEvents.Count == 2 && world.DrugEvents[1].DueTick == second + Restore, "The second dose did not stack.");

            // Saved and resumed: penalty and pending reversals survive; forged drug state is refused.
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            Assert(saved.Drugs is { Bonus: [0, -2, 0, 0, 0, 0, 0] } d && d.Events.Length == 2, "The checkpoint did not keep the drug state.");
            WorldSession restored = WorldSession.Restore(_ => WorldDrugTests.Map(), new[] { 3, 126 }, saved, "catalog");
            Assert(restored.Sheet.Effective.Perception == pe - 2 && restored.DrugEvents.SequenceEqual(world.DrugEvents), "The restored world lost the drug state.");
            foreach (WorldCheckpoint bad in new[]
            {
                saved with { Drugs = saved.Drugs! with { Bonus = new[] { 0, -1, 0, 0, 0, 0, 0 } } },
                saved with { Drugs = saved.Drugs! with { Events = saved.Drugs.Events.Take(1).ToArray() } },
                saved with { Drugs = saved.Drugs! with { Events = saved.Drugs.Events.Select(x => x with { DueTick = x.DueTick + Restore }).ToArray() } },
                saved with { Drugs = saved.Drugs! with { Bonus = new[] { 2, -2, 0, 0, 0, 0, 0 } } },
                saved with { Drugs = saved.Drugs! with { Events = saved.Drugs.Events.Select(x => x with { Stat = 0 }).ToArray() } },
            })
            {
                bool refused = false;
                try { WorldSession.Restore(_ => WorldDrugTests.Map(), new[] { 3, 126 }, bad, "catalog"); } catch (InvalidDataException) { refused = true; }
                Assert(refused, "A forged drug state was accepted.");
            }

            // Time: the combat dose comes back first, then the second, exactly when due.
            foreach (WorldSession w in new[] { world, restored })
            {
                long untilFirst = w.DrugEvents[0].DueTick - w.GameTime;
                w.AdvanceTime((int)untilFirst - 1);
                Assert(w.Sheet.Effective.Perception == pe - 2, "PE came back early.");
                w.AdvanceTime(1);
                Assert(w.Sheet.Effective.Perception == pe - 1 && w.DrugEvents.Count == 1, "The first dose's PE did not come back on time.");
                w.AdvanceTime((int)(w.DrugEvents[0].DueTick - w.GameTime));
                Assert(w.Sheet.Effective.Perception == pe && w.DrugEvents.Count == 0 && w.DrugBonus.All(b => b == 0), "The second dose's PE did not come back.");
                Assert(w.Capture("catalog").Drugs == null, "A world without acting drugs still saves drug state.");
            }
        });

        check("Bloco F audio: the Fallout 4 set covers melee handling and the Temple creatures, and nothing else", () =>
        {
            const int Ant = Fo4CombatSounds.GiantAntPid, Scorpion = Fo4CombatSounds.RadscorpionPid, Human = 0x01000001;
            Assert(Fo4CombatSounds.Category(CombatSoundCue.WeaponSwing, '8') == "spear_swing" && Fo4CombatSounds.Category(CombatSoundCue.WeaponHit, '8') == "spear_hit"
                && Fo4CombatSounds.Category(CombatSoundCue.WeaponReady, '8') == "spear_ready" && Fo4CombatSounds.Category(CombatSoundCue.WeaponHolster, '8') == "spear_holster"
                && Fo4CombatSounds.Category(CombatSoundCue.ThrowFlight) == "throw_flight", "Spear handling is not mapped to the FO4 melee set.");
            Assert(Fo4CombatSounds.Category(CombatSoundCue.WeaponSwing, ' ') == "unarmed_swing" && Fo4CombatSounds.Category(CombatSoundCue.WeaponHit, ' ') == "unarmed_hit"
                && Fo4CombatSounds.Category(CombatSoundCue.WeaponHit, ' ', Ant) == null, "Human unarmed punches/kicks must use dedicated FO4 unarmed punch sounds.");
            Assert(Fo4CombatSounds.Category(CombatSoundCue.CreatureAttack, critterPid: Ant) == "ant_attack" && Fo4CombatSounds.Category(CombatSoundCue.CreatureHurt, critterPid: Ant) == "ant_hurt"
                && Fo4CombatSounds.Category(CombatSoundCue.CreatureDeath, critterPid: Scorpion) == "scorpion_death", "The Temple creatures are not mapped.");
            Assert(Fo4CombatSounds.Category(CombatSoundCue.WeaponSwing, 'p') == null && Fo4CombatSounds.Category(CombatSoundCue.WeaponHit, 'a') == null
                && Fo4CombatSounds.Category(CombatSoundCue.CreatureDeath, critterPid: Human) == null && Fo4CombatSounds.Category(CombatSoundCue.CreatureHurt) == null,
                "Firearms or human cries left the classic sounds.");
            Assert(Fo4CombatSounds.PathFor("ant_hurt", 5) == Fo4CombatSounds.Root + "ant_hurt/npc_ant_injured_02.wav" && Fo4CombatSounds.PathFor("ant_hurt", -1) != null
                && Fo4CombatSounds.PathFor(null, 0) == null && Fo4CombatSounds.PathFor("nothing", 0) == null, "Variants do not rotate through the category.");
        });

        check("Bloco F #16: debug god mode keeps the player's HP and one-hit kill makes each landed blow lethal", () =>
        {
            // God mode: three rounds next to an ant that bites; every blow lands on the log, none costs HP.
            var world = new WorldSession(_ => AntMap(), new[] { 3, 126 });
            int player = world.Location.Hex;
            string near = "map3:ant-near";
            MapDocument map = AntMap() with { };
            var objects = map.ObjectLayers[0].Objects.Append(CombatTests.Critter(Walk(player, 0, 1), AntPid, 6, 1, near)).ToArray();
            map = map with { ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = objects, DeclaredCount = objects.Length } } };
            world = new WorldSession(_ => map, new[] { 3, 126 });
            CombatSession fight = world.BeginCombat(new CombatEncounter(world.Location, new[] { near }, near), WorldCombatTests.Spear(), new SeededCombatRandom(3));
            fight.Cheats = new CombatCheats(PlayerInvulnerable: true);
            int hp = fight.Get("player").HitPoints;
            for (int guard = 0; guard < 60 && fight.Turn.Round < 6 && !fight.Turn.Over; guard++)
                if (fight.Active?.IsPlayer == true) fight.Execute(CombatActionProposal.EndTurn("player")); else CombatAi.TakeTurn(fight);
            Assert(fight.Log.OfType<AttackResolved>().Any(a => a.TargetId == "player" && a.Hit && a.Damage > 0), "The ant never landed a blow (the check proves nothing).");
            Assert(fight.Get("player").HitPoints == hp && fight.Get("player").Alive, "God mode let the player lose HP.");
            fight.Cheats = CombatCheats.None;
            Assert(!fight.Get("player").Invulnerable, "Turning the cheats off left the player invulnerable.");

            // One-hit kill: the first blow the player lands kills the ant, however little it rolled.
            world = new WorldSession(_ => map, new[] { 3, 126 });
            fight = world.BeginCombat(new CombatEncounter(world.Location, new[] { near }, "player"), WorldCombatTests.Spear(), new SeededCombatRandom(8));
            fight.Cheats = new CombatCheats(PlayerOneHitKill: true);
            for (int guard = 0; guard < 80 && !fight.Turn.Over && !fight.Log.OfType<AttackResolved>().Any(a => a.AttackerId == "player" && a.Hit); guard++)
            {
                if (fight.Active?.IsPlayer != true) { CombatAi.TakeTurn(fight); continue; }
                if (fight.Execute(CombatActionProposal.Attack("player", near)).Status != CombatActionStatus.Ready) fight.Execute(CombatActionProposal.EndTurn("player"));
            }
            AttackResolved first = fight.Log.OfType<AttackResolved>().First(a => a.AttackerId == "player" && a.Hit);
            Assert(first.TargetHitPoints == 0 && !fight.Get(near).Alive && fight.Log.OfType<CombatantDied>().Any(d => d.CombatantId == near && d.KillerId == "player"),
                $"One-hit kill left the ant standing (HP {first.TargetHitPoints}).");
        });

        check("Bloco F #16: debug kill-all and item grants go through the game's own records (XP, defeats, origins, weight)", () =>
        {
            // In a fight: every foe dies with its XP; the fight ends and commits as a won fight.
            var world = new WorldSession(_ => AntMap(), new[] { 3, 126 });
            string[] ants = { "map3:ant-a", "map3:ant-b", "map3:ant-c" };
            CombatSession fight = world.BeginCombat(new CombatEncounter(world.Location, ants, "player"), WorldCombatTests.Spear(), new SeededCombatRandom(4));
            CombatEvent[] deaths = fight.CheatKillHostiles();
            Assert(deaths.OfType<CombatantDied>().Count() == 3 && fight.Turn.Over && ants.All(a => !fight.Get(a).Alive), "Kill-all left a foe standing or the fight open.");
            Assert(world.CommitCombat(fight) == CombatCommitStatus.Ready && world.Defeated.Count == 3 && world.CombatExperience == deaths.OfType<CombatantDied>().Sum(d => d.Experience)
                && world.CombatExperience > 0, "The killed foes did not commit as a won fight with their XP.");
            // Out of a fight: the map's encounter critters are recorded defeated with their XP, and the save stays valid.
            world = new WorldSession(_ => AntMap(), new[] { 3, 126 });
            world.AdvanceTime(30, new SeededCombatRandom(2));
            string[] killed = world.DebugKillHostilesOnMap();
            Assert(killed.Length == 3 && world.Defeated.Count == 3 && world.CombatExperience > 0 && world.WanderTimers.Count == 0 && world.Survivors.Count == 0,
                "Out-of-fight kill-all did not record the defeats.");
            WorldSession restored = Restore(AntMap(), CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))));
            Assert(Fingerprint(restored) == Fingerprint(world), "The kill-all save does not restore: " + Diff(Fingerprint(world), Fingerprint(restored)));
            Assert(world.FindEncounter(world.Location) == null, "A killed critter still starts fights.");

            // Grants: an item from a far container lands in the inventory with its origin; weight still limits it.
            MapDocument items = ItemTransferTests.Map();
            var shop = new WorldSession(_ => items, new[] { 3 });
            DebugGrantableItem grant = shop.DebugGrantableItems().Single();
            Assert(shop.TakeItem(grant.OwnerKey, grant.ItemKey, 1, false) == ItemTakeStatus.TooFar, "The fixture container is not out of reach (the check proves nothing).");
            Assert(shop.DebugGrantItem(grant.OwnerKey, grant.ItemKey, 1) == ItemTakeStatus.Ready
                && shop.Carried.Single() is { Quantity: 1 } carried && carried.Source.Key == grant.ItemKey && carried.OwnerKey == grant.OwnerKey,
                "The grant did not carry the item with its origin.");
            Assert(shop.DebugGrantItem(grant.OwnerKey, grant.ItemKey, grant.Quantity) == ItemTakeStatus.InvalidQuantity, "A grant took more than the container holds.");
            var saved = shop.Capture("catalog");
            Assert(WorldSession.Restore(_ => items, new[] { 3 }, saved, "catalog").Carried.Single().Quantity == 1, "A granted item did not survive the save.");
        });

        check("Bloco F #9: save slots keep names, list the quick save and survive damaged or missing info", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "fr-slots-" + Guid.NewGuid().ToString("N"));
            try
            {
                var world = new WorldSession(_ => AntMap(), new[] { 3, 126 });
                WorldCheckpoint saved = world.Capture("catalog");
                string quick = Path.Combine(root, "preview.json");
                var slots = new CheckpointSlots(quick, Path.Combine(root, "slots"));
                Assert(slots.All().Count == CheckpointSlots.ManualSlots + 1 && !slots.AnyOccupied, "A fresh slot set is not empty.");
                Assert(slots.PathOf(CheckpointSlots.QuickIndex) == Path.GetFullPath(quick), "The quick slot moved off the historic checkpoint path.");
                // A historic single checkpoint (no info file) lists as the quick save.
                CheckpointFile.Write(quick, saved);
                CheckpointSlot legacy = slots.Get(0);
                Assert(legacy.Occupied && legacy.Quick && legacy.Info!.Name == "Quick Save", "The historic checkpoint is not listed as the quick save.");
                var now = new DateTime(2026, 11, 18, 22, 0, 0, DateTimeKind.Utc);
                string suggested = slots.SuggestedName(3, saved, "Chosen", now);
                Assert(suggested.StartsWith("Chosen · mapa 3 · XP 0", StringComparison.Ordinal), $"Unexpected suggested name '{suggested}'.");
                slots.Save(3, saved, "  Antes do\nTemplo  ", "Chosen", now);
                slots.Save(7, saved, "", "Chosen", now);
                slots.Save(9, saved, new string('x', 90), "Chosen", now);
                Assert(slots.Get(3).Info is { Name: "Antes doTemplo", Map: 3, Character: "Chosen", Experience: 0 } i3 && i3.SavedUtc == now,
                    $"Slot 3 did not keep its cleaned name and summary ({slots.Get(3).Info}).");
                Assert(slots.Get(7).Info!.Name == "Slot 07", "A blank name did not fall back to the slot label.");
                Assert(slots.Get(9).Info!.Name.Length == CheckpointSlots.MaxNameLength, "A long name was not cut to the limit.");
                Assert(slots.SuggestedName(3, saved, "Chosen", now) == "Antes doTemplo", "Saving over a slot does not offer its own name.");
                Assert(CheckpointFile.Encode(slots.Read(3)).SequenceEqual(CheckpointFile.Encode(saved)), "A slot did not read back its checkpoint.");
                Assert(slots.All().Count(s => s.Occupied) == 4, "The slot list does not show the four saves.");
                // Damaged info: the save still lists and loads.
                File.WriteAllText(Path.ChangeExtension(slots.PathOf(7), ".meta.json"), "{ not json");
                Assert(slots.Get(7) is { Occupied: true, Info.Name: "Slot 07" }, "A damaged info file hid its save.");
                // Info without its checkpoint is not a save.
                File.Delete(slots.PathOf(9));
                Assert(!slots.Get(9).Occupied, "An info file without its checkpoint listed as a save.");
                bool refused = false;
                try { slots.PathOf(CheckpointSlots.ManualSlots + 1); } catch (ArgumentOutOfRangeException) { refused = true; }
                Assert(refused, "A slot past the last one was accepted.");
            }
            finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
        });

        check("Bloco F #30: a save restores the whole world state, and the world resumes as it would have without the save", () =>
        {
            MapDocument map = AntMap();
            var world = new WorldSession(_ => map, new[] { 3, 126 });
            // Creatures wander for a while: positions move and their timed events are queued at arbitrary points.
            world.AdvanceTime(77, new SeededCombatRandom(5));
            world.AdvanceTime(123, new SeededCombatRandom(6));
            Assert(world.Survivors.Count > 0 && world.WanderTimers.Count > 0, "The fixture did not wander before the save.");
            WorldCheckpoint saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            WorldSession restored = Restore(map, saved);
            Assert(Fingerprint(restored) == Fingerprint(world), "The restored world differs from the saved one: " + Diff(Fingerprint(world), Fingerprint(restored)));
            // Resuming: both worlds see the same time and the same dice; queued events must fire exactly as they would have.
            for (int i = 0; i < 4; i++)
            {
                world.AdvanceTime(60, new SeededCombatRandom(40UL + (ulong)i));
                restored.AdvanceTime(60, new SeededCombatRandom(40UL + (ulong)i));
                Assert(Fingerprint(restored) == Fingerprint(world),
                    $"After {i + 1} step(s) the restored world drifted from the original (queued events were replayed or lost): " + Diff(Fingerprint(world), Fingerprint(restored)));
            }
            Assert(CheckpointFile.Encode(restored.Capture("catalog")).SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))),
                "The resumed world saves differently from the original.");
        });
    }
}
