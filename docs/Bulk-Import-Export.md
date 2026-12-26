# Bulk import and export

Bulk export takes a whole sprite or sound file apart into ordinary files plus a manifest recording where each belongs; bulk import puts them back, so many sprites can be edited in another program and returned in one step.

## Import a sprite sheet

**Sprites > Import from Sheet…** turns one image holding many sprites into one sprite per drawing, numbered from the first free number after the sprite selected in the Sprite List (group 0 when nothing is selected).
Pick a PNG, PCX or GIF, and the **Sprites in Sheet** dialog shows rectangles over what was detected.

### Check the detection

The editor groups connected non-background areas into rows.

- **Minimum sprite size** drops specks; raise it for stray pixels on a keyed sheet, lower it for small real sprites.
- With no transparency the background color is guessed, and you can choose the most common color or the first pixel's color instead; a transparent image uses its own transparency.
- Sprites that touch stay merged: separate them in an image editor, or draw rectangles by hand.

Rectangles can be clicked, dragged, resized by edge or corner, drawn on empty space, removed with **Delete**, and restored with **Reset**.
**Continue** imports them as shown, in reading order.

### Choose how the colors are stored

The next dialog is the same palette dialog as **Import…**: create a palette from the image or **Use an existing palette:** (its dropdown shows how many images each palette reproduces exactly), keep the image's indexes or **Match the nearest color**, **Keep mask** to send the image's index 0 to index 0 whatever its color, **Use one palette for all images** for one shared palette instead of a copy per sprite, and **8-bit indexed** or **32-bit color** (32-bit needs SFF 2.0.1.0).
Over 255 colors, the dialog asks whether to reduce by frequency-weighted median cut or store 32-bit instead.

Each rectangle becomes a sprite cropped tight to its visible pixels, selected, as one undo step.
Sheet import does not copy the selected sprite's axis (single-image **Import…** does), and cropped rectangles carry no sheet offset, so set the new axes with the arrow pad or **Presets…** in **Sprite Tools** before an animation uses them.

## Export every sprite with a manifest

1. Choose **Sprites > Export All With Manifest…**.
2. In **Export Sprites**, pick **PNG**, **PCX (indexed sprites only)** or **Preserve (PCX stays PCX; otherwise PNG)**.
3. Leave **Include separate palette PNGs** on so embedded palettes are written as indexed PNGs and the manifest can update them too.
4. **Pad every sprite to the same canvas size** and **Pad group and number with leading zeros** suit tools expecting identical canvases or fixed-width names.
5. In **Save Sprite Manifest**, choose where the manifest goes; images are written beside it.

Names follow the manifest: `kfm.txt` writes `kfm_0_0.png`, `kfm_0_1.png`, palettes `kfm_palette_1_1.png`.
Sprites that cannot be written in the chosen format are skipped and listed, with the count in the status bar.
The export refuses when two sprites share a group and number, or two embedded palettes share a key with palette PNGs on, since the manifest could not tell them apart.

## Edit the manifest by hand

```
; Ikemen Media Editor export manifest - read by Import All

[palette 1,1]
file = kfm_palette_1_1.png

[sprite 0,0]
file = kfm_0_0.png
axis = 15,72
palette = 1,1
```

`[sprite group,number]` and `[palette group,number]` sections name an image `file` (relative to the manifest), an `axis`, and a `palette` key.
A `;` comments anywhere on a line, spaces around the comma are allowed, and quotes around values are dropped, as in a `.def` file.
Fix a number, change an axis, or drop an entry freely; invalid lines are reported by number and the rest still imports.

## Import a manifest back

**Sprites > Import All From Manifest…** asks, when entries already exist, how many will be overwritten and added, and changes nothing until you accept.
The import is one undo step with failures listed in a popup.
An unexpected failure partway rolls the whole batch back, while per-item problems (such as a missing image) are skipped and listed; duplicate group and number entries in one manifest are refused beforehand.

Palette PNGs keep their alpha, so a round trip does not flatten a 2.0.1.0 palette.
External character `.act` palettes are not exported and not touched.

## Export and import every sound

**Sounds > Export All With Manifest…** writes `<prefix>_<group>_<number>.wav` files plus `[sound group,number]` manifest entries, refusing files whose entries share a group and number. **Export…** on the sound list names single and selected sounds the same way, after the open SND.
**Sounds > Import All From Manifest…** reads it back, asks before overwriting existing entries, and reports duplicates and failures the same way.

## Export or import only some sprites

**Export…** on the Sprite List saves one sprite to a chosen path, or several into a chosen folder, named `<file>_<group>_<number>` after the open SFF (no prefix while it is unsaved), offering PNG or PCX, the preview palette when one is shown, and the padding options for several.
**Import…** adds images as new sprites through the palette dialog above and cannot overwrite; use the manifest import for that.

## Export a palette template

**Sprites > Create Palette Template…** writes one indexed PNG for painting new sprites against a chosen palette: the palette's swatch grid at the top left, then the sprites that use that palette, trimmed and packed in rows.
The dialog previews the sheet, sets the spacing and swatch size, can reroll the selection with **Shuffle**, and reports the indexes covered.

**Sprites > Save like SprMaker…** is separate and one-way: a copy laid out as SprMaker 0.97 or 2.01 would write it — duplicate sprites linked, palettes deduplicated, sprites cropped — with no manifest.
