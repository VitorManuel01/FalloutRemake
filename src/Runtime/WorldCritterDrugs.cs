using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using FalloutRemake.Import;
using FalloutRemake.Runtime.Combat;

namespace FalloutRemake.Runtime;

/// <summary>
/// Drug units critters of one area took in fights (optional, inside v14): they left the critters' MAP inventories, so a
/// load neither gives them back nor leaves them on the bodies.
/// </summary>
public sealed record SavedCritterDrugs([property: JsonRequired] int Map, [property: JsonRequired] ConsumedItem[] Rows);

public sealed partial class WorldSession
{
    // CE gDrugDescriptions: the addiction global dudeIsAddicted reads for each drug.
    internal static readonly (int Pid, string Global)[] AddictionGlobals =
    {
        (106, "GVAR_NUKA_COLA_ADDICT"), (87, "GVAR_BUFF_OUT_ADDICT"), (53, "GVAR_MENTATS_ADDICT"), (110, "GVAR_PSYCHO_ADDICT"),
        (48, "GVAR_RADAWAY_ADDICT"), (124, "GVAR_ALCOHOL_ADDICT"), (125, "GVAR_ALCOHOL_ADDICT"), (259, "GVAR_ADDICT_JET"),
    };

    /// <summary>
    /// CE dudeIsAddicted(pid): the drug's addiction global (by its vault13.gam name) is set; a drug outside the list, or a
    /// global the data does not name, is not.
    /// </summary>
    internal bool PlayerAddictedTo(int pid)
    {
        int index = Array.FindIndex(AddictionGlobals, a => a.Pid == pid);
        if (index < 0 || ScriptProfile()?.GlobalNames.TryGetValue(AddictionGlobals[index].Global, out int global) != true) return false;
        return GlobalValue(global) != 0;
    }

    /// <summary>
    /// What _ai_check_drugs reads of a map critter: every drug stack it carries (item subtype 2), in inventory order, with
    /// the units it still holds. A drug whose PRO cannot be read is left out.
    /// </summary>
    internal void EquipCarriedDrugs(CombatantState foe, int map, MapObject critter)
    {
        ArgumentNullException.ThrowIfNull(foe); ArgumentNullException.ThrowIfNull(critter);
        if (!_areas.TryGetValue(map, out WorldArea? area)) return;
        var drugs = new List<CombatDrug>();
        foreach (InventoryEntry entry in critter.Inventory)
        {
            if (area.Items.PrototypeOf(entry.Object) is not { Type: 0, Subtype: DrugPrototypeData.Subtype } prototype
                || area.Items.Balance(critter.Key, entry.Object.Key) is not { Remaining: > 0 and var remaining }) continue;
            try { drugs.Add(new CombatDrug(entry.Object.Key, DrugPrototypeData.Read(prototype), remaining)); }
            catch (InvalidDataException) { }
        }
        foe.CarriedDrugs = drugs;
    }

    // The units a fight's critters took are still in their inventories (nothing else took them meanwhile).
    private bool FoeDrugsValid(CombatSession fight) => fight.Combatants.Where(c => !c.PlayerControlled).All(c => c.CarriedDrugs.All(d =>
        d.Taken == 0 || Current.Items.Balance(c.Id, d.ItemKey) is { Remaining: var remaining } && remaining >= d.Taken));

    // Applying a fight: the drugs its critters took leave their inventories.
    private void CommitFoeDrugs(CombatSession fight)
    {
        foreach (CombatantState foe in fight.Combatants.Where(c => !c.PlayerControlled))
            foreach (CombatDrug drug in foe.CarriedDrugs.Where(d => d.Taken > 0))
                if (!Current.Items.UseByCritter(foe.Id, drug.ItemKey, drug.Taken))
                    throw new InvalidOperationException("A drug a critter took is no longer in its inventory.");
    }

    private SavedCritterDrugs[]? CaptureCritterDrugs()
    {
        var rows = Areas.Select(a => new SavedCritterDrugs(a.Map.Prefix.Header.MapIndex, a.Items.CaptureCritterUsed())).Where(r => r.Rows.Length > 0).ToArray();
        return rows.Length == 0 ? null : rows;
    }

    private void RestoreCritterDrugs(SavedCritterDrugs[]? saved)
    {
        var seen = new HashSet<int>();
        foreach (SavedCritterDrugs row in saved ?? Array.Empty<SavedCritterDrugs>())
        {
            if (row?.Rows == null || !seen.Add(row.Map) || !_areas.TryGetValue(row.Map, out WorldArea? area))
                throw new InvalidDataException("Checkpoint critter drugs name an unknown or repeated area.");
            area.Items.RestoreCritterUsed(row.Rows);
        }
    }
}
