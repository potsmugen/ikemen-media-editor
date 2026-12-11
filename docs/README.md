# Ikemen Media Editor user guide

A desktop editor for the media files used by Ikemen GO and M.U.G.E.N:

- **Sprites**: sprite files (`.sff`).
- **Palettes**: stored inside a sprite file, and external `.act` palettes.
- **Animations**: `.air` files, and `[Begin Action]` blocks written inside a `.def`.
- **Sounds**: sound files (`.snd`).

The editor also reads character, stage and other `.def` files to find the media they point to.
Apart from `[Begin Action]` blocks, it does not edit `.def` files, and it does not edit `.cns`, `.cmd` or other text files.

Installing, platform notes and building from source are in the [main readme](../README.md).
**Help > User Guide** opens this folder on the project's GitHub page.

> **About these pages.** They were written with AI assistance and checked against the editor's code, but they can still be wrong, out of date, or unclear.
> The pages are also still in placeholder shape: some editor tools are not covered yet (sprite transforms, onion skins, the reference image, and floating panels), and coverage will grow over time.
> If a page does not match what the editor does, or a step does not work, [report it](https://github.com/potsmugen/ikemen-media-editor/issues) so it can be fixed. Reports about the guide are as welcome as reports about the editor.

## First steps

| File type | Open | A first edit | Save |
| --- | --- | --- | --- |
| Sprites (`.sff`) | **Sprites > Open .sff…** | Select a sprite; drag it on the canvas, or use the arrow pad in **Sprite Tools**, to move its axis | **Sprites > Save** |
| Palettes (`.act`) | **Palettes > Import…** | Click a swatch, move the sliders, then press **Commit** | Ctrl+S for a palette with its own file; **Sprites > Save** for one stored in a sprite file |
| Animations (`.air` or `.def`) | **Animations > Open .air or .def…** | Pick an action, then click a cell in **Table** view to change it | **Animations > Save** |
| Sounds (`.snd`) | **Sounds > Open .snd…** | Select an entry, use **Play**, make an edit such as **Change Volume…**, then **Commit Changes** | **Sounds > Save** |

Ctrl+O opens the file type of the sub-tab in front (Sprites, Palettes, Animations or Sounds), and Ctrl+S saves the active project tab's file.
Ctrl+Shift+S is Save As; on the Palettes tab it saves a standalone palette, and otherwise opens **Export…** for the selected palette.
Each menu also has a New item for starting an empty file.

## Concepts

These pages cover what a tooltip cannot: how the file stores the data, and what follows from that.

- [Sprites and Groups](Sprites-And-Groups.md): group and number, links between sprites, and SFF versions.
- [Palettes and Links](Palette-Links.md): embedded and external palettes, linked palettes, and fixing palette problems.
- [Animations and Frames](Animations-And-Frames.md): actions, frame blocks, Clsn boxes and Auto Clsn.
- [Sounds and Entries](Sounds-Entries.md): sound entries by group and number, and pending edits.

## Workflows

- [Bulk Import and Export](Bulk-Import-Export.md): sprite sheets, and taking a whole file apart into ordinary files and back.

## Setup and help

- [Files and Tabs](Files-And-Tabs.md): project tabs, `.def` projects, sessions, and saving safely.
- [Settings, Shortcuts and Themes](Settings-Shortcuts-Themes.md)
- [Troubleshooting](Troubleshooting.md): files changed outside the editor, recovery, and the logs.

## Where the editor keeps its files

The editor is portable.
Its settings, recovery snapshots, logs and themes stay in the folder beside the program, so deleting that folder removes the editor and everything it wrote.
Its own data does not go to AppData.

`data` holds the settings file and the recovery snapshots, `logs` holds the three log files, and `themes` holds the theme files.
Items in the **Settings** menu open the settings file, the logs folder and the themes folder.
