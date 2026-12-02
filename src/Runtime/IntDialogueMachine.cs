using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>A dialogue script value: an integer, a string, or an object the host knows (dude, self, an item).</summary>
public sealed record IntValue(int Number, string? Text = null, IntObject? Object = null)
{
    public static readonly IntValue Zero = new(0);
    public bool Truthy => Object != null || Text != null || Number != 0;
    public override string ToString() => Object?.ToString() ?? Text ?? Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
public enum IntObjectKind { Dude, Self, Item, Container }
/// <summary>An item handle: <see cref="Holder"/> is who holds it (Dude, Self, or null while removed), <see cref="Pid"/> its prototype.
/// A <see cref="IntObjectKind.Container"/> is a map object a host exposes (a merchant's stock box), told apart by <see cref="Serial"/>.</summary>
public sealed record IntObject(IntObjectKind Kind, int Pid = 0, IntObjectKind? Holder = null, int Serial = 0);

public enum IntDialogueStop { Running, Halted, AwaitingChoice, AwaitingMessage, Unsupported }
public sealed record IntDialogueOptionView(int Index, string Text, int Procedure, int Reaction);

/// <summary>What the world answers or stages for a running script. All writes are staged and committed by the caller.</summary>
public interface IIntScriptHost
{
    int Variable(IntVariableScope scope, int index);
    void SetVariable(IntVariableScope scope, int index, int value);
    int CritterStat(IntObjectKind who, int stat);
    int Skill(IntObjectKind who, int skill);
    int HasTrait(int type, IntObjectKind who, int trait);
    int Carrying(IntObjectKind who, int pid);
    int RemoveItems(IntObjectKind who, int pid, int quantity);
    void AddItems(IntObjectKind who, IntObject item, int quantity);
    void DestroyItem(IntObject item);
    void CreateItem(int pid);
    void GiveExperience(int amount);
    int RollVsSkill(IntObjectKind who, int skill, int modifier);
    void AdvanceTime(int ticks);
    /// <summary>add_timer_event: stage a fixed_param event on an actor.</summary>
    void AddTimer(IntObjectKind who, int ticks, int parameter) => throw new InvalidDataException("add_timer_event outside the subset.");
    void ModifySkill(IntObjectKind who, int skill, int amount);
    int Poison(IntObjectKind who);
    void AdjustPoison(IntObjectKind who, int amount);
    void Heal(IntObjectKind who, int amount);
    int GameTime { get; }
    int CurrentMap { get; }
    int Random(int min, int max);
    string Message(int list, int id);
    string Name(IntObjectKind who);
    void Display(string text);
    /// <summary>dialogue_system_enter (CE scriptsRequestDialog): the speaker's talk_p_proc opens once this script returns.</summary>
    void RequestDialogue() => throw new System.IO.InvalidDataException("dialogue_system_enter outside the subset.");
    void Float(IntObjectKind who, string text);
    void MarkAreaKnown(int type, int area, int state);
    int AreaKnown(int area);
    /// <summary>action_being_used: the skill a use_skill_on_p_proc run was started for (-1 otherwise).</summary>
    int SkillBeingUsed { get; }
    bool SourceIsDude => true;
    /// <summary>KLA-001 slice 34: the PID of the item a use_obj_on_p_proc runs for (obj_being_used_with); null outside one.</summary>
    int? UsedItemPid => null;
    /// <summary>script_overrides: the script handled the action; the engine's default is skipped.</summary>
    void Override();
    /// <summary>metarule 51 (critter_kill_type) of self_obj; hosts without critter data refuse it.</summary>
    int KillType(IntObjectKind who) => throw new System.IO.InvalidDataException("critter_kill_type outside the subset.");
    /// <summary>item_caps_total: the money (PID 41) the critter carries.</summary>
    int CapsTotal(IntObjectKind who) => throw new System.IO.InvalidDataException("item_caps_total outside the subset.");
    /// <summary>item_caps_adjust (CE itemCapsAdjust): 0, or -1 when a loss exceeds the caps held (nothing changes).</summary>
    int AdjustCaps(IntObjectKind who, int amount) => throw new System.IO.InvalidDataException("item_caps_adjust outside the subset.");
    /// <summary>do_check (CE statRoll): 2 (ROLL_SUCCESS) when random(1, 10) &lt;= stat + modifier, else 1 (ROLL_FAILURE).</summary>
    int StatRoll(IntObjectKind who, int stat, int modifier) => throw new System.IO.InvalidDataException("do_check outside the subset.");
    /// <summary>elevation(obj).</summary>
    int Elevation(IntObjectKind who) => throw new System.IO.InvalidDataException("elevation outside the subset.");
    /// <summary>move_to(obj, tile, elevation): the new tile, or -1.</summary>
    int MoveTo(IntObjectKind who, int tile, int elevation) => throw new System.IO.InvalidDataException("move_to outside the subset.");
    /// <summary>load_map(map, param) (CE opLoadMap): GVAR_LOAD_MAP_INDEX = param and a map transition once the script returns.</summary>
    void LoadMap(IntValue map, int param) => throw new System.IO.InvalidDataException("load_map outside the subset.");
    /// <summary>fetch_external (CE opFetchExternalVariable): a variable a map script exported; a missing one is fatal.</summary>
    IntValue External(string name) => throw new System.IO.InvalidDataException($"external variable {name} outside the subset.");
    /// <summary>move_obj_inven_to_obj(from, to) (CE opMoveObjectInventoryToObject / itemMoveAll).</summary>
    void MoveInventory(IntObject from, IntObject to) => throw new System.IO.InvalidDataException("move_obj_inven_to_obj outside the subset.");
    /// <summary>gdialog_barter(modifier) (CE gameDialogBarter): asks for the barter screen once the option's procedure returns.</summary>
    void RequestBarter(int modifier) => throw new System.IO.InvalidDataException("gdialog_barter outside the subset.");
    /// <summary>tile_num(obj).</summary>
    int Tile(IntObjectKind who) => throw new System.IO.InvalidDataException("tile_num outside the subset.");
    /// <summary>metarule 19 (METARULE_MAP_KNOWN, CE wmMapIsKnown): the map has been entered.</summary>
    int MapKnown(int map) => throw new System.IO.InvalidDataException("metarule 19 outside the subset.");
    int PartyCount() => throw new InvalidDataException("metarule 16 outside the subset.");
    int CurrentTown() => throw new InvalidDataException("metarule 46 outside the subset.");
    IntObject? PartyMember(int pid) => throw new InvalidDataException("party_member_obj outside the subset.");
    void AddPartyMember(IntObjectKind who) => throw new InvalidDataException("party_add outside the subset.");
    void RemovePartyMember(IntObjectKind who) => throw new InvalidDataException("party_remove outside the subset.");
    int ObjectPid(IntObject obj) => throw new InvalidDataException("obj_pid outside the subset.");
    int CritterState(IntObjectKind who) => throw new InvalidDataException("critter_state outside the subset.");
    int SetCritterTrait(IntObjectKind who, int type, int trait, int value) => throw new InvalidDataException("critter_add_trait outside the subset.");
    /// <summary>use_obj_on_obj(item, target) (CE opUseObjectOnObject): self uses an item handle on the target.</summary>
    void UseItemOn(IntObject item, IntObjectKind target) => throw new InvalidDataException("use_obj_on_obj outside the subset.");
    /// <summary>attack_complex(who, ...) (CE opAttackComplex): self attacks who; out of combat it requests a fight.</summary>
    void AttackComplex(IntObjectKind target) => throw new InvalidDataException("attack_complex outside the subset.");
}

/// <summary>
/// PRL-02 bounded INT interpreter for NPC dialogue: the data and return stacks of the original VM over a whitelist of
/// opcodes (fallout2-ce interpreter / interpreter_extra semantics). Any other opcode stops the run as Unsupported with
/// its offset, so the caller discards the staged effects instead of guessing. It suspends where CE waits for the player:
/// gsay_end (reply and options) and gsay_message (one line and [More]). Script globals are initialised from the program
/// header each run, as CE does on load; they are not saved.
/// </summary>
public sealed record IntFloatEvent(IntObjectKind Who, string Text, int Color);

public sealed class IntDialogueMachine
{
    public const int StepBudget = 200_000;
    private const int HaltAddress = -1, DialogueLoopAddress = -2;
    private readonly IntProgram _program;
    private readonly IIntScriptHost _host;
    private readonly Dictionary<int, IntInstruction> _code;
    private readonly List<IntValue> _data = new(), _return = new();
    private readonly List<IntValue> _globals = new();
    private readonly Queue<int> _trail = new();
    private readonly List<IntDialogueOptionView> _options = new();
    private int _pc, _base, _steps, _serial, _afterDialogue = -1, _lastString = -1;
    private bool _inDialogue;
    public IntDialogueStop Stop { get; private set; } = IntDialogueStop.Halted;
    public string? Speaker { get; private set; }
    public string Reply { get; private set; } = "";
    /// <summary>The message number of the reply (gsay_reply / gsay_message), or -1 for a literal string: its .msg row holds the voice key.</summary>
    public int ReplyMessage { get; private set; } = -1;
    public IReadOnlyList<IntDialogueOptionView> Options => _options;
    /// <summary>start_gdialog's head number (-1 without a Talking Head) and the speaker's LVAR 0 read there.</summary>
    public int Head { get; private set; } = -1;
    // sfall arrays of this run (temp arrays: CE frees them after the frame; they never outlive a talk here).
    private readonly Dictionary<int, List<IntValue>> _arrays = new();
    private int _lastArray;
    public int? HeadReaction { get; private set; }
    public int UnsupportedOffset { get; private set; } = -1;
    public ushort UnsupportedOpcode { get; private set; }
    public string? UnsupportedReason { get; private set; }
    /// <summary>Lines shown before the current node: gsay_message texts are their own stop; float/display lines collect here.</summary>
    public List<string> Transcript { get; } = new();
    public List<IntFloatEvent> Floats { get; } = new();

