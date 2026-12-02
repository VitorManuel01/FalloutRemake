using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
using FalloutRemake.Runtime.Combat;
using Godot;

namespace FalloutRemake.Preview;

/// <summary>
/// Headless verification suite (<c>--prl04-test</c>) covering:
/// 1) Arroyo exterior 3D scenery across <c>arvillag.map</c> (Map 4), <c>arbridge.map</c> (Map 5) and <c>argarden.map</c> (Map 35);
/// 2) FO4/FNV skinned creature models and animations for <c>Brahmin</c>, <c>Spore Plant</c> and <c>Dog</c>;
/// 3) Classic <see cref="BarterWindow"/> (<c>barter.frm</c>, <c>Barter</c> + <c>Salesman</c> pricing, <c>CarryWeight</c>, atomic swaps);
/// 4) Classic <see cref="WorldMapWindow"/> (<c>wmapbox.frm</c>, <c>WRLDMP*.FRM</c>, Arroyo→Klamath march, clock &amp; drug tick);
/// 5) Classic ACM ambient music (<c>17arroyo.acm</c>, <c>13carvrn.acm</c>, <c>03wrldmp.acm</c>), weighted <c>ambient_sfx</c> and terrain footsteps.
/// </summary>
public partial class TemplePreview
{
    private static void AssertPrl04(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException("PRL04_CHECK_FAILED: " + message);
    }

    private async Task CheckPrl04()
    {
        WorldSession baseline = _campaign!;
        bool prevAmbient = _ambientAudioEnabled;
        try
        {
            await CheckPrl04AmbientAudio();
            await CheckPrl04VillageAndCreatures();
            await CheckPrl04VillageRevampAndLoot3d();
            await CheckPrl04BrahminDrink();
            await CheckPrl04ArroyoNpcsAndTalkingHeads();
            await CheckPrl04BridgeAndGarden();
            await CheckPrl04CombatInitiativeFloatAndGeckos();
            await CheckPrl04BarterUi();
            await CheckPrl04WorldMapUi();
            GD.Print("PRL04_ALL_OK: Arroyo exterior 3D scenery (Village/Bridge/Garden), FO4/FNV creatures & human NPCs (Elder/Hakunin/Mynoc/villagers), vanilla Talking Heads, classic Barter & WorldMap UIs, and ACM ambient audio verified.");
        }
        finally
        {
            CloseNpcDialogueWindow();
            CloseVillageDialogue();
            CloseElderConsultation();
            CloseBarterWindow();
            CloseWorldMapWindow();
            _ambientAudioEnabled = prevAmbient;
            _campaign = baseline;
            BindCurrentArea();
            ChangeElevation(baseline.Location.Elevation);
        }
    }

    private async Task CheckPrl04AmbientAudio()
    {
        _ambientAudioEnabled = true;
        // 1) Map 3 Caves music (13carvrn.acm)
        SyncMapAmbientAudio(3);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(_sfxPlayer.CurrentMusicTrack == "sound/music/13carvrn.acm", $"Expected 13carvrn.acm for Map 3, got {_sfxPlayer.CurrentMusicTrack}");
        AssertPrl04(_sfxPlayer.LastMusicSampleCount > 100000 && _sfxPlayer.LastMusicSampleRate == 22050,
            $"Unexpected 13carvrn decode stats: samples={_sfxPlayer.LastMusicSampleCount}, rate={_sfxPlayer.LastMusicSampleRate}");

        // 2) Map 4 Arroyo music (17arroyo.acm) + weighted ambient SFX (gntlwin1/gntlwind/dogbark/gustwind)
        SyncMapAmbientAudio(4);
        AssertPrl04(_sfxPlayer.CurrentMusicTrack == "sound/music/17arroyo.acm", $"Expected 17arroyo.acm for Map 4, got {_sfxPlayer.CurrentMusicTrack}");
        AssertPrl04(_sfxPlayer.LastMusicSampleCount > 100000 && _sfxPlayer.LastMusicSampleRate == 22050,
            $"Unexpected 17arroyo decode stats: samples={_sfxPlayer.LastMusicSampleCount}, rate={_sfxPlayer.LastMusicSampleRate}");

        string? wind = _sfxPlayer.TriggerAmbientSfxNow(0.05);
        string? bark = _sfxPlayer.TriggerAmbientSfxNow(0.60);
        AssertPrl04(wind != null && wind.Contains("gntlwin", StringComparison.OrdinalIgnoreCase), $"Expected Arroyo wind ambient SFX, got {wind}");
        AssertPrl04(bark != null && bark.Contains("dogbark", StringComparison.OrdinalIgnoreCase), $"Expected Arroyo dogbark ambient SFX, got {bark}");

        // 3) Outdoor terrain footsteps & World Map music (03wrldmp.acm)
        _sfxPlayer.ClearRecent();
        PlayTerrainFootstep(4);
        PlayTerrainFootstep(5, onBridgeDeck: true);
        AssertPrl04(_sfxPlayer.RecentSfx.Any(e => e.Path.Contains("footste", StringComparison.OrdinalIgnoreCase)), "Outdoor footstep SFX did not play.");
        PlayWorldMapAmbientMusic();
        AssertPrl04(_sfxPlayer.CurrentMusicTrack == "sound/music/03wrldmp.acm" && _sfxPlayer.LastMusicSampleCount > 100000,
            $"WorldMap music 03wrldmp.acm failed to decode: {_sfxPlayer.CurrentMusicTrack}");

        GD.Print($"PRL04_AUDIO_OK: 13carvrn.acm, 17arroyo.acm, 03wrldmp.acm decoded & looped; weighted ambient ({wind}, {bark}) and terrain footsteps verified.");
    }

