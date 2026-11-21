using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _overwatchHudTest;

    private sealed class OverwatchHudRandom : ICombatRandom
    {
        public bool Hit { get; set; }
        public int Between(int min, int max) => Hit ? min : Math.Clamp(90, min, max);
    }

    private async Task CheckOverwatchHud()
    {
        if (_campaign == null || _layout == null || _travel == null || _directory == null)
            throw new InvalidDataException("Overwatch HUD test requires original Temple data.");
        var world = _campaign;
        var nav = world.Current.Doors.Navigation(_elevation);
        var traps = world.Traps.Select(row => row.Trap).Where(trap => trap.Elevation == _elevation).ToArray();
        bool Free(int hex) => nav.Walkable(hex) && !nav.IsExit(hex)
            && traps.All(trap => FalloutGrid.Distance(trap.Tile, hex) > trap.Radius);
        var route = (from foe in _layout.Objects
                     where foe.Source.Header.Elevation == _elevation && WorldSession.EncounterPids.Contains(foe.Source.Header.Pid)
                         && _bodies.ContainsKey(foe.Source.Key)
                     let start = foe.Source.Header.Tile
                     from origin in Neighbors(start).Where(Free)
                     from step in Neighbors(start).Where(Free)
                     where FalloutGrid.Distance(origin, step) == 1
                     from end in Neighbors(step).Where(Free)
                     where end != origin && end != start
                     select (foe.Source.Key, origin, step, end)).First();

        var data = new GameData(_directory);
        var catalog = new PrototypeCatalog(new ResourceCatalog(data.Read));
        var gun = WeaponPrototypeData.Read(catalog.Get(8));
        var ammo = AmmoPrototypeData.Read(catalog.Get(29));
        var weapon = CombatWeapon.Primary("Pistola 10mm", gun, ammo, gun.AmmoCapacity);
        var anchor = _travel.Location with { Hex = route.origin };
        _travel.Arrive(anchor);
        _combatWeapon = NamedWeapon(weapon);
        var random = new OverwatchHudRandom();
        CombatSession fight = _combat = world.BeginCombat(new(anchor, new[] { route.Key }, "player"), weapon, random);
        CombatantState player = fight.Get("player"), foeState = fight.Get(route.Key);
        _walkerNode!.Position = CombatPoint(player, player.Hex);
        _hud.SetInspectionVisible(false);
        OpenCombatView("Teste do HUD de Overwatch");
        var hud = _hud.Modular;
        await ToSignal(GetTree().CreateTimer(.65), SceneTreeTimer.SignalName.Timeout);

        var button = (Button)hud.FindChild("HudOverwatch", true, false);
        Assert(button.IsVisibleInTree() && !button.Disabled && hud.ContainsScreenPoint(button.GetGlobalRect().GetCenter()),
            "A loaded weapon must enable Overwatch in a region that consumes world clicks.");
        int beforeAp = player.ActionPoints, beforeAmmo = player.Weapon.Rounds;
        button.EmitSignal(BaseButton.SignalName.Pressed);
        Assert(_overwatchWindow is { Visible: true }, "The actual HUD button did not open the arc picker.");
        using (var space = new InputEventKey { Pressed = true, PhysicalKeycode = Key.Space }) _UnhandledInput(space);
        var endTurn = (Control)hud.FindChild("HudEndTurn", true, false);
        Vector2 pointer = endTurn.GetGlobalRect().GetCenter();
        foreach (bool down in new[] { true, false })
        {
            using var click = new InputEventMouseButton
            {
                Position = pointer, GlobalPosition = pointer, ButtonIndex = MouseButton.Left, Pressed = down,
                ButtonMask = down ? MouseButtonMask.Left : 0
            };
            GetTree().Root.PushInput(click, true);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        Assert(fight.Active == player && player.ActionPoints == beforeAp && _overwatchWindow?.Visible == true,
            "World combat inputs or HUD clicks leaked through the arc picker.");
        _overwatchWindow!.EmitSignal(AcceptDialog.SignalName.Canceled);
        Assert(_overwatchWindow == null && fight.Active == player && player.ActionPoints == beforeAp
            && player.Weapon.Rounds == beforeAmmo, "Canceling the arc picker changed combat.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        button.EmitSignal(BaseButton.SignalName.Pressed);
        var dialog = _overwatchWindow!;
        var direction = (OptionButton)dialog.FindChild("OverwatchDirection", true, false);
        int face = OriginalStraightPath.RotationTo(player.Hex, route.step);
        direction.Select(face);
        direction.EmitSignal(OptionButton.SignalName.ItemSelected, face);
        var angle = (OptionButton)dialog.FindChild("OverwatchAngle", true, false);
        angle.Select(0);
        angle.EmitSignal(OptionButton.SignalName.ItemSelected, 0);
        int cost = CombatSession.AttackCost(player, HitLocation.Uncalled);
        Assert(((Label)dialog.FindChild("OverwatchReserve", true, false)).Text.Contains($"{cost} AP", StringComparison.Ordinal)
            && dialog.Selection == new OverwatchArc(face, 60), "The arc picker did not preview the real AP reservation.");
        dialog.EmitSignal(AcceptDialog.SignalName.Confirmed);
        Assert(fight.Active == foeState && player.ActionPoints == beforeAp - cost && player.Weapon.Rounds == beforeAmmo
            && button.Disabled, "Arming must pass the turn and keep the loaded round.");
        Assert(fight.Log.OfType<OverwatchArmed>().Single().Arc == new OverwatchArc(face, 60)
            && fight.ReservedOverwatchActionPoints(player) == cost
            && _hud.InitiativeBar.SlotButtonFor(player.Id)?.TooltipText.Contains("Overwatch", StringComparison.Ordinal) == true,
            "The initiative HUD did not show the active watch.");

        _forceCombatAnimation = true;
        var movement = fight.Execute(CombatActionProposal.MoveAlong(foeState.Id, new[] { route.step, route.end }));
        ApplyCombatResult(movement);
        Assert(movement.Events.OfType<OverwatchTriggered>().Single().TargetHex == route.step
            && player.Weapon.Rounds == beforeAmmo - 1 && foeState.Hex == route.end
            && fight.ReservedOverwatchActionPoints(player) == null
            && hud.LogText.Contains("disparou em reação", StringComparison.Ordinal),
            "The enemy's first step must fire once, update the log and clear the active watch.");
        Vector3 reactionPoint = CombatPoint(foeState, route.step);
        Node3D body = CombatNode(foeState)!;
        bool showedReactionHex = false;
        ulong started = Time.GetTicksMsec();
        while (CombatAnimationBlocksInput && Time.GetTicksMsec() - started < 10000)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            showedReactionHex |= body.Position.DistanceTo(reactionPoint) < .01f;
        }
        Assert(showedReactionHex && !CombatAnimationBlocksInput && body.Position.DistanceTo(CombatPoint(foeState, route.end)) < .01f,
            "The creature must pause at the reaction hex before completing the animated path.");

        ApplyCombatResult(fight.Execute(CombatActionProposal.EndTurn(foeState.Id)));
        if (fight.Active == foeState) ApplyCombatResult(fight.Execute(CombatActionProposal.EndTurn(foeState.Id)));
        Assert(fight.Active == player, "The player did not get another turn to arm a fatal reaction.");
        ApplyCombatResult(fight.Execute(CombatActionProposal.Overwatch(player.Id, new(face, 60))));
        random.Hit = true;
        foeState.HitPoints = 1;
        var fatal = fight.Execute(CombatActionProposal.Move(foeState.Id, route.step));
        ApplyCombatResult(fatal);
        Assert(fatal.Events.OfType<OverwatchTriggered>().Single().TargetHex == route.step
            && fight.Turn.Over && _combat == fight && CombatAnimationBlocksInput,
            "The fatal shot canceled the presentation as soon as the fight ended.");
        showedReactionHex = false;
        started = Time.GetTicksMsec();
        while (_combat != null && Time.GetTicksMsec() - started < 10000)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            showedReactionHex |= _combat == fight && body.Position.DistanceTo(reactionPoint) < .01f;
        }
        Assert(showedReactionHex && _combat == null && world.IsDefeated(world.CurrentMap, foeState.Id),
            "The fatal shot must present the step and then commit the defeat.");
        _forceCombatAnimation = false;
        GD.Print("REA001_OVERWATCH_HUD_OK: modal input, AP reserve, initiative marker, animated reaction and fatal shot.");
    }
}
