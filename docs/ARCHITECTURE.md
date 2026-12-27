# SafeSave — Architecture & spec traceability

## Layout

```
SafeSave.sln
Directory.Build.props            versioning, deterministic builds
build-all.ps1                    build all targets, stage payloads, compile installer
src/
  SafeSave.Core/                 pure logic, netstandard2.0 (no Revit/WPF)
    Models/                      EffectiveSettings, layers, enums, GateResult
    Services/                    SettingsMerger, DueCalculator, StatusStateCalculator,
                                 SnapshotNaming + RetentionPlanner, BackupMatcher +
                                 CleanupPlanner, CommentTemplate, PathComparison
  SafeSave/                      the add-in itself (shared by all Revit projects)
    App.cs                       IExternalApplication: ribbon, pane, events, assembly resolve
    Engine/                      ServiceContext, DocumentTracker, SchedulerService,
                                 SaveEventHandler, SafetyGate, ModelClassifier,
                                 SnapshotService, CleanupService, RecycleBinService,
                                 SettingsStore, Logger, DiskSpace
    Commands/                    the five ribbon commands + status-panel toggle
    Licensing/LicenseGate.cs     THE single licensing hook (office release: always on)
    Resources/                   Strings.resx (+ generated designer), Icons 16/32
    UI/                          DesignSystem.xaml, all six screens, view models
  SafeSave/SafeSave.R2023.csproj net48  (Revit 2023 + 2024)
  SafeSave/SafeSave.R2025.csproj net8   (Revit 2025)
  SafeSave/SafeSave.R2026.csproj net8   (Revit 2026, REVIT2026_API)
  SafeSave/SafeSave.R2027.csproj net10  (Revit 2027)
  (four projects co-located in src/SafeSave/, one per Revit API target;
   per-project obj/bin subfolders keep their outputs separate)
tests/SafeSave.Core.Tests/       xUnit tests for SafeSave.Core
installer/                       Inno Setup script + company settings sample
tools/                           icon generator, string designer generator
```

## Component map (spec → code)

| Spec component | Implementation |
|---|---|
| App (IExternalApplication) | `SafeSave.App` |
| DocumentTracker | `Engine.DocumentTracker` (+ `DocumentState`) |
| Scheduler | `Engine.SchedulerService` + `Core.DueCalculator` |
| SaveHandler (IExternalEventHandler) | `Engine.SaveEventHandler` |
| SafetyGate | `Engine.SafetyGate` + `Core.GateResult` |
| SnapshotService | `Engine.SnapshotService` + `Core.RetentionPlanner` |
| SettingsStore | `Engine.SettingsStore` + `Core.SettingsMerger` |
| Logger | `Engine.Logger` (daily rolling file) |

## Threading model (the important rule)

- A **background timer** (1s) only reads locked schedule snapshots from the
  tracker and, when a document is due, enqueues a `SaveRequest` and raises the
  `ExternalEvent`. It never touches the Revit API.
- `SaveEventHandler.Execute` runs **every** Revit API save/sync on the UI thread.
- The locking *Saving* window is shown **modeless** and painted once before the
  synchronous `Document.Save()` — a modal dialog would deadlock against itself.
  Its `Closing` is cancelled until the handler calls `Finish()` in `finally`.
- Snapshot copies, cleanup scans and Recycle Bin moves run on background tasks.
- All Revit event handlers and the ExternalEvent handler catch everything.

## Save flow

```
DocumentChanged ─► tracker.MarkChanged (timer starts at first change)
Scheduler tick ─► DueCalculator ─due─► enqueue + ExternalEvent.Raise()
Handler: resolve doc ─► re-classify + refresh settings ─► SafetyGate
  Skip     ─► activity + panel reason, retry gate in 5 min, warn-once dialogs
  Postpone ─► Waiting state ("Finish your command to save"), retry in IdleWaitSeconds
  Allow    ─► Saving window ─► Save()/SaveCloudModel() ─► [Sync] ─► close window
             ─► background snapshot (copy + size verify + prune) ─► activity
Manual save/sync (DocumentSaved/Synchronized events) reset the tracker identically.
```

