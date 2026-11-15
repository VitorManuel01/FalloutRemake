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
    private bool _modularHudTest;
    private async Task CheckModularHud()
    {
        if (_campaign == null || _layout == null || _mapCatalog == null) throw new InvalidDataException("HUD QA needs the live original map.");
        _checkingNavigation = true;
        _hud.SetInspectionVisible(false);
        RefreshModularHud();
        void Press(string name)
        {
            if (_hud.FindChild(name, true, false) is not BaseButton button || button.Disabled)
                throw new InvalidDataException("Missing/disabled HUD action: " + name);
            button.EmitSignal(BaseButton.SignalName.Pressed);
        }
        void Assert(bool valid, string reason) { if (!valid) throw new InvalidDataException(reason); }
        void Leds(int expected)
        {
            int actual = Enumerable.Range(1, 10).Count(i => ((TextureRect)_hud.FindChild($"ActionPoint{i}", true, false)).Texture.ResourcePath.EndsWith("_on_USE_THIS.png"));
            Assert(actual == Math.Clamp(expected, 0, 10), $"Live AP {expected} differs from {actual} lit lenses.");
        }
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Assert(!_hud.Modular.HatchOpen && !_hud.InspectionVisible, "Exploration must start with the hatch closed and inspection hidden.");
        Assert(_hud.Modular.ScreenRect.End.Y <= GetViewport().GetVisibleRect().Size.Y + 1, "HUD exceeds the viewport.");
        Assert(_hud.MouseOverPanelAt(_hud.Modular.ScreenRect.GetCenter()) && !_hud.MouseOverPanelAt(new(30, 100)), "HUD/world input bounds overlap.");
        Leds(_campaign.PlayerStats().MaxActionPoints);
        if (_capture != null) await Capture(_capture);
        foreach (string action in new[] { "HudMenu", "HudMap", "HudPip", "HudSkilldex" })
        {
            Press(action);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Assert(_modularWindow?.Visible == true && InspectorOpen, action + " did not open an embedded modal.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, action + ".png"));
            Assert(_modularWindow!.Size.Y <= GetViewport().GetVisibleRect().Size.Y, action + $" exceeds viewport height: {_modularWindow.Size}.");
            CloseModularWindow();
        }
        Press("HudCharacter"); Assert(_skillSheet?.Visible == true, "CHA did not open the live character sheet."); CloseSkillSheet();
        Press("HudInventory"); Assert(_bag?.Visible == true, "INV did not open the player inventory."); CloseBag();
        Hand originalHand = _campaign.ActiveHand;
        Press("HudAttackMode"); Assert(_campaign.ActiveHand != originalHand, "The red attack button did not cycle the available bare-handed attack.");
        Press("HudAttackMode"); Assert(_campaign.ActiveHand == originalHand, "The red attack button did not restore the original bare-handed attack.");
        Press("HudSwapHand"); Assert(_campaign.ActiveHand != originalHand, "Swap did not change the live active hand.");
        Press("HudSwapHand"); Assert(_campaign.ActiveHand == originalHand, "Second swap did not restore the hand.");
        GD.Print("MODULAR_HUD_ACTIONS_OK: INV/Menu/MAP/CHA/PIP/hand/Skilldex use live callbacks and modal input blocking.");
        byte[] before = CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256));
        var location = _campaign.Location;
        try
        {
            var creature = _layout.Objects.Where(o => o.Kind == PreviewKind.Critter && WorldSession.EncounterPids.Contains(o.Source.Header.Pid))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _campaign.Location.Hex)).First();
            StartCombat(new CombatEncounter(_campaign.Location, new[] { creature.Source.Key }, "player"));
            var player = _combat!.Get("player");
            RefreshModularHud(); Leds(player.ActionPoints);
            Assert(_hud.Modular.HatchOpen, "The live encounter did not open the hatch.");
            await ToSignal(GetTree().CreateTimer(.6), SceneTreeTimer.SignalName.Timeout);
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "combat-open.png"));
            int ap = player.ActionPoints;
            Press("HudInventory");
            Assert(_combat.InventoryOpen && player.ActionPoints == ap - CombatSession.InventoryCost(player), "INV bypassed the live combat AP cost.");
            CloseBag(); RefreshModularHud(); Leds(player.ActionPoints);
            Assert(_hud.CombatLogText.Length > 0, "Combat event did not reach the log.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "combat-spent.png"));
            while (player.ActionPoints > 0)
            {
                int target = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(player.Hex, d) ?? -1).FirstOrDefault(hex => hex >= 0
                    && _combat.Preview(CombatActionProposal.Move(player.Id, hex)).Status == CombatActionStatus.Ready, -1);
                if (target < 0) break;
                ApplyCombatResult(_combat.Execute(CombatActionProposal.Move(player.Id, target)));
                RefreshModularHud(); Leds(player.ActionPoints);
            }
            Assert(player.ActionPoints == 0, "Could not spend remaining AP through live moves.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "combat-empty.png"));
            Press("HudEndTurn");
            Assert(_combat.Turn.ActiveId != player.Id || _combat.Turn.Round > 1, "TURN did not advance the live turn.");
            GD.Print("MODULAR_HUD_COMBAT_OK: hatch opens; inventory and moves extinguish all ten lenses by real AP; TURN advances combat.");
        }
        finally
        {
            CloseBag(); DiscardCombat(); RefreshModularHud();
            _campaign.Current.Travel.Arrive(location);
            Assert(before.SequenceEqual(CheckpointFile.Encode(_campaign.Capture(_mapCatalog.Source.Sha256))), "HUD QA mutated the campaign checkpoint.");
            BuildWorld();
        }
        await ToSignal(GetTree().CreateTimer(.4), SceneTreeTimer.SignalName.Timeout);
        Assert(!_hud.Modular.HatchOpen, "Abandoning combat did not close the hatch.");
        GD.Print("MODULAR_HUD_TEST_OK: exploration restored, checkpoint unchanged.");
    }
}
