# UI conventions

## Source

The one UI reference is the IntelliJ Platform UI Guidelines (JetBrains):
https://plugins.jetbrains.com/docs/intellij/ui-guidelines-welcome.html
Each page has a Markdown copy (add `.md` to the URL) and the index is at
https://plugins.jetbrains.com/docs/intellij/llms.txt

It fits this editor: dense, cross-platform tool dialogs. Don't mix in other guidelines
(Windows, macOS, GNOME); when JetBrains is silent, use the editor's own rules below, then
what existing dialogs do. Ask only what all of these leave open.

The guideline wins over the editor's own rules, which grew as it was built. When a rule here
conflicts with it, follow the guideline in new work, list the conflict under "Not yet
migrated", and ask before changing existing dialogs across the app.

Cite the page when a guideline settles a question.

## From the guidelines

Controls (https://plugins.jetbrains.com/docs/intellij/radio-button.html,
https://plugins.jetbrains.com/docs/intellij/checkbox.html)
- Radio buttons: one choice from 2-4 options. Consider a dropdown for more than 5 options,
  long labels, little space, a rarely used setting, or when the group holds other dropdowns.
- Checkbox: a yes/no choice, or several picks in a group. If the unchecked meaning isn't
  clear from the label, use two radio buttons instead.
- Start a radio group with a group label ending in a colon. If the group can be turned on or
  off, a checkbox or radio button serves as its label.
- Match the control to the job: a button invokes an action, a checkbox is an on/off for one
  setting or a whole section (the Layers header), and a one-of-N choice is a radio group or a
  segmented control (Bottom/Top).

Labels (radio button, checkbox and other control labels)
- Sentence capitalization, no ending punctuation, imperative verbs, no negation, short.
- A label may wrap to two lines; avoid longer.

Layout (https://plugins.jetbrains.com/docs/intellij/layout.html)
- Put independent checkboxes and radio groups on separate lines.
- Dependent controls: align them with the label text of their checkbox or radio button, or
  with the left edge of the input box of a labeled input.
- 2-3 related controls may share one line if each takes up to 30 characters
  ("Use an existing palette: [dropdown]"). Otherwise put them on separate lines.
- Align the input boxes of neighboring labeled inputs only.
- Don't arrange buttons or links in several columns.

Capitalization (https://plugins.jetbrains.com/docs/intellij/capitalization.html)
- Title Case: actions in buttons, menus and tooltips; headers of tables, popups, message
  boxes and dialogs; headers of control groups (section headings).
  Capitalize the first and last words and all between except articles, and, or, but, and
  prepositions of four or fewer letters ("Save like SprMaker").
- Sentence case: control labels; items in dropdowns, lists, trees and tables; links; body
  text of tooltips, errors, status lines and instructions.

Punctuation (https://plugins.jetbrains.com/docs/intellij/punctuation.html)
- Colon after labels of inputs and of radio button / checkbox groups ("Group:"). No colon
  when the label and the input's text form a phrase.
- Ellipsis "…" (one character) on actions that open a dialog asking for input, on verbs for
  ongoing work ("Loading…"), and on truncated text. Not on immediate actions.
- No period after a single sentence; periods after each sentence when there are several.
- Avoid contractions, except "Don't … again". No exclamation marks. Question marks only in
  confirmation alerts. Quote names with straight single quotes ('kfm.sff'), never double.

## Editor rules (where the guidelines are silent)

- Keep dialog drift low: a dialog shows the same controls from one use to the next. Prefer
  disabling a control that doesn't apply (with a tooltip saying why) over hiding it.
- Tooltips: keep them concise. Say what the control does and any distinction that
  matters. Don't repeat the label or explain units, ranges, format quirks,
  undo, or selection caveats. Explain all dropdown options or none; usually
  none. Put shared behavior on the shared control.
  Icon-only buttons (✕, +, float, collapse) get a short command with no period, as
  their missing label ("Close tab", "Float panel"). Labeled buttons get a "Does X"
  sentence, with no period when it is the only one. Interaction hints on cells and grids stay imperative ("Double-click to …").
  Tooltips also show on disabled controls (App.axaml), so a grayed-out control still
  explains itself. When the reason it's disabled isn't obvious (not just "nothing is
  open"), say why, e.g. by switching the tip while disabled ("Available for
  true-color sprites only.").
- Actions that can't run: disable them when the reason is easy to see from the selection or the
  open file (nothing open, too few items selected, wrong kind of palette, SFF version, a sound the list
  marks `unreadable`), with the reason as the tooltip. When the reason is state the user can't see (a
  sprite's pixels, link or inherited palette) or only shows after a choice, keep the action enabled and
  explain in a popup when it's used. The status bar reports what happened, not what didn't: results,
  counts and partial successes ("Sorted 10, skipped 2"); list skipped items in a popup when the user
  needs them. Repeated or continuous input (nudge keys, drags, held shortcuts) never pops up: at a limit
  it clamps quietly. A non-modal toast inside the window (GNOME HIG, Dialogs; KDE HIG, Communicating
  status changes) could later replace popups for minor refusals; the editor has none yet. Sources:
  Microsoft: status bars are easy to overlook and must not carry crucial information
  (https://learn.microsoft.com/en-us/windows/win32/uxguide/ctrl-status-bars); Visual Studio: the status
  bar is not used alone
  (https://learn.microsoft.com/en-us/visualstudio/extensibility/ux-guidelines/notifications-and-progress-for-visual-studio);
  Microsoft: disable only when users can easily deduce why
  (https://learn.microsoft.com/en-au/windows/win32/uxguide/top-violations, "Reconsider disabled
  controls"); Nielsen Norman Group: use disabled controls sparingly and explain why
  (https://www.nngroup.com/videos/why-disabled-buttons-hurt-ux-and-how-to-fix-them/).
- Popup wording (Windows UX Guide, Error Messages, https://learn.microsoft.com/windows/win32/uxguide/mess-error):
  the title names the command or feature the popup came from ("Link Sprite", "Export All With Manifest"),
  never the problem; the message states the problem in plain words, then the cause or fix. Problems use
  `Dialogs.ShowError` (Close button); OK (`ShowMessage`) is for information only.
- Content that doesn't fit: every control must be visible at the default window size, Font and Button
  scale and panel widths. Below that, content scrolls in a `ScrollStrip` (`ScrollStrip.cs`), whose
  scroll bar sits in its own strip beside the content, so it never covers controls. The bar exists only
  while the content overflows, so the default look doesn't change, and auto-hides to a thin line that
  widens on hover like other scroll bars (settings.json `ScrollBarsAutoHide` applies). The window keeps a
  minimum width for the menu bar (`FitMinWidthToMenu`). Decided by the maintainer 2026-12-20.
  - Control rows scroll sideways, bar underneath: both onion skin rows and the Animations playback row.
  - Side panels scroll up and down, bar on the right, and shrink first: star rows and the swatch (down
    to its smallest cells, `PaletteView.MinWhenUnbounded`) give up space before the panel scrolls.
    Microsoft: "set minimum resizable element sizes to their smallest functional sizes"
    (https://learn.microsoft.com/en-au/windows/win32/uxguide/top-violations). Sprite Tools uses it; the
    Paint Tools body predates it and still uses a plain ScrollViewer.
  - Sources: Microsoft, "When there is more UI content to show than you can fit in an area, use a
    scroll viewer control", and keep its overlay bar off interactive content
    (https://learn.microsoft.com/en-us/windows/apps/design/controls/scroll-controls); IntelliJ's own
    editor tabs can scroll when they don't fit (https://www.jetbrains.com/help/idea/settings-editor-tabs.html).
  - Departs from JetBrains' Toolbar rule (https://plugins.jetbrains.com/docs/intellij/toolbar.html),
    which hides what doesn't fit under a chevron: a » button at the end of the row that opens a popup
    with the hidden items. Avalonia's built-in controls seem to have no toolbar with overflow (not
    checked), and these rows hold live controls (number boxes, sliders) a popup would have to take in
    and give back.
  - Tried and rejected 2026-12-20: the plain ScrollViewer's overlay bar (drawn over the controls) and
    wrapping groups onto new lines. PR 10 (https://github.com/potsmugen/ikemen-media-editor/pull/10)
    had the bar below but copied its sync code into each row; `ScrollStrip` holds it once.
- Icon-only buttons draw a Lucide line icon (`Icons.cs`, shown by `IconView`), not a Unicode symbol:
  symbol fonts differ by OS and don't sit centered. Take new icons from Lucide, copy the path data into
  `Icons.cs`, and keep `third-party/Lucide-LICENSE.txt` current.
- Dialog and popup titles use Title Case ("Global Shared Palette"); so do panel headers and
  section headings. Field labels use sentence case. (Matches the guidelines.)
- Dependent options are disabled until their parent option is chosen, never hidden.
- A dialog whose only setting is one list of options keeps radios even above 4 (Sort Boxes,
  Blend, Palette Format): nothing competes with them and a dropdown would hide the choices.
- Exception: a choice that switches between whole sets of settings (a style or mode, such as
  the Background style in Preferences) shows only the set that applies.

## Not yet migrated

Existing UI that predates the guideline. Follow the guideline in new work; ask before
changing these across the app:
- Field labels without a colon: migrated 2026-11-27 in the dialogs and Preferences. Check any
  label added since, and labels set by callers.
- "…" on actions that open an input dialog: done 2026-11-27 for the menu bar and panel buttons in
  MainWindow.axaml and the splash, and 2026-12-27 for context menus and buttons inside dialogs.
- Tooltip periods, contractions in messages and status text, and double quotes in user-visible
  messages were migrated 2026-11-27 (log lines and file text were left alone).
- Radio groups with no group label, and groups of 5 or more outside single-setting dialogs.