    public IntDialogueMachine(IntProgram program, IIntScriptHost host, IReadOnlyList<IntValue>? globals = null)
    {
        _program = program ?? throw new ArgumentNullException(nameof(program));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _code = program.Instructions.ToDictionary(i => i.Offset);
        _globals.AddRange(InitialGlobals(program, _code));
        // CE keeps a loaded script's globals between its procedures (they are not in the save): the instance's last values.
        if (globals != null && globals.Count == _globals.Count) { _globals.Clear(); _globals.AddRange(globals); }
    }
    /// <summary>A procedure's name in this program (empty outside its table).</summary>
    public string ProcedureName(int index) => index >= 0 && index < _program.Procedures.Count ? _program.Procedures[index].Name : "";
    /// <summary>The script's own global variables after this run.</summary>
    public IReadOnlyList<IntValue> Globals => _globals.ToArray();

    /// <summary>The script's own globals as a freshly loaded program holds them (its header block).</summary>
    public static IReadOnlyList<IntValue> InitialGlobals(IntProgram program) =>
        InitialGlobals(program ?? throw new ArgumentNullException(nameof(program)), program.Instructions.ToDictionary(i => i.Offset));

    private static List<IntValue> InitialGlobals(IntProgram program, IReadOnlyDictionary<int, IntInstruction> code)
    {
        // The header block: set_global marks the global base, then the initial values are pushed until the jump to the loop.
        var data = new List<IntValue>();
        int pc = program.CodeOffset; int? globalBase = null;
        for (int guard = 0; guard < 4096 && code.TryGetValue(pc, out var i); guard++)
        {
            pc = i.Offset + i.Length;
            switch (i.Opcode)
            {
                case 0x802C: globalBase = data.Count; break;
                case 0xC001: data.Add(new(i.OperandBits!.Value)); break;
                case 0x9001: data.Add(new(0, StringAt(program, i.OperandBits!.Value))); break;
                case 0x8002: case 0x8003: case 0x800D: case 0x8000: break;
                case 0x8004: case 0x8010:
                    return globalBase is int g ? data.Skip(g).ToList() : new List<IntValue>();
                default: throw new InvalidDataException($"Unsupported INT initialisation opcode 0x{i.Opcode:X4} at {i.Offset}.");
            }
        }
        throw new InvalidDataException("INT initialisation did not reach its jump.");
    }
    private string StringAt(int offset) => StringAt(_program, offset);
    private static string StringAt(IntProgram program, int offset)
    {
        try { return program.StringAt(offset); }
        catch (InvalidDataException) { return ""; }
    }

