using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using Godot;

namespace FalloutRemake.Preview;

public partial class TemplePreview : Node3D
{
	private MapDocument? _map;
	private PreviewLayout? _layout;
	private readonly PreviewHud _hud = new();
	private readonly Camera3D _camera = new() { Projection = Camera3D.ProjectionType.Orthogonal, Near = 0.1f, Far = 700, Size = DefaultGameplayZoom };
	private Node3D _world = new();
	private MultiMeshInstance3D? _floor;
	private MeshInstance3D? _highlight;
	private MeshInstance3D? _arrow;
	private readonly Dictionary<ulong, PreviewObject> _lookup = new();
	private readonly Dictionary<string, StaticBody3D> _bodies = new();
	private readonly Dictionary<PreviewKind, StandardMaterial3D> _materials = new();
	private readonly Dictionary<PreviewKind, Mesh> _meshes = new();
	private readonly Dictionary<PreviewKind, BoxShape3D> _shapes = new();
	private readonly ResourceScope _resources = new();
	private readonly ResourceScope _worldResources = new();
	private BoxMesh? _sharedFloorCellMesh;
	private StandardMaterial3D? _sharedFloorCellMaterial;
	private CylinderMesh? _sharedHighlightMesh;
	private StandardMaterial3D? _sharedHighlightMaterial;
	private StandardMaterial3D? _sharedArrowMaterial;
	private CylinderMesh? _sharedBeaconMesh;
	private StandardMaterial3D? _sharedBeaconMaterial;
	private PreviewObject? _selected;
	private Vector3 _focus;
	// The original's view: hex rows step (16, 12) screen pixels and two hex columns (48, -12), which an orthographic
	// camera reproduces at yaw -30 degrees, looking down 25.7 degrees (hexes 32 pixels wide, rows 12 apart).
	// 1.0 orthographic unit = exactly 32.0 original Fallout 2 pixels, so Size=24 reproduces classic 1280x768/1366x768 framing
	// while MinGameplayZoom=8 allows smooth modern isometric close-ups.
	private const float MinGameplayZoom = 8f;
	private const float MaxGameplayZoom = 24f;
	private const float DefaultGameplayZoom = 23f;
	private static readonly float DefaultIsometricYaw = Mathf.DegToRad(-30);
	private float _yaw = DefaultIsometricYaw;
	private bool _cameraRotationEnabled;
	private MapScrollBounds? _scrollBounds;
	private static readonly float CameraPitch = Mathf.Atan(.4804f);
	private int _elevation;
	private bool _test;
	private bool _blocoATest;
	private bool _blocoBTest;
	private bool _blocoCTest;
	private bool _blocoDTest;
	private bool _prl03Test;
	private bool _prl04Test;
	private bool _prl05Test;
	private bool _templeArchitectureTest;
	private bool _sceneReviewTest;
	private string? _capture;
	private string? _directory;
	private bool _shuttingDown;
	private WorldSession? _campaign;
	private MapCatalog? _mapCatalog;
	private GameData? _gameData;
	private PrototypeCatalog? _runtimePrototypes;
	private TalkingHeadModSources? _talkingHeadSources;
	private string SettingsPath => ProjectSettings.GlobalizePath("res://.local/preview-settings.json");
	private bool IsRpu => (_campaign?.Areas.FirstOrDefault(a => a.Map.Prefix.Header.MapIndex == 3)?.Map ?? _map)?.Source.Sha256 == TempleBarrierEffectProposal.RpuMapHash
		|| DirectoryIsRpu;
	// Offset lookups evaluate IsRpu per object; opening GameData indexes every DAT, so the profile is cached per directory.
	private string? _profileDirectory;
	private bool _directoryIsRpu;
	private bool DirectoryIsRpu
	{
		get
		{
			if (_directory == null) return false;
			if (_profileDirectory != _directory)
			{
				_directoryIsRpu = GetOrLoadGameData(_directory).ResolvedProfile == DataProfile.RestorationProject;
				_profileDirectory = _directory;
			}
			return _directoryIsRpu;
		}
	}

	private GameData GetOrLoadGameData(string directory)
	{
		string full = Path.GetFullPath(directory);
		if (_gameData != null && string.Equals(_gameData.Root, full, StringComparison.OrdinalIgnoreCase))
			return _gameData;
		_gameData = new GameData(directory);
		_runtimePrototypes = new PrototypeCatalog(new ResourceCatalog(_gameData.Read));
		_talkingHeadSources = null;
		return _gameData;
	}

	private TalkingHeadModSources GetTalkingHeadSources()
	{
		if (_directory == null) throw new InvalidOperationException("Game data directory is not configured.");
		GameData data = GetOrLoadGameData(_directory);
		return _talkingHeadSources ??= new TalkingHeadModSources(data);
	}
	private int FirstDoorOffset => IsRpu ? 245760 : 244040;
	private int LockedDoorOffset => IsRpu ? 137796 : 137396;
	private int HealingPotOffset => IsRpu ? 207188 : 206348;
	private int ScriptedChestOffset => IsRpu ? 484212 : 465604;
	private int UpperChestOffset => IsRpu ? 476464 : 458120;
	private int CameronOffset => IsRpu ? 434088 : 425776;
	private int BarrierOffset => IsRpu ? 310340 : 303324;
	private int BlockingLightOffset => IsRpu ? 444872 : 432688;
	private int ExplosiveChestOffset => IsRpu ? 344956 : 337852;

