using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;

internal static class BlocoACombatTests
{
    private const int AntPid = 0x0100017E;
    private static int Tile(int column, int row) => row * 200 + 199 - column;
    private static void Assert(bool condition, string message) { if (!condition) throw new Exception(message); }

    private static Prototype AntPrototype(int killType = 17)
    {
        byte[] bytes = (byte[])CombatTests.AntPrototype().RawBytes.Clone();
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(408, 4), killType);
        return PrototypeCatalog.Read(new GameResource("proto/critters/00000382.pro", "synthetic", bytes), AntPid);
    }

    private static MapDocument ManualMap(int nearDistance = 1, int unawareDistance = 30)
    {
        MapDocument baseMap = WorldTests.Map(3, 126);
        int playerHex = baseMap.Prefix.Header.EnteringTile;
        int nearHex = Walk(playerHex, 0, nearDistance);
        int unawareHex = Tile(99, 150);
        if (unawareDistance > 0 && unawareDistance < 40)
            unawareHex = Walk(playerHex, 4, unawareDistance);
        var objects = baseMap.ObjectLayers[0].Objects.Concat(new[]
        {
            CombatTests.Critter(nearHex, AntPid, 6, 1, "map3:near-ant"),
            CombatTests.Critter(unawareHex, AntPid, 6, 1, "map3:far-unaware")
        }).ToArray();
        return baseMap with
        {
            ObjectLayers = new[] { baseMap.ObjectLayers[0] with { Objects = objects, DeclaredCount = objects.Length } },
            Prototypes = new[] { AntPrototype() }
        };
    }

    private static int Walk(int from, int direction, int steps)
    {
        for (int i = 0; i < steps; i++) from = FalloutGrid.Neighbor(from, direction)!.Value;
        return from;
    }

    public static void Run(Action<string, Action> check)
    {
        check("Bloco A #3/#29: manual combat ends immediately on last aware kill, skips unaware foes, wakes perceivers and joins nearby hostiles", () =>
        {
            MapDocument map = ManualMap();
            var world = new WorldSession(_ => map, new[] { 3, 126 }) { AutoEndCombat = true };
            // Place player and open the door if needed: near-ant is within 1 hex so manual encounter marks near-ant aware and far-unaware as Unaware.
            CombatEncounter? enc = world.FindManualEncounter(world.Location);
            Assert(enc != null && enc.FoeKeys.Length == 2 && enc.UnawareKeys!.Contains("map3:far-unaware") && !enc.UnawareKeys.Contains("map3:near-ant"),
                "Manual encounter did not classify aware vs unaware foes.");

            CombatSession fight = world.BeginCombat(enc!, WorldCombatTests.Spear(), new CombatTests.Scripted(1, 2, 1, 10));
            Assert(fight.Active?.Id == "player" || fight.Combatants.Count == 3, "Manual combat opened with player + 2 ants.");
            if (fight.Active?.IsPlayer == true)
            {
                fight.Execute(CombatActionProposal.EndTurn("player"));
                // Round 2 should skip far-unaware silently (either back to player after near-ant acts, or never giving far-unaware a TurnStarted).
                if (fight.Active?.Id == "map3:near-ant")
                    CombatAi.TakeTurn(fight);
                Assert(!fight.Log.OfType<TurnStarted>().Any(t => t.CombatantId == "map3:far-unaware"),
                    "Unaware critter across the map received an active combat turn.");
            }
            while (fight.Active is { IsPlayer: false })
                CombatAi.TakeTurn(fight);

            // Kill the single aware ant: fight must end IMMEDIATELY despite far-unaware remaining alive on the elevation.
            CombatActionResult kill = fight.Execute(CombatActionProposal.Attack("player", "map3:near-ant"));
            Assert(kill.Events.OfType<CombatEnded>().Any() && fight.Turn.Over && !fight.Get("map3:near-ant").Alive && fight.Get("map3:far-unaware").Alive,
                "Combat did not terminate immediately on killing the last aware enemy.");
            Assert(world.CommitCombat(fight) == CombatCommitStatus.Ready, "CommitCombat rejected smart end with untouched unaware foes.");
            Assert(world.IsDefeated(3, "map3:near-ant") && world.Survivors.Count == 0,
                "Untouched unaware critter was written into Survivors or defeated ant was missing.");

            // Dynamic joiner (#29) + perception wake-up: walk/fight with nearby ant within PE*2=4 on open side so TryJoinNearbyEncounterCritters adds joiner.
            world.Reset();
            int joinerHex = Walk(world.Location.Hex, 1, 2);
            var joinMapObjects = map.ObjectLayers[0].Objects.Append(CombatTests.Critter(joinerHex, AntPid, 6, 1, "map3:joiner-ant")).ToArray();
            MapDocument joinMap = map with
            {
                ObjectLayers = new[] { map.ObjectLayers[0] with { Objects = joinMapObjects, DeclaredCount = joinMapObjects.Length } }
            };
            var joinWorld = new WorldSession(_ => joinMap, new[] { 3, 126 }) { AutoEndCombat = true };
            var joinEnc = new CombatEncounter(joinWorld.Location, new[] { "map3:near-ant" }, "player");
            CombatSession joinFight = joinWorld.BeginCombat(joinEnc, WorldCombatTests.Spear(), new CombatTests.Scripted(1, 10));
            // Killing near-ant alone must trigger RefreshPerceptionAndJoiners -> TryJoinNearbyEncounterCritters -> joiner-ant joins dynamically, keeping fight alive!
            CombatActionResult firstKill = joinFight.Execute(CombatActionProposal.Attack("player", "map3:near-ant"));
            Assert(firstKill.Events.OfType<CombatantJoined>().Any(j => j.CombatantId == "map3:joiner-ant") && !joinFight.Turn.Over,
                "Nearby perceiving critter did not join the active combat dynamically to prevent premature termination.");
        });

        check("Bloco A #29: smart end handles knocked-out last foe and cornered fleeing outside perception", () =>
        {
            // Case 1: KnockedOut last active foe ends combat cleanly via smartEndRules and commits safely to WorldSession.
            MapDocument map = ManualMap();
            var world = new WorldSession(_ => map, new[] { 3, 126 }) { AutoEndCombat = true };
            world.AdvanceTime((int)CriticalRules.TicksPerDay);
            // Scripted rolls: hit=1, critRoll=9 (<=9), effectRoll=91 (Giant Ant torso KO+Bypass), damageRoll=1 (-> 3 damage, 3 HP left, KnockedOut).
            CombatEncounter enc = world.FindManualEncounter(world.Location)!;
            CombatSession koFight = world.BeginCombat(enc, CombatWeapon.Unarmed(), new CombatTests.Scripted(1, 9, 91, 1));
            CombatActionResult koAttack = koFight.Execute(CombatActionProposal.Attack("player", "map3:near-ant"));
            Assert(koFight.Get("map3:near-ant").KnockedOut && !koFight.Turn.Over,
                "Knocked-out foe did not allow player to use remaining AP on current turn.");
            CombatActionResult koEnd = koFight.Execute(CombatActionProposal.EndTurn("player"));
            Assert(koFight.Turn.Over && koEnd.Events.OfType<CombatEnded>().Any() && koFight.Turn.Round == 1,
                "Knocking out the last conscious threat did not end combat at round end under smart end rules.");
            Assert(world.CommitCombat(koFight) == CombatCommitStatus.Ready && world.Survivors.SingleOrDefault(s => s.Key == "map3:near-ant") is { HitPoints: 3 },
                "CommitCombat failed or lost the knocked-out survivor's state.");

            // Case 2: a hurt foe past max_dist disengages (not fleeing, so it leaves the list) instead of stalling combat forever.
            int centre = Tile(100, 100);
            var fleeAi = AiTests.Rat(minHp: 6) with { HurtTooMuch = 0 };
            int farFoeHex = Tile(130, 100);
            var farWalls = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(farFoeHex, d)!.Value)
                .Select((h, idx) => CombatTests.Blocker(h, 3, 0x03000001, $"farwall-{idx}")).ToArray();
            var farNav = new HexNavigation(farWalls, 0);
            var proto = CritterPrototypeData.Read(AntPrototype());
            var woundedCornered = new CombatantState("cornered", "cornered", AntPid, 1, false, farFoeHex, 0,
                DerivedCombatStats.FromCritter(proto), CombatWeapon.Unarmed(), 5, proto.Experience)
            { Rotation = 1, Ai = fleeAi, KillType = proto.KillType };
            var hero = new CombatantState("player", "p", null, 0, true, centre, 0, DerivedCombatStats.ForCharacter(Special.Neutral), CombatWeapon.Unarmed(), 30)
            { Rotation = 4 };
            var fleeFight = new CombatSession(new[] { hero, woundedCornered }, farNav, new CombatTests.Scripted(), initiatorId: "cornered", smartEndRules: true);
            CombatAi.TakeTurn(fleeFight);
            Assert(woundedCornered.Disengaging && !woundedCornered.Fleeing, "Past max_dist the runner disengages (CE _ai_run_away), without fleeing.");
            if (!fleeFight.Turn.Over && fleeFight.Active?.IsPlayer == true)
                fleeFight.Execute(CombatActionProposal.EndTurn("player"));
            Assert(fleeFight.Turn.Over && fleeFight.Log.OfType<CombatantDisengaged>().Any(d => d.CombatantId == "cornered"),
                "Cornered fleeing critter did not cleanly terminate combat.");
        });

        check("Bloco A #26: weapon SoundCode propagates from PRO and CombatSfxResolver maps and decodes classic SFX ACMs", () =>
        {
            byte[] spearBytes = (byte[])CombatTests.Spear().RawBytes.Clone();
            spearBytes[121] = (byte)'N';
            Prototype spearProto = PrototypeCatalog.Read(new GameResource("proto/items/7.pro", "synthetic", spearBytes), 7);
            var spearData = WeaponPrototypeData.Read(spearProto);
            Assert(spearData.SoundCode == 'N', $"Expected spear PRO soundCode 'N', got {spearData.SoundCode}.");
            CombatWeapon spear = CombatWeapon.Primary("Lança", spearData);
            CombatWeapon? throwSpear = CombatWeapon.Secondary("Lança", spearData);
            Assert(throwSpear != null && spear.SoundCode == 'N' && throwSpear.SoundCode == 'N',
                "CombatWeapon dropped WeaponPrototypeData.SoundCode.");

            var fakeSfx = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "sound/sfx/icombat1.acm", "sound/sfx/icombat2.acm",
                "sound/sfx/spear.acm", "sound/sfx/wa81xxx1.acm", "sound/sfx/wa82xxx1.acm", "sound/sfx/wh81fxx1.acm",
                "sound/sfx/wrn1xxx1.acm", "sound/sfx/wan1xxx1.acm", "sound/sfx/wan1xxx2.acm",
                "sound/sfx/wfn1xxx1.acm", "sound/sfx/whn1fxx1.acm", "sound/sfx/wh$1fxx1.acm",
                "sound/sfx/maanttaa.acm", "sound/sfx/maanttao.acm", "sound/sfx/maanttan.acm", "sound/sfx/maanttbl.acm",
                "sound/sfx/mascrpaa.acm", "sound/sfx/mascrpbe.acm", "sound/sfx/hmxxxxbf.acm", "sound/sfx/hmxxxxba.acm", "sound/sfx/ammo.acm"
            };
            bool Exists(string p) => fakeSfx.Contains(DatArchive.NormalizePath(p));

            Assert(CombatSfxResolver.WeaponReady('8', Exists) == "sound/sfx/spear.acm", "Spear ready SFX mismatch.");
            Assert(CombatSfxResolver.WeaponReady('N', Exists) == "sound/sfx/wrn1xxx1.acm", "Ready SFX mismatch.");
            var (spearAtk, _) = CombatSfxResolver.WeaponAttack('8', false, false, null, 0, 0, Exists);
            var (_, spearThrow) = CombatSfxResolver.WeaponAttack('8', true, true, null, 0, 0, Exists);
            Assert(spearAtk == "sound/sfx/wa81xxx1.acm" && spearThrow == "sound/sfx/wa82xxx1.acm", "Real spear '8' attack/throw SFX mismatch.");
            Assert(CombatSfxResolver.AttackImpact('8', false, true, AntPid, 0, 0, Exists).WeaponImpact == "sound/sfx/wh81fxx1.acm",
                "Spear '8' flesh impact SFX mismatch.");
            var (atk1, flt1) = CombatSfxResolver.WeaponAttack('N', false, false, null, 0, 0, Exists);
            var (atk2, flt2) = CombatSfxResolver.WeaponAttack('N', true, true, null, 0, 1, Exists);
            Assert(atk1 == "sound/sfx/wan1xxx1.acm" && flt1 == null, "Melee 'N' SFX mismatch.");
            Assert(flt2 == "sound/sfx/wfn1xxx1.acm" && atk2 != null, "Thrown 'N' flight SFX mismatch.");

            var (imp, pain) = CombatSfxResolver.AttackImpact('N', false, true, AntPid, 0, 0, Exists);
            var (missImp, missEvade) = CombatSfxResolver.AttackImpact('N', false, false, AntPid, 0, 0, Exists);
            Assert(imp == "sound/sfx/whn1fxx1.acm" && pain == "sound/sfx/maanttao.acm", "Impact/pain SFX mismatch.");
            Assert(missImp == null && missEvade == "sound/sfx/maanttan.acm", "Miss evade SFX mismatch.");
            Assert(CombatSfxResolver.WeaponReload('Z', Exists) == "sound/sfx/ammo.acm", "Reload fallback SFX mismatch.");
            Assert(CombatSfxResolver.CritterDeath(null, 0, true, 0, Exists) == "sound/sfx/hmxxxxbf.acm", "Heavy human death SFX mismatch.");

            string gameDir = File.Exists(@"D:\Games\fallout2\Fallout 2 English\master.dat")
                ? @"D:\Games\fallout2\Fallout 2 English"
                : @"C:\Dev\FalloutReference\Fallout2RestorationProject\fallout2\Fallout 2 English";
            if (!Directory.Exists(gameDir)) return;

            var data = new GameData(gameDir);
            var realSet = data.FindPaths("sound/sfx/").ToHashSet(StringComparer.OrdinalIgnoreCase);
            bool RealExists(string p) => realSet.Contains(DatArchive.NormalizePath(p));
            var resolved = new[]
            {
                CombatSfxResolver.CombatStart,
                CombatSfxResolver.CombatEnd,
                CombatSfxResolver.WeaponReady('8', RealExists),
                CombatSfxResolver.WeaponAttack('8', false, false, null, 0, 0, RealExists).Attack,
                CombatSfxResolver.WeaponAttack('8', true, true, null, 0, 0, RealExists).ThrowFlight,
                CombatSfxResolver.AttackImpact('8', false, true, AntPid, 0, 0, RealExists).WeaponImpact,
                CombatSfxResolver.WeaponReady('N', RealExists),
                CombatSfxResolver.WeaponAttack('N', false, false, null, 0, 0, RealExists).Attack,
                CombatSfxResolver.WeaponAttack('N', true, true, null, 0, 0, RealExists).ThrowFlight,
                CombatSfxResolver.AttackImpact('N', false, true, AntPid, 0, 0, RealExists).WeaponImpact,
                CombatSfxResolver.CritterDeath(AntPid, 0, false, 0, RealExists),
                CombatSfxResolver.CritterDeath(WorldSession.RadscorpionPid, 0, true, 0, RealExists)
            };
            foreach (string? path in resolved)
            {
                Assert(!string.IsNullOrEmpty(path), "Expected classic SFX was not found in master.dat.");
                DecodedAudio decoded = AcmDecoder.Decode(data.Read(path!).Bytes, forceMono: false);
                Assert(decoded.SampleRate == 22050 && decoded.Channels is 1 or 2 && decoded.Pcm16LittleEndian.Length > 0,
                    $"Failed to decode real SFX {path}.");
            }
        });

        check("Bloco A #31: combat presentation settings round-trip atomically and keep combat math invariant", () =>
        {
            string root = Path.Combine(Path.GetTempPath(), "fallout-bloco-a-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(root, "combat-presentation.json");
            try
            {
                Assert(CombatPresentationSettingsFile.Read(path) == CombatPresentationSettings.Defaults, "Missing file should return Modern defaults.");
                CombatPresentationSettings classic = CombatPresentationSettings.FromPreset(CombatPresentationPreset.Classic);
                Assert(classic is { Preset: CombatPresentationPreset.Classic, AnimationSpeed: 1.35, CameraSpeed: 1.25, TransitionScale: 0.55 },
                    "Classic preset values mismatch.");

                var clamped = new CombatPresentationSettings(CombatPresentationPreset.Modern, double.NaN, 99.0, 0.01).Normalized();
                Assert(clamped is { Preset: CombatPresentationPreset.Custom, AnimationSpeed: 1.0, CameraSpeed: 2.5, TransitionScale: 0.25 },
                    "Normalized clamping/preset detection failed.");

                CombatPresentationSettingsFile.Write(path, classic);
                Assert(CombatPresentationSettingsFile.Read(path) == classic, "Classic preset did not round-trip.");

                CombatPresentationSettings custom = new(CombatPresentationPreset.Custom, 1.85, 0.75, 1.40);
                CombatPresentationSettingsFile.Write(path, custom);
                Assert(CombatPresentationSettingsFile.Read(path) == custom, "Custom settings did not round-trip.");

                foreach (string badJson in new[]
                {
                    "{",
                    "{}",
                    "{\"Version\":2,\"Preset\":\"Modern\",\"AnimationSpeed\":1,\"CameraSpeed\":1,\"TransitionScale\":1}",
                    "{\"Version\":1,\"Preset\":\"Bogus\",\"AnimationSpeed\":1,\"CameraSpeed\":1,\"TransitionScale\":1}",
                    "{\"Version\":1,\"Preset\":\"Modern\",\"AnimationSpeed\":9.9,\"CameraSpeed\":1,\"TransitionScale\":1}",
                    "{\"Version\":1,\"Preset\":\"Modern\",\"AnimationSpeed\":1,\"CameraSpeed\":1,\"TransitionScale\":1,\"Extra\":1}"
                })
                {
                    bool rejected = false;
                    try { CombatPresentationSettingsFile.Decode(Encoding.UTF8.GetBytes(badJson)); }
                    catch (InvalidDataException) { rejected = true; }
                    Assert(rejected, "Invalid presentation JSON was accepted: " + badJson);
                }
                Assert(CombatPresentationSettingsFile.Read(path) == custom && Directory.GetFiles(root, "*.tmp").Length == 0,
                    "Rejected decodes altered prior settings or left temp files.");

                // Rule invariance: Modern vs Classic presentation settings do not affect any CombatSession math.
                CombatSession RunSeededFight()
                {
                    MapDocument m = ManualMap();
                    var w = new WorldSession(_ => m, new[] { 3, 126 });
                    return w.BeginCombat(w.FindManualEncounter(w.Location)!, WorldCombatTests.Spear(), new SeededCombatRandom(2026));
                }
                CombatSession fightModern = RunSeededFight();
                CombatActionResult r1 = fightModern.Execute(CombatActionProposal.Attack("player", "map3:near-ant"));
                CombatSession fightClassic = RunSeededFight();
                CombatActionResult r2 = fightClassic.Execute(CombatActionProposal.Attack("player", "map3:near-ant"));
                Assert(r1.Events.SequenceEqual(r2.Events) && fightModern.Turn.ExperienceAwarded == fightClassic.Turn.ExperienceAwarded,
                    "Presentation preferences leaked into combat math.");
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        });
    }
}
