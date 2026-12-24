# Builds the test programs and runs the checks. PowerShell 7.
#
#   pwsh tools/check.ps1                      everything, about 7 minutes
#   pwsh tools/check.ps1 -Only "Updates"      only the parts with these words in their title
#
# Nothing real is touched: a fake bar, a paper taskbar, and a scratch folder (work/) in place of registry, start menu,
# desktop and settings. The windows of the setup are opened on a desktop of their own that nobody sees.
param([string]$Only = '', [int]$Seconds = 1200)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$work = Join-Path $root 'work'
function Build([string]$project, [string[]]$more) {
  $say = & dotnet build (Join-Path $root $project) -c Debug -nologo -v q @more
  if ($LASTEXITCODE) { $say | Select-String 'error' | Select-Object -First 8; throw "$project did not build, nothing was run" }
}
if (Test-Path -LiteralPath "$work/next") { Remove-Item -LiteralPath "$work/next" -Recurse -Force }
Build 'KittyTaskbar.csproj' @('-p:Version=1.1.0', "-p:OutputPath=$work/next/", '-p:AppendTargetFrameworkToOutputPath=false')   # "the next version" for the update checks
Build 'KittyTaskbar.csproj' @()
Build 'setup/KittyTaskbarSetup.csproj' @()

$run = [Diagnostics.ProcessStartInfo]::new((Join-Path $root 'bin/Debug/net48/KittyTaskbar.exe'))
foreach ($a in '--home', "$work/home", '--check', "$work/check", '--src', $root, '--next', "$work/next", '--setup', (Join-Path $root 'setup/bin/Debug/net48/KittyTaskbarSetup.exe'), '--only', $Only) { $run.ArgumentList.Add($a) }
$p = [Diagnostics.Process]::Start($run)
if (-not $p.WaitForExit($Seconds * 1000)) { $p.Kill(); Write-Output "not finished after $Seconds seconds"; exit 3 }
$result = Join-Path $work 'check/checks.txt'
if (-not (Test-Path -LiteralPath $result)) { Write-Output "ended with code $($p.ExitCode) and without a result"; exit 4 }
Get-Content -LiteralPath $result -Encoding utf8
exit $p.ExitCode
