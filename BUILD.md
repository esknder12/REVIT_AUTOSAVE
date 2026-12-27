# Building SafeSave

SafeSave is one C# codebase with a build target per Revit runtime:

| Revit | Project | Target framework | Revit API folder (default) |
|---|---|---|---|
| 2023, 2024 | `src/SafeSave/SafeSave.R2023.csproj` | .NET Framework 4.8 | `C:\Program Files\Autodesk\Revit 2023` |
| 2025 | `src/SafeSave/SafeSave.R2025.csproj` | .NET 8 (`net8.0-windows`) | `C:\Program Files\Autodesk\Revit 2025` |
| 2026 | `src/SafeSave/SafeSave.R2026.csproj` | .NET 8 (`net8.0-windows`) | `C:\Program Files\Autodesk\Revit 2026` |
| 2027 | `src/SafeSave/SafeSave.R2027.csproj` | .NET 10 (`net10.0-windows`) | `C:\Program Files\Autodesk\Revit 2027` |

All four projects set `AssemblyName=SafeSave`, compile the shared sources from
`src/SafeSave` (linked XAML, icons and `Strings.resx`), and reference
`src/SafeSave.Core` (netstandard2.0, no Revit/WPF dependencies).

## Prerequisites (Windows)

1. Visual Studio 2022 (or the standalone `dotnet` SDKs below).
2. **.NET Framework 4.8 targeting pack** (for the 2023/2024 build).
3. **.NET 8 SDK** (2025/2026 builds and unit tests).
4. **.NET 10 SDK** (2027 build only; skip if you don’t build 2027).
5. Each Revit version you build for (only its `RevitAPI.dll`/`RevitAPIUI.dll`
   are referenced; they are not copied to the output).
6. Inno Setup 6 — only to compile the installer (optional).

## Build everything

```powershell
powershell -ExecutionPolicy Bypass -File .\build-all.ps1 -RunTests
```

The script builds every Revit version whose API folder exists (skipping the
rest with a warning), stages `SafeSave.dll` + `SafeSave.Core.dll` into
`installer\stage\<year>\`, and compiles the installer when `ISCC.exe` is found.
Pass `-Revit2025ApiDir "D:\Path"` etc. when Revit is installed elsewhere, and
`-SkipInstaller` to build/stage only.

Or build one target by hand:

```powershell
dotnet build src\SafeSave\SafeSave.R2026.csproj -c Release `
  -p:RevitApiDir="C:\Program Files\Autodesk\Revit 2026"
dotnet test tests\SafeSave.Core.Tests\SafeSave.Core.Tests.csproj
```

Output per project: `bin\Release\SafeSave.dll` (+ `SafeSave.Core.dll`).
All builds are `Deterministic` via `Directory.Build.props`.

## Version notes that affect the code

- **Edit-mode API:** `Document.IsInEditMode()` / `GetActiveEditMode()` exist in
  Revit 2026 (and 2025.3). The 2026/2027 projects define `REVIT2026_API` and use
  them; 2023–2025.0 fall back to `ActiveView is ViewSketch` + `!IsModifiable`.
  **Sketch and group editing on the 2023 build need a manual test pass.**
- **2025/2026 on .NET 10:** Autodesk is moving some 2025/2026 updates to
  .NET 10. Test those Revit builds against the `SafeSave.R2027` project as well.
- **2027 dependency isolation:** the 2027 `.addin` manifest deliberately uses the
  default context (no `ManifestSettings`), so `SafeSave.Core.dll` loads from
  next to `SafeSave.dll` exactly as on older Revits, via the resolver in `App`.
- **2027 all-users folder:** `%ProgramFiles%\Autodesk\Revit\Addins\2027\`
  (installer handles it; see `installer/SafeSave.iss`).

## Building the installer EXE (GitHub Actions)

`.github/workflows/build-installer.yml` builds everything on a Windows runner
with **no Revit install needed**: reference-only Revit API assemblies come from
the `Nice3point.Revit.Api.*` NuGet packages (enabled per project with
`-p:UseStubRevitApi=true`). It runs the unit tests, builds 2023/2025/2026/2027,
compiles `SafeSave-Setup-1.0.0.exe` with Inno Setup, and uploads it as the
**SafeSave-Setup-EXE** workflow artifact (push a `v*` tag to also attach it to
a GitHub Release). The same stub mode works locally:
`dotnet build src\SafeSave\SafeSave.R2025.csproj -p:UseStubRevitApi=true`.

## Manual (per-user) deployment for development

Close Revit, copy the two DLLs to a stable folder, and put this manifest in
`%APPDATA%\Autodesk\Revit\Addins\<year>\SafeSave.addin` (or the all-users folder):

```xml
<?xml version="1.0" encoding="utf-8" standalone="no"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>SafeSave</Name>
    <Assembly>C:\Dev\SafeSave\bin\Release\SafeSave.dll</Assembly>
    <ClientId>C4E7B219-5A6D-4F03-8B1C-2D3E4F5A6B7C</ClientId>
    <FullClassName>SafeSave.App</FullClassName>
    <Text>SafeSave</Text>
    <Description>Timed auto-save, recovery snapshots and safe sync for Revit.</Description>
    <VendorId>SafeSave</VendorId>
  </AddIn>
</RevitAddIns>
```

## Installer

`installer/SafeSave.iss` (Inno Setup 6):

- Payload → `%ProgramData%\SafeSave\Addins\<year>\` (admin, all users).
- Manifests are written in Pascal code only for detected Revit versions,
  to the correct folder per version (2027 → `%ProgramFiles%`, earlier →
  `%ProgramData%`), honouring both `2026` and `Revit 2026` subfolder spellings.
- Silent: `SafeSave-Setup-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART`.
- Uninstall removes payloads + manifests; `%LocalAppData%\SafeSave`
  (settings/snapshots/logs) is preserved on purpose.

## Code signing (pre-release)

```powershell
signtool sign /fd SHA256 /a installer\stage\2026\SafeSave.dll
signtool sign /fd SHA256 /a installer\Output\SafeSave-Setup-1.0.0.exe
```

## Regenerating assets

```powershell
python tools\generate-icons.py            # ribbon PNGs (16/32) from the design system
powershell -File tools\Generate-Strings.ps1   # Strings.Designer.cs after editing Strings.resx
```
