using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

public enum SkillScriptStatus { Ready, NoTarget, TooFar, Busy, InCombat, UnverifiedSource, Dead, NoSteal, Reserved, Overridden, Unsupported }
/// <summary>A Skilldex use on a scripted object: what its use_skill_on_p_proc (or CE's default) displayed.</summary>
public sealed record SkillScriptResult(SkillScriptStatus Status, string[] Lines, string? Problem = null);

public sealed record StealItemView(string Key, int Pid, string Name, int Quantity, int Size, long? Weight);
public enum StealMoveStatus { Stolen, Caught, NoItem, OverCapacity, Closed, InvalidQuantity }
public sealed record StealMove(StealMoveStatus Status, string Message, int Chance = 0, int CatchChance = 0);
public sealed record StealEnd(int Experience, bool Caught, string[] Lines);

/// <summary>
/// PRL-02 Skilldex Science and Steal, following fallout2-ce (skill.cc skillUse / skillsPerformStealing, inventory.cc
/// inventoryOpenStealing). The target's own use_skill_on_p_proc runs first through the bounded interpreter (verified
/// scripts only): script_overrides skips the engine's default — Science on plants and brahmin rolls and shows their
/// lines; Steal on them is refused. Without an override, Science shows skill.msg 552 and Steal opens the theft.
/// </summary>
public sealed partial class WorldSession
{
    public const int CritterNoSteal = 0x20;
    private StealSession? _steal;

    private (MapObject Target, IntProgram Program)? SkillTarget(string key)
    {
        if (ScriptProfile() is not { } profile) return null;
        MapObject? target = Current.Map.AllObjects.FirstOrDefault(o => o.Key == key && o.Header.Elevation == Location.Elevation);
        if (target == null || target.Header.Sid == -1) return null;
        var binding = Current.Map.ScriptBindings.FirstOrDefault(b => b.Sid == target.Header.Sid);
        return binding != null && profile.SkillProgram(binding.Program.Path) is { } program && program.Source.Sha256 == binding.Program.Sha256
            ? (target, program) : null;
    }
    /// <summary>The object has a verified script the Skilldex can run (the targeting cursor asks this).</summary>
    public bool SupportsScriptedSkill(int skill, string key) => skill is CharacterSkill.Science or CharacterSkill.Steal
        && Current.Map.AllObjects.Any(o => o.Key == key) && (skill == CharacterSkill.Science || Current.Map.AllObjects.First(o => o.Key == key).Header.Pid >> 24 == 1);

    private SkillScriptStatus Precheck(string key, bool moving, out (MapObject Target, IntProgram Program)? source)
    {
        source = null;
        if (moving) return SkillScriptStatus.Busy;
        if (InCombat) return SkillScriptStatus.InCombat;
        if (_talk != null || _steal != null) return SkillScriptStatus.Busy;
        MapObject? obj = Current.Map.AllObjects.FirstOrDefault(o => o.Key == key && o.Header.Elevation == Location.Elevation);
        if (obj == null) return SkillScriptStatus.NoTarget;
        if (FalloutGrid.Distance(Location.Hex, obj.Header.Tile) > 1) return SkillScriptStatus.TooFar;
        if (_defeated.ContainsKey((CurrentMap, key))) return SkillScriptStatus.Dead;
        if (obj.Header.Sid != -1 && (source = SkillTarget(key)) == null) return SkillScriptStatus.UnverifiedSource;
        return SkillScriptStatus.Ready;
    }

    /// <summary>Runs the target's use_skill_on_p_proc for <paramref name="skill"/>; commits its effects when it halts.</summary>
    private (SkillScriptStatus Status, ScriptTalk? Talk) RunUseSkillOn((MapObject Target, IntProgram Program) source, int skill)
    {
        var talk = new ScriptTalk(this, ScriptProfile()!, source.Target, source.Program, skill);
        if (!source.Program.Procedures.Any(p => p.Name == "use_skill_on_p_proc")) return (SkillScriptStatus.Ready, talk);
        talk.Machine.Start("use_skill_on_p_proc");
        if (talk.Machine.Stop != IntDialogueStop.Halted) return (SkillScriptStatus.Unsupported, talk);
        return talk.Commit() is null ? (talk.Overridden ? SkillScriptStatus.Overridden : SkillScriptStatus.Ready, talk) : (SkillScriptStatus.Unsupported, talk);
    }

    /// <summary>Skilldex Science on an object next to the dude.</summary>
    public SkillScriptResult UseScience(string key, bool moving)
    {
        SkillScriptStatus status = Precheck(key, moving, out var source);
        if (status != SkillScriptStatus.Ready) return new(status, Array.Empty<string>());
        if (source is { } scripted)
        {
            var (result, talk) = RunUseSkillOn(scripted, CharacterSkill.Science);
            if (result == SkillScriptStatus.Unsupported)
                return new(result, Array.Empty<string>(), $"{talk!.Machine.UnsupportedReason} (0x{talk.Machine.UnsupportedOpcode:X4} @ {talk.Machine.UnsupportedOffset})");
            if (result == SkillScriptStatus.Overridden) return new(SkillScriptStatus.Ready, talk!.Lines);
        }
        // CE skillUse SKILL_SCIENCE without a script override: message 552, no roll.
        return new(SkillScriptStatus.Ready, new[] { ScriptProfile()?.SkillMessage(552) ?? "You fail to learn anything." });
    }

