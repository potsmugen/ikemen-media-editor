using System.Globalization;
using Air;
using Avalonia.Interactivity;

namespace Editor;

public partial class MainWindow
{
    /// <summary>One action another tab offers, with the name its list shows when it has no comment.</summary>
    private sealed record ActionImportItem(AnimationAction Action, string? SuggestedName);

    /// <summary>Other tabs with actions, in tab order: what Animations > Import from Project can read from.</summary>
    private List<Document> ActionImportSources() =>
        _docs.Where(d => !ReferenceEquals(d, _doc) && d.Air is { Actions.Count: > 0 }).ToList();

    /// <summary>
    /// Animations > Import from Project: copies the checked actions of another tab after the selected
    /// action, in that tab's order. Actions are text: each is written as Export Actions writes it and
    /// read back, and the sprites it names are left alone. Taken numbers ask once (Skip, Keep both,
    /// Overwrite); overwritten actions keep their place. One undo step; the imported actions end up selected.
    /// </summary>
    private async void OnImportActionsFromProject(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_air is not { } air) return;
            var docs = ActionImportSources();
            if (docs.Count == 0) return;

            var sources = docs.Select(d => new ImportSource<ActionImportItem>(DocumentLabel(d),
                d.Air!.Actions.Select(a => new ActionImportItem(a, d.AirShowsSuggestedNames ? ReservedActions.Name(a.Number) : null)).ToList())).ToList();
            static string Comment(ActionImportItem item) =>
                item.Action.Comments.Count > 0 ? item.Action.Comments[0] : item.SuggestedName is { } s ? $"[{s}]" : "";
            // The action list's filter rule, with each source's own suggested names
            static bool Matches(ActionImportItem item, string text) =>
                item.Action.Number.ToString(CultureInfo.InvariantCulture).StartsWith(text, StringComparison.OrdinalIgnoreCase)
                || (item.Action.Comments.Count > 0 && item.Action.Comments[0].Contains(text, StringComparison.OrdinalIgnoreCase))
                || (item.SuggestedName is { } s && s.Contains(text, StringComparison.OrdinalIgnoreCase));
            var pick = await Dialogs.PromptImportFromProject(this, "Import Actions from Project", "actions", sources,
                ["Number", "Comment"], item => [item.Action.Number.ToString(CultureInfo.InvariantCulture), Comment(item)],
                Matches, "Filter, e.g. 200 or punch", leftAligned: [false, true]);
            if (pick is null || !ReferenceEquals(_air, air)) return;
            string sourceName = sources[pick.Source].Label;

            // Actions have no group: number them as group 0
            var keys = pick.Items.Select(item => (Group: 0, Index: item.Action.Number)).ToList();
            var existing = air.Actions.Select(a => (Group: 0, Index: a.Number)).ToList();
            var choice = ImportConflictChoice.Skip;
            var clashes = ProjectImport.Clashes(keys, existing);
            if (clashes.Count > 0)
            {
                if (await Dialogs.PromptImportConflicts(this, "action", "actions",
                        clashes.Select(k => k.Index.ToString(CultureInfo.InvariantCulture)).ToList(), grouped: false) is not { } chosen)
                    return;
                if (!ReferenceEquals(_air, air)) return;
                choice = chosen;
            }

            // Action numbers are 32-bit, unlike sprite and sound numbers
            var steps = ProjectImport.Plan(keys, existing, choice, int.MaxValue);
            var before = air.Actions.ToList();
            var after = before.ToList();
            int at = _action is { } cur && after.IndexOf(cur) is var ci and >= 0 ? ci + 1 : after.Count;
            var imported = new List<AnimationAction>();
            var skipped = new List<string>();
            int replaced = 0;
            for (int k = 0; k < steps.Count; k++)
            {
                var step = steps[k];
                var src = pick.Items[k].Action;
                if (step.Kind == ProjectImport.StepKind.Skip)
                {
                    string why = step.GroupFull ? "no free number left" : step.Repeated ? "its number repeats in the import" : "number already used";
                    skipped.Add($"Action {src.Number} ({why})");
                    CrashLog.Error("OnImportActionsFromProject", $"action {src.Number} from {sourceName} skipped: {why}");
                    continue;
                }
                // A copy through the saved text, so the two tabs never share frames or boxes
                var copies = AirParser.Parse(AirWriter.WriteAction(src)).Actions;
                if (copies.Count != 1)
                {
                    skipped.Add($"Action {src.Number} (could not be copied)");
                    CrashLog.Error("OnImportActionsFromProject", $"action {src.Number} from {sourceName} read back as {copies.Count} actions");
                    continue;
                }
                var copy = copies[0];
                copy.Number = step.Index;
                if (step.Kind == ProjectImport.StepKind.Overwrite)
                {
                    int there = after.FindIndex(a => a.Number == step.Index);
                    after[there] = copy; // overwritten actions keep their place
                    replaced++;
                }
                else
                {
                    after.Insert(at++, copy);
                }
                imported.Add(copy);
            }

            if (imported.Count == 0)
            {
                StatusText.Text = $"No actions imported, skipped {skipped.Count} (see errors.log).";
                ShowSkipped("Import Actions from Project", skipped);
                return;
            }

            void Apply(List<AnimationAction> order)
            {
                int was = _action is { } current ? air.Actions.IndexOf(current) : -1;
                air.Actions = [.. order];
                RebuildActionList();
                // An overwritten or undo-removed action would otherwise stay on screen
                // and take frame edits that never reach the file.
                if (_action is not null && !air.Actions.Contains(_action))
                {
                    _action = null;
                    if (air.Actions.Count > 0) SelectAction(air.Actions[Math.Clamp(was, 0, air.Actions.Count - 1)]);
                    else UpdateFrameButtons();
                }
            }
            _undo.Do(imported.Count == 1 ? "import action" : "import actions", () => Apply(after), () => Apply(before));
            SelectActions(imported);
            MarkAirDirty();

            string summary = imported.Count == 1 ? "Imported 1 action" : $"Imported {imported.Count} actions";
            summary += $" from {sourceName}";
            if (replaced > 0) summary += $", replacing {Plural(replaced, "existing action", "existing actions")}";
            if (skipped.Count > 0) summary += $", skipped {skipped.Count} (see errors.log)";
            StatusText.Text = summary + ".";
            CrashLog.Trace($"[actions] imported {imported.Count} from {sourceName} ({choice}): {string.Join(", ", imported.Select(a => a.Number))}");
            ShowSkipped("Import Actions from Project", skipped);
        }
        catch (Exception ex)
        {
            await Failed("OnImportActionsFromProject", ex);
        }
    }
}
