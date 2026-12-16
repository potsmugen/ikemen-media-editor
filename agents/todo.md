# Open work

What's left to build, what hasn't been tried in the app yet, and what to do
before a release. Remove items once they're done or checked.

Don't add checks here for changes the maintainer is testing with you in the current session.
Under "Not yet checked in the app" list only what is left untested, and only edge cases and
risky paths: leave out basic smoke checks (it opens, it shows, it runs without error).

## To do

### On-load popups

- Decide what the popups after opening a file should be: links to later sprites, links to
  later palettes, invalid palette alpha, and wrong decompressed sizes. Keep all, silence all (the Media Health Report
  and the Save/Cancel prompt still list them), or keep only those that show a
  display-vs-game difference. Deferred 2026-11-14.
- When a file opens with a popup saying something was corrected automatically, Save should be
  available right away, before any manual change. Only for corrections a popup states outright.
  Done for invalid palette alpha and links to later sprites and palettes. The audit of other cases is in
  features.md ("Changes made on open"); decide which of them, AIR first, should warn on open.

### Deferred font-scale fixes (2026-12-12)

From hEq8or's pull requests; the branches remain in his fork. PRs 5 and 9 are in the tree; PRs 4,
6, 11 and 14 are still deferred below. The rest was dropped on 2026-12-13 because it changed the
UI beyond the fault it fixed. What each was for, and how to redo it:

- Panel header glyphs (2026-12-09): at a large Font scale the 22x22 float, collapse and axis
  buttons clip their glyphs away, because the glyph inherits the scaled window font. The dropped
  patch pinned the glyph at 14 with a `panelGlyph` class. Redo by scaling the 22x22 box with the
  font instead of freezing the glyph.
- Folded side panels (PR 3): a panel folded while its Reset Panel Sizes fit is still pending gets
  fitted anyway, widening the thin strip to a body that isn't shown. At a large font the header
  label's line is taller than the 22px buttons, so hiding the label on a fold drops the toggle up
  and the header changes height. And the collapsed strip is narrower than the toggle plus the
  panel's side padding, so the folded toggle sits off-center and can stick out past the strip. The
  dropped patch kept the label in layout at `Opacity` 0, dropped the border's side padding and
  spanned the toggle across the header while folded. Redo only if this is reported.
- Frame table Angle column (PR 7): the column floors add up to about 606 against about 464 of
  panel content at the default size, so the Angle column is clipped and its cells can't be
  reached. The dropped patch gave the table a horizontal scroll and moved the header with it from
  a second `ScrollChanged` handler that searched the visual tree on every scroll; that second
  scroller and the extra bar were why it went. Redo with one handler that caches the list's
  `ScrollViewer`, and decide first whether a sideways-scrolling frame table is wanted at all.
- Sprite Tools body on a short window (PR 8): at a large font the Axis and Transform sections
  outgrow the panel and the Palette Tools buttons at the bottom, the palette box and the swatches
  are cut off. The dropped patch wrapped the sections in a vertical `ScrollViewer` whose content
  `MinHeight` binds to the viewport, so the star row still fills the panel when there is room to
  spare. Do it as its own change and compare it against the tree first; that branch was cut before
  the 12-11/12-12 work, so its patch also reverted the Palettes and Settings access keys, Help >
  User Guide and all four tabs' default column widths.
- Onion skin and playback bars (PR 10): the Sprite Onion Skin row and the Animations playback row
  are wider than the canvas column at the default panel size, so their right end is clipped and
  the On Top, Grayscale and playback buttons can't be reached. The dropped patch gave each row a
  horizontal `ScrollViewer` with its bar in a strip underneath, kept in step by a new
  `WireStripScroll` and a `stripScrollBar` class. Deferred because it is a second copy of the
  timeline's own bar sync; extend that one instead of adding another.
- Bottom buttons on short panels (PR 12): at a large font the Import/Export/Replace/Delete/New
  rows at the bottom of the Sprite, Palette and Sound lists are pushed below the panel edge,
  because the list row's minimum plus the fixed rows exceed the panel. The dropped patch wrapped
  the filter, the column header and the list in a `ScrollViewer`, which also takes the filter and
  header away on every long list and replaces the list's own scroll bar. Redo by letting the list
  row shrink (`MinHeight` 0) and keeping the three-row layout. The patch's other parts (action
  list 120 to 100, frame rows 160 to 80 and 220 to 100, the Palette scratch area as a `Grid`
  instead of a `DockPanel`) are separate changes and can be judged on their own.
