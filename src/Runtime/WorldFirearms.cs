using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>A weapon's ammunition once the game changed it: its ammoTypePid and the rounds it holds.</summary>
public sealed record SavedWeaponLoad([property: JsonRequired] int Map, [property: JsonRequired] string ItemKey, [property: JsonRequired] int AmmoPid,
    [property: JsonRequired] int Rounds);
/// <summary>
/// One ammunition source item's partial boxes: the rounds missing from the top box of the player's units and of the units
/// left where it came from (the original's top box starts the second).
/// </summary>
public sealed record SavedAmmoPool([property: JsonRequired] int Map, [property: JsonRequired] string ItemKey, [property: JsonRequired] int PlayerDeficit,
    [property: JsonRequired] int ContainerDeficit);
/// <summary>Firearms (optional, inside v13): the weapons' loads and the ammunition's partial boxes; absent while nothing changed.</summary>
public sealed record SavedFirearms(SavedWeaponLoad[]? Weapons = null, SavedAmmoPool[]? Ammo = null);

public enum ReloadStatus { Ready, NoWeapon, AlreadyLoaded, NoAmmo, InCombat, Busy }

/// <summary>
/// Firearms in the world. A weapon that takes ammunition holds the rounds and type of its MAP record (ammoQuantity,
/// ammoTypePid) until the game changes them. Ammunition follows CE stacks: a stack is one partial box on top of full ones
/// (itemRemove refills the rest), so each source item keeps the rounds missing from the top box on the player's side and
/// on the side it came from. Taking units hands over the partial top box (itemRemove) and merges it into the player's
/// (itemAdd adds the tops; two tops that fit one box leave one box fewer); returning does the same the other way; reloading
/// takes rounds from the top box and drops an emptied box (weaponReload, _obj_destroy). A stack of identical firearms
/// shares one load in CE, so only a firearm whose source is a single unit can be wielded.
/// </summary>
public sealed partial class WorldSession
{
    private readonly Dictionary<(int Map, string Key), (int AmmoPid, int Rounds)> _loads = new();
    // The open fight's copy: the player's weapons write into it until the fight is applied or dropped.
    private Dictionary<(int Map, string Key), (int AmmoPid, int Rounds)>? _fightLoads;
    private readonly Dictionary<(int Map, string Key), (int Player, int Container)> _ammoDeficits = new();

    private Prototype? RuntimePrototype(int pid)
    {
        try { return _runtimePrototype?.Invoke(pid); }
        catch (Exception error) when (error is KeyNotFoundException or InvalidDataException or IOException or ArgumentException) { return null; }
    }
    // An item PRO: the map's own dependencies first, else the game data (an ammunition type no object of the map uses).
    private Prototype? ItemPrototype(int map, int pid) =>
        (_areas.TryGetValue(map, out WorldArea? area) ? area.Map.Prototypes.FirstOrDefault(p => p.Pid == pid) : null) ?? (pid > 0 ? RuntimePrototype(pid) : null);

    /// <summary>An ammunition PRO, or null when the pid names none the game can read.</summary>
    public AmmoPrototypeData? AmmoData(int map, int pid) =>
        pid > 0 && ItemPrototype(map, pid) is { Type: 0, Subtype: AmmoPrototypeData.Subtype } prototype ? AmmoPrototypeData.Read(prototype) : null;

    /// <summary>A weapon's ammunition type and rounds: the world's record once they changed, else its MAP record.</summary>
    public (int AmmoPid, int Rounds) WeaponLoad(int map, MapObject source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if ((_fightLoads ?? _loads).TryGetValue((map, source.Key), out var load)) return load;
        return (source.State.GetValueOrDefault("ammoTypePid", -1), Math.Max(0, source.State.GetValueOrDefault("ammoQuantity", 0)));
    }

    // The weapon a carried source fires, with its load; null when the load names ammunition the game cannot read.
    private CombatWeapon? LoadedWeapon(CarriedItem item, WeaponPrototypeData data, bool second) => LoadedWeapon(item.Map, item.Source, data, second);