	public override async void _Ready()
	{
		try
		{
			GetTree().AutoAcceptQuit = false;
			// Graphical windows lay out in real pixels instead of shrinking a fixed 900px HUD.
			// Headless retains the configured logical viewport (its native dummy window is 64px).
			if (DisplayServer.GetName() != "headless")
			{
				GetWindow().ContentScaleSize = Vector2I.Zero;
				GetWindow().ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
			}
			AddChild(_camera); _camera.Current = true;
			AddChild(_hud); AddChild(_world);
			InitCombatPresentationLayer();
			_combatTargets.SourceCamera = _camera; AddChild(_combatTargets);
			EnsureInteractionHighlightLayers();
			AddChild(_classicCursor);
			_environment = _resources.Own(new Godot.Environment
			{
				BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new Color("101918"),
				AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = new Color("b2c4b7"), AmbientLightEnergy = 0.65f,
				ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled, TonemapMode = Godot.Environment.ToneMapper.Filmic
			});
			AddChild(new WorldEnvironment { Environment = _environment });
			_sun = new DirectionalLight3D { LightColor = new Color("f0d8ac"), LightEnergy = 1.3f,
				RotationDegrees = new Vector3(-55, -25, 0), ShadowEnabled = true, DirectionalShadowMaxDistance = 180 };
			AddChild(_sun);
			LoadKit(); ApplyLightingMode();
			_hud.ArchitectureRequested = SetArchitecture; _hud.Architecture(ArchitectureActive, _kit != null, _kitStatus);
			_hud.EntryRequested = GoToEntry; _hud.FrameRequested = FrameAll; _hud.OpenRequested = ChooseFolder;
			_hud.ElevationRequested = elevation => TryInspectionElevation(elevation);
			_hud.FilterChanged = (_, _) => ApplyFilters(); _hud.CycleRequested = CycleSelection;
			_hud.InspectionVisibilityChanged = OnInspectionVisibilityChanged;
			_hud.WalkModeRequested = ToggleWalkMode; _hud.ResetWalkerRequested = ResetWalker;
			_hud.DoorUseRequested = UseSelectedDoor;
			_hud.LockpickRequested = UseSelectedLockpick;
			_hud.RestRequested = OpenRestWindow;
			_hud.MedicalRequested = OpenMedicalWindow;
			_hud.ReloadRequested = ReloadActiveWeapon;
			_hud.TrapDisarmRequested = DisarmNearbyTrap;
			_hud.SneakRequested = ToggleSneakMode;
			_hud.ExitRequested = UseExit;
			_hud.SaveRequested = SaveCheckpoint; _hud.LoadRequested = LoadCheckpoint;
			_hud.CharacterFocusRequested = FocusCharacter; _hud.CharacterSheetRequested = OpenCharacterWindow; _hud.SkillSheetRequested = OpenSkillSheet;
			_hud.OriginalFloorRequested = ChangeOriginalFloor;
			_hud.NatureModelsRequested = ChangeNatureModels;
			_hud.DirectionalCoverRequested = ChangeCoverPreference;
			_hud.CompanionAiRequested = ChangeCompanionAiPreference;
			_hud.AutoEndRequested = ChangeAutoEndPreference;
			_hud.StopRequested = StopWalking;
			_hud.RevealActorRequested = ChangeRevealActor;
			_hud.InventoryRequested = OpenInventory;
			_hud.NavigationGridRequested = ChangeNavigationGrid;
			_hud.FrameRouteRequested = FrameRoute;
			_hud.LootRequested = OpenLoot;
			_hud.BagRequested = OpenBag;
			_hud.UseClockRequested = OpenUseClock;
			_hud.ContainerLocateRequested = LocateContainer;
			_hud.CombatEndTurnRequested = EndCombatTurn;
			_hud.CombatLeaveRequested = LeaveCombat;
			_hud.CombatSpeedPresetRequested = OnHudCombatPresetSelected;
			ConnectModularHudActions();
			string[] args = OS.GetCmdlineUserArgs();
			for (int i = 0; i < args.Length; i++)
			{
				if (args[i] == "--data-dir" && i + 1 < args.Length) _directory = args[++i];
				else if (args[i] == "--capture" && i + 1 < args.Length) _capture = args[++i];
				else if (args[i] == "--preview-test") _test = true;
				else if (args[i] == "--modular-hud-test") { _test = true; _modularHudTest = true; }
				else if (args[i] == "--vats-test") { _test = true; _vatsTest = true; }
				else if (args[i] == "--vats-handy-test") { _test = true; _vatsHandyTest = true; }
				else if (args[i] == "--interface-assets-test") { _test = true; _interfaceAssetsTest = true; }
				else if (args[i] == "--fo4-actors-test") { _test = true; _fo4ActorsTest = true; }
				else if (args[i] == "--inventory-drag-test") { _test = true; _inventoryDragTest = true; }
				else if (args[i] == "--companion-inventory-test") { _test = true; _companionInventoryTest = true; }
				else if (args[i] == "--custom-appearance-test") { _test = true; _customAppearanceTest = true; }
				else if (args[i] == "--friendly-interaction-test") { _test = true; _friendlyInteractionTest = true; }
				else if (args[i] == "--talking-head-test") { _test = true; _talkingHeadTest = true; }
				else if (args[i] == "--interface-layout-test") { _test = true; _interfaceAssetsTest = true; _interfaceLayoutTest = true; }
				else if (args[i] == "--combat-target-test") { _test = true; _combatTargetTest = true; }
				else if (args[i] == "--movement-undo-test") { _test = true; _movementUndoTest = true; }
				else if (args[i] == "--overwatch-hud-test") { _test = true; _overwatchHudTest = true; }
				else if (args[i] == "--cov-native-test") { _test = true; _covNativeTest = true; }
				else if (args[i] == "--cover-tall-audit-test") { _test = true; _coverTallAuditTest = true; }
				else if (args[i] == "--cover-wall-corner-test") { _test = true; _coverWallCornerTest = true; }
				else if (args[i] == "--cover-wall-campaign-test") { _test = true; _coverWallCampaignTest = true; }
				else if (args[i] == "--cover-runtime-test") { _test = true; _coverRuntimeTest = true; }
				else if (args[i] == "--cover-hud-test") { _test = true; _coverHudTest = true; }
				else if (args[i] == "--prologue-test") { _test = true; _prologueTest = true; }
				else if (args[i] == "--klamath-test") { _test = true; _klamathTest = true; }
				else if (args[i] == "--debug-arsenal-test") { _test = true; _debugArsenalTest = true; }
				else if (args[i] == "--pistol-presentation-test") { _test = true; _debugArsenalTest = _pistolPresentationTest = true; }
				else if (args[i] == "--firearm-burst-test") { _test = true; _debugArsenalTest = _pistolPresentationTest = _firearmBurstTest = true; _firearmTestPid = 9; }
				else if (args[i] == "--firearm-pid" && i + 1 < args.Length && int.TryParse(args[i + 1], out int firearmPid)) { _firearmTestPid = firearmPid; i++; }
				else if (args[i] == "--klamath-scene-test") { _test = true; _klamathSceneTest = true; }
				else if (args[i] == "--klamath-mall-test") { _test = true; _klamathMallTest = true; }
				else if (args[i] == "--fo4-fire-test") { _test = true; _fo4FireTest = true; }
				else if (args[i] == "--fo4-burst-test") { _test = true; _fo4BurstTest = true; }
				else if (args[i] == "--fo4-gore-test") { _test = true; _fo4GoreTest = true; }
				else if (args[i] == "--klamath-canyon-test") { _test = true; _klamathCanyonTest = true; }
				else if (args[i] == "--klamath-grazing-test") { _test = true; _klamathGrazingTest = true; }
				else if (args[i] == "--klamath-trapping-test") { _test = true; _klamathTrappingTest = true; }
				else if (args[i] == "--klamath-toxic-caves-test") { _test = true; _klamathToxicCavesTest = true; }
				else if (args[i] == "--klamath-day-night-test") { _test = true; _klamathSceneTest = true; _klamathDayNightTest = true; }
				else if (args[i] == "--nature-test") { _test = true; _natureTest = true; }
				else if (args[i] == "--explosive-preparation-test") { _test = true; _explosivePreparationTest = true; }
				else if (args[i] == "--scene-review-test") { _test = true; _sceneReviewTest = true; }
				else if (args[i] == "--temple-architecture-test") { _test = true; _templeArchitectureTest = true; }
				else if (args[i] == "--bloco-a-test") { _test = true; _blocoATest = true; }
				else if (args[i] == "--bloco-b-test") { _test = true; _blocoBTest = true; }
				else if (args[i] == "--bloco-c-test") { _test = true; _blocoCTest = true; }
				else if (args[i] == "--bloco-d-test") { _test = true; _blocoDTest = true; }
				else if (args[i] == "--bloco-f-test") { _test = true; _blocoFTest = true; }
				else if (args[i] == "--prl03-test") { _test = true; _prl03Test = true; }
				else if (args[i] == "--prl04-test") { _test = true; _prl04Test = true; }
				else if (args[i] == "--prl05-test") { _test = true; _prl05Test = true; }
				else if (args[i] == "--wasteland-spears") _wastelandSpearsArgument = true;
				else if (args[i] == "--debug-cheats") _debugCheatsEnabled = true;
				else if (args[i] == "--e2e-test") { _test = true; _e2eTest = true; }
				else if (args[i] == "--bloco-e-test") { _test = true; _blocoETest = true; }
				else if (args[i] == "--polish-capture" && i + 1 < args.Length) { _test = true; _polishCaptureDir = args[++i]; }
				else if (args[i] == "--visual-preferences-smoke") { _test = true; _preferencesStartupTest = true; }
				else if (args[i] == "--no-authored-overrides") _disableAuthoredOverrides = true;
				else if (args[i] == "--authored-dir" && i + 1 < args.Length) _authoredRootOverride = args[++i];
				else if (args[i] == "--map-authoring-test") { _test = true; _mapAuthoringTest = true; }
				else if (args[i] == "--cave-voxel-test") { _test = true; _caveVoxelTest = true; }
				else if (args[i] == "--init-cave-voxels") { _test = true; _initCaveVoxelsMode = true; }
				else if (args[i] == "--export-editor-scene") { _test = true; _editorExportMode = true; }
				else if (args[i] == "--list-editor-maps") { _test = true; _listEditorMapsMode = true; }
				else if (args[i] == "--editor-map" && i + 1 < args.Length) _editorTargetMapStem = args[++i];
				else if (args[i] == "--editor-elev" && i + 1 < args.Length && int.TryParse(args[i + 1], out int edElev)) { _editorTargetElevation = edElev; i++; }
				else if (args[i] == "--editor-out" && i + 1 < args.Length) _editorExportOutPath = args[++i];
				else if (args[i] == "--editor-launch-map" && i + 1 < args.Length) _editorLaunchMapStem = args[++i];
				else throw new ArgumentException($"Argumento desconhecido: {args[i]}");
			}
			// Scripted checks predate combat and walk past ants; CheckCombat turns encounters on for itself.
			if (_test && !_modularHudTest && !_vatsTest && !_vatsHandyTest && !_combatTargetTest && !_interfaceAssetsTest && !_fo4ActorsTest && !_inventoryDragTest && !_companionInventoryTest && !_customAppearanceTest && !_friendlyInteractionTest && !_talkingHeadTest && !_blocoATest && !_blocoBTest && !_blocoCTest && !_blocoDTest && !_blocoETest && !_blocoFTest && !_e2eTest && !_prologueTest && !_klamathTest && !_klamathSceneTest && !_klamathMallTest && !_fo4FireTest && !_fo4BurstTest && !_fo4GoreTest && !_klamathCanyonTest && !_klamathGrazingTest && !_klamathTrappingTest && !_klamathToxicCavesTest && !_mapAuthoringTest && !_caveVoxelTest && !_initCaveVoxelsMode && !_editorExportMode && !_listEditorMapsMode && !_prl03Test && !_prl04Test && !_prl05Test) _hud.SetInspectionVisible(true);
			_combatEncounters = !_test;
			string? preferencesNotice = RestoreVisualPreferences();
			RestoreAnimationPreferences();
			RestoreCombatPreferences();
			RestoreCombatPresentationSettings();
			_directory ??= RestoreGameDataDirectory();
			_classicCursor.SetBusy(true);
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			if (_shuttingDown) return;
			if (_directory != null)
			{
				LoadMap(_directory);
				GD.Print($"WORLD_STARTUP_OK: map {_campaign!.CurrentMap}; {_layout!.Floors.Length} floor cells; {_lookup.Count} source objects.");
			}
			else
			{
				_hud.Status("Escolha a pasta de idioma do Fallout 2 para começar.");
				if (!_test && _capture == null && DisplayServer.GetName() != "headless") ChooseFolder();
			}
			if (preferencesNotice != null) NavigationStatus(preferencesNotice);
			_classicCursor.SetBusy(false);
			// A person starts by choosing a character; automated runs keep the neutral test profile.
			if (_map != null && !_test && _capture == null && string.IsNullOrWhiteSpace(_editorLaunchMapStem)) OpenCharacterWindow();
			if (_test || _capture != null)
			{
				if (_map == null) throw new InvalidDataException("Preview test requires valid game data.");
				await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
				await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
				if (_mapAuthoringTest) { await CheckMapAuthoringOverrides(); await Shutdown(0); return; }
				if (_caveVoxelTest) { await CheckCaveVoxelWalls(); await Shutdown(0); return; }
				if (_initCaveVoxelsMode) { await InitCaveVoxelsForCurrentMap(); await Shutdown(0); return; }
				if (_listEditorMapsMode) { ExportEditorMapCatalogJson(); await Shutdown(0); return; }
				if (_editorExportMode) { await ExportCurrentMapForEditor(); await Shutdown(0); return; }
				if (_preferencesStartupTest) { await CheckVisualPreferencesStartup(); await Shutdown(0); return; }
				if (_modularHudTest) { await CheckModularHud(); await Shutdown(0); return; }
				if (_vatsTest) { await CheckCalledShot(); await CheckVatsTargets(); await CheckVatsQueue(); await CheckVatsKillCam(); await Shutdown(0); return; }
				if (_interfaceAssetsTest) { await CheckInterfaceAssets(); await Shutdown(0); return; }
				if (_fo4ActorsTest) { await CheckFo4Actors(); await Shutdown(0); return; }
				if (_inventoryDragTest) { await CheckInventoryDrag(); await Shutdown(0); return; }
				if (_companionInventoryTest) { await CheckCompanionInventory(); await Shutdown(0); return; }
				if (_customAppearanceTest) { await CheckCustomAppearances(); await Shutdown(0); return; }
				if (_friendlyInteractionTest) { await CheckFriendlyWorld(); await Shutdown(0); return; }
				if (_talkingHeadTest) { await CheckCameronTalkingHead(); await Shutdown(0); return; }
				if (_combatTargetTest) { await CheckCombatTargets(); await Shutdown(0); return; }
				if (_movementUndoTest) { await CheckMovementUndo(); await Shutdown(0); return; }
				if (_overwatchHudTest) { await CheckOverwatchHud(); await Shutdown(0); return; }
				if (_covNativeTest) { CheckMeasuredNatureCover(); await Shutdown(0); return; }
				if (_coverTallAuditTest) { CheckTallNatureCoverAudit(); await Shutdown(0); return; }
				if (_coverWallCornerTest) { CheckTempleWallCorner(); await Shutdown(0); return; }
				if (_coverWallCampaignTest) { await CheckTempleWallCampaign(); await Shutdown(0); return; }
				if (_coverRuntimeTest) { CheckCombatCoverRuntime(); await Shutdown(0); return; }
				if (_coverHudTest) { await CheckCombatCoverHud(); await Shutdown(0); return; }
				if (_prologueTest) { await CheckArroyoPrologue(); await Shutdown(0); return; }
				if (_klamathTest) { await CheckKlamathTravel(); await Shutdown(0); return; }
				if (_debugArsenalTest) { await CheckDebugArsenal(); await Shutdown(0); return; }
				if (_klamathDayNightTest) { await CheckKlamathDayNight(); await Shutdown(0); return; }
				if (_klamathSceneTest) { await CheckKlamathDowntownScene(); await Shutdown(0); return; }
				if (_klamathMallTest) { await CheckKlamathMallScene(); await Shutdown(0); return; }
				if (_fo4FireTest) { await CheckFo4SceneryFire(); await Shutdown(0); return; }
				if (_fo4BurstTest) { await CheckFo4Bursts(); await Shutdown(0); return; }
				if (_fo4GoreTest) { await CheckFo4Gore(); await Shutdown(0); return; }
				if (_klamathCanyonTest) { await CheckKlamathCanyonScene(); await Shutdown(0); return; }
				if (_klamathGrazingTest) { await CheckKlamathGrazingScene(); await Shutdown(0); return; }
				if (_klamathTrappingTest) { await CheckKlamathTrappingScene(); await Shutdown(0); return; }
				if (_klamathToxicCavesTest) { await CheckKlamathToxicCavesScene(); await Shutdown(0); return; }
				if (_vatsHandyTest) { await CheckVatsHandy(); await Shutdown(0); return; }
				if (_natureTest) { await CheckNatureModels(); await Shutdown(0); return; }
				if (_explosivePreparationTest) { await CheckPlacedUsePreview(); await Shutdown(0); return; }
				if (_sceneReviewTest) { await CheckEntityReadability(); await Shutdown(0); return; }
				if (_templeArchitectureTest) { await CheckTempleArchitecture(); await Shutdown(0); return; }
				if (_blocoATest) { await CheckBlocoA(); await Shutdown(0); return; }
				if (_blocoBTest) { await CheckBlocoB(); await Shutdown(0); return; }
				if (_blocoCTest) { await CheckBlocoC(); await Shutdown(0); return; }
				if (_blocoDTest) { await CheckBlocoD(); await Shutdown(0); return; }
				if (_blocoFTest) { await CheckBlocoF(); await Shutdown(0); return; }
				if (_prl03Test) { await CheckPrl04BarterUi(); await Shutdown(0); return; }
				if (_prl04Test) { await CheckPrl04(); await Shutdown(0); return; }
				if (_prl05Test) { await CheckPrl04WorldMapUi(); await Shutdown(0); return; }
				if (_e2eTest) { await Shutdown(await RunEndToEnd()); return; }
				if (_blocoETest) { await CheckBlocoE(); await Shutdown(0); return; }
				if (!string.IsNullOrWhiteSpace(_polishCaptureDir)) { await RunPolishCaptureSuite(_polishCaptureDir); await Shutdown(0); return; }
				if (_test) await CheckPreview();
				if (_test) await CheckTempleArchitecture();
				if (_test) await CheckNavigation();
				if (_test) await CheckDoors();
				if (_test) await CheckCombat();
				if (_test) await CheckCombatLeave();
				if (_test) await CheckPoison();
				if (_test) await CheckWander();
				if (_test) await CheckCriticals();
				if (_test) await CheckHand();
				if (_test) await CheckCombatBag();
				if (_test) await CheckCalledShot();
				if (_test) await CheckVatsTargets();
				if (_test) await CheckVatsQueue();
				if (_test) await CheckVatsKillCam();
				if (_test) await CheckThrow();
				if (_test) await CheckSpearHands();
				if (_test) await CheckPerkWindow();
				if (_test) await CheckRestWindow();
				if (_test) await CheckMedicalWindow();
				if (_test) await CheckReload();
				if (_test) await CheckTraps();
				if (_test) await CheckSneak();
				if (_test) await CheckLockpick();
				if (_test) await CheckSkilldexLockpick();
				if (_test) await CheckTravel();
				if (_test) await CheckWorldTravel();
				if (_test) await CheckCheckpoint();
				if (_test) await CheckCharacterCreation();
				if (_test) await CheckCharacterCamera();
				if (_test) await CheckOriginalFloor();
				if (_test) await CheckStopWalking();
				if (_test) await CheckElevationWalkGuard();
				if (_test) await CheckWallOcclusion();
				if (_test) await CheckObjectText();
				if (_test) await CheckInventoryInspector();
				if (_test) await CheckNavigationGrid();
				if (_test) await CheckRouteHover();
				if (_test) await CheckDoorRouteHover();
				if (_test) await CheckExitRouteHover();
				if (_test) await CheckRouteCamera();
				if (_test) await CheckItemCheckpoint();
				if (_test) await CheckContainerLoot();
				if (_test) await CheckPlayerBag();
				if (_test) await CheckItemReturn();
				if (_test) await CheckContainerRouteHover();
				if (_test) await CheckBagOrigin();
				if (_test) await CheckCarryWeightViews();
				if (_test) await CheckQuantityTransfer();
				if (_test) await CheckScriptedContainer();
				if (_test) await CheckInventoryArtUi();
				if (_test) await CheckPlacedUsePreview();
				if (_test) await CheckEntityReadability();
				if (_test) await CheckVisualPreferences();
				if (_capture != null)
				{
					FocusEntry();
					await Capture(_capture);
				}
				if (_test) _Notification((int)NotificationWMCloseRequest);
				else await Shutdown(0);
			}
		}
		catch (Exception error) { Fail(error); }
	}

