using FalloutRemake.Import;
using FalloutRemake.Runtime;
using static ScriptDialogueTests;

/// <summary>KLA-001 slice 4: the opcodes the Klamath conversations need, run through a WorldSession talk on a synthetic MAP.</summary>
internal static class KlamathTalkTests
{
    private const int Node999 = 1;

    private static (WorldSession World, Func<int, MapDocument> Load, ScriptDialogueProfile Profile) Fixture(Action<Asm> talk)
    {
        var a = new Asm();
        talk(a.Proc("talk_p_proc"));
        a.End();
        a.Proc("Node999").End();
        var program = a.Build(0);
        var plain = Village(program);
        // A critter PRO for the speaker: NPC stats and skills (Slim's Barter roll) read it.
        var village = plain with { Prototypes = plain.Prototypes.Append(CombatTests.AntPrototype(pid: 0x01000003)).ToArray() };
        var profile = new ScriptDialogueProfile(new Dictionary<string, IntProgram> { [ScriptDialogueTests.Path] = program },
            new Dictionary<int, int> { [KlamathMerchants.LoadMapIndexGlobal] = 0 }, list => list == List ? ScriptDialogueTests.Path : null,
            _ => MessageTextFile.Read(new GameResource("text/english/dialog/fixture.msg", "synthetic",
                System.Text.Encoding.Latin1.GetBytes("{100}{}{Trade?}{103}{}{Bye.}"))), _ => "Merchant", _ => 4);
        MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
        return (new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile), Load, profile);
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Klamath talk assertion failed."); }
    private static int Local(WorldSession world, int index) => world.ScriptVariable(IntVariableScope.ScriptLocal, index, 4, NpcSid);

