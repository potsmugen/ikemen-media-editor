# Sounds and entries

## Address a sound by group and number

Each entry is addressed by group and number, exactly as sprites are, and contains a whole WAV file with its own sample rate, bit depth and channels.
The Sound List shows `#`, **Group**, **Number**, **Duration** and **Rate** in kHz; an unreadable row says `unreadable` instead of a duration.

Entries in one file may mix formats (8/16-bit, mono/stereo, 22050/44100 Hz) — nothing forces them to match, and editing one entry rewrites only that entry.
Two entries sharing a group and number are allowed by the format, but the engines play the first and ignore the rest; the Media Health Report lists the file's formats (most common first) and points out such duplicates.

## Commit sound edits when ready

Edits apply at once — **Play** and **Loop** already hear the result — but are not in the file until committed.

- **Commit Changes** records the pending edits as one undo step; **Reset** drops them.
- Switching sound, closing the tab or the file asks **Commit**, **Discard** or **Cancel** while edits are pending.

The edits, grouped by what they change:

- Level: **Change Volume…**, **Maximize Volume**, **Fade In…**, **Fade Out…** (volume and echo warn before clipping).
- Pitch and duration: **Change Pitch…** (pitch only), **Change Tempo…** (duration only), **Change Speed…** (both).
- Format: **Resample…**, **Change Bit Depth…**; raising either asks first, since the file only gets larger.
- Samples: **Trim Silence**, **Trim to Selection**, **Insert Silence…**, **Reverse**, **Echo…**, **Convert to Mono**, and **Increase Loudness…**, which raises quiet parts while keeping each sound's peak.

## Select a range on the waveform

Dragging selects a range, shown in the panel header as start, end and length in milliseconds and in samples.
Range-capable edits work on it (previews always play the whole sound), most crossfading at their edges except the fades.
A format change, trim or insert, undo/redo, Reset, or switching sounds clears the range.
**Trim to Selection** is available only while a range is selected.

## Edit several sounds at once

With several entries selected, every edit, **Export…** and **Duplicate** act on all of them: the editor asks once and records one undo step.
**Play**, **Loop**, **Stop**, **Trim to Selection** and **Replace…** then stay unavailable, since they act on one sound.
**Sounds > Downsample All…** lowers every sound above a chosen rate in one go.

## Add, replace and repair

- **Import…** adds WAV files after the selected sound using its group and first free numbers after it, in file-name order, as one undo step.
- **Replace…** swaps one entry's sound and keeps its group and number.
- **Duplicate** copies the selected sounds into the first free numbers and leaves the copies selected.
- **Sounds > Import from Project…** copies sounds from another open tab. Pick the tab, check the sounds (the filter works as in the list, and the header box checks or clears the shown rows), and they land after the selected sound as one undo step. If some numbers are already used, the editor asks once: **Skip**, **Keep Both** (the imported sound takes the next free number in its group) or **Overwrite** (it takes the existing sound's place). The menu item is unavailable until another tab has sounds.

When an entry's data is missing or broken, a warnings line explains why (the engines would skip such a sound) and **Play**, **Loop**, **Trim to Selection** and the edit buttons are disabled, while **Replace…** and **Delete** stay available.
Playback stops when another sound file opens, a new one starts, or the tab or all files close, so a loop never plays on with nothing selected.
