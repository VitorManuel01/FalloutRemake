param(
    [string]$SourceRoot = 'D:\FalloutRemakeAssets\Characters',
    [string]$ProjectPath = (Split-Path $PSScriptRoot -Parent)
)
$ErrorActionPreference = 'Stop'
$worldRoot = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not (Test-Path -LiteralPath (Join-Path $worldRoot 'project.godot'))) { throw 'Not a Godot project.' }
$worldManifest = Get-Content -LiteralPath (Join-Path $worldRoot 'ui/characters/world-models.json') -Raw | ConvertFrom-Json
$worldFiles = @($worldManifest.assets)
# Validate the entire approved source set before changing any destination.
foreach ($worldAsset in $worldFiles) {
    $worldSource = Join-Path $SourceRoot $worldAsset.source
    if ((Get-FileHash -LiteralPath $worldSource -Algorithm SHA256).Hash -ne $worldAsset.sha256) { throw "Unapproved FO4 export: $worldSource" }
}
$worldBackup = Join-Path $worldRoot ('.local/fo4-model-backups/' + [Guid]::NewGuid().ToString('N'))
foreach ($worldAsset in $worldFiles) {
    $worldSource = Join-Path $SourceRoot $worldAsset.source
    $worldTarget = Join-Path $worldRoot $worldAsset.target
    if (Test-Path -LiteralPath $worldTarget) {
        if ((Get-FileHash -LiteralPath $worldTarget -Algorithm SHA256).Hash -eq $worldAsset.sha256) {
            Write-Output "FO4_WORLD_SOURCE_OK: $($worldAsset.target)"; continue
        }
        $worldOld = Join-Path $worldBackup $worldAsset.target
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($worldOld)) | Out-Null
        Copy-Item -LiteralPath $worldTarget -Destination $worldOld
        Write-Output "FO4_WORLD_BACKUP: $worldOld"
    }
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($worldTarget)) | Out-Null
    Copy-Item -LiteralPath $worldSource -Destination $worldTarget -Force
    if ((Get-FileHash -LiteralPath $worldTarget -Algorithm SHA256).Hash -ne $worldAsset.sha256) { throw "Staged file hash mismatch: $worldTarget" }
    Write-Output "FO4_WORLD_SOURCE_OK: $($worldAsset.target)"
}