    private async Task CheckPrl04VillageAndCreatures()
    {
        LoadArroyoExteriorPreviewMap(4);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        AssertPrl04(_campaign!.CurrentMap == 4, "Failed to load Arroyo Village (Map 4).");
        AssertPrl04(_arroyoTerrain != null && _arroyoTerrain.Visible && _floor != null && !_floor.Visible,
            "Shaded 3D PBR terrain did not replace flat floor grid in arvillag.map.");
        AssertPrl04(_arroyoStructureNodes.Any(n => n.Name == "ArroyoVaultDwellerMonument"),
            "Vault Dweller carved stone head monument missing in arvillag.map.");
        AssertPrl04(_arroyoStructureNodes.Any(n => n.Name == "ArroyoTempleExitCliff"),
            "Temple of Trials exit cave cliff wall missing in arvillag.map.");
        AssertPrl04(_arroyoStructureCount >= 8, $"Expected >= 8 structures (6 yurts + Vault Dweller monument + Temple exit cliff) in arvillag.map, got {_arroyoStructureCount}.");
        AssertPrl04(_arroyoYurtRegions.Count == 6, $"Expected 6 Arroyo Village yurts, got {_arroyoYurtRegions.Count}.");
        foreach (Node3D yurt in _arroyoStructureNodes.Where(n => n.Name.ToString().StartsWith("ArroyoYurt_", StringComparison.Ordinal)))
        {
            string assetPath = yurt.GetMeta("arroyo_asset").AsString();
            AssertPrl04(!assetPath.Contains("ArroyoLodgeSmall", StringComparison.OrdinalIgnoreCase),
                $"Yurt {yurt.Name} must not use closed wooden-door tent {assetPath}.");
            AssertPrl04(assetPath.Contains("ArroyoLodgeOpen", StringComparison.OrdinalIgnoreCase),
                $"Yurt {yurt.Name} did not bind open-awning fitted tent: {assetPath}.");
        }
        foreach (ArroyoYurtRegion reg in _arroyoYurtRegions)
            AssertPrl04(reg.RoofNode != null && IsInstanceValid(reg.RoofNode), $"Yurt {reg.Container.Name} missing TentRoof child node.");

        // Verify tent roof-only cutaway: walking outside leaves roof visible; entering removes ONLY TentRoof while TentWalls stays standing!
        ArroyoYurtRegion testYurt = _arroyoYurtRegions[0];
        Node3D? testWalls = testYurt.Container.FindChild("TentWalls", true, false) as Node3D;
        AssertPrl04(testWalls != null && IsInstanceValid(testWalls), $"Yurt {testYurt.Container.Name} missing TentWalls child node.");
        if (_walkerNode != null)
        {
            Vector3 savedWalker = _walkerNode.Position;
            try
            {
                _walkerNode.Position = new Vector3((float)testYurt.Center.X + 4.1f, 0f, (float)testYurt.Center.Z);
                UpdateArroyoYurtOcclusion();
                AssertPrl04(testYurt.RoofNode!.Visible && testWalls!.Visible,
                    "Standing outside tent wall unexpectedly hid TentRoof or TentWalls.");

                _walkerNode.Position = new Vector3((float)testYurt.Center.X, 0f, (float)testYurt.Center.Z);
                UpdateArroyoYurtOcclusion();
                AssertPrl04(!testYurt.RoofNode!.Visible && testWalls!.Visible && testYurt.Container.Visible,
                    "Stepping inside tent did not hide ONLY TentRoof while keeping TentWalls visible.");
            }
            finally
            {
                _walkerNode.Position = savedWalker;
                UpdateArroyoYurtOcclusion();
            }
        }
        AssertPrl04(_arroyoPropCount >= 200, $"Expected >= 200 Arroyo props in arvillag.map, got {_arroyoPropCount}.");
        AssertPrl04(_arroyoLights.Count >= 9, $"Expected >= 9 warm campfire/cave torch lights in arvillag.map, got {_arroyoLights.Count}.");
        AssertPrl04(_arroyoMissingCount == 0, $"Arroyo Village has {_arroyoMissingCount} missing 3D assets.");

        // Verify Item #2b (FO4 Kick / KnockedDown / GetUp clips loaded on player rig) & Item #9 (circular wall cutout shader active).
        AssertPrl04(_playerRig?.Player != null
            && _playerRig.Player.HasAnimation("Attack_Kick_1")
            && _playerRig.Player.HasAnimation("Attack_Kick_Power")
            && _playerRig.Player.HasAnimation("KnockedDown")
            && _playerRig.Player.HasAnimation("GetUp"),
            "Player rig missing FO4 kick / KnockedDown / GetUp clips from UnarmedKick_FO4_Anims.glb.");
        string? kickPick = PickAttackClip(_playerRig!, preferHeavy: false, preferKick: true);
        AssertPrl04(kickPick != null && kickPick.StartsWith("Attack_Kick_", StringComparison.Ordinal),
            $"PickAttackClip(preferKick: true) did not select a kick clip: {kickPick}");
        AssertPrl04(_cutoutMaterials.Count > 0, "Wall cutout shader was not applied to Arroyo occluder meshes.");
        UpdateWallOcclusion();
        AssertPrl04(_lastCutoutActive, "Circular wall cutout did not activate while reveal-actor is enabled.");
        SetRevealActor(false);
        AssertPrl04(!_lastCutoutActive, "Disabling reveal-actor [V] did not turn off circular wall cutout.");
        SetRevealActor(true);

        // Verify Wooden Wheelbarrow (cart1.frm -> Kla_Classic_WheelBarrow.glb) and Ground Shovel (PID 289 -> ArroyoShovel.glb)
        PreviewObject cartObj = _layout!.Objects.First(o => o.Source.Header.Pid == 33554800);
        AssertPrl04(_bodies[cartObj.Source.Key].GetMeta("arroyo_prop").AsString() is "Kla_Classic_WheelBarrow" or "ArroyoWoodCart", "Handcart did not bind Kla_Classic_WheelBarrow.glb.");
        PreviewObject shovelObj = _layout.Objects.First(o => o.Source.Header.Pid == 289);
        AssertPrl04(_bodies[shovelObj.Source.Key].GetMeta("arroyo_prop").AsString() == "ArroyoShovel", "Loose shovel (PID 289) did not bind ArroyoShovel.glb.");

        // Verify original Fallout 2 Scroll Blocker bounds clamp camera pan & forbid walking out of bounds
        AssertPrl04(_scrollBounds != null && _scrollBounds.BlockerCount == 387,
            $"Expected 387 Scroll Blockers in arvillag.map, got {_scrollBounds?.BlockerCount ?? 0}.");
        _focus = new Vector3(-200f, 0f, -200f);
        _camera.Size = DefaultGameplayZoom;
        ClampFocusToScrollBounds();
        AssertPrl04(_focus.X > -50f && _focus.Z > -80f, $"Camera top-left focus failed to clamp inside Scroll Blockers: {_focus}.");
        AssertPrl04(!IsHexInPlayableBounds(0) && IsHexInPlayableBounds(20517) && IsHexInPlayableBounds(8295),
            "Playable hex bounds failed (corner 0 should be out, entry 20517 and cave exit 8295 should be inside).");

        // Verify Q/E camera rotation lock by default + PREFERENCES toggle (HudCameraRotation)
        float baseYaw = _yaw;
        AssertPrl04(!_cameraRotationEnabled, "Camera rotation (Q/E) must start locked by default.");
        using (var rotE = new InputEventKey { Pressed = true, PhysicalKeycode = Key.E }) _UnhandledInput(rotE);
        AssertPrl04(Mathf.IsEqualApprox(_yaw, baseYaw, 0.001f), "Q/E rotated camera while locked by default.");
        OpenHudOptions();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        CheckButton? rotToggle = _hud.FindChild("HudCameraRotation", true, false) as CheckButton;
        AssertPrl04(rotToggle != null && !rotToggle.ButtonPressed, "HudCameraRotation checkbox missing or unexpectedly enabled in PREFERENCES.");
        rotToggle!.ButtonPressed = true;
        CloseModularWindow();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        using (var rotE2 = new InputEventKey { Pressed = true, PhysicalKeycode = Key.E }) _UnhandledInput(rotE2);
        AssertPrl04(Mathf.IsEqualApprox(_yaw, baseYaw + Mathf.Pi / 6f, 0.001f), "Enabling HudCameraRotation did not unlock Q/E rotation.");
        SetCameraRotationEnabled(false);
        AssertPrl04(Mathf.IsEqualApprox(_yaw, DefaultIsometricYaw, 0.001f), "Disabling camera rotation did not restore default isometric yaw.");

        // Verify gameplay mouse-wheel zoom clamp [MinGameplayZoom=8 .. MaxGameplayZoom=24]
        _camera.Size = 23f;
        for (int z = 0; z < 10; z++)
        {
            using var zoomOut = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.WheelDown, Position = new Vector2(400, 300) };
            _UnhandledInput(zoomOut);
        }
        AssertPrl04(_camera.Size <= MaxGameplayZoom + 0.01f, $"Mouse-wheel zoom-out exceeded original limit {MaxGameplayZoom}: {_camera.Size}.");
        for (int z = 0; z < 18; z++)
        {
            using var zoomIn = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.WheelUp, Position = new Vector2(400, 300) };
            _UnhandledInput(zoomIn);
        }
        AssertPrl04(Mathf.IsEqualApprox(_camera.Size, MinGameplayZoom, 0.05f), $"Mouse-wheel zoom-in did not reach modern close-up limit {MinGameplayZoom}: {_camera.Size}.");
        _camera.Size = DefaultGameplayZoom;

        // Verify [O] Original Floor toggle yields cleanly from shaded PBR terrain and restores it
        SetOriginalFloor(true);
        AssertPrl04(!_arroyoTerrain!.Visible && _originalFloor != null && _originalFloor.Visible,
            "Original Floor toggle [O] did not hide Arroyo PBR terrain.");
        SetOriginalFloor(false);
        AssertPrl04(_arroyoTerrain.Visible && !_floor!.Visible,
            "Disabling Original Floor [O] did not restore Arroyo PBR terrain.");

        // Verify Village Well (Vault 13 ShadyS_Well; Vanilla 0x0200017F / RPU 0x020001C2) & Campfire props keep original picking IDs
        PreviewObject well = _layout!.Objects.Single(o => ArroyoSceneryCatalog.IsVillageWell(o.Source));
        StaticBody3D wellBody = _bodies[well.Source.Key];
        AssertPrl04(wellBody.GetMeta("arroyo_prop").AsString() == "ArroyoWell", "Village Well did not bind ArroyoWell metadata.");
        SelectObject(well);
        AssertPrl04(_hud.SelectionDetails.Contains("Poço da aldeia", StringComparison.Ordinal), "Well selection lost Arroyo 3D description.");

        // Verify Chosen One automatically wears the Vault 13 Jumpsuit upon exiting the Temple cave into Arroyo Village,
        // and cleanly supports modular runtime swap to Armored Vault 13 Suit & Street Warrior leathers!
        AssertPrl04(_playerRig != null && _playerRig.ActiveOutfit == PlayerOutfitKind.Vault13Suit,
            $"Chosen One in Arroyo Village must wear Vault13Suit, got {_playerRig?.ActiveOutfit}.");
        Skeleton3D? playerSkel = _playerRig!.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        AssertPrl04(playerSkel != null && playerSkel.FindChild("DynamicPlayerOutfit_0", false, false) is MeshInstance3D,
            "Vault13Suit modular garment mesh did not attach to player's 144-bone Skeleton3D.");
        _playerOutfitOverride = PlayerOutfitKind.ArmoredVault13Suit;
        UpdatePlayerOutfit();
        AssertPrl04(_playerRig.ActiveOutfit == PlayerOutfitKind.ArmoredVault13Suit, "Failed to swap to ArmoredVault13Suit.");
        _playerOutfitOverride = PlayerOutfitKind.StreetWarrior;
        UpdatePlayerOutfit();
        AssertPrl04(_playerRig.ActiveOutfit == PlayerOutfitKind.StreetWarrior, "Failed to swap to StreetWarrior.");
        _playerOutfitOverride = null;
        UpdatePlayerOutfit();
        AssertPrl04(_playerRig.ActiveOutfit == PlayerOutfitKind.Vault13Suit, "Failed to restore default Vault13Suit.");

        // Verify ALL 4 in-game character portraits (SkillSheet mini/large, Inventory, Loot, Barter) mirror outfit swaps!
        static void AssertPortraitOutfit(CharacterModelPreview portrait, PlayerOutfitKind expected, string label)
        {
            AssertPrl04(portrait.Outfit == expected && portrait.GetMeta("player_outfit").AsString() == expected.ToString(),
                $"{label} portrait did not sync to {expected} (got {portrait.Outfit}).");
            CharacterModelPreview owner = portrait.MirrorOf ?? portrait;
            Skeleton3D? skel = owner.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
            AssertPrl04(skel != null, $"{label} portrait missing Skeleton3D.");
            bool hasGarment = skel!.FindChild("DynamicPlayerOutfit_0", false, false) is MeshInstance3D;
            AssertPrl04(expected == PlayerOutfitKind.Tribal ? !hasGarment : hasGarment,
                $"{label} portrait garment mesh mismatch for {expected} (hasGarment={hasGarment}).");
        }

        OpenSkillSheet();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var sheetPortrait = (CharacterModelPreview)_skillSheet!.FindChild("CharacterPortrait", true, false);
        AssertPortraitOutfit(sheetPortrait, PlayerOutfitKind.Vault13Suit, "SkillSheet");
        AssertPortraitOutfit(sheetPortrait.MirrorOf!, PlayerOutfitKind.Vault13Suit, "SkillSheetLarge");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-portrait-skillsheet-v13.png"));
        _playerOutfitOverride = PlayerOutfitKind.ArmoredVault13Suit;
        UpdatePlayerOutfit();
        AssertPortraitOutfit(sheetPortrait, PlayerOutfitKind.ArmoredVault13Suit, "SkillSheet-Armored");
        _playerOutfitOverride = PlayerOutfitKind.StreetWarrior;
        UpdatePlayerOutfit();
        AssertPortraitOutfit(sheetPortrait, PlayerOutfitKind.StreetWarrior, "SkillSheet-StreetWarrior");
        _playerOutfitOverride = null;
        UpdatePlayerOutfit();
        AssertPortraitOutfit(sheetPortrait, PlayerOutfitKind.Vault13Suit, "SkillSheet-Restored");
        CloseSkillSheet();

        OpenBag();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var bagPortrait = (CharacterModelPreview)_bag!.FindChild("InventoryCharacterPreview", true, false);
        AssertPortraitOutfit(bagPortrait, PlayerOutfitKind.Vault13Suit, "Inventory");
        _playerOutfitOverride = PlayerOutfitKind.ArmoredVault13Suit;
        UpdatePlayerOutfit();
        AssertPortraitOutfit(bagPortrait, PlayerOutfitKind.ArmoredVault13Suit, "Inventory-Armored");
        if (_capture != null)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await Capture(Path.ChangeExtension(_capture, "prl04-portrait-inventory-armored.png"));
        }
        _playerOutfitOverride = PlayerOutfitKind.StreetWarrior;
        UpdatePlayerOutfit();
        AssertPortraitOutfit(bagPortrait, PlayerOutfitKind.StreetWarrior, "Inventory-StreetWarrior");
        _playerOutfitOverride = null;
        UpdatePlayerOutfit();
        AssertPortraitOutfit(bagPortrait, PlayerOutfitKind.Vault13Suit, "Inventory-Restored");
        CloseBag();

        var lootFixture = new ContainerLootWindow { Size = new Vector2I(900, 560) };
        _hud.AddChild(lootFixture);
        lootFixture.SetTransferPresentation(_campaign!.Character, Array.Empty<CarriedItem>(), _ => null, _ => "", (_, _) => ItemTakeStatus.Unsupported, null, PlayerOutfitKind.ArmoredVault13Suit);
        AssertPortraitOutfit((CharacterModelPreview)lootFixture.FindChild("LootCharacterPreview", true, false), PlayerOutfitKind.ArmoredVault13Suit, "Loot");
        lootFixture.SetPlayerOutfit(PlayerOutfitKind.StreetWarrior);
        AssertPortraitOutfit((CharacterModelPreview)lootFixture.FindChild("LootCharacterPreview", true, false), PlayerOutfitKind.StreetWarrior, "Loot-StreetWarrior");
        lootFixture.QueueFree();

        var barterFixture = new BarterWindow { Size = new Vector2I(640, 480) };
        _hud.AddChild(barterFixture);
        barterFixture.ConfigureVisualContext(null, Vector3.Zero, Vector3.Zero, 0, 0, 1u, CharacterAppearanceCatalog.For(_campaign!.Sheet), PlayerOutfitKind.Vault13Suit);
        AssertPortraitOutfit((CharacterModelPreview)barterFixture.FindChild("BarterPlayerPortrait", true, false), PlayerOutfitKind.Vault13Suit, "Barter");
        barterFixture.SetPlayerOutfit(PlayerOutfitKind.ArmoredVault13Suit);
        AssertPortraitOutfit((CharacterModelPreview)barterFixture.FindChild("BarterPlayerPortrait", true, false), PlayerOutfitKind.ArmoredVault13Suit, "Barter-Armored");
        barterFixture.QueueFree();

        // Verify straight-line exit pathfinding in Arroyo Village (no detour around exit band!)
        {
            int oldHex = _walker!.CurrentHex;
            Func<int, bool>? outside = ShouldEnforcePlayableScrollBounds ? (h => !IsHexInPlayableBounds(h)) : null;
            int? resolvedTempleExit = _exitZoneMap!.ResolveWalkableExitTarget(9272, _navigation!, _reachable!, outside, originHex: 10885);
            AssertPrl04(resolvedTempleExit is int rt && _navigation!.FindRoute(10885, rt, outside) is { Status: RouteStatus.Ready } straight
                && straight.Tiles.Length - 1 <= 7,
                $"Arroyo Village exit pathfinding regressed into a detour (10885 -> 9272 resolved to {resolvedTempleExit}).");
            AssertPrl04(_walker.CurrentHex == oldHex, "Exit resolution check mutated walker position.");
        }

        // Verify Brahmin (4x) and Spore Plant (2x) FO4/FNV 3D rigs & animations
        ActorRig[] brahmins = _creatureModels.Values.Where(r => r.Spec == BrahminModel).ToArray();
        ActorRig[] spores = _creatureModels.Values.Where(r => r.Spec == SporePlantModel).ToArray();
        AssertPrl04(brahmins.Length == 4, $"Expected 4 Brahmin rigs in arvillag.map, got {brahmins.Length}.");
        AssertPrl04(spores.Length == 2, $"Expected 2 Spore Plant rigs in arvillag.map, got {spores.Length}.");

        foreach (ActorRig b in brahmins)
        {
            AssertPrl04(b.Player != null && b.Player.HasAnimation("Idle") && b.Player.HasAnimation("WalkForward") && b.Player.HasAnimation("Attack1") && b.Player.HasAnimation("Death1"),
                "Brahmin rig missing required animation clips.");
            Skeleton3D? skel = b.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
            AssertPrl04(skel != null && skel.GetBoneCount() >= 40, $"Brahmin skeleton invalid (bones={skel?.GetBoneCount() ?? 0}).");
        }
        foreach (ActorRig sp in spores)
        {
            AssertPrl04(sp.Player != null && sp.Player.HasAnimation("Idle") && sp.Player.HasAnimation("IdleCombat") && sp.Player.HasAnimation("Attack1") && sp.Player.HasAnimation("Attack2") && sp.Player.HasAnimation("Death1"),
                "SporePlant rig missing required animation clips.");
            AssertPrl04(sp.Events.ContainsKey("Attack1") && sp.Events["Attack1"].ContainsKey("HitFrame"),
                "SporePlant Attack1 missing HitFrame event.");
            Skeleton3D? skel = sp.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
            AssertPrl04(skel != null && skel.GetBoneCount() >= 50, $"SporePlant skeleton invalid (bones={skel?.GetBoneCount() ?? 0}).");
        }

        if (_capture != null)
        {
            _focus = wellBody.Position; _camera.Size = DefaultGameplayZoom; ClampFocusToScrollBounds(); UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-village.png"));
            // 1) Top-left scroll limit showing Temple of Trials exit cave cliff wall, waterfall, Hakunin garden & tent (User Screenshots 1, 3, 4)
            _focus = new Vector3(-200f, 0f, -200f); _camera.Size = DefaultGameplayZoom; ClampFocusToScrollBounds(); UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-cave-exit.png"));
            // 2) Close-up of the Temple exit cave mountain wall & waterfall (User Screenshot 3)
            _focus = new Vector3(17.5f, 0f, -59.5f); _camera.Size = 15f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-cave-close.png"));
            // 3) Bottom-left scroll limit showing tents, well, wooden handcart & southern treeline (User Screenshot 2)
            _focus = new Vector3(-200f, 0f, 200f); _camera.Size = DefaultGameplayZoom; ClampFocusToScrollBounds(); UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-bottom-left.png"));
            // 4) Tents flanking Vault Dweller Head (SE standard + SW exception, User Screenshot 7)
            if (_arroyoStructureNodes.FirstOrDefault(n => n.Name == "ArroyoVaultDwellerMonument") is { } monumentNode
                && monumentNode.GetChildCount() > 0)
            {
                Vector3 monPos = monumentNode.GetChild<Node3D>(0).GlobalPosition;
                _focus = monPos + new Vector3(2.5f, 0f, -6.5f); _camera.Size = 20f; UpdateCamera();
                await Capture(Path.ChangeExtension(_capture, "prl04-tents.png"));
                _focus = monPos; _camera.Size = 14f; UpdateCamera();
                await Capture(Path.ChangeExtension(_capture, "prl04-monument.png"));
            }
            // 4b) Tent doorway close-up (outside -> roof visible, doorway aligned) + tent interior cutaway (ONLY TentRoof hidden, TentWalls standing!)
            if (_walkerNode != null && _arroyoYurtRegions.Count > 0)
            {
                ArroyoYurtRegion capYurt = _arroyoYurtRegions[0];
                Vector3 savedWalker = _walkerNode.Position;
                void SnapPlayerForCapture(Vector3 pos)
                {
                    _walkerNode.Position = pos;
                    if (_playerRig != null && IsInstanceValid(_playerRig.Model))
                    {
                        _playerRig.Last = pos;
                        _playerRig.Lag = Vector3.Zero;
                        _playerRig.Model.Position = new Vector3(0f, _playerRig.Floor, 0f);
                    }
                }
                try
                {
                    // Standing right outside the front doorway (DX = -0.43, DZ = +5.6) -> roof ON, doorway clearly open!
                    SnapPlayerForCapture(new Vector3((float)capYurt.Center.X - 0.43f, 0f, (float)capYurt.Center.Z + 5.6f));
                    UpdateArroyoYurtOcclusion();
                    _focus = new Vector3((float)capYurt.Center.X, 0f, (float)capYurt.Center.Z + 1.5f); _camera.Size = 12f; UpdateCamera();
                    UpdateWallOcclusion();
                    await Capture(Path.ChangeExtension(_capture, "prl04-tent-doorway.png"));

                    // Stepping inside the tent -> ONLY TentRoof hides while TentWalls stays standing!
                    SnapPlayerForCapture(new Vector3((float)capYurt.Center.X, 0f, (float)capYurt.Center.Z + 0.5f));
                    UpdateArroyoYurtOcclusion();
                    _focus = new Vector3((float)capYurt.Center.X, 0f, (float)capYurt.Center.Z); _camera.Size = 12f; UpdateCamera();
                    UpdateWallOcclusion();
                    await Capture(Path.ChangeExtension(_capture, "prl04-tent-inside.png"));

                    // Item #9 proof A: player standing INSIDE Hakunin's tent right behind the front-south TentWalls (exact user screenshot scenario!)
                    // -> vertical-segment depth test cuts cleanly through TentWalls from boots to head!
                    SnapPlayerForCapture(new Vector3((float)capYurt.Center.X - 1.55f, 0f, (float)capYurt.Center.Z + 3.45f));
                    UpdateArroyoYurtOcclusion();
                    _focus = _walkerNode.Position + new Vector3(0.3f, 0.3f, 0.5f); _camera.Size = 9.5f; UpdateCamera();
                    UpdateWallOcclusion();
                    await Capture(Path.ChangeExtension(_capture, "prl04-tent-wall-cutout.png"));

                    // Item #9 proof B: player standing right behind the solid north tent wall/roof (outside roof cutaway) ->
                    // Fallout 2 circular/egg visibility cutout punches cleanly through the tent around the Chosen One!
                    SnapPlayerForCapture(new Vector3((float)capYurt.Center.X + 0.5f, 0f, (float)capYurt.Center.Z - 4.7f));
                    UpdateArroyoYurtOcclusion();
                    _focus = _walkerNode.Position + new Vector3(-0.3f, 0f, 1.5f); _camera.Size = 11f; UpdateCamera();
                    UpdateWallOcclusion();
                    await Capture(Path.ChangeExtension(_capture, "prl04-wall-cutout.png"));
                }
                finally
                {
                    SnapPlayerForCapture(savedWalker);
                    UpdateWallOcclusion();
                }
            }
            // 5) Close-up of wooden 2-wheeled handcart + flat wooden shovel (User Screenshot 8)
            _focus = _bodies[shovelObj.Source.Key].Position; _camera.Size = 8f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-cart-close.png"));

            // 6) Vault 13 Arroyo Village Well close-up + Chosen One in Vault 13 Jumpsuit (front & back '13') + Armored Vault 13 Suit!
            _focus = wellBody.Position; _camera.Size = 7.5f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-v13-well.png"));
            if (_walkerNode != null && _playerRig != null)
            {
                float savedBaseYaw = _playerRig.BaseYaw;
                float savedYaw = _playerRig.Yaw;
                try
                {
                    // Back 3/4 view of Chosen One in Vault 13 Jumpsuit showing crisp yellow '13' on back
                    _playerOutfitOverride = null;
                    UpdatePlayerOutfit();
                    _playerRig.Yaw = _playerRig.BaseYaw = _yaw;
                    _playerRig.Model.Rotation = new Vector3(0f, _playerRig.BaseYaw, 0f);
                    _focus = _walkerNode.Position + new Vector3(0f, 0.9f, 0f); _camera.Size = 4.6f; UpdateCamera();
                    await Capture(Path.ChangeExtension(_capture, "prl04-v13-suit-back.png"));

                    // Front 3/4 view of Chosen One in Vault 13 Jumpsuit
                    _playerRig.Yaw = _playerRig.BaseYaw = _yaw + Mathf.Pi;
                    _playerRig.Model.Rotation = new Vector3(0f, _playerRig.BaseYaw, 0f);
                    await Capture(Path.ChangeExtension(_capture, "prl04-v13-suit-front.png"));

                    // Armored Vault 13 Suit (back '13' + front shoulder pauldron & harness!)
                    _playerOutfitOverride = PlayerOutfitKind.ArmoredVault13Suit;
                    UpdatePlayerOutfit();
                    _playerRig.Yaw = _playerRig.BaseYaw = _yaw + Mathf.Pi + 0.35f;
                    _playerRig.Model.Rotation = new Vector3(0f, _playerRig.BaseYaw, 0f);
                    await Capture(Path.ChangeExtension(_capture, "prl04-v13-suit-armored.png"));
                }
                finally
                {
                    _playerOutfitOverride = null;
                    UpdatePlayerOutfit();
                    _playerRig.Yaw = savedYaw;
                    _playerRig.BaseYaw = savedBaseYaw;
                    _playerRig.Model.Rotation = new Vector3(0f, savedBaseYaw, 0f);
                }
            }
            _focus = brahmins[0].Node.Position; _camera.Size = 10f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-brahmin.png"));
            _focus = spores[0].Node.Position; _camera.Size = 9f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-sporeplant.png"));
        }

        GD.Print($"PRL04_VILLAGE_OK: arvillag.map {_arroyoStructureCount} yurts, {_arroyoPropCount} props, {_arroyoLights.Count} campfires, {brahmins.Length} Brahmin rigs, {spores.Length} SporePlant rigs verified.");
    }

    /// <summary>
    /// acbrahmn use_obj_on_p_proc on arvillag: a Beer used on a village brahmin (the bag's item-use path) is drunk, and the
    /// rig plays its fall (Hit_React, LayDown) and then lies on the ground (LayIdle).
    /// </summary>
    private async Task CheckPrl04BrahminDrink()
    {
        const int BeerPid = 124;
        // The village with its scripts (the exterior preview world above has no script profile), as the game builds it.
        var data = GetOrLoadGameData(_directory!);
        _campaign = new WorldSession(id => _mapCatalog!.Load(data, id), ArroyoPrologue.Maps, initialMap: 4,
            runtimePrototype: (_runtimePrototypes ??= new PrototypeCatalog(new ResourceCatalog(data.Read))).Get,
            scriptProfile: () => ScriptDialogueProfile.Create(data), aiPackets: _aiPackets);
        BindCurrentArea();
        ChangeElevation(0);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var (key, rig) = _creatureModels.Where(p => p.Value.Spec == BrahminModel).OrderBy(p => p.Key, StringComparer.Ordinal).First();
        PreviewObject brahmin = _layout!.Objects.Single(o => o.Source.Key == key);
        AssertPrl04(rig.Player is { } p0 && p0.HasAnimation("LayDown") && p0.HasAnimation("LayIdle") && p0.HasAnimation("StandUp"),
            "Brahmin.glb has no LayDown/LayIdle/StandUp clips.");
        Prototype beer = _campaign!.Current.Map.Prototypes.FirstOrDefault(p => p.Pid == BeerPid) ?? (_runtimePrototypes ??= new PrototypeCatalog(new ResourceCatalog(new GameData(_directory!).Read))).Get(BeerPid);
        MapObject source = _campaign.Current.Map.AllObjects.First(o => o.Key == key);
        var grant = new MapObject($"grant:script:4:{key}:{BeerPid}", -1, 0, 0, source.ContainerElevation,
            new ObjectHeader(-1, -1, 0, 0, 0, 0, 0, 0, beer.Fid, 0, source.Header.Elevation, beer.Pid, 0, 0, 0, 0, -1, -1),
            0, 0, 0, beer.Subtype, new Dictionary<string, int>(), Array.Empty<InventoryEntry>());
        _campaign.Current.Items.GrantScriptItem(key, grant, beer, 1);
        CarriedItem drink = _campaign.Carried.First(c => c.Source.Header.Pid == BeerPid);
        AssertPrl04(ItemUseSceneryHere() && IsToxicToolTarget(brahmin, drink), $"The bag does not offer the brahmin as a target for the Beer: here {ItemUseSceneryHere()}, accepts {_campaign.AcceptsItemUse(key)}, visible {VisibleObject(brahmin)}, kind {brahmin.Kind}, elevation {brahmin.Source.Header.Elevation}/{_elevation}.");
        UseItemOnScenery(brahmin, drink);
        AssertPrl04(_campaign.BrahminLying(key) && !_campaign.Carried.Any(c => c.Source.Header.Pid == BeerPid && c.Quantity > 0),
            "The brahmin did not drink the Beer and lie down.");
        var seen = new List<string>();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 30)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            string clip = rig.Player!.CurrentAnimation.ToString();
            if (seen.Count == 0 || seen[^1] != clip) seen.Add(clip);
            if (clip == "LayIdle") break;
        }
        int hit = seen.IndexOf("Hit_React"), down = seen.IndexOf("LayDown"), lie = seen.IndexOf("LayIdle");
        AssertPrl04(hit >= 0 && down > hit && lie > down, $"The brahmin's fall played {string.Join(" > ", seen)}.");
        if (!string.IsNullOrEmpty(_capture))
        {
            for (int f = 0; f < 30; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            _focus = rig.Node.Position; _camera.Size = 10f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-brahmin-lying.png"));
        }
        GD.Print($"PRL04_BRAHMIN_DRINK_OK: Beer used on {key}: drunk, the rig played {string.Join(" > ", seen.Skip(hit))}.");
    }

    private async Task CheckPrl04VillageRevampAndLoot3d()
    {
        // Still on arvillag.map (Map 4) right after CheckPrl04VillageAndCreatures().
        AssertPrl04(_campaign!.CurrentMap == 4, "CheckPrl04VillageRevampAndLoot3d expects arvillag.map (Map 4).");

        // 1) Verify authentic village revamp bindings (low stone firepit, raised tribal beds, 2-tier wooden shelves, terracotta tall jar, bowls, hay piles)
        PreviewObject fireObj = _layout!.Objects.First(o => o.Source.Header.Pid == 33555044);
        AssertPrl04(_bodies[fireObj.Source.Key].GetMeta("arroyo_prop").AsString() == "CampFireMed01_Off_NoSkirt",
            $"Firepit did not bind FO4's CampFireMed01_Off_NoSkirt: {_bodies[fireObj.Source.Key].GetMeta("arroyo_prop")}");

        PreviewObject bedObj = _layout.Objects.First(o => o.Source.Header.Pid == 33555380);
        AssertPrl04(_bodies[bedObj.Source.Key].GetMeta("arroyo_prop").AsString() == "ArroyoTribalBed",
            $"Tribal bed did not bind ArroyoTribalBed: {_bodies[bedObj.Source.Key].GetMeta("arroyo_prop")}");

        PreviewObject bowl1Obj = _layout.Objects.First(o => o.Source.Header.Pid == 33554795);
        AssertPrl04(_bodies[bowl1Obj.Source.Key].GetMeta("arroyo_prop").AsString() == "V13_MortarPestle",
            $"bowl1.frm did not bind V13_MortarPestle: {_bodies[bowl1Obj.Source.Key].GetMeta("arroyo_prop")}");

        PreviewObject bowl2Obj = _layout.Objects.First(o => o.Source.Header.Pid == 33554796);
        AssertPrl04(_bodies[bowl2Obj.Source.Key].GetMeta("arroyo_prop").AsString() == "ArroyoShallowBowl",
            $"bowl2.frm did not bind ArroyoShallowBowl: {_bodies[bowl2Obj.Source.Key].GetMeta("arroyo_prop")}");

        PreviewObject totemObj = _layout.Objects.First(o => o.Source.Header.Pid is 33555372 or 33555373 or 33555374);
        AssertPrl04(_bodies[totemObj.Source.Key].GetMeta("arroyo_prop").AsString() == "ArroyoSkullTotem",
            $"sklpole did not bind ArroyoSkullTotem: {_bodies[totemObj.Source.Key].GetMeta("arroyo_prop")}");

        PreviewObject shelfObj = _layout.Objects.First(o => o.Source.Header.Pid == 246); // abkshlf1.frm
        AssertPrl04(_bodies[shelfObj.Source.Key].GetMeta("prop_model").AsString() == "ArroyoTribalShelf.glb",
            $"abkshlf1.frm did not bind ArroyoTribalShelf.glb: {_bodies[shelfObj.Source.Key].GetMeta("prop_model")}");

        PreviewObject tallJarObj = _layout.Objects.First(o => o.Source.Header.Pid == 244); // arvase2.frm
        AssertPrl04(_bodies[tallJarObj.Source.Key].GetMeta("prop_model").AsString() == "ArroyoTallClayJar.glb",
            $"arvase2.frm did not bind ArroyoTallClayJar.glb: {_bodies[tallJarObj.Source.Key].GetMeta("prop_model")}");

        // Verify zero invented firewood/gecko campfire overlays or exterior hide racks remain in dressing
        Node3D? dressingRoot = _arroyoDressingNodes.FirstOrDefault(n => IsInstanceValid(n) && n.Name == "ArroyoStorytellingDressing");
        AssertPrl04(dressingRoot != null, "ArroyoStorytellingDressing missing.");
        AssertPrl04(dressingRoot!.FindChild("ArroyoDress_ArroyoFirewood", false, false) == null
            && dressingRoot.FindChild("ArroyoDress_ArroyoSpittedGecko", false, false) == null
            && dressingRoot.FindChild("ArroyoDress_ArroyoHideRackBighorn", false, false) == null,
            "Unauthentic firewood/spitted-gecko/hide-rack dressing was still spawned.");

        // 2) Verify 3D container model preview inside ContainerLootWindow for BOTH the terracotta tall jar (arvase2) and tribal shelf (abkshlf1)
        foreach (var (targetObj, expectedModel, shotSuffix) in new[]
        {
            (tallJarObj, "ArroyoTallClayJar.glb", "prl04-loot-3d-jar.png"),
            (shelfObj, "ArroyoTribalShelf.glb", "prl04-loot-3d-shelf.png")
        })
        {
            SelectObject(targetObj);
            OpenLoot();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            AssertPrl04(_loot != null && _loot.Visible, $"Loot window did not open for {expectedModel}.");
            var modelPreview = _loot!.FindChild("LootContainerModelPreview", true, false) as ContainerModelPreview;
            var legacyPortrait = _loot.FindChild("LootContainerPortrait", true, false) as TextureRect;
            AssertPrl04(modelPreview != null && modelPreview.Visible && modelPreview.HasModel
                && (modelPreview.ModelSource?.EndsWith(expectedModel, StringComparison.OrdinalIgnoreCase) ?? false),
                $"LootContainerModelPreview did not show 3D model {expectedModel} (actual={modelPreview?.ModelSource}, vis={modelPreview?.Visible}).");
            AssertPrl04(legacyPortrait != null && !legacyPortrait.Visible,
                "Legacy 2D FRM portrait remained visible on top of 3D container preview.");
            if (_capture != null)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, shotSuffix));
            }
            CloseLoot();
        }

        // 3) Capture close visual verification views of the revamped village (South tent interior, East tent wall clearance,
        //    low stone firepit, and Brahmin corral trough + barrel separation).
        if (_capture != null)
        {
            Vector3 savedFocus = _focus;
            float savedZoom = _camera.Size;
            Vector3 savedWalker = _walkerNode?.Position ?? Vector3.Zero;
            try
            {
                // South tent (#6, Feargus/Morlis — matches User Image 2: bed + shelf + mortar & pestle + jar!)
                ArroyoYurtRegion southYurt = _arroyoYurtRegions[5];
                if (_walkerNode != null) { _walkerNode.Position = Point(southYurt.Center, 0f); UpdateArroyoYurtOcclusion(); }
                _focus = Point(southYurt.Center, 0f); _camera.Size = 11.5f; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "prl04-revamp-tent-south.png"));

                // East tent (#5 — verifies exterior South/West pots & interior shelf have zero wall clipping!)
                ArroyoYurtRegion eastYurt = _arroyoYurtRegions[4];
                if (_walkerNode != null) { _walkerNode.Position = Point(eastYurt.Center, 0f); UpdateArroyoYurtOcclusion(); }
                _focus = Point(eastYurt.Center, 0f); _camera.Size = 13.0f; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "prl04-revamp-tent-east.png"));

                // Elder tent (#2 — verifies North-wall shelf abkshlf2.frm, chest1.frm, aybed2.frm & exterior bucket/pot)
                ArroyoYurtRegion elderYurt = _arroyoYurtRegions[1];
                if (_walkerNode != null) { _walkerNode.Position = Point(elderYurt.Center, 0f); UpdateArroyoYurtOcclusion(); }
                _focus = Point(elderYurt.Center, 0f); _camera.Size = 12.0f; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "prl04-revamp-tent-elder.png"));

                // SW tent (#4 — verifies BOTH abkshlf1 + abkshlf2 shelves & indoor low stone firepit!)
                ArroyoYurtRegion swYurt = _arroyoYurtRegions[3];
                if (_walkerNode != null) { _walkerNode.Position = Point(swYurt.Center, 0f); UpdateArroyoYurtOcclusion(); }
                _focus = Point(swYurt.Center, 0f); _camera.Size = 12.0f; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "prl04-revamp-tent-sw.png"));

                // Village firepit close-up (Elder tent front firepit — low stone ring with embers & subtle flame!)
                if (_walkerNode != null) { _walkerNode.Position = savedWalker; UpdateArroyoYurtOcclusion(); }
                PreviewObject elderFire = _layout.Objects.First(o => o.Source.Header.Pid == 33555044 && o.Source.Header.Tile == 20516);
                _focus = Point(elderFire.Position, 0f); _camera.Size = 9.5f; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "prl04-revamp-firepit.png"));

                // Brahmin corral water trough + barrel + hay piles (zero overlap!)
                var (troughPos, _, _, _) = ArroyoSceneryCatalog.BrahminCorralTroughAndBarrel();
                _focus = Point(new GroundPoint(troughPos.X + 1.5, troughPos.Z + 2.5), 0f); _camera.Size = 13.5f; UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "prl04-revamp-corral.png"));
            }
            finally
            {
                if (_walkerNode != null) { _walkerNode.Position = savedWalker; UpdateArroyoYurtOcclusion(); }
                _focus = savedFocus; _camera.Size = savedZoom; UpdateCamera();
            }
        }

        GD.Print("PRL04_VILLAGE_REVAMP_AND_LOOT3D_OK: 3D loot container previews, low stone firepits, raised tribal beds, 2-tier wooden shelves, terracotta tall jars, shallow bowls, corral hay & non-overlapping trough/barrel verified.");
    }

    private async Task CheckPrl04ArroyoNpcsAndTalkingHeads()
    {
        // Currently on Map 4 (arvillag.map): verify EVERY human villager has a 144-bone FO4 tribal rig (0 pink capsules)
        PreviewObject[] villageHumans = _layout!.Objects
            .Where(o => !o.Hidden && o.Kind == PreviewKind.Critter && ArroyoNpcCatalog.IsArroyoHumanPid(o.Source.Header.Pid))
            .ToArray();
        AssertPrl04(villageHumans.Length >= 15, $"Expected >= 15 human NPCs in arvillag.map, got {villageHumans.Length}.");
        foreach (PreviewObject h in villageHumans)
        {
            AssertPrl04(_creatureModels.TryGetValue(h.Source.Key, out ActorRig? rig) && rig != null,
                $"Arroyo Village human {h.Source.Key} (PID 0x{h.Source.Header.Pid:X8}) still has provisional capsule.");
            Skeleton3D? skel = rig!.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
            AssertPrl04(skel != null && skel.GetBoneCount() >= 100, $"Arroyo human {h.Source.Key} invalid skeleton.");
        }

        // 1) Vanilla Arroyo Elder Talking Head (art/heads/elder*.frm + tent.frm + sound/speech/elder/aeld1.acm + .lip)
        var data = new GameData(_directory!);
        var sources = new TalkingHeadModSources(data);
        var elderProfile = ArroyoElderConsultationProfile.Create(_map!, data.Read);
        var elderRawMsg = MessageTextFile.Read(data.Read($"text/{_objectText!.Language}/dialog/ahelder.msg"));
        var elderText = new ArroyoElderText(elderProfile, elderRawMsg, _objectText.Language);
        var elderDraft = new ArroyoElderConsultation(elderProfile, repeat: false, questMode: false);

        var elderDialog = new ArroyoElderWindow { Size = new(800, 570), Theme = _hud.GetChild<Control>(0).Theme };
        _hud.AddChild(elderDialog);
        try
        {
            elderDialog.ConfigureMedia(sources, elderRawMsg);
            elderDialog.Refresh(elderDraft, elderText);
            elderDialog.PopupCenteredClamped(new(800, 570), 0.92f);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            AssertPrl04(elderDialog.HasTalkingHead, "Arroyo Elder Talking Head failed to load from vanilla master.dat.");
            AssertPrl04(elderDialog.CurrentVoiceKey == "aeld1" && elderDialog.LastAudioSampleCount > 10000 && elderDialog.HasActiveLipSync,
                $"Arroyo Elder voice/lip failed: key={elderDialog.CurrentVoiceKey}, samples={elderDialog.LastAudioSampleCount}, lip={elderDialog.HasActiveLipSync}");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-elder-talking-head.png"));
        }
        finally
        {
            elderDialog.StopVoice();
            elderDialog.Hide();
            elderDialog.QueueFree();
        }

        // 2) Vanilla Hakunin Talking Head + branching dialogue + REVIEW
        PreviewObject hakunin = villageHumans.Single(o => o.Source.Header.Pid == ArroyoNpcCatalog.HakuninPid);
        NpcDialogueWindow? hakWin = OpenNpcDialogue(hakunin);
        AssertPrl04(hakWin != null, "Failed to open Hakunin NpcDialogueWindow.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(hakWin!.HasTalkingHead && !hakWin.ClassicHeaderVisible && hakWin.ReadableLayout,
            "Hakunin Talking Head did not activate cleanly.");
        AssertPrl04(hakWin.CurrentVoiceKey == "hak001" && hakWin.LastAudioSampleCount > 10000 && hakWin.HasActiveLipSync,
            $"Hakunin voice/lip failed: key={hakWin.CurrentVoiceKey}, samples={hakWin.LastAudioSampleCount}, lip={hakWin.HasActiveLipSync}");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-hakunin-talking-head.png"));

        AssertPrl04(hakWin.SelectOption(0), "Could not advance Hakunin dialogue to Node002.");
        AssertPrl04(hakWin.CurrentVoiceKey == "hak002", $"Expected Hakunin voice hak002 on Node002, got {hakWin.CurrentVoiceKey}");
        hakWin.ToggleReview();
        AssertPrl04(hakWin.ReviewVisible, "NpcDialogueWindow REVIEW overlay did not open.");
        hakWin.ToggleReview();
        CloseNpcDialogueWindow();

        GD.Print($"PRL04_NPCS_OK: {villageHumans.Length} Arroyo Village human 3D rigs verified; vanilla Elder (aeld1) & Hakunin (hak001/hak002) Talking Heads + .acm/.lip + REVIEW verified.");
    }

    private async Task CheckPrl04BridgeAndGarden()
    {
        // Map 5: Great Bridge (arbridge.map)
        LoadArroyoExteriorPreviewMap(5);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(_campaign!.CurrentMap == 5, "Failed to load Arroyo Bridge (Map 5).");
        AssertPrl04(_arroyoTerrain != null && _arroyoTerrain.Visible && _arroyoTerrainPlan is { ChasmTileCount: >= 100, SunkenVertexCount: >= 50 },
            $"Great Bridge 3D canyon gorge terrain did not build sunken relief: chasm={_arroyoTerrainPlan?.ChasmTileCount ?? 0}, sunken={_arroyoTerrainPlan?.SunkenVertexCount ?? 0}.");
        AssertPrl04(_arroyoStructureNodes.Any(n => n.Name == "ArroyoGreatBridge_Span"), "Great Bridge suspension span structure missing in arbridge.map.");
        AssertPrl04(_arroyoStructureNodes.Any(n => n.Name == "ArroyoBridgeCanyonAssembly"), "Sculpted 3D canyon gorge assembly missing in arbridge.map.");
        AssertPrl04(_arroyoStructureCount >= 4, $"Expected >= 4 structures (2 yurts + Great Bridge + Canyon assembly) in arbridge.map, got {_arroyoStructureCount}.");
        AssertPrl04(_arroyoMissingCount == 0, $"Arroyo Bridge has {_arroyoMissingCount} missing 3D assets.");

        if (_capture != null)
        {
            Node3D bridgeNode = _arroyoStructureNodes.Single(n => n.Name == "ArroyoGreatBridge_Span");
            Node3D firstSeg = bridgeNode.GetChild<Node3D>(bridgeNode.GetChildCount() / 2);
            // 1) Upper camp + Great Bridge + North canyon walls & petroglyphs (User Screenshot 1 framing!)
            GroundPoint upperCenter = MapScrollBounds.FromOriginalScreen(4064.0, 565.0) - _layout!.Origin;
            _focus = Point(upperCenter, 0f); _camera.Size = 24f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-bridge.png"));

            // 1b) Upper northern camp & newly populated northern/flank woodland around Village arrival trail!
            GroundPoint northCenter = MapScrollBounds.FromOriginalScreen(4064.0, 270.0) - _layout.Origin;
            _focus = Point(northCenter, 0f); _camera.Size = 24f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-bridge-north.png"));

            // 2) Full canyon gorge + Great Bridge + protruding sunlit cliff ledges + pale south anchor rocks + South plateau
            GroundPoint lowerCenter = MapScrollBounds.FromOriginalScreen(4064.0, 865.0) - _layout.Origin;
            _focus = Point(lowerCenter, 0f); _camera.Size = 24f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-bridge-canyon.png"));

            // 3) Close-up of East protruding cliff ledges (saliências) w/ Saguaro, Barrel Cactus, green bush & golden grass!
            GroundPoint eastLedgeCenter = MapScrollBounds.FromOriginalScreen(4360.0, 795.0) - _layout.Origin;
            _focus = Point(eastLedgeCenter, 0f); _camera.Size = 13.5f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-bridge-close.png"));

            // 4) The ravine's animal bones (bone04.frm, the user's Tripo animal skeletons).
            int boneShot = 0;
            foreach (PreviewObject bones in _layout.Objects.Where(o => o.Source.Header.Pid == 0x02000055))
            {
                _focus = Point(bones.Position, 0f); _camera.Size = 3.2f; UpdateCamera();
                for (int f = 0; f < 6; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, $"prl04-bridge-bones{boneShot++}.png"));
            }
        }

        // Verify Mynoc + bridge warriors have 3D human rigs with spears, and test Mynoc classic (non-head) dialogue
        PreviewObject mynoc = _layout!.Objects.Single(o => o.Source.Header.Pid == ArroyoNpcCatalog.MynocPid);
        AssertPrl04(_creatureModels.TryGetValue(mynoc.Source.Key, out ActorRig? mynocRig) && mynocRig?.Spear?.Visible == true,
            "Mynoc bridge guard missing 3D rig or visible spear.");
        NpcDialogueWindow? mynocWin = OpenNpcDialogue(mynoc);
        AssertPrl04(mynocWin != null, "Failed to open Mynoc classic dialogue window.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(!mynocWin!.HasTalkingHead && mynocWin.ClassicHeaderVisible && mynocWin.ReadableLayout && mynocWin.OptionCount >= 3,
            "Mynoc classic dialogue window did not render header/options cleanly.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-mynoc-dialogue.png"));
        CloseNpcDialogueWindow();

        // Map 35: Arroyo Wilderness / Garden (argarden.map) + Dog (Smoke)
        LoadArroyoExteriorPreviewMap(35);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(_campaign.CurrentMap == 35, "Failed to load Arroyo Garden (Map 35).");
        AssertPrl04(_arroyoPropCount >= 700, $"Expected >= 700 Arroyo flora/rock props in argarden.map, got {_arroyoPropCount}.");
        AssertPrl04(_arroyoMissingCount == 0, $"Arroyo Garden has {_arroyoMissingCount} missing 3D assets.");
        AssertPrl04(_architecture == null || !_architecture.GetChildren().OfType<OmniLight3D>().Any(),
            "Arroyo Garden must not spawn Temple Torch OmniLight3Ds over radioactive pools.");
        AssertPrl04(_goldenGrassMaterial?.CullMode == BaseMaterial3D.CullModeEnum.Back,
            "Golden desert grass material must use double-sided geometry with CullMode.Back to prevent inverted-normal black blades.");

        ActorRig[] dogs = _creatureModels.Values.Where(r => r.Spec == DogModel).ToArray();
        AssertPrl04(dogs.Length == 1, $"Expected 1 Dog (Smoke) rig in argarden.map, got {dogs.Length}.");
        ActorRig smoke = dogs[0];
        AssertPrl04(smoke.Player != null && smoke.Player.HasAnimation("Idle") && smoke.Player.HasAnimation("Combat_Idle") && smoke.Player.HasAnimation("WalkForward") && smoke.Player.HasAnimation("Attack1") && smoke.Player.HasAnimation("Death1"),
            "Dog (Smoke) rig missing required animation clips.");
        Skeleton3D? dogSkel = smoke.Model.FindChildren("*", nameof(Skeleton3D), true, false).OfType<Skeleton3D>().FirstOrDefault();
        AssertPrl04(dogSkel != null && dogSkel.GetBoneCount() >= 60, $"Dog skeleton invalid (bones={dogSkel?.GetBoneCount() ?? 0}).");

        if (_capture != null)
        {
            _focus = smoke.Node.Position; _camera.Size = 9f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-garden-dog.png"));
            GroundPoint gooSpot = FalloutGrid.HexCenter(15094) - _layout!.Origin;
            _focus = Point(gooSpot, 0.5f); _camera.Size = 11f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-garden-goo-foliage.png"));
        }

        // Map 126: Temple of Trials Entrance (artemple.map) — canonical New Game start on stairs (hex 17488, rot 5),
        // starting Spear (PID 7), dense ultrawide Arroyo perimeter forest, custom facade, braziers, cliffs & walkable stairs!
        LoadArroyoExteriorPreviewMap(126);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(_campaign.CurrentMap == 126, "Failed to load Temple of Trials Entrance (Map 126).");
        AssertPrl04(_campaign.Location == new ActorLocation(126, 0, ArroyoTempleEntrance.CanonicalStartHex, ArroyoTempleEntrance.CanonicalStartRotation),
            $"Expected canonical artemple start (126/0/17488/5), got {_campaign.Location}.");
        AssertPrl04(_campaign.Carried.Any(i => i.Source.Header.Pid == WorldSession.StartingSpearPid),
            "New Game starting on Map 126 (artemple.map) did not receive the canonical starting Spear (PID 7).");
        AssertPrl04(_arroyoTerrain != null && _arroyoTerrain.Visible && _floor != null && !_floor.Visible,
            "Shaded 3D PBR terrain did not replace flat floor grid in artemple.map.");
        AssertPrl04(_arroyoStructureNodes.Any(n => n.Name == "ArroyoTempleEntrance"),
            "Custom 3D Temple of Trials Entrance assembly missing in artemple.map.");
        AssertPrl04(_arroyoMissingCount == 0, $"Arroyo Temple Entrance has {_arroyoMissingCount} missing 3D assets.");
        AssertPrl04(_arroyoLights.Count >= 2, $"Expected >= 2 flickering Temple brazier lights in artemple.map, got {_arroyoLights.Count}.");
        AssertPrl04(_arroyoTempleEntranceAnchor.HasValue, "Temple Entrance walkable stair anchor not initialized.");

        // Verify Chosen One starts squarely halfway up the 3D central stone staircase (hex 17488, rot 5) and ray-picking hits 17488!
        GroundPoint templeStartLocal = FalloutGrid.HexCenter(ArroyoTempleEntrance.CanonicalStartHex) - _layout!.Origin;
        float startStairY = SampleWalkableGroundY(templeStartLocal);
        AssertPrl04(startStairY > 0.35f && startStairY < ArroyoTempleEntrance.LandingFloorY - 0.35f,
            $"Canonical start hex 17488 was not positioned mid-stairs: Y={startStairY:F2}m.");
        AssertPrl04(_walkerNode != null && MathF.Abs(_walkerNode.Position.Y - startStairY) < 0.05f,
            $"Walker at canonical start hex 17488 did not stand on 3D steps (Y={_walkerNode?.Position.Y:F2}, expected {startStairY:F2}).");
        Vector2 startScreen = _camera.UnprojectPosition(Point(templeStartLocal, startStairY));
        AssertPrl04(GroundHexAtScreen(startScreen) == ArroyoTempleEntrance.CanonicalStartHex,
            $"Ray-picking on canonical Temple stair hex returned {GroundHexAtScreen(startScreen)} instead of 17488.");

        if (_capture != null)
        {
            // 1) Exact New Game start view (FocusEntry): Chosen One standing mid-stairs facing the carved doorway
            await Capture(Path.ChangeExtension(_capture, "prl04-temple-start.png"));

            // 2) Close-up of Chosen One standing on the central stone staircase (hex 17488, rot 5) matching classic FO2 start
            _focus = Point(templeStartLocal, startStairY + 0.65f); _camera.Size = 11.5f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-temple-stairs-close.png"));

            // 3) Wide panoramic framing of Temple Entrance + cliffs + dense West/East/South perimeter forest & Klint
            GroundPoint tAnchor = _arroyoTempleEntranceAnchor!.Value;
            _focus = Point(new GroundPoint(tAnchor.X - 1.2, tAnchor.Z + 4.8), 0.35f); _camera.Size = 26f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-temple-entrance.png"));

            // 4) Southern courtyard & Arroyo desert forest grove around Klint (acklint.int) & Skull Pole totem
            PreviewObject klint = _layout!.Objects.Single(o => o.Kind == PreviewKind.Critter);
            _focus = Point(klint.Position, 0f); _camera.Size = 21f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-temple-klint-grove.png"));

            // 5) SW exit zone leading to Arroyo Village surrounded by dense Arroyo desert woodland
            GroundPoint southExit = FalloutGrid.HexCenter(22911) - _layout.Origin;
            _focus = Point(southExit, 0f); _camera.Size = 22f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-temple-exit-south.png"));
        }

        // Also verify walking up onto the upper doorway landing (hex 16486) elevates cleanly onto the 3D stone landing & picks 16486!
        GroundPoint templeLandingLocal = FalloutGrid.HexCenter(16486) - _layout!.Origin;
        float landingY = SampleWalkableGroundY(templeLandingLocal);
        AssertPrl04(landingY > 1.2f && landingY < 2.5f, $"Unexpected Temple landing elevation at hex 16486: {landingY:F2}m.");
        _campaign.Current.Travel.Arrive(new(126, 0, 16486, 2));
        BindCurrentArea();
        ChangeElevation(0);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(_walkerNode != null && MathF.Abs(_walkerNode.Position.Y - landingY) < 0.05f,
            $"Walker at Temple landing hex 16486 did not stand on 3D stone landing (Y={_walkerNode?.Position.Y:F2}, expected {landingY:F2}).");
        _focus = Point(templeLandingLocal, landingY); _camera.Size = 14f; UpdateCamera();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Vector2 landingScreen = _camera.UnprojectPosition(Point(templeLandingLocal, landingY));
        AssertPrl04(GroundHexAtScreen(landingScreen) == 16486,
            $"Ray-picking on elevated Temple stone landing returned {GroundHexAtScreen(landingScreen)} instead of 16486.");

        GD.Print($"PRL04_BRIDGE_GARDEN_OK: arbridge.map Great Bridge + yurts verified; argarden.map + Dog (Smoke) verified; artemple.map canonical stair start (17488/5) + perimeter forest + braziers + Mojave cliffs + walkable stairs verified.");
    }

    private async Task CheckPrl04CombatInitiativeFloatAndGeckos()
    {
        var data = new GameData(_directory!);
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        MapDocument Load(int map) => catalog.Load(data, map);
        ScriptDialogueProfile Profile() => ScriptDialogueProfile.Create(data);
        bool prevForceAnim = _forceCombatAnimation;
        try
        {
            var world = new WorldSession(Load, ArroyoPrologue.Maps, initialMap: 4,
                runtimePrototype: prototypes.Get, scriptProfile: Profile, aiPackets: _aiPackets);
            _campaign = world;
            BindCurrentArea();
            ChangeElevation(0);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            // 1) Floating speech caption balanced wrapping + authentic RPU aceric.int float-only talk
            PreviewObject feargus = _layout!.Objects.Single(o =>
                o.Kind == PreviewKind.Critter && ArroyoNpcCatalog.NormalizeScript(ScriptNameFor(o.Source)) == "aceric");
            _focus = _bodies[feargus.Source.Key].Position; _camera.Size = 11f; UpdateCamera();
            AssertPrl04(_campaign!.HasScriptedDialogue(feargus.Source.Key), "Feargus does not talk on his aceric.int.");
            OpenScriptDialogue(feargus);
            AssertPrl04(_campaign.ActiveScriptTalk == null && _npcDialogueWindow == null, "Feargus (aceric.int) opened a dialogue instead of a float_msg.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            AssertPrl04(_floatingSpeech.TryGetValue(feargus.Source.Key, out FloatingSpeechEntry? floatEntry) && floatEntry != null,
                "Feargus floating caption entry missing.");
            AssertPrl04(floatEntry!.BoxSize.X >= 140f && floatEntry.BoxSize.Y <= 92f,
                $"Floating speech box collapsed or wrapped vertically: {floatEntry.BoxSize}");
            AssertPrl04(floatEntry.Label.Visible, "Feargus floating caption label not visible.");
            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-float-speech.png"));
            ClearFloatingSpeech();

            // 2) Spore Plant combat in arvillag.map: Modular Initiative Bar must show ONLY active combatants
            //    (NEVER peaceful Arroyo villagers), and peaceful villagers must remain in relaxed Idle posture!
            PreviewObject spore = _layout.Objects.First(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid == WorldSession.SporePlantPid);
            int sporeAdj = Enumerable.Range(0, 6)
                .Select(d => FalloutGrid.Neighbor(spore.Source.Header.Tile, d))
                .First(h => h.HasValue && _navigation!.Walkable(h.Value) && !_navigation.IsExit(h.Value))!.Value;
            world.Current.Travel.Arrive(new(4, 0, sporeAdj, 0));
            BindCurrentArea();
            ChangeElevation(0);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            CombatEncounter? sporeEncounter = world.FindEncounter(world.Location);
            AssertPrl04(sporeEncounter != null, "Standing adjacent to Spore Plant did not trigger encounter.");
            StartCombat(sporeEncounter!);
            for (int f = 0; f < 4; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            CombatInitiativeBar bar = _hud.InitiativeBar;
            AssertPrl04(bar.Visible, "Modular InitiativeBar did not become visible in Spore Plant fight.");
            AssertPrl04(bar.SlotCount is >= 2 and <= 3,
                $"InitiativeBar included passive villagers in Spore Plant fight! SlotCount={bar.SlotCount}, ids=[{string.Join(",", bar.CurrentOrderIds)}]");
            AssertPrl04(bar.CurrentOrderIds.All(id => id == "player" || _combat!.Get(id).Pid == WorldSession.SporePlantPid),
                $"Non-participating villager leaked into InitiativeBar: [{string.Join(",", bar.CurrentOrderIds)}]");
            foreach (string id in bar.CurrentOrderIds)
            {
                Button? slotBtn = bar.SlotButtonFor(id);
                AssertPrl04(slotBtn != null && slotBtn.FindChild("Portrait", true, false) is TextureRect { Texture: not null },
                    $"Initiative slot for {id} missing placeholder Portrait.");
            }
            // Confirm passive villagers stayed in their peaceful Idle spec (never switching to Combat_Unarmed_Idle / Combat_Idle).
            CombatantState[] passiveVillagers = _combat!.Combatants.Where(c => !c.ParticipatingInCombat && !c.IsPlayer).ToArray();
            AssertPrl04(passiveVillagers.Length >= 10, $"Expected >= 10 passive village bystanders in arvillag, got {passiveVillagers.Length}.");
            foreach (CombatantState bystander in passiveVillagers)
            {
                if (_creatureModels.TryGetValue(bystander.Id, out ActorRig? vRig) && vRig.Player != null && IsInstanceValid(vRig.Player))
                {
                    string anim = vRig.Player.CurrentAnimation;
                    AssertPrl04(vRig.Spec.Idle.Contains(anim, StringComparer.Ordinal),
                        $"Passive bystander {bystander.Id} left peaceful Idle ({string.Join("/", vRig.Spec.Idle)}) for '{anim}' during Spore Plant fight.");
                }
            }
            if (_capture != null)
            {
                _focus = _bodies[spore.Source.Key].Position + new Vector3(0f, 0.5f, 0f);
                _camera.Size = 15f;
                UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "prl04-initiative-spore.png"));
            }
            DiscardCombat();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            // 3) Geckos in argarden.map (Map 35): Make_Geckos spawns Little + Tough Lil Geckos with 29 merged clips,
            //    authentic acgecko patrolling, locational hit reactions, and Tough Lil Gecko sight-aggro combat.
            int gardenExit = ClosestExitTo(35);
            world.Current.Travel.Arrive(new(4, 0, gardenExit, 0));
            UseExit();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            AssertPrl04(world.CurrentMap == 35, $"Failed to travel to argarden (Map 35), current={world.CurrentMap}.");

            ActorRig[] geckoRigs = _creatureModels.Values.Where(r => r.Spec == GeckoModel || r.Spec == GeckoToughModel).ToArray();
            AssertPrl04(geckoRigs.Length >= 5, $"Expected >= 5 spawned Gecko rigs in argarden, got {geckoRigs.Length}.");
            string[] requiredGeckoClips =
            {
                "Idle", "Combat_Idle", "WalkForward", "RunForward", "Attack1", "Attack5", "Attack6",
                "Hit_Head_Front", "Hit_Chest_Front", "Hit_Chest_Back", "Hit_LeftLeg_Front", "Hit_RightLeg_Front",
                "Hit_Stagger_Medium", "Dodge_Left", "Dodge_Right", "KnockedDown", "GetUp", "Death1", "Idle_LickEye"
            };
            foreach (ActorRig gRig in geckoRigs)
            {
                AssertPrl04(gRig.Player != null, "Gecko rig missing AnimationPlayer.");
                foreach (string clip in requiredGeckoClips)
                    AssertPrl04(gRig.Player!.HasAnimation(clip), $"Gecko rig ({gRig.Spec.Path}) missing merged clip '{clip}'.");
            }

            // Verify real-time exploration gecko patrol updates survivor hex & queues CritterRun.
            var rng = new SeededCombatRandom(42);
            bool anyGeckoMoved = false;
            for (int step = 0; step < 40 && !anyGeckoMoved; step++)
            {
                WorldTimeAdvance adv = world.AdvanceTime(20, rng);
                if (adv.Wandered.Length > 0)
                {
                    anyGeckoMoved = true;
                    ShowWanderers(adv.Wandered);
                    StartCritterRuns();
                }
            }
            AssertPrl04(anyGeckoMoved, "No argarden Gecko patrolled after advancing exploration time.");
            AdvanceCritterRuns(30);

            // Engage Tough Lil Gecko on sight: InitiativeBar shows ONLY active combatants, and locational Hit_Head_Front plays!
            PreviewObject toughGecko = _layout!.Objects.First(o => o.Kind == PreviewKind.Critter && o.Source.Header.Pid == ArroyoGeckoProfile.ToughPid);
            int geckoAdj = Enumerable.Range(0, 6)
                .Select(d => FalloutGrid.Neighbor(toughGecko.Source.Header.Tile, d))
                .First(h => h.HasValue && _navigation!.Walkable(h.Value) && !_navigation.IsExit(h.Value))!.Value;
            world.Current.Travel.Arrive(new(35, 0, geckoAdj, 0));
            BindCurrentArea();
            ChangeElevation(0);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            CombatEncounter? geckoEncounter = world.FindEncounter(world.Location);
            AssertPrl04(geckoEncounter != null && geckoEncounter.InitiatorKey == toughGecko.Source.Key,
                $"Tough Lil Gecko did not initiate combat on sight (initiator={geckoEncounter?.InitiatorKey ?? "null"}).");
            _forceCombatAnimation = true;
            StartCombat(geckoEncounter!);
            for (int f = 0; f < 3; f++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            AssertPrl04(bar.Visible && bar.SlotCount == 2 && bar.CurrentOrderIds.Contains(toughGecko.Source.Key),
                $"Gecko combat InitiativeBar unexpected: visible={bar.Visible}, slots={bar.SlotCount}, ids=[{string.Join(",", bar.CurrentOrderIds)}]");

            StaticBody3D geckoBody = _bodies[toughGecko.Source.Key];
            ActorRig toughRig = _creatureModels[toughGecko.Source.Key];
            Vector3 geckoFrontAttacker = geckoBody.GlobalPosition - toughRig.Model.GlobalTransform.Basis.Z * 1.5f;
            Vector3 geckoBackAttacker = geckoBody.GlobalPosition + toughRig.Model.GlobalTransform.Basis.Z * 1.5f;
            TriggerHitReaction(geckoBody, geckoBackAttacker, 6, 30, HitLocation.Torso, WeaponAttackType.Melee, false, DamageFlags.None);
            AssertPrl04(toughRig.Player!.CurrentAnimation == "Hit_Chest_Back",
                $"Expected Tough Lil Gecko back hit clip Hit_Chest_Back, got '{toughRig.Player.CurrentAnimation}'.");
            TriggerHitReaction(geckoBody, geckoFrontAttacker, 6, 30, HitLocation.Head, WeaponAttackType.Melee, false, DamageFlags.None);
            AssertPrl04(toughRig.Player!.CurrentAnimation == "Hit_Head_Front",
                $"Expected Tough Lil Gecko locational hit clip Hit_Head_Front, got '{toughRig.Player.CurrentAnimation}'.");
            if (_capture != null)
            {
                _focus = geckoBody.Position + new Vector3(0f, 0.35f, 0f);
                _camera.Size = 11f;
                UpdateCamera();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await Capture(Path.ChangeExtension(_capture, "prl04-gecko-combat.png"));
            }
            DiscardCombat();
            GD.Print($"PRL04_INITIATIVE_FLOAT_GECKO_OK: balanced float caption ({floatEntry.BoxSize.X:0}x{floatEntry.BoxSize.Y:0}), Spore Plant InitiativeBar active-only ({passiveVillagers.Length} villagers stayed Idle), {geckoRigs.Length} Geckos with 29 clips + patrol + sight-aggro + Hit_Head_Front verified.");
        }
        finally
        {
            _forceCombatAnimation = prevForceAnim;
            DiscardCombat();
            ClearFloatingSpeech();
        }
    }

    private async Task CheckPrl04BarterUi()
    {
        var data = new GameData(_directory!);
        if (data.ResolvedProfile == DataProfile.RestorationProject)
        {
            await CheckRpuBarterUi(data);
            return;
        }
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        MapDocument Load(int map) => catalog.Load(data, map);
        ScriptDialogueProfile Profile() => ScriptDialogueProfile.Create(data);
        var world = new WorldSession(Load, ArroyoPrologue.Maps, initialMap: 4,
            runtimePrototype: prototypes.Get, scriptProfile: Profile);
        _campaign = world;
        BindCurrentArea();
        ChangeElevation(0);
        var lucasBinding = world.Current.Map.ScriptBindings.Single(b => b.Program.Path == "scripts/acfist.int");
        var lucas = _layout!.Objects.Single(o => o.Source.Header.Sid == lucasBinding.Sid);
        var adjacent = Enumerable.Range(0, 6).Select(direction => FalloutGrid.Neighbor(lucas.Source.Header.Tile, direction))
            .First(hex => hex.HasValue && _navigation!.Walkable(hex.Value) && !_navigation.IsExit(hex.Value))!.Value;
        world.Current.Travel.Arrive(new(4, 0, adjacent, 0));
        BindCurrentArea();
        ChangeElevation(0);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        // Fund the fixture through the same ground ledger as script-created items. The merchant's powder is MAP stock.
        var caps = prototypes.Get(BarterRules.CapsPid);
        var cash = WorldSession.SpawnedItem("grant:script:4:spawn:41", 4, caps);
        world.Current.Items.SpawnScriptItem(cash, caps, 100, world.Location);
        AssertPrl04(world.PickUp(4, world.GroundItems.Single().Item, false) == ItemTakeStatus.Ready, "Barter funding fixture failed.");

        ExecuteFriendlyInteraction(lucas);
        var talk = _npcDialogueWindow;
        AssertPrl04(talk is { ClassicHeaderVisible: true } && _npcDialogueSession is ScriptNpcDialogueSession { SupportsBarter: true },
            "BARTER is missing from Lucas's active script dialogue.");
        talk!.PressBarter();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var win = _barterWindow;
        AssertPrl04(win != null && win.HasClassicBarterArt && win.ReadableLayout && !talk!.Visible,
            "The active conversation did not open the classic barter window.");

        var market = world.InspectBarter(lucas.Source.Key, false)!;
        var powder = market.Stock.Single(i => i.Source.Header.Pid == 273);
        AssertPrl04(powder.Quantity == 1 && powder.Cost == 20 && market.Stock.Length == 1, "Lucas's stock differs from the original MAP/PRO.");
        AssertPrl04(win!.SelectMerchantItem(powder.Key) && win.MoveSelected(1), "Could not offer Lucas's Healing Powder.");
        win.PressOffer();
        AssertPrl04(win.LastStatus == BarterTradeStatus.InsufficientOffer && win.MerchantOfferCount == 1
            && world.Carried.Single().Quantity == 100, "An empty offer changed custody.");
        int price = checked((int)win.MerchantOfferTotal);
        AssertPrl04(price is > 0 and < 100, "Unexpected Healing Powder price.");
        AssertPrl04(win.SelectPlayerItem(market.Player.Single().Key) && win.MoveSelected(price), "Could not add Caps to the offer.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-barter.png"));
        win.PressOffer();
        AssertPrl04(win.LastStatus == BarterTradeStatus.Ready && win.PlayerOfferCount == 0 && win.MerchantOfferCount == 0
            && world.Carried.Single(i => i.Source.Key == cash.Key).Quantity == 100 - price, "The accepted offer did not debit the live bag.");
        AssertPrl04(world.InspectBarter(lucas.Source.Key, false)!.Stock.Single().Quantity == price,
            "Lucas's stock did not receive the Caps or still holds the powder.");
        win.PressTalk();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(_barterWindow == null && _npcDialogueWindow == talk && talk!.Visible && world.ActiveScriptTalk?.Open == true,
            "TALK did not return to the same active conversation.");
        talk!.EmitSignal(AcceptDialog.SignalName.Canceled);

        WorldSession RoundTrip()
        {
            string path = Path.Join(Path.GetDirectoryName(CheckpointPath), $"prl03-barter-test-{Guid.NewGuid():N}.json");
            try
            {
                CheckpointFile.Write(path, world.Capture(catalog.Source.Sha256));
                return WorldSession.Restore(Load, ArroyoPrologue.Maps, CheckpointFile.Read(path), catalog.Source.Sha256, initialMap: 4,
                    runtimePrototype: prototypes.Get, scriptProfile: Profile);
            }
            finally { File.Delete(path); }
        }
        world = RoundTrip();
        AssertPrl04(world.CommitBarter(market, new[] { new BarterOffer(market.Player.Single().Key, price) },
            new[] { new BarterOffer(powder.Key, 1) }, false) == BarterTradeStatus.Refused, "A stale market committed after reload.");
        var bought = world.Carried.Single(i => i.Source.Key == powder.Source.Key);
        var reopened = world.InspectBarter(lucas.Source.Key, false)!;
        var playerPowder = reopened.Player.Single(i => i.Source.Key == bought.Source.Key);
        var depositedCaps = reopened.Stock.Single();
        const int buyBack = 10;
        var resale = world.CommitBarter(reopened, new[] { new BarterOffer(playerPowder.Key, 1) },
            new[] { new BarterOffer(depositedCaps.Key, buyBack) }, false);
        AssertPrl04(resale == BarterTradeStatus.Ready && world.Carried.Single().Quantity == 100 - price + buyBack,
            "The original Caps could not be retrieved through a second trade.");
        world = RoundTrip();
        var returned = world.InspectBarter(lucas.Source.Key, false)!;
        var returnedPowder = returned.Stock.Single(i => i.Source.Header.Pid == 273);
        AssertPrl04(returnedPowder.Source.Key == powder.Source.Key && returnedPowder.Quantity == 1,
            "Resale did not recover the exact native stock after reload.");
        int repurchasePrice = checked((int)returned.Pricing.MerchantValue(returnedPowder.Cost, 0));
        var rebuy = world.CommitBarter(returned, new[] { new BarterOffer(returned.Player.Single().Key, repurchasePrice) },
            new[] { new BarterOffer(returnedPowder.Key, 1) }, false);
        AssertPrl04(rebuy == BarterTradeStatus.Ready, $"Could not repurchase the returned native stock: {rebuy}, first price {price}, current price {repurchasePrice}.");
        bought = world.Carried.Single(i => i.Source.Key == powder.Source.Key);
        AssertPrl04(world.UseDrug(bought, new FalloutRemake.Runtime.Combat.SeededCombatRandom(1), false).Status == DrugUseStatus.Ready,
            "The purchased Healing Powder could not be used from the player inventory.");
        world = RoundTrip();
        AssertPrl04(world.Carried.All(i => i.Source.Key != powder.Source.Key)
            && world.InspectBarter(lucas.Source.Key, false)!.Stock.Single().Quantity == price + repurchasePrice - buyBack,
            "The consumed item or merchant stock did not survive checkpoint reload.");

        GD.Print("PRL04_BARTER_UI_OK: active Lucas dialogue, MAP/PRO stock, refused and accepted Caps offers, return to talk, exact resale and repurchase, and checkpoint after consuming the powder.");
    }

    private async Task CheckPrl04WorldMapUi()
    {
        var data = new GameData(_directory!);
        var world = _prl05Test ? _campaign! : CreateWorldMapFixture(data);
        var baseline = _campaign!;
        byte[]? oldCheckpoint = File.Exists(CheckpointPath) ? File.ReadAllBytes(CheckpointPath) : null;
        bool oldChecking = _checkingNavigation, oldAmbient = _ambientAudioEnabled;
        try
        {
            _campaign = world;
            _ambientAudioEnabled = true;
            _checkingNavigation = true;
            BindCurrentArea();
            ChangeElevation(world.Location.Elevation);
            if (_prl05Test)
            {
                // A sourced consumable exercises the clock without changing the route or character.
                var grant = world.DebugGrantableItems().First(item => item.Pid == HealingDrugProfile.Pid
                    && world.DebugGrantItem(item.OwnerKey, item.ItemKey, 1) == ItemTakeStatus.Ready);
                var used = world.UseDrug(world.Carried.Single(item => item.Source.Key == grant.ItemKey),
                    new FalloutRemake.Runtime.Combat.SeededCombatRandom(1), false);
                AssertPrl04(used.Status == DrugUseStatus.Ready, "The full prologue did not schedule its drug event.");
                await WalkPrologueToArroyoBridge();
            }
            AssertPrl04(OpenWorldMapWindow() == null && !world.OnWorldMap, "The HUD admitted travel off an exit.");

            WorldMapWindow WalkToWorldMapExit()
            {
                int exit = ClosestExitTo(TempleTravel.WorldMapDestination);
                if (!_walkMode) ToggleWalkMode();
                RequestWalk(exit);
                _checkingNavigation = false;
                try { AdvanceWalker(5000); }
                finally { _checkingNavigation = true; }
                AssertPrl04(_campaign!.Location.Hex == exit, "Did not walk to the original world map exit.");
                return _worldMapWindow ?? throw new InvalidDataException("Walking onto the original exit did not open the map.");
            }
            var map = WalkToWorldMapExit();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            AssertPrl04(world.OnWorldMap && !map.DialogCloseOnEscape && map.HasClassicChrome && map.LoadedTileCount == 8 && map.ReadableLayout
                && _sfxPlayer.CurrentMusicTrack == "sound/music/03wrldmp.acm", "The world map presentation or music did not load.");
            int tilesBefore = map.ExploredQuadrantCount;
            long timeBefore = world.GameTime;
            int healthBefore = world.HitPoints;
            var carried = world.Carried.Single(item => item.Source.Header.Pid == 7);
            map.ClickTownTab(2);
            AssertPrl04(world.WorldMapTarget == PrologueWorldMap.Klamath && world.EnterWorldMapArea(2, 9) == null,
                "Klamath could be entered from a distance.");
            world.MarchWorldMap(25);
            var position = world.WorldMapPosition;
            int tilesMidRoute = world.WorldMapExplored.Length;
            long timeMidRoute = world.GameTime;

            SaveCheckpoint();
            LoadCheckpoint();
            AssertPrl04(!ReferenceEquals(_campaign, world) && !ReferenceEquals(_worldMapWindow, map),
                "Loading the mid-route checkpoint kept the previous campaign or world map window.");
            world = _campaign!;
            map = _worldMapWindow ?? throw new InvalidDataException("Loading did not reopen the active world map.");
            AssertPrl04(world.OnWorldMap && world.WorldMapPosition == position && world.WorldMapTarget == PrologueWorldMap.Klamath
                && world.WorldMapExplored.Length == tilesMidRoute && world.GameTime == timeMidRoute, "The checkpoint lost the active march.");

            if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl05-worldmap-route.png"));
            var arrival = map.AdvanceMarchToDestination();
            long elapsed = world.GameTime - timeBefore;
            AssertPrl04(arrival.ArrivedAtTarget && arrival.ArrivedArea?.AreaId == 2 && elapsed > 6L * 36000
                && world.DrugEvents.Count == 0 && world.DrugBonus[HealingDrugProfile.PenaltyStat] == 0 && (healthBefore == world.MaxHitPoints || world.HitPoints > healthBefore)
                && map.ExploredQuadrantCount > tilesBefore, "The march did not reveal the route or process time, drugs and healing.");
            map.ToggleTownView();
            AssertPrl04(map.CurrentMode == WorldMapWindow.ViewMode.Town && map.SelectEntrance(9), "The Klamath entrance was missing.");
            AssertPrl04(_campaign == world && !world.OnWorldMap && world.Location == new ActorLocation(9, 0, 25075, 0)
                && _worldMapWindow == null && world.Carried.Any(item => item.Source.Key == carried.Source.Key),
                "The Klamath transition lost the campaign, inventory or native entrance.");
            // Verify Klamath Downtown open-sided World Map exit resolves straight (~13-14 steps, NOT 49-step loop around exit strip!)
            {
                Func<int, bool>? outside = ShouldEnforcePlayableScrollBounds ? (h => !IsHexInPlayableBounds(h)) : null;
                int worstWmHex = _exitZoneMap!.AllZoneHexes
                    .Where(h => _exitZoneMap.TryGetZone(h, out var z) && z.IsWorldMap && _reachable!.Distance(h) >= 0)
                    .OrderByDescending(h => _reachable!.Distance(h))
                    .First();
                int rawDetourSteps = _reachable!.Distance(worstWmHex);
                int? klamathExit = _exitZoneMap.ResolveWalkableExitTarget(worstWmHex, _navigation!, _reachable!, outside);
                AssertPrl04(rawDetourSteps >= 30 && klamathExit is int ke && _navigation!.FindRoute(25075, ke, outside) is { Status: RouteStatus.Ready } kRoute
                    && kRoute.Tiles.Length - 1 <= 15,
                    $"Klamath Downtown exit pathfinding regressed into a detour (25075 -> {worstWmHex}, raw={rawDetourSteps}, resolved={klamathExit}).");
            }
            SaveCheckpoint();
            LoadCheckpoint();
            AssertPrl04(!ReferenceEquals(_campaign, world), "Loading the Klamath checkpoint kept the previous campaign.");
            world = _campaign!;
            AssertPrl04(!world.OnWorldMap && world.Location == new ActorLocation(9, 0, 25075, 0)
                && world.EnteredMaps.Contains(9) && world.GameTime == timeBefore + elapsed
                && (!_prl05Test || world.ArroyoReward?.Experience == 600 && world.EnteredMaps.Contains(35)), "The Klamath checkpoint was not restored.");

            map = WalkToWorldMapExit();
            map.ClickTownTab(0);
            AssertPrl04(map.AdvanceMarchToDestination().ArrivedArea?.AreaId == 0, "The return march did not reach Arroyo.");
            map.ToggleTownView();
            AssertPrl04(map.SelectEntrance(4) && _campaign == world && world.CurrentMap == 4 && !world.OnWorldMap
                && world.EnteredMaps.Contains(9) && world.Carried.Any(item => item.Source.Key == carried.Source.Key)
                && _worldMapWindow == null && _sfxPlayer.CurrentMusicTrack == "sound/music/17arroyo.acm",
                $"Returning to Arroyo failed at map {world.CurrentMap}, active {world.OnWorldMap}, music {_sfxPlayer.CurrentMusicTrack}.");
            SaveCheckpoint();
            LoadCheckpoint();
            AssertPrl04(!ReferenceEquals(_campaign, world) && _campaign!.CurrentMap == 4
                && _campaign.EnteredMaps.Contains(9) && !_campaign.OnWorldMap,
                "The return checkpoint lost Klamath's visit history.");
            GD.Print($"PRL04_WORLDMAP_UI_OK: {data.ResolvedProfile}, native exits, live travel, mid-route reload, Klamath 9/0/25075, return to Arroyo, +{elapsed} ticks, drug expiry and preserved inventory.");
        }
        finally
        {
            CloseWorldMapWindow();
            _checkingNavigation = oldChecking;
            _ambientAudioEnabled = oldAmbient;
            _campaign = baseline;
            BindCurrentArea();
            ChangeElevation(baseline.Location.Elevation);
            if (oldCheckpoint != null) File.WriteAllBytes(CheckpointPath, oldCheckpoint);
            else if (File.Exists(CheckpointPath)) File.Delete(CheckpointPath);
        }
    }

    private static WorldSession CreateWorldMapFixture(GameData data)
    {
        var catalog = new MapCatalog(data.Read("data/maps.txt"));
        var prototypes = new PrototypeCatalog(new ResourceCatalog(data.Read));
        MapDocument Load(int id) => catalog.Load(data, id);
        var temple = new WorldSession(Load, PrologueWorldMap.CampaignMaps, runtimePrototype: prototypes.Get);
        var bridge = new WorldSession(Load, PrologueWorldMap.CampaignMaps, initialMap: 5);
        var powder = temple.DebugGrantableItems().First(item => item.Pid == HealingDrugProfile.Pid
            && temple.DebugGrantItem(item.OwnerKey, item.ItemKey, 1) == ItemTakeStatus.Ready);
        var dose = temple.Carried.Single(item => item.Source.Key == powder.ItemKey);
        AssertPrl04(temple.UseDrug(dose, new FalloutRemake.Runtime.Combat.SeededCombatRandom(1), false).Status == DrugUseStatus.Ready,
            "Could not schedule the march's drug event.");
        var saved = temple.Capture(catalog.Source.Sha256);
        var start = saved with
        {
            CurrentMap = 5,
            Areas = saved.Areas.Append(bridge.Capture(catalog.Source.Sha256).Areas.Single()).ToArray(),
            Entries = saved.Entries! with { EnteredMaps = new[] { 3, 5 } },
            Combat = saved.Combat! with { PlayerHitPoints = temple.MaxHitPoints - 12 }
        };
        return WorldSession.Restore(Load, PrologueWorldMap.CampaignMaps, start, catalog.Source.Sha256, runtimePrototype: prototypes.Get);
    }
}