    /// <summary>Runs a procedure (talk_p_proc) from the start until it halts or waits for the player.</summary>
    public IntDialogueStop Start(string procedure)
    {
        IntProcedure proc = _program.Procedures.FirstOrDefault(p => p.Name == procedure && (p.Flags & 4) == 0)
            ?? throw new InvalidDataException($"Procedure {procedure} is missing.");
        _data.Clear(); _return.Clear(); _options.Clear(); Transcript.Clear(); Floats.Clear(); Reply = ""; ReplyMessage = -1; _inDialogue = false; Head = -1; HeadReaction = null;
        // CE _executeProcedure pushes the argument count (0) that the procedure's push_base takes back.
        _return.Add(new(HaltAddress)); _data.Add(IntValue.Zero); _pc = proc.BodyOffset; _base = 0; _steps = 0;
        return Run();
    }

    /// <summary>The player's answer: an option at a gsay_end stop, or index 0 (More) at a gsay_message stop.</summary>
    public IntDialogueStop Choose(int index)
    {
        if (Stop == IntDialogueStop.AwaitingMessage) { if (index != 0) return Stop; Reply = ""; ReplyMessage = -1; return Run(); }
        if (Stop != IntDialogueStop.AwaitingChoice || index < 0 || index >= _options.Count) return Stop;
        var option = _options[index];
        _options.Clear(); Reply = ""; ReplyMessage = -1; Transcript.Clear(); Floats.Clear();
        if (option.Procedure < 0 || option.Procedure >= _program.Procedures.Count) return Fail(_pc, 0, "option procedure outside the program");
        _return.Add(new(DialogueLoopAddress)); _data.Add(IntValue.Zero); // the option procedure runs as CE _executeProcedure does
        _pc = _program.Procedures[option.Procedure].BodyOffset;
        return Run();
    }