    public StealItemView[]? StealItems => _steal?.Items();
    public string? StealTarget => _steal?.Npc.Key;

    /// <summary>
    /// Skilldex Steal on a living critter next to the dude: its use_skill_on_p_proc first (acvillgr rolls Steal and lowers
    /// karma by 3 on success, without overriding), then the theft window: the target's carried items without its hands
    /// and armor (inventoryOpenStealing removes those first).
    /// </summary>
    public SkillScriptResult BeginSteal(string npcKey, bool moving)
    {
        SkillScriptStatus status = Precheck(npcKey, moving, out var source);
        if (status != SkillScriptStatus.Ready) return new(status, Array.Empty<string>());
        MapObject npc = Current.Map.AllObjects.First(o => o.Key == npcKey);
        if (npc.Header.Pid >> 24 != 1) return new(SkillScriptStatus.NoTarget, Array.Empty<string>());
        Prototype? proto = Current.Map.Prototypes.FirstOrDefault(p => p.Pid == npc.Header.Pid);
        if (proto == null) return new(SkillScriptStatus.UnverifiedSource, Array.Empty<string>());
        var data = CritterPrototypeData.Read(proto);
        // The Elder's inventory is the quest's (Node015 hands its caps over); this subset does not let a theft race it.
        if (CurrentMap == 4 && ArroyoElderSource.Match(Current.Map)?.Key == npcKey) return new(SkillScriptStatus.Reserved, Array.Empty<string>());
        if (source == null) return new(SkillScriptStatus.UnverifiedSource, Array.Empty<string>());
        // CE actionUseSkill runs the target's use_skill_on_p_proc first; only without script_overrides does the theft open.
        var (result, talk) = RunUseSkillOn(source.Value, CharacterSkill.Steal);
        string[] lines = talk?.Lines ?? Array.Empty<string>();
        if (result == SkillScriptStatus.Unsupported)
            return new(result, lines, $"{talk!.Machine.UnsupportedReason} (0x{talk.Machine.UnsupportedOpcode:X4} @ {talk.Machine.UnsupportedOffset})");
        if (result == SkillScriptStatus.Overridden) return new(SkillScriptStatus.Overridden, lines);
        // inventoryOpenLooting: CRITTER_NO_STEAL refuses with inventory message 50.
        if ((data.Flags & CritterNoSteal) != 0) return new(SkillScriptStatus.NoSteal, lines.Append(ScriptProfile()!.InventoryMessage(50)).ToArray());
        _steal = new StealSession(this, npc, source.Value.Program, data);
        return new(SkillScriptStatus.Ready, lines);
    }

    /// <summary>One move out of the target's inventory (one click): skillsPerformStealing decides it.</summary>
    public StealMove StealItem(string itemKey, int quantity = 1)
    {
        if (_steal is not { } steal) return new(StealMoveStatus.Closed, "");
        return steal.Take(itemKey, quantity);
    }

    /// <summary>Closes the theft: XP 10 + 20 + … for each success, capped at 300 - Steal, unless the dude was caught.</summary>
    public StealEnd EndSteal()
    {
        if (_steal is not { } steal) return new(0, false, Array.Empty<string>());
        _steal = null;
        return steal.Finish();
    }

    private sealed class StealSession
    {
        private readonly WorldSession _world;
        public MapObject Npc { get; }
        private readonly IntProgram _program;
        private readonly CritterPrototypeData _data;
        private int _count, _xp, _bonus = 10;
        private bool _caught;
        private readonly List<string> _lines = new();
        public StealSession(WorldSession world, MapObject npc, IntProgram program, CritterPrototypeData data) { _world = world; Npc = npc; _program = program; _data = data; }

