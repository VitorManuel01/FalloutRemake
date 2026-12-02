[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$GodotExe,
    [Parameter(Mandatory = $true)][string]$DataDirectory,
    [ValidateRange(10, 1800)][int]$TimeoutSeconds = 480
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'GodotLogValidation.ps1')
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$godotPath = (Resolve-Path -LiteralPath $GodotExe).ProviderPath
$dataPath = (Resolve-Path -LiteralPath $DataDirectory).ProviderPath
if (-not (Test-Path -LiteralPath $godotPath -PathType Leaf)) { throw 'GodotExe must name an existing executable.' }
if (-not (Test-Path -LiteralPath (Join-Path $dataPath 'master.dat') -PathType Leaf)) { throw 'DataDirectory must contain master.dat.' }
$dotnetPath = (Get-Command dotnet.exe -CommandType Application -ErrorAction Stop).Source
$runName = 'temple-validation-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$outputPath = Join-Path (Join-Path $projectRoot '.local') $runName
[void][IO.Directory]::CreateDirectory($outputPath)
$steps = [Collections.Generic.List[object]]::new()
$manifestPath = Join-Path $outputPath 'manifest.json'
$manifest = [ordered]@{ Version = 1; Mode = 'headless'; StartedUtc = [DateTime]::UtcNow.ToString('o'); Project = $projectRoot;
    DataDirectory = $dataPath; GodotExe = $godotPath; Passed = $false; Steps = $steps; Failure = $null }

# Windows native quoting, including trailing backslashes. No shell command strings are evaluated.
function ConvertTo-NativeArgument([string]$Value) {
    if ($Value.Length -gt 0 -and $Value -notmatch '[\s"]') { return $Value }
    $escaped = [regex]::Replace($Value, '(\\*)"', '$1$1\"')
    $escaped = [regex]::Replace($escaped, '(\\+)$', '$1$1')
    return '"' + $escaped + '"'
}

function Invoke-ValidationStep([string]$Name, [string]$Executable, [string[]]$Arguments, [string[]]$Markers = @(), [switch]$JsonReport, [switch]$CheckGodotLogs) {
    $stdout = Join-Path $outputPath ($Name + '.stdout.log')
    $stderr = Join-Path $outputPath ($Name + '.stderr.log')
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $row = [ordered]@{ Name = $Name; ExitCode = $null; TimedOut = $false; Passed = $false; Milliseconds = 0; StandardOutput = $stdout; StandardError = $stderr }
    $steps.Add($row)
    $process = $null
    try {
        $nativeArguments = ($Arguments | ForEach-Object { ConvertTo-NativeArgument $_ }) -join ' '
        $process = Start-Process -FilePath $Executable -ArgumentList $nativeArguments -WorkingDirectory $projectRoot -WindowStyle Hidden -PassThru -RedirectStandardOutput $stdout -RedirectStandardError $stderr
        [void]$process.Handle
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $row.TimedOut = $true
            # This is only the exact process created for this validation step.
            try { $process.Kill(); $process.WaitForExit() } catch { }
            throw "Validation step '$Name' timed out."
        }
        $row.ExitCode = $process.ExitCode
        if ($process.ExitCode -ne 0) { throw "Validation step '$Name' exited with code $($process.ExitCode)." }
        $output = [IO.File]::ReadAllText($stdout)
        foreach ($marker in $Markers) { if (-not $output.Contains($marker)) { throw "Validation step '$Name' did not emit '$marker'." } }
        if ($CheckGodotLogs) { Assert-GodotValidationLog -StandardOutputPath $stdout -StandardErrorPath $stderr -RequiredMarkers $Markers }
        if ($JsonReport) {
            $report = $output | ConvertFrom-Json
            if ($report.OriginalReconstruction -ne 'verified') { throw "Source reconstruction was not verified by '$Name'." }
        }
        $row.Passed = $true
    }
    finally { $watch.Stop(); $row.Milliseconds = $watch.ElapsedMilliseconds; if ($null -ne $process) { $process.Dispose() } }
}