	private void LoadMap(string directory)
	{
		var data = GetOrLoadGameData(directory);
		var catalog = new MapCatalog(data.Read("data/maps.txt"));
		var runtimePrototypes = _runtimePrototypes ??= new PrototypeCatalog(new ResourceCatalog(data.Read));
		int initialMapId = ResolveRequestedInitialMapId(catalog) ?? (_klamathMallTest ? PrologueWorldMap.Mall : _klamathGrazingTest ? PrologueWorldMap.Grazing : _klamathTrappingTest ? PrologueWorldMap.TrappingCaves : _klamathToxicCavesTest ? PrologueWorldMap.ToxicCaves : (_klamathCanyonTest || _vatsHandyTest) ? PrologueWorldMap.Canyon : (_klamathTest || _klamathSceneTest || _fo4FireTest || _fo4BurstTest || _fo4GoreTest) ? PrologueWorldMap.Downtown : _covNativeTest || _coverRuntimeTest || _coverHudTest || _prologueTest ? 4 : (_test ? 3 : ArroyoSceneryCatalog.TempleMapId));
		IReadOnlyList<int> sessionMaps = PrologueWorldMap.CampaignMaps.Contains(initialMapId)
			? PrologueWorldMap.CampaignMaps
			: PrologueWorldMap.CampaignMaps.Append(initialMapId).ToArray();
		var campaign = new WorldSession(id => catalog.Load(data, id), sessionMaps, initialMap: initialMapId, runtimePrototype: runtimePrototypes.Get,
			templeProfile: map => TempleNpcDepartureProfile.Create(map,data.Read),arroyoProfile: map => ArroyoRewardProfile.Create(map,data.Read),
			elderProfile: map => ArroyoElderStateProfile.Create(map,data.Read),
			premade: path => CharacterFile.Read(data.Read(path)), aiPackets: _aiPackets = AiPacketCatalog.Read(data.Read("data/ai.txt").Bytes),
			trapProfile: map => TrapProfile(map, data.Read), questProfile: map => ArroyoQuestProfile.Create(map, data.Read),
			scriptProfile: () => ScriptDialogueProfile.Create(data), partyMembers: _partyMembers = ReadPartyMembers(data));
		campaign.CompanionsAutomated = _combatPreferences.CompanionsAutomated;
		campaign.AutoEndCombat = _combatPreferences.AutoEndCombat;
		_campaign = campaign; _mapCatalog = catalog; _directory = directory;
		try { _combatPalette = data.Read("color.pal").Bytes; }
		catch (Exception error) when (error is System.IO.IOException or System.IO.InvalidDataException or KeyNotFoundException) { _combatPalette = null; }
		if (_klamathTest && data.ResolvedProfile == DataProfile.RestorationProject)
			campaign.StartNewGame(PlayerCharacter.Create("Escolhido", new Runtime.Combat.Special(7, 5, 5, 5, 8, 5, 5),
				Array.Empty<CharacterTrait>(), new[] { CharacterSkill.Repair, CharacterSkill.FirstAid, CharacterSkill.Doctor }, 25, 0));
		// Backlog #19: in play the world keeps running during fights; scripted checks keep the original frozen world.
		campaign.LiveWorldRandom = _test ? null : _wanderRandom;
		_sfxPlayer.ConfigureData(directory);
		_floorArt = new FloorArtCatalog(data.Read); _artLists = new ResourceCatalog(data.Read);
		_inventoryArt = new InventoryArtCatalog(data.Read); _unavailableItemArt.Clear();
		LoadObjectText(data); LoadCharacters(data);
		BindCurrentArea();
		BindCharacter();
		_elevation = _editorTargetElevation is int reqElev && _map!.Prefix.Layers.Any(l => l.Elevation == reqElev)
			? reqElev
			: _map!.Prefix.Header.EnteringElevation;
		_hud.Elevation(_elevation);
		BuildWorld(); FocusEntry();
		RequestArroyoBackgroundPreload();
	}
	private void BindCurrentArea()
	{
		WorldArea area = _campaign!.Current;
		_map = area.Map; _doors = area.Doors; _travel = area.Travel;
		_hud.Area(_mapCatalog!.Get(_campaign.CurrentMap).Name.ToUpperInvariant());
		SyncMapAmbientAudio(_campaign.CurrentMap);
		BindStatus();
	}
	private void BindStatus()
	{
		if (_map == null || _campaign == null) return;
		_hud.Status($"{_map.Prefix.Header.Name} · mapa {_campaign.CurrentMap} · {(ArchitectureActive ? "arquitetura do kit 3D" : "formas provisórias")}", monitor: false);
	}

