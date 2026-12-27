# Sprites and groups

## Address a sprite by group and number

A sprite is one image in a sprite file, addressed by `group,number` such as `0,0` or `5000,1`.
Animations ask for a sprite by that pair, so the pair, not the row you see, is its identity: **Group** usually collects one thing (a walk cycle, an attack), **Number** orders inside it, and group 9000 holds portraits by convention.
Besides its pixels, a sprite stores an axis (X and Y), its palette reference, and sometimes a link.

## Read the Sprite List

- **#** is position in the file from 1; it changes when sprites are sorted or dragged, unlike group and number.
- **X** and **Y** are the axis an animation lines the sprite up with; moving it moves the sprite in every animation that uses it, without moving a pixel.
- **Palette** shows where colors come from: a key like `1,1` in SFF v2, `S1`… or `Previous` in SFF v1, `F1` for an external palette and `T1` for a temporary one, each numbered in list order, and `24-bit` or `32-bit` for a true-color sprite that uses no palette.
- **Link** shows the `#` a sprite borrows its pixels from, or is blank; `⚠ error` means the pixel data could not be decoded.

Group and Number can be typed in their cells; the Palette and Link cells open dialogs (see [Palettes and Links](Palette-Links.md)).

The filter box matches by group and number: `500` shows groups starting with 500, `5000,1` adds number starting with 1.
Filtering hides rows without changing `#`.

## Sort and reorder

**Sprites > Sort Ascending** orders by group then number, with group 9000 first so portraits sit at the start of the file as the select screen expects; turn that off with `SortPortraitsFirst` under `Sprites` in the settings file.
**Sort Selected Ascending** sorts only the selection among its positions, and dragging rows reorders with group and number staying put.

In SFF v1 a reorder can move a sprite away from the palette it borrows.
The editor refuses such an edit and lists the sprites involved rather than saving a file with different colors.

## Link sprites that share a picture

A link makes two sprites share one bitmap, while each keeps its own group, number and axis — and in SFF v2 its own palette; in SFF v1 a linked sprite uses the target's palette.

- A link always points to an earlier sprite: engines read links by position while loading, so a later target is not there yet (Ikemen GO draws such a sprite blank), and the editor accepts only earlier targets.
- Files from other tools can contain links to later sprites; the editor reports them on open, lists them in the Media Health Report, and turns them around on save after asking.
- Editing a linked sprite's pixels is refused; unlink it first.
- Editing the target's pixels changes the image everywhere, and moving the target's axis moves its borrowers' axes too.

**Sprites > Link All Duplicate Sprites** links sprites with identical dimensions and pixel bytes to the first match (in SFF v1 their palettes must match too), after a confirm naming both counts, as one undo step.
**Sprites > Unlink All Sprites** gives every linked sprite its own copy of the bitmap, as one undo step.

To link one sprite, double-click its **Link** cell: **Sprite Linking** offers **Link**, **Unlink** and **Cancel**, and **Link** opens **Sprite Target** with a **Group,Image** box, **Choose Target** and **Pick from List**.

Near-identical sprites are not linked; **Find Similar Sprites…** on the canvas right-click menu only selects sprites matching the shown one by a chosen percentage, so you can decide whether to copy or redraw.

## Know what your SFF version can hold

- **1.0.1.0 (v1)**: 8-bit indexed sprites only, palettes stored next to sprites, no palette keys or links.
- **2.0.0.0 (v2)**: indexed sprites compressed with RLE or LZ5, palettes with keys, palette links.
- **2.0.1.0 (v2.1)**: PNG-compressed sprites, 24/32-bit true color, and stored palette alpha.

**Save As…** asks which version to write and lists what converting loses (for example palette keys to v1, or alpha where it cannot be stored); a plain Save always writes the current version.

The right-click menu also offers **Duplicate** into the first free numbers after the selection, **Convert Color Depth…** in SFF 2.0.1.0 files only, and **Move Selection…** to the top, bottom or before a named sprite.

## Copy sprites from another character

**Sprites > Import from Project…** copies sprites from another open tab after the selected sprite. Pick the tab and check the sprites (the filter works as in the list).
With **Include palettes** on, the palettes they use come along under their keys (from an SFF v1 file, the keys a save as v2 would give them). Off, they use this file's palette with the same key, or 1,1; in SFF v1, the previous sprite's palette.
If sprite numbers or palette keys are already used, the editor asks once: **Skip**, **Keep Both** (the next free number in the group) or **Overwrite**. A skipped palette leaves its sprites on this file's palette with that key. When an imported palette has the same colors as one already in the file, the same question offers to use that one instead.
If overwriting would leave a palette with too few colors for sprites already using it, nothing is imported and those sprites are listed.
When the sprites you checked repeat a number, **Overwrite** keeps the last one and lists the others as skipped.
Links between imported sprites stay links; a sprite linked to one you did not import comes with its own pixels. True-color sprites are skipped in files that cannot store them, and so are sprites whose colors run past the end of the palette they would use.

## Paint a sprite

Turn on **Paint Mode** in the **Paint Tools** panel, then paint with **Pencil**, **Eraser**, **Fill**, **Eyedropper**, **Replace** or **Select** (Rectangle, Lasso, Polygon or Magic Wand shapes, with **Copy** and **Paste**).
With **Pencil** or **Eraser**, Shift+click draws a straight line from where your last stroke ended; a guide line shows it while Shift is held.
On true-color sprites, click the color square to choose the paint color, see-through colors included; **Replace** and layers work on indexed sprites only.
Strokes are pending: **Commit** keeps them as one undo step, **Reset** drops them, and leaving Paint Mode with changes asks **Commit**, **Discard** or **Cancel**.

**Layers** adds overlay layers above the sprite's own pixels: **Bottom** and **Top** choose the active layer, each **Show** toggle hides a layer (hidden layers are left out of the sprite), **Add Layer** and **Delete Layer** manage the top layer, and **Merge** flattens the visible layers into the bottom one — still pending until **Commit**.
Layers are never saved; committing merges them into the sprite.

## Why colors can look wrong here and right in game

The editor draws a sprite through the palette the file stores for it.
For an old SFF v1 character, MUGEN and Ikemen GO replace that with the player's chosen palette at round start, and the editor does not apply that character-file rule — so such a character can look different here than in game.