    private CombatWeapon? LoadedWeapon(int map, MapObject source, WeaponPrototypeData data, bool second)
    {
        string name = $"PID {data.Pid}";
        if (data.AmmoCapacity <= 0)
            return (second ? CombatWeapon.Secondary(name, data) : null) ?? CombatWeapon.Primary(name, data);
        var (ammoPid, rounds) = WeaponLoad(map, source);
        rounds = Math.Min(rounds, data.AmmoCapacity);
        AmmoPrototypeData? ammo = ammoPid > 0 ? AmmoData(map, ammoPid) : null;
        if (ammo != null && ammo.Caliber != data.Caliber || rounds > 0 && ammo == null) return null;
        CombatWeapon weapon = (second ? CombatWeapon.Secondary(name, data, ammo, rounds) : null) ?? CombatWeapon.Primary(name, data, ammo, rounds);
        return weapon with { AmmoPid = ammoPid };
    }

    private static bool IsAmmo(Prototype? prototype) => prototype is { Type: 0, Subtype: AmmoPrototypeData.Subtype };

    // The box size of an ammunition source; 0 when its PRO is not ammunition.
    private int Box(int map, MapObject source) => _areas.TryGetValue(map, out WorldArea? area) && IsAmmo(area.Items.PrototypeOf(source))
        ? Math.Max(1, AmmoPrototypeData.Read(area.Items.PrototypeOf(source)!).Quantity) : 0;

    private (int Player, int Container) Deficits(int map, MapObject source, int box) => _ammoDeficits.TryGetValue((map, source.Key), out var d) ? d
        : (0, Math.Clamp(box - source.State.GetValueOrDefault("ammoQuantity", box), 0, box));

    /// <summary>The rounds of a carried ammunition source: its boxes less what its top box misses.</summary>
    public int CarriedRounds(CarriedItem ammo)
    {
        ArgumentNullException.ThrowIfNull(ammo);
        int box = Box(ammo.Map, ammo.Source);
        return box == 0 ? 0 : Math.Max(0, ammo.Quantity * box - Deficits(ammo.Map, ammo.Source, box).Player);
    }

    /// <summary>The carried ammunition as reloads see it, in inventory order; the key names the area, owner and item.</summary>
    public CombatAmmo[] CarriedAmmunition() => Carried.Where(c => Box(c.Map, c.Source) > 0 && CarriedRounds(c) > 0)
        .Select(c => new CombatAmmo(AmmoKey(c.Map, c.OwnerKey, c.Source.Key), AmmoPrototypeData.Read(_areas[c.Map].Items.PrototypeOf(c.Source)!), CarriedRounds(c))).ToArray();

    private static string AmmoKey(int map, string ownerKey, string itemKey) => $"{map}|{ownerKey}|{itemKey}";

    /// <summary>CE OBJECT_IN_RIGHT_HAND: the inventory item a critter holds and strikes with (critterGetItem2).</summary>
    public const int InRightHand = 0x02000000;

    // The rounds an owner (a critter, a container) still holds of an ammunition source: its units less what they miss.
    private int OwnerRounds(int map, string ownerKey, MapObject source)
    {
        int box = Box(map, source);
        int remaining = box == 0 ? 0 : _areas[map].Items.Balance(ownerKey, source.Key)?.Remaining ?? 0;
        return remaining == 0 ? 0 : Math.Max(0, remaining * box - Deficits(map, source, box).Container);
    }

    private (int Map, string Owner, MapObject Source)? OwnedAmmo(string key)
    {
        string[] parts = key.Split('|');
        if (parts.Length != 3 || !int.TryParse(parts[0], out int map) || !_areas.TryGetValue(map, out WorldArea? area)) return null;
        MapObject? owner = area.Map.ObjectLayers.SelectMany(l => l.Objects).FirstOrDefault(o => o.Key == parts[1]);
        return owner?.Inventory.FirstOrDefault(e => e.Object.Key == parts[2]) is { } entry && Box(map, entry.Object) > 0 ? (map, parts[1], entry.Object) : null;
    }

