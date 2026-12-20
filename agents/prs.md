# Applying pull requests

The project takes issue reports first; a PR is a patch to evaluate, not a review
queue. What usually arrives is one PR with several commits, sometimes a handful of
related PRs in one sitting.

## Reviewing

- Review the commits, not the PR as one block. Each commit should stand on its
  own; a PR that mixes unrelated fixes is one to push back on, and so is one
  commit that fixes something and also changes behavior.
- Ask what a patch changes for a user who never hit the fault. A fix that also
  moves a filter, adds a scroll bar or restyles a control has a redesign in it;
  that part needs its own commit and its own decision, not a bug-report subject.
- Read the body for overlap notes ("this conflicts with #N") and for what was
  tested. A layout change cannot be checked by a build; it needs eyes.
- Decide what to keep before touching the branch. Dropping a commit later is cheap;
  accepting a fragile one is not.

## Applying

- Check where the branch was cut before applying anything. A patch cut from an
  old branch merges cleanly and still deletes recent work: one commit here
  brought back old menu access keys, dropped Help > User Guide and reset four
  panel widths, with no conflict to warn about. See that the PR contains the
  latest commits of the target branch, or read the patch for removals unrelated
  to its subject.
- Apply locally as cherry-picks, one per commit, in order. Do not merge.
- The contributor stays the author; the maintainer is the committer.
- Strip AI co-author trailers (`Co-Authored-By: Claude …`) from the messages. The
  history should show a reviewed patch, not an agent's output. Never squash the
  work into the maintainer's name: the author field is the credit.
- Build after the batch, not after each commit.

## Conflicts

- `agents/reference.md` conflicts are normal: each commit adds its entry there.
  Keep both entries and merge any shared sentence once.
- When a commit restructures a control (for example swapping a body `Grid` for a
  `ScrollViewer`) and resolving it means taking that file from the PR, the earlier
  commits' changes to that file are gone. Re-apply them and check each one.
- Keep local layout choices (panel widths, saved sizes) over the PR's older values.

## Verification

- Build and run the library tests. UI layout has no xUnit coverage and cannot get
  any; the visual pass at 75/100/150/200% and narrow panels is the maintainer's.
- Add xUnit tests only for pure logic (range/format math, settings checks). Do not
  invent tests for layout.
- Keep the `reference.md` entry the PR needs; update `docs/` if a user-visible
  label, shortcut or default changes.

## Trimming

- A fix should not be more complicated than the problem. When the reliable fix is
  bigger than the symptom, drop that commit, record what it was for and how to redo
  it in `agents/todo.md`, and say so when the batch lands.
- Keep a patch whose only problem is a couple of lines: correct it in the same
  batch with one follow-up commit instead of dropping it. Drop it when the
  approach itself is wrong, when the correction means rewriting the patch, or
  when it changes behavior that wasn't asked for.
- Watch for framework coupling that fails silently, such as finding theme template
  parts by structure. Prefer resources and styles; if a template workaround is
  unavoidable, add it to the Gotchas section of `AGENTS.md`.

## Several PRs at once

- Treat them as one batch: `git fetch origin pull/N/head:refs/pr/N` and apply in a
  sensible order. Say so if it would be easier as fewer PRs, but do not stall on
  the request.
- Closing a PR does not delete its commits; `refs/pull/N/head` and the fork keep
  them, so deferred work stays recoverable.

## Finishing

- Pushing `main` cuts a release, so apply locally and push when a release is wanted.
- Close each PR once the work is in, with one short message saying it was applied.
  Do not promise a merge or a credit line; the author field already does that.