- Paint Tools panel width (PR 13): the Paint Tools stack and the Pending Changes editor were capped
  at 210 and 320, so they ignored the width the user gives the panel. The dropped patch removed
  both caps, which let the panel shrink to its widest row and left the Eyedropper button wider
  than Fill. Redo with a panel width that is a real default (the XAML and `ResetPanelSizes` agree)
  instead of undoing the caps alone.
- Number box widths (PR 15): fixed pixel widths (90 to 120 in dialogs, and the style's `MinWidth`
  60) clipped digits at a large font and wasted room on short ranges. The dropped patch sized
  every `NumericUpDown` to the widest value in its range, measured at its own font, through a class
  handler on the template's text presenter. Deferred for two reasons: Preferences and dialog values
  then ended at different x positions instead of lining up, and the ten Color/Adjustments boxes in
  the Paint panel (`RBox` through `LightenBox`) declare no range, so they would have kept their
  natural width and resized as the value's digits changed, dragging the slider column. Redo with
  the ranges declared on those boxes first; the measuring math is a small pure function.
- Text box text and paint sliders (PR 16): text in a single-line box stretched by a taller sibling
  in its row hugged the top, and the ten paint sliders sat off their rows. The dropped patch
  centered `TextBox` text app-wide and added `VerticalAlignment="Center"` to each paint slider.
  The sliders are a one-line fix worth taking; for the text, fix the rows that stretch the box
  rather than the control style.

Still deferred:

