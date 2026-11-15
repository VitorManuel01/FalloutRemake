param(
    [string]$SourceRoot = 'D:\FalloutRemakeAssets\Characters\Narg\fo4_npc',
    [string]$ProjectPath = (Split-Path $PSScriptRoot -Parent)
)
$ErrorActionPreference = 'Stop'
$stageRoot = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not (Test-Path -LiteralPath (Join-Path $stageRoot 'project.godot'))) { throw 'Not a Godot project.' }
$stageManifest = Get-Content -LiteralPath (Join-Path $stageRoot 'ui/characters/manifest.json') -Raw | ConvertFrom-Json
$stageOutput = Join-Path $stageRoot 'ui/characters/fo4'
New-Item -ItemType Directory -Force -Path $stageOutput | Out-Null
foreach ($stageFile in @('Narg_game.glb', 'nate_01.face.png')) {
    $stageRelative = if ($stageFile -eq 'Narg_game.glb') { $stageFile } else { 'renders/nate_01.face.png' }
    $stageSource = Join-Path $SourceRoot $stageRelative
    $stageTarget = Join-Path $stageOutput $stageFile
    $stageExpected = ($stageManifest.sources | Where-Object { [IO.Path]::GetFileName($_.source) -eq $stageFile }).sha256
    if ((Get-FileHash -LiteralPath $stageSource -Algorithm SHA256).Hash -ne $stageExpected) { throw "Source differs from approved appearance: $stageSource" }
    if (Test-Path -LiteralPath $stageTarget) {
        if ((Get-FileHash -LiteralPath $stageTarget -Algorithm SHA256).Hash -ne $stageExpected) { throw "Preserving a changed destination: $stageTarget" }
    } else { Copy-Item -LiteralPath $stageSource -Destination $stageTarget }
    Write-Output "CHARACTER_PRESENTATION_SOURCE_OK: $stageFile"
}
