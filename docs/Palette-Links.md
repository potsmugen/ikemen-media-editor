# Palettes and links

## Find where a palette lives

A palette is either **inside a sprite file**, where sprites in that file use it, or **external**: an `.act` file, such as a character's alternate colors, or a palette opened on its own.
It holds up to 256 colors, and in an indexed sprite each pixel stores an index that the palette turns into a color, so many pixels share one entry and change together when it changes.

## Read the Palette List

- **#** is position in the list; **Group** and **Index** are the palette's key in SFF v2 (`1,1`).
- Without a key the list uses `S` (stored in SFF v1), `F` (external file) or `T` (temporary, made in the editor), each numbered in list order.
- **Source** is `sff`, `sprite` (carried by a v1 sprite), `file` or `temp`; **Depth** is the bit depth, shown as a color count when it is not a supported depth.
- **Link** shows the `#` whose colors this palette reuses, in SFF v2 files only.

The filter box follows the Sprite List rules (`1`, `1,1`), plus labels such as `F1` or `S2`.

## Keys, and why SFF v1 is different

In SFF v2 each palette has a key that sprites point at, so several sprites can share one palette and an alternate palette can exist before any sprite uses it.
In SFF v1 palettes have no keys: a sprite stores its own (`S1`, `S2`…), shown in the Sprite List, or reuses the previous sprite's (`Previous`).
That is why changing one v1 palette can recolor a whole run of sprites.

## Apply a palette

Applying a palette asks what happens to pixel indexes, and nothing lands until you confirm.

- **Keep indexes** (the default) leaves indexes alone and changes only which color each index maps to: shape stays, colors change.
- **Match the nearest color** rewrites each pixel's index to the closest entry in the new palette: the look stays roughly, the pixel data changes irreversibly.

In SFF v2 the palette is added to the sprite file at a key you confirm and the sprites share it; in SFF v1 its colors are copied into the sprite's own or already-shared palette.
**Preview with** on the Sprites tab shows any palette in the file without changing anything, and **Apply Preview Palette** or **Import Palette into Sprite…** applies one for real.

A linked sprite can be pointed at another palette in SFF v2 with **Keep indexes**.
In SFF v1 a linked sprite cannot change palette, and nearest-color matching is refused for linked sprites in both versions; unlink first.

## Index 0 and alpha

Index 0 is transparent: a pixel with index 0 draws nothing, and painting with it erases.
Only SFF 2.0.1.0 stores palette alpha; in v1 and 2.0.0.0 saving writes index 0 clear and the rest opaque, asking first when alpha you set would be dropped.
On import, index 0 is never picked for an opaque pixel by color distance, and **Keep mask** sends pixels at the image's index 0 to index 0 whatever their color, keeping black masks and black outlines apart.

## Linked palettes (SFF v2)

A linked palette stores no colors; it reuses an earlier palette that stores colors, and only such a palette can be a target.
A link to a later palette (found in files from other tools) is reported on load, listed in the Media Health Report, and turned around on save after asking.

**Unlink** gives a linked palette its own copy of the colors it reused.
Deleting a palette that sprites use moves them to its link target, or to the first remaining palette, and is refused when none is left; palettes that linked to the deleted one keep their colors.

## Fix a sprite with the wrong colors

Double-click the sprite's **Palette** cell and pick the palette it should use; in SFF v1 the dialog asks **Use its own palette** or **Use previous sprite's palette**.
Use **Preview with** first when you only want to look.

## Merge palettes that are copies of each other

**Palettes > Find Duplicate Palettes** lists matching embedded palettes, then offers **Merge**, **Link** or **Close**: Merge points sprites at the first of each set (removing later copies in v2), Link makes the later ones reuse the first one's colors.
**Link** is unavailable in SFF v1, which has no palette links; there the report also lists palettes matching an earlier one but stored with their sprites anyway, with no action, so nothing is hidden.

## Combine palettes and keep the pictures

**Palettes > Merge and Update Sprites…** combines the selected palettes (every entry except trailing padding, up to 256 colors) and rewrites the sprites that used them so they keep their colors; **Keep indexes from** decides whose numbering wins.
It refuses, listing them, when a borrower or its pixel owner sits on a palette outside the merge or a sprite could not be decoded.
In SFF v2 the target keeps its key, the others are removed, and their sprites move to it; in SFF v1 every chosen palette receives the merged colors and nothing is removed.

To combine colors without touching sprites, **Palettes > Combine Into New…** builds a temporary palette; over 256 colors the button reads **Reduce and Combine** and reduces by frequency-weighted median cut.

## Replace a palette's colors

**Replace…** on the palette panel loads a file over the selected palette: an embedded palette keeps its key and sprites (a linked one gets its own copy and stops linking), an imported one is swapped at the same list position.
SFF v1 pads the file to 256 entries; SFF v2 takes the file's count and refuses when a sprite uses a higher index or could not be decoded.
For a few entries, edit swatches directly. Clicking another swatch keeps the change as its own undo step, like **Commit**; leaving the palette asks **Commit**, **Discard** or **Cancel**.

## Reorder colors

**Sort Colors…** (brightness, hue, index or manual drag order) and **Swap Colors…** (exactly two swatches) ask with **Update sprites that use this palette** — **…these palettes** when several are selected — whether pixel indexes should be remapped in the same undo step so the picture stays the same.
With several palettes selected they also ask **All Selected Palettes**, **This Palette Only** or **Cancel**.
Index 0 never moves in an automatic sort (a manual sort can move it, changing the mask); linked sprites follow their owner and shared or undecoded sprites are skipped and listed.

## Shuffle the selected colors

**Shuffle** replaces the selected colors with a random alternative palette, regrouping related hues so each group shifts together; press it again to reroll from the colors before the first press.
Like slider edits it stays pending until **Commit** or a click on another swatch, and **Reset** undoes it.

## Delete unused palettes, and add alternates early

**Palettes > Find Unused Palettes** lists embedded palettes no sprite uses, leaving out group 1, which a character can select without a sprite, and external palettes; **Delete These Palettes** removes them all as one undo step.
It is unavailable in SFF v1, which stores palettes in its sprites, so none can be unused.
Check the report first: content can select palettes by name at runtime (`RemapPal`), so an unused-looking palette may still be in use.

**Palettes > Add to SFF…** (SFF v2 only) moves an imported `.act` into the file at a key you choose, so alternate colors ship before any sprite uses them.
A taken key asks whether to replace that palette's colors, keeping key, sprites and links; a different color count is refused.

## Find unused colors

**Palettes > Find Unused Colors** counts, for each palette in the list, the colors no sprite draws with; click a row to open that palette with those colors selected, ready to edit.
Index 0 (the mask) is left out, and padding (the unused color a palette repeats most) is counted separately and not selected; a palette with nothing else unused is not listed.
Alternate colors count the main palette's sprites, because a character can select them in its place: in SFF v2, group 1 palettes and palette files such as `.act` count the sprites of `1,1`; in SFF v1, palette files count the sprites that use `0,0`'s palette.
Temporary palettes and palettes with no sprites are listed as not checked.

## Copy palettes from another character

**Palettes > Import from Project…** copies palettes from another open tab. Pick the tab and check the palettes (the filter works as in the list, and the header box checks or clears the shown rows).
They arrive as temp palettes after the selected palette, like **Duplicate**, so nothing is overwritten: apply one to sprites or use **Add to SFF…** to keep it. The menu item is unavailable until another tab has palettes.