- Preferences pages at a large Font or Button size: rows form a staircase when a label outgrows
  the minimum, and the dialog sizes to its largest page. Deferred because the proposed fix (a
  shared-size scope per page, rebuilt whenever the dialog's font changes) was more complex than
  the problem. Revisit only if it is reported.
- Main window minimum width at large Font scales: the menu bar is one row that needs about 975 DIP
  at 200%, so it clips. The proposed fix measured the menu on every `LayoutUpdated` and widened
  the window; compute the width in `ApplyUiScale` instead, once per font change.
- Floating panels at large Font scales: minimum width and roll-up behavior. Deferred as a niche
  path with a state-heavy fix.
- Check and radio marks above 100% Font scale ride above center: Fluent pins the mark's container
  to the top of a 32px box. The proposed fix found the container by template structure
  (`RootGrid`/`RootBorder` > first `Grid`), which would break silently on an Avalonia upgrade.
  Accept the offset, or replace the mark through the theme's template.

### Linux sandbox findings (2026-10-23)

Verified unless noted.

- Low priority: at the 200% font and button scale maximum, some controls still break or clip (found in the Linux sandbox, not reported by users). The 12-12 font-scale batch fixed the cases it covered; the rest is under Deferred font-scale fixes. Either fix what remains, or lower UiScaleMaxPercent to the highest scale where nothing does.

### Sprites and palettes

- Bug: Follow palette stopped working (found 2026-11-27, cause unknown, not caused by the .act same-colors change). Seen after selecting several .act palettes, Shuffle on them, a Swap Colors on multiple selected palettes (13), and many Undos. Not seen in the log: no exception, only silent returns. Suspects: stale `_paletteOverride` or `_suppressEvents`, an active sprite filter, `RebuildPaletteList` replacing the rows (drops the multi-selection) once per palette in a multi-palette swap and its undo. FollowPalette changed after the report: 8bc1848/138e61c (11-27) changed which sprite it shows, and 05fef82 (12-05, the next commit after this entry) adds a deliberate early return when an .act's 0,0 palette is already shown, so some silent returns are now by design. Next: restart and retest with 2-3 palettes selected. If it works, it is stale state from the sequence; if not, check the Follow box, settings and that early return. Then add CrashLog.Trace at each remaining silent return in FollowPalette and OnPaletteListSelected and repeat the sequence once.
- Idea: opening a character .def could select sprite 0,0 and zoom it to fit, centered. Not decided or built.
  Open points: fit vs 100%; the canvas is hidden when another tab is active; character .defs only or all kinds.
- Test and revisit the nearest-color alpha threshold: pixels below
  NearestColorAlphaThreshold (settings.json, default 32) map to index 0. Check
  against real sprites and the official tools.
- Convert Color Depth: add other target depths later (24-bit, and indexed below 8-bit with a
  smaller generated palette). It offers 8-bit and 32-bit only for now.
- Check Ikemen GO (`src/image.go`) and mugen-unleashed (`src/sff.c`) for whether SFF 2.0.1.0 forces
  index 0 clear whatever its palette alpha. Convert Color Depth to 32-bit copies palette alpha as
  stored, matching the editor's drawing; record the answer in features.md.
- Add Split Selected Colors (Palettes tab), the counterpart of Merge and Update Sprites. The
  selected swatches split off into a new SFF palette; sprites using only selected colors (plus
  index 0) move to it, the rest stay. Refuse when a sprite mixes both parts, listing them.
  Indexes are kept (no pixel changes; moved slots become padding in the source). v2 only, no
  temp-only variant. Borrowers/links follow Merge's rules. One undo step.
- Add a Find Unused Colors tool for palettes: show which color indexes no sprite using the
  palette draws with. Scope, output and actions to be decided.
- List keyboard focus vs. selection, Windows style: Ctrl+arrows move focus only, Ctrl+Space toggles.
  Clicks already show the clicked row (Sprite and Palette lists). Check what Avalonia does now first.

### Paint Mode

- Reconsider making the Pencil/Fill color square pick a color when clicked, like a Replace square.
  Left out for now: it duplicates right-click Eyedropper, which is quicker.
- Make paint mode work on 24-bit and 32-bit (true color) sprites. Decided: Eraser and Select
  (Rectangle/Lasso/Polygon/Magic Wand, move/copy/paste/erase selection) first; Pencil, Fill and
  Replace (and the Eyedropper) stay disabled on true color. Eraser writes the pixel's four bytes to 0 — same as what the
  decoder already normalizes true-color transparent pixels to on load (Decoder.FromRaw).
  Sprite.Direct is always 4-byte BGRA, 24-bit included (24-bit sources arrive with alpha 255),
  so both depths take one code path. Later: layers (BGRA, "alpha > 0 top pixel wins"), and
  Pencil/Fill/Replace/Eyedropper need a true-color color picker (next item).
- True color brush tools need a color selection of their own: a free RGBA color picker for
  Pencil/Fill/Replace (the palette-based color path doesn't exist for true color), and the
  eyedropper wired up — SpriteCanvas.ColorPickedValue already reports a picked pixel but has
  no listener. Design the picker (where it lives, recent colors, access from Pencil/Fill/Replace).
- Flip and rotate the selection. Quarter turns and flips are cheap on a floating paste (remap
  its pixels and mask, re-stamp from Before); a plain selection first needs a lift (cut to
  floating). Any-angle turns could reuse SpriteRotate.RotateFree, nearest only. Undecided: own
  buttons vs the sprite Flip/Rotate, what a lift leaves behind, clip vs shift at the edges.

Select tool gaps against image editor conventions:
- Dragging inside an existing selection moves the marquee only today (a floating paste moves
  its block). Check the convention in image editors: does the Select tool move the outline,
  or lift and move the selected pixels? Decide whether a modifier or a separate Move action
  moves the pixels, and what a lift leaves behind.
- Subtract for every Select shape (Alt in Photoshop, Ctrl in GIMP). Decide the modifier; on
  Windows, Alt can focus the menu bar. Shift already adds, read when a shape starts.
- Lasso and Polygon: Alt switches between freehand and polygon mid-shape.

Mouse and key conventions from other image editors (2026-11-28):
- Maybe (2026-12-06, overlaps right-click Eyedropper): Alt+click picks a color as a one-shot pick and leaves the active tool alone (Aseprite,
  Photoshop, Clip Studio; GIMP and Krita use Ctrl+click, but macOS sends Ctrl+click as a
  right-click, so Ctrl is out). No clash inside the app: Alt serves only Alt+Up/Down, the
  menu access keys and the refused Alt+F4. A bare Alt release no longer leaves the menu
  open (features.md, Bare Alt tap), Alt+click included. Linux
  window managers grab Alt+drag to move windows, so the pick must work without the drag.
  Scoped against the Subtract item above: Alt+click picks with Pencil/Eraser/Fill/Replace,
  Alt+drag stays Subtract for Select.
- Shift+click draws a straight line from the last painted pixel, Pencil and Eraser only:
  Shift already means add to selection (Select), inverse stroke (Replace) and 45° snap
  (Polygon). Aseprite and GIMP show the line while Shift is held before the click;
  Photoshop's preview behavior is unclear.
- Maybe (2026-12-06): single-letter tool keys (B, E, G, I, M) are standard in Aseprite and Photoshop and would
  go through the Shortcuts table; there are no paint tool commands today.

### Animations and Clsn

- Canvas and Export Animation: true arithmetic Subtract (render.go's reverse subtract) instead of
  the Multiply stand-in, also for SubAdd's subtract pass. Needs reading back the drawn background
  (e.g. an offscreen render under the sprite), so it was left out of the easy fixes.
- Reload a .air or .def changed on disk, like palettes do (silent when unchanged here, ask when
  there are unsaved edits). People edit these in text editors alongside. Today only Save warns.
  SFF stays as is: rarely edited elsewhere at once, and its reload drops undo history.

### Sounds

- Add a low-pass filter for sounds (slope and dialog design undecided).
- Add a high-pass filter for sounds (slope and dialog design undecided).

### SprMaker and SFF formats

- Import SprMaker 2.01 .def (with [Option]/[Pal]/[Sprite] + PCX/PNG). Reuse
  `SprMaker2Options` and the Save Like SprMaker rules. Import All detects the format from
  content (ours, 2.01 .def, 0.97 .txt) instead of asking; it pops up only when nothing
  matches. The picker needs a .def filter too. Undecided: also open a SprMaker .def as a
  new SFF tab via Open .def (`DetectDefKind`), and whether [Option] settings apply when
  merging into the open file.
- Import SprMaker 0.97 .txt (lower priority: rare today, and sprmake2 txt2def converts it).
  Needs the `#` menu grammar from the disassembly and a per-sprite palette override, which
  `UsePreviousPalette` (whole file) doesn't cover.
- Export SprMaker 0.97/2.01 formats; design undecided.
- Decide how our palette-alpha addition fits the SprMaker formats (the tools
  have no alpha beyond index 0).
- Find out what Ikemen GO does with "decompress on load" (SFF node flag 1, tdata):
  whether it unpacks tdata sprites once at load or on draw, whether it honors the flag
  on every node or only compressed ones, any load-time or memory difference, and whether
  our tdata layout matches what it reads. Notes in features.md are unverified.
- Save Like SprMaker 2.01 with `sprite.compress = none` writes raw sprites, which Ikemen GO refuses at
  1-7 bits (image.go `readV2`) and MUGEN 1.1 failed to load in a test (depth unknown, see
  features.md). Not changed; decide whether to warn, and whether real sprmake2.exe output loads.
- Add ways to optimize SFF for size or load time. Only v2 has per-sprite format choice
  (raw, RLE8, RLE5, LZ5, PNG); v1 writes every sprite as PCX, so only palette sharing and
  cropping help there. Keep the version rules, and decide between smallest file and fastest load.
- Give users more control over each sprite's "decompress on load"
- Compare Save Like SprMaker 0.97 output against the real `sprmaker.exe` on
  controlled inputs; verify headers/flags, links, crop behavior and PCX
  payloads, then fix confirmed differences.
- Compare Save Like SprMaker 2.01 output against the real `sprmake2.exe` on
  controlled inputs; verify SFF v2 nodes, palette behavior, compression and
  compatibility version, then fix confirmed differences.
- Verify linked SFF v1 palette semantics against a compatible reader; the
  disassembly confirms the flag written, not whether the loader uses that
  palette or the link target's. Decided: a flagged link uses the previous palette like
  any flagged sprite (see features.md, Official tools); Ikemen GO's v1 loader uses the
  target's, so such files look different there until converted to v2.
- Compare our PCX encoder with SprMaker 0.97's PCX re-encoding.
- Test the Save Like SprMaker report file and its -s/-q and -v/-q switches in
  the app; the writer and its tests are already in (see the Save Like SprMaker
  items below).

### Import and export

- Improve the Export Palette dialog (what to change is undecided).
- Add WebP import (Add and Replace accept PNG, PCX and GIF only). An animated WebP imports
  all frames like GIF does. Likely route: Skia's SKCodec in Editor (SkiaSharp is already
  there for WebP export); check how 2.88 handles frames that build on the previous one.
- Maybe: drop the Import/Export buttons under the action list and go back to a single
  New/Delete row. Against it: Sprites, Palettes and Sounds all have that row, so Actions
  matches them. If done, Export Actions goes in the action-list right-click menu and Import
  Actions in the `_Animations` top menu after Save As. Keep conflicts (skip/overwrite)
  asked before placement.
- Import from Project… in the Sprites, Palettes, Animations and Sounds menus (menu bar only;
  no button, since most imports are from files). Design settled 2026-12-16. Sounds,
  Palettes and Animations are built (features.md); Sprites remains, reusing the same dialogs:
  - Main dialog: source is another open project tab (Browse… for loose .def/.sff/.air/.snd
    later). List is that type's own list for the source, with its filter, a checkbox column and
    a check-all header box that follows the filter. Sprites add "Include palettes", on by default.
    With only one tab open the menu item is dimmed; its tooltip says to open another character.
  - Conflict dialog, only when needed: lists taken numbers (sprite palette keys too) with one
    choice for all: Skip (default), Keep both, Overwrite. Keep both takes the next free index in
    the item's own group; actions take the next free number after their own. Skip on a palette
    key means the sprite uses the target's palette there. When the target has a palette with
    identical colors, the same dialog asks whether to reuse it.
  - Placement: after the selected item. One undo step; imported items end up selected; skipped
    items go in the skipped-items popup.
  - Sprites: palettes on keep their own colors. Off keeps pixel indexes: v2 uses the target
    palette with the source key, else 1,1; v1 reuses the previous sprite's palette. True color
    into v1 is skipped and listed. A link to an unpicked sprite comes in with its own pixels.
  - Palettes: imported as temp palettes in v1 and v2, so they never conflict.
  - Animations: text only, no sprite checks or warnings (see features.md, Animations are text).
- Maybe: remove the Sort Ascending items from the Sprites, Animations and Sounds menus
  (Sort Boxes For All stays). Probably no longer needed; check where else sorting is offered first.

### Saving and recovery

- Review the save and load warnings (forward links, Links to Later
  Palettes): they're too verbose.
- AIR save changes after Recover: a recovery snapshot is written already converted (LF, UTF-8,
  Clsn lint fixed), so the recovered file shows no save-change notes or Health Report entries.
  Fixing it means storing the original format and counts with the snapshot.
- Autosave copies unchanged items into each new package. Write only what changed.
- Autosave runs on the UI thread: it serializes each dirty file (a full SFF save to temp and
  read-back) and writes the package. Trace a large SFF snapshot first; serializing reads live
  tab state, so only the package write moves off the UI thread easily.
- Check disk use: each recovery package and each save's backup can be a full copy of
  a 350 MB file.
- Decide whether to use a change event on the undo stack instead of polling for dirty state.
- After an SFF save, the sprites in memory keep their old SrcFormat, SrcDepth, SourceData and
  PixelsDirty, so edited sprites re-encode on every save until reload. Slower only, never wrong;
  left as is (2026-10-30). Don't clear PixelsDirty after a save unless every undo step also
  restores SourceData: about a dozen restore only pixels and the dirty flag (SpritePaint,
  SpriteCrop, color reorder, unlink, batch palette), so undoing an edit after a save would
  write the edited bytes. Revisit only if save time is measured as a problem; then prefer a
  pixel-hash cache in the writer. A Health Report format list would need SrcFormat updated too.

### Damaged SFF files (design, 2026-12-06)

Reported on 2026.11.08: some character SFFs list sprites whose data lies past the end of the
file, or that don't show at all ("DECODE FAILED"). Design only; nothing built.

- Reporter's file (working/Akaza.sff, checked 2026-12-06): no data past the end of the file. Every
  sprite stored a decompressed size of w × h × 8, which our reader rejected; the engines don't.
  Fixed as a reader change (features.md, "Decompressed size"). The rest of this design still waits
  for a sample whose sprite data really lies past the end of the file.
- Trigger: on open, sprites with structural damage: data past the end of the file
  (`SffReader.cs`, "sprite data lies past the end of the file") and links to out-of-range
  sprites or to themselves (both readers). One prompt per file with the counts, not one per
  sprite. Buttons: Open as Is / Try to Recover.
- Open as Is: today's behavior. Sprites load flagged, counted in status and listed in the
  Media Health Report. Save currently stops with "has no pixel data to write"
  (`SffWriter.cs`) for sprites past the end of the file; it shows an error, no crash. Decide
  what save does for them: block with a list of the sprites to fix, or keep them some other way.
- Try to Recover: only strategies the sample file supports. Candidates to test on it: the other
  data block's base (flag read wrong), offset taken as absolute, data cut at the end of the
  file. Accept a candidate only if it decodes cleanly to the node's size. Report what was
  recovered and what wasn't; the rest stay flagged as in Open as Is. Recovery changes data, so
  per AGENTS.md: file marked changed, listed in the Health Report and the Save/Cancel prompt.
- Open points: does a partial decode of cut data count as recovered (rest transparent)? Offer
  a 1x1 empty placeholder for sprites that can't be recovered (keeps group, index and axis so
  AIR frames still resolve), or leave them to the user? Same prompt for SFF v1?

### Performance and lists

- Loading is much slower than saving for large SFFs. Find out why.
- Lists: compiled bindings (x:DataType) for the row templates instead of reflection.
  The row classes are nested in MainWindow; they may need moving out for XAML to reach them.
- Lists: lighter rows. A sprite row builds 12 Borders, 5 hover-only fill handles and
  6 tooltips (~2.5 ms per row measured); the frame table has 41 bindings per row.
  Build fill handles and tooltips on demand (e.g. one shared fill handle over the
  hovered cell). Time it the same way as the look-ahead fix.
- Lists: consider editing sprite, sound, palette and action cells in place instead of the
  pair dialogs, by generalizing the frame table's shared cell editor (`OpenFrameEditor`).
  Double-click stays the trigger; Tab walks Group/Number/X/Y. Errors go to the status bar;
  the palette group/index collision keeps its confirm. Loses the +/- spinners. The sprite
  table comments mention "old inline cells"; find out why they were replaced first.

### Controls and layout

- Some way to increase/decrease values faster with the mouse (Shift+wheel?); design undecided.
- Investigate Ctrl/Cmd+drag left/right on a number field to scrub its value, with Shift for steps
  of 10, as Photoshop and Clip Studio Paint do. Suggested 2026-12-03, e.g. Off X in the frames
  table. Decide the modifier per platform, the step, and whether every NumberBox gets it or only
  the frame table and canvas panels.
- Customizable shortcuts: see features.md "Keyboard shortcuts". It compiles, and column widths
  measure at the largest of the dialog, window and tab font sizes. Left:
  - Check the "Animations tab" command fits at large font scales.
- Audit every Copy/Paste path and give each a configurable shortcut in the Shortcuts table:
  Animations Clsn and frames, paint pixel selections, actions, sounds and palettes. Check the same
  rules everywhere: what is copied, where it pastes, what it replaces or clears, one undo step, and
  enabled state plus tooltip when there is nothing to copy or the kinds don't match. Paint
  selections now have Copy Selection/Paste Selection on Ctrl+C/Ctrl+V (Sprites scope); look at them
  with the rest and add the missing ones.
- Dialog option descriptions: consider a smaller muted line under each option in dialogs with
  radio options (Find Similar Sprites, Align With Onion Skin), instead of tooltips. Both used
  that once (a SemiBold label over a ThemeMutedText line). The SFF v1 Palette dialog explains
  its two options in one line above them, which is a third shape to weigh.
- Icon buttons (2026-12-13): the float, collapse, nudge and |< < > buttons were switched from Unicode
  symbols to Lucide line icons (`Icons.cs`); the gain looked small. Either check that the old symbols
  (⧉ ◀ ▶ ▲ ▼ ✕ ← → ↑ ↓) render, centered, on Windows, Linux and macOS and go back to them, or draw
  original icons of our own and drop the Lucide license. Ties in with "Panel header glyphs" above:
  either way the icon grows with the font and can clip in the 22x22 boxes.
- Panel section headings (Axis, Tools, Layers, Transform, Palette Tools, ...): tried bold like the import
  dialog's sections (2026-11-21); little gain, reverted. Try another way to set them apart.

### Canvas interaction (audit 2026-11-28)

Verified by reading code; none of it is tried in the app yet. Ordered by suggested priority.

- No zoom percentage for the palette preview or the reference image: `UpdateCursorStatus` covers
  the sprite and animation canvases only (`MainWindow.axaml.cs:1772`), and the status field's
  fixed sample fits one line ("Cursor: …, … | Zoom: …"). Adding the preview's would widen the
  field and shrink the status message; decide whether to widen it, shorten the label, or leave it.
- No edge auto-scroll while a selection, paint stroke or box drag is captured; the only way to
  reach past the edge is to zoom out first.
- Maybe (2026-12-06): the timeline reports nothing under the pointer; `FrameTickAt` (`Timeline.cs:194`) exists and
  `OnPointerMoved` runs only while pressed (`Timeline.cs:330`). A hover readout in the status bar
  would match the waveform. Main gain: Split Frame cuts at the tick under the pointer, which
  is invisible before the click.
- No pixel grid aid exists (checkerboard, bounds, guides and selection outlines do). Decide whether
  it belongs in View next to Bounds and Guides.

Rest of the audit found sound: zoom anchoring and clamping on the sprite, animation and preview
canvases; scroll-bar ranges, sync and disabled-at-fit; Space+drag and focus loss; per-tab views;
no camera move on Show, frame change or playback; cursors and box handles; status/empty states.

### Bug reports

- Idea: one action that gathers a bug report, so the user doesn't assemble it by hand: the three
  logs, the build from Help > About, the open files with their versions, and room for what
  happened. Open points: a zip or one text file, saved where (a picked folder or data/), what
  file paths are stripped as private, and whether the open file is attached. Not decided or built.

### Other

- Decide whether leaving a pending color change should ask before discarding it. Today, after
  Shuffle (or any slider move or color operation), clicking another swatch drops the uncommitted
  change with no prompt; only Commit keeps it. It is part of a larger question: which actions
  (swatch click, selecting another palette or sprite, switching tabs) should prompt to keep or
  discard, which should keep the change pending, and which should discard silently. Settle one
  rule for all of them.
- Audit actions that open a popup or status message when they can't run (wrong selection,
  nothing open) and make them disabled, with the reason as tooltip, like the swatch menu.
