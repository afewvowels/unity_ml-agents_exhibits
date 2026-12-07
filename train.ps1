<#
.SYNOPSIS
  Train an exhibit headless with several copies of its standalone build.

.EXAMPLE
  .\train.ps1 -RunId chameleon-04 -InitFrom chameleon-03
  .\train.ps1 -RunId chameleon-04 -Resume
  .\train.ps1 -RunId chameleon-04 -Force          # throw away chameleon-04 and start it over
  .\train.ps1 -RunId chameleon-04 -NumEnvs 6 -Graphics
  .\train.ps1 -RunId parking-maniac-01 -Behavior ParkingLot -Config ParkingLotReckless
  .\train.ps1 -RunId biplane-01 -Behavior Biplane -BasePort 5105   # alongside another run

  First build the env in Unity: Exhibits > Build Training Env > Chameleon
#>
param(
    [Parameter(Mandatory = $true)][string]$RunId,
    [string]$Behavior = "Chameleon",
    [string]$Config,            # config\<Config>.yaml (default: the Behavior name)
    [int]$NumEnvs = 4,          # copies of the build running at once (each uses a CPU core or so)
    [int]$TimeScale = 20,
    [switch]$Resume,            # continue this RunId
    [string]$InitFrom,          # start a new RunId from another run's brain
    [switch]$Graphics,          # show the windows (slower); default is headless
    [int]$BasePort = 0,         # set (e.g. 5105) to run alongside another training run; default 5005
    [switch]$Force              # overwrite this RunId and start it over from scratch
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

$exe = Join-Path $root "Builds\$Behavior\$Behavior.exe"
if (-not (Test-Path $exe)) {
    throw "No build at $exe. In Unity: Exhibits > Build Training Env > $Behavior"
}
if (-not $Config) { $Config = $Behavior }
$config = Join-Path $root "config\$Config.yaml"
if (-not (Test-Path $config)) { throw "No config at $config" }

& (Join-Path $root ".venv\Scripts\Activate.ps1")
# Works around the StrictVersion error in mlagents 1.1.0 with newer setuptools
$env:SETUPTOOLS_USE_DISTUTILS = "stdlib"

$mlArgs = @(
    $config,
    "--run-id=$RunId",
    "--env=$exe",
    "--num-envs=$NumEnvs",
    "--time-scale=$TimeScale"
)
if (-not $Graphics) { $mlArgs += "--no-graphics" }
if ($Resume)        { $mlArgs += "--resume" }
if ($InitFrom)      { $mlArgs += "--initialize-from=$InitFrom" }
if ($BasePort)      { $mlArgs += "--base-port=$BasePort" }
if ($Force)         { $mlArgs += "--force" }

Write-Host "mlagents-learn $($mlArgs -join ' ')" -ForegroundColor Cyan
Push-Location $root
try {
    mlagents-learn @mlArgs
}
finally {
    Pop-Location
    # mlagents-learn sometimes leaves copies of the build running when it stops; close them.
    $leftover = Get-Process -Name $Behavior -ErrorAction SilentlyContinue |
        Where-Object { $_.Path -eq (Resolve-Path $exe).Path }
    if ($leftover) {
        Write-Host "Closing $($leftover.Count) leftover $Behavior.exe" -ForegroundColor Yellow
        $leftover | Stop-Process -Force
    }
}