    public static void Run(Action<string, Action> check)
    {
        check("KLA-001 box restock pass: tops up to random(min, max) with chance% odds, drops the surplus, skips quest PIDs; only pinned RPU copies match", () =>
        {
            var script = new BoxRestockScript("scripts/fixture.int",
                new[] { new BoxRestockItem(41, 150, 225, 100), new BoxRestockItem(40, 2, 4, 50), new BoxRestockItem(7, 1, 1, 100), new BoxRestockItem(448, 1, 1, 100) },
                1728000, new HashSet<int> { 448 });
            // Draws in script order: target 41 = 180 and its roll 1; target 40 = 3 then the chance roll 80 (> 50: no top-up); target 7 = 1 (surplus 4 -> 1);
            // target 448 = 1 with the quest unit set aside, so the roll 10 tops up one more.
            var draws = new Queue<int>(new[] { 180, 1, 3, 80, 1, 1, 10 });
            var changes = KlamathBoxRestock.Pass(script, new Dictionary<int, int> { [41] = 30, [7] = 4, [448] = 1 }, (_, _) => draws.Dequeue());
            Assert(draws.Count == 0 && changes.SequenceEqual(new[] { (41, 150), (7, -3), (448, 1) }));
            Assert(KlamathBoxRestock.Match(new Asm().Proc("map_enter_p_proc").End().Build(0)) == null);
        });

        check("KLA-001 talk opcodes: game_ticks, tile_num/tile_distance, do_check, metarule 19, elevation and NPC skill rolls", () =>
        {
            var (world, _, _) = Fixture(a => a
                .Int(0).Int(3).Op(0x80F2).Op(0x80C2)                                                  // LVAR 0 = game_ticks(3)
                .Int(1).Op(0x80BC).Op(0x80D4).Op(0x80BF).Op(0x80D4).Op(0x80D2).Op(0x80C2)             // LVAR 1 = tile_distance(self, dude)
                .Int(2).Op(0x80BF).Int(0).Int(100).Op(0x80AE).Int(19).Int(4).Op(0x810B).Op(0x8039)    // do_check success (2) + map 4 known (1)
                    .Op(0x80BF).Int(0).Int(-100).Op(0x80AE).Op(0x8039).Int(19).Int(3).Op(0x810B).Op(0x8039).Op(0x80C2) // + failure (1) + map 3 unknown
                .Int(3).Int(-1).Int(5).Op(0x80D2).Op(0x80BC).Int(14).Int(300).Op(0x80AC).Op(0x80AF).Op(0x8039)
                    .Op(0x80BF).Op(0x80EC).Op(0x8039).Int(-5).Op(0x80F2).Op(0x8039).Op(0x80C2));         // 9999 + 1 + elevation 0 + 0
            int expectedDistance = FalloutRemake.Geometry.FalloutGrid.Distance(20700, world.Location.Hex);
            var view = world.BeginScriptTalk("map4:npc", false)!;
            if (view.Stop != IntDialogueStop.Halted) throw new Exception($"Klamath talk opcodes stopped: {view.Stop} {view.Problem}");
            Assert(Local(world, 0) == 30 && Local(world, 1) == expectedDistance && Local(world, 2) == 4 && Local(world, 3) == 10000);
        });

        check("KLA-001 gdialog_barter marks the node's barter request (the screen stays closed) and the next choice clears it", () =>
        {
            var (world, _, _) = Fixture(a => a
                .Int(List).Op(0x80BC).Int(4).Int(-1).Int(-1).Op(0x80DE).Op(0x811C)
                .Int(-10).Op(0x8129).Int(List).Int(100).Op(0x811E).Int(4).Int(List).Int(103).Int(Node999).Int(50).Op(0x8121)
                .Op(0x811D).Op(0x80DF));
            var view = world.BeginScriptTalk("map4:npc", false)!;
            Assert(view.Stop == IntDialogueStop.AwaitingChoice && view.BarterRequest == -10 && view.Reply == "Trade?");
            Assert(world.InspectBarter("map4:npc", false) == null);
            var done = world.ChooseScriptTalk(0)!;
            Assert(done.Stop == IntDialogueStop.Halted && done.BarterRequest == null);
        });

        check("KLA-001 move_obj_inven_to_obj on a null object is a no-op (CE logs a script error and goes on)", () =>
        {
            var (world, _, _) = Fixture(a => a.Op(0x80BC).Int(0).Op(0x8147).Int(0).Int(1).Op(0x80C2));
            Assert(world.BeginScriptTalk("map4:npc", false)!.Stop == IntDialogueStop.Halted && Local(world, 0) == 1);
        });

        check("KLA-001 move_to moves the dude on his elevation once the talk commits; another elevation stops it with nothing applied", () =>
        {
            var probe = Fixture(_ => { }).World;
            int target = probe.Location.Hex + 2;
            var (world, load, profile) = Fixture(a => a.Int(0).Int(1).Op(0x80C2).Op(0x80BF).Int(target).Int(0).Op(0x80B6).Op(0x801A));
            var start = world.Location;
            var view = world.BeginScriptTalk("map4:npc", false)!;
            Assert(view.Stop == IntDialogueStop.Halted && world.Location == start with { Hex = target } && Local(world, 0) == 1);
            var restored = WorldSession.Restore(load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4,
                scriptProfile: () => profile);
            Assert(restored.Location == world.Location);
            var (other, _, _) = Fixture(a => a.Int(0).Int(1).Op(0x80C2).Op(0x80BF).Int(target).Int(1).Op(0x80B6).Op(0x801A));
            var refused = other.BeginScriptTalk("map4:npc", false)!;
            Assert(refused.Stop == IntDialogueStop.Unsupported && other.Location == start && Local(other, 0) == 0);
        });

        check("KLA-001 load_map(map, param) sets GVAR_LOAD_MAP_INDEX and loads the map's own entry once the talk has ended", () =>
        {
            var (world, load, profile) = Fixture(a => a.Int(3).Int(13).Op(0x80E4));
            var view = world.BeginScriptTalk("map4:npc", false)!;
            Assert(view.Stop == IntDialogueStop.Halted && view.MapLoad == ExitStatus.Ready && world.CurrentMap == 3
                && world.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal) == 13);
            var restored = WorldSession.Restore(load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4,
                scriptProfile: () => profile);
            Assert(restored.CurrentMap == 3 && restored.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal) == 13);
            // The current map, a string name or a second load in one talk stay outside the subset; nothing is applied.
            foreach (Action<Asm> bad in new Action<Asm>[] { a => a.Int(4).Int(1).Op(0x80E4), a => a.Int(3).Int(1).Op(0x80E4).Int(3).Int(2).Op(0x80E4) })
            {
                var (refused, _, _) = Fixture(bad);
                Assert(refused.BeginScriptTalk("map4:npc", false)!.Stop == IntDialogueStop.Unsupported && refused.CurrentMap == 4
                    && refused.ScriptVariable(IntVariableScope.GameGlobal, KlamathMerchants.LoadMapIndexGlobal) == 0);
            }
        });
    }
}
