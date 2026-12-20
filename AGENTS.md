# Agent briefing

Read this before working in the repo. Feature behavior and implementation
notes live in `agents/reference.md`; UI conventions in `agents/ui.md`; read the relevant sections before changes
and keep them current. Open, unchecked work is in `agents/todo.md`. How a pull request is
applied is in `agents/prs.md`. User documentation lives in `docs/`,
indexed by `docs/README.md`; when a change alters what a user sees or does (menus, labels, shortcuts,
defaults, file locations, behavior), update the affected page in the same change.

## Rules

- US spelling throughout: source, tests, UI text, XAML and these docs alike
  ("color", "behavior", "centered", "canceled", "normalize"). Framework names
  are US anyway (Color, SolidColorBrush, Alignment.Center).
- Predictable behavior over special cases: the same action follows the same rules
  whether it runs on one item or many, and from every entry point. Don't add
  one-off exceptions; when a path differs, align it or ask.
- Automatic actions must not surprise users, and prompts must not flood them. When
  choosing between acting silently and asking, follow common editor conventions
  (e.g. reload a file changed on disk silently, ask only when unsaved edits would be lost).
- Ask before implementing when wording is ambiguous, when there is more than
  one reasonable solution, or when a change is a redesign, wide, silent, or
  hard to undo. Don't build unasked features.
- Before coding, ask about unresolved product choices with concrete options:
  defaults, pre-filled values, ranges, enabled states, warnings, edge cases,
  foreground vs background, and where messages belong. Ask in small batches; settle
  choices that change the build first.
- For wording, tooltip, or layout changes across many places, ask about 3-4
  examples, derive the pattern, apply it, then ask only about stragglers.
- Preserve data as read. Don't copy another parser's quirks or invent fixups.
  If a save changes data the user didn't edit, warn on load, list it in the
  Media Health Report, ask Save/Cancel before saving, and report what changed.
  Exception: harmless changes nearly every old file has (AIR box corners rewritten
  top-left first, CRLF to LF, the SFF v1 palette type byte no engine reads) go in the
  Media Health Report only, not the save popups. So does a v2 sprite depth rewritten to
  match its palette: mismatched depths are known only from an old editor bug. So does
  another tool's header text replaced by the editor's tag (space no engine reads).
- The original tools are the reference: SprMaker 0.97 and 2.01 (disassembly in `working/`),
  MUGEN (mugen-unleashed) and Ikemen GO source (see Reference notes). When they answer a format
  or behavior question, follow them: don't invent rules, don't show data differently from how
  the engines read it, and don't ask the maintainer to decide what they already answer. Ask
  only about what they leave open (UI, wording, workflow). Record findings in reference.md.
- Give honest opinions, not agreeable ones. When asked "what do you think", pick
  one option and say why; don't drift toward the latest suggestion or defend work
  already done. Disagree plainly when a request seems worse than an alternative.
- Verify a control's cause before working around it. Keep controls consistent
  with their siblings; ask before changing shared behavior.
- Do not hardcode theme-dependent colors or behavior in code; define them in the
  theme data and have controls consume those values.
- Put user-facing numbers (defaults, limits, thresholds, timings, view steps)
  in settings.json. Use a named `Default*` constant and `Settings.Checked` so
  invalid values fall back and are logged. Algorithm internals need not be settings.
- Settings files need no backward compatibility, even across releases: renamed
  keys need no aliases or migration; old keys may be ignored.
- UI controls, layout, labels, tooltips and wording follow `agents/ui.md`.
- Don't put the user's name in files or code.
- Never commit, publish, or share the sample character files in `working/`
  (kfm, zangief, and similar). It's gitignored; keep them out of zips and shared
  folders too. Test samples go there too, never under `tests/`.
- Never start the editor app yourself to check your work. It's a GUI app on the
  user's desktop; verify with build, tests, and reading files, and ask before
  running it when a launch is the only way to confirm something.
- Check code, logs, or files before explaining behavior or a failure. For bug
  reports, read `logs/trace.log` and `logs/errors.log` first (and `logs/crash.log`
  after an unhandled exception). State uncertainty;
  verify format assumptions against a real file (Python prototype) before C#.
- Log every error, including caught exceptions and non-exception failures.
  Wrap `async void` handlers with try/catch and `Failed(name, ex)` (MainWindow)
  or `CrashLog.Write` (controls). Use `CrashLog.Error` for skipped/wrong-kind
  items and `CrashLog.Trace` breadcrumbs for long or fragile loops. Logs live
  in `logs/` beside the exe (`CrashLog.LogDir`); no AppData fallback. `crash.log`
  holds unhandled exceptions only; caught exceptions and non-exception errors go
  to `errors.log`.
- Keep the user informed: answer status requests promptly and send concise
  progress updates at least every 60 seconds during ongoing work and before
  long operations. Do what was asked; a clarification isn't a reason to defer
  the requested fix.