- SFF v1 character palette display (see Official tools in features.md): decide (A) draw
  sprites on 9000,0's or 0,0's palette with pal1 when the .def's .acts are loaded, as MUGEN's
  hack does, or (B) rely on the preview override; and whether an SFF opened alone looks for
  its .def. Until then old KFM and Donald show their file palettes, unlike the game.

## Not yet checked in the app

Built, but not tried by the maintainer yet.

### Shown palette in a multi-selection (2026-11-19)

- Shift+click upward from the anchor: the clicked (top) row is shown, not the range's far end.
- Ctrl+click the shown row off: the first still-selected palette is shown.
- Follow palette on, Ctrl+click another palette: the preview follows it, except it stays when the shown sprite already uses that palette (138e61c, 77412bb) and for an .act when 0,0's palette is already shown (05fef82).

### Reorder across selected palettes (2026-11-19)

- Mix of SFF and external .act palettes in one sort: one undo restores all; each shows unsaved. The external palette dirty flag was rewritten after this was listed (138e61c restores it on undo; 0a29f68 clears it on an open .act after the undo list resets), so retest this and the next item.
- No SFF open, several standalone .act files: undo clears each file's unsaved mark (with the dirty-flag changes above).
- A shorter palette in the selection is skipped and listed; the rest sort.
- "This Palette Only" with several selected: only the edited palette and its own sprites change.
- Cancel on the popup after Manual Sort: nothing changes.
- Manual sort moving index 0 with others on.

