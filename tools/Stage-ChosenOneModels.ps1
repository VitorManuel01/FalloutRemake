param(
    [string]$SourceRoot = 'D:\FalloutRemakeAssets\Characters\ChosenOnePresets',
    [string]$ProjectPath = (Split-Path $PSScriptRoot -Parent)
)
$ErrorActionPreference = 'Stop'
$chosenProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$chosenSourceRoot = (Resolve-Path -LiteralPath $SourceRoot).Path
if (-not (Test-Path -LiteralPath (Join-Path $chosenProject 'project.godot'))) { throw 'Not a Godot project.' }
$chosenManifest = Get-Content -LiteralPath (Join-Path $chosenProject 'ui/characters/custom-models.json') -Raw | ConvertFrom-Json
$chosenCatalog = Join-Path $chosenSourceRoot $chosenManifest.sourceCatalog
if ((Get-FileHash -LiteralPath $chosenCatalog -Algorithm SHA256).Hash -ne $chosenManifest.sourceCatalogSha256) {
    throw "Unapproved Chosen One catalog: $chosenCatalog"
}
$chosenCatalogData = Get-Content -LiteralPath $chosenCatalog -Raw | ConvertFrom-Json
if (@($chosenManifest.presets).Count -ne 30 -or @($chosenCatalogData.presets).Count -ne 30) { throw 'Expected exactly 30 approved presets.' }
$chosenFiles = @()
foreach ($chosenPreset in $chosenManifest.presets) {
    $chosenEntry = @($chosenCatalogData.presets | Where-Object { $_.id -ceq $chosenPreset.id })
    if ($chosenEntry.Count -ne 1) { throw "Missing or duplicate catalog preset: $($chosenPreset.id)" }
    $chosenFiles += [pscustomobject]@{ Source = $chosenPreset.sourceModel; Target = $chosenPreset.target; Hash = $chosenPreset.sha256; Bytes = $chosenPreset.bytes }
    $chosenFiles += [pscustomobject]@{ Source = $chosenPreset.sourceClips; Target = $chosenPreset.clipsTarget; Hash = $chosenPreset.clipsSha256; Bytes = $chosenPreset.clipsBytes }
}
if (@($chosenFiles.Target | Sort-Object -Unique).Count -ne 60) { throw 'Duplicate Chosen One target paths.' }
# Validate every approved source before creating directories or modifying a destination.
foreach ($chosenFile in $chosenFiles) {
    $chosenSource = [IO.Path]::GetFullPath((Join-Path $chosenSourceRoot $chosenFile.Source))
    $chosenTarget = [IO.Path]::GetFullPath((Join-Path $chosenProject $chosenFile.Target))
    $chosenTargetRoot = [IO.Path]::GetFullPath((Join-Path $chosenProject 'Assets/Characters/ChosenOne')) + [IO.Path]::DirectorySeparatorChar
    if (-not $chosenSource.StartsWith($chosenSourceRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Source path escapes approved asset directory.' }
    if (-not $chosenTarget.StartsWith($chosenTargetRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Target path escapes Chosen One staging directory.' }
    if ((Get-Item -LiteralPath $chosenSource).Length -ne $chosenFile.Bytes -or
        (Get-FileHash -LiteralPath $chosenSource -Algorithm SHA256).Hash -ne $chosenFile.Hash) {
        throw "Unapproved Chosen One export: $chosenSource"
    }
}
$chosenBackupRoot = Join-Path $chosenProject ('.local/chosen-one-model-backups/' + [Guid]::NewGuid().ToString('N'))
$chosenCopied = 0
$chosenUnchanged = 0
foreach ($chosenFile in $chosenFiles) {
    $chosenSource = Join-Path $chosenSourceRoot $chosenFile.Source
    $chosenTarget = Join-Path $chosenProject $chosenFile.Target
    if (Test-Path -LiteralPath $chosenTarget) {
        if ((Get-FileHash -LiteralPath $chosenTarget -Algorithm SHA256).Hash -eq $chosenFile.Hash) {
            $chosenUnchanged++
            continue
        }
        $chosenBackup = Join-Path $chosenBackupRoot $chosenFile.Target
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($chosenBackup)) | Out-Null
        Copy-Item -LiteralPath $chosenTarget -Destination $chosenBackup
        Write-Output "CHOSEN_ONE_BACKUP: $chosenBackup"
    }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($chosenTarget)) | Out-Null
    Copy-Item -LiteralPath $chosenSource -Destination $chosenTarget -Force
    if ((Get-FileHash -LiteralPath $chosenTarget -Algorithm SHA256).Hash -ne $chosenFile.Hash) { throw "Staged file hash mismatch: $chosenTarget" }
    $chosenCopied++
}
Write-Output "CHOSEN_ONE_STAGE_OK: presets=30; copied=$chosenCopied; unchanged=$chosenUnchanged; catalog=$($chosenManifest.sourceCatalogSha256)"
