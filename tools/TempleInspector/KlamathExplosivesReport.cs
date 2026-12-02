using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// AI audit, real data: the explosive weapons' PROs (CE weaponGetDamageRadius and isGrenade read from them) and Downtown's
/// Frag Grenade (kladwtwn, carried by a child) and Molotov Cocktail (in a bookcase; its PRO deals explosion damage, so CE
/// throws it as a grenade): the Molotov thrown by the dude in a fight, its blast and the unit spent.
/// </summary>
internal static class KlamathExplosivesReport
{
    const int FragPid = 25, RocketLauncherPid = 13, MolotovPid = 159;

    public static object Create(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var cache = new Dictionary<int, MapDocument>();
        MapDocument Load(int id) => cache.TryGetValue(id, out var m) ? m : cache[id] = catalog.Load(data, id);
        var profile = ScriptDialogueProfile.Create(data);
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var packets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);

        // 1. The PROs: every weapon whose first mode bursts (a grenade, or an explosive shot or throw).
        var weapons = new List<(int Pid, CombatWeapon Weapon)>();
        for (int pid = 1; pid < 1000; pid++)
        {
            Prototype? prototype;
            try { prototype = prototypes.Get(pid); } catch (Exception e) when (e is InvalidDataException or FileNotFoundException or KeyNotFoundException) { continue; }
            if (prototype is not { Type: 0, Subtype: WeaponPrototypeData.Subtype }) continue;
            WeaponPrototypeData pro = WeaponPrototypeData.Read(prototype);
            if (WeaponPrototypeData.TypeOf(pro.PrimaryMode) == WeaponAttackType.None || pro.PrimaryMode == WeaponAttackMode.Flame) continue;
            CombatWeapon weapon = CombatWeapon.Primary($"PID {pid}", pro);
            if (weapon.Explodes || weapon.DamageRadius > 0 || pid == MolotovPid) weapons.Add((pid, weapon));
        }
        var expected = new Dictionary<int, (bool Grenade, int Radius)> { [FragPid] = (true, 2), [MolotovPid] = (true, 2), [RocketLauncherPid] = (false, 3) };
        foreach (var (pid, want) in expected)
            if (weapons.FirstOrDefault(w => w.Pid == pid).Weapon is not { } weapon || (weapon.Grenade, weapon.DamageRadius) != want || weapon.BlastRadius != want.Radius)
                throw new InvalidOperationException($"PID {pid} is not the expected weapon ({want}): " + string.Join(", ", weapons.Select(w => $"{w.Pid} {w.Weapon.AttackType} {w.Weapon.DamageType} r{w.Weapon.DamageRadius}")));

        // 2. Downtown's grenade.
        var world = new WorldSession(Load, PrologueWorldMap.CampaignMaps, 3, runtimePrototype: prototypes.Get, aiPackets: packets, scriptProfile: () => profile);
        world.StartNewGame(PlayerCharacter.Create("Escolhido", new Special(6, 5, 5, 5, 5, 9, 5), Array.Empty<CharacterTrait>(),
            new[] { CharacterSkill.Throwing, CharacterSkill.SmallGuns, CharacterSkill.Speech }, 25, 0));
        var dice = new Random(41);
        world.ScriptRandom = (min, max) => dice.Next(min, max + 1);
        if (world.LoadMapFromScript(PrologueWorldMap.Downtown).Status != ExitStatus.Ready) throw new InvalidOperationException("Could not reach Downtown.");
        MapObject carrier = world.Current.Map.AllObjects.FirstOrDefault(o => o.Header.Pid >> 24 == 1 && o.Inventory.Any(i => i.Object.Header.Pid == FragPid))
            ?? throw new InvalidOperationException("No Downtown critter carries a Frag Grenade.");
        // The child's grenade stays with the child (a critter is no container); the bookcase's Molotov, a grenade too, is taken.
        var grantable = world.DebugGrantableItems().FirstOrDefault(g => g.Pid == MolotovPid)
            ?? throw new InvalidOperationException("Downtown's Molotov Cocktail cannot be taken.");
        if (world.DebugGrantItem(grantable.OwnerKey, grantable.ItemKey, 1) != ItemTakeStatus.Ready) throw new InvalidOperationException("The Molotov was not taken.");
        CarriedItem grenade = world.Carried.Single(c => c.Source.Header.Pid == MolotovPid);
        if (world.Wield(grenade, Hand.Left, false) != HandStatus.Ready || world.PlayerWeapon() is not { Grenade: true })
            throw new InvalidOperationException("The grenade is not the player's weapon.");

