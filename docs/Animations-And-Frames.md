# Animations and frames

## Find an action's source

- A character's `.air` named by `[Files] anim=` is the source, even when the `.def` also contains `[Begin Action]` blocks.
- A common FX package uses the file named by `air=` when it is there, else its embedded blocks; a stage uses its embedded blocks.

The Action List shows **Number** and **Comment**, and the filter box matches the start of a number or text inside a comment.
**Animations > Apply Suggested Names to All Actions** fills in the standard name where an action has no comment; the names are edited under **Settings > Suggested Action Names**.

## Move a whole frame block

A frame is a main line plus every line above it that belongs to it: Clsn box and default lines, `Loopstart`, `Interpolate` flags and comments.
Every operation on a frame — move, drag, copy, duplicate, insert, remove — carries that whole block, which is why moving a frame can carry a Clsn default along and removing one removes its comments too.

## Edit the frame line

The main line holds the sprite's group and number, X and Y offset, display time, flip flags, blend mode and, in Ikemen GO files, scale and angle.
Click a cell in **Table** view to edit it (Enter confirms, Escape cancels, Tab moves on); **Text** view edits the same action as written text, reparsing on commit.

- **Time** is in ticks (60 per second); `-1` holds the frame until interrupted, valid in the file format only on the last frame.
- **Off X** and **Off Y** move the sprite relative to its axis.
- A blank **Blend**, **Scale** or **Angle** cell is the default value.

## Give a frame collision boxes

**Clsn1** attacks, **Clsn2** hurts.
Boxes use the sprite's coordinates with the axis as origin and Y down, so above the axis is negative.

A frame owns its boxes or inherits a default:

- A `Clsn…Default:` line declares boxes for the frame below it and the ones after, until another default replaces them.
- A frame with no boxes of its own shows the inherited ones; editing one on an inheriting frame makes it own boxes, while editing on the declaring frame edits the default itself.
- **Toggle Default** turns a frame's own boxes into a default (again on a declaring frame: own copy, declaration removed).
- Deleting a frame's last own box returns it to the default; deleting a default's last box removes the declaration.

Own and inherited boxes draw in different colors, set under **Settings > Preferences…** > Clsn.

## Set the loop point and interpolation

**Loopstart** marks where the action loops back to (without one, from the first frame).
**Interpolate** flags smooth offset, scale, angle or blend into the next frame, each set separately.
**Special Flags…** sets Loopstart for one frame and Interpolate for the selected frames; with several selected Loopstart is unavailable, since an action has one loop point.
During playback the line under the canvas adds interpolated offset, scale, angle and alpha to the frame and time readout.

On the timeline, a click jumps to a frame's start and a drag past a short distance pauses and scrubs to the tick; right-click **Split Frame** cuts the frame under the pointer after the ticks already played. While the pointer is over the timeline, the status bar shows the frame and tick under it ("Frame 3, tick 4 of 10"), which is where Split Frame would cut.

## Act on several frames at once

Ctrl+click toggles and Shift+click ranges in the Action List and Frames table; Ctrl+A selects every row of the focused list.
Remove, duplicate, move, box creation and deletion, Auto Clsn, Sort Boxes, Copy from Onion Skin and Paste All Clsn act on the whole selection as one undo step, and insert adds after the last selected frame.
Adding one box and Copy All Clsn need a single frame.
**Duplicate Action** copies an action under a new number with frames, comments, defaults and loop point.

## Import, export and save actions

**Export…** under the Action List writes the selected actions (or the current one) as plain `.air` text; sprites stay referenced by group and number, so the target sprite file must already have them.
**Import…** asks skip or overwrite for existing numbers, then **After Last Action** or **In Number Order** for the rest, as one undo step.
**Animations > Import from Project…** copies actions from another open tab after the selected action. Pick the tab and check the actions (the filter works as in the list). Sprites stay referenced by group and number, as with **Import…**. If some numbers are already used, the editor asks once: **Skip**, **Keep Both** (the imported action takes the next free number after its own) or **Overwrite** (it takes the existing action's place).

**Animations > Save** writes the `.air` file, or rewrites only the action blocks in a `.def`.
A save first reports changes it would make with no edits of yours (recounting boxes, converting encoding) and asks; when the file changed on disk it asks before overwriting — see [Troubleshooting](Troubleshooting.md).

**Export Animation…** writes one looping pass as WebP (default) or GIF, with **Draw background** making the canvas background part of it; the format carries over for the session.

## Generate Clsn boxes with Auto Clsn

Auto Clsn covers a sprite's visible pixels with simple rectangles: a starting point to adjust by hand, not move shapes.

**Auto Clsn…** in the Frames panel edits one frame, or every selected frame as one step.
Its dialog asks **Kind** (Clsn1 or Clsn2, opening on Clsn2), **Boxes** (default 3, remembered for the session) and **Layout** (**Stacked** bands across rows, **Side by side** columns, **Auto** whichever wastes less).
**Generate** replaces only that kind, including a declared default of that kind on the frame, and fails with a message when the frame has no sprite (`-1`) or no visible pixels.

**Animations > Auto Clsn2 For All…** replaces Clsn2 on every frame of every action, always Clsn2.
**Skip frames without Clsn2** limits it to frames with their own hurt boxes or a declared default; a confirm names the frame and action counts, Cancel changes nothing, frames with missing or empty sprites keep their boxes (counted in the status bar), and the run is one undo step.

Boxes follow the sprite as drawn — flip, scale, angle and frame offset applied, axis as origin.
In 32-bit sprites, pixels with alpha below 32 count as transparent (the `AutoBoxesAlphaThreshold` key under `Animations` in the settings file).
Then drag boxes to move or resize them, use **Add Clsn1**/**Add Clsn2**/**Delete Box**, **Sort Boxes For All…** to fix counts and numbering across the file, and **Copy from Onion Skin** or **Paste All Clsn** (selected frames) to reuse boxes instead of generating twice.
