using System.Text.Json;
using FalloutRemake.Import;

try
{
    if (args.Length == 1 && args[0] == "--self-test")
    {
        try { return SelfTests.Run(); }
        catch (Exception error) { Console.Error.WriteLine($"Synthetic tests failed: {error}"); return 1; }
    }
    if (args.Length == 2 && args[0] == "--fo4-burst-report")
    {
        // The FO4 grenade bursts as exported (Assets/Effects/Fo4Explosions/fo4_explosion_fx.json): per system, the
        // particles the sequence emits against the NIF's max particles, and the emission window.
        var library = FalloutRemake.Geometry.Fo4BurstLibrary.Parse(File.ReadAllText(args[1]));
        foreach (var (name, burst) in library.Effects)
        {
            Console.WriteLine($"{name}: sequence {burst.Duration:0.###} s");
            foreach (var system in burst.Systems)
            {
                var spawns = system.Spawns(burst, seed: 1);
                string window = spawns.Count > 0 ? $"{spawns[0].Time:0.000}-{spawns[^1].Time:0.000} s" : "none";
                double end = spawns.Count > 0 ? spawns.Max(p => p.Time + p.Life) : 0;
                Console.WriteLine($"  {system.Particles.Name,-20} {system.Particles.Shape,-8} {spawns.Count,4} / max {system.Particles.MaxParticles,4}  window {window,-15} gone by {end:0.00} s  drag until {system.DragUntil:0.###}");
            }
            if (burst.Light is { } light)
                Console.WriteLine($"  light: dimmer {light.DimmerAt(0):0.##} → peak {Enumerable.Range(0, 400).Max(i => light.DimmerAt(i / 100.0)):0.##}, radius {light.RadiusAt(0):0} → {light.RadiusAt(2):0}, visible to {Enumerable.Range(0, 700).LastOrDefault(i => burst.Visible(light.Node, i / 100.0)) / 100.0:0.00} s");
        }
        return 0;
    }
    if (args.Length < 2 || args[0] != "--data-dir")
    {
        Console.Error.WriteLine("Usage: TempleInspector --self-test | --data-dir <language-folder> [--map maps/arcaves.map] [--export-local] [--navigation] | --data-dir <language-folder> --script scripts/<name>.int [--instructions] | --data-dir <language-folder> <report>");
        Console.Error.WriteLine("Reports: --profile-report, --door-adapter-test, --item-transfer-report, --temple-chest-report, --temple-dialogue-report, --temple-state-report, --arroyo-entry-report, --arroyo-elder-report, --temple-aftermath-report, --temple-npc-departure-report, --item-origin-route-report, --item-art-report, --temple-collection-report, --temple-barrier-report, --explosive-profile-report, --item-use-checkpoint-report, --barrier-effect-report, --barrier-commit-report, --combat-report, --critical-report, --combat-ai-report, --critter-sight-report, --temple-run-report, --drug-report, --temple-trap-report");
        return 2;
    }
    if (args.Length >= 3 && args[2] == "--acm-report") return AcmReport.Run(args[1], args.Length >= 4 ? args[3] : null);
    if (args.Length >= 3 && args[2] == "--render-map") return FalloutRemake.TempleInspector.OriginalMapRenderer.Run(args[1], args.Skip(3).ToArray());
    if (args.Length >= 3 && args[2] == "--profile-report")
    {
        var profile = DataProfile.AutoDetect;
        if (args.Length >= 5 && args[3] == "--profile")
        {
            profile = Enum.Parse<DataProfile>(args[4], true);
        }
        var profileData = new GameData(args[1], profile);
        string TrySource(string path)
        {
            try { return profileData.Read(path).Source; }
            catch { return "NOT_FOUND"; }
        }
        var profileReport = new
        {
            Root = profileData.Root,
            RequestedProfile = profileData.RequestedProfile.ToString(),
            ResolvedProfile = profileData.ResolvedProfile.ToString(),
            ActiveMods = profileData.ActiveMods,
            SourcePriority = profileData.SourcePriority,
            KeyResources = new Dictionary<string, string>
            {
                ["maps/arcaves.map"] = TrySource("maps/arcaves.map"),
                ["maps/arvillag.map"] = TrySource("maps/arvillag.map"),
                ["maps/abbey.map"] = TrySource("maps/abbey.map"),
                ["scripts/gl_ammomod.int"] = TrySource("scripts/gl_ammomod.int"),
                ["art/heads/casdybf1.frm"] = TrySource("art/heads/casdybf1.frm"),
                ["sound/speech/casdy/cas0103.acm"] = TrySource("sound/speech/casdy/cas0103.acm"),
                ["proto/critters/00000488.pro"] = TrySource("proto/critters/00000488.pro"),
                ["proto/items/00000554.pro"] = TrySource("proto/items/00000554.pro")
            }
        };
        Console.WriteLine(JsonSerializer.Serialize(profileReport, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--door-adapter-test")
    {
        var adapterData = new GameData(args[1]);
        MapDocument adapterMap = MapDocument.Read(adapterData.Read("maps/arcaves.map"), adapterData.Read);
        Console.WriteLine(JsonSerializer.Serialize(TempleAdapterScenario.Run(adapterMap), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--item-transfer-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ItemTransferReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-state-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(TempleStateReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--arroyo-entry-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ArroyoEntryAudit.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--arroyo-elder-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ArroyoElderAudit.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--arroyo-audit-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.TempleInspector.ArroyoAuditReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--prologue-script-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.TempleInspector.ArroyoPrologueScriptAudit.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--klamath-talk-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(KlamathTalkReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--klamath-travel-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(KlamathTravelReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--klamath-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.TempleInspector.KlamathAudit.Create(new GameData(args[1])),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--klamath-3d-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.TempleInspector.Klamath3dAudit.Create(new GameData(args[1])),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return 0;
    }
    if (args.Length >= 3 && args[2] == "--prologue-dialogue-report")
    {
        int[]? path = args.Length >= 5 ? args[4].Split(',').Select(int.Parse).ToArray() : null;
        int seed = args.Length >= 6 ? int.Parse(args[5]) : 7;
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.TempleInspector.PrologueDialogueReport.Create(new GameData(args[1]), args.Length >= 4 ? args[3] : null, path, seed),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--arroyo-hostility-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ArroyoHostilityReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--party-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(PartyReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--spore-plant-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.TempleInspector.SporePlantAudit.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--prologue-travel-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.TempleInspector.PrologueTravelReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--nature-source-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(NatureSourceReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-aftermath-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(TempleSpeechAftermathReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-npc-departure-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(TempleNpcDepartureReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-dialogue-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(TempleDialogueReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-chest-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(TempleChestReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--item-origin-route-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ItemOriginRouteReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--item-art-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(InventoryArtReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-collection-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(TempleCollectionReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-barrier-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(TempleBarrierReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-run-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(TempleRunAudit.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--temple-trap-report")
    {
        var trapData = new GameData(args[1]);
        var trapMap = MapDocument.Read(trapData.Read("maps/arcaves.map"), trapData.Read);
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.Runtime.TempleTrapProfile.Create(trapMap, trapData.Read).Traps, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--architecture-clearance-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ArchitectureClearanceReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 4 && args[2] == "--msg")
    {
        var messages = MessageTextFile.Read(new GameData(args[1]).Read(args[3]));
        foreach (var row in messages.Entries.Values.OrderBy(r => r.Id)) Console.WriteLine($"{row.Id}: {row.Text}");
        return 0;
    }
    if (args.Length == 3 && args[2] == "--vats-names-report")
    {
        // VATS 3D: every critters.lst alias's eight combat.msg hit-location names, as the VATS view shows them.
        var vatsData = new GameData(args[1]);
        var combatMsg = MessageTextFile.Read(vatsData.Read("text/english/game/combat.msg"));
        string[] critterLines = System.Text.Encoding.Latin1.GetString(vatsData.Read("art/critters/critters.lst").Bytes).Replace("\r", "").Split('\n');
        int untranslated = 0;
        foreach (var group in Enumerable.Range(0, critterLines.Length).Select(i => (Index: i, Alias: FalloutRemake.Geometry.VatsAnatomy.CritterAlias(critterLines, i)))
                     .Where(e => e.Alias != null).GroupBy(e => e.Alias!.Value).OrderBy(g => g.Key))
        {
            string? Row(int id) => combatMsg.Entries.TryGetValue(id, out var row) ? row.Text : null;
            if (Row(FalloutRemake.Geometry.VatsAnatomy.MessageId(group.Key, FalloutRemake.Runtime.Combat.HitLocation.Head)) == null) continue;
            var names = FalloutRemake.Geometry.VatsAnatomy.Locations.Select(l =>
            {
                string english = Row(FalloutRemake.Geometry.VatsAnatomy.MessageId(group.Key, l)) ?? "";
                if (FalloutRemake.Geometry.VatsAnatomy.Translate(english) == null) untranslated++;
                return $"{l}={FalloutRemake.Geometry.VatsAnatomy.LocationName(l, Row, group.Key)}";
            }).ToArray();
            string arts = string.Join(" ", group.Take(6).Select(e => critterLines[e.Index].Split(',')[0].Trim()));
            Console.WriteLine($"alias {group.Key} ({FalloutRemake.Geometry.VatsAnatomy.PlanFor(group.Key)}; {arts}{(group.Count() > 6 ? " …" : "")}): {string.Join(", ", names)}");
        }
        Console.WriteLine($"untranslated {untranslated}");
        return untranslated == 0 ? 0 : 1;
    }
    if (args.Length == 3 && args[2] == "--elder-dialogue-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(FalloutRemake.TempleInspector.ElderDialogueReport.Create(new GameData(args[1])),
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
        return 0;
    }
    if (args.Length == 4 && args[2] == "--map-locals")
    {
        // Each active script's slice of the MAP's local-variable pool (CE scriptGetLocalVar reads offset + index, unchecked).
        var localData = new GameData(args[1]); var localMap = MapDocument.Read(localData.Read(args[3]), localData.Read);
        Console.WriteLine($"pool {localMap.Prefix.LocalVariables.Length}");
        foreach (var s in localMap.ActiveScripts.OrderBy(s => s.LocalVariablesOffset))
            Console.WriteLine($"sid 0x{s.Sid:X8} index {s.ScriptIndex & 0xFFFFFF} {localMap.ScriptBindings.FirstOrDefault(b => b.Sid == s.Sid)?.Program.Path} offset {s.LocalVariablesOffset} count {s.LocalVariablesCount}");
        return 0;
    }
    if (args.Length == 5 && args[2] == "--find-pid")
    {
        // Every object of the MAP with this PID (hex), or the object at "@offset", on the ground or inside an inventory,
        // with its owner chain and its own inventory.
        var pidData = new GameData(args[1]); var pidMap = MapDocument.Read(pidData.Read(args[3]), pidData.Read);
        bool byOffset = args[4].StartsWith('@'); int wanted = byOffset ? int.Parse(args[4][1..]) : Convert.ToInt32(args[4], 16);
        void Walk(MapObject o, string path)
        {
            if (byOffset ? o.Offset == wanted : o.Header.Pid == wanted)
            {
                Console.WriteLine($"{path} -> offset {o.Offset} hex {o.Header.Tile} elev {o.Header.Elevation} pid 0x{o.Header.Pid:X8} sid {o.Header.Sid} flags 0x{o.Header.Flags:X8}");
                foreach (InventoryEntry entry in o.Inventory)
                    Console.WriteLine($"    x{entry.Quantity} offset {entry.Object.Offset} pid 0x{entry.Object.Header.Pid:X8} sid {entry.Object.Header.Sid} flags 0x{entry.Object.Header.Flags:X8}");
            }
            foreach (InventoryEntry entry in o.Inventory) Walk(entry.Object, $"{path} / offset {o.Offset} pid 0x{o.Header.Pid:X8}");
        }
        foreach (MapObject o in pidMap.ObjectLayers.SelectMany(l => l.Objects)) Walk(o, "map");
        return 0;
    }
    if (args.Length == 4 && args[2] == "--text")
    {
        Console.Write(System.Text.Encoding.Latin1.GetString(new GameData(args[1]).Read(args[3]).Bytes));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--premade-report")
    {
        var game = new GameData(args[1]);
        var paths = game.FindPaths("premade/");
        MessageTextFile traits = MessageTextFile.Read(game.Read("text/english/game/trait.msg")), skills = MessageTextFile.Read(game.Read("text/english/game/skill.msg"));
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            Paths = paths.Select(p => new { Path = p, Size = game.Read(p).Bytes.Length, Head = Convert.ToHexString(game.Read(p).Bytes.Take(48).ToArray()) }),
            Characters = paths.Where(p => p.EndsWith(".gcd", StringComparison.OrdinalIgnoreCase)).Select(p => { var c = CharacterFile.Read(game.Read(p)); return new
                { Path = p, c.Name, Base = c.BaseStats, Bonus = c.BonusStats, c.SkillPoints, c.TaggedSkills, c.Traits, c.CharacterPoints, c.Flags, c.BodyType, c.Experience, c.KillType, c.Source }; }),
            Sheets = paths.Where(p => p.EndsWith(".gcd", StringComparison.OrdinalIgnoreCase)).Select(p => CharacterFile.Read(game.Read(p))).Where(c => c.CharacterPoints == 0).Select(c =>
            {
                var sheet = FalloutRemake.Runtime.PlayerCharacter.FromPremade(c); var e = sheet.Effective; int[] b = c.BaseStats;
                // Values the character editor stored (base, before trait stat modifiers) against the same CE formulas.
                var derived = new (string Name, int Index, int Mine)[] { ("HP", 7, sheet.BaseMaxHitPoints), ("AP", 8, 5 + e.Agility / 2), ("AC", 9, e.Agility),
                    ("MD", 11, Math.Max(e.Strength - 5, 1)), ("Carry", 12, 25 + 25 * e.Strength), ("Sequence", 13, 2 * e.Perception),
                    ("Healing", 14, Math.Max(e.Endurance / 3, 1)), ("Critical", 15, e.Luck), ("RadRes", 31, 2 * e.Endurance), ("PoisonRes", 32, 5 * e.Endurance) };
                return new { c.Name, Premade = sheet.Premade, Effective = e.ToArray(), Traits = sheet.Traits.Select(t => traits.Entries.GetValueOrDefault(100 + (int)t)?.Text),
                    Tags = sheet.TaggedSkills.Select(t => skills.Entries.GetValueOrDefault(100 + t)?.Text), sheet.Age, sheet.Gender,
                    Mismatches = derived.Where(d => b[d.Index] != d.Mine).Select(d => $"{d.Name}: GCD {b[d.Index]} vs {d.Mine}").ToArray(),
                    Final = new { HP = sheet.BaseMaxHitPoints, sheet.MaxActionPoints, sheet.ArmorClass, sheet.MeleeDamage, sheet.CarryWeight, sheet.Sequence, sheet.CriticalChance, sheet.HealingRate },
                    Skills = Enumerable.Range(0, 18).Select(i => $"{skills.Entries.GetValueOrDefault(100 + i)?.Text}{(sheet.IsTagged(i) ? "*" : "")} {sheet.Skill(i)}%").ToArray() };
            }),
            TraitNames = Enumerable.Range(0, 16).Select(i => $"{i}: {traits.Entries.GetValueOrDefault(100 + i)?.Text}"),
            Bios = paths.Where(p => p.EndsWith(".bio", StringComparison.OrdinalIgnoreCase)).Select(p => new { Path = p, Text = System.Text.Encoding.Latin1.GetString(game.Read(p).Bytes) })
        }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--rest-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(RestReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--firearm-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(FirearmReport.Create(new GameData(args[1]), args[1]), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--medical-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(MedicalReport.Create(new GameData(args[1]), args[1]), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--perk-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(PerkReport.Create(new GameData(args[1]), args[1]), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--strength-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(StrengthReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--armor-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ArmorReport.Create(new GameData(args[1]), args[1]), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--drug-report")
    {
        var drugs = new PrototypeCatalog(new ResourceCatalog(new GameData(args[1]).Read));
        Console.WriteLine(JsonSerializer.Serialize(new[] { 273, 49 }.Select(pid => DrugPrototypeData.Read(drugs.Get(pid))).Select(d => new
        { d.Pid, d.Stats, d.Immediate, d.FirstDelayMinutes, d.First, d.SecondDelayMinutes, d.Second, d.AddictionChance, d.WithdrawalEffect, d.WithdrawalOnset, d.Source }),
            new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--walk-timing-report")
    {
        var walkData = new GameData(args[1]);
        Console.WriteLine(JsonSerializer.Serialize(new[] { WalkTiming.ForGender(walkData, 0), WalkTiming.ForGender(walkData, 1) }, new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--duel-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(DuelReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--klamath-brahmin-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(KlamathBrahminReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--klamath-explosives-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(KlamathExplosivesReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--klamath-followers-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(KlamathFollowersReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--arroyo-village-talk-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ArroyoVillageTalkReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--klamath-townsfolk-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(KlamathTownsfolkReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--combat-ai-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(CombatAiReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--critical-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(CriticalReport.Create(new GameData(args[1]), args[1]), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--critter-sight-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(CritterSightReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--combat-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(CombatReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--explosive-profile-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ExplosiveProfileReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--item-use-checkpoint-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(ItemUseCheckpointReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--barrier-effect-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(BarrierEffectReport.Create(new GameData(args[1])), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length == 3 && args[2] == "--barrier-commit-report")
    {
        Console.WriteLine(JsonSerializer.Serialize(BarrierEffectReport.Create(new GameData(args[1]), true), new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
    if (args.Length >= 3 && args[2] == "--script")
    {
        if (args.Length is not (4 or 5) || args.Length == 5 && args[4] != "--instructions")
            throw new ArgumentException("Expected --script scripts/<name>.int [--instructions].");
        Console.WriteLine(JsonSerializer.Serialize(ScriptReport.Create(new GameData(args[1]), args[3], args.Length == 5),
            new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }

    bool export = false, navigation = false;
    string mapPath = "maps/arcaves.map";
    DataProfile mapProfile = DataProfile.Vanilla;
    for (int i = 2; i < args.Length; i++)
    {
        if (args[i] == "--export-local" && !export) export = true;
        else if (args[i] == "--navigation") navigation = true;
        else if (args[i] == "--profile" && i + 1 < args.Length) mapProfile = Enum.Parse<DataProfile>(args[++i], true);
        else if (args[i] == "--map" && i + 1 < args.Length) mapPath = args[++i];
        else throw new ArgumentException($"Unknown/incomplete argument: {args[i]}");
    }
    mapPath = DatArchive.NormalizePath(mapPath);
    if (!mapPath.StartsWith("maps/") || !mapPath.EndsWith(".map")) throw new ArgumentException("Expected maps/<name>.map.");
    if (export && !File.Exists("project.godot")) throw new ArgumentException("Run --export-local from the project root.");
    var data = new GameData(args[1], mapProfile);
    MapDocument map = MapDocument.Read(data.Read(mapPath), data.Read);
    MapLayoutWriter.Verify(map);
    MapObject[] objects = map.AllObjects.ToArray();
    string? exportedFile = null;
    if (export)
    {
        Directory.CreateDirectory(".local");
        exportedFile = Path.GetFullPath(".local/" + Path.GetFileNameWithoutExtension(mapPath) + ".v2.json");
        File.WriteAllText(exportedFile + ".tmp", MapExport.ToJson(map));
        File.Move(exportedFile + ".tmp", exportedFile, true);
    }
    var report = new
    {
        SchemaVersion = 2,
        Status = "MAP structural parse complete; byte-for-byte reconstruction verified; no script execution",
        Profile = "standard CE source order; custom CFG and Sfall mods unsupported",
        map.Source, data.SourcePriority,
        Header = map.Prefix.Header,
        Layers = map.Prefix.Layers.Select(l => new { l.Elevation, Squares = l.Tiles.Length,
            UniqueFloorIds = l.Tiles.Select(t => t.FloorId).Distinct().Count() }),
        Scripts = map.ScriptGroups.Select(g => new { g.Type, g.DeclaredCount, Blocks = g.Blocks.Length }),
        map.ObjectsOffset, map.DeclaredRootObjects,
        TotalObjectRecords = objects.Length,
        InventoryObjectRecords = objects.Length - map.DeclaredRootObjects,
        ObjectsByType = objects.GroupBy(o => o.Header.Pid >> 24).OrderBy(g => g.Key).Select(g => new { Type = g.Key, Count = g.Count() }),
        Elevations = map.ObjectLayers.Select(l => new { l.Elevation, l.DeclaredCount }),
        UniquePids = map.Prototypes.Length,
        UniqueFids = objects.Select(o => o.Header.Fid).Distinct().Count(),
        DoorRecords = objects.Where(o => (o.Header.Pid >> 24) == 2 && o.Subtype == 0).Select(o => new { o.Offset, o.Header, o.State }),
        ExitGrids = objects.Where(o => o.Header.Pid >= 0x05000010 && o.Header.Pid <= 0x05000017).Select(o => new { o.Offset, o.Header, o.State }),
        map.MapProgram, map.ScriptBindings, map.Dependencies, map.Diagnostics, map.ConsumedBytes,
        RemainingMapBytes = map.Source.Size - map.ConsumedBytes,
        ExportedFile = exportedFile,
        Navigation = navigation ? NavigationReport.Create(map) : null
    };
    Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    return 0;
}
catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or KeyNotFoundException)
{
    Console.Error.WriteLine($"Inspection failed: {error.Message}");
    return 1;
}