try {
    $powershellPath = (Get-Command powershell.exe -CommandType Application -ErrorAction Stop).Source
    Invoke-ValidationStep 'godot-log-validator' $powershellPath @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'Test-GodotLogValidation.ps1')) @('Godot log validation groups passed.')
    Invoke-ValidationStep 'build-preview' $dotnetPath @('build', (Join-Path $projectRoot 'Fallout Remake.csproj'))
    Invoke-ValidationStep 'build-inspector' $dotnetPath @('build', (Join-Path $projectRoot 'tools/TempleInspector/TempleInspector.csproj'))
    $inspector = Join-Path $projectRoot 'tools/TempleInspector/bin/Debug/net8.0/TempleInspector.dll'
    # Use the console apphost generated for the documented dotnet run synthetic command; tests remain unchanged.
    $inspectorHost = Join-Path $projectRoot 'tools/TempleInspector/bin/Debug/net8.0/TempleInspector.exe'
    Invoke-ValidationStep 'synthetic' $inspectorHost @('--self-test') @('synthetic test groups passed.')
    foreach ($reportName in @('temple-chest', 'temple-dialogue', 'temple-state', 'arroyo-elder', 'temple-aftermath', 'temple-npc-departure', 'item-origin-route', 'item-art', 'temple-collection', 'temple-barrier', 'explosive-profile', 'item-use-checkpoint', 'barrier-effect', 'barrier-commit', 'combat', 'critical', 'combat-ai')) {
        Invoke-ValidationStep $reportName $dotnetPath @($inspector, '--data-dir', $dataPath, ('--' + $reportName + '-report')) -JsonReport
    }
    $rpu = Test-Path -LiteralPath (Join-Path $dataPath 'mods/rpu.dat')
    $klamathTravelMarkers = @('KLAMATH_TRAVEL_OK')
    if ($rpu) { $klamathTravelMarkers += @('KLAMATH_GECKOS_OK', 'TOXIC_GOO_OK', 'TOXIC_ELEVATOR_OK', 'TOXIC_SENTRY_OK', 'KLAMATH_CANYON_OK') }
    Invoke-ValidationStep 'klamath-travel' $dotnetPath @($inspector, '--data-dir', $dataPath, '--klamath-travel-report') $klamathTravelMarkers
    Invoke-ValidationStep 'klamath-talk' $dotnetPath @($inspector, '--data-dir', $dataPath, '--klamath-talk-report') @('KLAMATH_TALK_OK')
    Invoke-ValidationStep 'klamath-explosives' $dotnetPath @($inspector, '--data-dir', $dataPath, '--klamath-explosives-report') @('KLAMATH_EXPLOSIVES_OK')
    Invoke-ValidationStep 'arroyo-village-talk' $dotnetPath @($inspector, '--data-dir', $dataPath, '--arroyo-village-talk-report') @('ARROYO_VILLAGE_TALK_OK')
    if ($rpu) { Invoke-ValidationStep 'klamath-followers' $dotnetPath @($inspector, '--data-dir', $dataPath, '--klamath-followers-report') @('KLAMATH_FOLLOWERS_OK') }
    if ($rpu) { Invoke-ValidationStep 'klamath-brahmins' $dotnetPath @($inspector, '--data-dir', $dataPath, '--klamath-brahmin-report') @('KLAMATH_BRAHMINS_OK') }
    # No graphical fallback: this command always passes --headless.
    Invoke-ValidationStep 'godot-nature' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--nature-test') @('NATURE_MAP_OK', 'NATURE_TREES_OK', 'NATURE_PICKING_OK', 'NATURE_ASSET_FALLBACK_OK', 'NATURE_MODELS_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-preview' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--preview-test') @(
        'PREVIEW_TEST_OK', 'TEMPLE_ARCHITECTURE_OK', 'CREATURE_MODELS_LAYER_OK', 'TEMPLE_PROPS_LAYER_OK', 'TRAPS_QA_OK', 'SNEAK_OK', 'COMBAT_SLICE_OK', 'COMBAT_LEAVE_OK', 'POISON_OK', 'WANDER_OK', 'CRITICAL_OK', 'HAND_OK', 'COMBAT_BAG_OK', 'CALLED_SHOT_OK', 'THROW_OK', 'PERK_OK', 'REST_OK', 'MEDICAL_OK', 'RELOAD_OK', 'CHARACTER_CREATION_OK', 'SKILL_SHEET_OK', 'ITEM_CHECKPOINT_OK', 'BAG_ORIGIN_OK', 'SCRIPTED_CONTAINER_OK', 'INVENTORY_ART_UI_OK', 'ELEVATION_WALK_GUARD_OK', 'PLACED_USE_PREVIEW_OK', 'BARRIER_PLACEMENT_GUIDANCE_OK', 'EXPLOSIVE_PREPARATION_UI_OK', 'USE_CLOCK_UI_OK', 'BARRIER_EFFECT_UI_OK', 'TEMPLE_EXPLOSIVE_PREVIEW_AUDIT_OK', 'APPLIED_BARRIER_PREVIEW_OK', 'TAKE_ALL_UI_OK', 'RETURN_ALL_UI_OK', 'INITIAL_GATE_PREVIEW_OK', 'TEMPLE_DUEL_OK', 'TEMPLE_KEY_OK', 'TEMPLE_SPEECH_UI_OK', 'TEMPLE_SPEECH_SAVE_UI_OK', 'TEMPLE_NPC_APPROACH_OK', 'TEMPLE_NPC_DEPARTURE_UI_OK', 'TEMPLE_NPC_DEPARTURE_3D_OK', 'TEMPLE_ACTIVE_SPEECH_OK', 'TEMPLE_NPC_AUTOMATIC_OK', 'TEMPLE_NPC_ROUTE_OK', 'TEMPLE_VILLAGE_ROUTE_OK', 'ARROYO_ENTRY_REWARD_OK', 'ARROYO_ENTRY_GLOBALS_OK', 'ARROYO_RETURN_LOOP_OK', 'ARROYO_ELDER_APPROACH_OK', 'ARROYO_ELDER_CONSULTATION_OK', 'ARROYO_ELDER_INVENTORY_OK', 'ARROYO_ELDER_INVENTORY_COVER_OK', 'COV_NATIVE_PROFILE_OK', 'ENTITY_READABILITY_OK', 'SCENE_REVIEW_OK', 'CONTAINER_LOCATOR_OK', 'VISUAL_PREFERENCES_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-cover' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--cover-runtime-test') @('COV_NATIVE_PROFILE_OK', 'COV_WORLD_PROFILE_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-cover-hud' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--cover-hud-test') @('COV_HUD_CLASSIC_OK', 'COV_HUD_HALF_OK', 'COV_HUD_ATTACK_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-overwatch-hud' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--overwatch-hud-test') @('REA001_OVERWATCH_HUD_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-companion-inventory' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--companion-inventory-test') @('CMP001_COMPANION_INVENTORY_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-prologue' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--prologue-test') @('PROLOGUE_DIALOGUE_OK', 'PROLOGUE_SMOKE_OK', 'PROLOGUE_HERBS_OK', 'PRL04_CRITTER_RUN_OK', 'PRL04_SMOKE_FOLLOW_OK', 'CMP001_PARTY_UNDO_OK', 'CMP001_PARTY_FIGHT_OK', 'PRL04_SMOKE_HOME_OK', 'PROLOGUE_VILLAGERS_OK', 'PROLOGUE_PLANTS_OK', 'PROLOGUE_SKILLS_OK', 'PROLOGUE_ELDER_OK', 'PROLOGUE_PREVIEW_OK') -CheckGodotLogs
    # KLA-001: the Rat Caves (klaratcv) load only from the RPU; Vanilla's header index is -1 (--klamath-travel-report lists it unavailable).
    if ($rpu) {
        Invoke-ValidationStep 'godot-debug-arsenal' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--debug-arsenal-test') @('DEBUG_ARSENAL_KLAMATH_OK') -CheckGodotLogs
        Invoke-ValidationStep 'godot-klamath' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--klamath-test') @('KLA001_BARTER_OK', 'KLA001_TALK_OK', 'KLA001_TRAVEL_OK', 'KLA001_STEAL_COMBAT_OK', 'KLA001_SULIK_OK', 'COMBAT_CONTROL_OK', 'COMBAT_CONTROL_BEST_WEAPON_OK', 'COMBAT_CONTROL_AI_TURN_OK', 'KLA001_SULIK_TRAVEL_OK', 'KLA001_SULIK_WAIT_OK', 'KLA001_GRAZING_EXIT_OK', 'KLA001_DUNTON_RUSTLING_OK', 'KLA001_BRAHMINS_OK', 'KLA001_TOXIC_CAVES_OK', 'KLA001_SMILEY_ESCORT_OK', 'KLA001_SMILEY_COMBAT_OK', 'KLA001_RAT_ENCOUNTER_OK', 'KLA001_RAT_COLLAPSE_OK', 'KLA001_TOXIC_GECKOS_OK', 'KLA001_TOXIC_GOO_OK', 'KLA001_TOXIC_GENERATOR_OK', 'KLA001_TOXIC_SENTRY_OK', 'KLA001_CANYON_OK', 'KLA001_BULLETIN_BOARD_OK', 'KLA001_FLOOR_ITEM_OK', 'KLA001_VIC_DOOR_OK', 'KLA001_TOWNSFOLK_MODELS_OK', 'KLA001_CREATURE_MODELS_OK', 'KLA001_DAY_NIGHT_OK') -CheckGodotLogs
    }
    Invoke-ValidationStep 'godot-prl04' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--prl04-test') @('PRL04_AUDIO_OK', 'PRL04_VILLAGE_OK', 'PRL04_BRAHMIN_DRINK_OK', 'PRL04_NPCS_OK', 'PRL04_BRIDGE_GARDEN_OK', 'PRL04_BARTER_UI_OK', 'PRL04_WORLDMAP_UI_OK', 'PRL04_ALL_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-cover-tall-audit' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--cover-tall-audit-test') @('COV_TALL_AUDIT_OK', 'COV_TRUNK_PROXY_DRAFT_OK', 'COV_TRUNK_COMPONENTS_OK', 'COV_TRUNK_SEGMENTS_OK', 'COV_COMPOUND_CONTRACT_OK', 'COV_COMPOUND_BINDING_OK', 'COV_COMPOUND_COMBAT_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-cover-wall-corner' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--cover-wall-corner-test') @('COV_WALL_CORNER_OK', 'COV_WALL_SWEEP_OK', 'COV_WALL_TRIANGLES_OK', 'COV_WALL_PERCEPTION_OK') -CheckGodotLogs
    Invoke-ValidationStep 'godot-cover-wall-campaign' $godotPath @('--headless', '--path', $projectRoot, '--', '--data-dir', $dataPath, '--cover-wall-campaign-test') @('COV_WALL_CAMPAIGN_OK') -CheckGodotLogs
    $manifest.Passed = $true
}
catch { $manifest.Failure = $_.Exception.Message }
finally {
    $manifest.CompletedUtc = [DateTime]::UtcNow.ToString('o')
    $manifest | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $manifestPath -Encoding UTF8
}
[PSCustomObject]@{ Passed = $manifest.Passed; StepCount = $steps.Count; Manifest = $manifestPath; Failure = $manifest.Failure } | ConvertTo-Json
if (-not $manifest.Passed) { exit 1 }
exit 0