    /// <summary>
    /// What the AI's weapon choice reads of a map critter (_ai_search_inven_weap over _inven_find_type ITEM_TYPE_WEAPON):
    /// every weapon it carries, in inventory order and the held one included, with its load, other mode, price with that
    /// load (itemGetCost), the units of the stack and whether the critter's art has each mode's animation; the key of the held
    /// one; and whether its art has the bare-handed punch. Left out as <see cref="CritterArms"/> leaves them out: flamers,
    /// stacks of guns sharing one load, loads the game cannot read. Without the art index every animation counts as
    /// present.
    /// </summary>
    internal void EquipCarriedWeapons(CombatantState foe, int map, MapObject critter, int fid)
    {
        ArgumentNullException.ThrowIfNull(foe); ArgumentNullException.ThrowIfNull(critter);
        if (!_areas.TryGetValue(map, out WorldArea? area)) return;
        bool merchant = KlamathCombatant(map, critter) != null;
        var remaining = merchant ? area.Items.Contents(critter.Key).Where(e => e.Quantity > 0).Select(e => e.Key).ToHashSet(StringComparer.Ordinal) : null;
        CritterArtIndex? art = ScriptProfile()?.CritterArt;
        foe.Animates = art == null ? null : (code, mode) => art.Animates(fid, code, mode);
        var carried = new List<CarriedWeapon>();
        foreach (InventoryEntry entry in critter.Inventory)
        {
            if (remaining != null && !remaining.Contains(entry.Object.Key)) continue;
            int units = area.Items.Balance(critter.Key, entry.Object.Key)?.Remaining ?? entry.Quantity;
            if (units > 0 && CarriedWeaponOf(map, entry.Object.Key, entry.Object, area.Items.PrototypeOf(entry.Object), units, entry.Quantity, foe) is { } weapon)
                carried.Add(weapon);
        }
        // Weapons stored with it (planted, or picked up in an earlier fight).
        foreach (var (sourceMap, row, key) in StoredWithCritter(critter.Key))
            if (CarriedWeaponOf(sourceMap, key, _areas[sourceMap].Items.Source(row.OwnerKey, row.ItemKey)!, _areas[sourceMap].Items.PrototypeOf(_areas[sourceMap].Items.Source(row.OwnerKey, row.ItemKey)!),
                row.Quantity, row.Quantity, foe) is { } weapon)
                carried.Add(weapon);
        foe.CarriedWeapons = carried;
        InventoryEntry? held = critter.Inventory.FirstOrDefault(e => (e.Object.Header.Flags & InRightHand) != 0 && (remaining == null || remaining.Contains(e.Object.Key)));
        if (foe.Weapon.IsItem && held != null && carried.FirstOrDefault(w => w.ItemKey == held.Object.Key) is { } inHand)
        {
            foe.HeldItemKey = inHand.ItemKey;
            foe.SecondModeAnimates = inHand.SecondaryAnimates;
        }
        foe.CanPunch = art?.Animates(fid, 0, WeaponAttackMode.Punch) ?? true;
        foe.CanKick = art?.Animates(fid, 0, WeaponAttackMode.Kick);
    }

    /// <summary>
    /// A weapon item as the AI weighs it: its modes with its load, its price with that load (itemGetCost), ITEM_HIDDEN, the
    /// units of its stack and, for <paramref name="holder"/>, whether its art has each mode's animation. Null for what the
    /// fight does not model: flamers, a stack of guns sharing one load (<paramref name="stack"/> above 1), a load the game
    /// cannot read. Grenades count: their blast is modeled (<see cref="CombatWeapon.Explodes"/>).
    /// </summary>
    internal CarriedWeapon? CarriedWeaponOf(int map, string key, MapObject item, Prototype? prototype, int units, int stack, CombatantState? holder)
    {
        if (prototype is not { Type: 0, Subtype: WeaponPrototypeData.Subtype }) return null;
        WeaponPrototypeData data;
        CombatWeapon? primary, second = null;
        try
        {
            data = WeaponPrototypeData.Read(prototype);
            if (data.PrimaryMode == WeaponAttackMode.Flame || data.AmmoCapacity > 0 && stack != 1) return null;
            primary = LoadedWeapon(map, item, data, second: false);
        }
        catch (InvalidDataException) { return null; }
        if (primary == null) return null;
        try { second = LoadedWeapon(map, item, data, second: true) is { IsSecondary: true } other ? other : null; }
        catch (InvalidDataException) { }
        long cost = Math.Max(0, prototype.BaseCost ?? 0);
        if (primary.Rounds > 0 && ItemPrototype(map, primary.AmmoPid) is { Type: 0, Subtype: AmmoPrototypeData.Subtype, BaseCost: >= 0 } ammo
            && AmmoPrototypeData.Read(ammo).Quantity is int box and > 0)
            cost += (long)primary.Rounds * ammo.BaseCost.Value / box;
        return new CarriedWeapon(key, primary, second, (int)Math.Min(int.MaxValue, cost))
        {
            Quantity = units,
            Hidden = (prototype.ExtendedFlags & HiddenItemFlag) != 0,
            PrimaryMode = data.PrimaryMode, SecondaryMode = data.SecondaryMode,
            PrimaryAnimates = holder?.Animates?.Invoke(data.AnimationCode, data.PrimaryMode) ?? true,
            SecondaryAnimates = holder?.Animates?.Invoke(data.AnimationCode, data.SecondaryMode) ?? true
        };
    }

