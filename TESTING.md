# Testing SafeSave

SafeSave is a Revit add-in: it can only run **inside Revit on Windows**.
This guide gets you from clone to a tested add-in in about five minutes.

## What you need

- Windows PC with **one Revit version** installed (2023–2027) — test the one you use daily.
- The matching **.NET SDK** (free, from <https://dotnet.microsoft.com/download>):
  - Revit 2025/2026 → **.NET 8 SDK** (this also runs the unit tests)
  - Revit 2027 → **.NET 10 SDK**
  - Revit 2023/2024 → .NET 8 or 10 SDK is enough to drive the build (the 4.8
    reference assemblies come from a NuGet package already referenced by the project)
- Close Revit before every build/deploy (Windows locks loaded DLLs).

## Fastest path (recommended)

Clone/pull this branch on your Windows machine, then:

```powershell
powershell -ExecutionPolicy Bypass -File .\test-plugin.ps1 -RevitVersion 2025 -LaunchRevit
```

Change `2025` to your Revit version. The script, in order:

1. **Runs the unit tests** (`SafeSave.Core` scheduling, settings merging,
   snapshot retention, cleanup planning, comment/state logic) — must pass.
2. **Builds** the project for your Revit version in Release.
3. **Deploys per-user** (no admin): copies `SafeSave.dll` + `SafeSave.Core.dll`
   and writes `SafeSave.addin` into `%APPDATA%\Autodesk\Revit\Addins\<your version>\`.
4. Optionally **launches Revit** (`-LaunchRevit`).

Then run the acceptance checklist below. To re-test after a code change, close
Revit and run the same command again.

Manual alternative: `build-all.ps1` builds every installed Revit version and
stages the installer payloads (`installer\stage\`); the Inno installer is in
`installer\Output\` after you compile `installer\SafeSave.iss` with Inno Setup 6.

## Acceptance checklist (from the product spec)

Set **Save interval = 1 minute** in Settings first, then work through these.
Expected results are the spec's own acceptance tests, plus where to look:

| # | Test | Steps | Expected |
|---|---|---|---|
| 1 | No changes → no save | Open a project, change nothing, wait 2 min | Panel stays "Protected / All changes saved", no lock, no new snapshot |
| 2 | Interval ends, idle | Make a small change, wait 1 min | Revit locks, "Saving your project" window, unlocks by itself; panel "Last save" updates; snapshot file appears in `%LocalAppData%\SafeSave\Snapshots\<Project>\` |
| 3 | Interval ends mid-edit | Start a floor/stair sketch, make the interval pass | Panel: "Waiting — Finish your command to save"; finish the sketch → save runs immediately |
| 4 | Two projects open | Open a second project, change both | Each saves on its own timer; panel follows the active project |
| 5 | Never-saved project | New project, change something, wait / click Save now | "Needs first save" + prompt to Save As; no error, no crash |
| 6 | Disk full (simulate) | Set *Minimum free disk space* huge in Settings → Advanced, make a change, wait | Skip with disk-space reason in panel/activity; original file intact |
| 7 | Central unreachable | On a workshared local copy: enable Team sync, break the server/VPN, let sync come due | Local save happens, panel "Sync failed — Saved locally, retrying at …", no blocking dialog |
| 8 | Save fails | Make the project file read-only (or folder read-only), let the interval pass, then Save now | Saving window closes, clear error dialog + panel "Save failed", Revit usable |
| 9 | Revit killed | After a successful auto-save, kill Revit (Task Manager → End task) | Reopen Revit → Restore → latest snapshot opens as a copy; original unchanged |
| 10 | Cleanup | Ribbon → Clean backups on a folder with `Name.0001.rvt` files → Scan | Only previewed backups listed, newest kept, Move to Recycle Bin works (check the Bin), central files untouched |

Also spot-check:

- **First-run**: delete `%LocalAppData%\SafeSave\projects\` and reopen a project → "Protect this project?" appears.
- **Restore honesty**: edit the original after a snapshot, restore the snapshot → you get the older state in a *copy*; the edited original is untouched.
- **Toggle**: ribbon **Auto-save** off for one project only; the other project keeps protecting.
- **Settings lock**: put a `company.settings.json` with `"Locked": true` in `%ProgramData%\SafeSave\`, reopen Settings → controls disabled with the locked note.

## Where to look when something's wrong

| Symptom | Check |
|---|---|
| No SafeSave tab in Revit | Run `tools\diagnose-install.ps1` and read its report. Manifest deployed? `%APPDATA%\Autodesk\Revit\Addins\<version>\SafeSave.addin` exists and its `<Assembly>` points at a real `SafeSave.dll` next to `SafeSave.Core.dll`. Revit fully closed/reopened since deploying? |
| Add-in loads but panel missing | Auto-save drop-down → **Status panel**; or enable "Show status panel at startup" in Settings |
| Nothing saves | Panel state + *Recent activity* tells you why (Waiting/Skipped/…). Log: `%LocalAppData%\SafeSave\Logs\safesave-yyyyMMdd.log` |
| Build errors | You need the SDK matching your Revit (see above) and Revit installed at the default path, or pass `-Revit2025ApiDir` etc. to `build-all.ps1` |
| Old version still loads | Close Revit *before* rebuilding (locked DLL), and check both per-user and all-users (`%ProgramData%` / `%ProgramFiles%` on 2027) Addins folders |

## Removing the test deployment

Delete `SafeSave.addin`, `SafeSave.dll` and `SafeSave.Core.dll` from
`%APPDATA%\Autodesk\Revit\Addins\<version>\`. Your settings/snapshots/logs in
`%LocalAppData%\SafeSave\` stay until you delete them yourself.

## What was already verified without Revit

GitHub Actions (Windows) compiles all four Revit targets and the installer on
every push: `SafeSave-Setup-1.0.1.exe` on the
[v1.0.1 release](https://github.com/esknder12/REVIT_AUTOSAVE/releases/tag/v1.0.1)
is that build. The unit tests (settings merging, scheduling, snapshot naming,
cleanup planning) also run in CI. Static checks in the development sandbox:
all C# files parse cleanly, all XAML/project XML is well-formed, all 172
resource strings match their usages exactly, all XAML bindings resolve to
view-model properties, and the required Revit API surface (`IsModifiable`,
`IsInEditMode`, `SynchronizeWithCentral`,
`MaximumBackups`, ExternalEvent, dockable pane…) is present. The unit tests in
`tests\SafeSave.Core.Tests` run on Windows via step 1 of `test-plugin.ps1`;
the in-Revit checklist above is the remaining manual pass.
