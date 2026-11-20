using System.Buffers.Binary;
using System.Text;
using FalloutRemake.Import;
using FalloutRemake.Runtime;

/// <summary>PRL-02 bounded INT dialogue: a hand-assembled program run through WorldSession talks.</summary>
internal static class ScriptDialogueTests
{
    internal const string Path = "scripts/fixture.int";
    internal const int List = 901, NpcSid = 0x04000033, GivenPid = 7, CreatedPid = 280;

    /// <summary>Minimal INT assembler: labels resolve to offsets; procedures follow the header's initialisation block.</summary>
    internal sealed class Asm
    {
        public readonly List<(ushort Op, int? Value, string? Label)> Code = new();
        public readonly List<(string Name, string Label)> Procs = new();
        public Asm Op(ushort op) { Code.Add((op, null, null)); return this; }
        public Asm Int(int v) { Code.Add((0xC001, v, null)); return this; }
        public Asm Ref(string label) { Code.Add((0xC001, 0, label)); return this; }
        public Asm Mark(string label) { Code.Add((0, null, "@" + label)); return this; }
        public Asm Proc(string name) { Procs.Add((name, name)); Mark(name); return Op(0x802B); }
        public Asm End() => Int(0).Op(0x800D).Op(0x8019).Op(0x802A).Op(0x8029).Op(0x800C).Op(0x801C);
        public Asm Call(string proc, string after) => Ref(after).Op(0x800D).Int(0).Int(Procs.Count + 99).Fix(proc).Op(0x8005).Mark(after).Op(0x801A);
        private readonly List<(int Index, string Proc)> _calls = new();
        private Asm Fix(string proc) { _calls.Add((Code.Count - 1, proc)); return this; }
        public IntProgram Build(params int[] globals)
        {
            var names = Procs.Select(p => p.Name).ToList();
            byte[] identifiers = Encoding.ASCII.GetBytes(string.Concat(names.Select(n => n + "\0")));
            int procTable = 46, idTable = procTable + 24 * names.Count, strings = idTable + 4 + identifiers.Length, code = strings + 8;
            if ((code & 1) != 0) code++;
            var init = new List<(ushort, int?)> { (0x802C, null) };
            init.AddRange(globals.Select(g => ((ushort)0xC001, (int?)g)));
            init.Add((0x8003, null)); init.Add((0xC001, 0)); init.Add((0x8004, null));
            int offset = code + init.Sum(i => i.Item2.HasValue ? 6 : 2);
            var labels = new Dictionary<string, int>();
            foreach (var c in Code) { if (c.Label?.StartsWith('@') == true) labels[c.Label[1..]] = offset; else offset += c.Value.HasValue ? 6 : 2; }
            var bytes = new byte[offset];
            for (int o = 0; o < 42; o += 2) U16(bytes, o, 0x8000);
            U16(bytes, 0, 0x8002); U16(bytes, 2, 0xC001); I32(bytes, 4, 18); U16(bytes, 8, 0x800D);
            U16(bytes, 10, 0xC001); I32(bytes, 12, code); U16(bytes, 16, 0x8004); U16(bytes, 18, 0x8010);
            I32(bytes, 42, names.Count);
            int nameOffset = 4;
            for (int i = 0; i < names.Count; i++)
            {
                int r = procTable + 24 * i; I32(bytes, r, nameOffset); I32(bytes, r + 16, labels[Procs[i].Label]);
                nameOffset += names[i].Length + 1;
            }
            I32(bytes, idTable, identifiers.Length); identifiers.CopyTo(bytes, idTable + 4);
            I32(bytes, strings, -1); I32(bytes, strings + 4, -1);
            int at = code;
            foreach (var (op, v) in init) { U16(bytes, at, op); if (v.HasValue) I32(bytes, at + 2, v.Value); at += v.HasValue ? 6 : 2; }
            for (int i = 0; i < Code.Count; i++)
            {
                var c = Code[i];
                if (c.Label?.StartsWith('@') == true) continue;
                int value = c.Value ?? 0;
                if (c.Label != null) value = labels[c.Label];
                var call = _calls.FirstOrDefault(x => x.Index == i);
                if (call.Proc != null) value = names.IndexOf(call.Proc);
                U16(bytes, at, c.Op); if (c.Value.HasValue) I32(bytes, at + 2, value); at += c.Value.HasValue ? 6 : 2;
            }
            return IntProgram.Read(new GameResource(Path, "synthetic", bytes));
        }
    }
    private static void I32(byte[] b, int o, int v) => BinaryPrimitives.WriteInt32BigEndian(b.AsSpan(o, 4), v);
    private static void U16(byte[] b, int o, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(o, 2), v);

