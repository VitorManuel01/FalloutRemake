using System;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;

namespace FalloutRemake.Runtime;

/// <summary>
/// KLA-001 slice 36: the Mall's Nuka-Cola machine (the pinned RPU zinuke.int), run natively from its bytecode, since its
/// missile branch animates a map object the dialogue subset does not run. Its locals: 0 the stock, 1 the next restock tick,
/// 2 the set-up flag.
/// <list type="bullet">
/// <item>map_enter_p_proc (@1288): when game_time passed LVAR 1, a stock under 30 becomes random(15, 30), and LVAR 1 becomes
/// game_time + 6048000 x random(1, 7) (1 to 7 weeks).</item>
/// <item>use_obj_on_p_proc (@914), with caps (PID 41) only: with stock, LVAR 0 - 1, item_caps_adjust(source, -1) and msg 101;
/// do_check(source, Luck, 0): passed, msg 102 and a Nuka-Cola (PID 106) into the inventory; failed, the bottle flies
/// (checkHit @1534): do_check(source, Agility, 0) passed is a dodge (msg 104) and the bottle lands three hexes past the
/// dude, away from the machine; failed, "Dooohhhh!" (msg 103), critter_dmg(source, random(1, 2)) and the bottle lands on
/// the dude's hex (timed_event_p_proc @2194 puts PID 106 there). Without stock, msg 106.</item>
/// </list>
/// </summary>
internal static class KlamathNuka
{
    internal const string Program = "scripts/zinuke.int";
    internal const int Size = 2312, List = 1273, CapsPid = 41, NukaColaPid = 106, Stock = 0, Restock = 1, Week = 6048000;
    internal const string Hash = "E868906929E126CAB01293375B6C58EF7B5B630AB10614898B68E9BF72FBC510";
}

public sealed partial class WorldSession
{
    private MapObject? KlamathNukaMachine(string key)
    {
        if (CurrentMap != PrologueWorldMap.Mall || ScriptProfile() is null) return null;
        MapObject? machine = Current.Map.FindObject(key);
        return machine is { Header.Sid: >= 0 } && machine.Header.Pid >> 24 == 2
            && Current.Map.FindScriptBinding(machine.Header.Sid)?.Program is { Path: KlamathNuka.Program, Size: KlamathNuka.Size, Sha256: KlamathNuka.Hash }
            ? machine : null;
    }

    private MapObject? KlamathNukaMachineOnMap() => CurrentMap == PrologueWorldMap.Mall
        ? Current.Map.AllObjects.FirstOrDefault(o => KlamathNukaMachine(o.Key) != null) : null;

    private int NukaLocal(MapObject machine, int index) => LocalBlock(CurrentMap, machine.Header.Sid)?.ElementAtOrDefault(index) ?? 0;
    private void SetNukaLocal(MapObject machine, int index, int value)
    {
        int[] block = (LocalBlock(CurrentMap, machine.Header.Sid) ?? throw new InvalidOperationException("The Nuka-Cola machine has no locals.")).ToArray();
        block[index] = value;
        _scriptLocals[(CurrentMap, machine.Header.Sid)] = block;
    }

    // map_enter_p_proc: the restock (its game_time < 0 set-up branch never runs).
    private void RunNukaRestock()
    {
        if (KlamathNukaMachineOnMap() is not { } machine || _gameTime <= NukaLocal(machine, KlamathNuka.Restock)) return;
        if (NukaLocal(machine, KlamathNuka.Stock) < 30) SetNukaLocal(machine, KlamathNuka.Stock, ScriptRandom(15, 30));
        SetNukaLocal(machine, KlamathNuka.Restock, (int)Math.Min(int.MaxValue, _gameTime + (long)KlamathNuka.Week * ScriptRandom(1, 7)));
    }

    /// <summary>Bottles left in the Mall's Nuka-Cola machine (LVAR 0), or null off the Mall.</summary>
    public int? NukaStock => KlamathNukaMachineOnMap() is { } machine ? NukaLocal(machine, KlamathNuka.Stock) : null;

    private SceneryItemUse UseNukaMachine(MapObject machine, CarriedItem item)
    {
        string Msg(int id) => ScriptProfile()!.Message(KlamathNuka.List, id);
        if (item.Source.Header.Pid != KlamathNuka.CapsPid) return new(SceneryItemUseStatus.Ready, Array.Empty<string>());
        int stock = NukaLocal(machine, KlamathNuka.Stock);
        if (stock <= 0) return new(SceneryItemUseStatus.Ready, new[] { Msg(106) });
        // item_caps_adjust(source, -1): script-given caps first, then collected ones, in key order (as a talk's payment).
        var cap = Areas.SelectMany(a => a.Items.Carried.Where(c => c.Source.Header.Pid == KlamathNuka.CapsPid && c.Quantity > 0).Select(c => (Area: a, Item: c)))
            .OrderBy(c => c.Area.Items.IsScriptGrant(c.Item.Source.Key) ? 0 : 1).ThenBy(c => c.Item.Source.Key, StringComparer.Ordinal).FirstOrDefault();
        if (cap.Area == null || !cap.Area.Items.TakeForScript(cap.Item.Source.Key, 1)) return new(SceneryItemUseStatus.NoItem, Array.Empty<string>());
        SetNukaLocal(machine, KlamathNuka.Stock, stock - 1);
        var lines = new System.Collections.Generic.List<string> { Msg(101) };
        Prototype proto = ItemPrototype(CurrentMap, KlamathNuka.NukaColaPid) ?? throw new InvalidOperationException("Nuka-Cola has no prototype.");
        bool Check(int stat) => ScriptRandom(1, 10) <= Sheet.Effective.ToArray()[stat];
        if (Check(6))
        {
            lines.Add(Msg(102));
            Current.Items.GrantScriptItem(machine.Key, CreatedItem(CurrentMap, machine, proto), proto, 1);
            return new(SceneryItemUseStatus.Ready, lines.ToArray());
        }
        int landing;
        if (Check(5))
        {
            lines.Add(Msg(104));
            landing = OriginalPathfinder.TileInDirection(Location.Hex, OriginalStraightPath.RotationTo(machine.Header.Tile, Location.Hex), 3);
        }
        else
        {
            lines.Add(Msg(103));
            _playerDamage = Math.Min(MaxHitPoints, _playerDamage + ScriptRandom(1, 2));
            landing = Location.Hex;
        }
        Current.Items.SpawnScriptItem(SpawnedItem($"grant:script:{CurrentMap}:spawn:{KlamathNuka.NukaColaPid}", CurrentMap, proto), proto, 1,
            Location with { Hex = landing });
        return new(SceneryItemUseStatus.Ready, lines.ToArray(), Died: HitPoints <= 0);
    }
}