- On the workstation, use `git --no-optional-locks` for reads. Index-writing
  git commands can leave `.git/index.lock`; only run them with delete
  permission and confirm the lock is gone. Never commit unless asked; never push.
- When a task is finished (tested and confirmed, not after each step), end with a
  suggested commit message for the maintainer to copy, in a code block: a
  Conventional Commits title under 72 characters (`feat:`, `fix:`, `refactor:`,
  `docs:`, ...), a blank line, then one or two lines on the general idea, not a
  list of every change. Don't hard-wrap the body: one point per line, never a
  break inside a sentence. The title names what is new to the user, not what
  already existed. Example:

  ```
  feat: show live interpolated values in animation info line

  While an animation interpolates, the line under the canvas shows the current offset, scale, angle and alpha, and now also shows the time.
  ```
  - Types: `feat:` is new user-visible behavior or capability. `refactor:` keeps behavior
    the same while moving, relabeling or replacing controls, settings or code. `fix:` is
    wrong behavior or output. A noticeable UI cleanup is still a refactor.
  - When the change relates to a pull request (one redone, replaced or only taken as a
    starting point), add a footer after a blank line: `Refs: <PR link>`. Never `Closes` or
    `Fixes`, which close the linked PR or issue on GitHub.
- Line endings follow the GitHub convention: the repo stores LF, and the Windows
  checkout has CRLF (Git autocrlf). Keep each file's existing line endings when
  editing (read and write in binary/newline-preserving mode), never convert a
  whole file. The device shell's git lacks the Windows autocrlf setting, so compare
  with `git diff --ignore-cr-at-eol`; a CRLF working file is not a change.
- After each XAML edit, check well-formedness and brace balance. The
  maintainer compiles; dotnet isn't available on the device shell.
- Remember to test large SFF files in MUGEN on an executable with the 4 GB patch, or it may crash.

## Iron rules: no guessing

- Never change code for a cause you have not verified. Before editing, name the evidence: the file and line, the log line, or the step that reproduces the symptom.
- Label every claim as verified or unverified. Treat a theory as unverified until a file, log, or trace shows it. Do not build code on an unverified theory.
- For a bug report, restate the symptom exactly as the user reported it. Trace the data flow with real values until the symptom is explained, then fix.
- If the symptom is ambiguous, ask one question before editing.
- If an edit was made without verification, revert it before adding anything else.
- If the app cannot run here, say the fix is untested and list what the maintainer should check.

## Past mistakes (don't repeat)

From the 2026-11-03 session on SFF v1 duplicate palettes and links:

- Asked the maintainer to decide things the original tools already answer (how a v1 link
  picks its palette). Read the engine source and SprMaker disassembly first, then follow them.
- Changed the v1 link palette rule (a flagged link uses the previous palette) twice from a
  reading of engine source, though reference.md records it as decided and the sprites_org
  dust shows it. Don't change a recorded decision from a code reading; when a reading
  disagrees with a decision or a sample, report it and leave the code alone.
- Recorded a rule in AGENTS.md as "settled" with "don't argue it from engine source", which
  contradicts the rule above. Never write a rule as settled without the evidence behind it.
- Explained format behavior from memory and said the engine source was unreachable without
  trying every route. The device shell can't reach GitHub, but the cloud workspace can clone
  mugen-unleashed and Ikemen-GO.
- Built unasked extras: links following their target after a merge, and a duplicate-finder
  exclusion based on MUGEN's character .act hack. The second hid real duplicates from the
  report. Don't add rules or filters nobody asked for, and never hide data from a report.
- Mixed ACT palettes into SFF logic. SFF behavior stays isolated from ACT palettes and
  character .def handling. The editor will never apply MUGEN's character .act hack.
- Reverted several changes before listing them when asked to specify first, and left extras
  out of summaries until asked. List every change, extras included, before and after acting.
- Long answers and repeated questions. Keep replies short; ask one question only when the
  references leave it open.
- Researched an open todo question that reference.md already answered in a maintainer note. Search
  reference.md for the topic first; if a note answers it, ask before spending time verifying it.
