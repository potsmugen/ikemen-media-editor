using System.Globalization;
using Avalonia.Interactivity;
using Snd;

namespace Editor;

public partial class MainWindow
{
    /// <summary>Other tabs with sounds, in tab order: what Sounds > Import from Project can read from.</summary>
    private List<Document> SoundImportSources() =>
        _docs.Where(d => !ReferenceEquals(d, _doc) && d.Snd is { Sounds.Count: > 0 }).ToList();

    /// <summary>
    /// Sounds > Import from Project: copies the checked sounds of another tab after the selected
    /// sound, in that tab's order. Taken numbers ask once (Skip, Keep both, Overwrite); overwritten
    /// sounds keep their place. One undo step; the imported sounds end up selected.
    /// </summary>
    private async void OnImportSoundsFromProject(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_snd is null || !await ResolvePendingSoundEditsBeforeSwitch()) return;
            var file = _snd;
            var docs = SoundImportSources();
            if (docs.Count == 0) return;

            var sources = docs.Select(d => new ImportSource<SoundEntry>(DocumentLabel(d), d.Snd!.Sounds.ToList())).ToList();
            static string[] Cells(SoundEntry s) =>
            [
                s.Group.ToString(CultureInfo.InvariantCulture),
                s.Index.ToString(CultureInfo.InvariantCulture),
                s.Problem is not null ? "unreadable" : $"{s.Duration.TotalSeconds:0.00}s",
                SoundRow.RateTextFor(s),
            ];
            var pick = await Dialogs.PromptImportFromProject(this, "Import Sounds from Project", "sounds", sources,
                ["Group", "Number", "Duration", "Rate"], Cells, MatchesSound, "Filter, e.g. 0 or 0,1");
            if (pick is null || !ReferenceEquals(_snd, file)) return;
            string sourceName = sources[pick.Source].Label;

            var keys = pick.Items.Select(s => (s.Group, s.Index)).ToList();
            var existing = file.Sounds.Select(s => (s.Group, s.Index)).ToList();
            var choice = ImportConflictChoice.Skip;
            var clashes = ProjectImport.Clashes(keys, existing);
            if (clashes.Count > 0)
            {
                if (await Dialogs.PromptImportConflicts(this, "sound", "sounds", clashes.Select(k => $"{k.Group},{k.Index}").ToList()) is not { } chosen)
                    return;
                if (!ReferenceEquals(_snd, file)) return;
                choice = chosen;
            }

            var steps = ProjectImport.Plan(keys, existing, choice);
            var before = file.Sounds.ToList();
            var after = before.ToList();
            int at = CurrentSound is { } cur ? after.IndexOf(cur) + 1 : after.Count;
            var imported = new List<SoundEntry>();
            var skipped = new List<string>();
            int replaced = 0;
            for (int k = 0; k < steps.Count; k++)
            {
                var step = steps[k];
                var src = pick.Items[k];
                if (step.Kind == ProjectImport.StepKind.Skip)
                {
                    string why = step.GroupFull ? "no free number left in its group" : "number already used";
                    skipped.Add($"Sound {src.Group},{src.Index} ({why})");
                    CrashLog.Error("OnImportSoundsFromProject", $"sound {src.Group},{src.Index} from {sourceName} skipped: {why}");
                    continue;
                }
                // Data is shared, not copied: sound edits always replace the array, never change it
                var entry = new SoundEntry { Group = step.Group, Index = step.Index, Data = src.Data };
                SndReader.Describe(entry);
                if (step.Kind == ProjectImport.StepKind.Overwrite)
                {
                    int there = after.FindIndex(s => s.Group == step.Group && s.Index == step.Index);
                    after[there] = entry; // overwritten sounds keep their place
                    imported.Remove(imported.FirstOrDefault(s => s.Group == step.Group && s.Index == step.Index)!);
                    replaced++;
                }
                else
                {
                    after.Insert(at++, entry);
                }
                imported.Add(entry);
            }

            if (imported.Count == 0)
            {
                StatusText.Text = $"No sounds imported, skipped {skipped.Count} (see errors.log).";
                ShowSkipped("Import Sounds from Project", skipped);
                return;
            }

            void Apply(List<SoundEntry> order)
            {
                file.Sounds.Clear();
                file.Sounds.AddRange(order);
                AfterSoundEdit();
            }
            _undo.Do(imported.Count == 1 ? "import sound" : "import sounds", () => Apply(after), () => Apply(before));
            MarkSndDirty();
            SelectSounds(imported);

            string summary = imported.Count == 1 ? "Imported 1 sound" : $"Imported {imported.Count} sounds";
            summary += $" from {sourceName}";
            if (replaced > 0) summary += $", replacing {Plural(replaced, "existing sound", "existing sounds")}";
            if (skipped.Count > 0) summary += $", skipped {skipped.Count} (see errors.log)";
            StatusText.Text = summary + ".";
            CrashLog.Trace($"[sound] imported {imported.Count} from {sourceName} ({choice}): {string.Join(", ", imported.Select(s => $"{s.Group},{s.Index}"))}");
            ShowSkipped("Import Sounds from Project", skipped);
        }
        catch (Exception ex)
        {
            await Failed("OnImportSoundsFromProject", ex);
        }
    }
}
