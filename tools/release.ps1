# Builds a release: program, signed package and the one setup file. PowerShell 7.
#
#   pwsh tools/release.ps1 -Version 1.0.0 -Notes "First version"
#       -> release/1.0.0/  KittyTaskbarSetup.exe   the file for a new computer
#                          KittyTaskbar.zip, update.json, update.json.sig   what the Update button fetches
#   pwsh tools/release.ps1 -Version 1.0.0 -Publish      puts the finished folder on GitHub as release v1.0.0 (gh must be signed in)
#   pwsh tools/release.ps1 -NewKey                      once, at the very beginning: makes the release key
#   -Again                                              builds a version once more that nobody has got yet
#
# The private key lies outside of this folder (../KittyTaskbar_key) and never leaves this computer. Whoever has it can send
# programs to everybody who uses the bar; without it nobody can ever update them again. Keep a safe copy.
param(
  [string]$Version = '',
  [string]$Notes = '',
  [switch]$Publish,
  [switch]$NewKey,
  [switch]$Again,
  [string]$KeyFolder = ''
)
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion.Major -lt 7) { throw 'Please run this with PowerShell 7 (pwsh).' }
$root = Split-Path -Parent $PSScriptRoot
if (-not $KeyFolder) { $KeyFolder = Join-Path (Split-Path -Parent $root) 'KittyTaskbar_key' }
$keyFile = Join-Path $KeyFolder 'release-key.pem'
$keySource = Join-Path $root 'shared/ReleaseKey.cs'
$P256 = [Security.Cryptography.ECCurve]::CreateFromFriendlyName('nistP256')
function Get-PublicParts([Security.Cryptography.ECDsa]$k) { $q = $k.ExportParameters($false).Q; [Convert]::ToBase64String($q.X), [Convert]::ToBase64String($q.Y) }

