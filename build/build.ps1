<#
  PES13 Arena Launcher - reproducible build (Windows).
  Needs: .NET SDK 6+ (8 recommended). The result runs on Windows 10/11 x64 with the built-in .NET Framework 4.8.

  .\build\build.ps1                      build + self-test + portable zip + SHA256
  .\build\build.ps1 -SkipTests           skip the self-test
  .\build\build.ps1 -PfxPath c.pfx       also sign the EXE (password from env PES13_PFX_PASSWORD)
#>
param(
  [string]$Configuration = "Release",
  [switch]$SkipTests,
  [string]$PfxPath = "",
  [string]$TimestampUrl = "http://timestamp.digicert.com"
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw "dotnet SDK not found. Install from https://dotnet.microsoft.com/download" }
$version = ([xml](Get-Content "$root\Directory.Build.props")).Project.PropertyGroup.Version
$dist = Join-Path $root "dist"
$portable = Join-Path $dist "PES13Arena-$version-Portable"
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Path $portable | Out-Null

Write-Host "== Build ($Configuration) ==" -ForegroundColor Cyan
dotnet build "$root\PES13Arena.sln" -c $Configuration -nologo
if ($LASTEXITCODE -ne 0) { throw "build failed" }

if (-not $SkipTests) {
  Write-Host "== Self-test ==" -ForegroundColor Cyan
  $testExe = Get-ChildItem "$root\tests\PES13Arena.SelfTest\bin\$Configuration" -Recurse -Filter "PES13Arena.SelfTest.exe" | Select-Object -First 1
  & $testExe.FullName
  if ($LASTEXITCODE -ne 0) { throw "self-test failed" }
  Copy-Item (Join-Path $testExe.DirectoryName "selftest-report.txt") $dist -ErrorAction SilentlyContinue
}

$out = Join-Path "$root\src\PES13Arena.App\bin\$Configuration" "net48"
$exe = Join-Path $out "PES13Arena.exe"
if (-not (Test-Path $exe)) { throw "PES13Arena.exe not found in $out" }

if ($PfxPath) {
  Write-Host "== Signing ==" -ForegroundColor Cyan
  $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin" -Recurse -Filter signtool.exe -ErrorAction SilentlyContinue | Where-Object { $_.FullName -match "x64" } | Select-Object -Last 1
  if (-not $signtool) { throw "signtool.exe not found (install the Windows SDK)" }
  & $signtool.FullName sign /fd SHA256 /f $PfxPath /p $env:PES13_PFX_PASSWORD /tr $TimestampUrl /td SHA256 $exe
  if ($LASTEXITCODE -ne 0) { throw "signing failed" }
} else {
  Write-Host "EXE is NOT signed. Windows SmartScreen will warn on public downloads until a valid certificate is used." -ForegroundColor Yellow
}

Write-Host "== Package ==" -ForegroundColor Cyan
Copy-Item $exe $portable
Copy-Item "$exe.config" $portable -ErrorAction SilentlyContinue
Copy-Item "$root\config\arena.config.json" $portable
Copy-Item "$root\docs\README.fa.md" $portable
Copy-Item "$root\THIRD-PARTY-NOTICES.txt" $portable
Set-Content -Path (Join-Path $portable "portable.flag") -Value "Settings and logs are kept in the 'data' folder next to the EXE." -Encoding UTF8
Copy-Item $exe $dist
$zip = Join-Path $dist "PES13Arena-$version-Portable.zip"
Compress-Archive -Path "$portable\*" -DestinationPath $zip

$lines = foreach ($f in @($exe, $zip)) { $h = (Get-FileHash $f -Algorithm SHA256).Hash.ToLower(); "$h  $(Split-Path $f -Leaf)" }
$lines | Set-Content (Join-Path $dist "SHA256SUMS.txt") -Encoding ASCII
Write-Host "Done:" -ForegroundColor Green
Get-ChildItem $dist | ForEach-Object { Write-Host "  $($_.Name)" }
