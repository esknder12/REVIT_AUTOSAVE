<#
.SYNOPSIS
  Builds SafeSave for every installed Revit version, stages the payloads for
  the installer, and (when Inno Setup is found) compiles the setup.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\build-all.ps1
  powershell -ExecutionPolicy Bypass -File .\build-all.ps1 -Configuration Debug -SkipInstaller
  powershell -ExecutionPolicy Bypass -File .\build-all.ps1 -RunTests

.NOTES
  Close Revit before installing a rebuilt DLL (Windows locks loaded DLLs).
  Revit API folders can be overridden, e.g. -Revit2025ApiDir "D:\Revit2025".
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [switch]$SkipInstaller,
    [switch]$RunTests,
    [string]$Revit2023ApiDir,
    [string]$Revit2025ApiDir,
    [string]$Revit2026ApiDir,
    [string]$Revit2027ApiDir
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot

function Find-DotNet {
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    $fallback = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
    if (Test-Path $fallback) { return $fallback }
    throw "dotnet SDK not found. Install the .NET SDKs from BUILD.md (7/8/10 as needed) and retry."
}

$dotnet = Find-DotNet
Write-Host "Using dotnet: $dotnet"

if ($RunTests) {
    Write-Host "`n=== Unit tests (SafeSave.Core) ==="
    & $dotnet test (Join-Path $root "tests\SafeSave.Core.Tests\SafeSave.Core.Tests.csproj") -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed." }
}

# One row per payload. The net48 (2023) payload also serves Revit 2024.
$builds = @(
    @{ Year = "2023"; Project = "src\SafeSave\SafeSave.R2023.csproj"; ApiDir = $Revit2023ApiDir; DefaultApiDir = "C:\Program Files\Autodesk\Revit 2023" },
    @{ Year = "2025"; Project = "src\SafeSave\SafeSave.R2025.csproj"; ApiDir = $Revit2025ApiDir; DefaultApiDir = "C:\Program Files\Autodesk\Revit 2025" },
    @{ Year = "2026"; Project = "src\SafeSave\SafeSave.R2026.csproj"; ApiDir = $Revit2026ApiDir; DefaultApiDir = "C:\Program Files\Autodesk\Revit 2026" },
    @{ Year = "2027"; Project = "src\SafeSave\SafeSave.R2027.csproj"; ApiDir = $Revit2027ApiDir; DefaultApiDir = "C:\Program Files\Autodesk\Revit 2027" }
)

$stageRoot = Join-Path $root "installer\stage"
$builtAny = $false

foreach ($b in $builds) {
    $apiDir = if ($b.ApiDir) { $b.ApiDir } else { $b.DefaultApiDir }
    $apiDll = Join-Path $apiDir "RevitAPI.dll"
    if (-not (Test-Path $apiDll)) {
        Write-Warning "Skipping Revit $($b.Year): RevitAPI.dll not found at '$apiDll'. Install that Revit version (or pass -Revit$($b.Year)ApiDir) to build it."
        continue
    }

    Write-Host "`n=== Building Revit $($b.Year) ($($b.Project)) ==="
    $projectPath = Join-Path $root $b.Project
    & $dotnet build $projectPath -c $Configuration "-p:RevitApiDir=$apiDir" --nologo -v minimal
    if ($LASTEXITCODE -ne 0) { throw "Build failed for Revit $($b.Year)." }

    $projectDir = Split-Path $projectPath
    $projName = [IO.Path]::GetFileNameWithoutExtension($b.Project)
    $outDir = Join-Path $projectDir "bin\$projName\$Configuration"
    $dll = Join-Path $outDir "SafeSave.dll"
    $coreDll = Join-Path $outDir "SafeSave.Core.dll"
    if (-not (Test-Path $dll)) { throw "Expected output not found: $dll" }

    $stageDir = Join-Path $stageRoot $b.Year
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
    Copy-Item $dll $stageDir -Force
    if (Test-Path $coreDll) { Copy-Item $coreDll $stageDir -Force }
    Write-Host "Staged: $stageDir"
    $builtAny = $true
}

if (-not $builtAny) {
    throw "Nothing was built. Install at least one Revit version (2023-2027) or pass an ApiDir override."
}

if ($SkipInstaller) {
    Write-Host "`nSkipping installer (-SkipInstaller). Payload staged under installer\stage\."
    return
}

$iscc = Get-Command ISCC.exe -ErrorAction SilentlyContinue
if (-not $iscc) {
    $candidates = @(
        (Join-Path ${env:ProgramFiles(x86)} "Inno Setup 6\ISCC.exe"),
        (Join-Path $env:ProgramFiles "Inno Setup 6\ISCC.exe")
    )
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path $candidate)) { $iscc = Get-Item $candidate; break }
    }
}

$iss = Join-Path $root "installer\SafeSave.iss"
if ($iscc) {
    Write-Host "`n=== Compiling installer with $($iscc.Source) ==="
    & $iscc.Source $iss
    if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed." }
    Write-Host "Installer written to installer\Output\"
} else {
    Write-Warning "Inno Setup (ISCC.exe) not found. Install Inno Setup 6, then run: ISCC.exe `"$iss`""
}

Write-Host "`nDone. Close Revit, then run the installer (or stage\ payloads are ready for manual deployment)."