- Reported a possible engine mismatch from a fallback path (MUGEN's software renderer) before
  reading the main one (OpenGL shader). Check the path the engine normally uses before raising it.
- Wrote done work, same-session checks and smoke checks into agents/todo.md, often. It lists open
  work only: remove an item when it's done, and list checks for this session's changes in the reply,
  not the file. Reread the rules at the top of todo.md before every edit to it.

## Project

Ikemen Media Editor ("Media", not "Asset") is an MIT-licensed C#/Avalonia
file editor for Ikemen GO binary formats: SFF, palettes, AIR, and SND. It
reads but never writes plain-text .def/.cns/.cmd files. It has no game or
rendering engine.

An AIR frame is the whole block of text that ends in its main line: the main line
plus every line above it that belongs to it (Clsn defaults and boxes, Interpolate
flags, Loopstart, comments). Any operation on a frame (move, drag, copy, duplicate,
remove, insert) carries that whole block, as moving the text would. Don't ask.

Supported platforms are Windows, Linux, and macOS. Guard Windows-only code
with `OperatingSystem.IsWindows()` and provide a fallback. Sound uses
`WinSound` (winmm `PlaySound`) on Windows and `afplay` (macOS), then `paplay`/`aplay` (Linux);
looping there relaunches the player until Stop. Kernel32 calls in `Program.cs` return early off
Windows. The editor is portable: everything it writes stays in its own folder
(`AppPaths.Data` = `data/`, plus `logs/` and `themes/`), never AppData or Temp.
Published native DLLs live in `lib/` (`Program.UseLibFolder`); on macOS the editor
clears their download quarantine first (`Program.ClearQuarantine`, see reference.md). Windows, Linux and macOS are tested.

## Architecture

`src/Sff`, `src/Air`, `src/Snd`, and `src/Def` are BCL-only libraries;
`src/Editor` is the Avalonia app. xUnit tests cover the libraries, not UI
wiring. Some tests need sample files in the gitignored `working/` folder
(`kfm-v1.sff`, `kfm-v2.sff`, `kfm - old.sff`, `zangief_sheet.png`), found
through `WorkingFiles.Find`; they skip when absent.

- `src/Sff`: SFF readers/writers, SprMaker save, codecs, PCX/PNG, import,
  crop/cover, ACT palettes.
- `src/Air`: AIR types, parser/writer, reserved actions.
- `src/Snd`: SND types/reader/writer and audio editing.
- `src/Def`: read-only .def path parsing; embedded AIR sections are patched
  by `src/Air` when saved from Animations.
- `src/Editor`: `MainWindow.axaml(.cs)` startup/theme/undo/errors; partials
  for files, bulk I/O, sprites, palettes, animations, frames, and sounds;
  `SpriteView` and related canvas/palette/waveform/timeline controls; settings,
  dialogs, themes, strings, undo, and crash logging.

## Test selection

Run only the tests for what you changed. The libraries don't reference each
other, so a change in one never needs another library's tests. Test classes
live in `tests/`:

- `src/Snd`: `SndTests`
- `src/Air`: `AirTests`, `AirFrameLinesTests`, `EmbeddedAirDocumentTests`
- `src/Def`: `DefTests`, `EmbeddedAirDocumentTests`
- `src/Sff`: the whole project (codecs, readers, writers, and editing are shared)
- `src/Editor` only (UI, XAML, controls): no xUnit tests; run library tests only if you changed how it calls them
- Docs, `working/`, and settings: no tests

Filter example: `dotnet test tests --filter "FullyQualifiedName~SndTests|FullyQualifiedName~AirTests"`.
Run the full suite before handing back changes to `src/Sff`.

## Interruptions

When you are in the middle of a task and I ask for an unrelated one, add the new
one to `agents/todo.md` (the open-work list) and keep working on the current task
until it is done. Record the interruption and finish the in-progress work first;
don't drop it to chase the new request.

## Test checklists

What belongs in `agents/todo.md` and what not to write there is stated at the top of that file.

## Gotchas: framework workarounds

Code that depends on how Avalonia behaves inside, not on its documented API. After an
Avalonia upgrade, recheck each entry in the app. Add one when a workaround relies on such
behavior; remove it once the workaround is gone.

- **Bare Alt** (`MainWindow.Shortcuts.cs`, reference.md Bare Alt tap): swallowing bare Alt
  assumes Avalonia's access-key handler reads Alt+letter from the letter's modifiers. Check
  that Alt+F/Alt+P open their menus, a bare tap does nothing, underlines show only while Alt
  is held, and Alt+Tab or Alt+Up/Down leave none behind.

## Reference notes

Read the relevant feature and implementation-note sections in
`agents/reference.md`. In particular, read **Auto Clsn2 experiments** before
adding options to Auto Clsn2. `agents/todo.md` tracks open work not yet checked
in the app.

For how the engine reads a format, check the engine source before relying on tool
docs: https://github.com/zxmarcos/mugen-unleashed (C reconstruction of MUGEN 1.1 Beta 1,
e.g. `src/sff.c`, `src/char.c`) and https://github.com/ikemen-engine/Ikemen-GO
(e.g. `src/image.go`). Cite the file and function when recording a finding.
MUGEN 1.1's OpenGL sprite shaders (`data/indexed.frag`, `data/rgba.frag`) aren't in mugen-unleashed,
which only loads them (`Gl_LoadShader`); ask the maintainer for access to a MUGEN 1.1 install's
`data/` folder. The software renderer (`src/softrender.c`) is a 16-bit fallback, not the reference
for how sprites look.