### Palette reload from disk (2026-11-17)

- Edit an open .act in another program, switch back: reloads silently; with unsaved edits here,
  asks once. Undo of the reload marks it unsaved.
  Linux 2026-11-17: all three pass when triggered by a project-tab switch (silent reload with status note, one prompt, undo marks it unsaved). Window focus as the trigger can't be tested here (no window manager); needs a human.

### Paint on true color

- Magic Wand on true color picks contiguous pixels with the same 4 bytes.
  Linux 2026-11-17: a click makes a selection (Copy turns on), but the exact pixels can't be
  judged from a screenshot; needs a human.

### SFF v1 same-palette flag read as "previous"

- `sprites_org.sff` 6001,7-11 show 6001,6's purple and 6001,13-17 show 6001,12's green.
  Linux 2026-11-17: the Palette column shows "Previous" on exactly those rows, after S4 and S5.
  The colors themselves were not looked at.
- Media Health Report on `kfm - old.sff`: "Written differently on save (no engine reads these)"
  lists only "Palette type byte: Shared (1) becomes Individual (0)"; no save popup for it;
  after Save the section is gone. A plain v1 save writes byte 32 = 0 and keeps link flags.
- In MUGEN 1.1, check old KFM's large portrait 9000,1: the source predicts .act colors there.
  Linux 2026-11-17: needs a human (no MUGEN here).