# ---------------------------------------------------------------- the key
if ($NewKey) {
  if (Test-Path -LiteralPath $keyFile) { throw "There is a key already: $keyFile. A new one would cut off everybody who has the program." }
  New-Item -ItemType Directory -Force -Path $KeyFolder | Out-Null
  # this user only: no inherited rights, nobody else in the list
  $me = [Security.Principal.WindowsIdentity]::GetCurrent().User
  $acl = [Security.AccessControl.DirectorySecurity]::new()
  $acl.SetOwner($me); $acl.SetAccessRuleProtection($true, $false)
  $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($me, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
  Set-Acl -LiteralPath $KeyFolder -AclObject $acl
  $k = [Security.Cryptography.ECDsa]::Create($P256)
  [IO.File]::WriteAllText($keyFile, $k.ExportPkcs8PrivateKeyPem())
  [IO.File]::WriteAllText((Join-Path $KeyFolder 'READ ME.txt'), "The release key of Kitty Taskbar. Private: never share it, never put it into git.`r`nWithout it no update can be made any more, so keep a second copy in a safe place.`r`n")
  $k.Dispose()
  "New key made in $KeyFolder"
}
if (-not (Test-Path -LiteralPath $keyFile)) { throw "The release key is missing ($keyFile). Only for the very first release: -NewKey" }
$key = [Security.Cryptography.ECDsa]::Create()
$key.ImportFromPem([IO.File]::ReadAllText($keyFile))
$x, $y = Get-PublicParts $key

$text = [IO.File]::ReadAllText($keySource)
$inside = [regex]::Matches($text, 'const string [XY] = "([^"]*)"') | ForEach-Object { $_.Groups[1].Value }
if (-not $inside[0]) {
  $text = [regex]::Replace([regex]::Replace($text, '(const string X = ")[^"]*"', "`${1}$x`""), '(const string Y = ")[^"]*"', "`${1}$y`"")
  [IO.File]::WriteAllText($keySource, $text)
  'The public half was written into shared/ReleaseKey.cs'
}
elseif ($inside[0] -ne $x -or $inside[1] -ne $y) { throw 'shared/ReleaseKey.cs belongs to another key. Programs with that key would refuse this release.' }
if (-not $Version) { return }

# ---------------------------------------------------------------- build
if ($Version -notmatch '^\d{1,4}\.\d{1,4}\.\d{1,4}$') { throw 'The version needs three numbers, for example 1.0.1' }
$out = Join-Path $root "release/$Version"
if ($Publish) {
  $setup = Join-Path $out 'KittyTaskbarSetup.exe'
  if (-not (Test-Path -LiteralPath $setup)) { throw "Build it first, without -Publish: $out" }
  $check = Start-Process -FilePath $setup -ArgumentList '--verify' -PassThru -Wait
  if ($check.ExitCode -ne 0) { throw 'The setup in the release folder is not intact.' }
  $n = (Get-Content -Raw -LiteralPath (Join-Path $out 'update.json') | ConvertFrom-Json).notes
  $repo = [regex]::Matches([IO.File]::ReadAllText((Join-Path $root 'shared/Repo.cs')), 'const string (?:Owner|Name) = "([^"]+)"') | ForEach-Object { $_.Groups[1].Value }   # exactly the place the program asks
  gh release create "v$Version" --repo ($repo -join '/') (Join-Path $out 'KittyTaskbarSetup.exe') (Join-Path $out 'KittyTaskbar.zip') (Join-Path $out 'update.json') (Join-Path $out 'update.json.sig') --title "Kitty Taskbar $Version" --notes $n
  if ($LASTEXITCODE) { throw 'gh did not make the release' }
  return
}
# one version, one file: a second, different 1.0.0 would never reach those who have the first
if ((Test-Path -LiteralPath (Join-Path $out 'KittyTaskbarSetup.exe')) -and -not $Again) { throw "Version $Version is finished already: $out. Take the next number, or -Again if nobody has it yet." }
if (Test-Path -LiteralPath $out) { Remove-Item -LiteralPath $out -Recurse -Force }
$files = Join-Path $out 'build'
New-Item -ItemType Directory -Force -Path $files | Out-Null
function Build([string]$project, [string]$to, [string[]]$more) {
  $say = & dotnet build (Join-Path $root $project) -c Release --no-incremental -nologo -v q "-p:Version=$Version" "-p:OutputPath=$to/" -p:AppendTargetFrameworkToOutputPath=false @more
  if ($LASTEXITCODE) { $say | Select-String 'error' | Select-Object -First 8; throw "$project did not build" }
}
Build 'KittyTaskbar.csproj' $files @()
Get-ChildItem -LiteralPath $files -Include '*.pdb', '*.xml' -Recurse | Remove-Item -Force

# ---------------------------------------------------------------- package: always the same order and time, so the same source gives the same file
Add-Type -AssemblyName System.IO.Compression
$zip = Join-Path $out 'KittyTaskbar.zip'
$fs = [IO.File]::Create($zip)
$z = [IO.Compression.ZipArchive]::new($fs, [IO.Compression.ZipArchiveMode]::Create)
foreach ($f in Get-ChildItem -LiteralPath $files -File -Recurse | Sort-Object { $_.FullName.ToLowerInvariant() }) {
  $e = $z.CreateEntry([IO.Path]::GetRelativePath($files, $f.FullName).Replace('\', '/'), [IO.Compression.CompressionLevel]::SmallestSize)
  $e.LastWriteTime = [DateTimeOffset]::new(2026, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
  $s = $e.Open(); $b = [IO.File]::ReadAllBytes($f.FullName); $s.Write($b, 0, $b.Length); $s.Dispose()
}
$z.Dispose(); $fs.Dispose()
$json = [ordered]@{ version = $Version; size = (Get-Item -LiteralPath $zip).Length; sha256 = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash; notes = $Notes } | ConvertTo-Json
$bytes = [Text.UTF8Encoding]::new($false).GetBytes($json)
[IO.File]::WriteAllBytes((Join-Path $out 'update.json'), $bytes)
[IO.File]::WriteAllText((Join-Path $out 'update.json.sig'), [Convert]::ToBase64String($key.SignData($bytes, [Security.Cryptography.HashAlgorithmName]::SHA256)))
$key.Dispose()

# ---------------------------------------------------------------- setup
$made = Join-Path $out 'setup'
Build 'setup/KittyTaskbarSetup.csproj' $made @("-p:Package=$out")
Copy-Item -LiteralPath (Join-Path $made 'KittyTaskbarSetup.exe') -Destination $out
Remove-Item -LiteralPath $made -Recurse -Force
$check = Start-Process -FilePath (Join-Path $out 'KittyTaskbarSetup.exe') -ArgumentList '--verify' -PassThru -Wait
if ($check.ExitCode -ne 0) { throw "The finished setup does not accept its own package (exit code $($check.ExitCode))" }

# nothing of this computer may be inside
$private = @($env:USERNAME, $env:COMPUTERNAME, $root, (Split-Path -Parent $root), $env:USERPROFILE) | Where-Object { $_ -and $_.Length -gt 3 } | Select-Object -Unique
$found = foreach ($f in @(Get-Item -LiteralPath (Join-Path $out 'KittyTaskbarSetup.exe')) + @(Get-ChildItem -LiteralPath $files -File -Recurse)) {
  $raw = [IO.File]::ReadAllBytes($f.FullName)
  $all = [Text.Encoding]::Latin1.GetString($raw) + [Text.Encoding]::Unicode.GetString($raw) + [Text.Encoding]::Unicode.GetString($raw, 1, $raw.Length - 1 - (($raw.Length - 1) % 2))
  foreach ($w in $private) { if ($all.Contains($w, 'OrdinalIgnoreCase')) { "$($f.Name): $w" } }
}
if ($found) { throw "Private words inside the files: $($found -join '; ')" }

Get-ChildItem -LiteralPath $out -File | ForEach-Object { '{0,-26} {1,8:N0} KB' -f $_.Name, ($_.Length / 1KB) }
"Ready: $out"
