<#
.SYNOPSIS
  Builds SafeSave, runs the unit tests, deploys it (per-user, no admin needed)
  into your Revit version folder, and prints the manual acceptance checklist.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\test-plugin.ps1 -RevitVersion 2025 -LaunchRevit

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\test-plugin.ps1 -RevitVersion 2023 -SkipTests

.NOTES
  Close Revit before running this: Windows locks the DLL that Revit has loaded.
  Prerequisites: Windows + the Revit version you test + a .NET SDK
  (.NET 8 for Revit 2025/2026 and the unit tests, .NET 10 for Revit 2027;
   the .NET Framework 4.8 build uses the reference-assemblies package).
  Full guide and acceptance checklist: TESTING.md
#>
[CmdletBinding()]
param(
    [ValidateSet("2023", "2024", "2025", "2026", "2027")]
    [string]$RevitVersion = "2025",
    [switch]$SkipTests,
    [switch]$SkipDeploy,
    [switch]$LaunchRevit
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
if (-not $root) { $root = (Get-Location).Path }

function Find-DotNet {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $fallback = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
    if (Test-Path $fallback) { return $fallback }
    throw "dotnet SDK not found. Install it from https://dotnet.microsoft.com/download then run this script again."
}

Write-Host "SafeSave tester - Revit $RevitVersion" -ForegroundColor Cyan

$revitProc = Get-Process -Name Revit -ErrorAction SilentlyContinue
if ($revitProc) {
    throw "Revit is running. Close Revit first, then run this script again (Windows locks loaded DLLs)."
}

$map = @{
    "2023" = @{ Project = "src\SafeSave\SafeSave.R2023.csproj"; ApiDir = "C:\Program Files\Autodesk\Revit 2023" }
    "2024" = @{ Project = "src\SafeSave\SafeSave.R2023.csproj"; ApiDir = "C:\Program Files\Autodesk\Revit 2024" }
    "2025" = @{ Project = "src\SafeSave\SafeSave.R2025.csproj"; ApiDir = "C:\Program Files\Autodesk\Revit 2025" }
    "2026" = @{ Project = "src\SafeSave\SafeSave.R2026.csproj"; ApiDir = "C:\Program Files\Autodesk\Revit 2026" }
    "2027" = @{ Project = "src\SafeSave\SafeSave.R2027.csproj"; ApiDir = "C:\Program Files\Autodesk\Revit 2027" }
}
$cfg = $map[$RevitVersion]
$apiDll = Join-Path $cfg.ApiDir "RevitAPI.dll"
if (-not (Test-Path $apiDll)) {
    throw "RevitAPI.dll not found at '$apiDll'. Install Revit $RevitVersion, or pass a different -RevitVersion that is installed."
}

$dotnet = Find-DotNet
Write-Host "dotnet: $dotnet"

if (-not $SkipTests) {
    Write-Host "`n=== 1/3 Unit tests (SafeSave.Core logic) ===" -ForegroundColor Cyan
    & $dotnet test (Join-Path $root "tests\SafeSave.Core.Tests\SafeSave.Core.Tests.csproj") --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed. Fix them before deploying (or use -SkipTests to override)." }
    Write-Host "Unit tests passed."
} else {
    Write-Host "`n=== 1/3 Unit tests SKIPPED (-SkipTests) ===" -ForegroundColor Yellow
}

Write-Host "`n=== 2/3 Building for Revit $RevitVersion ===" -ForegroundColor Cyan
$projectPath = Join-Path $root $cfg.Project
& $dotnet build $projectPath -c Release "-p:RevitApiDir=$($cfg.ApiDir)" --nologo -v minimal
if ($LASTEXITCODE -ne 0) { throw "Build failed for Revit $RevitVersion. See the error above." }

$projectDir = Split-Path $projectPath
$projName = [IO.Path]::GetFileNameWithoutExtension($cfg.Project)
$outDir = Join-Path $projectDir "bin\$projName\Release"
$dll = Join-Path $outDir "SafeSave.dll"
$coreDll = Join-Path $outDir "SafeSave.Core.dll"
if (-not (Test-Path $dll)) { throw "Build output not found: $dll" }
Write-Host "Built: $dll"

if ($SkipDeploy) {
    Write-Host "`n=== 3/3 Deploy SKIPPED (-SkipDeploy) ===" -ForegroundColor Yellow
} else {
    Write-Host "`n=== 3/3 Deploying (per-user, no admin needed) ===" -ForegroundColor Cyan
    $addinsRoot = Join-Path $env:APPDATA "Autodesk\Revit\Addins"
    New-Item -ItemType Directory -Force -Path $addinsRoot | Out-Null

    # Reuse Revit's own version subfolder spelling ("2025" or "Revit 2025") if present.
    $existing = Get-ChildItem $addinsRoot -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -like "*$RevitVersion*" } | Select-Object -First 1
    if ($existing) {
        $versionFolder = $existing.FullName
    } else {
        $versionFolder = Join-Path $addinsRoot $RevitVersion
        New-Item -ItemType Directory -Force -Path $versionFolder | Out-Null
    }

    Copy-Item $dll $versionFolder -Force
    if (Test-Path $coreDll) { Copy-Item $coreDll $versionFolder -Force }
    $assemblyPath = Join-Path $versionFolder "SafeSave.dll"

    $manifest = @"
<?xml version="1.0" encoding="utf-8" standalone="no"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>SafeSave</Name>
    <Assembly>$assemblyPath</Assembly>
    <ClientId>C4E7B219-5A6D-4F03-8B1C-2D3E4F5A6B7C</ClientId>
    <FullClassName>SafeSave.App</FullClassName>
    <Text>SafeSave</Text>
    <Description>Timed auto-save, recovery snapshots and safe sync for Revit.</Description>
    <VendorId>SafeSave</VendorId>
  </AddIn>
</RevitAddIns>
"@
    Set-Content -Path (Join-Path $versionFolder "SafeSave.addin") -Value $manifest -Encoding UTF8
    Write-Host "Deployed to: $versionFolder"
    Write-Host "Note: this per-user manifest shadows any all-users SafeSave install for your user (normal Revit behaviour)."
}

if ($LaunchRevit) {
    $revitExe = Join-Path $cfg.ApiDir "Revit.exe"
    if (Test-Path $revitExe) {
        Write-Host "`nLaunching Revit $RevitVersion ..."
        Start-Process $revitExe
    } else {
        Write-Warning "Revit.exe not found at $revitExe - launch Revit yourself."
    }
}

Write-Host @"

Done. Now test in Revit (full checklist in TESTING.md):
  1. Open Revit $RevitVersion and any project. Ribbon tab 'SafeSave' should appear;
     the status panel should dock on the right saying Protected (or Off).
  2. First-run prompt: 'Protect this project?' -> Start protecting (10 min).
  3. Set interval to 1 minute (Settings), make a change, wait: Revit locks,
     'Saving your project' flashes, then unlocks. Check the panel + Recent activity.
  4. Open the snapshot folder and confirm a *_autosave.rvt file was created:
     %LocalAppData%\SafeSave\Snapshots\<Project>\
  5. Ribbon Restore: pick the snapshot -> Open copy. Your original must not change.
  6. Logs if anything looks wrong: %LocalAppData%\SafeSave\Logs\
To re-test after a code change: close Revit, run this script again.
"@ -ForegroundColor Green
