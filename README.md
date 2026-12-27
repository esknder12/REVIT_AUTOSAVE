# SafeSave for Revit

Timed auto-save, recovery snapshots and safe sync for Autodesk Revit — so a crash
costs you at most one save interval of work.

SafeSave saves (or synchronizes) on a schedule, keeps separate timestamped
recovery snapshots you can reopen without ever touching the original file, and
shows at a glance whether the open project is protected. It is written from
scratch in C#/WPF against the Revit API, with no third-party runtime dependencies.

> Working release name: **SafeSave**. Built for Revit **2023, 2024, 2025, 2026 and 2027**.

**⬇ Download the installer:** [SafeSave-Setup-1.0.14.exe](https://github.com/esknder12/REVIT_AUTOSAVE/releases/tag/v1.0.14)
Run it on the PC with Revit installed — it detects your Revit version(s) and installs the matching payload. Then restart Revit: the **SafeSave** tab appears in the ribbon.

## What it does

| Area | Behaviour |
|---|---|
| Scheduled save | Every 1–60 minutes (default 10). The timer starts at your **first change** after the last save; an unchanged model is never saved. Manual save/sync resets the timer. |
| Locking save | When the interval ends Revit locks briefly behind a “Saving your project” window (no buttons, no Snooze/Skip/Cancel) and unlocks itself. |
| Never breaks work | If a command, transaction, edit mode or dialog is active, the save waits (“Finish your command to save”) and runs as soon as you finish. |
| Visible skips | Never-saved, read-only, detached, linked, central-opened-directly and low-disk cases are skipped with the reason shown in the status panel and activity list. |
| Recovery snapshots | After each successful save a verified copy is saved beside the project file (same folder, no subfolder) named `<Project>.0001.rvt`, `<Project>.0002.rvt`, `<Project>.0003.rvt`, .... Retention: last 10 per project, 10 GB total. **Restore opens a copy — the original is never overwritten.** |
| Team sync | Optional, off by default, separate 30-minute interval, comment template (`SafeSave {user} {time}`), your choice of what to relinquish, a small random delay so PCs don’t sync together, and silent local-save + retry when the server is busy. |
| Backup cleanup | Scans a folder for Revit numbered backups (`Name.0001.rvt/.rfa`), previews them, always keeps the newest, and moves the rest to the Recycle Bin. Central models are never touched. |
| On/off per project | The ribbon **Auto-save** button toggles protection for the current project only. |

## Screens (per the UI/UX specification)

Design system: primary `#1D5FD1`, background `#F5F6F8`, Segoe UI 13px,
flat 1px borders, 30px controls, status always as **icon + text**.

- **Status panel** (320px dockable, right) — project, model type, large state
  block (*Protected / Waiting / Saving / Needs first save / Sync failed / Off*),
  last save/snapshot/sync, **Save now** / **Restore** / **Sync now** (central only),
  and *Recent activity*.
- **Settings** (640×520) — *General, Snapshots, Team sync, Advanced* tabs.
- **Saving window** (380×180) — project name + indeterminate progress, no buttons.
- **First-run setup** (480×360) — “Protect this project?” when a project is first opened.
- **Restore snapshots** (720×480) — Date / Size / Type table, *Show in folder*, *Open copy*.
- **Clean backups** (720×520) — folder scan, checkbox preview, totals footer, danger-coloured
  *Move to Recycle Bin*, **Cancel focused**.

## Install

Close Revit, then run `SafeSave-Setup-1.0.0.exe`. It detects each installed
Revit (2023–2027) and registers only those. Silent deployment:

```bat
SafeSave-Setup-1.0.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```

> Revit 2027 note: Autodesk moved the all-users add-in folder to
> `%ProgramFiles%\Autodesk\Revit\Addins\2027\`. The installer handles both
> locations per version (older Revits: `%ProgramData%\Autodesk\Revit\Addins\<year>\`).

Uninstall removes the add-in and manifests. Your settings, snapshots and logs in
`%LocalAppData%\SafeSave\` are deliberately kept.

## Company defaults (BIM managers)

Deploy `%ProgramData%\SafeSave\company.settings.json` (see
`installer/company.settings.sample.json`). Set `"Locked": true` to make company
values win over user/project settings in the Settings dialog.

Layer order: **company → user → project** (a locked company file wins over both).

## Build

See [BUILD.md](BUILD.md). Quick version on Windows with Visual Studio 2022:

```powershell
powershell -ExecutionPolicy Bypass -File .\build-all.ps1 -RunTests
```

One codebase (`src/SafeSave`) with a thin project per Revit runtime:
2023/2024 → .NET Framework 4.8, 2025/2026 → .NET 8, 2027 → .NET 10.
Pure logic lives in `src/SafeSave.Core` (netstandard2.0) and is unit-tested in
`tests/SafeSave.Core.Tests`.

## Privacy & sale-readiness

- Works fully offline. **No telemetry, no model data leaves the machine.**
- All interface text is in `src/SafeSave/Resources/Strings.resx` for translation.
- Company name/logo/server paths belong in settings files, never in code.
- Licensing has a single hook: `src/SafeSave/Licensing/LicenseGate.cs`.
- Only framework APIs are used (no third-party libraries to license).

## Documentation

- [Testing](TESTING.md) — one-script build + deploy + acceptance checklist.
- [User guide](docs/USER-GUIDE.md) — screens, states, settings, troubleshooting.
- [Architecture](docs/ARCHITECTURE.md) — components, threading model, save flow,
  spec traceability and known limitations.
- [Build guide](BUILD.md) — SDKs, per-version builds, installer, signing.
