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
    private bool _debugArsenalTest, _pistolPresentationTest, _firearmBurstTest;
    private int _firearmTestPid = Pistol10mmPid;

    private async Task CheckDebugArsenal()
    {
        int pistolPid = _firearmTestPid;
        WorldSession world = _campaign!;
        long originalCount = world.CarriedCount;
        Assert(!world.Carried.Any(i => i.OwnerKey == ItemTransferSession.DebugArsenalOwner), "Debug stock is already carried on a new game.");
        Assert(world.Current.Items.Owner(ItemTransferSession.DebugArsenalOwner) == null, "The arsenal is exposed as a world container.");
        _debugCheatsEnabled = true;
        ToggleDebugPanel();
        var weapons = HudNode<OptionButton>("DebugArsenalWeapons");
        Assert(Enumerable.Range(0, weapons.ItemCount).Select(weapons.GetItemId)
            .SequenceEqual(new[] { SpearPid }.Concat(FirearmPack.Keys)), "F10 does not list the firearm pack by RPU PID.");
        foreach (var profile in FirearmPack.Values)
        {
            Assert(ActorScene(profile.Model) != null && ResourceLoader.Exists(profile.Fire(0))
                && (profile.ReloadSounds ?? new[] { "MagIn" }).All(cue => ResourceLoader.Exists(profile.Audio(cue))),
                $"Missing imported model or audio for RPU PID {profile.Pid}.");
        }
        Assert(!HudNode<Control>("DebugTrainingTargets").Visible, "Training targets are visible outside Klamath.");

        HudNode<Button>("DebugGrantWeapon").EmitSignal(BaseButton.SignalName.Pressed);
        Assert(world.CarriedCount == originalCount + 1 && world.Carried.Any(i => i.Source.Header.Pid == SpearPid
            && i.OwnerKey == ItemTransferSession.DebugArsenalOwner), "F10 did not grant a separate spear.");
        int pistolIndex = Enumerable.Range(0, weapons.ItemCount).Single(i => weapons.GetItemId(i) == pistolPid);
        weapons.Select(pistolIndex);
        weapons.EmitSignal(OptionButton.SignalName.ItemSelected, pistolIndex);
        HudNode<Button>("DebugGrantWeapon").EmitSignal(BaseButton.SignalName.Pressed);
        HudNode<Button>("DebugGrantAmmo").EmitSignal(BaseButton.SignalName.Pressed);
        var pistol = world.Carried.Single(i => i.Source.Header.Pid == pistolPid);
        var load = world.WeaponLoad(pistol.Map, pistol.Source);
        var ammo = world.Carried.Single(i => i.Source.Header.Pid == load.AmmoPid);
        Assert(load.Rounds > 0 && world.CarriedRounds(ammo) > 0 && world.DebugGrantArsenalWeapon(pistolPid) == ItemTakeStatus.Empty,
            "The pistol's loaded magazine, reserve ammo or one-copy stock is incorrect.");
        HandStatus wield = world.Wield(pistol, Hand.Right, false);
        Assert(wield == HandStatus.Ready, $"The arsenal pistol cannot be equipped ({wield}).");
        world.SetActiveHand(Hand.Right);

        HudNode<Button>("DebugTravelToTraining").EmitSignal(BaseButton.SignalName.Pressed);
        Assert(world.CurrentMap == PrologueWorldMap.Downtown, "The training shortcut did not reach Klamath Downtown.");
        var targets = HudNode<OptionButton>("DebugTrainingTargets");
        Assert(targets.Visible && targets.ItemCount >= 2, "Klamath does not list several eligible residents.");
        var nearby = world.DebugKlamathTrainingTargets().First(npc => Enumerable.Range(0, 6)
            .Select(d => FalloutGrid.Neighbor(npc.Header.Tile, d))
            .Any(h => h is int hex && _navigation!.Walkable(hex) && !_navigation.IsExit(hex)));
        int stand = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(nearby.Header.Tile, d))
            .First(h => h is int hex && _navigation!.Walkable(hex) && !_navigation.IsExit(hex))!.Value;
        Assert(DebugTeleportToMap(PrologueWorldMap.Downtown, hex: stand), "Could not stand near the training target.");
        int targetIndex = Enumerable.Range(0, targets.ItemCount).Single(i => targets.GetItemMetadata(i).AsString() == nearby.Key);
        targets.Select(targetIndex);
        if (_pistolPresentationTest)
        {
            _checkingNavigation = _forceCombatAnimation = true;
            _hud.SetInspectionVisible(false);
            await CheckPistolStowed(pistol);
        }
        _combatSeed = 2026;
        HudNode<Button>("DebugStartTraining").EmitSignal(BaseButton.SignalName.Pressed);
        CombatSession fight = _combat ?? throw new InvalidDataException("Starting the training did not open a combat session.");
        Assert(fight.Active?.Id == "player" && fight.Get(nearby.Key).Alive && _bodies.ContainsKey(nearby.Key)
            && fight.Get("player").Weapon.Pid == pistolPid && _debugPanel?.Visible == false,
            "The live fight did not start with the chosen resident, the equipped pistol and the player's turn.");
        Assert(world.DebugGrantArsenalAmmo(pistolPid) == ItemTakeStatus.Unavailable, "Training allowed weapon or ammo grants during combat.");
        if (_pistolPresentationTest) await CheckPistolDrawn(nearby.Key);

        int spent = 1;
        if (_firearmBurstTest)
            spent = await CheckFirearmBurst(fight, nearby.Key, load.Rounds);
        else
        {
            var shot = fight.Execute(CombatActionProposal.Attack("player", nearby.Key));
            Assert(shot.Status == CombatActionStatus.Ready && shot.Events.OfType<AmmoSpent>().Any(e => e.Left == load.Rounds - 1),
                $"The combat shot did not spend a round ({shot.Status}).");
            ApplyCombatResult(shot);
            if (_pistolPresentationTest)
            {
                await CheckPistolFireAndReload(fight, load.Rounds);
                spent = 0;
            }
        }
        if (!fight.Turn.Over) HudNode<Button>("DebugKillHostiles").EmitSignal(BaseButton.SignalName.Pressed);
        for (int i = 0; i < 400 && _combat != null; i++)
        {
            await FramesF(1);
            if (!CombatAnimationBlocksInput && _combat?.Turn.Over == true) FinishCombat();
        }
        Assert(_combat == null && world.IsDefeated(PrologueWorldMap.Downtown, nearby.Key)
            && world.DebugKlamathTrainingTargets().All(o => o.Key != nearby.Key), "The defeated resident did not leave the list.");
        if (_pistolPresentationTest) await CheckLeftPistolDraw(pistol);

        var data = GetOrLoadGameData(_directory!);
        var catalog = _mapCatalog!;
        WorldCheckpoint checkpoint = world.Capture(catalog.Source.Sha256);
        WorldSession restored = WorldSession.Restore(id => catalog.Load(data, id), PrologueWorldMap.CampaignMaps,
            checkpoint, catalog.Source.Sha256, initialMap: world.InitialMap, runtimePrototype: _runtimePrototypes!.Get,
            premade: path => CharacterFile.Read(data.Read(path)), aiPackets: _aiPackets,
            trapProfile: map => TrapProfile(map, data.Read), scriptProfile: () => ScriptDialogueProfile.Create(data));
        Assert(restored.CurrentMap == PrologueWorldMap.Downtown && restored.IsDefeated(PrologueWorldMap.Downtown, nearby.Key)
            && restored.PlayerWeapon().Pid == pistolPid && restored.WeaponLoad(pistol.Map, pistol.Source).Rounds == load.Rounds - spent
            && restored.CarriedRounds(restored.Carried.Single(i => i.Source.Key == ammo.Source.Key)) == world.CarriedRounds(ammo),
            "Checkpoint restore lost the equipped pistol, spent round, ammo box or training outcome.");
        GD.Print($"DEBUG_ARSENAL_KLAMATH_OK: RPU spear, loaded weapon PID {pistolPid} and reserve ammunition; live resident combat, shot and checkpoint restore.");
    }
}
