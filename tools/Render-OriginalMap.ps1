param(
    [Parameter(Mandatory = $true)][string]$Map,
    [string]$Out = "",
    [string]$DataDir = "D:\Games\fallout2\Fallout 2 English",
    [int]$Elevation = 0,
    [int]$CenterHex = -1,
    [string]$Viewport = "",
    [int]$Downsample = 1,
    [switch]$NoRoofs,
    [switch]$OverlayScroll,
    [switch]$OverlayBlockers,
    [switch]$OverlayExits,
    [switch]$Inspect
)

$ErrorActionPreference = "Stop"
$repoRoot = Split-Path -Parent $PSScriptRoot
$cliArgs = @("--data-dir", $DataDir, "--render-map", "--map", $Map, "--elevation", "$Elevation", "--downsample", "$Downsample")
if ($Out -ne "") { $cliArgs += @("--out", $Out) }
if ($CenterHex -ge 0) { $cliArgs += @("--center-hex", "$CenterHex") }
if ($Viewport -ne "") { $cliArgs += @("--viewport", $Viewport) }
if ($NoRoofs) { $cliArgs += "--no-roofs" }
if ($OverlayScroll) { $cliArgs += "--overlay-scroll" }
if ($OverlayBlockers) { $cliArgs += "--overlay-blockers" }
if ($OverlayExits) { $cliArgs += "--overlay-exits" }
if ($Inspect) { $cliArgs += "--inspect" }

& dotnet run --project "$repoRoot\tools\TempleInspector\TempleInspector.csproj" -- @cliArgs
exit $LASTEXITCODE