        private int NpcSkill()
        {
            // critterGetSkill for a critter: the rule's stats (PRO base + bonus) and its PRO skill points.
            var rule = CharacterSkill.Rules[CharacterSkill.Steal];
            int Stat(int i) => _data.BaseStat(i) + _data.BonusStat(i);
            return rule.Default + rule.Multiplier * (Stat(rule.Stat1) + (rule.Stat2 < 0 ? 0 : Stat(rule.Stat2))) + _data.Skill(CharacterSkill.Steal);
        }
        public StealItemView[] Items()
        {
            var area = _world.Current;
            // Hand items and armor are removed before the window opens (inventoryOpenStealing), so they cannot be taken.
            var left = area.Items.Contents(Npc.Key).ToDictionary(c => c.Source.Key, c => c.Quantity);
            return Npc.Inventory.Where(e => (e.Object.Header.Flags & 0x07000000) == 0)
                .Select(e => (Entry: e, Left: left.GetValueOrDefault(e.Object.Key)))
                .Where(x => x.Left > 0 && area.Map.Prototypes.FirstOrDefault(p => p.Pid == x.Entry.Object.Header.Pid) is { Type: 0 })
                .Select(x =>
                {
                    var proto = area.Map.Prototypes.First(p => p.Pid == x.Entry.Object.Header.Pid);
                    return new StealItemView(x.Entry.Object.Key, proto.Pid, _world.ScriptProfile()?.NameOf(x.Entry.Object) ?? $"PID {proto.Pid}", x.Left,
                        proto.BaseSize ?? 0, proto.BaseWeight);
                }).ToArray();
        }
        public StealMove Take(string itemKey, int quantity)
        {
            if (_caught) return new(StealMoveStatus.Closed, "");
            var item = Items().FirstOrDefault(i => i.Key == itemKey);
            if (item == null) return new(StealMoveStatus.NoItem, "");
            if (quantity <= 0 || quantity > item.Quantity) return new(StealMoveStatus.InvalidQuantity, "");
            // _move_inventory refuses what the dude cannot carry before any roll.
            if (item.Weight is long weight && _world.CarriedWeight is long carried && carried + weight * quantity > _world.Sheet.CarryWeight)
                return new(StealMoveStatus.OverCapacity, "");
            _count++; // _gStealCount counts the click before the move
            var sheet = _world.Sheet;
            int modifier = 1 - _count;
            if (!sheet.Perks.Has(Perk.Pickpocket))
            {
                modifier -= 4 * item.Size;
                if (SneakRules.HitFromFront(_world.Location.Rotation, Npc.Header.Rotation)) modifier -= 25;
            }
            int chance = Math.Min(modifier + sheet.Skill(CharacterSkill.Steal), 95);
            SkillRollOutcome stealRoll = Roll(chance, sheet.CriticalChance);
            int catchChance = NpcSkill() - modifier;
            SkillRollOutcome catchRoll = stealRoll switch
            {
                SkillRollOutcome.CriticalSuccess => SkillRollOutcome.CriticalFailure,
                SkillRollOutcome.CriticalFailure => SkillRollOutcome.Success,
                _ => Roll(catchChance, 0),
            };
            var profile = _world.ScriptProfile();
            if (catchRoll is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess)
            {
                _caught = true;
                string caught = (profile?.SkillMessage(570) ?? "You were caught stealing the %s.").Replace("%s", item.Name);
                _lines.Add(caught);
                return new(StealMoveStatus.Caught, caught, chance, catchChance);
            }
            var area = _world.Current;
            var source = Npc.Inventory.First(e => e.Object.Key == itemKey).Object;
            area.Items.GrantScriptItem(Npc.Key, source, area.Map.Prototypes.First(p => p.Pid == source.Header.Pid), quantity);
            _xp += _bonus; _bonus += 10;
            string stolen = (profile?.SkillMessage(571) ?? "You steal the %s.").Replace("%s", item.Name);
            _lines.Add(stolen); _world.TempleRevision++;
            return new(StealMoveStatus.Stolen, stolen, chance, catchChance);
        }
        // CE randomRoll(difficulty, criticalSuccessModifier): d100 margin; criticals from a second d100 (no lower clamp).
        private SkillRollOutcome Roll(int difficulty, int critical)
        {
            int delta = difficulty - _world.ScriptRandom(1, 100);
            if (delta < 0) return -delta / 10 >= _world.ScriptRandom(1, 100) ? SkillRollOutcome.CriticalFailure : SkillRollOutcome.Failure;
            return critical + delta / 10 >= _world.ScriptRandom(1, 100) ? SkillRollOutcome.CriticalSuccess : SkillRollOutcome.Success;
        }
        public StealEnd Finish()
        {
            if (_caught)
            {
                // inventory.cc: after a caught theft with at least one move, the target's pickup_p_proc runs (source = thief).
                if (_count > 0 && _program.Procedures.Any(p => p.Name == "pickup_p_proc"))
                {
                    var talk = new ScriptTalk(_world, _world.ScriptProfile()!, Npc, _program);
                    talk.Machine.Start("pickup_p_proc");
                    if (talk.Machine.Stop == IntDialogueStop.Halted) talk.Commit();
                    _lines.AddRange(talk.Lines);
                }
                return new(0, true, _lines.ToArray());
            }
            int xp = Math.Min(300 - _world.Sheet.Skill(CharacterSkill.Steal), _xp);
            if (_xp > 0 && xp > 0)
            {
                _world._scriptExperience += xp; _world.GainExperience(xp); _world.TempleRevision++;
                string line = _world.ScriptProfile()?.InventoryMessage(29) ?? "You gain %d experience points for successfully using your Steal skill.";
                _lines.Add(line.Contains("%d") ? line.Replace("%d", xp.ToString(System.Globalization.CultureInfo.InvariantCulture)) : $"{line} {xp}");
            }
            return new(Math.Max(0, _xp > 0 ? xp : 0), false, _lines.ToArray());
        }
    }
}
