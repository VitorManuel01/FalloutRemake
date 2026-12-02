using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// A companion's Combat Control (optional, inside v14): the packet its disposition chose (CE combat.aiPacket, saved with the
/// object) and its custom packet when the Custom window changed it (CE aiSave writes the party members' custom packets).
/// </summary>
public sealed record SavedCompanionAi([property: JsonRequired] int Packet,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SavedCustomPacket? Custom = null);

/// <summary>The six values the Custom window sets, and the min_hp aiSetRunAwayMode derives (CE AiPacket fields).</summary>
public sealed record SavedCustomPacket([property: JsonRequired] int AreaAttackMode, [property: JsonRequired] int RunAwayMode,
    [property: JsonRequired] int MinHitPoints, [property: JsonRequired] int BestWeapon, [property: JsonRequired] int Distance,
    [property: JsonRequired] int AttackWho, [property: JsonRequired] int ChemUse);

/// <summary>The Custom window's options (CE PARTY_MEMBER_CUSTOMIZATION_OPTION_*).</summary>
public enum CombatControlOption { AreaAttackMode, RunAwayMode, BestWeapon, Distance, AttackWho, ChemUse }

/// <summary>
/// The Combat Control "best weapon" button: the weapon now in the companion's hand (null: none), the rounds a reload gave it,
/// and the proto.msg line it answers with (CE _gdPickAIUpdateMsg; null when it found no weapon and says nothing).
/// </summary>
public sealed record CompanionBestWeapon(HeldItem? Weapon, int RoundsLoaded, int? Message);

/// <summary>
/// What a companion's Combat Control shows: its party.txt choices (null when party.txt does not list it: nothing can be set)
/// and the current packet's values as CE's aiGet* read them (aiGetRunAwayMode derives the mode from min_hp when unset).
/// </summary>
public sealed record CompanionCombatControl(string Key, PartyMemberOptions? Options, int Packet, int Disposition, int AreaAttackMode,
    int RunAwayMode, int BestWeapon, int Distance, int AttackWho, int ChemUse);

/// <summary>
/// CE's Combat Control (game_dialog.cc partyMemberControlWindow / partyMemberCustomizationWindow, combat_ai.cc aiSet*):
/// <list type="bullet">
/// <item>aiSetDisposition: combat.aiPacket = packet_num - (disposition - ai.disposition): the party packets of a member sit
/// in a row (Sulik: Custom 77, Coward 76, Defensive 75, Aggressive 74, Berserk 73). A button party.txt does not list is off.</item>
/// <item>The Custom button picks disposition 0, then each option sets one field of that packet (aiSetAreaAttackMode ..
/// aiSetChemUse) if party.txt lists it; aiSetRunAwayMode also sets min_hp = maxHp - maxHp * _hp_run_away_value[mode] / 100.
/// CE edits the packet itself; the remake keeps the edited copy per companion, which is the same for one member per packet.</item>
/// </list>
/// The packets play only when the companions-by-AI preference is on (<see cref="CompanionsAutomated"/>); by hand (CMP-001) the
/// player chooses every action.
/// </summary>
public sealed partial class WorldSession
{
    // CE _hp_run_away_value: the HP percent a run-away mode keeps (coward .. never).
    internal static readonly int[] RunAwayValues = { 0, 25, 40, 60, 75, 100 };
    private readonly IReadOnlyDictionary<int, PartyMemberOptions>? _partyMembers;

    /// <summary>
    /// Preference (not saved): party members play their turns with their AI packet, as CE's combat_ai does, instead of by hand.
    /// Read when a fight opens.
    /// </summary>
    public bool CompanionsAutomated { get; set; }

    /// <summary>
    /// Preference (not saved), off by default: a fight ends by itself once no foe threatens the dude (all left, knocked out,
    /// or fleeing where neither sees the other). CE has no such rule: there the dude ends it (combatAttemptEnd) once every foe
    /// wants to stop. Read when a fight opens.
    /// </summary>
    public bool AutoEndCombat { get; set; }

    private PartyMemberOptions? PartyOptions(int pid) => _partyMembers?.GetValueOrDefault(pid);

    /// <summary>The packet a companion's turns play with: the one its disposition chose (edited, for the custom one) or its own.</summary>
    private AiPacket? CompanionPacket(int map, MapObject member, Prototype prototype)
    {
        var equipment = _companionEquipment.GetValueOrDefault((map, member.Key));
        int number = equipment?.PacketNumber ?? DefaultCompanionPacket(member, prototype);
        return equipment?.CustomPacket is { } custom && custom.Number == number ? custom : Packet(number);
    }

    // CE objectDataRead / objectDataReset: the map record's packet, else the PRO's.
    private static int DefaultCompanionPacket(MapObject member, Prototype prototype) =>
        member.State.TryGetValue("aiPacket", out int stored) ? stored : CritterPrototypeData.Read(prototype).AiPacket;

