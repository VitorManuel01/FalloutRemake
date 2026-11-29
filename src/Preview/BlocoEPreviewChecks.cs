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
    private bool _blocoETest;

    private async Task CheckBlocoE()
    {
        var baseline = _campaign!.Capture(_mapCatalog!.Source.Sha256);
        byte[]? fileBefore = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool checking = _checkingNavigation, encounters = _combatEncounters, walking = _walkMode,
            hadPipFromStart = _pipBoyFromStart, camWasZero = _cameronRollOverride != null;
        Func<int>? prevCamRoll = _cameronRollOverride;
        ulong? prevSeed = _combatSeed;

        void Assert(bool ok, string reason) { if (!ok) throw new InvalidDataException(reason); }
        async Task Frames(int count = 2) { for (int i = 0; i < count; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }

        try
        {
            _checkingNavigation = true;
            _combatEncounters = false;
            _pipBoyFromStart = false;
            CloseBag(); CloseLoot(); CloseCharacterWindow(); CloseSkillSheet(); CloseModularWindow();
            StartWithCharacter(PlayerCharacter.Neutral);
            RefreshModularHud();
            await Frames(2);

            // 1. #7: No floating 3D labels above containers while inspector/locator retain full container details.
            Assert(_containerVisuals.Count > 0, "#7: Expected container visuals in Temple.");
            foreach (var visual in _containerVisuals.Values)
            {
                Assert(!visual.Label.Visible, $"#7 regression: Container {visual.Body.Name} kept a visible floating Label3D.");
            }
            Assert(!_worldLabels.Any(l => l.Visible && (l.Text.Contains("ITENS") || l.Text.Contains("VAZIO"))),
                "#7 regression: Container caption registered/visible in _worldLabels.");
            var pot = _layout!.Objects.Single(o => o.Source.Offset == HealingPotOffset);
            SelectObject(pot);
            Assert(_hud.SelectionDetails.Contains("1 unidade(s)"),
                "#7 regression: Removing floating container label broke inspector container count.");
            ClearSelection();

            // 2. #6: Pip-Boy locked inside Temple of Trials until completing Cameron/trial & arriving in Arroyo.
            Assert(!_campaign.HasPipBoy && _campaign.CanRest(false) == RestStatus.NoPipBoy,
                "#6: Expected Pip-Boy and rest to be locked inside Temple.");
            var pipBtn = (BaseButton)_hud.FindChild("HudPip", true, false);
            pipBtn.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            Assert(_modularWindow == null && _hud.NavigationStatusText.Contains("Arroyo", StringComparison.OrdinalIgnoreCase),
                $"#6 regression: Clicking HudPip inside Temple did not stay blocked or explain Arroyo unlock (status={_hud.NavigationStatusText}).");

            // Complete Cameron speech + cross exit into Arroyo -> Pip-Boy unlocks organically.
            WorldArea temple = _campaign.Areas.Single(a => a.Map.Prefix.Header.MapIndex == 3);
            var stairs1 = _campaign.Current.Map.ObjectLayers.Where(l => l.Elevation == 0).SelectMany(l => l.Objects)
                .First(o => ((o.Header.Fid >> 24) & 15) == 5 && o.State.TryGetValue("destinationMap", out int dm1) && dm1 == 3
                    && o.State.TryGetValue("destinationElevation", out int de1) && de1 == 1 && o.State.ContainsKey("destinationTile"));
            _campaign.Current.Travel.Arrive(new ActorLocation(3, 1, stairs1.State["destinationTile"], 0));
            ChangeElevation(1);
            var stairs2 = _campaign.Current.Map.ObjectLayers.Where(l => l.Elevation == 1).SelectMany(l => l.Objects)
                .First(o => ((o.Header.Fid >> 24) & 15) == 5 && o.State.TryGetValue("destinationMap", out int dm2) && dm2 == 3
                    && o.State.TryGetValue("destinationElevation", out int de2) && de2 == 2 && o.State.ContainsKey("destinationTile"));
            _campaign.Current.Travel.Arrive(new ActorLocation(3, 2, stairs2.State["destinationTile"], 0));
            ChangeElevation(2);
            if (!_walkMode) ToggleWalkMode();
            PreviewObject gate = _layout!.Objects.Single(o => o.Source.Key == _doors!.InitialTempleGateKey);
            PreviewObject cameron = _layout.Objects.Single(o => o.Source.Offset == CameronOffset);
            int gateApproach = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(gate.Source.Header.Tile, d))
                .Where(h => h.HasValue && _reachable!.Distance(h.Value) >= 0 && !_navigation!.IsExit(h.Value))
                .Select(h => h!.Value).OrderBy(_reachable!.Distance).First();
            Assert(RequestWalk(gateApproach).Status == RouteStatus.Ready, "#6: Route to Temple gate failed.");
            CompleteReadabilityWalk();
            DoorUseStatus gateStatus = UseDoor(gate.Source.Key);
            Assert(gateStatus == DoorUseStatus.Ready, $"#6: Temple gate did not open (status={gateStatus}, moving={_walker?.Moving}, hex={_walker?.CurrentHex}, approach={gateApproach}).");
            FinishDoorAnimations();
            int camApproach = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(cameron.Source.Header.Tile, d))
                .Where(h => h.HasValue && _reachable!.Distance(h.Value) >= 0 && !_navigation!.IsExit(h.Value))
                .Select(h => h!.Value).OrderBy(_reachable!.Distance).First();
            Assert(RequestWalk(camApproach).Status == RouteStatus.Ready, "#6: Route to Cameron failed.");
            CompleteReadabilityWalk();
            SelectObject(cameron);
            _cameronRollOverride = () => 1;
            _checkingNavigation = false;
            OpenSpeechConsultation();
            await Frames(2);
            _speechWindow!.PressLiveOption(0);
            _speechWindow.PressLiveOption(0);
            _speechWindow.PressLiveOption(1);
            _speechWindow.PressLiveOption(0);
            _speechWindow.PressLiveOption(0);
            await Frames(2);
            SetTemplePlayback(true);
            for (int tick = 0; tick < 240 && _campaign.TempleProgress!.Departure.Phase != NpcDeparturePhase.Hidden; tick++)
            {
                await Frames(1);
                AdvanceTemplePlayback(0.25);
            }
            _checkingNavigation = true;
            var toArroyo = _campaign.InspectTempleVillageRoute(false);
            if (toArroyo.Status == TempleWorldStatus.DoorRequired && toArroyo.DoorKey != null && toArroyo.TargetHex != null)
            {
                Assert(RequestWalk(toArroyo.TargetHex.Value).Status == RouteStatus.Ready, "#6: Walk to Arroyo exit door failed.");
                CompleteReadabilityWalk();
                Assert(UseDoor(toArroyo.DoorKey) == DoorUseStatus.Ready, "#6: Arroyo exit door failed to open.");
                FinishDoorAnimations();
                toArroyo = _campaign.InspectTempleVillageRoute(false);
            }
            Assert(toArroyo.Status == TempleWorldStatus.Ready && toArroyo.ExitHex != null,
                $"#6: Exit to Arroyo not reachable (status={toArroyo.Status}, phase={_campaign.TempleProgress?.Departure.Phase}).");
            RequestWalk(toArroyo.ExitHex!.Value);
            CompleteReadabilityWalk();
            if (_campaign.CurrentMap != 4) UseExit();
            await Frames(2);
            Assert(_campaign.CurrentMap == 4 && _campaign.HasPipBoy, "#6: Expected Pip-Boy to unlock after arriving in Arroyo.");
            RefreshModularHud();
            pipBtn.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            Assert(_modularWindow?.Visible == true && _modularWindow.GetMeta("interface_role").AsString() == "pipboy",
                "#6: Unlocked Pip-Boy failed to open in Arroyo.");
            CloseModularWindow();

            // 3. #10, #11, #12: CHAR skill +/- buttons + condition/derived attribute click highlights (Level 2 in Arroyo for valid unspent skill points).
            DefeatedCritter[] corpses = temple.Map.ObjectLayers.SelectMany(l => l.Objects)
                .Where(o => WorldSession.EncounterPids.Contains(o.Header.Pid) && HexNavigation.Valid(o.Header.Tile) && (o.Header.Flags & HexNavigation.Hidden) == 0)
                .Select(o => new DefeatedCritter(3, o.Key, o.Header.Pid, o.Header.Elevation, o.Header.Tile)).ToArray();
            int xp = corpses.Sum(c => CritterPrototypeData.Read(temple.Map.Prototypes.Single(p => p.Pid == c.Pid)).Experience);
            WorldCheckpoint arroyoLeveled = _campaign.Capture(_mapCatalog!.Source.Sha256);
            CheckpointFile.Write(CheckpointPath, arroyoLeveled with { Combat = new SavedCombat(corpses, xp, null), Skills = new SavedSkills(new int[CharacterSkill.Count], 6) });
            LoadCheckpoint();
            await Frames(2);
            OpenSkillSheet();
            await Frames(2);
            SkillSheetWindow sheet = _skillSheet ?? throw new InvalidDataException("#10: Failed to open SkillSheetWindow.");
            var rowMinus = (Button)sheet.FindChild($"SkillMinus{CharacterSkill.SmallGuns}", true, false);
            var rowPlus = (Button)sheet.FindChild($"SkillPlus{CharacterSkill.SmallGuns}", true, false);
            var curMinus = (Button)sheet.FindChild("SheetSkillMinusCurrent", true, false);
            var curPlus = (Button)sheet.FindChild("SheetSkillPlusCurrent", true, false);
            Assert(rowMinus.Size.X >= 20 && rowMinus.Size.Y >= 14 && rowPlus.Size.X >= 20 && rowPlus.Size.Y >= 14,
                $"#10: Skill +/- row buttons too small ({rowMinus.Size}, {rowPlus.Size}).");
            Assert(curMinus.Size.X >= 30 && curMinus.Size.Y >= 22 && curPlus.Size.X >= 30 && curPlus.Size.Y >= 22,
                $"#10: Primary skill stepper buttons missing expected target area ({curMinus.Size}).");

            int sgBefore = sheet.Spending.Sheet.Skill(CharacterSkill.SmallGuns);
            curPlus.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Assert(sheet.Spending.Sheet.Skill(CharacterSkill.SmallGuns) == sgBefore + 1 && sheet.Spending.Unspent == 5,
                "#10: Primary '+' stepper button did not increase selected skill.");
            curMinus.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Assert(sheet.Spending.Sheet.Skill(CharacterSkill.SmallGuns) == sgBefore && sheet.Spending.Unspent == 6,
                "#10: Primary '-' stepper button did not decrease selected skill.");

            var selectRowBtn = (Button)sheet.FindChild($"SheetSelectSkill{CharacterSkill.Repair}", true, false);
            selectRowBtn.EmitSignal(Control.SignalName.MouseEntered);
            await Frames(1);
            Assert(sheet.SelectedSkill == CharacterSkill.SmallGuns,
                "#10 regression: MouseEntered on another skill row stole active selection from +/- steppers.");

            Color hpBaseColor = sheet.ConditionFontColor(0);
            Color poisonBaseColor = sheet.ConditionFontColor(1);
            Color acBaseColor = sheet.DerivedFontColor(0);
            ((Button)sheet.FindChild("SheetSelectCondition0", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Assert(sheet.SelectedConditionIndex == 0 && !sheet.ConditionFontColor(0).IsEqualApprox(hpBaseColor),
                "#11: Clicking Hit Points condition did not highlight its text.");
            ((Button)sheet.FindChild("SheetSelectCondition1", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Assert(sheet.SelectedConditionIndex == 1 && !sheet.ConditionFontColor(1).IsEqualApprox(poisonBaseColor)
                && sheet.ConditionFontColor(0).IsEqualApprox(hpBaseColor),
                "#11: Clicking Poisoned condition did not update highlight or clear previous condition highlight.");
            ((Button)sheet.FindChild("SheetSelectDerived0", true, false)).EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Assert(sheet.SelectedDerivedIndex == 0 && sheet.SelectedConditionIndex == -1
                && !sheet.DerivedFontColor(0).IsEqualApprox(acBaseColor)
                && sheet.ConditionFontColor(1).IsEqualApprox(poisonBaseColor),
                "#12: Clicking Armor Class derived attribute did not highlight text or clear condition highlight.");
            CloseSkillSheet();

            // Restore clean neutral Temple checkpoint before combat checks (#20, #23, #24).
            CheckpointFile.Write(CheckpointPath, baseline);
            LoadCheckpoint();
            await Frames(2);

            // Approach first reachable elevation-0 ant & start initiative-inverted combat (ant initiates -> player acts #1 next round).
            if (!_walkMode) ToggleWalkMode();
            RequestWalk(24508); CompleteReadabilityWalk();
            UseDoor(_layout!.Objects.Single(o => o.Source.Offset == FirstDoorOffset).Source.Key);
            FinishDoorAnimations();
            var ants = _layout.Objects.Where(o => o.Source.Header.Pid == GiantAntPid && o.Source.Header.Elevation == 0).ToArray();
            PreviewObject ant = ants.OrderBy(o => o.Source.Offset).First();
            int adjHex = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(ant.Source.Header.Tile, d) ?? -1)
                .First(h => h >= 0 && _reachable!.Distance(h) > 0);
            RequestWalk(adjHex); CompleteReadabilityWalk();
            if (_walkMode) ToggleWalkMode();

            _combatSeed = 2026;
            _forceCombatAnimation = false;
            StartCombat(new CombatEncounter(_campaign.Location, new[] { ant.Source.Key }, ant.Source.Key));
            await Frames(2);

            // 4. #20: Initiative bar shows slots with portraits, pulsing active border, condition badges, click-to-focus, and next round prediction.
            CombatInitiativeBar bar = _hud.InitiativeBar;
            Assert(bar.Visible && bar.SlotCount == 2, $"#20: InitiativeBar not visible or missing slots (visible={bar.Visible}, count={bar.SlotCount}).");
            Assert(bar.NextRoundOrderChanged && ((Control)bar.FindChild("NextRoundChangedBadge", true, false)).Visible,
                "#20: Expected next-round turn order change badge when Round 1 initiator differs from Sequence order.");

            // Apply temporary test conditions on player & ant to verify visual badges VEN/CEG/ALE/CAI render on slots.
            CombatantState pCombatant = _combat!.Get("player");
            CombatantState aCombatant = _combat.Get(ant.Source.Key);
            pCombatant.SetPoison(new PoisonState(3, 100));
            pCombatant.SetConditions(DamageFlags.Blind | DamageFlags.CrippledRightArm);
            aCombatant.SetConditions(DamageFlags.KnockedDown);
            RefreshCombatView();
            await Frames(2);

            Button playerSlot = bar.SlotButtonFor("player") ?? throw new InvalidDataException("#20: Missing player slot on InitiativeBar.");
            Button antSlot = bar.SlotButtonFor(ant.Source.Key) ?? throw new InvalidDataException("#20: Missing ant slot on InitiativeBar.");
            Assert(playerSlot.FindChild("Portrait", true, false) is TextureRect { Texture: not null }, "#20: Player slot missing portrait texture.");
            Assert(antSlot.FindChild("Portrait", true, false) is TextureRect { Texture: not null }, "#20: Ant slot missing portrait icon.");
            Assert(playerSlot.FindChild("Condition_VEN", true, false) != null && playerSlot.FindChild("Condition_CEG", true, false) != null
                && playerSlot.FindChild("Condition_ALE", true, false) != null, "#20: Player slot missing VEN/CEG/ALE condition badges.");
            Assert(antSlot.FindChild("Condition_CAI", true, false) != null, "#20: Ant slot missing CAI prone badge.");

            Color pulseBefore = bar.ActivePulseBorderColor;
            bar._Process(0.35);
            Color pulseAfter = bar.ActivePulseBorderColor;
            Assert(!pulseBefore.IsEqualApprox(pulseAfter), "#20: Active combatant contour border did not pulse over time.");

            antSlot.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Vector3 antPos = _bodies[ant.Source.Key].Position;
            Assert(new Vector2(_focus.X, _focus.Z).DistanceTo(new Vector2(antPos.X, antPos.Z)) < 0.05f,
                $"#20: Clicking ant portrait on InitiativeBar did not focus camera on ant (focus={_focus}, antPos={antPos}).");

            // End ant's Round-1 turn cleanly to start player's turn.
            pCombatant.SetPoison(default);
            pCombatant.SetConditions(DamageFlags.None);
            aCombatant.SetConditions(DamageFlags.None);
            ApplyCombatResult(_combat.Execute(CombatActionProposal.EndTurn(ant.Source.Key)));
            await Frames(2);
            Assert(_combat.Active?.IsPlayer == true, "#20: Expected player turn after ant ended Round 1 turn.");

            // 5. #23: Reticle Hit Badge + the VATS 3D view (labels on the body, odds breakdown with DT/DR).
            _focus = _bodies[ant.Source.Key].GlobalPosition + Vector3.Up * .2f;
            _camera.Size = 14;
            UpdateCamera();
            await Frames(2);
            Vector2 antScreen = _camera.UnprojectPosition(_bodies[ant.Source.Key].GlobalPosition + Vector3.Up * .2f);
            CombatHoverAtScreen(antScreen);
            await Frames(2);
            var hitBadge = _combatTargets.FindChild("ReticleHitBadge", true, false) as Control;
            Assert(hitBadge is { Visible: true } && _combatTargets.ReticleBadgeText.Contains("%") && _combatTargets.ReticleBadgeText.Contains("AP"),
                $"#23: In-scene ReticleHitBadge missing or lacked % / AP (visible={hitBadge?.Visible}, text='{_combatTargets.ReticleBadgeText}').");

            OpenCalledShot(aCombatant);
            await Frames(2);
            VatsView called = _calledShot ?? throw new InvalidDataException("#23: VATS did not open.");
            Assert(called.Visible, "#23: VATS not visible.");
            for (int frame = 0; frame < 300 && !called.Revealed; frame++) await Frames(1);
            Assert(called.FindChild("VatsLeaderLines", true, false) is Control { Visible: true }, "#23: VATS leader lines missing.");
            // combat.msg 1976: the ant's "eyes" are its feelers.
            Assert(called.LocationLabel(HitLocation.Eyes) == (_vatsCombatMessages != null ? "Antenas" : "Olhos"), $"#23: ant eyes label '{called.LocationLabel(HitLocation.Eyes)}'.");
            Assert(called.BreakdownText.Contains("%") && called.BreakdownText.Contains("DT") && called.BreakdownText.Contains("DR"),
                $"#23: CalledShotBreakdown missing odds or DT/DR details: '{called.BreakdownText}'.");
            called.ButtonFor(HitLocation.Eyes).EmitSignal(Control.SignalName.FocusEntered);
            await Frames(1);
            Assert(called.HighlightedLocation == HitLocation.Eyes && called.BreakdownText.Contains(called.LocationLabel(HitLocation.Eyes)),
                $"#23: Focusing Eyes option did not update VATS highlight or breakdown: loc={called.HighlightedLocation}, text='{called.BreakdownText}'.");
            CloseCalledShot();

            // 6. #24: Expandable Combat Log (short classic CRT default + detailed roll/DT/DR overlay when toggled).
            Assert(!_hud.Modular.LogExpanded, "#24: Combat log should start collapsed by default.");
            var expandedPanel = (Control)_hud.Modular.FindChild("HudExpandedLogPanel", true, false);
            var logToggle = (Button)_hud.Modular.FindChild("HudLogExpandToggle", true, false);
            Assert(!expandedPanel.Visible && logToggle.Text == "[+] LOG", "#24: Expanded log panel should start hidden with [+] LOG toggle.");

            CombatClickAtScreen(antScreen);
            await Frames(2);
            Assert(_combat.Log.OfType<AttackResolved>().Any(a => a.AttackerId == "player"), "#24: Expected player attack event.");
            Assert(!_hud.Modular.LogText.Contains("DT ") && !_hud.Modular.LogText.Contains("DR "),
                $"#24: Default CRT log leaked detailed DT/DR breakdown when collapsed: '{_hud.Modular.LogText}'.");

            logToggle.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Assert(_hud.Modular.LogExpanded && expandedPanel.Visible && logToggle.Text == "[-] LOG",
                "#24: Toggling HudLogExpandToggle did not expand detailed combat log panel.");
            Assert(_hud.Modular.ExpandedLogText.Contains("[R") && _hud.Modular.ExpandedLogText.Contains("rol"),
                $"#24: Expanded log missing detailed round/roll data: '{_hud.Modular.ExpandedLogText}'.");
            logToggle.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(1);
            Assert(!_hud.Modular.LogExpanded && !expandedPanel.Visible, "#24: Second toggle did not collapse detailed combat log.");

            DiscardCombat();
            Assert(!_hud.InitiativeBar.Visible, "#20: InitiativeBar stayed visible after leaving combat.");

            MapLayoutWriter.Verify(_map!);
            GD.Print("BLOCO_E_OK: Pip-Boy Temple lock & Arroyo unlock (#6), zero floating container captions (#7), CHAR skill +/- steppers (#10), condition/attribute selection highlights (#11/#12), full Initiative Bar (#20), VATS reticle badge & body diagram (#23), and expandable combat log (#24) verified.");
        }
        finally
        {
            CloseSpeechConsultation();
            CloseCalledShot();
            CloseSkillSheet();
            CloseModularWindow();
            CloseBag();
            CloseLoot();
            DiscardCombat();
            _hud.Modular.SetLogExpanded(false);
            _hud.Modular.ClearDetailedLog();
            _combatSeed = prevSeed;
            _cameronRollOverride = prevCamRoll;
            _pipBoyFromStart = hadPipFromStart;
            _combatEncounters = encounters;
            _checkingNavigation = checking;
            CheckpointFile.Write(CheckpointPath, baseline);
            LoadCheckpoint();
            if (_walkMode != walking) ToggleWalkMode();
            if (fileBefore != null) File.WriteAllBytes(CheckpointPath, fileBefore);
            else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }
}
