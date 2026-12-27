# SafeSave — User Guide

SafeSave limits how much work you can lose: it saves on a schedule, keeps
recovery snapshots, and always shows whether you are protected.

## The ribbon tab

**SafeSave** holds five buttons:

- **Auto-save** — turns protection on/off *for this project*. Its drop-down also
  shows/hides the status panel.
- **Save now** — saves immediately and resets the timer.
- **Restore** — opens the snapshot list for this project.
- **Clean backups** — preview and recycle old Revit backup files.
- **Settings** — intervals, snapshots, sync and advanced options.

## Status panel

Docked on the right (show it any time from the Auto-save drop-down).
At a glance you see the project, its type (Local / Central model (local copy) /
Cloud …), and one large state:

| State | Icon | Meaning |
|---|---|---|
| Protected | ✓ green shield check | All changes saved, or counting down to the next save. |
| Waiting to save | … amber clock | Finish your command/edit mode; the save runs right after. |
| Saving… / Syncing… | ↻ blue spinner | Revit is locked for a moment. |
| Needs first save | ! amber alert | Use **Save As** once; protection starts after that. |
| Sync failed | ! red alert | Server unavailable. You are saved locally; sync retries at the shown time. |
| Save failed | ✕ red | See *Recent activity* (and the log) for the reason. |
| Off | ○ grey | Auto-save is off for this project. |

Below the state: last save, last snapshot, and (central models only) last sync
and next sync. **Recent activity** lists every save, snapshot, skip and failure —
nothing happens silently.

## How saving works

1. You change the model → the countdown starts from that first change.
2. At the interval, Revit locks behind *“Saving your project”*, saves, and unlocks.
   An unchanged model is never saved.
3. Mid-command or in sketch/group/in-place editing? You get *“Finish your command
   to save”* and the save happens immediately when you finish.
4. Saving manually (Ctrl+S) or with **Save now** resets the timer.

SafeSave will not auto-save: a project that was never saved, a read-only file, a
detached-and-unsaved model, a linked file, a family document, or the **central
model opened directly** (work on a local copy instead). Low free disk space also
skips the save — the panel tells you why.

## Snapshots and Restore

After each successful save, SafeSave copies the file to
`%LocalAppData%\SafeSave\Snapshots\<Project>\` as
`<Project>_yyyyMMdd_HHmmss_autosave.rvt` and keeps the last 10 (10 GB max) per
project. A snapshot captures the **last saved** state only — not unsaved changes.

**Restore** lists date, size and type (Auto-save / Manual save / Sync).
*Open copy* opens a copy from a temp folder: **your original file is never
changed.** *Show in folder* reveals the snapshot in Explorer.

## Team sync (central models)

Off until you enable it in *Settings → Team sync*. Then SafeSave saves your local
copy on the save interval and synchronizes on its own interval (default 30 min),
with your comment template (`{user}`, `{time}`, `{date}`, `{project}`) and your
relinquish choice (keep everything is the default). A few seconds of random delay
stops every PC syncing at once. If the server is busy, you stay saved locally and
the sync retries — no blocking dialog.

## Clean backups

Pick a folder (subfolders optional) → **Scan**. Only Revit numbered backups
(`Name.0001.rvt`) are listed; the newest backup of each file is always kept and
central models/backup folders are never touched. Tick what to remove → **Move to
Recycle Bin** (Cancel has the focus). On a network share there is no Recycle Bin,
so SafeSave warns and asks again before deleting permanently.

## Settings

- **General** — on/off, save interval (1–60 min slider), wait-after-command
  seconds, countdown visibility, panel at startup, first-run prompt.
- **Snapshots** — on/off, folder, keep-count, size limit, space used.
- **Team sync** — enable, interval, comment, relinquish, jitter, retry.
- **Advanced** — minimum free disk, log folder, Revit numbered-backup count,
  export/import settings.

Changing the numbered-backup count asks once and applies it with a one-off
Save As (Revit only exposes the count there), snapshot first. For workshared
models the count lives on the central model — ask your BIM manager.

## Troubleshooting

- **“Needs first save” forever?** Save As once (SafeSave prompts you from Save now).
- **Saved locally, sync failed?** Check the server/VPN; the panel shows the retry time.
- **Where are the logs?** `%LocalAppData%\SafeSave\Logs\safesave-yyyyMMdd.log`.
- **Recover after a crash:** reopen Revit, then **Restore** the latest snapshot.
- **Company settings locked?** Your BIM manager deployed locked values; the
  Settings dialog says so and disables those controls.
