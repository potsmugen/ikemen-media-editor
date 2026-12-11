# Settings, shortcuts and themes

**Settings > Preferences…** opens options on six tabs — General, Appearance, Background, Crosshair, Clsn, Shortcuts — with **OK** applying, **Cancel** reverting, and **Reset to Defaults** resetting the tab in view.
**Settings > Suggested Action Names** edits the names **Apply Suggested Names to All Actions** fills in, and **Settings > Open Settings File**, **Open Themes Folder** and **Open Logs Folder** open those locations (logs: see [Troubleshooting](Troubleshooting.md)).

Two General settings matter by name: **Backup versions (0-10):**, how many replaced versions a save keeps (see [Files and Tabs](Files-And-Tabs.md)), and **Debug mode**, which lifts the limits on sprite group and number and on axes for testing against an engine.

## Change a shortcut

**Help > Keyboard Shortcuts** lists every command, its scope and key, plus fixed navigation keys that cannot be changed; it is read-only, and its button opens the editable list in **Preferences > Shortcuts**.

- Double-click a row or right-click **Change Shortcut**, then press the keys; Escape cancels.
- A key already used in an overlapping scope, by a menu access key, or by built-in list navigation asks before it moves.
- **Remove Shortcut** unbinds a command; **Reset to Default** restores its key.
- Alt+F4 cannot be bound, and a command has one shortcut at a time.

Ctrl+O, Ctrl+S and Alt+Up/Alt+Down follow the sub-tab in front: Ctrl+O opens its file type, Ctrl+S saves the active project tab's file, and Alt+Up/Alt+Down step its list without moving focus, leaving canvas arrows free to nudge.
Tapping Alt alone does not jump to the menu bar.

## Make a theme

Themes are `.txt` files in `themes` beside the program.

1. Choose **Settings > Open Themes Folder**.
2. Copy a theme file under a new name; the name becomes its entry in **Preferences > Appearance**.
3. Edit the `#RRGGBB` colors; the file's opening comment lists what each key colors.
4. Restart the editor and choose the theme under **Preferences > Appearance**.

Every key is required: a file missing a key or with an unreadable color is skipped, and a skipped selected theme falls back to **Dark**.
The file's `Variant` key (`Dark` or `Light`) also colors the native window chrome.
**Dark** itself is rewritten whenever its contents differ, so edit a copy instead; other shipped themes refresh at startup, and your own files are never overwritten.

## Fix the settings file

Settings live in `data/settings.json`; open it from the **Settings** menu to see it or edit values with no Preferences control.
Unknown keys are ignored, and an invalid value falls back to its default with the reason logged to `logs/errors.log`.
A file that cannot be read at all is copied to `settings.json.bad` once per run (overwriting any previous copy) and the editor starts from defaults.
Renamed keys take their defaults across releases; there is no backward-compatibility promise.
