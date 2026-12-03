param(
    [Parameter(Mandatory = $true)][string]$GodotExe,
    [Parameter(Mandatory = $true)][string]$ProjectPath,
    [Parameter(Mandatory = $true)][string]$CapturePath,
    [string]$DataDirectory,
    [int]$FirearmPid = 8,
    [ValidateRange(1024, 3840)][int]$Width = 1440,
    [ValidateRange(720, 2160)][int]$Height = 900,
    [ValidateRange(1, 900)][int]$TimeoutSeconds = 90,
    [ValidateSet('Preview', 'TempleArchitecture', 'VisualPreferencesStartup', 'SceneReview', 'ExplosivePreparation', 'Nature', 'CoverHud', 'ModularHud', 'HudLab', 'CombatTargets', 'InterfaceAssets', 'InterfaceLayout', 'Fo4Actors', 'InventoryDrag', 'CustomAppearance', 'FriendlyWorld', 'TalkingHead', 'Prl04', 'BlocoB', 'KlamathScene', 'KlamathMall', 'KlamathCanyon', 'KlamathGrazing', 'KlamathTrapping', 'KlamathToxicCaves', 'KlamathTravel', 'KlamathDayNight', 'Pistol', 'Vats', 'VatsHandy', 'Fo4Fire', 'Fo4Burst', 'Fo4Gore')][string]$Check = 'Preview'
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GodotLogValidation.ps1')
$quietProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$quietCapture = [IO.Path]::GetFullPath($CapturePath)
$quietLog = [IO.Path]::ChangeExtension($quietCapture, 'stdout.log')
$quietErrorLog = [IO.Path]::ChangeExtension($quietCapture, 'stderr.log')
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($quietCapture)) | Out-Null
Add-Type -Path (Join-Path $PSScriptRoot 'QuietGodot.cs')
$quietCheckArgument = switch ($Check) { 'InventoryDrag' { '--inventory-drag-test' } 'Fo4Actors' { '--fo4-actors-test' } 'InterfaceLayout' { '--interface-layout-test' } 'InterfaceAssets' { '--interface-assets-test' } 'CombatTargets' { '--combat-target-test' } 'HudLab' { '--hud-lab-test' } 'ModularHud' { '--modular-hud-test' } 'VisualPreferencesStartup' { '--visual-preferences-smoke' } 'SceneReview' { '--scene-review-test' } 'ExplosivePreparation' { '--explosive-preparation-test' } 'Nature' { '--nature-test' } 'CoverHud' { '--cover-hud-test' } default { '--preview-test' } }
$quietArguments = @('--path', $quietProject)
if ($Check -eq 'CustomAppearance') { $quietCheckArgument = '--custom-appearance-test' }
if ($Check -eq 'FriendlyWorld') { $quietCheckArgument = '--friendly-interaction-test' }
if ($Check -eq 'TalkingHead') { $quietCheckArgument = '--talking-head-test' }
if ($Check -eq 'Prl04') { $quietCheckArgument = '--prl04-test' }
if ($Check -eq 'TempleArchitecture') { $quietCheckArgument = '--temple-architecture-test' }
if ($Check -eq 'BlocoB') { $quietCheckArgument = '--bloco-b-test' }
if ($Check -eq 'KlamathScene') { $quietCheckArgument = '--klamath-scene-test' }
if ($Check -eq 'KlamathMall') { $quietCheckArgument = '--klamath-mall-test' }
if ($Check -eq 'KlamathCanyon') { $quietCheckArgument = '--klamath-canyon-test' }
if ($Check -eq 'KlamathGrazing') { $quietCheckArgument = '--klamath-grazing-test' }
if ($Check -eq 'KlamathTrapping') { $quietCheckArgument = '--klamath-trapping-test' }
if ($Check -eq 'KlamathToxicCaves') { $quietCheckArgument = '--klamath-toxic-caves-test' }
if ($Check -eq 'KlamathTravel') { $quietCheckArgument = '--klamath-test' }
if ($Check -eq 'KlamathDayNight') { $quietCheckArgument = '--klamath-day-night-test' }
if ($Check -eq 'Pistol') { $quietCheckArgument = '--pistol-presentation-test' }
if ($Check -eq 'Vats') { $quietCheckArgument = '--vats-test' }
if ($Check -eq 'VatsHandy') { $quietCheckArgument = '--vats-handy-test' }
if ($Check -eq 'Fo4Fire') { $quietCheckArgument = '--fo4-fire-test' }
if ($Check -eq 'Fo4Burst') { $quietCheckArgument = '--fo4-burst-test' }
if ($Check -eq 'Fo4Gore') { $quietCheckArgument = '--fo4-gore-test' }
if ($Check -eq 'HudLab') { $quietArguments += @('res://scenes/HudLab.tscn', '--borderless') }
$quietArguments += @('--resolution', ("{0}x{1}" -f $Width, $Height), '--audio-driver', 'Dummy', '--max-fps', '30', '--', $quietCheckArgument, '--capture', $quietCapture)
if ($Check -eq 'HudLab') { $quietArguments += @('--lab-resolution', ("{0}x{1}" -f $Width, $Height)) }
if ($Check -eq 'Pistol') { $quietArguments += @('--firearm-pid', "$FirearmPid") }
if ($DataDirectory -and $Check -ne 'HudLab') { $quietArguments += @('--data-dir', (Resolve-Path -LiteralPath $DataDirectory).Path) }
$quietResult = [QuietGodot]::Run((Resolve-Path -LiteralPath $GodotExe).Path, $quietProject, $quietArguments, $quietLog, $quietErrorLog, $TimeoutSeconds)
$quietMarkers = switch ($Check) {
    'FriendlyWorld' { @('WORLD_VISUAL_CLEANUP_OK', 'FRIENDLY_POINTER_ALT_OK', 'FRIENDLY_INTERACTION_OK', 'FRIENDLY_CORPSE_FIXTURE_OK', 'SKILLDEX_LOCKPICK_OK', 'DOOR_ANIMATION_GATE_OK', 'DOUBLE_CLICK_RUNNING_OK', 'PLAYER_ATTACK_ANIMATION_GATE_OK', 'FRIENDLY_WORLD_TEST_OK') }
    'TalkingHead' { @('CAMERON_TALKING_HEAD_OK') }
    'Prl04' { @('PRL04_AUDIO_OK', 'PRL04_VILLAGE_OK', 'PRL04_NPCS_OK', 'PRL04_BRIDGE_GARDEN_OK', 'PRL04_BARTER_UI_OK', 'PRL04_WORLDMAP_UI_OK', 'PRL04_ALL_OK') }
    'TempleArchitecture' { @('TEMPLE_ARCHITECTURE_OK') }
    'BlocoB' { @('BLOCO_B_OK') }
    'KlamathScene' { @('KLAMATH_TERRAIN_OK', 'KLAMATH_DOWNTOWN_3D_OK', 'KLAMATH_SCENE_TEST_OK') }
    'KlamathMall' { @('KLAMATH_TERRAIN_OK', 'KLAMATH_DOWNTOWN_3D_OK', 'KLAMATH_MALL_TEST_OK') }
    'KlamathCanyon' { @('KLAMATH_CANYON_3D_OK', 'KLAMATH_CANYON_TEST_OK') }
    'KlamathGrazing' { @('KLAMATH_GRAZING_3D_OK', 'KLAMATH_GRAZING_TEST_OK') }
    'KlamathTrapping' { @('KLAMATH_TRAPPING_3D_OK', 'KLAMATH_TRAPPING_TEST_OK') }
    'KlamathToxicCaves' { @('KLAMATH_TOXIC_3D_OK', 'KLAMATH_TOXIC_CAVES_TEST_OK') }
    'KlamathTravel' { @('KLA001_BRAHMINS_OK', 'KLA001_TRAVEL_OK') }
    'KlamathDayNight' { @('KLAMATH_DAY_NIGHT_CAPTURE_OK') }
    'Fo4Fire' { @('FO4_FIRE_OK') }
    'Fo4Burst' { @('FO4_BURST_OK') }
    'Fo4Gore' { @('FO4_GORE_OK') }
    'Pistol' { @('PISTOL_PRESENTATION_OK', 'DEBUG_ARSENAL_KLAMATH_OK') }
    'CustomAppearance' { @('CHARACTER_APPEARANCE_CATALOG_OK', 'CUSTOM_APPEARANCE_SELECTION_OK', 'CUSTOM_APPEARANCE_WORLD_OK', 'CUSTOM_APPEARANCE_TEST_OK') }
    'InventoryDrag' { @('INVENTORY_DRAG_EQUIPMENT_OK', 'INVENTORY_DRAG_TRANSFER_OK', 'INVENTORY_DRAG_QUANTITY_OK', 'INVENTORY_DRAG_GUARDS_OK', 'INVENTORY_DRAG_TEST_OK') }
    'Fo4Actors' { @('STARTING_SPEAR_ALL_CHARACTERS_OK', 'FO4_HUMAN_MODELS_OK', 'FO4_PLAYABLE_MODELS_OK', 'SPEAR_HANDS_OK', 'COMBAT_SLICE_OK', 'COMBAT_LEAVE_OK', 'HAND_OK', 'COMBAT_BAG_OK', 'THROW_OK', 'CHECKPOINT_PREVIEW_OK', 'FO4_ACTORS_TEST_OK') }
    'InterfaceLayout' { @('INTERFACE_LIBRARY_OK', 'CHARACTER_APPEARANCE_CATALOG_OK', 'CHARACTER_MODEL_DRAG_OK: character-rotated', 'CHARACTER_MODEL_DRAG_OK: character-create-rotated', 'INTERFACE_WINDOWS_OK', 'INTERFACE_LAYOUT_TEST_OK') }
    'InterfaceAssets' { @('INTERFACE_LIBRARY_OK', 'CHARACTER_APPEARANCE_CATALOG_OK', 'CHARACTER_MODEL_DRAG_OK: character-rotated', 'CHARACTER_MODEL_DRAG_OK: character-create-rotated', 'INTERFACE_WINDOWS_OK', 'INTERFACE_GAMEPLAY_CALLBACKS_OK', 'INTERFACE_ASSETS_TEST_OK') }
    'CombatTargets' { @('COMBAT_TARGET_HOVER_OK', 'COMBAT_TARGET_MOVING_OK', 'COMBAT_TARGET_PIXELS_OK', 'COMBAT_TARGET_ORIGINAL_WALL_OK', 'COMBAT_TARGET_TEST_OK') }
    'HudLab' { @('HUD_LAB_GUI_CLICK_OK', 'HUD_LAB_LAYOUT_OK', 'HUD_LAB_ANIMATION_OK', 'HUD_LAB_TEST_OK') }
    'ModularHud' { @('MODULAR_HUD_ACTIONS_OK', 'MODULAR_HUD_COMBAT_OK', 'MODULAR_HUD_TEST_OK') }
    'CoverHud' { @('COV_HUD_CLASSIC_OK', 'COV_HUD_HALF_OK', 'COV_HUD_ATTACK_OK') }
    'VisualPreferencesStartup' { @('VISUAL_PREFERENCES_STARTUP_OK') }
    'SceneReview' { @('ENTITY_READABILITY_OK', 'SCENE_REVIEW_OK', 'CONTAINER_LOCATOR_OK') }
    'Nature' { @('NATURE_MAP_OK', 'NATURE_TREES_OK', 'NATURE_PICKING_OK', 'NATURE_ASSET_FALLBACK_OK', 'NATURE_MODELS_OK') }
    'ExplosivePreparation' { @('BARRIER_PLACEMENT_GUIDANCE_OK', 'BARRIER_EFFECT_UI_OK', 'USE_CLOCK_UI_OK', 'EXPLOSIVE_PREPARATION_UI_OK', 'APPLIED_BARRIER_PREVIEW_OK', 'TAKE_ALL_UI_OK', 'RETURN_ALL_UI_OK', 'INITIAL_GATE_PREVIEW_OK', 'TEMPLE_DUEL_OK', 'TEMPLE_KEY_OK', 'TEMPLE_SPEECH_UI_OK', 'TEMPLE_SPEECH_SAVE_UI_OK', 'TEMPLE_NPC_APPROACH_OK', 'TEMPLE_NPC_DEPARTURE_UI_OK', 'TEMPLE_NPC_DEPARTURE_3D_OK', 'TEMPLE_ACTIVE_SPEECH_OK', 'TEMPLE_NPC_AUTOMATIC_OK', 'TEMPLE_NPC_ROUTE_OK', 'TEMPLE_VILLAGE_ROUTE_OK', 'ARROYO_ENTRY_REWARD_OK', 'ARROYO_ENTRY_GLOBALS_OK', 'ARROYO_RETURN_LOOP_OK', 'ARROYO_ELDER_APPROACH_OK', 'ARROYO_ELDER_CONSULTATION_OK') }
    default { @('PREVIEW_TEST_OK', 'TEMPLE_ARCHITECTURE_OK', 'COMBAT_SLICE_OK', 'COMBAT_LEAVE_OK', 'POISON_OK', 'WANDER_OK', 'CRITICAL_OK', 'HAND_OK', 'COMBAT_BAG_OK', 'CALLED_SHOT_OK', 'THROW_OK', 'PERK_OK', 'REST_OK', 'MEDICAL_OK', 'RELOAD_OK', 'CHARACTER_CREATION_OK', 'SKILL_SHEET_OK', 'VISUAL_PREFERENCES_OK', 'TAKE_ALL_UI_OK', 'RETURN_ALL_UI_OK', 'INITIAL_GATE_PREVIEW_OK', 'TEMPLE_DUEL_OK', 'TEMPLE_KEY_OK', 'TEMPLE_SPEECH_UI_OK', 'TEMPLE_SPEECH_SAVE_UI_OK', 'TEMPLE_NPC_APPROACH_OK', 'TEMPLE_NPC_DEPARTURE_UI_OK', 'TEMPLE_NPC_DEPARTURE_3D_OK', 'TEMPLE_ACTIVE_SPEECH_OK', 'TEMPLE_NPC_AUTOMATIC_OK', 'TEMPLE_NPC_ROUTE_OK', 'TEMPLE_VILLAGE_ROUTE_OK', 'ARROYO_ENTRY_REWARD_OK', 'ARROYO_ENTRY_GLOBALS_OK', 'ARROYO_RETURN_LOOP_OK', 'ARROYO_ELDER_APPROACH_OK', 'ARROYO_ELDER_CONSULTATION_OK') }
}
$quietLogFailure = $null
try { Assert-GodotValidationLog -StandardOutputPath $quietLog -StandardErrorPath $quietErrorLog -RequiredMarkers $quietMarkers }
catch { $quietLogFailure = $_.Exception.Message }
if ($Check -in @('CustomAppearance', 'FriendlyWorld', 'TalkingHead') -and $null -eq $quietLogFailure) {
    $quietExtraCaptures = if ($Check -eq 'FriendlyWorld') { @('friendly-alt.png', 'friendly-world.png', 'friendly-container.png', 'friendly-corpse-loot.png', 'friendly-running.png', 'friendly-attack.png') } elseif ($Check -eq 'TalkingHead') { @('cameron-talking-head.png') } else { @('custom-male-editor.png', 'custom-female-editor.png', 'custom-male-world.png', 'custom-female-world.png') }
    foreach ($quietSuffix in $quietExtraCaptures) {
        $quietExpectedCapture = [IO.Path]::ChangeExtension($quietCapture, $quietSuffix)
        if (-not (Test-Path -LiteralPath $quietExpectedCapture -PathType Leaf) -or (Get-Item -LiteralPath $quietExpectedCapture).Length -eq 0) {
            $quietLogFailure = "Missing $Check capture: $quietExpectedCapture"; break
        }
    }
}
if ($Check -in @('CoverHud', 'HudLab', 'CombatTargets', 'InterfaceAssets', 'InterfaceLayout', 'Fo4Actors', 'InventoryDrag') -and $null -eq $quietLogFailure) {
    $quietCaptureSuffixes = if ($Check -eq 'InventoryDrag') { @('inventory-drag-bag.png', 'inventory-drag-equipped.png', 'inventory-drag-transfer.png', 'inventory-drag-restored.png', 'inventory-drag-quantity.png') } elseif ($Check -eq 'Fo4Actors') { @('fo4-narg.png', 'fo4-mingan.png', 'fo4-chitsa.png', 'fo4-cameron.png', 'spear-left-draw.png', 'spear-left-idle.png', 'spear-left-attack.png', 'spear-left-holster.png', 'spear-right-draw.png', 'spear-right-idle.png', 'spear-right-attack.png') } elseif ($Check -eq 'InterfaceLayout') { @('menu.png', 'options.png', 'map.png', 'pipboy.png', 'skilldex.png', 'save-load.png', 'inventory.png', 'character.png', 'character-selection.png', 'character-selection-mingan.png', 'character-selection-chitsa.png', 'character-edit-narg.png', 'character-edit-mingan.png', 'character-edit-chitsa.png', 'character-rotated.png', 'character-create-rotated.png', 'character-create.png') } elseif ($Check -eq 'InterfaceAssets') { @('menu.png', 'options.png', 'map.png', 'pipboy.png', 'skilldex.png', 'save-load.png', 'inventory.png', 'character.png', 'character-selection.png', 'character-selection-mingan.png', 'character-selection-chitsa.png', 'character-edit-narg.png', 'character-edit-mingan.png', 'character-edit-chitsa.png', 'character-rotated.png', 'character-create-rotated.png', 'character-create.png', 'loot.png', 'bag.png') } elseif ($Check -eq 'HudLab') { @('compact.png', 'expanded.png', 'transition.png', 'open.png', 'negative.png', 'debug.png') } elseif ($Check -eq 'CombatTargets') { @('target-hover.png', 'target-moving.png', 'target-occluded.png', 'target-original-wall.png', 'target-clear.png') } else { @('cover-off.png', 'cover-on.png', 'cover-fired.png') }
    foreach ($quietSuffix in $quietCaptureSuffixes) {
        $quietExpectedCapture = [IO.Path]::ChangeExtension($quietCapture, $quietSuffix)
        if (-not (Test-Path -LiteralPath $quietExpectedCapture -PathType Leaf) -or (Get-Item -LiteralPath $quietExpectedCapture).Length -eq 0) {
            $quietLogFailure = "Missing $Check capture: $quietExpectedCapture"
            break
        }
    }
}
$quietPassed = $quietResult.ExitCode -eq 0 -and -not $quietResult.TimedOut -and $null -eq $quietLogFailure -and $quietResult.InputDesktopBefore -eq $quietResult.InputDesktopAfter
$quietResult | Add-Member -NotePropertyName Passed -NotePropertyValue $quietPassed
$quietResult | Add-Member -NotePropertyName LogFailure -NotePropertyValue $quietLogFailure
$quietResult | ConvertTo-Json
if (-not $quietPassed) { exit 1 }
exit 0