    private IntDialogueStop Fail(int offset, ushort opcode, string reason)
    {
        UnsupportedOffset = offset; UnsupportedOpcode = opcode;
        UnsupportedReason = $"{reason} (after {string.Join(" ", _trail.Select(t => t.ToString(System.Globalization.CultureInfo.InvariantCulture)))})";
        return Stop = IntDialogueStop.Unsupported;
    }
    private IntValue Pop()
    {
        if (_data.Count == 0) throw new InvalidDataException("INT data stack underflow.");
        var v = _data[^1]; _data.RemoveAt(_data.Count - 1); return v;
    }
    private int PopInt()
    {
        var v = Pop();
        if (v.Object != null || v.Text != null) throw new InvalidDataException("INT expected an integer.");
        return v.Number;
    }
    private IntObjectKind PopWho()
    {
        var v = Pop();
        if (v.Object is { Kind: IntObjectKind.Dude or IntObjectKind.Self } o) return o.Kind;
        throw new InvalidDataException("INT expected the dude or self object.");
    }
    private IntValue PopReturn()
    {
        if (_return.Count == 0) throw new InvalidDataException("INT return stack underflow.");
        var v = _return[^1]; _return.RemoveAt(_return.Count - 1); return v;
    }
    private void Push(IntValue v) => _data.Add(v);
    private void Push(int v) => _data.Add(new(v));
    private static string Show(IntValue v) => v.Object != null ? "" : v.Text ?? v.Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static bool Same(IntValue a, IntValue b) => a.Object != null || b.Object != null
        ? Equals(a.Object, b.Object) || a.Object == null && !b.Truthy || b.Object == null && !a.Truthy
        : a.Text != null || b.Text != null ? Show(a) == Show(b) : a.Number == b.Number;