SafetyGate order: family/linked/never-saved/detached/central-direct/read-only
skips → disk-space skip → already-saving & printing/exporting postpones →
edit-mode (`IsInEditMode()` on 2026+, sketch-view heuristic before) →
`!IsModifiable` transaction postpone.

Model classification (`ModelClassifier`) uses `IsFamilyDocument`, `IsLinked`,
`IsModelInCloud`, `IsDetached`, `IsWorkshared`, `PathName`,
`GetWorksharingCentralModelPath()` and `BasicFileInfo.IsCentral` — so a central
file opened directly is refused even through a mapped drive letter.

Sync specifics: fail-fast `ICentralLockedCallback` (never block Revit waiting
for central), comment from template, relinquish mapping
Keep=`RelinquishOptions(false)`, ElementsOnly=`(true)`+`UserWorksets=false`,
All=`(true)`, deterministic per-machine jitter, retry in `SyncRetryMinutes`
with the local save kept.

## Settings layering

`company.settings.json` (ProgramData, optionally `Locked`) → `settings.user.json`
(LocalAppData) → per-project file (LocalAppData\projects\<sha256>.json, holds
the on/off toggle decided at first run). `SettingsMerger` implements the exact
precedence, defaults and clamps from the spec; the interval from first-run
becomes the user default rather than a permanent per-project override.

## Spec traceability (abridged)

| Spec item | Pri | Where |
|---|---|---|
| Interval 1–60 (default 10), timer at first change, no-change = no save | P1 | `DueCalculator`, `DocumentTracker.MarkChanged` |
| Locking save window, no Snooze/Skip/Cancel, self-closing | P1 | `SavingWindow`, `SaveEventHandler` |
| Postpone mid-command/edit mode; skip reasons (never-saved, read-only, detached, linked, disk) | P1 | `SafetyGate` |
| Snapshots: LocalAppData, timestamped, verify, last 10 / 10 GB, restore-opens-copy | P1 | `SnapshotService`, `RestoreWindow` |
| Model-type matrix (local / central-local / Revit Server / central-direct / cloud) | P1/P2 | `ModelClassifier`, `SaveEventHandler.DoSync/DoSave` |
| Sync off-by-default 30 min, template, relinquish, jitter, retry-without-dialog | P1 | `SettingsWindow` Team sync tab, `DoSync` |
| Numbered-backup count via one-off Save As after asking | P2 | `DoApplyBackupCount` (skipped for central/cloud with explanation) |
| Cleanup: preview, keep newest, Recycle Bin, network warning, centrals untouched | P2 | `CleanupService`, `CleanupWindow`, `RecycleBinService` |
| Ribbon 5 buttons; status panel; saving window; first-run; restore; cleanup | P1/P2/P5 | `App.CreateRibbon`, `UI/Views/*` |
| Six status states icon+text; countdown hideable; Esc/keyboard rules | UI | `StatusViewModel`, XAML focus styles |
| Background timer never calls API; ExternalEvent only; remove-on-close; catch-all | — | `SchedulerService`, `SaveEventHandler`, `DocumentTracker.Unregister`, `App.Safe` |
| Offline, no telemetry; silent install/uninstall; signing hooks | — | `installer/SafeSave.iss`, `BUILD.md` |
| Strings in resources; company data in settings; single licence point; no risky libs | — | `Strings.resx`, `SettingsStore`, `Licensing/LicenseGate` |
| Family auto-save, second-drive snapshots, team failure report, extra languages | P3 | Not in this release (family/linked docs are safely skipped with a reason) |

## Known limitations / pilot test list

- **Revit 2023 edit modes:** no `IsInEditMode()` API — sketch editing is detected
  via `ViewSketch`; in-place/group editing relies on `!IsModifiable`. Test both.
- **Workshared backup count** is intentionally not auto-applied on local copies;
  the central must be resaved by a BIM manager (documented in UI).
- **Cleanup backup folders** (`Name_backup`) are only offered when the sibling
  model exists and is provably not central; otherwise they are left alone.
- **Cloud models:** save/sync use the cloud paths; snapshots are skipped (no
  local file) and version history is relied upon, per spec.
- **2027 isolation:** manifest uses the default context for compatibility;
  revisit when adopting Revit 2027 `ManifestSettings`.
