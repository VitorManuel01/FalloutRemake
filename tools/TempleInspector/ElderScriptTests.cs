using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>
/// The Elder on her own ahelder.int: CE item_caps_total / item_caps_adjust move an NPC's own money to the dude (the
/// Node015 delivery), a loss larger than the caps held changes nothing, and adding an optional dialogue program keeps the
/// fingerprint older saves carry.
/// </summary>
internal static class ElderScriptTests
{
    private const int CapsPid = 41;
    // talk_p_proc: LVAR 0 = item_caps_total(self); item_caps_adjust(self, -LVAR 0); item_caps_adjust(dude, LVAR 0);
    // LVAR 1 = item_caps_adjust(dude, -5000).
    internal static IntProgram Program()
    {
        var a = new ScriptDialogueTests.Asm();
        a.Proc("talk_p_proc").Int(0).Op(0x80BC).Op(0x8138).Op(0x80C2)
            .Op(0x80BC).Int(0).Op(0x80C1).Op(0x8046).Op(0x8139).Op(0x801A)
            .Op(0x80BF).Int(0).Op(0x80C1).Op(0x8139).Op(0x801A)
            .Int(1).Op(0x80BF).Int(5000).Op(0x8046).Op(0x8139).Op(0x80C2).End();
        return a.Build(0);
    }
    public static void Run(Action<string, Action> check)
    {
        check("PRL-02 item_caps_total / item_caps_adjust (CE itemCapsAdjust): the NPC's own 152 caps reach the dude, an oversized loss returns -1 and changes nothing; a save keeps them", () =>
        {
            var program = Program();
            var village = ScriptDialogueTests.Village(program);
            var npc = village.ObjectLayers[0].Objects.Single(o => o.Key == "map4:npc");
            var spear = npc.Inventory[0].Object;
            var caps = spear with { Key = "map4:npc-caps", Subtype = 5, Header = spear.Header with { Pid = CapsPid, Fid = 0x5000029 } };
            village = village with
            {
                ObjectLayers = new[] { village.ObjectLayers[0] with { Objects = village.ObjectLayers[0].Objects.Select(o => o.Key == npc.Key ? o with { Inventory = new[] { new InventoryEntry(0, 152, caps) } } : o).ToArray() } },
                Prototypes = village.Prototypes.Append(CombatTests.Item(CapsPid, 5, 69, 0, put => { })).ToArray(),
            };
            var profile = new ScriptDialogueProfile(new Dictionary<string, IntProgram> { [ScriptDialogueTests.Path] = program }, new Dictionary<int, int>(),
                _ => null, _ => null, _ => "Elder", _ => 8);
            MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
            var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile);
            var view = world.BeginScriptTalk(npc.Key, false)!;
            int Local(WorldSession w, int i) => w.ScriptVariable(IntVariableScope.ScriptLocal, i, 4, ScriptDialogueTests.NpcSid);
            Assert(view.Stop == IntDialogueStop.Halted && Local(world, 0) == 152 && Local(world, 1) == -1
                && world.Carried.Single().Source.Key == caps.Key && world.Carried.Single().Quantity == 152 && world.Current.Items.OwnerRemaining(npc.Key, CapsPid) == 0);
            var restored = WorldSession.Restore(Load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, scriptProfile: () => profile);
            Assert(restored.Carried.Single().Quantity == 152 && CheckpointFile.Encode(restored.Capture("catalog")).SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))));
        });
        check("PRL-02 an optional dialogue program (ahelder.int) leaves the base fingerprint of the required ones, which older saves restore with", () =>
        {
            var program = Program();
            var plain = new ScriptDialogueProfile(new Dictionary<string, IntProgram> { [ScriptDialogueTests.Path] = program }, new Dictionary<int, int>(), _ => null, _ => null, _ => "Elder", _ => 8);
            var withElder = new ScriptDialogueProfile(new Dictionary<string, IntProgram> { [ScriptDialogueTests.Path] = program, [ScriptDialogueProfile.ElderProgram] = program },
                new Dictionary<int, int>(), _ => null, _ => null, _ => "Elder", _ => 8);
            Assert(withElder.Fingerprint != plain.Fingerprint && withElder.BaseFingerprint == plain.Fingerprint && plain.BaseFingerprint == plain.Fingerprint
                && ScriptDialogueProfile.TrailingLocals.Contains(ScriptDialogueProfile.OptionalPrograms[ScriptDialogueProfile.ElderProgram].Sha256)
                && !ScriptDialogueProfile.TrailingLocals.Contains(ScriptDialogueProfile.RpuOptionalPrograms[ScriptDialogueProfile.ElderProgram].Sha256));
            var village = ScriptDialogueTests.Village(program);
            MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
            var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => plain);
            world.BeginScriptTalk("map4:npc", false); world.AbandonScriptTalk();
            world.BeginScriptTalk("map4:npc", false);
            var restored = WorldSession.Restore(Load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, scriptProfile: () => withElder);
            Assert(restored.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, ScriptDialogueTests.NpcSid) == world.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, ScriptDialogueTests.NpcSid));
        });
    }
    // talk_p_proc: LVAR 0 = reaction; start_gdialog(11, self, 4, head, 19); gsay_reply; a GOOD (49) and a BAD (51) option.
    private static IntProgram HeadProgram(int reaction, int head)
    {
        var a = new ScriptDialogueTests.Asm();
        a.Proc("talk_p_proc").Int(0).Int(reaction).Op(0x80C2)
            .Int(11).Op(0x80BC).Int(4).Int(head).Int(19).Op(0x80DE).Op(0x811C)
            .Int(11).Int(103).Op(0x811E)
            .Int(4).Int(11).Int(104).Int(1).Int(TalkingHeadMoodRules.GoodReaction).Op(0x8121)
            .Int(4).Int(11).Int(105).Int(1).Int(TalkingHeadMoodRules.BadReaction).Op(0x8121)
            .Op(0x811D).Op(0x80DF).End();
        a.Proc("Bye").End();
        return a.Build(0);
    }
    internal static void RunMoods(Action<string, Action> check)
    {
        check("PRL-02 Talking Head mood (CE game_dialog): start_gdialog reads the speaker's LVAR 0 (> 10 good, > -10 neutral, else bad); options carry their giq_option reaction; each choice moves one step", () =>
        {
            Assert(TalkingHeadMoodRules.Initial(11) == CameronHeadMood.Good && TalkingHeadMoodRules.Initial(10) == CameronHeadMood.Neutral
                && TalkingHeadMoodRules.Initial(-9) == CameronHeadMood.Neutral && TalkingHeadMoodRules.Initial(-10) == CameronHeadMood.Bad);
            Assert(TalkingHeadMoodRules.AfterChoice(CameronHeadMood.Bad, 49) == CameronHeadMood.Neutral && TalkingHeadMoodRules.AfterChoice(CameronHeadMood.Neutral, 49) == CameronHeadMood.Good
                && TalkingHeadMoodRules.AfterChoice(CameronHeadMood.Good, 49) == CameronHeadMood.Good && TalkingHeadMoodRules.AfterChoice(CameronHeadMood.Good, 51) == CameronHeadMood.Neutral
                && TalkingHeadMoodRules.AfterChoice(CameronHeadMood.Neutral, 51) == CameronHeadMood.Bad && TalkingHeadMoodRules.AfterChoice(CameronHeadMood.Bad, 50) == CameronHeadMood.Bad);
            foreach (var (reaction, head, expected) in new[] { (30, 3, (int?)30), (-40, 3, (int?)-40), (30, -1, (int?)null) })
            {
                var program = HeadProgram(reaction, head);
                var village = ScriptDialogueTests.Village(program);
                var profile = new ScriptDialogueProfile(new Dictionary<string, IntProgram> { [ScriptDialogueTests.Path] = program }, new Dictionary<int, int>(), _ => null, _ => null, _ => "Elder", _ => 8);
                MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
                var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile);
                var view = world.BeginScriptTalk("map4:npc", false)!;
                Assert(view.Stop == IntDialogueStop.AwaitingChoice && view.HeadReaction == expected
                    && view.OptionReactions.SequenceEqual(new[] { TalkingHeadMoodRules.GoodReaction, TalkingHeadMoodRules.BadReaction }));
                world.AbandonScriptTalk();
            }
        });
    }
    // talk_p_proc: if (helper()) LVAR 0 = abs(-5); LVAR 1 = (6 bwand 3) bwor 8; LVAR 4 = temp_array(0, 0); stack_array(0, 7);
    // stack_array(1, 9); LVAR 2 = scan_array(LVAR 4, 9); LVAR 3 = scan_array(LVAR 4, 5); g0 = g0 + 1; LVAR 5 = g0. helper() returns 1.
    private static IntProgram RpuMotorProgram()
    {
        var a = new ScriptDialogueTests.Asm();
        a.Proc("talk_p_proc").Ref("skip").Ref("ret").Op(0x800D).Int(0).Int(1).Op(0x8005).Mark("ret").Op(0x802F)
            .Int(0).Int(5).Op(0x8046).Op(0x81ED).Op(0x80C2).Mark("skip")
            .Int(1).Int(6).Int(3).Op(0x8040).Int(8).Op(0x8041).Op(0x80C2)
            .Int(4).Int(0).Int(0).Op(0x8233).Op(0x80C2)
            .Int(0).Int(7).Op(0x8257).Op(0x801A).Int(1).Int(9).Op(0x8257).Op(0x801A)
            .Int(2).Int(4).Op(0x80C1).Int(9).Op(0x8239).Op(0x80C2)
            .Int(3).Int(4).Op(0x80C1).Int(5).Op(0x8239).Op(0x80C2)
            .Int(0).Op(0x8012).Int(1).Op(0x8039).Int(0).Op(0x8013)
            .Int(5).Int(0).Op(0x8012).Op(0x80C2).End();
        a.Proc("helper").Int(1).Op(0x800D).Op(0x8019).Op(0x802A).Op(0x8029).Op(0x800C).Op(0x801C);
        return a.Build(0);
    }
    internal static void RunRpuMotor(Action<string, Action> check)
    {
        check("PRL-02 RPU scripts on the interpreter (CE): push_base takes the argument count, so a procedure's return value feeds an if; sfall abs, bwand/bwor and temp/stack/scan arrays; a script's own globals live on between its runs until a load", () =>
        {
            var program = RpuMotorProgram();
            var village = ScriptDialogueTests.Village(program);
            var profile = new ScriptDialogueProfile(new Dictionary<string, IntProgram> { [ScriptDialogueTests.Path] = program }, new Dictionary<int, int>(), _ => null, _ => null, _ => "Npc", _ => 8);
            MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
            var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile);
            int Local(WorldSession w, int i) => w.ScriptVariable(IntVariableScope.ScriptLocal, i, 4, ScriptDialogueTests.NpcSid);
            var view = world.BeginScriptTalk("map4:npc", false)!;
            Assert(view.Stop == IntDialogueStop.Halted && Local(world, 0) == 5 && Local(world, 1) == 10 && Local(world, 2) == 1 && Local(world, 3) == -1 && Local(world, 5) == 1);
            world.BeginScriptTalk("map4:npc", false);
            Assert(Local(world, 5) == 2);
            // CE reloads the scripts with a game: the instance's globals start over (they are not saved).
            var restored = WorldSession.Restore(Load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, scriptProfile: () => profile);
            restored.BeginScriptTalk("map4:npc", false);
            Assert(restored.ScriptVariable(IntVariableScope.ScriptLocal, 5, 4, ScriptDialogueTests.NpcSid) == 1);
        });
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Elder script assertion failed."); }
}
