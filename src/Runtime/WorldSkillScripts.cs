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
public enum StealMoveStatus { Stolen, Planted, Caught, NoItem, OverCapacity, NoRoom, Closed, InvalidQuantity }
/// <summary>One of the dude's carried stacks that can be planted on the target (equipped units excluded).</summary>
public sealed record PlantItemView(CarriedItem Item, string Name, int Quantity, int Size, long? Weight);
public sealed record StealMove(StealMoveStatus Status, string Message, int Chance = 0, int CatchChance = 0);
/// <summary><see cref="Dialogue"/>: the target's pickup_p_proc ran dialogue_system_enter (RPU Morlis): its talk is open.</summary>
public sealed record StealEnd(int Experience, bool Caught, string[] Lines, ScriptTalkView? Dialogue = null);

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
        if (FalloutGrid.Distance(Location.Hex, EffectiveObject(CurrentMap, obj).Header.Tile) > 1) return SkillScriptStatus.TooFar;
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
    /// <summary>What the dude may put into the target during the open theft (CE inventoryOpenStealing, the left list).</summary>
    public PlantItemView[]? PlantItems => _steal?.Plantable();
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

    /// <summary>One move into the target's inventory (planting): the same roll, then CE itemAttemptAdd's room and weight.</summary>
    public StealMove PlantItem(CarriedItem item, int quantity = 1)
    {
        if (_steal is not { } steal) return new(StealMoveStatus.Closed, "");
        return steal.Plant(item, quantity);
    }

    /// <summary>Units the dude planted on a critter of <paramref name="map"/> (stored rows whose destination is that critter).</summary>
    internal int PlantedQuantity(int map, string critterKey, int pid) => Areas.Sum(a => a.Items.Stored
        .Where(r => r.DestinationMap == map && r.DestinationOwnerKey == critterKey && a.Items.Source(r.OwnerKey, r.ItemKey)?.Header.Pid == pid).Sum(r => r.Quantity));
    private bool PlantDestination(int map, string owner) => _areas.TryGetValue(map, out var area)
        && area.Map.AllObjects.Any(o => o.Key == owner && o.Header.Pid >> 24 == 1) && ScriptProfile() != null;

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
        private string StoredKey(int map, StoredItem row) => $"stored:{map}:{row.ItemKey}";
        private IEnumerable<(WorldArea Area, StoredItem Row)> PlantedRows() => _world.Areas.SelectMany(a => a.Items.Stored
            .Where(r => r.DestinationMap == _world.CurrentMap && r.DestinationOwnerKey == Npc.Key).Select(r => (Area: a, Row: r)));
        private long? TargetWeight()
        {
            // objectGetInventoryWeight: what the critter still holds of its own, plus what was planted on it.
            long total = 0;
            foreach (var item in Items())
            {
                if (item.Weight is not long w) return null;
                total += w * item.Quantity;
            }
            foreach (var hand in _world.Current.Items.Contents(Npc.Key).Where(i => i.Quantity > 0 && (i.Source.Header.Flags & 0x07000000) != 0))
                if (_world.InventoryPrototype(_world.CurrentMap, hand.Source) is { BaseWeight: int hw }) total += (long)hw * hand.Quantity;
            return total;
        }
        public PlantItemView[] Plantable()
        {
            if (_caught) return Array.Empty<PlantItemView>();
            var held = new[] { _world.Held(Hand.Left), _world.Held(Hand.Right), _world.Worn }.Where(h => h != null).GroupBy(h => (h!.Map, h.ItemKey))
                .ToDictionary(g => g.Key, g => g.Count());
            return _world.Carried.Select(c => (Item: c, Left: c.Quantity - held.GetValueOrDefault((c.Map, c.Source.Key))))
                .Where(x => x.Left > 0 && _world._areas[x.Item.Map].Items.PrototypeOf(x.Item.Source) is { Type: 0 })
                .Select(x =>
                {
                    var proto = _world._areas[x.Item.Map].Items.PrototypeOf(x.Item.Source)!;
                    return new PlantItemView(x.Item with { Quantity = x.Left }, _world.ScriptProfile()?.NameOf(x.Item.Source) ?? $"PID {proto.Pid}", x.Left, proto.BaseSize ?? 0, proto.BaseWeight);
                }).ToArray();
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
                })
                .Concat(PlantedRows().Select(p =>
                {
                    var source = p.Area.Items.Source(p.Row.OwnerKey, p.Row.ItemKey)!;
                    var proto = p.Area.Items.PrototypeOf(source)!;
                    return new StealItemView(StoredKey(p.Area.Map.Prefix.Header.MapIndex, p.Row), proto.Pid, _world.ScriptProfile()?.NameOf(source) ?? $"PID {proto.Pid}",
                        p.Row.Quantity, proto.BaseSize ?? 0, proto.BaseWeight);
                })).ToArray();
        }
        /// <summary>skillsPerformStealing: true when the dude is caught; the modifier counts this click.</summary>
        private (bool Caught, int Chance, int CatchChance) Perform(int size)
        {
            _count++; // _gStealCount counts the click before the move
            var sheet = _world.Sheet;
            int modifier = 1 - _count;
            if (!sheet.Perks.Has(Perk.Pickpocket))
            {
                modifier -= 4 * size;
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
            return (catchRoll is SkillRollOutcome.Success or SkillRollOutcome.CriticalSuccess, chance, catchChance);
        }
        /// <summary>
        /// Planting one stack (CE _move_inventory with isPlanting): the roll first (skill.msg 572 caught / 573 planted), then
        /// itemAttemptAdd: a non-biped without the barter flag has no room, nor a critter whose carry weight the item exceeds
        /// (inventry.msg 26). A placed stack is a stored row whose destination is the critter, so it can be stolen back.
        /// </summary>
        public StealMove Plant(CarriedItem item, int quantity)
        {
            if (_caught) return new(StealMoveStatus.Closed, "");
            var view = Plantable().FirstOrDefault(p => p.Item.Map == item.Map && p.Item.OwnerKey == item.OwnerKey && p.Item.Source.Key == item.Source.Key);
            if (view == null) return new(StealMoveStatus.NoItem, "");
            if (quantity <= 0 || quantity > view.Quantity) return new(StealMoveStatus.InvalidQuantity, "");
            var profile = _world.ScriptProfile();
            var (caught, chance, catchChance) = Perform(view.Size);
            if (caught)
            {
                _caught = true;
                string line = (profile?.SkillMessage(572) ?? "You are caught planting the %s.").Replace("%s", view.Name);
                _lines.Add(line);
                return new(StealMoveStatus.Caught, line, chance, catchChance);
            }
            string planted = (profile?.SkillMessage(573) ?? "You plant the %s.").Replace("%s", view.Name);
            _lines.Add(planted);
            bool room = _data.BodyType == 0 || (_data.Flags & 0x02) != 0; // BODY_TYPE_BIPED, or CRITTER_BARTER (the sfall fix CE keeps)
            long? carried = TargetWeight();
            int carry = _data.BaseStat(12) + _data.BonusStat(12); // STAT_CARRY_WEIGHT
            var source = _world._areas[item.Map].Items;
            if (!room || view.Weight is not long weight || carried is not long held || held + weight * quantity > carry
                || source.Stored.Length >= ItemTransferSession.MaxUses)
            {
                string full = profile?.InventoryMessage(26) ?? "There is no space left for that item.";
                _lines.Add(full);
                return new(StealMoveStatus.NoRoom, full, chance, catchChance);
            }
            // The target's own item (stolen from it in this window) goes back to its inventory; anything else is a stored row on it.
            if (item.Map == _world.CurrentMap && item.OwnerKey == Npc.Key && source.IsScriptGrant(item.Source.Key))
            {
                if (!source.TakeForScript(item.Source.Key, quantity)) return new(StealMoveStatus.NoItem, "", chance, catchChance);
            }
            else source.Store(item.OwnerKey, item.Source.Key, quantity, _world.CurrentMap, Npc.Key);
            _xp += _bonus; _bonus += 10; _world.TempleRevision++;
            return new(StealMoveStatus.Planted, planted, chance, catchChance);
        }
        public StealMove Take(string itemKey, int quantity)
        {
            if (_caught) return new(StealMoveStatus.Closed, "");
            var item = Items().FirstOrDefault(i => i.Key == itemKey);
            if (item == null) return new(StealMoveStatus.NoItem, "");
            if (quantity <= 0 || quantity > item.Quantity) return new(StealMoveStatus.InvalidQuantity, "");
            var profile = _world.ScriptProfile();
            var (caught, chance, catchChance) = Perform(item.Size);
            if (caught)
            {
                _caught = true;
                string line = (profile?.SkillMessage(570) ?? "You were caught stealing the %s.").Replace("%s", item.Name);
                _lines.Add(line);
                return new(StealMoveStatus.Caught, line, chance, catchChance);
            }
            string stolen = (profile?.SkillMessage(571) ?? "You steal the %s.").Replace("%s", item.Name);
            _lines.Add(stolen);
            // itemMove after the roll: what the dude cannot carry stays (inventry.msg 25), and earns nothing.
            if (item.Weight is long weight && _world.CarriedWeight is long carried && carried + weight * quantity > _world.Sheet.CarryWeight)
            {
                string heavy = profile?.InventoryMessage(25) ?? "You cannot pick that up. You are at your maximum weight capacity.";
                _lines.Add(heavy);
                return new(StealMoveStatus.OverCapacity, heavy, chance, catchChance);
            }
            var area = _world.Current;
            if (PlantedRows().FirstOrDefault(p => StoredKey(p.Area.Map.Prefix.Header.MapIndex, p.Row) == itemKey) is { Area: not null } planted)
                planted.Area.Items.Retrieve(planted.Row, quantity);
            else
            {
                var source = Npc.Inventory.First(e => e.Object.Key == itemKey).Object;
                area.Items.GrantScriptItem(Npc.Key, source, area.Map.Prototypes.First(p => p.Pid == source.Header.Pid), quantity);
            }
            _xp += _bonus; _bonus += 10; _world.TempleRevision++;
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
                    _world.UpdateMorlisFlintWatch();
                    var talk = new ScriptTalk(_world, _world.ScriptProfile()!, Npc, _program) { AttackAllowed = true };
                    talk.Machine.Start("pickup_p_proc");
                    bool committed = talk.Machine.Stop == IntDialogueStop.Halted && talk.Commit() == null;
                    _lines.AddRange(talk.Lines);
                    // CE opAttackComplex out of combat requests the fight (scriptsRequestCombat): the critter attacks on the
                    // next encounter check (ScriptHostile).
                    if (committed && talk.AttackRequested) _world._scriptAttackers.Add((_world.CurrentMap, Npc.Key));
                    // CE handles the request after the script returns: gameDialogEnter runs the target's talk_p_proc.
                    if (committed && talk.DialogueRequested) return new(0, true, _lines.ToArray(), _world.BeginDialogueRequest(Npc.Key));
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