    private IntDialogueStop Run()
    {
        Stop = IntDialogueStop.Running;
        try
        {
            while (true)
            {
                if (++_steps > StepBudget) return Fail(_pc, 0, "step budget exhausted");
                if (!_code.TryGetValue(_pc, out var i)) return Fail(_pc, 0, "jump outside the instruction stream");
                _trail.Enqueue(_pc); if (_trail.Count > 12) _trail.Dequeue(); // the offsets that led here, for a refusal's reason
                int next = i.Offset + i.Length;
                _pc = next;
                switch (i.Opcode)
                {
                    case 0xC001: Push(i.OperandBits!.Value); break;
                    case 0x9001: _lastString = i.OperandBits!.Value; Push(new IntValue(0, StringAt(i.OperandBits!.Value))); break;
                    case 0x8000: case 0x8002: case 0x8003: break;
                    case 0x8004: _pc = PopInt(); break;
                    case 0x8005:
                    {
                        int index = PopInt();
                        if (index < 0 || index >= _program.Procedures.Count || (_program.Procedures[index].Flags & 4) != 0)
                            return Fail(i.Offset, i.Opcode, "call outside the program's own procedures");
                        _pc = _program.Procedures[index].BodyOffset; break;
                    }
                    case 0x800C: Push(PopReturn()); break;
                    case 0x800D: _return.Add(Pop()); break;
                    case 0x8012: { int g = PopInt(); if (g < 0 || g >= _globals.Count) return Fail(i.Offset, i.Opcode, "script global outside its block"); Push(_globals[g]); break; }
                    case 0x8013: { int g = PopInt(); var v = Pop(); if (g < 0 || g >= _globals.Count) return Fail(i.Offset, i.Opcode, "script global outside its block"); _globals[g] = v; break; }
                    case 0x8018: { var b = Pop(); var a = Pop(); Push(b); Push(a); break; }
                    case 0x8019: { var b = PopReturn(); var a = PopReturn(); _return.Add(b); _return.Add(a); break; }
                    case 0x801A: Pop(); break;
                    case 0x801B: { var v = Pop(); Push(v); Push(v); break; }
                    case 0x801C:
                    {
                        int address = PopReturn().Number;
                        if (address == HaltAddress) return Stop = IntDialogueStop.Halted;
                        if (address == DialogueLoopAddress)
                        {
                            if (_data.Count > 0) Pop(); // the option procedure's return value
                            if (_options.Count > 0) return Stop = IntDialogueStop.AwaitingChoice;
                            // CE leaves the dialogue loop when an option set no new options; gsay_end returns.
                            _inDialogue = false; _pc = _afterDialogue; break;
                        }
                        _pc = address; break;
                    }
                    case 0x8029: _base = PopReturn().Number; break;
                    case 0x802A: if (_data.Count < _base) return Fail(i.Offset, i.Opcode, "base above the data stack"); _data.RemoveRange(_base, _data.Count - _base); break;
                    case 0x802B: // push_base (CE opPushBase): takes the argument count; the frame starts below the arguments
                    {
                        int arguments = PopInt();
                        if (arguments < 0 || arguments > _data.Count) return Fail(i.Offset, i.Opcode, "push_base argument count outside the stack");
                        _return.Add(new(_base)); _base = _data.Count - arguments; break;
                    }
                    case 0x802F: { var c = Pop(); int target = PopInt(); if (!c.Truthy) _pc = target; break; }
                    case 0x8031: { int k = PopInt(); var v = Pop(); if (_base + k < 0 || _base + k >= _data.Count) return Fail(i.Offset, i.Opcode, "local outside the frame"); _data[_base + k] = v; break; }
                    case 0x8032: { int k = PopInt(); if (_base + k < 0 || _base + k >= _data.Count) return Fail(i.Offset, i.Opcode, "local outside the frame"); Push(_data[_base + k]); break; }
                    case 0x8033: { var b = Pop(); var a = Pop(); Push(Same(a, b) ? 1 : 0); break; }
                    case 0x8034: { var b = Pop(); var a = Pop(); Push(Same(a, b) ? 0 : 1); break; }
                    case 0x8035: { int b = PopInt(), a = PopInt(); Push(a <= b ? 1 : 0); break; }
                    case 0x8036: { int b = PopInt(), a = PopInt(); Push(a >= b ? 1 : 0); break; }
                    case 0x8037: { int b = PopInt(), a = PopInt(); Push(a < b ? 1 : 0); break; }
                    case 0x8038: { int b = PopInt(), a = PopInt(); Push(a > b ? 1 : 0); break; }
                    case 0x8039:
                    {
                        var b = Pop(); var a = Pop();
                        if (a.Text != null || b.Text != null) Push(new IntValue(0, Show(a) + Show(b)));
                        else if (a.Object != null || b.Object != null) return Fail(i.Offset, i.Opcode, "arithmetic on an object");
                        else Push(unchecked(a.Number + b.Number));
                        break;
                    }
                    case 0x803A: { int b = PopInt(), a = PopInt(); Push(unchecked(a - b)); break; }
                    case 0x803B: { int b = PopInt(), a = PopInt(); Push(unchecked(a * b)); break; }
                    case 0x803C: { int b = PopInt(), a = PopInt(); if (b == 0) return Fail(i.Offset, i.Opcode, "division by zero"); Push(a / b); break; }
                    case 0x803D: { int b = PopInt(), a = PopInt(); if (b == 0) return Fail(i.Offset, i.Opcode, "modulo by zero"); Push(a % b); break; }
                    case 0x803E: { var b = Pop(); var a = Pop(); Push(a.Truthy && b.Truthy ? 1 : 0); break; }
                    case 0x803F: { var b = Pop(); var a = Pop(); Push(a.Truthy || b.Truthy ? 1 : 0); break; }
                    case 0x8040: { int b = PopInt(), a = PopInt(); Push(a & b); break; } // bwand
                    case 0x8041: { int b = PopInt(), a = PopInt(); Push(a | b); break; } // bwor
                    case 0x8044: Push(PopInt()); break; // floor on the integer results used by the bounded VM
                    case 0x8045: Push(Pop().Truthy ? 0 : 1); break;
                    case 0x8046: Push(unchecked(-PopInt())); break;
                    default:
                        if (!Extra(i, out string? reason)) return Fail(i.Offset, i.Opcode, reason ?? "opcode outside the dialogue subset");
                        if (Stop is IntDialogueStop.AwaitingChoice or IntDialogueStop.AwaitingMessage) return Stop;
                        break;
                }
            }
        }
        catch (InvalidDataException error) { return Fail(_pc, 0, error.Message); }
    }

