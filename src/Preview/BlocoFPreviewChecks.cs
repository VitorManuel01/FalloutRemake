using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    private bool _blocoFTest, _e2eTest;

    private static void AssertF(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
    private async Task FramesF(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
    private T HudNode<T>(string name) where T : Node => _hud.FindChild(name, true, false) as T ?? throw new InvalidDataException($"Missing HUD node {name}.");

    /// <summary>Bloco F headless checks: save slots (#9), the Wasteland Spears attack swap, and the debug panel (#16).</summary>
    private async Task CheckBlocoF()
    {
        await CheckSaveSlots();
        await CheckWastelandSpearSwap();
        await CheckDebugCheats();
        await CheckFo4CombatSounds();
        await CheckInventoryConsumables();
        GD.Print("BLOCO_F_OK: save slots with editable names, quick save/load F6/F7 and slot loads (#9); Wasteland Spears attack swap keeping draw/holster/idle; debug god mode, kill-all and item grant behind --debug-cheats (#16).");
    }

    /// <summary>#9 in the scene: the save window names a slot, slots load their own state back, F6/F7 use the quick slot.</summary>
    private async Task CheckSaveSlots()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? quickBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        string slotsDir = Path.GetDirectoryName(Slots.PathOf(1))!;
        bool checking = _checkingNavigation, walking = _walkMode;
        try
        {
            if (Directory.Exists(slotsDir)) Directory.Delete(slotsDir, true);
            if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            _checkingNavigation = true;
            CloseModularWindow();
            StartWithCharacter(PlayerCharacter.Neutral);
            string door = _layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key;
            AssertF(!_doors!.Get(door)!.IsOpen, "#9: the first door starts open (the check proves nothing).");

            // Manual save through the window: choose slot 02, edit the prefilled name, confirm.
            OpenHudCheckpoint(false); await FramesF();
            HudNode<Button>("CheckpointSlot02").EmitSignal(BaseButton.SignalName.Pressed);
            LineEdit name = HudNode<LineEdit>("CheckpointName");
            AssertF(name.Text.Contains("mapa 3"), $"#9: the save name is not prefilled with the game summary ('{name.Text}').");
            name.Text = "Antes da porta";
            HudNode<BaseButton>("HudCheckpointConfirm").EmitSignal(BaseButton.SignalName.Pressed); await FramesF();
            AssertF(Slots.Get(2) is { Occupied: true, Info.Name: "Antes da porta" }, "#9: slot 02 did not keep its typed name.");

            // A second state in slot 03, then a quick save (F6) of it.
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk(); UseDoor(door); FinishDoorAnimations();
            AssertF(_doors!.Get(door)!.IsOpen, "#9: the door did not open.");
            AssertF(SaveToSlot(3, "Porta aberta"), "#9: slot 03 save refused.");
            using (var f6 = new InputEventKey { Pressed = true, PhysicalKeycode = Key.F6 }) _UnhandledInput(f6);
            AssertF(Slots.Get(CheckpointSlots.QuickIndex).Occupied, "#9: F6 did not quick save.");
            ActorLocation open = _campaign.Location;

            // Load slot 02 through the load window: the door is closed again.
            OpenHudCheckpoint(true); await FramesF();
            AssertF(HudNode<Button>("CheckpointSlot05").Disabled && !HudNode<Button>("CheckpointSlot02").Disabled, "#9: the load window offers an empty slot.");
            HudNode<Button>("CheckpointSlot02").EmitSignal(BaseButton.SignalName.Pressed);
            HudNode<BaseButton>("HudCheckpointConfirm").EmitSignal(BaseButton.SignalName.Pressed); await FramesF();
            AssertF(!_doors!.Get(door)!.IsOpen, "#9: loading slot 02 did not bring back its closed door.");
            LoadFromSlot(3); await FramesF();
            AssertF(_doors!.Get(door)!.IsOpen && _campaign.Location == open, "#9: loading slot 03 did not bring back its open door and position.");
            LoadFromSlot(2); await FramesF();
            using (var f7 = new InputEventKey { Pressed = true, PhysicalKeycode = Key.F7 }) _UnhandledInput(f7);
            await FramesF();
            AssertF(_doors!.Get(door)!.IsOpen && _campaign.Location == open, "#9: F7 did not quick load the quick slot.");
            GD.Print("SAVE_SLOTS_OK: named manual slot via window, second slot, F6/F7 quick slot, slot loads restore their own door and position.");
        }
        finally
        {
            CloseModularWindow();
            _checkingNavigation = checking;
            if (Directory.Exists(slotsDir)) Directory.Delete(slotsDir, true);
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            if (quickBefore != null) File.WriteAllBytes(CheckpointPath, quickBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            string quickMeta = Path.ChangeExtension(CheckpointPath, ".meta.json");
            if (File.Exists(quickMeta)) File.Delete(quickMeta);
            if (_walkMode != walking) ToggleWalkMode();
            ResetWalker();
        }
    }

    /// <summary>The mod's spear attacks replace only the attack clips, and turning the swap off brings the game's back.</summary>
    private async Task CheckWastelandSpearSwap()
    {
        try
        {
            AssertF(ResourceLoader.Exists(WastelandSpearAnimsModel), "Wasteland Spears library missing (run tools/Export-WastelandSpearAnims.py).");
            ActorRig rig = _playerRig ?? throw new InvalidDataException("No player rig.");
            AnimationPlayer player = rig.Player ?? throw new InvalidDataException("No player animation player.");
            string[] kept = { "Equip_Spear", "Unequip_Spear", "Combat_Spear_Idle", "Walk_Spear", "Idle", "Spear_Idle_Fidget" };
            var keptBefore = kept.Where(c => player.HasAnimation(c)).ToDictionary(c => c, c => player.GetAnimation(c));
            AssertF(keptBefore.ContainsKey("Equip_Spear") && keptBefore.ContainsKey("Unequip_Spear"), "The player has no spear draw/holster clips (the check proves nothing).");
            var attacksBefore = SpearAttackClips.Where(c => player.HasAnimation(c)).ToDictionary(c => c, c => player.GetAnimation(c));
            SetWastelandSpearAttacks(true); await FramesF();
            float Length(string clip) => player.HasAnimation(clip) ? (float)player.GetAnimation(clip).Length : -1f;
            AssertF(Mathf.IsEqualApprox(Length("Attack_Spear_1"), 0.8667f, 0.02f) && Mathf.IsEqualApprox(Length("Attack_Spear_2"), 1.3333f, 0.02f)
                && Mathf.IsEqualApprox(Length("Attack_Spear_3"), 1.2f, 0.02f) && Mathf.IsEqualApprox(Length("Attack_Spear_Power"), 2.0f, 0.02f)
                && Mathf.IsEqualApprox(Length("Attack_Spear_2_L"), 1.3333f, 0.02f),
                $"The mod's attacks did not replace the spear attacks (1={Length("Attack_Spear_1")}, 2={Length("Attack_Spear_2")}, 3={Length("Attack_Spear_3")}, P={Length("Attack_Spear_Power")}).");
            AssertF(rig.Events.TryGetValue("Attack_Spear_2", out var ev2) && Mathf.IsEqualApprox(ev2["HitFrame"], 0.4f, 0.01f),
                "The mod's lower-case 'hitframe' annotation did not become the attack's impact moment.");
            foreach (var (clip, animation) in keptBefore)
                AssertF(ReferenceEquals(player.GetAnimation(clip), animation), $"The swap changed {clip}, which must stay the game's own.");
            SetWastelandSpearAttacks(false); await FramesF();
            foreach (var (clip, animation) in attacksBefore)
                AssertF(Mathf.IsEqualApprox(player.GetAnimation(clip).Length, animation.Length), $"Turning the swap off did not bring back {clip}.");
            AssertF(SpearAttackClips.Where(c => player.HasAnimation(c)).Count() == attacksBefore.Count, "Turning the swap off left mod-only attack clips behind.");
            GD.Print($"WASTELAND_SPEARS_OK: {SpearAttackClips.Length} attack clips swapped from the mod and back; {keptBefore.Count} draw/holster/idle/walk clips untouched.");
        }
        finally { SetWastelandSpearAttacks(false); }
    }

    /// <summary>Audio review in the scene: with the Fallout 4 set on, a real fight plays its ant and spear sounds; off, the classic ACM.</summary>
    private async Task CheckFo4CombatSounds()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? quickBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters, forced = _forceCombatAnimation, sounds = Fo4CombatSoundsOn, walking = _walkMode;
        ulong? seed = _combatSeed;
        void Stage()
        {
            StartWithCharacter(PlayerCharacter.Neutral);
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key); FinishDoorAnimations();
            CarriedItem spear = _campaign!.Carried.First(c => c.Source.Header.Pid == SpearPid);
            _campaign.SetActiveHand(Hand.Left);
            AssertF(_campaign.Wield(spear, Hand.Left, false) == HandStatus.Ready, "#audio: could not wield the spear.");
        }
        async Task<string[]> Fight(bool fo4)
        {
            Stage();
            PreviewObject ant = _layout!.Objects.Where(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == _elevation && !_campaign!.IsDefeated(_campaign.CurrentMap, o.Source.Key))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _walker!.CurrentHex)).First();
            Fo4CombatSoundsOn = fo4;
            _sfxPlayer.ClearRecent();
            _combatSeed = 21;
            StartCombat(new CombatEncounter(_campaign!.Location, new[] { ant.Source.Key }, "player"));
            CombatSession fight = _combat!;
            for (int guard = 0; guard < 900 && _combat == fight && fight.Turn.Round < 5; guard++)
            {
                await FramesF(1);
                if (CombatAnimationBlocksInput) continue;
                if (fight.Active is { IsPlayer: true } p)
                {
                    CombatActionPreview attack = fight.Preview(CombatActionProposal.Attack("player", ant.Source.Key));
                    if (attack.Status == CombatActionStatus.Ready) ApplyCombatResult(fight.Execute(CombatActionProposal.Attack("player", ant.Source.Key)));
                    else if (p.StepsAffordable(1) > 0 && fight.Movement.Path(p, h => FalloutGrid.Distance(h, fight.Get(ant.Source.Key).Hex) <= 1) is { Length: > 0 } path)
                        ApplyCombatResult(fight.Execute(CombatActionProposal.Move("player", path[Math.Min(path.Length, p.StepsAffordable(path.Length)) - 1])));
                    else ApplyCombatResult(fight.Execute(CombatActionProposal.EndTurn("player")));
                }
                else RunEnemyTurn();
            }
            await WaitWhileF(() => CombatAnimationBlocksInput, 6000);
            await FramesF(30);
            string[] played = _sfxPlayer.RecentSfx.Select(r => r.Path).ToArray();
            DiscardCombat();
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint(); ResetWalker();
            return played;
        }
        try
        {
            foreach (var (category, files) in Fo4CombatSounds.Files)
                foreach (string file in files)
                    AssertF(ResourceLoader.Exists($"{Fo4CombatSounds.Root}{category}/{file}.wav"), $"FO4 sound {category}/{file} is not imported.");
            _checkingNavigation = true; _combatEncounters = false; _forceCombatAnimation = true;
            string[] modern = await Fight(true);
            AssertF(modern.Any(p => p.StartsWith(Fo4CombatSounds.Root + "ant_attack/", StringComparison.Ordinal)),
                $"#audio: the ant's attack cry did not come from the FO4 set ({string.Join(", ", modern.Distinct().Take(12))}).");
            AssertF(modern.Any(p => p.StartsWith(Fo4CombatSounds.Root + "spear_", StringComparison.Ordinal)),
                $"#audio: the spear's swing/impact did not come from the FO4 set ({string.Join(", ", modern.Distinct().Take(12))}).");
            string[] classic = await Fight(false);
            AssertF(classic.Length > 0 && classic.All(p => !p.StartsWith("res://", StringComparison.Ordinal)), "#audio: with the FO4 set off a project sound still played.");
            GD.Print($"FO4_COMBAT_SOUNDS_OK: FO4 set in a real fight ({modern.Count(p => p.StartsWith("res://", StringComparison.Ordinal))} of {modern.Length} sounds: {string.Join(", ", modern.Where(p => p.StartsWith("res://", StringComparison.Ordinal)).Select(p => p.Split('/')[^2]).Distinct())}), classic ACM when off ({classic.Length}).");
        }
        finally
        {
            Fo4CombatSoundsOn = sounds; _combatSeed = seed;
            _checkingNavigation = checking; _combatEncounters = encounters; _forceCombatAnimation = forced;
            DiscardCombat();
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            if (quickBefore != null) File.WriteAllBytes(CheckpointPath, quickBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            if (_walkMode != walking) ToggleWalkMode();
            ResetWalker();
        }
    }

    private async Task WaitWhileF(Func<bool> condition, int maxMs)
    {
        ulong started = Time.GetTicksMsec();
        while (condition() && Time.GetTicksMsec() - started < (ulong)maxMs) await FramesF(1);
    }

    /// <summary>#16 in the scene: no panel without --debug-cheats; with it, god mode, kill-all (fight and area) and a grant.</summary>
    private async Task CheckDebugCheats()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? quickBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool enabled = _debugCheatsEnabled, checking = _checkingNavigation, encounters = _combatEncounters, walking = _walkMode;
        try
        {
            _checkingNavigation = true; _combatEncounters = false;
            StartWithCharacter(PlayerCharacter.Neutral);
            _debugCheatsEnabled = false;
            using (var f10 = new InputEventKey { Pressed = true, PhysicalKeycode = Key.F10 }) _UnhandledInput(f10);
            AssertF(_hud.FindChild("DebugCheatsPanel", true, false) == null, "#16: the debug panel opened while debug cheats were disabled.");

            // Preferences toggle enables Debug / Cheats mode, shows the panel, and cleanly disables/clears it when turned off.
            OpenHudOptions();
            await FramesF(2);
            var debugOpt = _modularWindow?.FindChild("HudDebugCheats", true, false) as CheckButton
                ?? throw new InvalidDataException("#16: HudDebugCheats toggle missing from Preferences.");
            var inspectionOpt = (Control)_modularWindow!.FindChild("HudInspection", true, false);
            var boundsOpt = (Control)_modularWindow.FindChild("HudBounds", true, false);
            var newGameOpt = (Control)_modularWindow.FindChild("HudNewGame", true, false);
            Rect2 debugRect = debugOpt.GetGlobalRect();
            AssertF(!debugRect.Intersects(inspectionOpt.GetGlobalRect())
                && !debugRect.Intersects(boundsOpt.GetGlobalRect())
                && !debugRect.Intersects(newGameOpt.GetGlobalRect()),
                $"#16: HudDebugCheats overlaps neighboring Preferences controls (debug={debugRect}, bounds={boundsOpt.GetGlobalRect()}).");
            AssertF(!debugOpt.ButtonPressed, "#16: HudDebugCheats should start off by default.");
            debugOpt.ButtonPressed = true;
            await FramesF(1);
            AssertF(_debugCheatsEnabled && _hud.FindChild("DebugCheatsPanel", true, false) is Control { Visible: true },
                "#16: Enabling HudDebugCheats in Preferences did not activate debug mode and open the panel.");
            debugOpt.ButtonPressed = false;
            await FramesF(1);
            AssertF(!_debugCheatsEnabled && _debugCheats == CombatCheats.None && _debugPanel == null,
                "#16: Disabling HudDebugCheats in Preferences did not deactivate debug mode and close the panel.");
            CloseModularWindow();
            await FramesF(1);
            using (var f10 = new InputEventKey { Pressed = true, PhysicalKeycode = Key.F10 }) _UnhandledInput(f10);
            AssertF(_hud.FindChild("DebugCheatsPanel", true, false) == null, "#16: F10 opened the debug panel after disabling in Preferences.");

            _debugCheatsEnabled = true;
            using (var f10 = new InputEventKey { Pressed = true, PhysicalKeycode = Key.F10 }) _UnhandledInput(f10);
            AssertF(_hud.FindChild("DebugCheatsPanel", true, false) is Control { Visible: true }, "#16: F10 did not open the debug panel.");

            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key); FinishDoorAnimations();
            PreviewObject ant = _layout.Objects.Where(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == _elevation && !_campaign.IsDefeated(_campaign.CurrentMap, o.Source.Key))
                .OrderBy(o => FalloutGrid.Distance(o.Source.Header.Tile, _walker!.CurrentHex)).First();
            HudNode<CheckButton>("DebugGodMode").ButtonPressed = true;
            StartCombat(new CombatEncounter(_campaign.Location, new[] { ant.Source.Key }, "player"));
            AssertF(_combat != null && _combat.Get("player").Invulnerable, "#16: god mode did not reach the new fight.");
            int xp = _campaign.Experience;
            HudNode<Button>("DebugKillHostiles").EmitSignal(BaseButton.SignalName.Pressed);
            for (int i = 0; i < 400 && _combat != null; i++) { await FramesF(1); if (!CombatAnimationBlocksInput && _combat?.Turn.Over == true) FinishCombat(); }
            AssertF(_combat == null && _campaign.IsDefeated(_campaign.CurrentMap, ant.Source.Key) && _campaign.Experience > xp, "#16: kill-all did not win the fight with its XP.");

            int defeated = _campaign.Defeated.Count;
            HudNode<Button>("DebugKillHostiles").EmitSignal(BaseButton.SignalName.Pressed); await FramesF();
            AssertF(_campaign.Defeated.Count > defeated && _campaign.FindEncounter(_campaign.Location) == null, "#16: out-of-fight kill-all left the area's hostiles standing.");

            OptionButton items = HudNode<OptionButton>("DebugGrantItem");
            AssertF(items.ItemCount > 0, "#16: no grantable items listed.");
            AssertF(Enumerable.Range(0, items.ItemCount).All(i => items.GetItemText(i).Contains("(PID ", StringComparison.Ordinal) && !items.GetItemText(i).StartsWith("PID ", StringComparison.Ordinal)),
                $"#16: a grantable item is listed without its name ({items.GetItemText(0)}).");
            long carried = _campaign.CarriedCount;
            for (int i = 0; i < items.ItemCount && _campaign.CarriedCount == carried; i++)
            { items.Select(i); HudNode<Button>("DebugGrantConfirm").EmitSignal(BaseButton.SignalName.Pressed); }
            AssertF(_campaign.CarriedCount == carried + 1, "#16: the grant did not put an item in the inventory.");
            _campaign.Capture(_mapCatalog.Source.Sha256);
            GD.Print($"DEBUG_CHEATS_OK: grant list named ({items.GetItemText(0)}); panel only with --debug-cheats (F10), god mode in a new fight, kill-all in the fight and in the area with XP, item grant through the item records.");
        }
        finally
        {
            CloseModularWindow();
            _debugCheats = CombatCheats.None; _debugCheatsEnabled = enabled;
            if (_debugPanel != null && IsInstanceValid(_debugPanel)) _debugPanel.QueueFree();
            _debugPanel = null; _debugItems = null;
            _checkingNavigation = checking; _combatEncounters = encounters;
            DiscardCombat();
            CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint();
            if (quickBefore != null) File.WriteAllBytes(CheckpointPath, quickBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
            if (_walkMode != walking) ToggleWalkMode();
            ResetWalker();
        }
    }

    // Walks a fresh game to Cameron (level 2, through the original gate) and fights the challenge out (CheckTempleDuel).
    private async Task DuelScenario()
    {
        StartWithCharacter(PlayerCharacter.Neutral);
        // Level 2 from the stairs' own destination (as the talking-head check stages it), then on foot through the gate.
        var stairs = _map!.ObjectLayers.SelectMany(l => l.Objects).First(o => o.State.TryGetValue("destinationMap", out int dm) && dm == 3
            && o.State.TryGetValue("destinationElevation", out int de) && de == 2 && o.State.ContainsKey("destinationTile"));
        WorldCheckpoint current = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        CheckpointFile.Write(CheckpointPath, current with { Areas = current.Areas.Select(a => a.Map == 3
            ? a with { Location = new ActorLocation(3, 2, stairs.State["destinationTile"], stairs.State.GetValueOrDefault("destinationRotation", 0)) } : a).ToArray() });
        LoadCheckpoint();
        var gate = _layout!.Objects.Single(o => o.Source.Key == _doors!.InitialTempleGateKey);
        var cameron = _layout.Objects.Single(o => o.Source.Offset == CameronOffset);
        int Approach(int hex) => Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(hex, d))
            .Where(t => t.HasValue && _reachable!.Distance(t.Value) >= 0 && !_navigation!.IsExit(t.Value)).Select(t => t!.Value)
            .OrderBy(_reachable!.Distance).ThenBy(t => t).First();
        if (!_walkMode) ToggleWalkMode();
        RequestWalk(Approach(gate.Source.Header.Tile)); CompleteReadabilityWalk();
        UseDoor(gate.Source.Key);
        RequestWalk(Approach(cameron.Source.Header.Tile)); CompleteReadabilityWalk();
        await CheckTempleDuel();
    }

    /// <summary>
    /// #32: end-to-end scenarios of the playable slice, each on a fresh copy of the start state, with a JSON report of every
    /// failure (message and stack). Returns the process exit code: 0 when all pass.
    /// </summary>
    private async Task<int> RunEndToEnd()
    {
        var scenarios = new (string Name, Func<Task> Run)[]
        {
            ("Combater formigas (encontro, turnos, vitória)", async () => { _hud.SetInspectionVisible(true); try { await CheckCombat(); } finally { _hud.SetInspectionVisible(false); } }),
            ("Derrotar Cameron no duelo", async () => { _hud.SetInspectionVisible(true); try { await DuelScenario(); } finally { _hud.SetInspectionVisible(false); } }),
            ("Bloquear a saída do Cameron, travessia automática e entrada limpa na área 2 (Bloco B)", CheckBlocoB),
            ("Atravessar áreas do Templo e voltar", CheckWorldTravel),
            ("Salvar e carregar múltiplos slots", CheckSaveSlots),
            ("Arremessar armas: colisão e recuperação", CheckThrow),
            ("Arremesso 3D, cravar/ricochetear e recuperar (Bloco C)", CheckBlocoC),
        };
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? quickBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        var results = new List<object>();
        int failed = 0;
        foreach (var (name, run) in scenarios)
        {
            var clock = Stopwatch.StartNew();
            string? error = null, stack = null;
            try { ResetWalker(); await run(); }
            catch (Exception e) { error = $"{e.GetType().Name}: {e.Message}"; stack = string.Join("\n", (e.StackTrace ?? "").Split('\n').Take(12)); failed++; }
            finally
            {
                try { DiscardCombat(); CloseModularWindow(); CheckpointFile.Write(CheckpointPath, baseline); LoadCheckpoint(); ResetWalker(); }
                catch (Exception e) { error ??= "Restore failed: " + e.Message; }
            }
            clock.Stop();
            results.Add(new { scenario = name, passed = error == null, ms = clock.ElapsedMilliseconds, error, stack });
            GD.Print(error == null ? $"E2E_SCENARIO_PASS: {name} ({clock.ElapsedMilliseconds} ms)" : $"E2E_SCENARIO_FAIL: {name}: {error}");
        }
        if (quickBefore != null) File.WriteAllBytes(CheckpointPath, quickBefore); else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        string report = ProjectSettings.GlobalizePath($"res://.local/e2e/e2e-report-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        Directory.CreateDirectory(Path.GetDirectoryName(report)!);
        File.WriteAllText(report, JsonSerializer.Serialize(new { utc = DateTime.UtcNow, total = scenarios.Length, failed, results }, new JsonSerializerOptions { WriteIndented = true }));
        GD.Print(failed == 0 ? $"E2E_OK: {scenarios.Length} scenarios passed · report {report}" : $"E2E_FAILED: {failed} of {scenarios.Length} scenarios failed · report {report}");
        return failed == 0 ? 0 : 1;
    }
}