    // talk_p_proc → Node001 (reply 100; "Teach me" → Node002; "Give" → Node003 when the NPC holds a spear; "Bye" → Node999).
    // Node002: +25 XP, LVAR 0 = 1, GVAR 200 = 7, +10 Melee (critter_mod_skill), 1 hour, then a message stop and a last reply.
    // Node003: the NPC's spear and a created PID 280 go to the dude. NodeBad: kill_critter, outside the subset.
    private static IntProgram Program(bool bad = false)
    {
        var a = new Asm();
        a.Proc("talk_p_proc").Int(List).Op(0x80BC).Int(4).Int(-1).Int(-1).Op(0x80DE).Op(0x811C)
            .Call(bad ? "NodeBad" : "Node001", "t1").Op(0x811D).Op(0x80DF).End();
        a.Proc("Node001").Int(List).Int(100).Op(0x811E)
            .Int(4).Int(List).Int(101).Int(2).Int(50).Op(0x8121)
            .Ref("n1skip").Op(0x80BC).Int(GivenPid).Op(0x80BA).Op(0x802F)
            .Int(4).Int(List).Int(102).Int(3).Int(50).Op(0x8121).Mark("n1skip")
            .Int(-3).Int(List).Int(109).Int(4).Int(50).Op(0x8121) // dumb option: only for IN 3 or less
            .Int(4).Int(List).Int(103).Int(4).Int(50).Op(0x8121).End();
        a.Proc("Node002").Int(25).Op(0x80A1).Int(0).Int(1).Op(0x80C2).Int(200).Int(7).Op(0x80C6)
            .Op(0x80BF).Int(4).Int(10).Op(0x813C).Int(36000).Op(0x80FC)
            .Int(List).Int(104).Int(50).Op(0x8120)
            .Int(List).Int(105).Op(0x811E).Int(4).Int(List).Int(103).Int(4).Int(50).Op(0x8121).End();
        a.Proc("Node003").Int(0)
            .Op(0x80BC).Int(GivenPid).Op(0x810D).Int(0).Op(0x8031)
            .Op(0x80BC).Int(0).Op(0x8032).Op(0x80D9)
            .Op(0x80BF).Int(0).Op(0x8032).Op(0x80D8)
            .Int(CreatedPid).Int(0).Int(0).Int(1).Op(0x8046).Op(0x80B7) // create_object_sid(280, 0, 0, -1), as Morlis's "1 neg"
            .Int(0).Op(0x8031).Op(0x80BF).Int(0).Op(0x8032).Int(2).Op(0x8116) // one created object, a stack of 2 (CE itemAdd)
            .Int(List).Int(106).Op(0x811E).Int(4).Int(List).Int(103).Int(4).Int(50).Op(0x8121).End();
        a.Proc("Node999").End();
        a.Proc("NodeBad").Op(0x80BF).Int(0).Op(0x80ED).End();
        return a.Build(0, 5);
    }

    private static MessageTextFile Messages() => MessageTextFile.Read(new GameResource("text/english/dialog/fixture.msg", "synthetic", Encoding.Latin1.GetBytes(
        "{100}{}{Hello, Chosen.}{101}{}{Teach me.}{102}{}{Give me that.}{103}{}{Bye.}{104}{}{This takes a while.}{105}{}{Done.}{106}{}{Take these.}{109}{}{Ug.}")));
    private static ScriptDialogueProfile Profile(IntProgram program) => new(new Dictionary<string, IntProgram> { [Path] = program },
        new Dictionary<int, int> { [200] = 0 }, list => list == List ? Path : null, _ => Messages(), _ => "Tester", _ => 4);