### True-color sprites and palettes

- Open a v2 file with 24/32-bit sprites: they show no palette, so 0,0 can be deleted and
  Find Unused Palettes no longer refuses because of them.
  Linux 2026-11-17: AbaddonBG_IME.sff 9000,0/9000,1 show "24-bit" with no palette, and Find
  Unused Palettes runs ("0 unused"). Deleting 0,0 was not tried (that file has no 0,0).
- Recover a crashed session that holds a true-color sprite: it comes back linked to its palette
  as before.

### Sprite depth follows its palette (MUGEN crash fix)

- Convert one palette's depth (e.g. 0,2 to 16 or 64 colors) with its sprites untouched, save, and
  check the sprites' depth bytes follow the palette. Media Health Report lists it under
  "Written differently on save", and the sprite jumps there.

### Palette links to later palettes

- Check the turned-around links' colors in Ikemen GO. Passed in the Linux sandbox: load popup, Save enabled at once (641b004; the save still asks Save/Cancel), saved file links back with the right colors. Health Report entry unchecked.


### Preferences and look

- Test palette adjustment speed on big sprites.
- Test checkerboard tile smoothing at high zoom. The old note blamed ImageBrush ignoring nearest-neighbor, but the checkerboard was reworked to follow zoom and pan (7d200700) and no ImageBrush is left, so judge it fresh.

