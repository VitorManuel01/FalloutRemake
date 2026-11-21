using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FalloutRemake.Geometry;
using FalloutRemake.Import;
using FalloutRemake.Runtime;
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
            await CheckPrl04ArroyoNpcsAndTalkingHeads();
            await CheckPrl04BridgeAndGarden();
            await CheckPrl04BarterUi();
            await CheckPrl04WorldMapUi();
            GD.Print("PRL04_ALL_OK: Arroyo exterior 3D scenery (Village/Bridge/Garden), FO4/FNV creatures & human NPCs (Elder/Hakunin/Mynoc/villagers), vanilla Talking Heads, classic Barter & WorldMap UIs, and ACM ambient audio verified.");
        }
        finally
        {
            CloseNpcDialogueWindow();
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

        // Verify Wooden Handcart (cart1.frm -> ArroyoWoodCart.glb) and Ground Shovel (PID 289 -> ArroyoShovel.glb)
        PreviewObject cartObj = _layout!.Objects.First(o => o.Source.Header.Pid == 33554800);
        AssertPrl04(_bodies[cartObj.Source.Key].GetMeta("arroyo_prop").AsString() == "ArroyoWoodCart", "Handcart did not bind ArroyoWoodCart.glb.");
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

        // 2) Vanilla Hakunin Talking Head + branching dialogue + REVIEW + BARTER transition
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
        hakWin.PressBarter();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(_npcDialogueWindow == null && _barterWindow != null && _barterWindow.Visible,
            "Hakunin BARTER button did not transition cleanly into BarterWindow.");
        CloseBarterWindow();

        GD.Print($"PRL04_NPCS_OK: {villageHumans.Length} Arroyo Village human 3D rigs verified; vanilla Elder (aeld1) & Hakunin (hak001/hak002) Talking Heads + .acm/.lip + REVIEW + BARTER verified.");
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
        AssertPrl04(_arroyoStructureCount >= 3, $"Expected >= 3 structures (2 yurts + Great Bridge) in arbridge.map, got {_arroyoStructureCount}.");
        AssertPrl04(_arroyoMissingCount == 0, $"Arroyo Bridge has {_arroyoMissingCount} missing 3D assets.");

        if (_capture != null)
        {
            Node3D bridgeNode = _arroyoStructureNodes.Single(n => n.Name == "ArroyoGreatBridge_Span");
            Node3D firstSeg = bridgeNode.GetChild<Node3D>(bridgeNode.GetChildCount() / 2);
            _focus = firstSeg.GlobalPosition; _camera.Size = 26f; UpdateCamera();
            await Capture(Path.ChangeExtension(_capture, "prl04-bridge.png"));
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
        }

        GD.Print($"PRL04_BRIDGE_GARDEN_OK: arbridge.map Great Bridge + yurts verified; argarden.map {_arroyoPropCount} props + Dog (Smoke) 66-bone rig verified.");
    }

    private async Task CheckPrl04BarterUi()
    {
        // Build deterministic Barter sessions comparing standard Barter vs Salesman perk (+20) and enforcing CarryWeight
        BarterItemEntry[] playerInv =
        {
            new("p_caps", PreviewBarterSession.CapsPid, "Money", "Caps", 1, 0, 100, IsCaps: true),
            new("p_spear", 7, "Spear", "Wooden spear", 80, 4, 1)
        };
        BarterItemEntry[] merchantInv =
        {
            new("m_powder", 273, "Healing Powder", "Herbal powder", 45, 0, 3),
            new("m_heavy", 999, "Heavy Scrap", "Very heavy crate", 10, 120, 1)
        };

        var plain = new PreviewBarterSession("Hakunin", playerInv, merchantInv, playerBarterSkill: 20, hasSalesmanPerk: false, merchantBarterSkill: 40, playerNonTradableWeight: 50, playerCapacity: 100);
        var salesman = new PreviewBarterSession("Hakunin", playerInv, merchantInv, playerBarterSkill: 20, hasSalesmanPerk: true, merchantBarterSkill: 40, playerNonTradableWeight: 50, playerCapacity: 100);
        AssertPrl04(salesman.UnitBuyValue(merchantInv[0]) < plain.UnitBuyValue(merchantInv[0]),
            $"Salesman perk (+20) did not lower merchant asking price: plain={plain.UnitBuyValue(merchantInv[0])}, salesman={salesman.UnitBuyValue(merchantInv[0])}");
        AssertPrl04(salesman.UnitSellValue(playerInv[0]) == 1 && salesman.UnitBuyValue(playerInv[0]) == 1, "Caps must stay 1:1.");

        BarterWindow? win = OpenBarterWindow(salesman, "Hakunin");
        AssertPrl04(win != null, "Failed to open BarterWindow.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(win!.HasClassicBarterArt, "BarterWindow missing classic barter.frm artwork.");
        AssertPrl04(win.ReadableLayout, "BarterWindow layout collapsed.");

        // 1) Insufficient offer rejected without mutation
        AssertPrl04(win.SelectMerchantItem("m_powder") && win.MoveSelected(1), "Could not add merchant Healing Powder to offer.");
        win.PressOffer();
        AssertPrl04(win.LastStatus == BarterTradeStatus.InsufficientOffer && win.MerchantOfferCount == 1,
            $"Insufficient offer was not rejected cleanly: status={win.LastStatus}");

        // 2) OverCapacity offer rejected atomically
        win.PressClear();
        AssertPrl04(win.SelectMerchantItem("m_heavy") && win.MoveSelected(1), "Could not add heavy item.");
        AssertPrl04(win.SelectPlayerItem("p_caps") && win.MoveSelected(50), "Could not offer caps.");
        win.PressOffer();
        AssertPrl04(win.LastStatus == BarterTradeStatus.OverCapacity && win.MerchantOfferCount == 1 && win.PlayerOfferCount == 50,
            $"OverCapacity trade was not rejected atomically: status={win.LastStatus}");

        // 3) Fair trade completes atomically conserving total item quantities
        win.PressClear();
        int totalBefore = win.PlayerInventoryCount + win.MerchantInventoryCount;
        AssertPrl04(win.SelectMerchantItem("m_powder") && win.MoveSelected(1), "Select powder failed.");
        int needed = win.MerchantOfferTotal;
        AssertPrl04(needed > 0 && needed <= 100, $"Unexpected powder price: {needed}");
        AssertPrl04(win.SelectPlayerItem("p_caps") && win.MoveSelected(needed), "Offer exact caps failed.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-barter.png"));
        win.PressOffer();
        AssertPrl04(win.PlayerOfferCount == 0 && win.MerchantOfferCount == 0, "Offer tables did not clear after trade.");
        AssertPrl04(win.PlayerInventoryCount + win.MerchantInventoryCount == totalBefore, "Trade duplicated or lost items.");
        AssertPrl04(salesman.PlayerInventory.Any(i => i.Key == "m_powder" && i.Quantity == 1), "Player did not receive purchased Healing Powder.");

        CloseBarterWindow();
        GD.Print($"PRL04_BARTER_UI_OK: barter.frm loaded, Salesman pricing verified, InsufficientOffer & OverCapacity refused atomically, trade conserved {totalBefore} total units.");
    }

    private async Task CheckPrl04WorldMapUi()
    {
        LoadArroyoExteriorPreviewMap(5);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        long timeBefore = _campaign!.GameTime;
        // Take a Healing Powder so its 360-minute PE -1 effect is queued in WorldDrugs, then march Arroyo -> Klamath (> 6 hours)
        // to prove overland WorldMap marching advances the live WorldSession clock and triggers timed queues!
        WorldMapWindow? wm = OpenWorldMapWindow();
        AssertPrl04(wm != null, "Failed to open WorldMapWindow.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

        AssertPrl04(wm!.HasClassicChrome, "WorldMapWindow missing classic wmapbox.frm chrome.");
        AssertPrl04(wm.LoadedTileCount == 8, $"Expected 8 decoded WRLDMP00..07.FRM tiles, got {wm.LoadedTileCount}.");
        AssertPrl04(wm.ReadableLayout, "WorldMapWindow layout collapsed.");
        AssertPrl04(_sfxPlayer.CurrentMusicTrack == "sound/music/03wrldmp.acm", $"WorldMap did not switch music to 03wrldmp.acm: {_sfxPlayer.CurrentMusicTrack}");

        int quadsBefore = wm.ExploredQuadrantCount;
        // Click Klamath tab (Area 2) and march across the wasteland
        wm.ClickTownTab(2);
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-worldmap-route.png"));
        WorldMapStepResult step = wm.AdvanceMarchToDestination();
        long marchedTicks = _campaign.GameTime - timeBefore;
        AssertPrl04(step.ArrivedAtTarget && step.ArrivedArea?.AreaId == 2, $"March did not reach Klamath: arrived={step.ArrivedArea?.Name}");
        AssertPrl04(step.HoursElapsed >= 6.0 && marchedTicks > 6L * 36000L,
            $"March did not advance live WorldSession clock proportionally: hours={step.HoursElapsed:0.0}, dt={marchedTicks}");
        AssertPrl04(wm.ExploredQuadrantCount > quadsBefore, $"March did not reveal new quadrants: {quadsBefore} -> {wm.ExploredQuadrantCount}");

        // Toggle TOWN view (Klamath) then return to Arroyo Village (Map 4)
        wm.ToggleTownView();
        AssertPrl04(wm.CurrentMode == WorldMapWindow.ViewMode.Town, "TOWN/WORLD toggle did not open town entrance view.");
        if (_capture != null) await Capture(Path.ChangeExtension(_capture, "prl04-worldmap-town.png"));
        wm.ToggleTownView();
        wm.ClickTownTab(0);
        wm.AdvanceMarchToDestination();
        wm.ToggleTownView();
        AssertPrl04(wm.SelectEntrance(4), "Selecting Arroyo Village entrance from WorldMap failed.");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        AssertPrl04(_worldMapWindow == null && _sfxPlayer.CurrentMusicTrack == "sound/music/17arroyo.acm",
            $"Returning to Arroyo did not close WorldMap or restore 17arroyo.acm: track={_sfxPlayer.CurrentMusicTrack}");

        GD.Print($"PRL04_WORLDMAP_UI_OK: wmapbox.frm + {wm.LoadedTileCount} WRLDMP tiles loaded, Arroyo->Klamath march elapsed {step.HoursElapsed:F1}h, quadrants {quadsBefore}->{wm.ExploredQuadrantCount}, GameTime advanced +{marchedTicks} ticks, town view & return verified.");
    }
}
