# Files and tabs

## Work in project tabs

The strip above the Sprites, Palettes, Animations and Sounds tabs holds one project tab per set of open files.
**File > New Tab** (Ctrl+T) adds one, **File > Close Tab** (Ctrl+W) closes the active one, and Ctrl+Tab and Ctrl+Shift+Tab step between them.

- A tab is labeled with the `name=` from its `.def`, else the file name, else `Untitled`; a repeat name gets ` (2)`.
- A leading `* ` means unsaved work.
- Right-click a tab for **Rename…**, **Close**, **Close Others**, **Close Tabs to the Right** and **Open Containing Folder**.
- Closing a tab or the window asks per tab: **Save**, **Discard** or **Cancel**; a failed save stops the close.
- Each tab keeps its own undo history, zoom and pan, and onion skin pins; copied pixels and boxes are shared across tabs.
- The Sprites, Palettes, Animations and Sounds tabs themselves are shared by all project tabs.

## Open a .def project

**File > Open .def…** (Ctrl+Shift+O) opens a definition file and the media it points to.
The editor reads the sprite line to tell what kind of `.def` it is: a character loads the files named in `[Files]`, a stage loads its sprite file and embedded `[Begin Action]` blocks, and common FX packages, screenpacks, lifebars and storyboards load the files their kind points to.

- For a character, the `.air` named by `anim=` is the animation source even when the `.def` also contains action blocks.
- For a common FX package, the `air=` file is the source when it is there.
- The status bar lists what loaded and names any file that was missing.
- A `.def` that matches no known kind, or cannot be read, gets a popup and leaves the tab untouched.

If the tab already has files open, the editor asks **Open in New Tab**, **Open in Current Tab** or **Cancel**.
Opening into the current tab first clears its previous files, so a missing reference cannot leave an unrelated file showing.

Saving writes actions back to the separate `.air` file when there is one, otherwise into the `.def` blocks, leaving the rest of that file as it was.

## Open loose files

Files from the **Sprites**, **Palettes**, **Animations** and **Sounds** menus load into the current project tab, and Ctrl+O opens the file type of the sub-tab in front.
Opening a second sprite, animation or sound file replaces the first, asking about unsaved changes first; palettes are added to the list instead.
Use a new tab to keep both sets.

## Save a session, and reopen recent files

A `.imesession` file from **File > Save Session…** records which files each tab had open, without edits, selections or zoom.
**File > Load Session…** reopens its tabs in order, asking **Replace** or **Append** when tabs already have files; missing files are skipped and listed afterwards.
Sessions are not reopened at startup.

**File > Open Recent** lists files and sessions opened from a path, each opening the way its own menu item would.
Delete on a highlighted entry removes it from the list (the file is untouched and the menu stays open); an entry whose file is gone is removed and reported.

## Drop files on the window

- On the window, a session, `.sff`, `.def`, `.air`, `.snd` or palette file opens, with the usual unsaved-work questions.
- On the Sprite List, PNG, PCX or GIF files are added as sprites after the row under the pointer; on the Sound List, `.wav` files are added the same way.
- On the Palette List, `.rgba`, `.act`, `.pal` and indexed PNG or PCX files are added as palettes at the end of the list.

Other types are refused by the lists; drop them on the window instead.

## Save files safely

Ctrl+S saves the active project tab's file, and **File > Save All** saves every project tab that has a file to write to.
On the Palettes tab, Ctrl+S saves a palette opened from a file back to that file; for a palette in the SFF it saves the SFF, unsaved sprite edits included.

If paint strokes, color changes or sound edits are not committed yet, every save and export first asks **Commit**, **Discard** or **Cancel**, and writes what your answer leaves.

Before a save replaces a file, the editor keeps previous versions beside it: `<file>.bak`, then `.bak.1`, `.bak.2` and so on.
How many are kept is **Backup versions (0-10):** under **Settings > Preferences…** > General (1 by default, 0 turns backups off); exports never make one, and a failed backup aborts the save.
Sprite, sound and animation saves write a temporary file and move it into place; palette saves write directly.

Save As (Ctrl+Shift+S) writes to a path you choose.
On the Palettes tab it saves a standalone palette when no sprite file is open, and otherwise opens **Export…** for the selected palette.

## Check loaded files

**File > Media Health Report** gives version and counts for a sprite file, actions, frames, encoding and line endings for an animation, and sounds with their formats for a sound file, followed by any problems found (or **No problems found.**).
Lines that name an item jump to it when clicked, the report stays open beside the editor, and **Copy Text** copies it all.