### Sprites and palettes

- SFF v1 Replace with the image's own palette (sprites_org.sff 6001,6): 6001,7-11 switch to
  the new palette at once, the status line counts them, one Undo restores all, and save and
  reopen show the same colors. Unshared sprites after it keep theirs.
- Find Unused Palettes > Delete These Palettes: confirm text, linked palettes keep their
  colors, one undo step restores colors and the edited palette.
- Links to later sprites: open a file that has some (sprites_org.sff 6001?): load popup, Health Report section, Save enabled at once (641b004; the save still asks Save/Cancel), status line after; a second Save asks nothing.
- Undo after Sort Colors or Swap Colors with Update sprites restores the palette but not the
  sprites. Cause not yet traced; reproduce, then trace before changing code. Not reproduced on
  kfm-v2.sff (Sort Colors on 9000,1, Swap Colors on 1,1: palette and sprites both restored); try v1.
- Test hue and saturation sliders in OKLCH against HSV: zero-slider round trip, hue steadiness
  of perceived lightness, out-of-gamut colors, and the PalettePerceptualHue toggle.
- Verify multi-selection Crop covers what the removed Crop All Sprites command did
  (whole-file crop with links followed).
- SFF v1 order edits: move, add, duplicate or delete a sprite between a flagged link and the
  sprite whose palette it uses (sprites_org.sff, 6001,6 before 6001,7) — each is refused with
  the link listed. Sort already did this; check the four share the same report.