    private (MapObject Member, Prototype Prototype, CompanionEquipment Equipment)? ControlledCompanion(string key)
    {
        if (InCombat || !_companionEquipment.TryGetValue((CurrentMap, key), out var equipment)
            || PartyMembers().FirstOrDefault(m => m.Key == key) is not { } member
            || (PartyActorPrototype(CurrentMap, member) ?? Current.Map.Prototypes.FirstOrDefault(p => p.Pid == member.Header.Pid)) is not { } prototype)
            return null;
        return (member, prototype, equipment);
    }

    /// <summary>The Combat Control of a recruited companion of the current map, out of combat; null otherwise.</summary>
    public CompanionCombatControl? CombatControl(string key)
    {
        if (ControlledCompanion(key) is not var (member, prototype, _) || CompanionPacket(CurrentMap, member, prototype) is not { } ai) return null;
        return new CompanionCombatControl(key, PartyOptions(member.Header.Pid), ai.Number, ai.Disposition, ai.AreaAttackMode,
            RunAwayMode(ai, DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints), ai.BestWeapon, ai.Distance, ai.AttackWho, ai.ChemUse);
    }

    // aiGetRunAwayMode: the packet's mode, else the highest whose value 100 * min_hp / maxHp reaches (-1 below all).
    private static int RunAwayMode(AiPacket ai, int maxHitPoints)
    {
        if (ai.RunAwayMode != -1) return ai.RunAwayMode;
        int ratio = maxHitPoints > 0 ? 100 * ai.MinHitPoints / maxHitPoints : 0, mode = -1;
        for (int index = 0; index < RunAwayValues.Length; index++) if (ratio >= RunAwayValues[index]) mode = index;
        return mode;
    }

    // CE _Dogs (game_dialog.cc): the party members that answer with a bark.
    private static readonly int[] DogPids = { 0x1000088, 0x1000156, 0x1000180 };

    /// <summary>
    /// The Combat Control "best weapon" button (CE game_dialog: _inven_unwield; _ai_search_inven_weap with no AP check and no
    /// defender; _inven_wield; aiAttemptWeaponReload; _gdPickAIUpdateMsg): the companion lets go of its weapon, takes the best
    /// one of its bag by its packet (<see cref="CombatAi.BestCarriedWeapon"/>, the same weapons its AI weighs in a fight) and
    /// reloads it from its bag's first fitting stack (the top box, as <c>weaponReload</c> does in a fight), with no AP. With no
    /// weapon found its hand stays empty and it says nothing; otherwise proto.msg 670–674 (677–678 for a dog). Null when the
    /// companion has no Combat Control now (out of the party, in combat, no packet).
    /// </summary>
    public CompanionBestWeapon? UseCompanionBestWeapon(string key, ICombatRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (ControlledCompanion(key) is not var (member, prototype, equipment) || PartyOptions(member.Header.Pid) is null
            || CompanionPacket(CurrentMap, member, prototype) is not { } ai) return null;
        var (weapon, ammunition) = CompanionArms(key);
        CombatantState companion = CombatantState.FromPartyMember(member, CritterPrototypeData.Read(prototype), $"PID {member.Header.Pid:X8}",
            member.Header.Tile, member.Header.Elevation, weapon, ammunition, ai);
        EquipCompanionWeapons(companion, key, member.Header.Fid);
        if (_survivors.TryGetValue((CurrentMap, key), out SurvivingCritter? hurt)) companion.SetConditions(hurt.Crippled);
        CarriedWeapon? best = CombatAi.BestCarriedWeapon(companion, ai, random);
        equipment.Weapon = best == null ? null : CompanionWeaponId(best.ItemKey);
        TempleRevision++;
        if (best == null || equipment.Weapon is not { } held) return new CompanionBestWeapon(null, 0, null);
        int loaded = 0;
        if (best.Primary.Rounds < best.Primary.AmmoCapacity && CombatSession.AiReloadFrom(best.Primary, companion.Ammunition) is var (stack, take))
        {
            stack.Rounds -= take;
            loaded = take;
            _loads[(held.Map, held.ItemKey)] = (stack.Data.Pid, best.Primary.Rounds + take);
            SpendCompanionAmmo(key, equipment, companion.Ammunition);
        }
        int message = DogPids.Contains(member.Header.Pid) ? 677 + random.Between(0, 1) : 670 + random.Between(0, 4);
        return new CompanionBestWeapon(held, loaded, message);
    }

    /// <summary>A disposition button (0 custom .. 4 berserk): false when party.txt does not offer it or the packet is missing.</summary>
    public bool SetCompanionDisposition(string key, int disposition)
    {
        if (ControlledCompanion(key) is not var (member, prototype, equipment) || PartyOptions(member.Header.Pid) is not { } options
            || !options.SupportsDisposition(disposition) || disposition > 4
            || CompanionPacket(CurrentMap, member, prototype) is not { Disposition: >= 0 } ai) return false;
        int number = ai.Number - (disposition - ai.Disposition);
        if (Packet(number) is not { } chosen || chosen.Disposition != disposition) return false;
        equipment.PacketNumber = number;
        TempleRevision++;
        return true;
    }