        // 3. Thrown at a citizen standing within its range: the blast, the unit spent.
        // A citizen and a spot 3 to 5 hexes from it with a clear throw; the dude's turn first.
        CombatSession? fight = null;
        MapObject? target = null;
        foreach (MapObject candidate in world.DebugKlamathTrainingTargets().Take(12))
        {
            foreach (int hex in Spots(world, candidate))
            {
                world.Current.Travel.Arrive(new(world.CurrentMap, candidate.Header.Elevation, hex, OriginalStraightPath.RotationTo(hex, candidate.Header.Tile)));
                if (world.DebugKlamathTrainingEncounter(candidate.Key) is not { } encounter) continue;
                CombatSession attempt = world.BeginCombat(encounter, world.PlayerWeapon(), new SeededCombatRandom(11));
                attempt.Cheats = new CombatCheats(PlayerInvulnerable: true, PlayerOneHitKill: false);
                for (int guard = 0; guard < 40 && attempt.Active is not { IsPlayer: true } && !attempt.Turn.Over; guard++) CombatAi.TakeTurn(attempt);
                if (attempt.Active is { IsPlayer: true } && attempt.Get(candidate.Key).Alive
                    && attempt.Preview(CombatActionProposal.Attack("player", candidate.Key)).Status == CombatActionStatus.Ready) { fight = attempt; target = candidate; break; }
                world.AbandonCombat();
            }
            if (fight != null) break;
        }
        if (fight == null || target == null) throw new InvalidOperationException("No citizen could be thrown at.");
        CombatantState foe = fight.Get(target.Key);
        int targetHex = foe.Hex;
        var result = fight.Execute(CombatActionProposal.Attack("player", foe.Id));
        if (result.Status != CombatActionStatus.Ready) throw new InvalidOperationException($"The throw was refused: {result.Status}.");
        WeaponExploded blast = result.Events.OfType<WeaponExploded>().SingleOrDefault()
            ?? throw new InvalidOperationException("No blast: " + string.Join(", ", result.Events.Select(e => e.GetType().Name)));
        WeaponThrown thrown = result.Events.OfType<WeaponThrown>().Single();
        bool hit = result.Events.OfType<AttackResolved>().Single().Hit;
        if (!thrown.Spent || thrown.LandingHex != blast.CenterHex || blast.Radius != 2 || hit && blast.CenterHex != targetHex)
            throw new InvalidOperationException($"The blast diverged: {blast}, {thrown}.");
        if (world.Carried.Any(c => c.Source.Header.Pid == MolotovPid) || world.GroundItems.Any(g => world.GroundSource(g.SourceMap, g.Item)?.Header.Pid == MolotovPid))
            throw new InvalidOperationException("The grenade is still carried or lies on the ground.");
        int struck = blast.Hits.Length;
        world.AbandonCombat();

        // 4. The spent Molotov survives a save: still gone after loading.
        var checkpoint = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture(catalog.Source.Sha256)));
        var loaded = WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, checkpoint, catalog.Source.Sha256, 3,
            runtimePrototype: prototypes.Get, aiPackets: packets, scriptProfile: () => profile);
        if (loaded.Carried.Any(c => c.Source.Header.Pid == MolotovPid) || loaded.DebugGrantableItems().Any(g => g.ItemKey == grantable.ItemKey))
            throw new InvalidOperationException("The spent Molotov came back after loading.");

        // 5. The child takes its Frag Grenade into a fight as a grenade the AI can throw.
        var childFight = loaded.BeginCombat(new CombatEncounter(loaded.Location, new[] { carrier.Key }, "player"), loaded.PlayerWeapon(), new SeededCombatRandom(5));
        CarriedWeapon childGrenade = childFight.Get(carrier.Key).CarriedWeapons.FirstOrDefault(w => w.Primary.Pid == FragPid)
            ?? throw new InvalidOperationException("The child fights without its Frag Grenade.");
        if (!childGrenade.Primary.Grenade || childGrenade.Primary.BlastRadius != 2) throw new InvalidOperationException("The child's grenade does not burst.");
        loaded.AbandonCombat();

        return new
        {
            Status = "KLAMATH_EXPLOSIVES_OK",
            Weapons = weapons.Select(w => new { w.Pid, w.Weapon.Grenade, w.Weapon.DamageRadius, DamageType = w.Weapon.DamageType.ToString() }).ToArray(),
            FragCarrier = new { carrier.Key, carrier.Header.Tile, Grenade = childGrenade.ItemKey, childGrenade.Quantity },
            Molotov = new { grantable.OwnerKey, grantable.ItemKey },
            Throw = new { Target = target.Key, Hit = hit, blast.CenterHex, Struck = struck, Backwash = blast.Backwash?.Damage }
        };
    }

    // Walkable hexes 3 to 5 away from the critter, nearest first.
    static IEnumerable<int> Spots(WorldSession world, MapObject target)
    {
        var nav = world.Current.Doors.Navigation(target.Header.Elevation);
        return Enumerable.Range(3, 3).SelectMany(d => Enumerable.Range(0, 6).Select(r => OriginalPathfinder.TileInDirection(target.Header.Tile, r, d)))
            .Where(h => nav.Walkable(h) && !nav.IsExit(h)).Distinct();
    }
}