- Find Duplicate Palettes on a v1 file (kfm - old.sff, sprites_org.sff): Merge moves only runs
  that sit right after a matching run, Link is dimmed and its tip says why, and equal palettes
  elsewhere are listed under their own heading with no action. The colors look the same after
  a reload.

### Animations

- Copy Action (`Copy Action n`) is accepted as written: the action loads, saves only its Copy Action line, and the lines after it are dropped and counted as unused, matching Ikemen, which stops reading the action at that line. Undecided: whether the Animations tab should show or play the target action's frames (it shows the action as empty), and whether the lines after the Copy Action line should be kept on save for tools that ignore it.

### Sounds

- Use a popup progress dialog for very long, cancellable multi-item operations,
  following Auto Clsn2 For All's cancellable progress window. Multi-selection
  actions now show status-bar progress under the busy lock and run to completion;
  a popup is only for operations that should also be cancelable. Decide which need
  it and verify cancellation leaves their data unchanged.

## Before release

### Release audit

Unverified in the app; found by reading code and logs.

Release hygiene:

- After a publish, start it: nothing new in %AppData% or %TEMP%. Your old settings/themes in %AppData%\ikemen-media-editor
  are no longer read; copy custom themes into themes/, then delete that folder.
  When a package version changes, refresh src/Editor/third-party/ from ~/.nuget/packages.
- Load decodes every sprite and copies each one's data on open (`SffReader.ReadSprites`);
  likely behind "loading is slower than saving".

### Other

- Re-verify writers against Ikemen GO.
- Trimmed build checked (Preferences, tables, swatches, Shortcuts, sprite sheet dialog, logs/
  beside the exe). Left: whether its size (Linux exe 23.6 MB) makes compiled bindings worth doing.
- Consider round-trip tests with kfm/Donald files.
- Test stage playback with a real stage SFF.

## Notes

- If a distortion-type effect is ever added (overdrive, bitcrush,
  saturation): oversample it internally (upsample, process, resample back
  to the original rate) to cut aliasing. Not worth it for anything that
  exists now: Pitch/Speed/Tempo and linear edits gain nothing (content above
  the original Nyquist is filtered out on the way back), and Change Volume's
  clipping is better handled by a warning.
- Known, left as is (maintainer's call): turning Debug mode off clamps the
  sprite spinners, and a later edit of any one field writes all four
  spinner values (so the clamped ones too).
- Known limitation: saving a standalone .air rewrites the whole file from the
  model, so a non-action section ([BG], [Info], anything that isn't
  [Begin Action]) and the comments above it are dropped. Embedded .def saves
  keep them, since only action-block bytes are rewritten there. A .air holding
  sections is unusual — those belong in a .def — so this is left alone unless
  it bites. Fixing it means keeping the source and splicing like the .def path,
  which would give up regenerating the file from the model.
