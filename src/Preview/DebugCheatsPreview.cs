using System;
using System.Collections.Generic;
using System.Linq;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview
{
    // Bloco F #16: development cheats, isolated from normal saves. Enabled via Preferences (HudDebugCheats) or
    // --debug-cheats (F10 toggles the panel); when disabled, F10 does nothing and active combat cheats are cleared.
    private bool _debugCheatsEnabled;
    private CombatCheats _debugCheats = CombatCheats.None;
    private PanelContainer? _debugPanel;
    private OptionButton? _debugItems;
    private OptionButton? _debugWeapons, _debugTrainingTargets;
    private Button? _debugGrantWeapon, _debugGrantAmmo, _debugStartTraining, _debugTravelToTraining;

    // Standalone Map Teleport tool (F11 toggles anytime; also reachable from Debug/Cheats panel).
    private PanelContainer? _debugTeleportPanel;
    private OptionButton? _debugTeleportMaps;
    private OptionButton? _debugTeleportElevation;
    private LineEdit? _debugTeleportHex;
    private string? _polishCaptureDir;

    private async System.Threading.Tasks.Task RunPolishCaptureSuite(string outDir)
    {
        System.IO.Directory.CreateDirectory(outDir);
        _hud.SetInspectionVisible(false);
        async System.Threading.Tasks.Task WaitFrames(int n = 4)
        {
            for (int i = 0; i < n; i++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        // 1) Arroyo Village Cave Exit + Real Stone Waterfall + Red Beacon + Vault 13 Terrain V2
        DebugTeleportToMap(4, 0, 8895, 2);
        await WaitFrames(5);
        _focus = Point(FalloutGrid.HexCenter(8695) - _layout!.Origin, 0);
        _camera.Size = 15.5f;
        UpdateCamera();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "01_cave_waterfall_terrain.png"));

        // 2) Arroyo Village Elder (Hooded Robe) & Hakunin (Hooded Robe): step inside their tents so roofs cut away cleanly!
        PreviewObject? elder = _layout.Objects.FirstOrDefault(o => o.Source.Header.Pid == ArroyoNpcCatalog.ElderPid);
        if (elder != null)
        {
            int elderStand = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(elder.Source.Header.Tile, d))
                .Where(h => h.HasValue && _navigation!.Walkable(h.Value)).Select(h => h!.Value).FirstOrDefault(elder.Source.Header.Tile);
            DebugTeleportToMap(4, 0, elderStand, 2);
            await WaitFrames(5);
            _focus = Point(elder.Position, 0);
            _camera.Size = 8.2f;
            UpdateCamera();
            await WaitFrames(4);
            await Capture(System.IO.Path.Combine(outDir, "02a_elder_robe_villagers.png"));
        }
        PreviewObject? hakunin = _layout!.Objects.FirstOrDefault(o => o.Source.Header.Pid == ArroyoNpcCatalog.HakuninPid);
        if (hakunin != null)
        {
            int hakStand = Enumerable.Range(0, 6).Select(d => FalloutGrid.Neighbor(hakunin.Source.Header.Tile, d))
                .Where(h => h.HasValue && _navigation!.Walkable(h.Value)).Select(h => h!.Value).FirstOrDefault(hakunin.Source.Header.Tile);
            DebugTeleportToMap(4, 0, hakStand, 2);
            await WaitFrames(5);
            _focus = Point(hakunin.Position, 0);
            _camera.Size = 8.2f;
            UpdateCamera();
            await WaitFrames(4);
            await Capture(System.IO.Path.Combine(outDir, "02b_hakunin_robe_garden.png"));
        }

        // 3) Arroyo Village Center plaza with male/female villagers & F11 Debug Teleport panel open
        _focus = Point(FalloutGrid.HexCenter(20517) - _layout.Origin, 0);
        _camera.Size = 14.5f;
        UpdateCamera();
        ToggleDebugTeleportPanel();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "03_villagers_and_f11_teleport.png"));
        ToggleDebugTeleportPanel();

        // 4) Arroyo Bridge: Max Zoom-Out overview (full forest around yurts + seamless canyon rim + zoom-invariant golden grass),
        //    North/South canyon rim close-up, and World Map Exit Band + Alt highlight
        DebugTeleportToMap(5, 0);
        await WaitFrames(5);
        // 4a) Max zoom-out framing matching original FO2 arbridge.map top-half (both yurts, West/East forests, Mynoc & North canyon!)
        _focus = Point(MapScrollBounds.FromOriginalScreen(4060.0, 495.0) - _layout!.Origin, 0);
        _camera.Size = MaxGameplayZoom;
        UpdateCamera();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "05_arbridge_max_zoomout.png"));

        // 4b) Mid zoom-out on North Rim, Bridge abutment, Mynoc & canyon ledges (verify ZERO yellow rim seam & crisp golden grass!)
        _focus = Point(MapScrollBounds.FromOriginalScreen(4030.0, 650.0) - _layout.Origin, 0);
        _camera.Size = 24.0f;
        UpdateCamera();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "06_arbridge_rim_and_canyon.png"));

        PreviewObject? wmExit = _layout.Objects
            .Where(o => o.Kind == PreviewKind.Exit && o.Source.State.TryGetValue("destinationMap", out int dm) && TempleTravel.IsWorldMapDestination(dm))
            .OrderBy(o => o.Position.X).Skip(6).FirstOrDefault()
            ?? _layout.Objects.FirstOrDefault(o => o.Kind == PreviewKind.Exit && o.Source.State.TryGetValue("destinationMap", out int dm) && TempleTravel.IsWorldMapDestination(dm));
        if (wmExit != null)
        {
            _focus = Point(wmExit.Position, 0);
            _camera.Size = 19.0f;
            UpdateCamera();
            await WaitFrames(3);
            await Capture(System.IO.Path.Combine(outDir, "04a_arbridge_exit_band.png"));
            _forceAltHighlights = true;
            RefreshInteractionHighlights(true);
            await WaitFrames(4);
            await Capture(System.IO.Path.Combine(outDir, "04b_arbridge_exit_alt_highlight.png"));
            _forceAltHighlights = false;
            RefreshInteractionHighlights(false);
        }

        // 5) Live verification of Item 3: stepping onto ANY non-anchor interior hex of the grey exit band on Map 5 -> Map 4
        //    IMMEDIATELY triggers the map transition regardless of which destination hex was clicked!
        if (_exitZoneMap != null && _navigation != null && _walker != null)
        {
            int nonAnchorZoneHex = _exitZoneMap.AllZoneHexes.FirstOrDefault(h =>
                !_navigation.IsExit(h) && _navigation.Walkable(h)
                && _exitZoneMap.TryGetZone(h, out var z) && z.DestinationMap == 4);
            if (nonAnchorZoneHex > 0)
            {
                // Place player 2 walkable non-exit steps away from that non-anchor grey hex, then click PAST/ON it!
                int? startOutside = Enumerable.Range(0, 6)
                    .Select(d => FalloutGrid.Neighbor(nonAnchorZoneHex, d))
                    .Where(h => h.HasValue && _navigation.Walkable(h.Value) && !_exitZoneMap.ContainsHex(h.Value))
                    .Select(h => h!.Value)
                    .FirstOrDefault();
                if (startOutside > 0)
                {
                    DebugTeleportToMap(5, 0, startOutside.Value, 0);
                    await WaitFrames(3);
                    if (!_walkMode) ToggleWalkMode();
                    RequestWalk(nonAnchorZoneHex);
                    for (int step = 0; step < 30 && _campaign!.CurrentMap == 5; step++)
                    {
                        AdvanceWalker(0.15);
                        await WaitFrames(1);
                    }
                    GD.Print($"EXIT_ZONE_IMMEDIATE_CHECK: fromMap5_nonAnchorHex={nonAnchorZoneHex} -> arrivedMap={_campaign!.CurrentMap}");
                    if (_campaign.CurrentMap != 4)
                        throw new System.IO.InvalidDataException($"Non-anchor grey exit hex {nonAnchorZoneHex} did not trigger immediate exit from Map 5 to Map 4 (still on map {_campaign.CurrentMap}).");
                }
            }
        }
        if (_walkMode) ToggleWalkMode(); // Hide hex dots cleanly for vegetation soil verification shots!

        // 6) Arroyo Village (Map 4) vegetation grove: living pebbly desert soil + tall golden grass + barrel cactus vs smooth walkway
        DebugTeleportToMap(4, 0, 14685, 2);
        await WaitFrames(5);
        _focus = Point(FalloutGrid.HexCenter(14685) - _layout!.Origin, 0);
        _camera.Size = 18.0f;
        UpdateCamera();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "07_arvillag_vegetation_soil.png"));

        // 6b) Arroyo Village (Map 4) Brahmin Corral full view: verify straight aligned fences, closed corners & flush South gate!
        _focus = Point(new GroundPoint(51.0, -30.5), 0);
        _camera.Size = 21.0f;
        UpdateCamera();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "12_arvillag_brahmin_corral_fences.png"));

        // 7) Arroyo Bridge (Map 5) South Plateau wide shot matching User Image 3: verify ZERO square/zig-zag edges!
        DebugTeleportToMap(5, 0);
        await WaitFrames(5);
        _focus = Point(MapScrollBounds.FromOriginalScreen(4060.0, 1085.0) - _layout!.Origin, 0);
        _camera.Size = 24.5f;
        UpdateCamera();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "11_arbridge_south_plateau_no_zigzag.png"));

        // 8) Arroyo Garden / Wilderness (Map 35): verify continuous sculpted NW cliff, FO4 radioactive pools,
        //    SW-NE wooden footbridge, 3D Xander Root & Broc Flower, and live animated Geckos!
        DebugTeleportToMap(35, 0);
        await WaitFrames(6);
        _focus = Point(MapScrollBounds.FromOriginalScreen(3690.0, 235.0) - _layout!.Origin, 0);
        _camera.Size = 24.5f;
        UpdateCamera();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "09_argarden_cliff_goo_bridge.png"));

        // 8b) Close-up on the most unobstructed live animated Gecko + unobstructed 3D Broc Flower & 3D Xander Root!
        var treePositions = _layout.Objects
            .Where(o => !o.Hidden && o.Kind == PreviewKind.Scenery
                && ArroyoSceneryCatalog.ResolveSingle(35, o.Source)?.Category == ArroyoSceneryCategory.Tree)
            .Select(o => o.Position)
            .ToArray();
        double TreeClearance(GroundPoint p) => treePositions.Length == 0
            ? 99.0
            : treePositions.Min(t => Math.Sqrt((t.X - p.X) * (t.X - p.X) + (t.Z - p.Z) * (t.Z - p.Z)));

        var geckoPair = _layout.Objects
            .Where(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid is ArroyoGeckoProfile.LittlePid or ArroyoGeckoProfile.ToughPid)
            .OrderByDescending(o => TreeClearance(o.Position))
            .FirstOrDefault();
        int gecko3dCount = _layout.Objects.Count(o =>
            o.Kind == PreviewKind.Critter
            && o.Source.Header.Pid is ArroyoGeckoProfile.LittlePid or ArroyoGeckoProfile.ToughPid
            && _bodies.TryGetValue(o.Source.Key, out var b)
            && b.GetNodeOrNull<Node3D>("CreatureModel") != null);
        int herb3dCount = _groundNodes.Count(n => IsInstanceValid(n) && n.HasMeta("uses_3d_herb"));
        GD.Print($"ARGARDEN_3D_CHECK: geckos_3d={gecko3dCount}, herbs_3d={herb3dCount}, total_ground={_groundNodes.Count}");
        if (geckoPair != null)
        {
            _focus = Point(geckoPair.Position, 0.4f);
            _camera.Size = 6.2f;
            UpdateCamera();
            await WaitFrames(4);
            await Capture(System.IO.Path.Combine(outDir, "10a_argarden_gecko_closeup.png"));
        }
        Node3D? brocFocus = _groundNodes
            .Where(n => IsInstanceValid(n) && n.HasMeta("uses_3d_herb") && n.GetMeta("uses_3d_herb").AsString() == "broc")
            .OrderByDescending(n => TreeClearance(new GroundPoint(n.Position.X, n.Position.Z)))
            .FirstOrDefault();
        Node3D? xanderFocus = _groundNodes
            .Where(n => IsInstanceValid(n) && n.HasMeta("uses_3d_herb") && n.GetMeta("uses_3d_herb").AsString() == "xander")
            .OrderByDescending(n => TreeClearance(new GroundPoint(n.Position.X, n.Position.Z)))
            .FirstOrDefault();
        if (brocFocus != null)
        {
            _focus = brocFocus.Position + new Vector3(0f, 0.35f, 0f);
            _camera.Size = 6.0f;
            UpdateCamera();
            await WaitFrames(4);
            await Capture(System.IO.Path.Combine(outDir, "10b_argarden_broc_closeup.png"));
        }
        if (xanderFocus != null)
        {
            _focus = xanderFocus.Position + new Vector3(0f, 0.35f, 0f);
            _camera.Size = 6.0f;
            UpdateCamera();
            await WaitFrames(4);
            await Capture(System.IO.Path.Combine(outDir, "10d_argarden_xander_closeup.png"));
        }
        // Also close-up directly over the wooden footbridge & FO4 Glowing Sea radioactive pools
        _focus = Point(new GroundPoint(-16.2, -29.0), 0.1f);
        _camera.Size = 12.5f;
        UpdateCamera();
        await WaitFrames(4);
        await Capture(System.IO.Path.Combine(outDir, "10c_argarden_bridge_radpools_closeup.png"));

        GD.Print($"POLISH_CAPTURE_OK: saved verification screenshots to {outDir}");
    }

    private void ApplyDebugCheats() { if (_combat != null) _combat.Cheats = _debugCheats; }

    private void SetDebugCheatsEnabled(bool enabled)
    {
        if (_debugCheatsEnabled == enabled) return;
        _debugCheatsEnabled = enabled;
        if (enabled)
        {
            ShowDebugPanel();
            NavigationStatus("Modo Debug / Cheats ativado · F10 alterna o painel · F11 teleporte");
        }
        else
        {
            _debugCheats = CombatCheats.None;
            ApplyDebugCheats();
            if (_debugPanel != null && IsInstanceValid(_debugPanel))
            {
                _debugPanel.QueueFree();
                _debugPanel = null;
                _debugItems = null;
                _debugWeapons = _debugTrainingTargets = null;
                _debugGrantWeapon = _debugGrantAmmo = _debugStartTraining = _debugTravelToTraining = null;
            }
            NavigationStatus("Modo Debug / Cheats desativado");
        }
    }

    private void ShowDebugPanel()
    {
        if (!_debugCheatsEnabled) return;
        if (_debugPanel != null && IsInstanceValid(_debugPanel))
        {
            _debugPanel.Visible = true;
            RefreshDebugPanel();
            return;
        }
        EnsureDebugPanel();
    }

    private void ToggleDebugPanel()
    {
        if (!_debugCheatsEnabled) return;
        if (_debugPanel != null && IsInstanceValid(_debugPanel)) { _debugPanel.Visible = !_debugPanel.Visible; if (_debugPanel.Visible) RefreshDebugPanel(); return; }
        EnsureDebugPanel();
    }

    private void EnsureDebugPanel()
    {
        _debugPanel = new PanelContainer { Name = "DebugCheatsPanel", Position = new(16, 120), MouseFilter = Control.MouseFilterEnum.Stop };
        var box = new VBoxContainer { Name = "DebugCheatsBox" };
        _debugPanel.AddChild(box);
        box.AddChild(new Label { Text = "DEBUG / CHEATS (F10)", Modulate = new Color("ffcf40") });
        var god = new CheckButton { Name = "DebugGodMode", Text = "Modo deus (combate)", ButtonPressed = _debugCheats.PlayerInvulnerable };
        god.Toggled += on => { _debugCheats = _debugCheats with { PlayerInvulnerable = on }; ApplyDebugCheats(); NavigationStatus(on ? "Debug: modo deus" : "Debug: modo deus desligado"); };
        var oneHit = new CheckButton { Name = "DebugOneHitKill", Text = "Golpe fatal", ButtonPressed = _debugCheats.PlayerOneHitKill };
        oneHit.Toggled += on => { _debugCheats = _debugCheats with { PlayerOneHitKill = on }; ApplyDebugCheats(); NavigationStatus(on ? "Debug: golpe fatal" : "Debug: golpe fatal desligado"); };
        var kill = new Button { Name = "DebugKillHostiles", Text = "Matar hostis da área" };
        kill.Pressed += DebugKillHostiles;
        _debugItems = new OptionButton { Name = "DebugGrantItem", CustomMinimumSize = new(260, 0) };
        var grant = new Button { Name = "DebugGrantConfirm", Text = "Dar item" };
        grant.Pressed += DebugGrantSelected;
        _debugWeapons = new OptionButton { Name = "DebugArsenalWeapons" };
        _debugWeapons.ItemSelected += _ => RefreshDebugArsenalActions();
        _debugGrantWeapon = MakeDebugButton("DebugGrantWeapon", "Dar arma", () => DebugGrantArsenal(ammo: false));
        _debugGrantAmmo = MakeDebugButton("DebugGrantAmmo", "Dar munição", () => DebugGrantArsenal(ammo: true));
        var arsenalActions = new HBoxContainer();
        arsenalActions.AddChild(_debugGrantWeapon);
        arsenalActions.AddChild(_debugGrantAmmo);
        _debugTravelToTraining = MakeDebugButton("DebugTravelToTraining", "Ir para Klamath", () => DebugTeleportToMap(PrologueWorldMap.Downtown));
        _debugTrainingTargets = new OptionButton { Name = "DebugTrainingTargets" };
        _debugStartTraining = MakeDebugButton("DebugStartTraining", "Iniciar combate de treino", DebugStartTraining);
        _debugStartTraining.TooltipText = "Combate com um morador do mapa. Ferimentos e mortes fazem parte desta partida.";
        var teleportOpen = new Button { Name = "DebugOpenTeleport", Text = "Teleporte de Mapas (F11)..." };
        teleportOpen.Pressed += ToggleDebugTeleportPanel;
        foreach (Control c in new Control[] { god, oneHit, kill, _debugItems, grant,
                     new Label { Text = "Arsenal" }, _debugWeapons, arsenalActions,
                     new Label { Text = "Treino em Klamath" }, _debugTravelToTraining, _debugTrainingTargets, _debugStartTraining, teleportOpen })
        {
            if (c is BaseButton b) b.FocusMode = Control.FocusModeEnum.None;
            box.AddChild(c);
        }
        _hud.AddChild(_debugPanel);
        RefreshDebugPanel();
    }

    private static Button MakeDebugButton(string name, string text, Action pressed)
    {
        var button = new Button { Name = name, Text = text, FocusMode = Control.FocusModeEnum.None };
        button.Pressed += pressed;
        return button;
    }

    private void RefreshDebugPanel()
    {
        RefreshDebugItems();
        if (_campaign == null || _debugWeapons == null || _debugTrainingTargets == null) return;
        int weaponPid = _debugWeapons.GetSelectedId();
        _debugWeapons.Clear();
        int weaponIndex = 0;
        foreach (Prototype weapon in _campaign.DebugArsenalWeapons())
        {
            string name = _objectText?.Resolve(weapon)?.Name ?? $"PID {weapon.Pid:X8}";
            if (weapon.Pid == Pistol10mmPid) name = "Mothman 6520";
            if (weapon.Pid == weaponPid) weaponIndex = _debugWeapons.ItemCount;
            _debugWeapons.AddItem(ShortName(name), weapon.Pid);
        }
        if (_debugWeapons.ItemCount > 0)
            _debugWeapons.Select(weaponIndex);
        RefreshDebugArsenalActions();

        int selection = _debugTrainingTargets.Selected;
        string? targetKey = selection >= 0 ? _debugTrainingTargets.GetItemMetadata(selection).AsString() : null;
        _debugTrainingTargets.Clear();
        foreach (MapObject npc in _campaign.DebugKlamathTrainingTargets())
        {
            _debugTrainingTargets.AddItem($"{CombatName(npc.Key)} · hex {npc.Header.Tile}");
            int index = _debugTrainingTargets.ItemCount - 1;
            _debugTrainingTargets.SetItemMetadata(index, npc.Key);
            if (npc.Key == targetKey) _debugTrainingTargets.Select(index);
        }
        bool hasTargets = _debugTrainingTargets.ItemCount > 0;
        if (hasTargets && _debugTrainingTargets.Selected < 0) _debugTrainingTargets.Select(0);
        _debugTrainingTargets.Visible = _debugStartTraining!.Visible = hasTargets;
        _debugTravelToTraining!.Disabled = InCombat;
    }

    private void RefreshDebugArsenalActions()
    {
        int pid = _debugWeapons?.GetSelectedId() ?? -1;
        bool canGrant = _campaign != null && !_campaign.OnWorldMap && !InCombat && pid >= 0;
        _debugGrantWeapon!.Disabled = !canGrant;
        _debugGrantAmmo!.Disabled = !canGrant || !_campaign!.DebugArsenalHasAmmo(pid);
    }

    private void DebugGrantArsenal(bool ammo)
    {
        if (!_debugCheatsEnabled || _campaign == null || _debugWeapons?.Selected is not >= 0) return;
        int pid = _debugWeapons.GetSelectedId();
        ItemTakeStatus status = ammo ? _campaign.DebugGrantArsenalAmmo(pid) : _campaign.DebugGrantArsenalWeapon(pid);
        NavigationStatus(status switch
        {
            ItemTakeStatus.Ready => ammo ? "Debug: caixa de munição no inventário" : "Debug: arma no inventário",
            ItemTakeStatus.Empty => "Debug: a reserva deste item acabou",
            ItemTakeStatus.OverCapacity => "Debug: inventário acima do limite de peso",
            _ => $"Debug: arsenal indisponível ({status})",
        });
        if (status == ItemTakeStatus.Ready) RefreshBag();
    }

    private void DebugStartTraining()
    {
        if (!_debugCheatsEnabled || _campaign == null || _debugTrainingTargets?.Selected is not >= 0) return;
        if (_walker?.Moving == true) { NavigationStatus("Pare de andar para iniciar o treino."); return; }
        string key = _debugTrainingTargets.GetItemMetadata(_debugTrainingTargets.Selected).AsString();
        if (_campaign.DebugKlamathTrainingEncounter(key) is not { } encounter)
        {
            RefreshDebugPanel();
            NavigationStatus("Debug: alvo de treino indisponível.");
            return;
        }
        _debugPanel!.Hide();
        StartCombat(encounter, manual: true);
        CombatHoverAtScreen(GetViewport().GetMousePosition());
        RefreshWorldCursor();
    }

    private void ToggleDebugTeleportPanel()
    {
        if (_debugTeleportPanel != null && IsInstanceValid(_debugTeleportPanel))
        {
            _debugTeleportPanel.Visible = !_debugTeleportPanel.Visible;
            if (_debugTeleportPanel.Visible) RefreshDebugTeleportMaps();
            return;
        }
        EnsureDebugTeleportPanel();
    }

    private void EnsureDebugTeleportPanel()
    {
        _debugTeleportPanel = new PanelContainer
        {
            Name = "DebugTeleportPanel",
            Position = new(310, 96),
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        var style = new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.09f, 0.08f, 0.94f),
            BorderColor = new Color(0.75f, 0.62f, 0.25f, 0.9f),
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            ContentMarginLeft = 12,
            ContentMarginRight = 12,
            ContentMarginTop = 10,
            ContentMarginBottom = 10
        };
        _debugTeleportPanel.AddThemeStyleboxOverride("panel", style);

        var box = new VBoxContainer { Name = "DebugTeleportBox" };
        box.AddThemeConstantOverride("separation", 6);
        _debugTeleportPanel.AddChild(box);

        var header = new HBoxContainer();
        header.AddChild(new Label
        {
            Text = "TELEPORTE DE DEBUG (F11)",
            Modulate = new Color("ffcf40"),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        });
        var closeBtn = new Button { Name = "DebugTeleportClose", Text = "X", CustomMinimumSize = new(28, 0) };
        closeBtn.Pressed += () => { if (_debugTeleportPanel != null) _debugTeleportPanel.Visible = false; };
        header.AddChild(closeBtn);
        box.AddChild(header);

        box.AddChild(new Label { Text = "Atalhos rápidos (Prólogo / Arroyo):", Modulate = new Color("c8d8b0") });
        var quickGrid = new GridContainer { Columns = 2 };
        quickGrid.AddThemeConstantOverride("h_separation", 6);
        quickGrid.AddThemeConstantOverride("v_separation", 4);
        void AddQuick(string id, string label, int mapId, int elev, int? hex = null, int? rot = null)
        {
            var btn = new Button { Name = $"DebugTp_{id}", Text = label, CustomMinimumSize = new(168, 26) };
            btn.Pressed += () => DebugTeleportToMap(mapId, elev, hex, rot);
            quickGrid.AddChild(btn);
        }
        AddQuick("TempleE0", "Templo · Nível 1", 3, 0, 28906, 0);
        AddQuick("TempleE1", "Templo · Nível 2", 3, 1, 29096, 5);
        AddQuick("TempleE2", "Templo · Cameron (E2)", 3, 2, 25114, 5);
        AddQuick("ArTemple", "Entrada do Templo", 126, 0, ArroyoTempleEntrance.CanonicalStartHex, ArroyoTempleEntrance.CanonicalStartRotation);
        AddQuick("ArVillage", "Vila de Arroyo (Entrada)", 4, 0, 11083, 3);
        AddQuick("ArCaveExit", "Arroyo · Saída Caverna", 4, 0, 8895, 2);
        AddQuick("ArBridge", "Ponte de Arroyo", 5, 0, 15685, 2);
        AddQuick("ArGarden", "Jardim / Smoke", 35, 0, 20859, 3);
        AddQuick("Klamath", "Klamath Centro", 9, 0, 25075, 0);
        var wmBtn = new Button { Name = "DebugTp_WorldMap", Text = "Abrir Mapa-Múndi", CustomMinimumSize = new(168, 26) };
        wmBtn.Pressed += DebugOpenWorldMap;
        quickGrid.AddChild(wmBtn);
        box.AddChild(quickGrid);

        box.AddChild(new HSeparator());
        box.AddChild(new Label { Text = "Qualquer mapa (data/maps.txt):", Modulate = new Color("c8d8b0") });
        _debugTeleportMaps = new OptionButton { Name = "DebugTeleportMapSelect", CustomMinimumSize = new(342, 28) };
        _debugTeleportMaps.ItemSelected += _ => { _debugTeleportElevation?.Select(0); };
        box.AddChild(_debugTeleportMaps);

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        row.AddChild(new Label { Text = "Elev:" });
        _debugTeleportElevation = new OptionButton { Name = "DebugTeleportElev", CustomMinimumSize = new(74, 26) };
        _debugTeleportElevation.AddItem("Auto", -1);
        _debugTeleportElevation.AddItem("0", 0);
        _debugTeleportElevation.AddItem("1", 1);
        _debugTeleportElevation.AddItem("2", 2);
        _debugTeleportElevation.Select(0);
        row.AddChild(_debugTeleportElevation);
        row.AddChild(new Label { Text = "Hex (opc):" });
        _debugTeleportHex = new LineEdit { Name = "DebugTeleportHex", PlaceholderText = "auto", CustomMinimumSize = new(82, 26) };
        row.AddChild(_debugTeleportHex);
        var goBtn = new Button { Name = "DebugTeleportConfirm", Text = "Teleportar", CustomMinimumSize = new(96, 26) };
        goBtn.Pressed += DebugTeleportSelected;
        row.AddChild(goBtn);
        box.AddChild(row);

        _hud.AddChild(_debugTeleportPanel);
        DisablePanelButtonFocus(_debugTeleportPanel);
        RefreshDebugTeleportMaps();
    }

    private static void DisablePanelButtonFocus(Node node)
    {
        if (node is BaseButton b) b.FocusMode = Control.FocusModeEnum.None;
        foreach (Node child in node.GetChildren()) DisablePanelButtonFocus(child);
    }

    private void RefreshDebugTeleportMaps()
    {
        if (_debugTeleportMaps == null || _mapCatalog == null) return;
        _debugTeleportMaps.Clear();
        int selectedIdx = 0;
        foreach (MapCatalogEntry entry in _mapCatalog.Entries)
        {
            string shortFile = System.IO.Path.GetFileNameWithoutExtension(entry.ResourcePath);
            _debugTeleportMaps.AddItem($"[{entry.Id:000}] {entry.Name} ({shortFile})", entry.Id);
            if (_campaign != null && entry.Id == _campaign.CurrentMap)
                selectedIdx = _debugTeleportMaps.ItemCount - 1;
        }
        if (_debugTeleportMaps.ItemCount > 0)
            _debugTeleportMaps.Select(selectedIdx);
        if (_debugTeleportElevation != null)
            _debugTeleportElevation.Select(0); // Always default to Auto (map's canonical entry elevation)
    }

    private void DebugTeleportSelected()
    {
        if (_debugTeleportMaps == null || _debugTeleportMaps.Selected < 0) return;
        int mapId = _debugTeleportMaps.GetItemId(_debugTeleportMaps.Selected);
        int rawElev = _debugTeleportElevation != null && _debugTeleportElevation.Selected >= 0
            ? _debugTeleportElevation.GetItemId(_debugTeleportElevation.Selected)
            : -1;
        int? elev = rawElev >= 0 ? rawElev : null;
        int? hex = null;
        string rawHex = _debugTeleportHex?.Text?.Trim() ?? "";
        if (!string.IsNullOrEmpty(rawHex) && int.TryParse(rawHex, out int parsedHex) && HexNavigation.Valid(parsedHex))
            hex = parsedHex;
        DebugTeleportToMap(mapId, elev, hex);
    }

    private void DebugOpenWorldMap()
    {
        if (_campaign == null) return;
        if (InCombat) DiscardCombat();
        if (_campaign.CurrentMap != 5)
            DebugTeleportToMap(5, 0);
        // Step onto a World Map exit so the World Map window opens cleanly through its canonical flow.
        if (_layout != null)
        {
            PreviewObject? wmExit = _layout.Objects.FirstOrDefault(o =>
                o.Kind == PreviewKind.Exit
                && o.Source.State.TryGetValue("destinationMap", out int dm) && dm == TempleTravel.WorldMapDestination
                && _navigation?.Walkable(o.Source.Header.Tile) == true);
            if (wmExit != null)
            {
                _campaign.Current.Travel.Arrive(new(5, 0, wmExit.Source.Header.Tile, 0));
                OpenWorldMapWindow();
                return;
            }
        }
        OpenWorldMapWindow();
    }

    internal bool DebugTeleportToMap(int mapId, int? elevation = null, int? hex = null, int? rotation = null)
    {
        if (_campaign == null) return false;
        bool walking = _walkMode;
        bool following = _followActor;
        if (InCombat) DiscardCombat();
        CloseWorldMapWindow();
        ActorLocation? arrived = _campaign.DebugTeleport(mapId, elevation, hex, rotation);
        if (arrived == null)
        {
            NavigationStatus($"Teleporte falhou para mapa {mapId} (elev {elevation?.ToString() ?? "auto"}).");
            return false;
        }
        BindCurrentArea();
        StepSmoke();
        ChangeElevation(arrived.Elevation);
        _suppressAutoExitHex = _walker?.CurrentHex ?? -1;
        _suppressAutoExitDestMap = _walker != null && _exitZoneMap != null && _exitZoneMap.TryGetZone(_walker.CurrentHex, out var landedZone)
            ? landedZone.DestinationMap
            : int.MinValue;
        if (_walkerNode != null && _layout != null)
            _walkerNode.Position = Point(FalloutGrid.HexCenter(arrived.Hex) - _layout.Origin, 0);
        if (_playerRig != null && _walkerNode != null)
        {
            float destYaw = CreatureYaw(FalloutGrid.Facing(arrived.Rotation));
            _playerRig.Yaw = _playerRig.BaseYaw = destYaw;
            _playerRig.Last = _walkerNode.Position;
            _playerRig.Lag = Vector3.Zero;
            _playerRig.Moving = 0;
            _playerRig.Model.Position = new Vector3(0, _playerRig.Floor, 0);
            _playerRig.Model.Rotation = new Vector3(0, destYaw, 0);
        }
        UpdatePlayerOutfit();
        if (walking && !_walkMode) ToggleWalkMode();
        _focus = Point(FalloutGrid.HexCenter(arrived.Hex) - _layout!.Origin, 0);
        _camera.Size = DefaultGameplayZoom;
        if (!_test && !_checkingNavigation) ClampFocusToScrollBounds();
        UpdateCamera();
        SetCameraFollow(following);
        RefreshDebugTeleportMaps();
        NavigationStatus($"Teleporte Debug → {DestinationName(arrived)} · hex {arrived.Hex}");
        return true;
    }

    private void RefreshDebugItems()
    {
        if (_debugItems == null || _campaign == null) return;
        _debugItems.Clear();
        foreach (DebugGrantableItem item in _campaign.DebugGrantableItems())
        {
            _debugItems.AddItem($"{ItemName(item)} ×{item.Quantity} · {item.OwnerKey.Split(':').Last()}");
            _debugItems.SetItemMetadata(_debugItems.ItemCount - 1, $"{item.OwnerKey}\n{item.ItemKey}");
        }
    }

    // The item's original name (pro_item.msg, as the bag shows it) followed by its PID.
    private string ItemName(DebugGrantableItem item)
    {
        string? name = null;
        if (_objectText != null && _campaign != null)
            try { name = _campaign.InventoryPrototype(_campaign.CurrentMap, item.Source) is { } prototype ? _objectText.Resolve(prototype)?.Name : null; }
            catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException) { GD.Print("DEBUG_ITEM_TEXT_UNAVAILABLE: " + error.Message); }
        return string.IsNullOrWhiteSpace(name) ? $"PID {item.Pid:X8}" : $"{ShortName(name)} (PID {item.Pid:X8})";
    }

    private void DebugKillHostiles()
    {
        if (_campaign == null) return;
        if (_combat != null) { ApplyCombatEvents(_combat.CheatKillHostiles()); NavigationStatus("Debug: hostis da luta mortos"); return; }
        string[] killed = _campaign.DebugKillHostilesOnMap();
        SyncWorldAfterCombat();
        ShowDeathScriptLines();
        NavigationStatus($"Debug: {killed.Length} hostil(is) da área morto(s)");
    }

    private void DebugGrantSelected()
    {
        if (_campaign == null || _debugItems == null || _debugItems.Selected < 0) return;
        string[] keys = _debugItems.GetItemMetadata(_debugItems.Selected).AsString().Split('\n');
        ItemTakeStatus status = _campaign.DebugGrantItem(keys[0], keys[1], 1);
        NavigationStatus(status == ItemTakeStatus.Ready ? "Debug: item no inventário" : $"Debug: item recusado ({status})");
        RefreshBag(); RefreshDebugItems();
    }
}
