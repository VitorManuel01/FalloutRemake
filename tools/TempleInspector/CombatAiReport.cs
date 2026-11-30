using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

/// <summary>
/// Evidence for CombatAi on original data: data/ai.txt parses as CE aiInit reads it; the packets the temple creatures get
/// (Rat 7 and Scorpion 8 from zclrat/zclscorp map_enter_p_proc, checked by --critter-sight-report, and Dumar 143 from
/// actemvil's map_enter_p_proc, checked here) with the numbers that steer them; Cameron's IN, which decides his called shots.
/// </summary>
internal static class CombatAiReport
{
    public static object Create(GameData data)
    {
        var packets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes);
        // actemvil map_enter_p_proc: critter_add_trait(self_obj, TRAIT_OBJECT, OBJECT_TEAM_NUM, 1); critter_add_trait(self_obj, 1, OBJECT_AI_PACKET, 143).
        IntProgram cameron = IntProgram.Read(data.Read("scripts/actemvil.int"));
        IntProcedure enter = cameron.Procedures.Single(p => p.Name == "map_enter_p_proc");
        IntInstruction[] code = cameron.ProcedureInstructions(enter.Index).ToArray();
        bool Trait(int kind, int value) => Enumerable.Range(4, Math.Max(0, code.Length - 4)).Any(i => code[i].Opcode == 0x8102 && code[i - 4].Opcode == 0x80BC
            && code[i - 3].OperandBits == 1 && code[i - 2].OperandBits == kind && code[i - 1].OperandBits == value);
        int expectedBodyOffset = cameron.Source.Sha256 == TempleSpeechProfile.RpuActorProgramHash ? 9802 : 10942;
        if (enter.BodyOffset != expectedBodyOffset || !Trait(6, 1) || !Trait(5, WorldSession.CameronPacket))
            throw new InvalidDataException("actemvil map_enter_p_proc no longer gives Cameron team 1 and AI packet 143.");
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var dumar = DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototypes.Get(0x01000112)));
        object Packet(int number, string name)
        {
            AiPacket p = packets.TryGetValue(number, out AiPacket? found) && found.Name == name ? found : throw new InvalidDataException($"ai.txt packet {number} is not [{name}].");
            return new { p.Name, p.Number, p.MaxDistance, p.MinToHit, p.MinHitPoints, HurtTooMuch = ((DamageFlags)p.HurtTooMuch).ToString(), p.CalledFrequency,
                p.SecondaryFrequency, p.Chance, p.Distance, p.AttackWho, p.RunAwayMode, p.AreaAttackMode, p.BestWeapon, p.ChemUse, p.Disposition };
        }
        var rat = packets[7]; var scorpion = packets[8]; var dumarPacket = packets[143];
        if (rat is not { MinHitPoints: 0, MinToHit: 0, MaxDistance: 15, HurtTooMuch: 0x40, Distance: -1 } || scorpion is not { MinHitPoints: 0, MinToHit: 0, MaxDistance: 15, Distance: -1 }
            || dumarPacket is not { MinHitPoints: 10, MinToHit: 10, MaxDistance: 10, CalledFrequency: 10, Distance: -1 } || dumar.Special.Intelligence != 5)
            throw new InvalidDataException("The temple packets or Cameron's IN changed.");
        // _combatai_msg: every packet's ranges against combatai.msg (a missing number is skipped, as CE logs and goes on).
        var taunts = MessageTextFile.Read(data.Read("text/english/game/combatai.msg"));
        IEnumerable<AiMessageRange> Ranges(AiPacket p) => new[] { p.Run, p.Move, p.Attack, p.Miss }.Concat(p.Hit).Where(r => r.End >= r.Start);
        int[] Ids(AiPacket p) => Ranges(p).SelectMany(r => Enumerable.Range(r.Start, r.End - r.Start + 1)).Distinct().ToArray();
        object Taunts(AiPacket p)
        {
            int[] ids = Ids(p);
            return new { p.Name, p.Chance, p.Color, p.OutlineColor, Run = $"{p.Run.Start}-{p.Run.End}", Attack = $"{p.Attack.Start}-{p.Attack.End}",
                HitTorso = $"{p.Hit[3].Start}-{p.Hit[3].End}", HitGroin = $"{p.Hit[7].Start}-{p.Hit[7].End}",
                Lines = ids.Count(taunts.Entries.ContainsKey), Missing = ids.Count(id => !taunts.Entries.ContainsKey(id)) };
        }
        if (!packets.Values.Any(p => p.Hit.Any(h => h.End >= h.Start)) || Ids(dumarPacket).All(id => !taunts.Entries.ContainsKey(id)))
            throw new InvalidDataException("ai.txt hit ranges or Dumar's combatai.msg lines are missing.");
        return new
        {
            Status = "COMBAT_AI_OK",
            PacketsRead = packets.Count,
            Taunts = new
            {
                Lines = taunts.Entries.Count,
                PacketsThatTalk = packets.Values.Count(p => p.Chance > 0 && Ids(p).Any(taunts.Entries.ContainsKey)),
                Temple = new[] { Taunts(rat), Taunts(scorpion), Taunts(dumarPacket) }
            },
            Temple = new[] { Packet(7, "Rat"), Packet(8, "Scorpion"), Packet(143, "Dumar") },
            Cameron = new { Intelligence = dumar.Special.Intelligence, dumar.MaxHitPoints, YieldBelow = dumar.MaxHitPoints / 2, dumar.MaxActionPoints,
                CalledShotsPossible = dumar.Special.Intelligence >= 5, FleesBeforeYielding = dumarPacket.MinHitPoints > dumar.MaxHitPoints / 2 },
            Critters = CampaignCritters(data, prototypes, packets),
            OriginalReconstruction = "verified"
        };
    }

    /// <summary>
    /// The packet every critter on the campaign maps starts with: the one its map record stores (CE critterDataRead reads
    /// combat.aiPacket from the .map), which must be an ai.txt packet, beside the PRO default.
    /// </summary>
    private static object CampaignCritters(GameData data, PrototypeCatalog prototypes, IReadOnlyDictionary<int, AiPacket> packets)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        // dudeIsAddicted reads these globals by name; each must be in vault13.gam.
        var globalNames = GameGlobalFile.Read(data.Read("data/vault13.gam")).Entries.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (WorldSession.AddictionGlobals.FirstOrDefault(a => !globalNames.Contains(a.Global)) is { Global: { } missingGlobal })
            throw new InvalidDataException($"vault13.gam lacks {missingGlobal}.");
        var art = new CritterArtIndex(System.Text.Encoding.ASCII.GetString(data.Read("art/critters/critters.lst").Bytes).Split((char)10), () => data.FindPaths("art/critters/"));
        return PrologueWorldMap.CampaignMaps.Select(id =>
        {
            MapDocument map;
            // Vanilla's Rat Caves (11) and Grazing (14) .map headers carry another index; the RPU's match their catalog entries.
            try { map = catalog.Load(data, id); }
            catch (InvalidDataException error) when (error.Message.StartsWith("MAP header ID differs", StringComparison.Ordinal))
            { return (object)new { Map = id, Unavailable = error.Message }; }
            var critters = map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Pid >> 24 == 1).ToArray();
            var rows = critters.GroupBy(o => (o.Header.Pid, Instance: o.State.GetValueOrDefault("aiPacket", -1),
                    Proto: CritterPrototypeData.Read(prototypes.Get(o.Header.Pid)).AiPacket))
                .OrderBy(g => g.Key.Pid).Select(g => new { Pid = $"{g.Key.Pid:X8}", Count = g.Count(), g.Key.Instance, g.Key.Proto,
                    Name = packets.TryGetValue(g.Key.Instance, out AiPacket? p) ? p.Name : null }).ToArray();
            if (rows.FirstOrDefault(r => r.Name == null) is { } missing)
                throw new InvalidDataException($"Map {id}: critter {missing.Pid} stores AI packet {missing.Instance}, which ai.txt lacks.");
            // CE _ai_switch_weapons/_ai_search_inven_weap and _ai_check_drugs read the critter's inventory: the weapons it
            // carries (R/L: the hand flag) with whether its art has each primary animation (_ai_can_use_weapon), and the
            // drugs (item subtype 2) it could take.
            string Kind(MapObject item) => prototypes.Get(item.Header.Pid).Subtype switch { 2 => "drug", WeaponPrototypeData.Subtype => "weapon", _ => "" };
            string Weapon(MapObject critter, InventoryEntry e)
            {
                var w = WeaponPrototypeData.Read(prototypes.Get(e.Object.Header.Pid));
                string hand = (e.Object.Header.Flags & WorldSession.InRightHand) != 0 ? "R" : (e.Object.Header.Flags & 0x01000000) != 0 ? "L" : "";
                return $"{e.Object.Header.Pid:X}{hand}x{e.Quantity} {w.PrimaryMode}:{(art.Animates(critter.Header.Fid, w.AnimationCode, w.PrimaryMode) ? "art" : "no-art")}";
            }
            var gear = critters.Where(o => o.Inventory.Any(e => Kind(e.Object) != "")).Select(o =>
            {
                CritterPrototypeData proto = CritterPrototypeData.Read(prototypes.Get(o.Header.Pid));
                AiPacket? q = packets.GetValueOrDefault(o.State.GetValueOrDefault("aiPacket", -1));
                return new { o.Key, Pid = $"{o.Header.Pid:X8}", Art = art.Name(o.Header.Fid), proto.BodyType, BestWeapon = q?.BestWeapon, ChemUse = q?.ChemUse,
                    Desire = q?.ChemPrimaryDesire.Where(d => d >= 0).ToArray(),
                    Punch = art.Animates(o.Header.Fid, 0, WeaponAttackMode.Punch),
                    Weapons = o.Inventory.Where(e => Kind(e.Object) == "weapon").Select(e => Weapon(o, e)).ToArray(),
                    Drugs = o.Inventory.Where(e => Kind(e.Object) == "drug").Select(e => $"{e.Object.Header.Pid:X}x{e.Quantity}").ToArray() };
            }).Where(g => g.Drugs.Length > 0 || g.Weapons.Length > 1 || g.Weapons.Length == 1 && !g.Weapons[0].Contains("Rx")).ToArray();
            if (gear.FirstOrDefault(g => g.Art == null) is { } unnamed) throw new InvalidDataException($"Map {id}: critter {unnamed.Pid} has no critters.lst art name.");
            // _ai_search_environ reads the items lying on the critter's elevation (objectListCreate OBJ_TYPE_ITEM) within PE + 5
            // hexes: weapons, ammunition, drugs and misc items. Here, those on the floor of the MAP and the bipeds near them.
            var floor = map.ObjectLayers.SelectMany(l => l.Objects).Where(o => o.Header.Pid >> 24 == 0 && o.Header.Tile >= 0
                    && (o.Header.Flags & 0x1) == 0 && prototypes.Get(o.Header.Pid).Subtype is 2 or 3 or 4 or 5)
                .Select(o => new { o.Key, Pid = $"{o.Header.Pid:X}", Subtype = prototypes.Get(o.Header.Pid).Subtype, o.Header.Tile, o.Header.Elevation,
                    Bipeds = critters.Count(c => c.Header.Elevation == o.Header.Elevation && CritterPrototypeData.Read(prototypes.Get(c.Header.Pid)).BodyType == 0
                        && FalloutRemake.Geometry.FalloutGrid.Distance(c.Header.Tile, o.Header.Tile) <= CritterPrototypeData.Read(prototypes.Get(c.Header.Pid)).BaseStat(1) + 5) })
                .Where(o => o.Subtype != 5 || o.Bipeds > 0).ToArray();
            return (object)new { Map = id, Critters = critters.Length, Rows = rows, Gear = gear, Floor = floor };
        }).ToArray();
    }
}