	private void BuildWorld()
	{
		if (_map == null) return;
		ClearPresentationQueue(flushPendingDeaths: false);
		CancelSkilldexTargeting();
		ClearCombatTargetPresentation();
		CloseModularWindow();
		CloseToxicElevator();
		CloseBarrierEffectReview(); CloseUseClock(); CloseExplosivePreparation(); CloseLoot(); CloseBag(); CloseInventory();
		CloseBarterWindow(); CloseWorldMapWindow(); CloseNpcDialogueWindow(); CloseVillageDialogue();
		ClearFloatingSpeech();
		_worldLabels.Clear();
		ResetNpcRouteView();
		_placedUseLayer = null; _placedUseNodes.Clear(); _placedUseVisuals.Clear(); _groundLayer = null; _groundNodes.Clear(); _flyingSpearLayer = null; _coverIndicatorsLayer = null; ForgetBrahminDungLayer();
		_replacementNodes.Clear();
		_containerVisuals.Clear(); _containerVisualRevision = -1;
		CleanupWorldBeforeRebuild();
		LoadActiveMapAuthoring();
		RemoveChild(_world); _world.QueueFree(); _worldResources.Dispose(); _world = new Node3D { Name = "SourceMap" }; AddChild(_world);
		_lookup.Clear(); _bodies.Clear(); _creatureModels.Clear(); _playerRig = null; _selected = null; ResetCritterRuns();
		_layout = PreviewLayout.Create(_map, _elevation);
		_layout = ProjectTempleLayout(_layout);
		_navigation = _doors?.Navigation(_elevation);
		_exitZoneMap = null;
		_walls = _layout.Objects.Where(o => o.Kind == PreviewKind.Wall).ToArray();
		_cutWalls.Clear(); _occlusionDirty = true; _cameraDirty = true; InvalidateInteractionHighlightCaches();
		_sharedFloorCellMesh ??= _resources.Own(new BoxMesh { Size = new Vector3((float)FalloutGrid.FloorWidth * .985f, .08f, 1.97f) });
		_sharedFloorCellMaterial ??= _resources.Own(new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 1 });
		var floorInstances = _worldResources.Own(new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true,
			Mesh = _sharedFloorCellMesh, InstanceCount = _layout.Floors.Length });
		for (int i = 0; i < _layout.Floors.Length; i++)
		{
			PreviewFloor floor = _layout.Floors[i];
			SetMultiMeshInstanceTransform(floorInstances, i, new Transform3D(Basis.Identity, Point(floor.Position, -.065f)));
			float shade = .26f + ((floor.Raw & 0xFFF) % 7) * .012f;
			SetMultiMeshInstanceColor(floorInstances, i, new Color(shade * .94f, shade, shade * .91f));
		}
		_floor = new MultiMeshInstance3D { Name = "OriginalFloorCells", Multimesh = floorInstances,
			MaterialOverride = _sharedFloorCellMaterial, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
		_world.AddChild(_floor);
		_originalFloor = null;
		foreach (PreviewObject obj in _layout.Objects)
		{
			Vector3 size = Dimensions(obj.Kind);
			var body = new StaticBody3D { Name = $"Object_{obj.Source.Offset}", Position = Point(obj.Position, size.Y / 2), CollisionLayer = 1, CollisionMask = 0 };
			body.SetMeta("source_key", obj.Source.Key); body.SetMeta("source_id", obj.Source.Header.Id);
			body.SetMeta("pid", obj.Source.Header.Pid); body.SetMeta("fid", obj.Source.Header.Fid); body.SetMeta("hex", obj.Source.Header.Tile);
			body.AddChild(new MeshInstance3D { Mesh = ObjectMesh(obj.Kind), MaterialOverride = Material(obj.Kind) });
			if (!_shapes.TryGetValue(obj.Kind, out BoxShape3D? shape)) _shapes[obj.Kind] = shape = _resources.Own(new BoxShape3D { Size = size });
			body.AddChild(new CollisionShape3D { Shape = shape });
			ConfigureEntityVisual(obj, body);
			ConfigureActiveTempleBody(obj,body);
			ConfigureCreatureModel(obj, body);
			_world.AddChild(body); _lookup.Add(body.GetInstanceId(), obj); _bodies.Add(obj.Source.Key, body);
		}
		BuildArchitecture();
		ApplyCombatCorpses();
		_sharedHighlightMesh ??= _resources.Own(new CylinderMesh { TopRadius = .72f, BottomRadius = .72f, Height = .025f, RadialSegments = 48 });
		_sharedHighlightMaterial ??= _resources.Own(new StandardMaterial3D { AlbedoColor = new Color(1.0f, 0.86f, 0.14f, 0.28f), Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
			ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true });
		_highlight = new MeshInstance3D { Name = "Selection", Mesh = _sharedHighlightMesh,
			MaterialOverride = _sharedHighlightMaterial, Visible = false };
		_world.AddChild(_highlight);
		_sharedArrowMaterial ??= _resources.Own(new StandardMaterial3D { AlbedoColor = new Color(1.0f, 0.90f, 0.15f), ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, NoDepthTest = true });
		_arrow = new MeshInstance3D { MaterialOverride = _sharedArrowMaterial };
		_world.AddChild(_arrow);
		if (_elevation == _map.Prefix.Header.EnteringElevation)
		{
			_sharedBeaconMesh ??= _resources.Own(new CylinderMesh { TopRadius = .63f, BottomRadius = .63f, Height = .15f, RadialSegments = 32 });
			_sharedBeaconMaterial ??= _resources.Own(new StandardMaterial3D { AlbedoColor = new Color("9dd9a0"), EmissionEnabled = true, Emission = new Color("57795a"), EmissionEnergyMultiplier = .6f });
			var beacon = new MeshInstance3D { Position = new Vector3(0, .1f, 0), Mesh = _sharedBeaconMesh,
				MaterialOverride = _sharedBeaconMaterial };
			_world.AddChild(beacon);
			_world.AddChild(new Label3D { Text = "ENTRADA", Position = new Vector3(0, 1.45f, 0), FontSize = 40, PixelSize = .012f,
				Modulate = new Color("b6edb4"), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true });
		}
		BuildNatureModels();
		_scrollBounds = MapScrollBounds.FromMap(_map, _elevation);
		BuildArroyoTerrain();
		BuildArroyoScenery();
		BuildKlamathTerrain();
		BuildKlamathDowntown();
		BuildKlamathCanyon();
		BuildKlamathGrazing();
		BuildKlamathTrapping();
		BuildKlamathToxicCaves();
		BuildAuthoredMapExtras();
		BuildExitGridZones();
		ApplyCombatCover();
		ClearSelection();
		ApplyFilters();
		BuildNavigation();
		SetOriginalFloor(_useOriginalFloor);
		RefreshPlacedUses();
		RefreshGroundItems();
		RefreshBrahminDung();
		RefreshContainerVisuals(true);
		BuildAppliedSceneryVisuals();
		ApplyWorldVisualCleanup();
	}

	// Kit walls stand TempleArchitecture.WallHeight; picking boxes and the cutaway test follow the drawn height.
	private Vector3 Dimensions(PreviewKind kind) => kind switch
	{
		PreviewKind.Wall => ArchitectureActive ? new Vector3(.86f, (float)TempleArchitecture.WallHeight, .86f) : new Vector3(.88f, .9f, .88f),
		PreviewKind.Door => new Vector3(.85f, ArchitectureActive ? 1.95f : 1.3f, .30f),
		PreviewKind.Critter => new Vector3(.5f, .9f, .5f), PreviewKind.Item => new Vector3(.35f, .25f, .35f),
		PreviewKind.Exit => new Vector3(1.05f, .09f, 1.05f), PreviewKind.Marker => new Vector3(.28f, .12f, .28f),
		_ => new Vector3(.6f, .5f, .6f)
	};
	private StandardMaterial3D Material(PreviewKind kind)
	{
		if (_materials.TryGetValue(kind, out StandardMaterial3D? material)) return material;
		string color = kind switch { PreviewKind.Wall => "ae9c80", PreviewKind.Door => ArchitectureActive ? "8a6438" : "cfad62", PreviewKind.Critter => "c87761",
			PreviewKind.Exit => "59b49e", PreviewKind.Item => "c9c18d", PreviewKind.Marker => "7b87a0", _ => "8d795b" };
		material = _resources.Own(new StandardMaterial3D { AlbedoColor = new Color(color), Roughness = .88f });
		if (kind == PreviewKind.Exit) { material.EmissionEnabled = true; material.Emission = new Color(color); material.EmissionEnergyMultiplier = .35f; }
		_materials.Add(kind, material); return material;
	}
	private Mesh ObjectMesh(PreviewKind kind)
	{
		if (_meshes.TryGetValue(kind, out Mesh? mesh)) return mesh;
		Vector3 size = Dimensions(kind);
		mesh = kind switch
		{
			PreviewKind.Critter => new CapsuleMesh { Radius = .24f, Height = size.Y },
			PreviewKind.Exit or PreviewKind.Marker => new CylinderMesh { TopRadius = size.X / 2, BottomRadius = size.X / 2, Height = size.Y, RadialSegments = 6 },
			PreviewKind.Scenery => new CylinderMesh { TopRadius = .22f, BottomRadius = .30f, Height = size.Y, RadialSegments = 8 },
			_ => new BoxMesh { Size = size }
		};
		_resources.Own(mesh); _meshes.Add(kind, mesh); return mesh;
	}
	private bool VisibleObject(PreviewObject obj)
	{
		if (_campaign?.TempleProgress is { Departure.Phase: NpcDeparturePhase.Hidden } progress && obj.Source.Key == progress.Scripts.Blocks[0].Key) return false;
		if (_campaign?.Current.Scenery.Replaces(obj.Source.Key) == true) return false;
		if (_campaign?.HidesObject(_campaign.CurrentMap, obj.Source.Key) == true && !PresentedOnly(obj.Source.Key)) return false;
		string filter = obj.Kind switch { PreviewKind.Wall => "wall", PreviewKind.Door or PreviewKind.Exit => "exit",
			PreviewKind.Critter => "critter", PreviewKind.Marker => "marker", _ => "scenery" };
		return _hud.Filters[filter] && (!obj.Hidden || _hud.Filters["hidden"]);
	}
	private void ApplyFilters()
	{
		if (_layout == null || _floor == null) return;
		ApplyFloorVisibility();
		ApplyPlacedUseFilter();
		ApplySceneryReplacementFilter();
		if (_authoredWallExtrasRoot != null && IsInstanceValid(_authoredWallExtrasRoot))
			_authoredWallExtrasRoot.Visible = ArchitectureActive && _hud.Filters["wall"];
		if (_authoredExtrasRoot != null && IsInstanceValid(_authoredExtrasRoot))
			_authoredExtrasRoot.Visible = ArchitectureActive && _hud.Filters["scenery"];
		int visible = 0;
		foreach (PreviewObject obj in _layout.Objects)
		{
			bool show = VisibleObject(obj); StaticBody3D body = _bodies[obj.Source.Key];
			body.Visible = show; body.CollisionLayer = show && !PresentedOnly(obj.Source.Key) ? 1u : 0u;
			if (show) visible++;
		}
		_hud.Counts($"{_layout.Floors.Length:N0} células de piso\n{visible:N0} / {_layout.Objects.Length:N0} objetos visíveis");
		if (_selected != null && !VisibleObject(_selected)) ClearSelection();
		_occlusionDirty = true; UpdateWallOcclusion();
		RefreshContainerLocator();
		RefreshNpcRouteView();
		ApplyNatureModels();
		ApplyKlamathFilterVisibility();
		ApplyWorldVisualCleanup();
	}

	private void OnInspectionVisibilityChanged(bool visible)
	{
		if (!visible)
		{
			if (!_cameraRotationEnabled) _yaw = DefaultIsometricYaw;
			_camera.Size = Mathf.Clamp(_camera.Size, MinGameplayZoom, MaxGameplayZoom);
			if (!_test && !_checkingNavigation) ClampFocusToScrollBounds();
		}
		_cameraDirty = true;
		UpdateCamera();
		_lastRouteHoverScreen = new(-9999f, -9999f);
		if (_walkMode && !InCombat && _hoverHex is int activeHex)
		{
			_hud.HoverHex(activeHex, true);
			if (_hoverCost != null) { _hoverCost.Visible = visible; _hoverCost.Text = visible ? activeHex.ToString() : ""; }
		}
		if (_selected != null) SelectObject(_selected);
		else RefreshWorldVisualCleanup();
	}

	public override void _Process(double delta)
	{
		RefreshModularHud();
		RefreshCoverChoice();
		if (_map == null) return;
		RefreshContainerVisuals();
		RunVatsQueue();
		if (InspectorOpen)
		{
			if (_highlight != null && IsInstanceValid(_highlight)) _highlight.Visible = false;
			if (_arrow != null && IsInstanceValid(_arrow)) _arrow.Visible = false;
			UpdateFloatingSpeech(delta);
			CancelSkilldexTargeting(); ClearCombatTargetPresentation(); ClearInteractionHighlights(); ResetFriendlyInteraction(); RefreshWorldCursor(); return;
		}
		RefreshDoorAnimationGates();
		AdvanceTemplePlayback(delta * 0.62);
		AdvanceWalker(delta);
		AdvancePresentationQueue(delta);
		AdvanceCritterRuns(delta);
		UpdateCreatureFacing(delta);
		// Automated checks run game time themselves (poison, wandering, criticals): the clock is part of the checkpoint, so
		// frames between two captures must not move it.
		if (!_test) AdvanceGameTime(delta);
		AdvanceAmbientAudio(delta);
		UpdateArroyoCampfireFlicker(delta);
		UpdateTempleFireFxAndAudio(delta);
		UpdatePlacedExplosiveVisuals(delta);
		UpdateExplosionVfx(delta);
		if (!_checkingNavigation) UpdateCombat(delta);
		float x = (Input.IsPhysicalKeyPressed(Key.D) ? 1 : 0) - (Input.IsPhysicalKeyPressed(Key.A) ? 1 : 0);
		float z = (Input.IsPhysicalKeyPressed(Key.S) ? 1 : 0) - (Input.IsPhysicalKeyPressed(Key.W) ? 1 : 0);
		Vector3 right = new(Mathf.Cos(_yaw), 0, -Mathf.Sin(_yaw));
		Vector3 down = new(Mathf.Sin(_yaw), 0, Mathf.Cos(_yaw));
		if (x != 0 || z != 0) SetCameraFollow(false);
		if (_followActor && !_checkingNavigation && _walkerNode != null && _walker != null) _focus = _walkerNode.Position;
		_focus += (right * x + down * z) * (float)delta * _camera.Size * .55f * (float)EffectiveCameraSpeed;
		if (!_test && !_checkingNavigation) ClampFocusToScrollBounds();
		UpdateCamera();
		UpdateWallOcclusion();
		RefreshCombatTargets();
		if (!_checkingNavigation) UpdateFriendlyInteraction(delta);
		RefreshInteractionHighlights();
		if (!_checkingNavigation && !InCombat)
		{
			RouteHoverAtScreen(GetViewport().GetMousePosition());
		}
		RefreshWorldVisualCleanup();
		UpdateFloatingSpeech(delta);
		UpdateMapLight();
		RefreshWorldCursor();
	}
	private ulong _escapeSeenWhileModalOpenFrame = ulong.MaxValue;

	public override void _Input(InputEvent input)
	{
		if (_map == null) return;
		if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
		if (key.PhysicalKeycode == Key.Escape && InspectorOpen)
		{
			_escapeSeenWhileModalOpenFrame = Engine.GetProcessFrames();
			return;
		}
		if (key.PhysicalKeycode == Key.Space)
		{
			if (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit) return;
			if (!InspectorOpen)
			{
				GetViewport().SetInputAsHandled();
				if (_combat != null) EndCombatTurn();
			}
		}
	}

	private bool CloseTopmostModalOnEscape()
	{
		if (_modularWindow?.Visible == true) { CloseModularWindow(); return true; }
		if (_overwatchWindow?.Visible == true) { _overwatchWindow.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_calledShot?.Visible == true) { _calledShot.Cancel(); return true; }
		if (_barterWindow?.Visible == true) { _barterWindow.PressTalk(); return true; }
		if (_worldMapWindow?.Visible == true) { _worldMapWindow.EmitSignal(Window.SignalName.CloseRequested); return true; }
		if (_npcDialogueWindow?.Visible == true)
		{
			if (_npcDialogueWindow.ReviewVisible) _npcDialogueWindow.ToggleReview();
			else _npcDialogueWindow.EmitSignal(Window.SignalName.CloseRequested);
			return true;
		}
		if (_speechWindow?.Visible == true)
		{
			if (_speechWindow.ReviewVisible) _speechWindow.ToggleReview();
			else _speechWindow.EmitSignal(Window.SignalName.CloseRequested);
			return true;
		}
		if (_elderWindow?.Visible == true) { _elderWindow.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_villageDialogue?.Visible == true) { _villageDialogue.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_characterWindow?.Visible == true) { _characterWindow.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_characterSelection?.Visible == true) { _characterSelection.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_skillSheet?.Visible == true) { _skillSheet.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_perkWindow?.Visible == true) { _perkWindow.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_bag?.Visible == true) { _bag.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_loot?.Visible == true) { _loot.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_inventory?.Visible == true) { _inventory.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_restWindow?.Visible == true) { _restWindow.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_medicalWindow?.Visible == true) { _medicalWindow.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_explosivePreparation?.Visible == true) { _explosivePreparation.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_useClock?.Visible == true) { _useClock.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_barrierEffectReview?.Visible == true) { _barrierEffectReview.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_departureWindow?.Visible == true) { _departureWindow.EmitSignal(AcceptDialog.SignalName.Canceled); return true; }
		if (_debugTeleportPanel?.Visible == true) { _debugTeleportPanel.Visible = false; return true; }
		if (_debugPanel?.Visible == true) { _debugPanel.Visible = false; return true; }
		return false;
	}

	public override void _UnhandledInput(InputEvent input)
	{
		if (_map == null || _overwatchWindow?.Visible == true) return;
		if (_campaign?.OnWorldMap == true && _worldMapWindow?.Visible != true
			&& input is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Enter or Key.KpEnter })
		{
			OpenWorldMapWindow();
			return;
		}
		if (InspectorOpen)
		{
			if (input is InputEventKey { Pressed: true, Echo: false } modalKey)
			{
				if (modalKey.PhysicalKeycode == Key.Escape) { CloseTopmostModalOnEscape(); return; }
				if (modalKey.PhysicalKeycode == Key.I)
				{
					if (_bag?.Visible == true) CloseBag();
					else if (_inventory?.Visible == true) CloseInventory();
				}
				if (modalKey.PhysicalKeycode == Key.J) CloseLoot();
				if (modalKey.PhysicalKeycode == Key.C) CloseSkillSheet();
				if (modalKey.PhysicalKeycode == Key.Y) ClosePerkWindow();
				if (_modularWindow?.Visible == true && _modularWindow.GetMeta("interface_role", "").AsString() == "skilldex")
				{
					if (modalKey.PhysicalKeycode == Key.F) CloseModularWindow();
					else TryHandleSkilldexShortcut(modalKey.PhysicalKeycode);
				}
			}
			return;
		}
		if (input is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape })
		{
			if (Engine.GetProcessFrames() == _escapeSeenWhileModalOpenFrame) return;
			if (_debugTeleportPanel?.Visible == true) { _debugTeleportPanel.Visible = false; return; }
			if (_debugPanel?.Visible == true) { _debugPanel.Visible = false; return; }
			if (TargetingWorldObject) { CancelSkilldexTargeting(notify: true); RefreshWorldCursor(); return; }
			if (_manualTargetMode && _combat == null) { LeaveCombat(); return; }
			OpenHudMenu();
			return;
		}
		if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
		{
			if (!InCombat && TargetingWorldObject) { CancelSkilldexTargeting(notify: true); RefreshWorldCursor(); return; }
			if (!InCombat && _manualTargetMode)
			{
				_manualTargetMode = false;
				UpdatePlayerSpear();
				RefreshModularHud();
			}
			ToggleWalkMode();
			if (_walkMode && !InCombat && !_checkingNavigation) RouteHoverAtScreen(GetViewport().GetMousePosition());
			RefreshWorldCursor(); return;
		}
		if (input is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.M }) { ToggleWalkMode(); RefreshWorldCursor(); return; }
		if (HandleCombatInput(input)) return;
		if (input is InputEventKey { Pressed: true, Echo: false } key)
		{
			if (key.PhysicalKeycode == Key.F) OpenHudSkilldex();
			if (key.PhysicalKeycode == Key.Home) FrameAll();
			if ((_cameraRotationEnabled || _hud.InspectionVisible) && key.PhysicalKeycode == Key.Q) _yaw -= Mathf.Pi / 6;
			if ((_cameraRotationEnabled || _hud.InspectionVisible) && key.PhysicalKeycode == Key.E) _yaw += Mathf.Pi / 6;
			if (key.PhysicalKeycode == Key.U) UseSelectedDoor();
			if (key.PhysicalKeycode == Key.L) UseSelectedLockpick();
			if (key.PhysicalKeycode is Key.Enter or Key.KpEnter) UseExit();
			if (key.PhysicalKeycode == Key.F6) SaveCheckpoint();
			if (key.PhysicalKeycode == Key.F7) LoadCheckpoint();
			if (key.PhysicalKeycode == Key.F10) ToggleDebugPanel();
			if (key.PhysicalKeycode == Key.F11) ToggleDebugTeleportPanel();
			if (key.PhysicalKeycode == Key.F4) OpenHudCheckpoint(false);
			if (key.PhysicalKeycode == Key.F5) OpenHudCheckpoint(true);
			if (key.PhysicalKeycode == Key.C) OpenSkillSheet();
			if (key.PhysicalKeycode == Key.Y) OpenPerkWindow();
			if (key.PhysicalKeycode == Key.I) OpenBag();
			if (key.PhysicalKeycode == Key.G) ChangeNavigationGrid(!_showNavigationGrid);
			if (key.PhysicalKeycode == Key.T) FrameRoute();
			if (key.PhysicalKeycode == Key.O) ExamineCritterUnderMouse();
			if (key.PhysicalKeycode == Key.J && !PickUpGroundItem()) OpenLoot();
			if (key.PhysicalKeycode == Key.Z) ToggleAttackMode();
			if (key.PhysicalKeycode == Key.X) SwitchUnarmedHand();
			TryHandleSkilldexShortcut(key.PhysicalKeycode);
			UpdateCamera();
		}
		if (input is InputEventMouseButton { Pressed: true } mouse)
		{
			if (_hud.MouseOverPanelAt(mouse.Position)) return;
			float minZoom = _hud.InspectionVisible ? 2.5f : MinGameplayZoom;
			float maxZoom = _hud.InspectionVisible ? 160f : MaxGameplayZoom;
			if (mouse.ButtonIndex == MouseButton.WheelUp)
			{
				_camera.Size = Mathf.Clamp(_camera.Size * .86f, minZoom, maxZoom);
				if (!_test && !_checkingNavigation) ClampFocusToScrollBounds();
				UpdateCamera();
			}
			if (mouse.ButtonIndex == MouseButton.WheelDown)
			{
				_camera.Size = Mathf.Clamp(_camera.Size / .86f, minZoom, maxZoom);
				if (!_test && !_checkingNavigation) ClampFocusToScrollBounds();
				UpdateCamera();
			}
			if (mouse.ButtonIndex == MouseButton.Left)
			{
				if (_walkMode) HandleMovementClick(mouse.Position, mouse.DoubleClick);
				else if (_hud.InspectionVisible && !FriendlyHandReady && !_pendingSkillUse.HasValue && _pendingToolUse == null)
					Pick(mouse.Position);
				else TryFriendlyClick(mouse.Position);
			}
		}
		if (input is InputEventMouseMotion motion && (motion.ButtonMask & MouseButtonMask.Middle) != 0 && !_hud.MouseOverPanelAt(motion.Position))
			DragCamera(motion.Relative);
	}
	private void SetCameraRotationEnabled(bool enabled)
	{
		_cameraRotationEnabled = enabled;
		if (!enabled) _yaw = DefaultIsometricYaw;
		if (!_test && !_checkingNavigation) ClampFocusToScrollBounds();
		UpdateCamera();
		NavigationStatus(enabled
			? "Rotação de câmera (Q/E) ativada para teste."
			: "Rotação de câmera (Q/E) bloqueada na perspectiva isométrica original.");
	}
	private bool ShouldEnforcePlayableScrollBounds =>
		_scrollBounds != null && _campaign != null && _campaign.CurrentMap != 3;
	private bool IsHexInPlayableBounds(int tile) =>
		!ShouldEnforcePlayableScrollBounds
		|| _scrollBounds!.ContainsPlayableHex(tile)
		|| (_exitZoneMap != null && _exitZoneMap.ContainsHex(tile))
		|| (_navigation != null && _navigation.IsExit(tile));
	private void ClampFocusToScrollBounds()
	{
		if (_hud.InspectionVisible || _scrollBounds == null || _layout == null) return;
		Vector2 view = GetViewport().GetVisibleRect().Size;
		double aspect = view.Y > 1f ? view.X / view.Y : 16.0 / 9.0;
		double bottomHud = view.Y > 1f && _hud.Modular.Visible
			? Math.Clamp(_hud.Modular.ScreenRect.Size.Y / view.Y, 0.0, 0.22)
			: 0.12;
		GroundPoint clamped = _scrollBounds.ClampCameraFocus(
			new GroundPoint(_focus.X, _focus.Z), _layout.Origin, _camera.Size, aspect, bottomHud);
		_focus = new Vector3((float)clamped.X, _focus.Y, (float)clamped.Z);
	}
	private bool _cameraDirty = true;
	private Vector3 _lastCamFocus;
	private float _lastCamYaw, _lastCamSize;
	private bool _lastCamInspection;
	private Vector2 _lastCamViewport;

	private void UpdateCamera()
	{
		Vector2 viewSize = GetViewport().GetVisibleRect().Size;
		bool inspection = _hud.InspectionVisible;
		if (!_cameraDirty
			&& _explosionCameraShakeOffset == Vector3.Zero
			&& _focus.IsEqualApprox(_lastCamFocus)
			&& Mathf.IsEqualApprox(_yaw, _lastCamYaw)
			&& Mathf.IsEqualApprox(_camera.Size, _lastCamSize)
			&& inspection == _lastCamInspection
			&& viewSize.IsEqualApprox(_lastCamViewport))
			return;
		_cameraDirty = false;
		_lastCamFocus = _focus;
		_lastCamYaw = _yaw;
		_lastCamSize = _camera.Size;
		_lastCamInspection = inspection;
		_lastCamViewport = viewSize;
		// Offset the world view left only when the inspection sidebar is visible so normal gameplay stays centered.
		Vector3 right = new(Mathf.Cos(_yaw), 0, -Mathf.Sin(_yaw));
		float sidebarPx = inspection ? 145f : 0f;
		Vector3 target = _focus + _explosionCameraShakeOffset + right * (_camera.Size * sidebarPx / Math.Max(1, viewSize.Y));
		_camera.Position = target + new Vector3(Mathf.Sin(_yaw) * 128, 128 * Mathf.Tan(CameraPitch), Mathf.Cos(_yaw) * 128);
		_camera.LookAt(target, Vector3.Up);
		UpdateTempleShadowBudget();
		RefreshWorldLabels();
	}
	private void FocusEntry()
	{
		if (_map == null) return;
		SetCameraFollow(false);
		if (_campaign?.CurrentMap == ArroyoSceneryCatalog.TempleMapId && _walkerNode != null && _layout != null)
		{
			// Frame the Chosen One standing on the central Temple of Trials staircase with the carved Vault Dweller
			// entrance, twin burning braziers, and surrounding Arroyo forest framed majestically around him.
			_focus = _walkerNode.Position + new Vector3(0.4f, 0.45f, -1.6f);
		}
		else
		{
			GroundPoint direction = FalloutGrid.Facing(_map.Prefix.Header.EnteringRotation);
			_focus = new Vector3((float)direction.X * 6, 0, (float)direction.Z * 6);
		}
		_camera.Size = DefaultGameplayZoom;
		if (!_test && !_checkingNavigation) ClampFocusToScrollBounds();
		UpdateCamera();
	}
	private void ChangeElevation(int elevation)
	{
		_elevation = elevation; _hud.Elevation(elevation);
		if (_map != null) { BuildWorld(); FrameAll(); }
		if (_debugPanel?.Visible == true) RefreshDebugPanel();
	}
	private bool TryInspectionElevation(int elevation)
	{
		if (elevation == _elevation) return true;
		if (CombatRefuses("trocar de elevação")) { _hud.Elevation(_elevation); return false; }
		if (_walker?.Moving == true)
		{
			_hud.Elevation(_elevation);
			NavigationStatus("Termine ou pare a caminhada antes de mudar a elevação.");
			return false;
		}
		ChangeElevation(elevation); return true;
	}
	private void GoToEntry()
	{
		if (_map == null) return;
		if (!TryInspectionElevation(_map.Prefix.Header.EnteringElevation)) return;
		FocusEntry();
	}
	private void FrameAll()
	{
		if (_layout == null || _layout.Floors.Length == 0) return;
		SetCameraFollow(false);
		float minX = (float)_layout.Floors.Min(f => f.Position.X), maxX = (float)_layout.Floors.Max(f => f.Position.X);
		float minZ = (float)_layout.Floors.Min(f => f.Position.Z), maxZ = (float)_layout.Floors.Max(f => f.Position.Z);
		_focus = new Vector3((minX + maxX) / 2, 0, (minZ + maxZ) / 2);
		float maxZoom = (_hud.InspectionVisible || _test || _checkingNavigation) ? 220f : MaxGameplayZoom;
		_camera.Size = Math.Clamp(Math.Max(maxX - minX, maxZ - minZ) * 1.45f, 16, maxZoom);
		if (!_hud.InspectionVisible && !_test && !_checkingNavigation) ClampFocusToScrollBounds();
		UpdateCamera();
	}
	private void Pick(Vector2 screen)
	{
		Vector3 origin = _camera.ProjectRayOrigin(screen), end = origin + _camera.ProjectRayNormal(screen) * 700;
		PreviewObject? obj = _hud.InspectionVisible ? InspectorObjectAtScreen(screen) : InteractionObjectAtScreen(screen);
		if (obj != null) SelectObject(obj);
		else
		{
			Vector3 direction = end - origin;
			float t = -origin.Y / direction.Y;
			Vector3 point = origin + direction * t;
			int? square = _layout == null ? null : FalloutGrid.SquareAt(new GroundPoint(point.X + _layout.Origin.X, point.Z + _layout.Origin.Z));
			PreviewFloor? floor = _hud.Filters["floor"] ? _layout?.Floors.FirstOrDefault(f => f.Square == square) : null;
			ClearSelection();
			if (floor != null) _hud.Select($"Piso · célula {floor.Square}", $"Elevação  {_elevation}\nID de piso  {floor.Raw & 0xFFF}\nFlags  {(floor.Raw >> 12) & 15}\nValor bruto  0x{floor.Raw:X8}\n\nA célula não define, por si só, uma área caminhável.");
		}
	}
	private void SelectObject(PreviewObject obj)
	{
		_selected = obj; ObjectHeader h = obj.Source.Header;
		Vector3 indicatorPos = Point(obj.Position, .05f);
		GroundPoint rawFacing = FalloutGrid.Facing(h.Rotation);
		Vector3 dir = new((float)rawFacing.X, 0f, (float)rawFacing.Z);
		float circleRadius = .72f;
		if (TryGetKlamathInspectorPose(obj.Source.Key, out Vector3 placedCenter, out float placedYaw, out float placedRadius))
		{
			indicatorPos = new Vector3(placedCenter.X, placedCenter.Y + .06f, placedCenter.Z);
			dir = new Vector3(Mathf.Sin(placedYaw), 0f, Mathf.Cos(placedYaw));
			circleRadius = Math.Clamp(placedRadius, .48f, 1.55f);
		}
		else if (obj.Kind == PreviewKind.Critter && FriendlyIsCorpse(obj) && TryGetCritterWorldAabb(obj, out Aabb corpseBox))
		{
			Vector3 c = corpseBox.GetCenter();
			indicatorPos = new Vector3(c.X, MathF.Max(.06f, corpseBox.Position.Y + .06f), c.Z);
			circleRadius = Math.Clamp(MathF.Max(corpseBox.Size.X, corpseBox.Size.Z) * 0.52f, .62f, 1.35f);
		}
		if (dir.LengthSquared() < 0.001f) dir = Vector3.Back;
		else dir = dir.Normalized();

		_highlight!.Position = indicatorPos;
		_highlight.Scale = new Vector3(circleRadius / .72f, 1f, circleRadius / .72f);

		// Crisp bright-yellow directional circle + facing arrow (visible ONLY in Inspector Mode!)
		Vector3 center = new(indicatorPos.X, indicatorPos.Y + .05f, indicatorPos.Z);
		Vector3 right = new(-dir.Z, 0f, dir.X);
		float arrowLen = MathF.Max(1.05f, circleRadius + 0.55f);
		Vector3 tip = center + dir * arrowLen;
		using var line = new ImmediateMesh();
		line.SurfaceBegin(Mesh.PrimitiveType.Lines);
		const int ringSegs = 40;
		for (int i = 0; i < ringSegs; i++)
		{
			float a0 = i * Mathf.Tau / ringSegs;
			float a1 = (i + 1) * Mathf.Tau / ringSegs;
			Vector3 p0 = center + new Vector3(Mathf.Cos(a0) * circleRadius, 0f, Mathf.Sin(a0) * circleRadius);
			Vector3 p1 = center + new Vector3(Mathf.Cos(a1) * circleRadius, 0f, Mathf.Sin(a1) * circleRadius);
			line.SurfaceAddVertex(p0); line.SurfaceAddVertex(p1);
			// Double-thickness outer rim for instant readability at any zoom
			Vector3 q0 = center + new Vector3(Mathf.Cos(a0) * (circleRadius + 0.045f), 0f, Mathf.Sin(a0) * (circleRadius + 0.045f));
			Vector3 q1 = center + new Vector3(Mathf.Cos(a1) * (circleRadius + 0.045f), 0f, Mathf.Sin(a1) * (circleRadius + 0.045f));
			line.SurfaceAddVertex(q0); line.SurfaceAddVertex(q1);
		}
		// Directional shaft + bold arrowhead pointing strictly toward the object's front (+Z in local space)
		line.SurfaceAddVertex(center); line.SurfaceAddVertex(tip);
		line.SurfaceAddVertex(center + right * 0.03f); line.SurfaceAddVertex(tip + right * 0.03f);
		line.SurfaceAddVertex(center - right * 0.03f); line.SurfaceAddVertex(tip - right * 0.03f);
		Vector3 headBase = tip - dir * 0.34f;
		line.SurfaceAddVertex(tip); line.SurfaceAddVertex(headBase + right * 0.22f);
		line.SurfaceAddVertex(tip); line.SurfaceAddVertex(headBase - right * 0.22f);
		line.SurfaceAddVertex(headBase + right * 0.22f); line.SurfaceAddVertex(headBase - right * 0.22f);
		line.SurfaceEnd();
		_arrow!.Mesh = line;

		bool showGizmo = _hud.InspectionVisible && !InspectorOpen;
		_highlight.Visible = showGizmo;
		_arrow.Visible = showGizmo;
		string title = obj.Kind switch { PreviewKind.Wall => "Parede", PreviewKind.Door => "Porta", PreviewKind.Exit => "Saída",
			PreviewKind.Critter => "Criatura", PreviewKind.Item => "Item", PreviewKind.Marker => "Marcador", _ => "Cenário" };
		title = EntityPresentation.Role(obj.Source) switch { EntityVisualRole.Barrier => "Obstáculo", EntityVisualRole.LightSource => "Fonte de luz", EntityVisualRole.Container => "Recipiente", _ => title };
		string text = $"ID  {h.Id}\nPID  {h.Pid}  (0x{h.Pid:X8})\nFID  {h.Fid}  (0x{h.Fid:X8})\nHex  {h.Tile}    Elevação  {h.Elevation}\nRotação  {h.Rotation}    SID  {h.Sid}\nScript  {h.ScriptIndex}\nFlags  0x{h.Flags:X8}\nOffset  {obj.Source.Offset}\nInventário  {obj.Source.InventoryCount} registros\nDeslocamento do sprite  {h.X}, {h.Y}";
		if (obj.Source.State.TryGetValue("destinationMap", out int destination)) text += $"\n\nDestino: {MapDisplayName(destination)} · mapa {destination}";
		foreach (var (field, label) in new[] { ("destinationTile", "Hex de destino"), ("destinationElevation", "Elevação de destino"), ("destinationRotation", "Rotação de destino") })
			if (obj.Source.State.TryGetValue(field, out int value)) text += $"\n{label}: {value}";
		string navigation = NavigationDetails(obj);
		text = obj.Kind == PreviewKind.Door ? navigation.Trim() + "\n\n" + text : text + navigation;
		if (obj.Kind == PreviewKind.Door && _doors?.Get(obj.Source.Key) is { } doorState) title += doorState.IsOpen ? " aberta" : " fechada";
		PrototypeText? original = OriginalText(obj.Source);
		if (original?.Description is { } description) text = description + "\n\n" + text;
		if (original != null) text += $"\n\nTexto original · {_objectText!.Language}\n{original.Source.Path}\nMensagem  {original.MessageId}";
		string entityDescription = EntityDescription(obj);
		if (entityDescription.Length != 0) text = entityDescription + "\n\n" + text;
		_hud.Select(original?.Name is { } name ? $"{ShortName(name)} · {title} · objeto {h.Id}" : $"{title} · objeto {h.Id}", text);
		PreviewObject[] colocated = _layout!.Objects.Where(o => o.Source.Header.Tile == h.Tile && VisibleObject(o)).ToArray();
		int position = Array.FindIndex(colocated, o => o.Source.Key == obj.Source.Key) + 1;
		_hud.CycleAction(colocated.Length > 1);
		if (colocated.Length > 1) _hud.Select(_hud.SelectionHeading, $"{position}/{colocated.Length} no hex · Próximo alterna os objetos originais.\n\n" + _hud.SelectionDetails);
		_hud.InventoryAction(CanInspectInventory(obj.Source));
		RefreshLootAction();
		RefreshDoorAction();
		RefreshWorldVisualCleanup();
	}
	private void ClearSelection()
	{
		_selected = null;
		_hud.CycleAction(false);
		_hud.InventoryAction(false);
		RefreshLootAction();
		if (_highlight != null) _highlight.Visible = false;
		if (_arrow != null) _arrow.Visible = false;
		_hud.Select("Nenhum elemento selecionado", "Clique em um volume para consultar os IDs e a posição do objeto original.\n\nAs formas e alturas são provisórias.");
		RefreshDoorAction();
	}
	private void CycleSelection()
	{
		if (_selected == null || _layout == null) return;
		PreviewObject[] same = _layout.Objects.Where(o => o.Source.Header.Tile == _selected.Source.Header.Tile && VisibleObject(o)).ToArray();
		int index = Array.FindIndex(same, o => o.Source.Key == _selected.Source.Key);
		if (same.Length > 0) SelectObject(same[(index + 1) % same.Length]);
	}
	private void ChooseFolder()
	{
		var dialog = new FileDialog { FileMode = FileDialog.FileModeEnum.OpenDir, Access = FileDialog.AccessEnum.Filesystem,
			Title = "Escolha a pasta que contém master.dat e critter.dat", UseNativeDialog = true };
		AddChild(dialog);
		dialog.DirSelected += path =>
		{
			try { LoadMap(path); Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
				File.WriteAllText(SettingsPath, JsonSerializer.Serialize(new Dictionary<string, string> { ["GameDataDirectory"] = path })); }
			catch (Exception error) { Fail(error); }
			dialog.QueueFree();
		};
		dialog.Canceled += () => dialog.QueueFree(); dialog.PopupCenteredRatio(.7f);
	}
	private async void Fail(Exception error)
	{
		GD.PushError(_test ? error.ToString() : error.Message); _hud.Status("Não foi possível abrir os dados. Use ‘Abrir dados’ para escolher outra pasta.");
		_hud.Select("Dados indisponíveis", error.Message);
		if (_test || _capture != null) await Shutdown(1);
	}
	private static Vector3 Point(GroundPoint point, float y) => new((float)point.X, y, (float)point.Z);

	private async System.Threading.Tasks.Task Capture(string path)
	{
		if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("Use a graphical display driver for viewport capture.");
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
		using ViewportTexture texture = GetViewport().GetTexture();
		using Image image = texture.GetImage();
		Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
		Error saved = image.SavePng(path);
		if (saved != Error.Ok) throw new IOException($"Capture failed: {saved}");
		GD.Print($"PREVIEW_CAPTURE_OK: {path}");
	}

	private async System.Threading.Tasks.Task CheckPreview()
	{
		int expectedElevation0Count = _map!.ObjectLayers.Single(l => l.Elevation == 0).Objects.Count(o => o.Header.Tile >= 0);
		if (_map == null || _layout == null || _layout.Elevation != 0 || _layout.Objects.Length != expectedElevation0Count || _lookup.Count != expectedElevation0Count)
			throw new InvalidDataException("Elevation 0 preview count mismatch.");
		using var floorInstances = _floor?.Multimesh;
		if (floorInstances?.InstanceCount != _layout.Floors.Length) throw new InvalidDataException("Floor instance mismatch.");
		foreach (PreviewObject obj in _layout.Objects)
		{
			if (_bodies[obj.Source.Key].GetMeta("source_key").AsString() != obj.Source.Key) throw new InvalidDataException("Source metadata mismatch.");
			if (_bodies[obj.Source.Key].GetMeta("source_id").AsInt32() != obj.Source.Header.Id
				|| _bodies[obj.Source.Key].GetMeta("pid").AsInt32() != obj.Source.Header.Pid
				|| _bodies[obj.Source.Key].GetMeta("fid").AsInt32() != obj.Source.Header.Fid
				|| _bodies[obj.Source.Key].GetMeta("hex").AsInt32() != obj.Source.Header.Tile)
				throw new InvalidDataException("Source IDs changed in scene metadata.");
			if (_bodies[obj.Source.Key].Position.DistanceTo(Point(obj.Position, Dimensions(obj.Kind).Y / 2)) > .0001f) throw new InvalidDataException("Object transform mismatch.");
		}
		PreviewObject target = _layout.Objects.First(o => o.Kind == PreviewKind.Door);
		SelectObject(target);
		if (_selected?.Source.Offset != target.Source.Offset) throw new InvalidDataException("Selection metadata mismatch.");
		_focus = Point(target.Position, 0); UpdateCamera();
		await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
		// A vertical ray isolates the original hex, independently of camera orientation.
		Vector3 p = Point(target.Position, 0);
		using var query = PhysicsRayQueryParameters3D.Create(p + Vector3.Up * 5, p - Vector3.Up, 1);
		using var hit = GetWorld3D().DirectSpaceState.IntersectRay(query);
		if (!hit.TryGetValue("collider", out Variant value) || value.AsGodotObject() is not StaticBody3D hitBody
			|| !_lookup.TryGetValue(hitBody.GetInstanceId(), out PreviewObject? picked) || picked.Source.Header.Tile != target.Source.Header.Tile)
			throw new InvalidDataException("Object picking ray missed.");
		ClearSelection();
		Pick(_camera.UnprojectPosition(p + Vector3.Up * 1.2f));
		if (_selected?.Source.Key != target.Source.Key) throw new InvalidDataException("Camera picking failed to select the door.");
		if (_capture != null) await Capture(Path.ChangeExtension(_capture, "selection.png"));
		_hud.Filters["exit"] = false; ApplyFilters();
		if (_bodies[target.Source.Key].CollisionLayer != 0 || _bodies[target.Source.Key].Visible || _selected != null) throw new InvalidDataException("Filtered object remains pickable/selected.");
		_hud.Filters["exit"] = true; ApplyFilters();
		foreach (int elevation in new[] { 1, 2 })
		{
			ChangeElevation(elevation);
			await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
			await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
			int expected = _map.ObjectLayers.Single(l => l.Elevation == elevation).Objects.Count(o => o.Header.Tile >= 0);
			if (_layout!.Elevation != elevation || _lookup.Count != expected || _bodies.Count != expected)
				throw new InvalidDataException("Elevation switching lost objects or included inventory records.");
			GD.Print($"PREVIEW_LAYER_OK: elevation {elevation}; {_layout.Floors.Length} floor cells; {expected} source objects; {_layout.InventoryRecords} inventory records retained outside scene.");
		}
		GoToEntry();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		if (_elevation != 0 || _lookup.Count != expectedElevation0Count) throw new InvalidDataException("Return to entry failed.");
		bool wasInspecting = _hud.InspectionVisible;
		_hud.SetInspectionVisible(false);
		float yaw = _yaw;
		using var clockwise = new InputEventKey { Pressed = true, PhysicalKeycode = Key.E };
		_UnhandledInput(clockwise);
		if (Math.Abs(_yaw - yaw) > .0001f) throw new InvalidDataException("Camera rotation should stay locked by default.");
		SetCameraRotationEnabled(true);
		_UnhandledInput(clockwise);
		if (Math.Abs(_yaw - yaw - Mathf.Pi / 6) > .0001f) throw new InvalidDataException("Camera rotation input failed when enabled.");
		using var counterclockwise = new InputEventKey { Pressed = true, PhysicalKeycode = Key.Q };
		_UnhandledInput(counterclockwise);
		SetCameraRotationEnabled(false);
		_hud.SetInspectionVisible(wasInspecting);
		MapLayoutWriter.Verify(_map);
		ClearSelection(); FocusEntry();
		GD.Print($"PREVIEW_TEST_OK: elevation 0; {_layout!.Floors.Length} floor cells; {_lookup.Count} source objects; metadata, transforms, camera picking/rotation, filters, elevation switching and source bytes verified.");
	}
	public override void _ExitTree() { CloseModularWindow(); _worldResources.Dispose(); _resources.Dispose(); }
	public override void _Notification(int what)
	{
		if (what == NotificationWMCloseRequest) _ = Shutdown(0);
	}
	private async System.Threading.Tasks.Task Shutdown(int code)
	{
		if (_shuttingDown) return;
		_shuttingDown = true; SetProcess(false); SetProcessUnhandledInput(false);
		CloseModularWindow();
		CloseSpeechConsultation();
		CloseExplosivePreparation();
		CloseUseClock();
		CloseBarrierEffectReview();
		// Finish node deletion and managed finalizers while the native engine is still alive.
		for (int i = GetChildCount() - 1; i >= 0; i--) GetChild(i).QueueFree();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		_architectureParts.Clear(); _architectureFloor = Array.Empty<MultiMeshInstance3D>(); _architecture = null; _kit = null; _environment = null; _sun = null;
		_combat = null;
		_worldResources.Dispose(); _resources.Dispose(); _materials.Clear(); _meshes.Clear(); _shapes.Clear(); _bodies.Clear(); _lookup.Clear();
		_floorArtworkMaterials.Clear(); _floorArtworkMesh = null;
		_entityMeshes.Clear(); _entityMaterials.Clear(); _entityShapes.Clear(); _containerVisuals.Clear(); _worldLabels.Clear();
		_placedUseNodes.Clear(); _placedUseVisuals.Clear(); _placedUseLayer = null; _placedExplosiveScene = null; _placedExplosiveSceneLoaded = false; _placedUseMesh = null; _placedUseMaterial = null;
		_activeExplosions.Clear(); _explosionVfxLayer = null; _expUnitQuad = null;
		_expFireballShader = null; _expFireburstShader = null; _expShockwaveShader = null; _expSmokeShader = null; _expDebrisShader = null; _expSparkShader = null;
		_expFireballMat = null; _expFireburstMat = null; _expShockwaveMat = null; _expSmokeMat = null; _expDebrisMat = null; _expSparkMat = null;
		_expFireballTex = null; _expFireburstTex = null; _expShockwaveTex = null; _expSmokeTex = null; _expDebrisTex = null; _expSparkTex = null;
		_groundNodes.Clear(); _groundLayer = null; _groundMesh = null; _groundMaterial = null;
		_replacementNodes.Clear(); _replacementMesh = null; _replacementMaterial = null;
		ClearWallCutoutCache();
		_remappedHumanFo4Cache.Clear();
		_threadedPreloadPaths.Clear();
		ClassicInterfaceAssets.Release();
		ClassicUiFonts.Release();
		CharacterPresentationAssets.Release();
		GC.Collect(); GC.WaitForPendingFinalizers();
		await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
		GetTree().Quit(code);
	}
}