    /// <summary>One Custom window choice on the companion's custom packet (disposition 0); false when party.txt does not offer it.</summary>
    public bool SetCompanionCustom(string key, CombatControlOption option, int value)
    {
        if (ControlledCompanion(key) is not var (member, prototype, equipment) || PartyOptions(member.Header.Pid) is not { } options
            || CompanionPacket(CurrentMap, member, prototype) is not { Disposition: 0 } ai) return false;
        int maxHitPoints = DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
        AiPacket? edited = option switch
        {
            CombatControlOption.AreaAttackMode when options.SupportsAreaAttackMode(value) => ai with { AreaAttackMode = value },
            CombatControlOption.RunAwayMode when value is >= 0 and < 6 && options.SupportsRunAwayMode(value)
                => ai with { RunAwayMode = value, MinHitPoints = maxHitPoints - maxHitPoints * RunAwayValues[value] / 100 },
            CombatControlOption.BestWeapon when options.SupportsBestWeapon(value) => ai with { BestWeapon = value },
            CombatControlOption.Distance when options.SupportsDistance(value) => ai with { Distance = value },
            CombatControlOption.AttackWho when options.SupportsAttackWho(value) => ai with { AttackWho = value },
            CombatControlOption.ChemUse when options.SupportsChemUse(value) => ai with { ChemUse = value },
            _ => null,
        };
        if (edited == null) return false;
        equipment.PacketNumber = ai.Number;
        equipment.CustomPacket = edited;
        TempleRevision++;
        return true;
    }

    private SavedCompanionAi? CaptureCompanionAi(CompanionEquipment equipment) => equipment.PacketNumber is not int packet ? null
        : new SavedCompanionAi(packet, equipment.CustomPacket is { } c
            ? new SavedCustomPacket(c.AreaAttackMode, c.RunAwayMode, c.MinHitPoints, c.BestWeapon, c.Distance, c.AttackWho, c.ChemUse) : null);

    /// <summary>A saved Combat Control must be one the companion's talk could have set: a packet of its row and offered values.</summary>
    private void RestoreCompanionAi(int map, string key, SavedCompanionAi? saved)
    {
        if (saved == null) return;
        var equipment = _companionEquipment[(map, key)];
        if (CompanionSource(map, key) is not { } source
            || (PartyActorPrototype(map, source) ?? _areas[map].Map.Prototypes.FirstOrDefault(p => p.Pid == source.Header.Pid)) is not { } prototype
            || PartyOptions(source.Header.Pid) is not { } options || _aiPackets == null
            || Packet(saved.Packet) is not { } chosen || chosen.Disposition is < 0 or > 4 || !options.SupportsDisposition(chosen.Disposition)
            || !_aiPackets.TryGetValue(chosen.Number + chosen.Disposition, out AiPacket? row) || row.Disposition != 0)
            throw new InvalidDataException("Checkpoint Combat Control names a packet the companion cannot choose.");
        equipment.PacketNumber = saved.Packet;
        if (saved.Custom is not { } c) return;
        int maxHitPoints = DerivedCombatStats.FromCritter(CritterPrototypeData.Read(prototype)).MaxHitPoints;
        AiPacket custom = row;
        if (c.AreaAttackMode != custom.AreaAttackMode && !options.SupportsAreaAttackMode(c.AreaAttackMode)
            || c.BestWeapon != custom.BestWeapon && !options.SupportsBestWeapon(c.BestWeapon)
            || c.Distance != custom.Distance && !options.SupportsDistance(c.Distance)
            || c.AttackWho != custom.AttackWho && !options.SupportsAttackWho(c.AttackWho)
            || c.ChemUse != custom.ChemUse && !options.SupportsChemUse(c.ChemUse)
            || (c.RunAwayMode, c.MinHitPoints) != (custom.RunAwayMode, custom.MinHitPoints)
                && !(c.RunAwayMode is >= 0 and < 6 && options.SupportsRunAwayMode(c.RunAwayMode)
                    && c.MinHitPoints == maxHitPoints - maxHitPoints * RunAwayValues[c.RunAwayMode] / 100))
            throw new InvalidDataException("Checkpoint Combat Control holds a custom value the companion does not offer.");
        equipment.CustomPacket = custom with
        {
            AreaAttackMode = c.AreaAttackMode, RunAwayMode = c.RunAwayMode, MinHitPoints = c.MinHitPoints, BestWeapon = c.BestWeapon,
            Distance = c.Distance, AttackWho = c.AttackWho, ChemUse = c.ChemUse,
        };
    }
}
