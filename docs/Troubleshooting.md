# Troubleshooting

## A file changed outside the editor

- **Palettes with their own file** reload when the file changes on disk — checked when the window gets focus, when you switch project tab, and after an export — silently when clean, asking once when edits are unsaved; a deleted palette file is ignored.
- **Animations** reload the same way when their `.air` changes, or when a `.def`'s actions change (edits elsewhere in a `.def` are kept and need no reload). If you decline, Save asks before overwriting the changed file, under the title **File Changed Outside Media**.
- **Sprite and sound files** are saved without comparing to disk, so Save replaces another program's meantime changes; the `.bak` versions in [Files and Tabs](Files-And-Tabs.md) keep what was replaced.

Work recovered from a snapshot whose source changed since gets the same **File Changed Outside Media** question at save.

## Undo a save, and close safely

To undo a save, close the file, rename its `.bak` over the current file, and reopen it; how many versions are kept is in [Files and Tabs](Files-And-Tabs.md).
If it still will not open, `logs/errors.log` says why.

A tab with unsaved work shows a leading `* `, and closing it, closing the window, or replacing its file asks **Save**, **Discard** or **Cancel** per tab — a failed save stops the close.
**File > Save All** is the quickest check that nothing is waiting.

## Recover unsaved work after a crash

The editor snapshots unsaved work to `data/recovery` every 5 minutes by default (status: **Making safety backup…**), so a crash or power loss keeps it.

- After an unclean exit the next start shows **Recover Unsaved Work**: **Recover** rebuilds the tabs marked unsaved, **Discard** deletes the snapshots.
- Entries marked `(source changed or missing; recovers separately)` become separate files under `data/recovery/recovered/` and ask for a path when saved.
- Discarding a tab's work drops only that tab's snapshots; a failed snapshot write pops up its reason once per session.
- The interval is `RecoveryIntervalMinutes` (1–1440) in the settings file; there is no Preferences control.
- Recovery at startup takes precedence over a file given on the command line, as the status bar notes.

## Large files

A sprite or sound file is read whole before the window shows it, so very large files take time and memory to open (the status bar shows the elapsed wait), while lists build only on-screen rows and stay responsive with tens of thousands of sprites.

Saving rewrites the whole file.
Unedited sprites keep their stored format unless it differs from the destination version's, which the save first asks to re-encode; a plain Save on an unedited file does nothing, but Save As can still ask.

## Attach the logs to a report

**Settings > Open Logs Folder** opens `logs`: `crash.log` (unhandled exceptions), `errors.log` (caught exceptions, skipped or refused items), and `trace.log` (the running account that makes a report reproducible).
Each is capped at 256 KB by default (`LogMaxKilobytes` under `Files`, 16–10240), keeping the newer half past the cap.

Attach all three, the build from **Help > About**, and the steps to reproduce — plus the file's version from the Media Health Report and the sprite, action or sound involved, when you can share it.
Bulk operations that skip items popup-list the first 10, then `…and N more (see errors.log).`, with the count kept in the status bar.
