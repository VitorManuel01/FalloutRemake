using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// AI audit (Downtown's brahmins, Torr on the Grazing), real RPU data (<see cref="KlamathBrahmins"/>):
/// <list type="bullet">
/// <item>zcbrahmn and the pen's kcdunbra: fixed_param 3 floats ":: GRUNT ::" and drops a pile one hex behind (kcdunbra
/// always, zcbrahmn one roll in three); the save keeps the piles, the Shovel removes one, leaving and re-entering clears them.</item>
/// <item>The drinks of use_obj_on_p_proc (one unit drunk, the brahmin lies; another item refused); the save keeps it lying
/// and an entry stands it up (RPU map_enter_p_proc).</item>
/// <item>Examining (CE _obj_examine): zcbrahmn's description_p_proc shows 203:105; kcdunbra's, with GVAR 734 and a
/// Perception roll, floats the brands line on the dude, sets its LVAR 0 and MVAR 19 (Ardin's and the Duntons' options).</item>
/// <item>kctorr's first critter_p_proc branch on the Grazing: MVAR 18 (a brahmin the dude killed) → Node021 and LVAR 5 = 2,
/// after which he attacks the dude on sight.</item>
/// </list>
/// </summary>
public static class KlamathBrahminReport
{
    const int Downtown = PrologueWorldMap.Downtown, Grazing = KlamathGrazing.Map;
    const int BeerPid = 124, RustlerHunt = 734, BrandsSeen = 19, GuardJob = KlamathGrazing.GuardStatus;

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var packets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);
        IntProgram? Pinned(string path)
        {
            try { return IntProgram.Read(data.Read(path)) is var p && KlamathBrahmins.Programs[path] is var pin && p.Source.Size == pin.Size && p.Source.Sha256 == pin.Sha256 ? p : null; }
            catch (Exception error) when (error is IOException or InvalidDataException or KeyNotFoundException) { return null; }
        }
        if (KlamathBrahmins.Programs.Keys.Any(path => Pinned(path) == null))
            return new { Status = "KLAMATH_BRAHMINS_NOT_PINNED" };

        WorldSession Seeded(WorldSession w, int seed)
        {
            var dice = new Random(seed);
            w.ScriptRandom = (min, max) => dice.Next(min, max + 1);
            return w;
        }
        WorldCheckpoint Save(WorldSession w) => CheckpointFile.Decode(CheckpointFile.Encode(w.Capture(catalog.Source.Sha256)));
        WorldSession Reload(WorldCheckpoint saved, int seed = 43) => Seeded(WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, saved,
            catalog.Source.Sha256, 3, runtimePrototype: prototypes.Get, aiPackets: packets, scriptProfile: () => profile), seed);
        // The state a save can hold, written into one: globals, map variables, and Downtown's pen (kladwtwn's rustled herd).
        WorldSession Edit(WorldSession w, (int Index, int Value)[] globals, (int Map, int Index, int Value)[] mapVars, SavedSpawnedCritter[]? critters = null)
        {
            WorldCheckpoint saved = Save(w);
            SavedScriptWorld script = saved.Script ?? throw new InvalidOperationException("The save lacks its script state.");
            script = script with
            {
                Globals = script.Globals.Where(g => globals.All(n => n.Index != g.Index)).Concat(globals.Select(g => new SavedScriptVar(g.Index, g.Value)))
                    .OrderBy(g => g.Index).ToArray(),
                MapVariables = script.MapVariables.Where(v => mapVars.All(n => n.Map != v.Map || n.Index != v.Index))
                    .Concat(mapVars.Select(v => new SavedScriptMapVar(v.Map, v.Index, v.Value))).OrderBy(v => v.Map).ThenBy(v => v.Index).ToArray(),
            };
            if (critters != null) script = script with { Critters = critters };
            return Reload(saved with { Script = script });
        }
        int Global(WorldSession w, int index) => w.ScriptVariable(IntVariableScope.GameGlobal, index);
        int MapVar(WorldSession w, int map, int index) => w.ScriptVariable(IntVariableScope.Map, index, map);
        MapObject Live(WorldSession w, MapObject o) => w.EffectiveObject(w.CurrentMap, o);
        MapObject[] Bound(WorldSession w, string program) => w.Current.Map.AllObjects.Where(o => o.Header.Pid >> 24 == 1
            && w.Current.Map.ScriptBindings.Any(b => b.Sid == o.Header.Sid && string.Equals(b.Program.Path, program, StringComparison.OrdinalIgnoreCase))).ToArray();
        void Pass(WorldSession w, int ticks, ulong seed)
        {
            var dice = new SeededCombatRandom(seed);
            for (int t = 0; t < ticks; t += 10) w.AdvanceTime(10, dice);
        }
        int Beers(WorldSession w) => w.Carried.Where(c => c.Source.Header.Pid == BeerPid).Sum(c => c.Quantity);
        void GiveBeer(WorldSession w, MapObject owner, int count)
        {
            Prototype beer = prototypes.Get(BeerPid);
            var source = new MapObject($"grant:script:{w.CurrentMap}:{owner.Key}:{BeerPid}", -1, 0, 0, owner.ContainerElevation,
                new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, beer.Fid, 0, owner.Header.Elevation, beer.Pid, 0, 0, 0, 0, -1, -1),
                0, 0, 0, beer.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
            w.Current.Items.GrantScriptItem(owner.Key, source, beer, count);
        }

        var start = new WorldSession(Load, PrologueWorldMap.CampaignMaps, 3, runtimePrototype: prototypes.Get, aiPackets: packets, scriptProfile: () => profile);
        start.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(5, 6, 5, 7, 5, 7, 5), Array.Empty<CharacterTrait>(),
            new[] { CharacterSkill.MeleeWeapons, CharacterSkill.Unarmed, CharacterSkill.Speech }, 25, 0));
        Seeded(start, 41);
        if (start.LoadMapFromScript(Downtown).Status != ExitStatus.Ready) throw new InvalidOperationException("Could not reach Downtown.");

        // Downtown with the rustled herd in the pen (GVAR 77 = 2, kladwtwn's 12093) and the rustler hunt open (GVAR 734 = 1).
        var pen = new[] { new SavedSpawnedCritter(Downtown, WorldSession.SpawnedKeyPrefix(Downtown) + 1, KlamathGrazing.RustledBrahminPid,
            KlamathGrazing.RustledPens[0], Unscripted: true) };
        WorldSession town = Edit(start, new[] { (KlamathGrazing.HerdStatus, KlamathGrazing.HerdInDowntown), (RustlerHunt, 1) }, Array.Empty<(int, int, int)>(), pen);
        MapObject[] generic = Bound(town, KlamathBrahmins.Generic);
        MapObject rustled = town.Current.Map.AllObjects.Single(o => o.Key == pen[0].Key);
        if (generic.Length != 3) throw new InvalidOperationException($"Downtown holds {generic.Length} zcbrahmn brahmins instead of 3.");

        // Examining: zcbrahmn's description_p_proc overrides with 203:105.
        string generic105 = profile.Message(KlamathBrahmins.Messages, 105);
        var genericLook = town.ExamineCritter(generic[0].Key);
        if (genericLook.Status != CritterExamineStatus.Ready || !genericLook.Lines.SequenceEqual(new[] { generic105 }))
            throw new InvalidOperationException($"zcbrahmn's description: {genericLook.Status} {string.Join(" | ", genericLook.Lines)}.");
        // kcdunbra: the Perception roll (do_check) decides; repeat until it passes. Only then LVAR 0 and MVAR 19 change.
        int looks = 0; town.TakeScriptFloats();
        ScriptFloat[] brands = Array.Empty<ScriptFloat>();
        while (MapVar(town, Downtown, BrandsSeen) == 0 && looks++ < 40)
        {
            var look = town.ExamineCritter(rustled.Key);
            brands = town.TakeScriptFloats();
            // A float also goes to the message log, as the townsfolk remarks do.
            if (look.Status != CritterExamineStatus.Ready || !look.Lines.OrderBy(l => l, StringComparer.Ordinal)
                    .SequenceEqual(brands.Select(f => f.Text).Append(generic105).OrderBy(l => l, StringComparer.Ordinal)))
                throw new InvalidOperationException($"kcdunbra's description: {look.Status} {string.Join(" | ", look.Lines)}.");
            if (MapVar(town, Downtown, BrandsSeen) == 0 && brands.Length != 0) throw new InvalidOperationException("A failed Perception roll floated the brands line.");
        }
        string[] brandLines = { profile.Message(1389, 100), profile.Message(1389, 101) };
        if (MapVar(town, Downtown, BrandsSeen) != 1 || brands is not [{ Speaker: "player" } brandFloat] || !brandLines.Contains(brandFloat.Text))
            throw new InvalidOperationException($"The brands were not noticed: MVAR 19 = {MapVar(town, Downtown, BrandsSeen)}, floats {string.Join(" | ", brands.Select(f => f.Speaker + ":" + f.Text))}.");
        if (town.SpawnedCritters.Single(c => c.Key == rustled.Key).Locals is not [1, ..])
            throw new InvalidOperationException("kcdunbra's LVAR 0 was not kept on the created brahmin.");
        town.ExamineCritter(rustled.Key);
        if (town.TakeScriptFloats().Length != 0) throw new InvalidOperationException("The brands line floated twice for one brahmin.");
        var reloaded = Reload(Save(town));
        reloaded.ExamineCritter(rustled.Key);
        if (reloaded.SpawnedCritters.Single(c => c.Key == rustled.Key).Locals is not [1, ..] || MapVar(reloaded, Downtown, BrandsSeen) != 1
            || reloaded.TakeScriptFloats().Length != 0)
            throw new InvalidOperationException("The save lost kcdunbra's LVAR 0 or MVAR 19.");
        // Without the hunt (GVAR 734 = 0) the brands are never noticed.
        WorldSession unhunted = Edit(start, new[] { (KlamathGrazing.HerdStatus, KlamathGrazing.HerdInDowntown) }, Array.Empty<(int, int, int)>(), pen);
        for (int i = 0; i < 20; i++) unhunted.ExamineCritter(rustled.Key);
        if (MapVar(unhunted, Downtown, BrandsSeen) != 0 || unhunted.TakeScriptFloats().Length != 0)
            throw new InvalidOperationException("The brands were noticed without the rustler hunt.");

        // fixed_param 3: on a load the timers wait a full 120..300 s; after it the piles appear behind the brahmins.
        var dung = Reload(Save(town), 47);
        dung.TakeScriptFloats();
        Pass(dung, 100 * 10, 5);
        if (dung.BrahminDung.Count != 0) throw new InvalidOperationException("A pile dropped before 120 s after a load.");
        Pass(dung, 15 * 600, 5);
        ScriptFloat[] grunts = dung.TakeScriptFloats();
        string grunt = profile.Message(KlamathBrahmins.Messages, KlamathBrahmins.Grunt);
        var piles = dung.BrahminDung.ToArray();
        var droppers = new[] { rustled }.Concat(generic).Select(b => Live(dung, b)).ToArray();
        bool Behind(SavedBrahminDung pile) => droppers.Any(b => pile.Elevation == b.Header.Elevation
            && pile.Tile == OriginalPathfinder.TileInDirection(b.Header.Tile, (b.Header.Rotation + 3) % 6, 1));
        int rustledPiles = grunts.Count(f => f.Speaker == rustled.Key);
        if (piles.Length == 0 || piles.Length != grunts.Length || grunts.Any(f => f.Text != grunt || droppers.All(b => b.Key != f.Speaker))
            || !piles.All(Behind) || rustledPiles < 3 || piles.Select(p => p.Key).Distinct().Count() != piles.Length)
            throw new InvalidOperationException($"The brahmins' piles: {piles.Length} piles, {grunts.Length} grunts ({rustledPiles} from the pen).");
        int genericPiles = grunts.Length - rustledPiles;
        var kept = Reload(Save(dung));
        if (!kept.BrahminDung.Select(p => p.Key).SequenceEqual(piles.Select(p => p.Key)))
            throw new InvalidOperationException("The save did not keep the piles.");
        // The Shovel (ziBraPoo use_obj_on_p_proc) removes a pile; a Beer does nothing.
        GiveBeer(kept, generic[1], 1);
        CarriedItem beerItem = kept.Carried.First(c => c.Source.Header.Pid == BeerPid);
        var shovelProto = prototypes.Get(KlamathBrahmins.ShovelPid);
        var shovelSource = new MapObject($"grant:script:{Downtown}:{generic[1].Key}:{KlamathBrahmins.ShovelPid}", -1, 0, 0, generic[1].ContainerElevation,
            new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, shovelProto.Fid, 0, 0, shovelProto.Pid, 0, 0, 0, 0, -1, -1),
            0, 0, 0, shovelProto.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
        kept.Current.Items.GrantScriptItem(generic[1].Key, shovelSource, shovelProto, 1);
        CarriedItem shovel = kept.Carried.First(c => c.Source.Header.Pid == KlamathBrahmins.ShovelPid);
        string pileKey = piles[0].Key;
        if (!kept.AcceptsItemUse(pileKey) || kept.UseItemOnScenery(beerItem, pileKey, false).Status == SceneryItemUseStatus.Ready
            || kept.UseItemOnScenery(shovel, pileKey, false).Status != SceneryItemUseStatus.Ready || kept.BrahminDung.Any(p => p.Key == pileKey)
            || kept.BrahminDung.Count != piles.Length - 1 || Beers(kept) != 1)
            throw new InvalidOperationException("The Shovel did not remove the pile (or the Beer did).");

        // Drinks: one Beer drunk, the brahmin lies; a lying one is not drunk on again with a new fall; another item is refused.
        GiveBeer(kept, generic[2], 2);
        var refused = kept.UseItemOnScenery(shovel, rustled.Key, false);
        var drank = kept.UseItemOnScenery(kept.Carried.First(c => c.Source.Header.Pid == BeerPid), rustled.Key, false);
        var genericDrank = kept.UseItemOnScenery(kept.Carried.First(c => c.Source.Header.Pid == BeerPid), generic[0].Key, false);
        string[] falls = kept.TakeBrahminDrinks();
        if (refused.Status == SceneryItemUseStatus.Ready || drank.Status != SceneryItemUseStatus.Ready || genericDrank.Status != SceneryItemUseStatus.Ready
            || !kept.BrahminLying(rustled.Key) || !kept.BrahminLying(generic[0].Key) || Beers(kept) != 1
            || !falls.SequenceEqual(new[] { rustled.Key, generic[0].Key }))
            throw new InvalidOperationException($"The Klamath brahmins did not drink and lie down: {refused.Status} {drank.Status} {genericDrank.Status}, beers {Beers(kept)}.");
        var lyingLoad = Reload(Save(kept));
        if (!lyingLoad.BrahminLying(rustled.Key) || !lyingLoad.BrahminLying(generic[0].Key) || lyingLoad.BrahminDung.Count != piles.Length - 1)
            throw new InvalidOperationException("The save did not keep the brahmins down or the piles.");

        // Leaving (map_exit_p_proc) and coming back (map_enter_p_proc) clear the piles; the entry stands the brahmins up and
        // queues fixed_param 3 0..1 s away, so the pen's brahmin drops at once.
        int away = lyingLoad.Current.Map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Pid is >= 0x05000010 and <= 0x05000017)
            .Select(o => o.State.GetValueOrDefault("destinationMap", int.MinValue)).First(d => d != Downtown && PrologueWorldMap.CampaignMaps.Contains(d));
        if (lyingLoad.LoadMapFromScript(away).Status != ExitStatus.Ready || lyingLoad.BrahminDung.Count != 0
            || lyingLoad.LoadMapFromScript(Downtown).Status != ExitStatus.Ready || lyingLoad.BrahminDung.Count != 0
            || lyingLoad.BrahminLying(rustled.Key) || lyingLoad.BrahminLying(generic[0].Key))
            throw new InvalidOperationException("Leaving and re-entering Downtown did not clear the piles and stand the brahmins up.");
        lyingLoad.TakeScriptFloats();
        Pass(lyingLoad, 20, 9);
        if (!lyingLoad.TakeScriptFloats().Any(f => f.Speaker == rustled.Key) || lyingLoad.BrahminDung.Count == 0)
            throw new InvalidOperationException("The pen's brahmin did not drop within a second of the entry.");

        // Torr on the Grazing: with the guard job (GVAR 182 = 1) he stands at 17701; MVAR 18 makes him float Node021 and attack.
        WorldSession guarded = Edit(start, new[] { (GuardJob, KlamathGrazing.Active) }, Array.Empty<(int, int, int)>());
        if (guarded.LoadMapFromScript(Grazing, profile.GrazingStart).Status != ExitStatus.Ready)
            throw new InvalidOperationException("Could not reach the Grazing.");
        MapObject torr = Bound(guarded, KlamathMerchants.TorrProgram).Single();
        int TorrLocal(WorldSession w) => w.ScriptVariable(IntVariableScope.ScriptLocal, ArroyoHostilityProfile.CaughtVariable, Grazing, torr.Header.Sid);
        Pass(guarded, 50, 3);
        if (TorrLocal(guarded) != 0 || (Live(guarded, torr).Header.Flags & HexNavigation.Hidden) != 0)
            throw new InvalidOperationException("Torr turned on the dude without MVAR 18, or is not on the field.");
        {
            var calmNav = guarded.Current.Doors.Navigation(0);
            int calmBeside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(Live(guarded, torr).Header.Tile, d)).OfType<int>().First(h => calmNav.Walkable(h) && !calmNav.IsExit(h));
            var calm = Reload(Save(guarded));
            calm.Current.Travel.Arrive(new(Grazing, 0, calmBeside, 0));
            if (calm.FindEncounter(calm.Location)?.FoeKeys.Contains(torr.Key) == true)
                throw new InvalidOperationException("Torr attacked the dude without MVAR 18.");
        }
        WorldSession angry = Edit(guarded, Array.Empty<(int, int)>(), new[] { (Grazing, KlamathGrazing.DudeKilledBrahmin, 1) });
        angry.TakeScriptFloats();
        Pass(angry, 10, 3);
        string[] node021 = Enumerable.Range(500, 7).Select(id => profile.Message(86, id)).ToArray();
        ScriptFloat[] torrFloats = angry.TakeScriptFloats().Where(f => f.Speaker == torr.Key).ToArray();
        // He attacks once he sees the dude (the entry hex is screened by the field's props): the dude steps beside him.
        var nav = angry.Current.Doors.Navigation(0);
        int beside = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(Live(angry, torr).Header.Tile, d)).OfType<int>().First(h => nav.Walkable(h) && !nav.IsExit(h));
        angry.Current.Travel.Arrive(new(Grazing, 0, beside, 0));
        bool attacks = angry.FindEncounter(angry.Location)?.FoeKeys.Contains(torr.Key) == true;
        if (TorrLocal(angry) != ArroyoHostilityProfile.Caught || torrFloats is not [{ } torrFloat] || !node021.Contains(torrFloat.Text) || !attacks)
            throw new InvalidOperationException($"Torr with MVAR 18: LVAR 5 = {TorrLocal(angry)}, floats {torrFloats.Length}, attacks {attacks}.");

        // The Duntons on the Grazing (kcdunton @5220, KlamathGrazingDuntons): with the guard job they stand on the field and the
        // calm run above left GVAR 184 alone. The scorpions all dead (MVAR 5 >= MVAR 19), or GVAR 75 (a violent failure), end the
        // rustle: GVAR 184 = 1, both run toward 13915 and their scamper 2 s later hides them with MVAR 3 = 1, which a save keeps.
        MapObject[] duntons = Bound(guarded, KlamathMerchants.DuntonProgram);
        bool Drawn(WorldSession w, MapObject o) => (Live(w, o).Header.Flags & HexNavigation.Hidden) == 0;
        if (duntons.Length != 2 || !duntons.All(d => Drawn(guarded, d)) || Global(guarded, KlamathGrazingDuntons.RustleOver) != 0)
            throw new InvalidOperationException($"The guard job's Grazing holds {duntons.Length} Duntons, drawn {duntons.Count(d => Drawn(guarded, d))}, GVAR 184 = {Global(guarded, KlamathGrazingDuntons.RustleOver)}.");
        int scorpions = MapVar(guarded, Grazing, KlamathGrazing.ScorpionTotal);
        object Flee(WorldSession w, string cause)
        {
            w.TakeCritterRuns();
            var dice = new SeededCombatRandom(5);
            w.AdvanceTime(1, dice);
            var runs = w.TakeCritterRuns().Where(r => duntons.Any(d => d.Key == r.Key)).ToArray();
            if (Global(w, KlamathGrazingDuntons.RustleOver) != 1 || !duntons.All(d => Drawn(w, d)) || runs.Length != 2 || runs.Any(r => !r.Running)
                || runs.Any(r => FalloutGrid.Distance(r.Tiles()[^1], KlamathGrazingDuntons.Exit) >= FalloutGrid.Distance(r.Tiles()[0], KlamathGrazingDuntons.Exit)))
                throw new InvalidOperationException($"{cause}: GVAR 184 = {Global(w, KlamathGrazingDuntons.RustleOver)}, {runs.Length} runs toward 13915.");
            w.AdvanceTime(KlamathGrazingDuntons.ScamperTicks - 1, dice); // add_timer_event counts from the tick critter_p_proc ran on
            if (duntons.Any(d => !Drawn(w, d)) || MapVar(w, Grazing, KlamathGrazingDuntons.OffMap) != 0)
                throw new InvalidOperationException($"{cause}: a Dunton scampered before its 2 s timer.");
            w.AdvanceTime(1, dice);
            if (duntons.Any(d => Drawn(w, d)) || MapVar(w, Grazing, KlamathGrazingDuntons.OffMap) != 1)
                throw new InvalidOperationException($"{cause}: the scamper did not hide both Duntons with MVAR 3 = 1.");
            var loaded = Reload(Save(w));
            if (duntons.Any(d => Drawn(loaded, d)) || Global(loaded, KlamathGrazingDuntons.RustleOver) != 1 || MapVar(loaded, Grazing, KlamathGrazingDuntons.OffMap) != 1)
                throw new InvalidOperationException($"{cause}: the save brought the Duntons back.");
            return new { Cause = cause, Runs = runs.Select(r => new { r.Key, From = r.Tiles()[0], To = r.Tiles()[^1] }).ToArray() };
        }
        // The field's scorpions die where they stand (their kcscorp destroy_p_proc counts MVAR 5), with no time passing.
        WorldSession hunted = Reload(Save(guarded));
        string[] slain = hunted.DebugKillHostilesOnMap();
        if (MapVar(hunted, Grazing, KlamathGrazing.ScorpionsKilled) < scorpions || slain.Any(k => duntons.Any(d => d.Key == k)))
            throw new InvalidOperationException($"Killing the field's {slain.Length} hostiles left MVAR 5 = {MapVar(hunted, Grazing, KlamathGrazing.ScorpionsKilled)} of {scorpions}.");
        var cleared = Flee(hunted, "scorpions killed");
        var violent = Flee(Edit(guarded, new[] { (KlamathGrazingDuntons.RustleFailViolent, 1) }, Array.Empty<(int, int, int)>()), "GVAR 75");

        return new
        {
            Status = "KLAMATH_BRAHMINS_OK",
            Examine = new { Generic = genericLook.Lines, BrandsLine = brandFloat.Text, Rolls = looks, BrandsSeen = 1, KeptOnLoad = true, WithoutHunt = 0 },
            Dung = new { Piles = piles.Length, FromPen = rustledPiles, FromGeneric = genericPiles, Grunt = grunt, KeptOnLoad = true, Shovel = "removed",
                ClearedByReentry = true, DroppedAfterEntry = true },
            Drinks = new { Rustled = drank.Status.ToString(), Generic = genericDrank.Status.ToString(), Refused = refused.Status.ToString(),
                KeptOnLoad = true, StoodOnEntry = true, Via = away },
            GrazingTorr = new { Node021 = torrFloat.Text, Local5 = ArroyoHostilityProfile.Caught, Attacks = attacks },
            GrazingDuntons = new { Scorpions = scorpions, Cleared = cleared, Violent = violent },
        };
    }
}