    internal static MapDocument Village(IntProgram program)
    {
        var map = WorldTests.Map(4, 3);
        var template = map.ObjectLayers[0].Objects[0];
        var spear = template with { Key = "map4:npc-spear", Offset = 80, Subtype = 3, Header = template.Header with { Id = 80, Tile = -1, Pid = GivenPid, Fid = 0x5000007, Flags = 0, Sid = -1 },
            State = new Dictionary<string, int>(), Inventory = Array.Empty<InventoryEntry>() };
        var npc = template with { Key = "map4:npc", Offset = 81, Subtype = null, Header = template.Header with { Id = 81, Tile = 20700, Pid = 0x01000003, Fid = 0x01000001, Flags = 0, Sid = NpcSid },
            State = new Dictionary<string, int>(), Inventory = new[] { new InventoryEntry(0, 1, spear) } };
        var script = new MapScript(0, 0, NpcSid, 0, Array.Empty<int>(), new[] { 0, 400, 0, 81, -1, 0, 0, 0 });
        var group = new ScriptGroup(4, 0, 1, new[] { new ScriptBlock(0, 0, 1, 0, new[] { script }) });
        var spearProto = CombatTests.Spear();
        var created = CombatTests.Item(CreatedPid, 3, 122, 0xA054, put => { put(57, 4); put(61, 3); put(65, 10); put(73, 2); put(77, 8); put(81, 0x5000007); put(85, 4); put(89, 4); put(93, 6); put(101, -1); put(113, -1); });
        return map with { ObjectLayers = new[] { new ObjectLayer(0, 0, 2, map.ObjectLayers[0].Objects.Append(npc).ToArray()) },
            ScriptGroups = new[] { group }, Prototypes = new[] { spearProto, created },
            ScriptBindings = new[] { new ScriptBinding(NpcSid, 400, program.Source) } };
    }
    private static (WorldSession World, Func<int, MapDocument> Load, ScriptDialogueProfile Profile) Fixture(bool bad = false)
    {
        var program = Program(bad); var village = Village(program); var profile = Profile(program);
        MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
        var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile);
        return (world, Load, profile);
    }

    public static void Run(Action<string, Action> check)
    {
        check("PRL-02 INT dialogue runs talk_p_proc to its options, hides IQ-gated and held-item options, and stages nothing before it halts", () =>
        {
            var (world, _, _) = Fixture();
            Assert(world.HasScriptedDialogue("map4:npc") && world.CanBeginScriptTalk("map4:npc", true) == ScriptTalkStatus.Busy);
            var view = world.BeginScriptTalk("map4:npc", false)!;
            Assert(view.Stop == IntDialogueStop.AwaitingChoice && view.Speaker == "Tester" && view.Reply == "Hello, Chosen."
                && view.Options.SequenceEqual(new[] { "Teach me.", "Give me that.", "Bye." }));
            Assert(world.CanBeginScriptTalk("map4:npc", false) == ScriptTalkStatus.AlreadyTalking);
            int melee = world.Sheet.Skill(CharacterSkill.MeleeWeapons); long time = world.GameTime;
            view = world.ChooseScriptTalk(0)!;
            Assert(view.Stop == IntDialogueStop.AwaitingMessage && view.Reply == "This takes a while." && world.Experience == 0 && world.ScriptVariable(IntVariableScope.GameGlobal, 200) == 0);
            view = world.ChooseScriptTalk(0)!;
            Assert(view.Stop == IntDialogueStop.AwaitingChoice && view.Reply == "Done." && view.Options.Single() == "Bye." && world.Experience == 0);
            view = world.ChooseScriptTalk(0)!;
            Assert(view.Stop == IntDialogueStop.Halted && world.ActiveScriptTalk == null && world.Experience == 25 && world.ScriptExperience == 25
                && world.ScriptVariable(IntVariableScope.GameGlobal, 200) == 7 && world.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, NpcSid) == 1
                && world.Sheet.Skill(CharacterSkill.MeleeWeapons) == melee + 10 && world.GameTime == time + 36000);
        });
        check("PRL-02 INT dialogue hands the NPC's own item and a created one to the dude, and a save restores both without replay", () =>
        {
            var (world, load, profile) = Fixture();
            world.BeginScriptTalk("map4:npc", false); var view = world.ChooseScriptTalk(1)!;
            Assert(view.Reply == "Take these." && world.Carried.Length == 0);
            view = world.ChooseScriptTalk(0)!;
            Assert(view.Stop == IntDialogueStop.Halted && world.Carried.Select(c => c.Source.Header.Pid).OrderBy(p => p).SequenceEqual(new[] { GivenPid, CreatedPid }));
            Assert(world.Current.Items.Contents("map4:npc").Single().Quantity == 0
                && world.Carried.Single(c => c.Source.Header.Pid == CreatedPid).Quantity == 2);
            // A created weapon is held like any other (its grant carries the PRO the MAP does not list).
            Assert(world.Wield(world.Carried.Single(c => c.Source.Header.Pid == CreatedPid), Hand.Right, false) == HandStatus.Ready);
            world.Unwield(Hand.Right, false);
            var again = world.BeginScriptTalk("map4:npc", false)!;
            Assert(!again.Options.Contains("Give me that.")); world.AbandonScriptTalk();
            var saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            Assert(saved.Script is { Granted.Length: 2 });
            var restored = WorldSession.Restore(load, new[] { 3, 4 }, saved, "catalog", 4, scriptProfile: () => profile);
            Assert(restored.Carried.Select(c => c.Source.Header.Pid).OrderBy(p => p).SequenceEqual(new[] { GivenPid, CreatedPid })
                && CheckpointFile.Encode(restored.Capture("catalog")).SequenceEqual(CheckpointFile.Encode(world.Capture("catalog"))));
            Rejects(() => WorldSession.Restore(load, new[] { 3, 4 }, saved, "catalog", 4));
            // A created grant dropped on the ground survives a load too (grants come back before the ground rows).
            world.Current.Travel.Arrive(new(4, 0, 20500, 0));
            Assert(world.DropItem(world.Carried.Single(c => c.Source.Header.Pid == CreatedPid), 1, false) == ItemTakeStatus.Ready);
            var dropped = WorldSession.Restore(load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, scriptProfile: () => profile);
            Assert(dropped.Carried.Select(c => (c.Source.Header.Pid, c.Quantity)).OrderBy(c => c.Pid).SequenceEqual(new[] { (GivenPid, 1), (CreatedPid, 1) })
                && dropped.Current.Items.CaptureGround().Single().Quantity == 1);
            restored.Reset();
            Assert(restored.Carried.Length == 0 && restored.Capture("catalog").Script == null);
        });
        SmokeChecks(check);
        HealChecks(check);
        SkillChecks(check);
        check("PRL-02 an opcode outside the dialogue subset ends the talk as Unsupported and discards every staged effect", () =>
        {
            var (world, _, _) = Fixture(bad: true);
            var view = world.BeginScriptTalk("map4:npc", false)!;
            Assert(view.Stop == IntDialogueStop.Unsupported && view.Problem!.Contains("0x80ED") && world.ActiveScriptTalk == null && world.Experience == 0
                && world.Capture("catalog").Script == null);
            var (plain, _, _) = Fixture();
            plain.BeginScriptTalk("map4:npc", false); plain.ChooseScriptTalk(0); plain.AbandonScriptTalk();
            Assert(plain.Experience == 0 && plain.ScriptVariable(IntVariableScope.GameGlobal, 200) == 0 && plain.Capture("catalog").Script == null);
            Assert(new WorldSession(id => WorldTests.Map(id, 4), new[] { 3, 4 }, 4).CanBeginScriptTalk("map4:npc", false) == ScriptTalkStatus.NoScript);
        });
    }
    // Nagor's quest (a talk that sets GVAR 191 = 1), then argarden's acdog behaviour on a garden fixture.
    private static void SmokeChecks(Action<string, Action> check)
    {
        check("PRL-02 Smoke waits hidden until the quest, joins within 6 hexes in argarden, leaves the party elsewhere, and a save keeps it", () =>
        {
            var a = new Asm();
            a.Proc("talk_p_proc").Int(ArroyoSmokeProfile.DogGlobal).Int(1).Op(0x80C6).End();
            var quest = a.Build(0);
            var village = Village(quest);
            var exit = WorldTests.Map(4, 35).ObjectLayers[0].Objects[0];
            village = village with { ObjectLayers = new[] { new ObjectLayer(0, 0, 2, village.ObjectLayers[0].Objects.Skip(1).Prepend(exit).ToArray()) } };
            const int DogSid = 0x04000044, DogHex = 25100;
            var garden = WorldTests.Map(35, 4);
            var template = garden.ObjectLayers[0].Objects[0];
            var dog = template with { Key = "map35:smoke", Offset = 90, Subtype = null, Header = template.Header with { Id = 90, Tile = DogHex, Pid = 0x01000009, Fid = 0x01000001, Flags = 0, Sid = DogSid },
                State = new Dictionary<string, int>(), Inventory = Array.Empty<InventoryEntry>() };
            garden = garden with { ObjectLayers = new[] { new ObjectLayer(0, 0, 3, garden.ObjectLayers[0].Objects.Append(dog).ToArray()) },
                ScriptGroups = new[] { new ScriptGroup(4, 0, 1, new[] { new ScriptBlock(0, 0, 1, 0, new[] { new MapScript(0, 0, DogSid, 0, Array.Empty<int>(), new[] { 0, 500, 0, 90, -1, 0, 0, 0 }) }) }) },
                ScriptBindings = new[] { new ScriptBinding(DogSid, 500, new ResourceIdentity(ArroyoSmokeProfile.Program, "synthetic", ArroyoSmokeProfile.Size, ArroyoSmokeProfile.Hash)) } };
            MapDocument Load(int id) => id == 4 ? village : id == 35 ? garden : WorldTests.Map(id, 4);
            ScriptDialogueProfile Profile(bool verified) => new(new Dictionary<string, IntProgram> { [Path] = quest }, new Dictionary<int, int>(),
                list => list == List ? Path : null, _ => Messages(), _ => "Tester", index => index == 500 ? 5 : 4) { SmokeVerified = verified };
            var profile = Profile(true);
            var world = new WorldSession(Load, new[] { 3, 4, 35 }, 4, scriptProfile: () => profile);
            Assert(world.Smoke == SmokeStatus.Hidden && world.UpdateSmoke() == null);
            Assert(world.BeginScriptTalk("map4:npc", false)!.Stop == IntDialogueStop.Halted && world.Smoke == SmokeStatus.Waiting);
            world.Current.Travel.Arrive(new(4, 0, 20100, 0));
            Assert(world.UseExit(false).Status == ExitStatus.Ready && world.CurrentMap == 35 && world.Smoke == SmokeStatus.Waiting
                && !world.HidesObject(35, "map35:smoke") && world.UpdateSmoke() == null);
            int near = FalloutRemake.Geometry.FalloutGrid.Neighbor(DogHex, 0)!.Value;
            world.Current.Travel.Arrive(new(35, 0, near, 0));
            var joined = world.UpdateSmoke();
            Assert(joined is { Status: SmokeStatus.Following } && world.Smoke == SmokeStatus.Following && world.HidesObject(35, "map35:smoke")
                && world.ScriptVariable(IntVariableScope.GameGlobal, ArroyoSmokeProfile.DogGlobal) == 2 && world.UpdateSmoke() == null);
            var saved = CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog")));
            var restored = WorldSession.Restore(Load, new[] { 3, 4, 35 }, saved, "catalog", 4, scriptProfile: () => profile);
            Assert(restored.Smoke == SmokeStatus.Following);
            restored.Current.Travel.Arrive(new(35, 0, 20100, 0));
            Assert(restored.UseExit(false).Status == ExitStatus.Ready && restored.CurrentMap == 4);
            Assert(restored.UpdateSmoke() is { Status: SmokeStatus.Home } && restored.Smoke == SmokeStatus.Home && restored.UpdateSmoke() == null
                && restored.ScriptVariable(IntVariableScope.GameGlobal, ArroyoSmokeProfile.DogGlobal) == 2);
            var unverified = Profile(false);
            var mute = WorldSession.Restore(Load, new[] { 3, 4, 35 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, scriptProfile: () => unverified);
            Rejects(() => { if (mute.Smoke != SmokeStatus.Unavailable || mute.UpdateSmoke() != null) throw new Exception("Unverified acdog acted."); throw new InvalidDataException(); });
        });
    }
    // Hakunin's healing nodes: critter_heal(dude, max - current) and poison(dude, -get_poison(dude)); a dose stays unsupported.
    private static void HealChecks(Action<string, Action> check)
    {
        check("PRL-02 INT dialogue heals the dude to full and cures poison only when it commits; a poison dose is outside the subset", () =>
        {
            IntProgram Heal(bool dose)
            {
                var a = new Asm();
                a.Proc("talk_p_proc").Op(0x80BF).Op(0x80BF).Int(7).Op(0x80CA).Op(0x80BF).Int(35).Op(0x80CA).Op(0x803A).Op(0x80E8);
                if (dose) a.Op(0x80BF).Int(5).Op(0x8122);
                else a.Op(0x80BF).Op(0x80BF).Op(0x8123).Op(0x8046).Op(0x8122);
                a.Int(0).Op(0x80BF).Int(8).Op(0x80CA).Op(0x80C2).End(); // LVAR 0 = the dude's max AP
                return a.Build(0);
            }
            foreach (bool dose in new[] { false, true })
            {
                var program = Heal(dose); var village = Village(program); var profile = Profile(program);
                MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
                var fresh = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile);
                var hurt = fresh.Capture("catalog");
                hurt = hurt with { Combat = hurt.Combat! with { PlayerHitPoints = 3, Poison = new SavedPoison(6, 10) } };
                var world = WorldSession.Restore(Load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(hurt)), "catalog", 4, scriptProfile: () => profile);
                Assert(world.HitPoints == 3 && world.Poison.Level == 6);
                var view = world.BeginScriptTalk("map4:npc", false)!;
                if (dose) { Assert(view.Stop == IntDialogueStop.Unsupported && world.HitPoints == 3 && world.Poison.Level == 6); continue; }
                Assert(view.Stop == IntDialogueStop.Halted && world.HitPoints == world.MaxHitPoints && !world.Poison.Active
                    && world.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, NpcSid) == world.Sheet.MaxActionPoints);
            }
        });
    }
    // Skilldex Science/Steal on a scripted NPC: use_skill_on_p_proc (action_being_used, script_overrides), then CE's theft.
    private static void SkillChecks(Action<string, Action> check)
    {
        IntProgram Program(bool overrideSteal)
        {
            var a = new Asm();
            a.Proc("talk_p_proc").End();
            // use_skill_on_p_proc: Science → override + line 100; Steal → override only when asked.
            a.Proc("use_skill_on_p_proc").Ref("notScience").Op(0x80FA).Int(12).Op(0x8033).Op(0x802F)
                .Op(0x80B9).Int(List).Int(100).Op(0x8105).Op(0x80B8).Mark("notScience");
            if (overrideSteal) a.Ref("notSteal").Op(0x80FA).Int(10).Op(0x8033).Op(0x802F).Op(0x80B9).Mark("notSteal");
            a.End();
            a.Proc("pickup_p_proc").Ref("notDude").Op(0x80BD).Op(0x80BF).Op(0x8033).Op(0x802F).Int(0).Int(9).Op(0x80C2).Mark("notDude").End();
            return a.Build(0);
        }
        (WorldSession World, Func<int, MapDocument> Load, ScriptDialogueProfile Profile, Queue<int> Dice) Make(bool overrideSteal, int flags = 0)
        {
            var program = Program(overrideSteal);
            var village = Village(program);
            var critter = CombatTests.AntPrototype(pid: 0x01000003);
            byte[] bytes = (byte[])critter.RawBytes.Clone(); BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(44, 4), flags);
            critter = PrototypeCatalog.Read(new GameResource(critter.Resource.Path, "synthetic", bytes), 0x01000003);
            village = village with { Prototypes = village.Prototypes.Append(critter).ToArray() };
            var profile = new ScriptDialogueProfile(new Dictionary<string, IntProgram>(), new Dictionary<int, int>(), list => list == List ? Path : null, _ => Messages(),
                o => o.Header.Pid == GivenPid ? "Spear" : "Tester", _ => 4, id => id switch { 552 => "You fail to learn anything.", 570 => "Caught: %s.", 571 => "Stolen: %s.", _ => $"[{id}]" })
                .WithSkillPrograms(new Dictionary<string, IntProgram> { [Path] = program }, id => id switch { 552 => "You fail to learn anything.", 570 => "Caught: %s.", 571 => "Stolen: %s.", _ => $"[{id}]" },
                    id => id == 29 ? "You gain %d experience points." : "Nothing to steal.");
            MapDocument Load(int id) => id == 4 ? village : WorldTests.Map(id, 4);
            var dice = new Queue<int>();
            var world = new WorldSession(Load, new[] { 3, 4 }, 4, scriptProfile: () => profile) { ScriptRandom = (min, max) => dice.Dequeue() };
            world.Current.Travel.Arrive(new(4, 0, FalloutRemake.Geometry.FalloutGrid.Neighbor(20700, 0)!.Value, 0));
            return (world, Load, profile, dice);
        }
        check("PRL-02 Skilldex Science runs the target's use_skill_on_p_proc (script_overrides → its line) or shows skill.msg 552", () =>
        {
            var (world, _, _, _) = Make(false);
            var science = world.UseScience("map4:npc", false);
            Assert(science.Status == SkillScriptStatus.Ready && science.Lines.SequenceEqual(new[] { "Hello, Chosen." }));
            Assert(world.UseScience("map4:npc", true).Status == SkillScriptStatus.Busy);
            world.Current.Travel.Arrive(new(4, 0, 20100 + 2, 0));
            Assert(world.UseScience("map4:npc", false).Status == SkillScriptStatus.TooFar);
        });
        check("PRL-02 Skilldex Steal (CE skillsPerformStealing): a success hands the item over and pays 10 XP at the end; a save keeps it", () =>
        {
            var (world, load, profile, dice) = Make(false);
            Assert(world.BeginSteal("map4:npc", false).Status == SkillScriptStatus.Ready && world.StealItems!.Single().Pid == GivenPid);
            // steal roll: d100 = 1 (success) then crit d100 = 100 (no critical); catch roll: d100 = 100 (failure) then 100.
            foreach (int v in new[] { 1, 100, 100, 100 }) dice.Enqueue(v);
            var move = world.StealItem(world.StealItems!.Single().Key);
            Assert(move.Status == StealMoveStatus.Stolen && move.Message == "Stolen: Spear." && world.Carried.Single().Source.Header.Pid == GivenPid);
            int xp = world.Experience;
            var end = world.EndSteal();
            Assert(end.Experience == 10 && !end.Caught && world.Experience == xp + 10 && end.Lines.Last() == "You gain 10 experience points.");
            var restored = WorldSession.Restore(load, new[] { 3, 4 }, CheckpointFile.Decode(CheckpointFile.Encode(world.Capture("catalog"))), "catalog", 4, scriptProfile: () => profile);
            Assert(restored.Carried.Single().Source.Header.Pid == GivenPid && restored.Experience == world.Experience);
        });
        check("PRL-02 a caught theft closes the window, pays nothing and runs the target's pickup_p_proc; overrides and CRITTER_NO_STEAL refuse it", () =>
        {
            var (world, _, _, dice) = Make(false);
            world.BeginSteal("map4:npc", false);
            foreach (int v in new[] { 1, 100, 1, 100 }) dice.Enqueue(v); // steal success, catch success → caught
            var move = world.StealItem(world.StealItems!.Single().Key);
            Assert(move.Status == StealMoveStatus.Caught && move.Message == "Caught: Spear." && world.Carried.Length == 0
                && world.StealItem("x").Status == StealMoveStatus.Closed);
            var end = world.EndSteal();
            Assert(end.Caught && end.Experience == 0 && world.ScriptVariable(IntVariableScope.ScriptLocal, 0, 4, NpcSid) == 9);
            Assert(Make(true).World.BeginSteal("map4:npc", false).Status == SkillScriptStatus.Overridden);
            var locked = Make(false, WorldSession.CritterNoSteal).World.BeginSteal("map4:npc", false);
            Assert(locked.Status == SkillScriptStatus.NoSteal && locked.Lines.Last() == "Nothing to steal.");
        });
    }
    private static void Rejects(Action action)
    {
        try { action(); } catch (InvalidDataException) { return; }
        throw new Exception("Script dialogue fixture accepted an invalid state.");
    }
    private static void Assert(bool condition) { if (!condition) throw new Exception("Script dialogue assertion failed."); }
}
