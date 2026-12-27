<#
.SYNOPSIS
  SafeSave install diagnostic - READ-ONLY checks, changes nothing.
  Run in PowerShell, then copy ALL output and send it back.

  powershell -ExecutionPolicy Bypass -File tools\diagnose-install.ps1
#>
$ErrorActionPreference = "SilentlyContinue"

Write-Host "================ SafeSave diagnosis ================" -ForegroundColor Cyan
Write-Host "Date: $(Get-Date)"

Write-Host "`n--- 1. Is Revit running right now? ---" -ForegroundColor Yellow
$revit = Get-Process -Name Revit -ErrorAction SilentlyContinue
if ($revit) {
    Write-Host "YES - Revit is OPEN (started $($revit.StartTime))."
    Write-Host "    Add-ins load ONLY when Revit starts. If you installed SafeSave"
    Write-Host "    while Revit was open, you MUST fully close and reopen Revit."
} else {
    Write-Host "No - Revit is not running."
}

Write-Host "`n--- 2. Revit installations found ---" -ForegroundColor Yellow
$pf = Join-Path $env:ProgramFiles "Autodesk"
$foundYears = @()
foreach ($dir in Get-ChildItem $pf -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -like "Revit*" }) {
    $exe = Join-Path $dir.FullName "Revit.exe"
    Write-Host "  $($dir.Name)  Revit.exe exists: $(Test-Path $exe)"
    if ($dir.Name -match "(\d{4})") { $foundYears += $Matches[1] }
}
if (-not $foundYears) { Write-Host "  (none found under $pf - custom install location?)" }

Write-Host "`n--- 3. SafeSave payloads (ProgramData) ---" -ForegroundColor Yellow
foreach ($y in @("2023", "2025", "2026", "2027")) {
    $dll = Join-Path $env:ProgramData "SafeSave\Addins\$y\SafeSave.dll"
    $core = Join-Path $env:ProgramData "SafeSave\Addins\$y\SafeSave.Core.dll"
    Write-Host "  $y  SafeSave.dll: $(Test-Path $dll)   SafeSave.Core.dll: $(Test-Path $core)"
}

Write-Host "`n--- 4. Add-in manifests (what Revit reads at startup) ---" -ForegroundColor Yellow
$roots = @(
    (Join-Path $env:ProgramData "Autodesk\Revit\Addins"),
    (Join-Path $env:APPDATA "Autodesk\Revit\Addins")
)
foreach ($root in $roots) {
    Write-Host "  Root: $root  (exists: $(Test-Path $root))"
    foreach ($y in @("2023", "2024", "2025", "2026", "2027")) {
        foreach ($sub in @($y, "Revit $y")) {
            $m = Join-Path $root "$sub\SafeSave.addin"
            if (Test-Path $m) {
                Write-Host "  FOUND manifest: $m"
                (Get-Content $m) | ForEach-Object { Write-Host "      $_" }
            }
        }
    }
}

Write-Host "`n--- 5. SafeSave logs ---" -ForegroundColor Yellow
$logDir = Join-Path $env:LocalAppData "SafeSave\Logs"
if (Test-Path $logDir) {
    Get-ChildItem $logDir | Sort-Object LastWriteTime -Descending | Select-Object -First 3 | ForEach-Object {
        Write-Host "  $($_.Name)  ($($_.LastWriteTime))"
    }
    $startupErr = Join-Path $logDir "startup-errors.txt"
    if (Test-Path $startupErr) {
        Write-Host "  --- startup-errors.txt (last 15 lines) ---"
        Get-Content $startupErr -Tail 15 | ForEach-Object { Write-Host "    $_" }
    }
    $latest = Get-ChildItem $logDir -Filter "*.log" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($latest) {
        Write-Host "  --- $($latest.Name) (last 15 lines) ---"
        Get-Content $latest.FullName -Tail 15 | ForEach-Object { Write-Host "    $_" }
    }
} else {
    Write-Host "  No SafeSave log folder yet - the add-in has probably never loaded."
}

Write-Host "`n--- 6. .NET runtimes ---" -ForegroundColor Yellow
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if ($dotnet) {
    & $dotnet.Source --list-runtimes 2>$null | Where-Object { $_ -match "WindowsDesktop" -or $_ -match "NETCore.App" } | ForEach-Object { Write-Host "  $_" }
} else {
    Write-Host "  dotnet CLI not on PATH (normal if only Revit's bundled runtime exists)."
    foreach ($shared in @("Microsoft.NETCore.App", "Microsoft.WindowsDesktop.App")) {
        $p = Join-Path $env:ProgramFiles "dotnet\shared\$shared"
        if (Test-Path $p) {
            Write-Host "  $shared : $((Get-ChildItem $p -Directory).Name -join ', ')"
        }
    }
}

Write-Host "`n--- 7. Revit journal (last add-in errors) ---" -ForegroundColor Yellow
$journalDir = Join-Path $env:LOCALAPPDATA "Autodesk\Revit"
$journal = Get-ChildItem $journalDir -Recurse -Filter "journal*.txt" -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($journal) {
    Write-Host "  $($journal.FullName)"
    Select-String -Path $journal.FullName -Pattern "SafeSave|AddIn.*fail|failed.*load" -ErrorAction SilentlyContinue |
        Select-Object -Last 10 | ForEach-Object { Write-Host "    $($_.Line.Trim())" }
} else {
    Write-Host "  No journal file found."
}

Write-Host "`n================ end of diagnosis ================" -ForegroundColor Cyan
Write-Host "Copy everything above and send it back."
