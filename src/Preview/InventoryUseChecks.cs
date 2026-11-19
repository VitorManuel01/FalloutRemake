using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    /// <summary>
    /// Consumables in the classic inventory, as the original takes them: the item's action menu "use", or dropping it on the
    /// character. In a fight they go through UseHealing (HealingUsed in the log); outside, through the world (one unit consumed).
    /// </summary>
    private async Task CheckInventoryConsumables()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? quickBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters, walking = _walkMode;
        ulong? seed = _combatSeed;
        CarriedItem Powder() => _campaign!.Carried.First(c => c.Source.Header.Pid == HealingDrugProfile.Pid);
        long Powders() => _campaign!.Carried.Where(c => c.Source.Header.Pid == HealingDrugProfile.Pid).Sum(c => (long)c.Quantity);
        try
        {
            _checkingNavigation = true; _combatEncounters = false;
            StartWithCharacter(PlayerCharacter.Neutral);
            foreach (DebugGrantableItem grant in _campaign.DebugGrantableItems().Where(g => g.Pid == HealingDrugProfile.Pid))
                _campaign.DebugGrantItem(grant.OwnerKey, grant.ItemKey, grant.Quantity);
            AssertF(Powders() >= 2, $"Consumables: the Temple's containers did not give 2 Healing Powders ({Powders()}).");

            // A non-consumable offers no "use": the spear.
            OpenBag(); await FramesF();
            CarriedItem spear = _campaign.Carried.First(c => c.Source.Header.Pid == SpearPid);
            _bag!.OpenActionMenu(spear, new Vector2(200, 200)); await FramesF();
            var menu = _bag.FindChild("InventoryActionMenu", true, false) as PopupMenu ?? throw new InvalidDataException("Consumables: no inventory action menu.");
            AssertF(menu.Visible && menu.IsItemDisabled(menu.GetItemIndex(PlayerBagWindow.ActionUse)), "Consumables: the spear's action menu offers 'use'.");
            _bag.ChooseAction(spear, PlayerBagWindow.ActionCancel);
            var body = _bag.FindChild("InventoryDropBody", true, false) as InventoryDragSurface ?? throw new InvalidDataException("Consumables: no drop target on the character.");
            Variant DragOf(CarriedItem item)
            {
                // Bag rows carry their key as metadata (Godot renames same-named siblings); a wielded item drags from its hand.
                var surfaces = _bag!.FindChildren("*", "", true, false).OfType<InventoryDragSurface>().ToArray();
                if (surfaces.FirstOrDefault(s => s.HasMeta("item_key") && s.GetMeta("item_key").AsString() == PlayerBagWindow.RowKey(item)) is { } sprite)
                    return sprite.DragData!();
                return surfaces.Where(d => d.Name.ToString() is "InventoryDropleft" or "InventoryDropright").Select(d => d.DragData?.Invoke() ?? default)
                    .FirstOrDefault(v => v.VariantType != Variant.Type.Nil && InventoryDragData.Read(v, v.AsGodotDictionary()["context"].AsString(), out _, out string key) && key == PlayerBagWindow.RowKey(item));
            }
            Variant spearDrag = DragOf(spear);
            AssertF(spearDrag.VariantType != Variant.Type.Nil, $"Consumables: the spear cannot be dragged from the bag or a hand (visible={_bag.Visible}, rows={_bag.RowCount}, "
                + $"keys=[{string.Join(",", _bag.FindChildren("*", "", true, false).OfType<InventoryDragSurface>().Select(d => d.HasMeta("item_key") ? d.GetMeta("item_key").AsString() : d.Name.ToString()))}], spear={PlayerBagWindow.RowKey(spear)}).");
            AssertF(!body._CanDropData(Vector2.Zero, spearDrag), "Consumables: the character accepted the spear as a consumable.");
            CloseBag();

            // In a fight: hurt by the ant, the action menu's "use" heals through UseHealing.
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key); FinishDoorAnimations();
            PreviewObject ant = _layout.Objects.Where(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == _elevation && !_campaign.IsDefeated(_campaign.CurrentMap, o.Source.Key))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _walker!.CurrentHex)).First();
            long granted = Powders();
            _combatSeed = 5;
            StartCombat(new CombatEncounter(_campaign.Location, new[] { ant.Source.Key }, ant.Source.Key));
            CombatSession fight = _combat!;
            CombatantState dude = fight.Get("player");
            for (int guard = 0; guard < 300 && !fight.Turn.Over && (dude.HitPoints >= dude.Stats.MaxHitPoints || fight.Active?.IsPlayer != true); guard++)
            {
                await FramesF(1);
                if (CombatAnimationBlocksInput) continue;
                if (fight.Active?.IsPlayer == true) ApplyCombatResult(fight.Execute(CombatActionProposal.EndTurn("player"))); else RunEnemyTurn();
            }
            await WaitWhileF(() => CombatAnimationBlocksInput, 4000);
            AssertF(dude.HitPoints < dude.Stats.MaxHitPoints && fight.Active?.IsPlayer == true, "Consumables: the ant never hurt the player before the player's turn.");
            int hurt = dude.HitPoints, healsBefore = fight.Log.OfType<HealingUsed>().Count();
            OpenBag(); await FramesF();
            _bag!.OpenActionMenu(Powder(), new Vector2(200, 200)); await FramesF();
            menu = _bag.FindChild("InventoryActionMenu", true, false) as PopupMenu ?? throw new InvalidDataException("Consumables: no action menu in combat.");
            AssertF(!menu.IsItemDisabled(menu.GetItemIndex(PlayerBagWindow.ActionUse)), "Consumables: 'use' is disabled for Healing Powder in the player's turn.");
            _bag.ChooseAction(Powder(), PlayerBagWindow.ActionUse); await FramesF();
            AssertF(fight.Log.OfType<HealingUsed>().Count() == healsBefore + 1 && dude.HitPoints > hurt,
                $"Consumables: 'use' in combat did not heal through UseHealing (HP {hurt} -> {dude.HitPoints}).");
            CloseBag();

            // The ant bites again, then the fight is won keeping the wound; the dose taken in combat leaves the inventory.
            for (int guard = 0; guard < 300 && !fight.Turn.Over && dude.HitPoints >= dude.Stats.MaxHitPoints; guard++)
            {
                await FramesF(1);
                if (CombatAnimationBlocksInput) continue;
                if (fight.Active?.IsPlayer == true) ApplyCombatResult(fight.Execute(CombatActionProposal.EndTurn("player"))); else RunEnemyTurn();
            }
            await WaitWhileF(() => CombatAnimationBlocksInput, 4000);
            AssertF(!fight.Turn.Over && dude.Alive && dude.HitPoints < dude.Stats.MaxHitPoints, "Consumables: the player was not hurt again before the fight ended.");
            ApplyCombatEvents(fight.CheatKillHostiles());
            for (int i = 0; i < 400 && _combat != null; i++) { await FramesF(1); if (!CombatAnimationBlocksInput && _combat?.Turn.Over == true) FinishCombat(); }
            AssertF(_combat == null && _campaign.HitPoints < _campaign.MaxHitPoints, "Consumables: the fight did not end with the player hurt.");
            AssertF(Powders() == granted - 1, $"Consumables: the dose taken in combat did not leave the inventory ({granted} -> {Powders()}).");
            int before = _campaign.HitPoints;
            long powders = Powders();
            OpenBag(); await FramesF();
            body = _bag!.FindChild("InventoryDropBody", true, false) as InventoryDragSurface ?? throw new InvalidDataException("Consumables: no drop target on the character.");
            Variant drag = DragOf(Powder());
            AssertF(body._CanDropData(Vector2.Zero, drag), "Consumables: the character refused a Healing Powder outside combat.");
            body._DropData(Vector2.Zero, drag); await FramesF();
            AssertF(Powders() == powders - 1 && _campaign.HitPoints > before && _campaign.HitPoints <= _campaign.MaxHitPoints,
                $"Consumables: dropping the powder on the character did not take one dose (powders {powders} -> {Powders()}, HP {before} -> {_campaign.HitPoints}).");
            CloseBag();
            // The original PRO carries the PE -1 / +1 after 360 minutes that the profile applies, and both doses hold it now.
            AssertF(HealingDrugProfile.Matches(FalloutRemake.Import.DrugPrototypeData.Read(_campaign.InventoryPrototype(Powder().Map, Powder().Source)!)),
                "Consumables: the original Healing Powder PRO does not match the profile's PE penalty.");
            int basePe = _campaign.Character.Effective.Perception;
            AssertF(_campaign.Sheet.Effective.Perception == Math.Max(1, basePe - 2) && _campaign.DrugEvents.Count == 2,
                $"Consumables: two doses left PE at {_campaign.Sheet.Effective.Perception} (base {basePe}) with {_campaign.DrugEvents.Count} pending reversals.");
            GD.Print($"INVENTORY_CONSUMABLES_OK: PE {basePe} -> {_campaign.Sheet.Effective.Perception} for 360 min per dose; action menu 'use' healed in combat via UseHealing (HP {hurt} -> {dude.HitPoints}); dropping a Healing Powder on the character took one dose outside combat (HP {before} -> {_campaign.HitPoints}); the spear offers no use.");
        }
        finally
        {
            CloseBag();
            _checkingNavigation = checking; _combatEncounters = encounters; _combatSeed = seed;
            DiscardCombat();
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            if (quickBefore != null) File.WriteAllBytes(CheckpointPath, quickBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            if (_walkMode != walking) ToggleWalkMode();
            ResetWalker();
        }
    }
}
