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
    private static IntProgram Program()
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
                && ScriptDialogueProfile.TrailingLocals.Contains(ScriptDialogueProfile.ElderProgram));
            var village = ScriptDialogueTests.Village(program);
            MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
            var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => plain);
            world.BeginScriptTalk("map4:npc", false); world.AbandonScriptTalk();
            world.BeginScriptTalk("map4:npc", false);
            var restored = WorldSession.Restore(Load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, scriptProfile: () => withElder);
            Assert(restored.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, ScriptDialogueTests.NpcSid) == world.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, ScriptDialogueTests.NpcSid));
        });
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Elder script assertion failed."); }
}