    // _action_ranged's isGrenade (with sfall): a thrown weapon of explosion, plasma or EMP damage explodes where it lands.
    private static bool Grenade(WeaponPrototypeData data) => data.DamageType is (int)DamageType.Explosion or (int)DamageType.Plasma or (int)DamageType.Emp;

    /// <summary>A weapon that throws as a grenade: the dude's units are spent in their blast, which a save records as consumed.</summary>
    /// <summary>A weapon whose critical failure row can draw DAM_EXPLODE (types 3–6): a save may record it consumed.</summary>
    private static bool ExplodingWeapon(Prototype? prototype)
    {
        if (prototype is not { Type: 0, Subtype: WeaponPrototypeData.Subtype }) return false;
        try { return WeaponPrototypeData.Read(prototype).CriticalFailureType is >= 3 and <= 6; }
        catch (InvalidDataException) { return false; }
    }

    private static bool ThrownGrenade(Prototype? prototype)
    {
        if (prototype is not { Type: 0, Subtype: WeaponPrototypeData.Subtype }) return false;
        try
        {
            WeaponPrototypeData data = WeaponPrototypeData.Read(prototype);
            return (data.PrimaryMode == WeaponAttackMode.Throw || data.SecondaryMode == WeaponAttackMode.Throw) && Grenade(data);
        }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>CE ITEM_HIDDEN (item extended flags): an item the inventory never shows, such as a creature's natural weapon.</summary>
    public const int HiddenItemFlag = 0x08000000;

    /// <summary>
    /// A map critter's arms for a fight (CE critterGetItem2): the first item it holds in its right hand when that is a weapon
    /// the fight models, with its load and other mode, and the ammunition it carries, in inventory order. Null, so it strikes
    /// with its own blow, for nothing held, a flamer, a stack of guns sharing one load, or a load the game cannot read.
    /// </summary>
    internal (CombatWeapon Weapon, CombatWeapon? Second, CombatAmmo[] Ammunition)? CritterArms(int map, MapObject critter)
    {
        ArgumentNullException.ThrowIfNull(critter);
        if (!_areas.TryGetValue(map, out WorldArea? area)) return null;
        bool merchant = KlamathCombatant(map, critter) != null;
        var remaining = merchant ? area.Items.Contents(critter.Key).Where(e => e.Quantity > 0).Select(e => e.Key).ToHashSet(StringComparer.Ordinal) : null;
        InventoryEntry? held = critter.Inventory.FirstOrDefault(e => (e.Object.Header.Flags & InRightHand) != 0
            && (remaining == null || remaining.Contains(e.Object.Key)));
        if (held == null || area.Items.PrototypeOf(held.Object) is not { Type: 0, Subtype: WeaponPrototypeData.Subtype } prototype) return null;
        WeaponPrototypeData data = WeaponPrototypeData.Read(prototype);
        if (data.PrimaryMode == WeaponAttackMode.Flame || data.AmmoCapacity > 0 && held.Quantity != 1) return null;
        CombatWeapon? weapon, second = null;
        try { weapon = LoadedWeapon(map, held.Object, data, second: false); }
        catch (InvalidDataException) { return null; }
        if (weapon == null) return null;
        try { second = LoadedWeapon(map, held.Object, data, second: true) is { IsSecondary: true } other ? other : null; }
        catch (InvalidDataException) { }
        return (weapon, second, CritterAmmunition(map, critter));
    }

    /// <summary>
    /// The ammunition stacks a critter carries (a merchant's, only those still in its stock), then those stored with it
    /// (picked up in an earlier fight: its boxes less what its top box misses, <see cref="StoredRounds"/>), as its reloads
    /// see them.
    /// </summary>
    internal CombatAmmo[] CritterAmmunition(int map, MapObject critter)
    {
        if (!_areas.TryGetValue(map, out WorldArea? area)) return Array.Empty<CombatAmmo>();
        var remaining = KlamathCombatant(map, critter) != null
            ? area.Items.Contents(critter.Key).Where(e => e.Quantity > 0).Select(e => e.Key).ToHashSet(StringComparer.Ordinal) : null;
        var own = critter.Inventory.Where(e => (remaining == null || remaining.Contains(e.Object.Key))
                && Box(map, e.Object) > 0 && OwnerRounds(map, critter.Key, e.Object) > 0)
            .Select(e => new CombatAmmo(AmmoKey(map, critter.Key, e.Object.Key), AmmoPrototypeData.Read(area.Items.PrototypeOf(e.Object)!), OwnerRounds(map, critter.Key, e.Object)));
        if (map != CurrentMap) return own.ToArray();
        var stored = StoredWithCritter(critter.Key).Select(s => (s.Key, Source: _areas[s.SourceMap].Items.Source(s.Row.OwnerKey, s.Row.ItemKey), s.SourceMap, s.Row))
            .Where(s => s.Source != null && Box(s.SourceMap, s.Source) > 0 && StoredRounds(s.SourceMap, s.Row, s.Key) > 0)
            .Select(s => new CombatAmmo(s.Key, AmmoPrototypeData.Read(_areas[s.SourceMap].Items.PrototypeOf(s.Source!)!), StoredRounds(s.SourceMap, s.Row, s.Key)));
        return own.Concat(stored).ToArray();
    }

    /// <summary>Ammunition stored with a critter: its boxes less what its top box misses (the pool under its stored key).</summary>
    private int StoredRounds(int sourceMap, StoredItem row, string storedKey)
    {
        MapObject? source = _areas[sourceMap].Items.Source(row.OwnerKey, row.ItemKey);
        int box = source == null ? 0 : Box(sourceMap, source);
        return box == 0 ? 0 : Math.Max(0, row.Quantity * box - _ammoDeficits.GetValueOrDefault((sourceMap, storedKey)).Container);
    }

    /// <summary>
    /// The player took units of ammunition stored with a critter: its partial top box goes with them and joins the player's
    /// (itemAdd adds the tops; two tops that fit one box leave one box fewer), as <see cref="AmmoTaken"/> does for a
    /// container's.
    /// </summary>
    private void StoredAmmoTaken(int sourceMap, StoredItem row, string storedKey)
    {
        if (!_ammoDeficits.Remove((sourceMap, storedKey), out var pool) || pool.Container == 0) return;
        MapObject source = _areas[sourceMap].Items.Source(row.OwnerKey, row.ItemKey)!;
        int box = Box(sourceMap, source);
        if (box == 0) return;
        var (player, container) = Deficits(sourceMap, source, box);
        player += pool.Container;
        while (player >= box)
        {
            if (_areas[sourceMap].Items.ConsumeCarried(row.OwnerKey, row.ItemKey, 1) != ItemUseStatus.Ready) throw new InvalidOperationException("A merged ammunition box could not be dropped.");
            player -= box;
        }
        _ammoDeficits[(sourceMap, source.Key)] = (player, container);
    }

    private CarriedItem? AmmoByKey(string key)
    {
        string[] parts = key.Split('|');
        return parts.Length == 3 && int.TryParse(parts[0], out int map) ? Carried.FirstOrDefault(c => c.Map == map && c.OwnerKey == parts[1] && c.Source.Key == parts[2]) : null;
    }

    // Units of a source were taken: the container's partial top box joins the player's (itemAdd); tops that fit one box
    // merge into it, so a box object goes away. Boxes a critter emptied in a fight go first and are dropped.
    private void AmmoTaken(int map, string ownerKey, MapObject source, int quantity)
    {
        int box = Box(map, source);
        if (box == 0) return;
        var (player, container) = Deficits(map, source, box);
        int moved = Math.Min(container, quantity * box);
        player += moved; container -= moved;
        while (player >= box)
        {
            if (_areas[map].Items.ConsumeCarried(ownerKey, source.Key, 1) != ItemUseStatus.Ready) throw new InvalidOperationException("A merged ammunition box could not be dropped.");
            player -= box;
        }
        _ammoDeficits[(map, source.Key)] = (player, container);
    }

    // Before units go back: the player's partial top box goes with them and joins the container's; when both tops fit one
    // box, one of the units leaves no box behind (it is used up first). Returns how many units still go back.
    private int AmmoReturning(int map, string ownerKey, MapObject source, int quantity)
    {
        int box = Box(map, source);
        if (box == 0 || quantity <= 0) return quantity;
        var (player, container) = Deficits(map, source, box);
        int remaining = _areas[map].Items.Balance(ownerKey, source.Key)?.Remaining ?? 0;
        container = remaining == 0 ? player : container + player; player = 0;
        while (container >= box && quantity > 0)
        {
            if (_areas[map].Items.ConsumeCarried(ownerKey, source.Key, 1) != ItemUseStatus.Ready) throw new InvalidOperationException("A merged ammunition box could not be dropped.");
            container -= box; quantity--;
        }
        _ammoDeficits[(map, source.Key)] = (player, container);
        return quantity;
    }

    // Rounds a reload took from the player's units: the top box empties first, and an empty box is dropped (_obj_destroy).
    private void SpendRounds(CarriedItem ammo, int rounds)
    {
        int box = Box(ammo.Map, ammo.Source);
        var (player, container) = Deficits(ammo.Map, ammo.Source, box);
        player += rounds;
        int boxes = ammo.Quantity;
        while (player >= box && boxes > 0)
        {
            if (_areas[ammo.Map].Items.ConsumeCarried(ammo.OwnerKey, ammo.Source.Key, 1) != ItemUseStatus.Ready) throw new InvalidOperationException("An empty ammunition box could not be dropped.");
            player -= box; boxes--;
        }
        _ammoDeficits[(ammo.Map, ammo.Source.Key)] = (boxes == 0 ? 0 : player, container);
    }

    /// <summary>
    /// The active hand's reload outside a fight (CE _intface_item_reload, no AP then): from the carried ammunition until the
    /// weapon is full or nothing fits.
    /// </summary>
    public ReloadStatus CanReload(Hand hand, bool moving)
    {
        if (InCombat) return ReloadStatus.InCombat;
        if (moving) return ReloadStatus.Busy;
        if (Held(hand) == null || HandWeapon(hand) is not { UsesAmmo: true } weapon) return ReloadStatus.NoWeapon;
        if (weapon.Rounds >= weapon.AmmoCapacity) return ReloadStatus.AlreadyLoaded;
        return FirearmReload.Source(weapon, CarriedAmmunition()) == null ? ReloadStatus.NoAmmo : ReloadStatus.Ready;
    }

    public ReloadStatus Reload(Hand hand, bool moving)
    {
        ReloadStatus status = CanReload(hand, moving);
        if (status != ReloadStatus.Ready) return status;
        var taken = new List<(CombatAmmo Stack, int Rounds)>();
        CombatWeapon loaded = FirearmReload.Fill(HandWeapon(hand), CarriedAmmunition(), taken);
        foreach (var (stack, rounds) in taken) SpendRounds(AmmoByKey(stack.Key)!, rounds);
        HeldItem held = Held(hand)!;
        _loads[(held.Map, held.ItemKey)] = (loaded.AmmoPid, loaded.Rounds);
        return ReloadStatus.Ready;
    }

    // The player's weapons in a fight write their rounds back to the held items (the hand the fight strikes with first).
    private void SyncFightLoads(CombatSession fight, Dictionary<(int Map, string Key), (int AmmoPid, int Rounds)> loads)
    {
        if (fight.Combatants.FirstOrDefault(c => c.IsPlayer) is not { } player) return;
        Hand active = player.RightHandActive ? Hand.Right : Hand.Left;
        foreach (var (hand, weapon) in new[] { (active, player.Weapon), (Other(active), player.AlternateWeapon) })
            if (weapon is { UsesAmmo: true } && Held(hand) is { } held && CarriedHeld(held) is { } item && item.Source.Header.Pid == weapon.Pid)
                loads[(held.Map, held.ItemKey)] = (weapon.AmmoPid, weapon.Rounds);
    }

    // Before a fight is applied: every stack it reloaded from is still carried with the rounds it gave.
    private bool FightAmmoValid(CombatantState player) => player.Ammunition.All(a => AmmoByKey(a.Key) is { } carried && CarriedRounds(carried) >= a.Rounds);

    // And every stack a critter reloaded from still holds the rounds it gave (one it found on the ground or stored with it is
    // checked with the critters' item moves).
    private bool FoeAmmoValid(CombatSession fight) => fight.Combatants.Where(c => !c.DudeParty).SelectMany(c => c.Ammunition)
        .All(a => _fightItems.TryGetValue(a.Key, out FightItem? found)
            ? found is not StoredItemWith s || _areas[s.SourceMap].Items.Stored.FirstOrDefault(r => s.Holds(r, CurrentMap)) is { } row
                && StoredRounds(s.SourceMap, row, a.Key) >= a.StartRounds
            : OwnedAmmo(a.Key) is { } owned && OwnerRounds(owned.Map, owned.Owner, owned.Source) >= a.Rounds);

    // Applying a fight: a critter's reloads empty its own stacks (an emptied box stays as rounds the stack misses until it is
    // picked up and dropped), and its gun keeps the rounds it ends with, held or put away.
    private void CommitFoeFirearms(CombatSession fight, Dictionary<(int Map, string Key), (int AmmoPid, int Rounds)> loads)
    {
        var roots = Current.Map.ObjectLayers.SelectMany(l => l.Objects).ToDictionary(o => o.Key, StringComparer.Ordinal);
        foreach (CombatantState foe in fight.Combatants.Where(c => !c.DudeParty))
        {
            foreach (CombatAmmo stack in foe.Ammunition)
                if (OwnedAmmo(stack.Key) is { } owned && OwnerRounds(owned.Map, owned.Owner, owned.Source) - stack.Rounds is int used and > 0)
                {
                    var (player, container) = Deficits(owned.Map, owned.Source, Box(owned.Map, owned.Source));
                    _ammoDeficits[(owned.Map, owned.Source.Key)] = (player, container + used);
                }
            if (!roots.TryGetValue(foe.Id, out MapObject? critter)) continue;
            // _ai_switch_weapons: the weapons it let go of keep their loads, and the one in its hand keeps what it fired.
            if (foe.HeldItemKey != null || foe.WeaponLoads.Count > 0)
            {
                foreach (var (key, weapon) in foe.WeaponLoads)
                    if (weapon.UsesAmmo) loads[(CurrentMap, key)] = (weapon.AmmoPid, weapon.Rounds);
                if (foe.HeldItemKey is string inHand && foe.Weapon is { UsesAmmo: true } current) loads[(CurrentMap, inHand)] = (current.AmmoPid, current.Rounds);
                continue;
            }
            if (critter.Inventory.FirstOrDefault(e => (e.Object.Header.Flags & InRightHand) != 0) is not { } held) continue;
            if (new[] { foe.Weapon, foe.PutAway }.FirstOrDefault(w => w is { UsesAmmo: true } && w.Pid == held.Object.Header.Pid) is { } gun)
                loads[(CurrentMap, held.Object.Key)] = (gun.AmmoPid, gun.Rounds);
        }
    }

    // Applying a fight: its reloads empty the carried stacks, its shots and reloads become the weapons' loads.
    private void CommitFightFirearms(CombatSession fight, CombatantState player, Dictionary<(int Map, string Key), (int AmmoPid, int Rounds)>? fightLoads)
    {
        foreach (CombatAmmo stack in player.Ammunition)
            if (AmmoByKey(stack.Key) is { } carried && CarriedRounds(carried) - stack.Rounds is int used and > 0) SpendRounds(carried, used);
        var loads = fightLoads ?? new Dictionary<(int Map, string Key), (int AmmoPid, int Rounds)>(_loads);
        SyncFightLoads(fight, loads);
        CommitFoeFirearms(fight, loads);
        CommitCompanionFirearms(fight, loads);
        _loads.Clear();
        foreach (var pair in loads) _loads[pair.Key] = pair.Value;
    }

    private void ResetFirearms() { _loads.Clear(); _fightLoads = null; _ammoDeficits.Clear(); }

    private SavedFirearms? CaptureFirearms()
    {
        var weapons = _loads.OrderBy(p => p.Key.Map).ThenBy(p => p.Key.Key, StringComparer.Ordinal)
            .Select(p => new SavedWeaponLoad(p.Key.Map, p.Key.Key, p.Value.AmmoPid, p.Value.Rounds)).ToArray();
        var ammo = _ammoDeficits.OrderBy(p => p.Key.Map).ThenBy(p => p.Key.Key, StringComparer.Ordinal)
            .Select(p => new SavedAmmoPool(p.Key.Map, p.Key.Key, p.Value.Player, p.Value.Container)).ToArray();
        return weapons.Length == 0 && ammo.Length == 0 ? null : new SavedFirearms(weapons.Length == 0 ? null : weapons, ammo.Length == 0 ? null : ammo);
    }

    // A source item of an area's containers or bodies, by key.
    private (string Owner, MapObject Source)? SourceItem(int map, string key)
    {
        if (!_areas.TryGetValue(map, out WorldArea? area)) return null;
        if (area.Items.DebugArsenalSource(key) is { } debug) return (ItemTransferSession.DebugArsenalOwner, debug);
        // A loose item lying on the MAP floor is its own owner (ItemTransferSession's floor items).
        if (area.Items.IsFloorItem(key) && area.Items.Source(key, key) is { } loose) return (key, loose);
        foreach (MapObject owner in area.Map.ObjectLayers.SelectMany(l => l.Objects))
            if (owner.Inventory.FirstOrDefault(e => e.Object.Key == key) is { } entry) return (owner.Key, entry.Object);
        return null;
    }

    // After the items are restored: each load is a weapon that takes ammunition, of a single unit, holding at most its
    // magazine of readable ammunition of its caliber; each pool is ammunition with partial tops inside one box.
    private void RestoreFirearms(SavedFirearms? saved)
    {
        ResetFirearms();
        if (saved == null) return;
        if (saved.Weapons is { Length: 0 } || saved.Ammo is { Length: 0 } || saved.Weapons == null && saved.Ammo == null)
            throw new InvalidDataException("Checkpoint firearms store their defaults explicitly.");
        foreach (SavedWeaponLoad load in saved.Weapons ?? Array.Empty<SavedWeaponLoad>())
        {
            if (load?.ItemKey == null || SourceItem(load.Map, load.ItemKey) is not { } found) throw new InvalidDataException("Checkpoint weapon load names no item.");
            var (owner, source) = found;
            bool possible = _areas[load.Map].Items.PrototypeOf(source) is { Type: 0, Subtype: WeaponPrototypeData.Subtype } prototype
                && WeaponPrototypeData.Read(prototype) is { AmmoCapacity: > 0 } data && _areas[load.Map].Items.Balance(owner, load.ItemKey) is { Original: 1 }
                && load.Rounds >= 0 && load.Rounds <= data.AmmoCapacity && (load.Rounds == 0 || AmmoData(load.Map, load.AmmoPid)?.Caliber == data.Caliber);
            if (!possible || !_loads.TryAdd((load.Map, load.ItemKey), (load.AmmoPid, load.Rounds))) throw new InvalidDataException("Checkpoint weapon load is not possible.");
        }
        foreach (SavedAmmoPool pool in saved.Ammo ?? Array.Empty<SavedAmmoPool>())
        {
            // Ammunition a critter found and stored with it: its partial top box, inside one box of a stack still there.
            if (pool?.ItemKey?.StartsWith("stored:", StringComparison.Ordinal) == true)
            {
                StoredItem? row = _areas.TryGetValue(pool.Map, out WorldArea? storedArea)
                    ? storedArea.Items.Stored.FirstOrDefault(r => StoredKey(pool.Map, r) == pool.ItemKey && r.Quantity > 0) : null;
                int storedBox = row != null && storedArea!.Items.Source(row.OwnerKey, row.ItemKey) is { } storedSource ? Box(pool.Map, storedSource) : 0;
                if (storedBox == 0 || pool.PlayerDeficit != 0 || pool.ContainerDeficit <= 0 || pool.ContainerDeficit >= storedBox
                    || !_ammoDeficits.TryAdd((pool.Map, pool.ItemKey), (0, pool.ContainerDeficit)))
                    throw new InvalidDataException("Checkpoint stored ammunition pool is not possible.");
                continue;
            }
            if (pool?.ItemKey == null || SourceItem(pool.Map, pool.ItemKey) is not { } found) throw new InvalidDataException("Checkpoint ammunition pool names no item.");
            var (owner, source) = found;
            int box = Box(pool.Map, source);
            bool possible = box > 0 && _areas[pool.Map].Items.Balance(owner, pool.ItemKey) is { } balance
                && pool.PlayerDeficit >= 0 && pool.PlayerDeficit < box && (balance.Carried > 0 || pool.PlayerDeficit == 0)
                && pool.ContainerDeficit >= 0 && pool.ContainerDeficit <= box * Math.Max(1, balance.Remaining) && (balance.Remaining > 0 || pool.ContainerDeficit == 0);
            if (!possible || !_ammoDeficits.TryAdd((pool.Map, pool.ItemKey), (pool.PlayerDeficit, pool.ContainerDeficit)))
                throw new InvalidDataException("Checkpoint ammunition pool is not possible.");
        }
    }
}