    private bool Extra(IntInstruction i, out string? reason)
    {
        reason = null;
        switch (i.Opcode)
        {
            case 0x80BF: Push(new IntValue(0, null, new IntObject(IntObjectKind.Dude))); return true;
            case 0x80BC: Push(new IntValue(0, null, new IntObject(IntObjectKind.Self))); return true;
            // source_obj: in the procedures this subset runs (use_skill_on, pickup after a theft) the source is the dude.
            case 0x80BD: Push(_host.SourceIsDude ? new IntValue(0, null, new IntObject(IntObjectKind.Dude)) : IntValue.Zero); return true;
            case 0x80FA: Push(_host.SkillBeingUsed); return true;
            case 0x80B9: _host.Override(); return true;
            // obj_being_used_with (KLA-001 slice 34): the dude's item the use_obj_on_p_proc was run with.
            case 0x80C0:
                if (_host.UsedItemPid is not int used) { reason = "obj_being_used_with outside use_obj_on_p_proc"; return false; }
                Push(new IntValue(0, null, new IntObject(IntObjectKind.Item, used, IntObjectKind.Dude, ++_serial))); return true;
            // combat_is_initialized (KLA-001 slice 28, ksbboard's use_p_proc): talks never open in combat (InCombat refuses them).
            case 0x8128: Push(0); return true;
            case 0x80C1: Push(_host.Variable(IntVariableScope.ScriptLocal, PopInt())); return true;
            case 0x80C3: Push(_host.Variable(IntVariableScope.Map, PopInt())); return true;
            case 0x80C5: Push(_host.Variable(IntVariableScope.GameGlobal, PopInt())); return true;
            case 0x80C2: { int v = PopInt(), k = PopInt(); _host.SetVariable(IntVariableScope.ScriptLocal, k, v); return true; }
            case 0x80C4: { int v = PopInt(), k = PopInt(); _host.SetVariable(IntVariableScope.Map, k, v); return true; }
            case 0x80C6: { int v = PopInt(), k = PopInt(); _host.SetVariable(IntVariableScope.GameGlobal, k, v); return true; }
            case 0x80CA: { int stat = PopInt(); var who = PopWho(); Push(_host.CritterStat(who, stat)); return true; }
            case 0x80AA: { int skill = PopInt(); var who = PopWho(); Push(_host.Skill(who, skill)); return true; }
            case 0x80F3: { int trait = PopInt(); var who = PopWho(); int type = PopInt(); Push(_host.HasTrait(type, who, trait)); return true; }
            case 0x80FB: Push(_host.CritterState(PopWho())); return true;
            case 0x8102:
            {
                int value = PopInt(), trait = PopInt(), type = PopInt();
                Push(_host.SetCritterTrait(PopWho(), type, trait, value)); return true;
            }
            case 0x814B: Push(new IntValue(0, null, _host.PartyMember(PopInt()))); return true;
            case 0x8124: _host.AddPartyMember(PopWho()); return true;
            case 0x8125: _host.RemovePartyMember(PopWho()); return true;
            case 0x8100: Push(Pop().Object is { } obj ? _host.ObjectPid(obj) : -1); return true;
            case 0x80BA: { int pid = PopInt(); var who = PopWho(); Push(_host.Carrying(who, pid)); return true; }
            case 0x8138: { var who = PopWho(); Push(_host.CapsTotal(who)); return true; }
            // sfall opcodes the RPU scripts use, as CE's sfall_opcodes / sfall_arrays implement them.
            case 0x81ED: { int v = PopInt(); Push(v == int.MinValue ? v : Math.Abs(v)); return true; } // abs (integers)
            case 0x8233: // temp_array(len, flags): a list array (associative ones are outside the subset)
            {
                int flags = PopInt(), len = PopInt();
                if (len < 0 || len > 100000) { reason = "temp_array outside a list array"; return false; }
                _arrays[++_lastArray] = Enumerable.Repeat(IntValue.Zero, len).ToList(); Push(_lastArray); return true;
            }
            case 0x8257: // stack_array(key, value): the last created array, one slot longer when key reaches its end
            {
                var value = Pop(); int key = PopInt();
                if (_arrays.GetValueOrDefault(_lastArray) is { } list && key >= 0)
                {
                    if (key >= list.Count) list.Add(IntValue.Zero);
                    if (key < list.Count) list[key] = value;
                }
                Push(0); return true;
            }
            case 0x8239: // scan_array(array, value): the index of the first equal element, -1 when absent
            {
                var value = Pop(); int id = PopInt();
                Push(_arrays.GetValueOrDefault(id) is { } list ? list.FindIndex(e => Same(e, value)) : -1); return true;
            }
            case 0x8139: { int amount = PopInt(); var who = PopWho(); Push(_host.AdjustCaps(who, amount)); return true; }
            case 0x810D:
            {
                int pid = PopInt(); var who = PopWho();
                Push(_host.Carrying(who, pid) > 0 ? new IntValue(0, null, new IntObject(IntObjectKind.Item, pid, who, ++_serial)) : IntValue.Zero);
                return true;
            }
            case 0x8117:
            {
                int count = PopInt(); var item = Pop(); var who = PopWho();
                if (item.Object is not { Kind: IntObjectKind.Item } o || o.Holder != who) { reason = "rm_mult_objs_from_inven on an item the critter does not hold"; return false; }
                Push(_host.RemoveItems(who, o.Pid, count)); return true;
            }
            case 0x80D9:
            {
                var item = Pop(); var who = PopWho();
                if (item.Object is not { Kind: IntObjectKind.Item } o || o.Holder != who) { reason = "rm_obj_from_inven on an item the critter does not hold"; return false; }
                _host.RemoveItems(who, o.Pid, 1); return true;
            }
            case 0x8116:
            {
                int count = PopInt(); var item = Pop(); var who = PopWho();
                if (item.Object is not { Kind: IntObjectKind.Item } o) { reason = "add_mult_objs_to_inven without an item"; return false; }
                _host.AddItems(who, o, count); return true;
            }
            case 0x80D8:
            {
                var item = Pop(); var who = PopWho();
                if (item.Object is not { Kind: IntObjectKind.Item } o) { reason = "add_obj_to_inven without an item"; return false; }
                _host.AddItems(who, o, 1); return true;
            }
            case 0x80B7:
            {
                int sid = PopInt(), elevation = PopInt(), tile = PopInt(), pid = PopInt();
                // Only items created into limbo (tile 0) for an inventory are in the subset; placing critters/scenery is not.
                if (pid >> 24 != 0 || tile != 0 || sid != -1) { reason = "create_object_sid outside an inventory item"; return false; }
                _host.CreateItem(pid);
                Push(new IntValue(0, null, new IntObject(IntObjectKind.Item, pid, null, ++_serial))); return true;
            }
            case 0x80F4:
            {
                var item = Pop();
                if (item.Object is not { Kind: IntObjectKind.Item } o) { reason = "destroy_object outside an item"; return false; }
                _host.DestroyItem(o); return true;
            }
            case 0x80A1: _host.GiveExperience(PopInt()); return true;
            case 0x80AC: { int modifier = PopInt(), skill = PopInt(); var who = PopWho(); Push(_host.RollVsSkill(who, skill, modifier)); return true; }
            case 0x80AF: Push((SkillRollOutcome)PopInt() is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess ? 1 : 0); return true;
            case 0x80B0: Push((SkillRollOutcome)PopInt() is SkillRollOutcome.CriticalSuccess or SkillRollOutcome.CriticalFailure ? 1 : 0); return true;
            case 0x80FC: _host.AdvanceTime(PopInt()); return true;
            case 0x813C: { int amount = PopInt(), skill = PopInt(); var who = PopWho(); _host.ModifySkill(who, skill, amount); return true; }
            case 0x8123: Push(_host.Poison(PopWho())); return true;
            case 0x8122: { int amount = PopInt(); var who = PopWho(); _host.AdjustPoison(who, amount); return true; }
            // critter_heal (CE opCritterHeal) pushes critterAdjustHitPoints's result: 0 for a critter.
            case 0x80E8: { int amount = PopInt(); var who = PopWho(); _host.Heal(who, amount); Push(0); return true; }
            case 0x8145:
            {
                // use_obj_on_obj(item, target): the target is popped first.
                var target = PopWho(); var item = Pop();
                if (item.Object is not { Kind: IntObjectKind.Item } handle) { reason = "use_obj_on_obj outside an item"; return false; }
                _host.UseItemOn(handle, target); return true;
            }
            case 0x80D0:
            {
                // attack_complex(who, called_shot, num_attacks, bonus, min_damage, max_damage, attacker_results, target_results):
                // the seven numbers are popped first.
                for (int skipped = 0; skipped < 7; skipped++) PopInt();
                _host.AttackComplex(PopWho()); return true;
            }
            case 0x80EA: Push(_host.GameTime); return true;
            case 0x8101: Push(_host.CurrentMap); return true;
            case 0x80B4: { int max = PopInt(), min = PopInt(); Push(_host.Random(min, max)); return true; }
            case 0x8105: { int id = PopInt(), list = PopInt(); Push(new IntValue(0, _host.Message(list, id))); return true; }
            case 0x80A4: Push(new IntValue(0, _host.Name(PopWho()))); return true;
            case 0x80B8: _host.Display(Show(Pop())); return true;
            case 0x8154: Pop(); return true;
            case 0x810A: { int color = PopInt(); string text = Show(Pop()); var who = PopWho(); _host.Float(who, text); Transcript.Add(text); if (!string.IsNullOrWhiteSpace(text)) Floats.Add(new(who, text, color)); return true; }
            case 0x80B2: { int state = PopInt(), area = PopInt(), type = PopInt(); _host.MarkAreaKnown(type, area, state); return true; }
            case 0x810B:
            {
                var value = Pop(); int rule = PopInt();
                if (rule == 16) { Push(_host.PartyCount()); return true; }
                if (rule == 17 && value.Object == null && value.Text == null) { Push(_host.AreaKnown(value.Number)); return true; }
                if (rule == 19 && value.Object == null && value.Text == null) { Push(_host.MapKnown(value.Number)); return true; }
                // METARULE_INVEN_UNWIELD_WHO on the dude: the hands release the item when the inventory changes (WorldHands).
                if (rule == 43 && value.Object is { Kind: IntObjectKind.Dude }) { Push(0); return true; }
                if (rule == 46) { Push(_host.CurrentTown()); return true; }
                // METARULE_CRITTER_KILL_TYPE (destroy_p_proc's child-killer check): the PRO kill type of self_obj.
                if (rule == 51 && value.Object is { Kind: IntObjectKind.Self }) { Push(_host.KillType(IntObjectKind.Self)); return true; }
                reason = $"metarule {rule} outside the dialogue subset"; return false;
            }
            case 0x8136: case 0x8137: PopInt(); return true; // gfade_out / gfade_in: presentation only.
            case 0x80F0: { int parameter = PopInt(), ticks = PopInt(); _host.AddTimer(PopWho(), ticks, parameter); return true; }
            // game_ticks(seconds) (CE opGameTicks): negative seconds count as 0; 10 ticks a second.
            case 0x80F2: { int seconds = PopInt(); Push(seconds < 0 ? 0 : unchecked(seconds * 10)); return true; }
            // game_time_hour (CE gameTimeGetHour): 100 * ((t / 600) / 60 % 24) + (t / 600) % 60 on the unsigned tick count.
            case 0x80F6: { uint minutes = (uint)_host.GameTime / 600; Push((int)(100 * (minutes / 60 % 24) + minutes % 60)); return true; }
            case 0x80AE:
            {
                int modifier = PopInt(), stat = PopInt(); var who = PopWho();
                // CE opDoCheck: only the seven primary stats roll; any other stat is a script error that pushes 0.
                Push(stat is >= 0 and <= 6 ? _host.StatRoll(who, stat, modifier) : 0); return true;
            }
            case 0x80EC: Push(_host.Elevation(PopWho())); return true;
            case 0x80D4: Push(_host.Tile(PopWho())); return true;
            case 0x80D2:
            {
                // tile_distance (CE opTileDistanceBetween): -1 on either side is 9999.
                int b = PopInt(), a = PopInt();
                if (a == -1 || b == -1) { Push(9999); return true; }
                if (!HexNavigation.Valid(a) || !HexNavigation.Valid(b)) { reason = "tile_distance outside the hex grid"; return false; }
                Push(FalloutGrid.Distance(a, b)); return true;
            }
            case 0x80B6: { int elevation = PopInt(), tile = PopInt(); var who = PopWho(); Push(_host.MoveTo(who, tile, elevation)); return true; }
            case 0x80E4: { int param = PopInt(); var map = Pop(); _host.LoadMap(map, param); return true; }
            case 0x8014:
            {
                // The name is the identifier the preceding push names (CE programGetIdentifier).
                var name = Pop();
                if (_lastString < 0 || name.Text == null) { reason = "fetch_external without an identifier"; return false; }
                Push(_host.External(_program.IdentifierAt(_lastString))); return true;
            }
            case 0x8147:
            {
                var to = Pop(); var from = Pop();
                // CE: a null object is a script error that returns without moving anything.
                if (from.Object is { } source && to.Object is { } target) _host.MoveInventory(source, target);
                return true;
            }
            case 0x8129: _host.RequestBarter(PopInt()); return true;
            case 0x80F9: _host.RequestDialogue(); return true; // dialogue_system_enter
            case 0x80DE:
            {
                // start_gdialog(list, self, mood, head, backdrop). With a head, CE (opStartGameDialog) reads the speaker's
                // reaction value, its LVAR 0 (reactionGetValue), at this point for the head's first mood.
                int backdrop = PopInt(), head = PopInt(); PopInt(); PopWho(); PopInt();
                Speaker = _host.Name(IntObjectKind.Self);
                Head = head; HeadReaction = head == -1 ? null : _host.Variable(IntVariableScope.ScriptLocal, 0);
                return true;
            }
            case 0x811C: _inDialogue = true; _options.Clear(); Reply = ""; ReplyMessage = -1; return true;
            case 0x811D:
                if (!_inDialogue) { reason = "gsay_end outside gsay_start"; return false; }
                if (_options.Count == 0) { _inDialogue = false; return true; }
                _afterDialogue = _pc; Stop = IntDialogueStop.AwaitingChoice; return true;
            case 0x80DF: return true; // end_dialogue
            case 0x811E: { var msg = Pop(); var list = Pop(); Reply = MessageText(list, msg); ReplyMessage = msg.Text == null ? msg.Number : -1; return true; }
            case 0x8120:
            {
                PopInt(); var msg = Pop(); var list = Pop();
                Reply = MessageText(list, msg); ReplyMessage = msg.Text == null ? msg.Number : -1; _options.Clear();
                Stop = IntDialogueStop.AwaitingMessage; return true;
            }
            case 0x8121:
            {
                int reaction = PopInt(), procedure = PopInt(); var msg = Pop(); var list = Pop(); int iq = PopInt();
                // CE opGiQOption: Smooth Talker is not in this subset; negative IQ options are for IN at or below |iq|.
                int intelligence = _host.CritterStat(IntObjectKind.Dude, 4);
                bool shown = iq < 0 ? -intelligence >= iq : intelligence >= iq;
                if (shown) _options.Add(new(_options.Count, MessageText(list, msg), procedure, reaction));
                return true;
            }
            case 0x811F:
            {
                int reaction = PopInt(), procedure = PopInt(); var msg = Pop(); var list = Pop();
                _options.Add(new(_options.Count, MessageText(list, msg), procedure, reaction)); return true;
            }
            default: return false;
        }
    }
    private string MessageText(IntValue list, IntValue msg) => msg.Text ?? _host.Message(list.Number, msg.Number);
}
