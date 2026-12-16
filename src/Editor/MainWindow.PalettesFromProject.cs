using Avalonia.Interactivity;
using Sff;

namespace Editor;

public partial class MainWindow
{
    /// <summary>Other tabs whose palette list has rows, in tab order: what Palettes > Import from Project can read from.</summary>
    private List<Document> PaletteImportSources() =>
        _docs.Where(d => !ReferenceEquals(d, _doc)
            && (d.File is { Palettes.Count: > 0 } || (d.File is null && d.StandalonePalettes.Count > 0))).ToList();

    /// <summary>
    /// Palettes > Import from Project: copies the checked palettes of another tab as temp palettes,
    /// after the selected palette and in that tab's order, the way Duplicate copies them. Temp
    /// palettes have no keys, so nothing clashes. With a sprite file it is one undo step.
    /// </summary>
    private async void OnImportPalettesFromProject(object? sender, RoutedEventArgs e)
    {
        try
        {
            var docs = PaletteImportSources();
            if (docs.Count == 0) return;
            if (_file is null && !await SettlePendingColorAdjust()) return;
            var doc = _doc;
            var file = _file;

            // Rows from a tab with no sprite file are loose palette files, which the filter also matches by name
            var standaloneRows = new HashSet<PaletteRow>();
            var sources = docs.Select(d =>
            {
                var rows = PaletteRowsOf(d.File, d.StandalonePalettes);
                if (d.File is null) standaloneRows.UnionWith(rows);
                return new ImportSource<PaletteRow>(DocumentLabel(d), rows);
            }).ToList();
            var pick = await Dialogs.PromptImportFromProject(this, "Import Palettes from Project", "palettes", sources,
                ["Group", "Index", "Source", "Depth"], r => [r.GroupText, r.IndexText, r.SourceText, r.DepthText],
                (r, text) => PaletteRowMatches(r, text, standaloneRows.Contains(r)), "Filter, e.g. 1,2 or F1");
            if (pick is null || !ReferenceEquals(_doc, doc) || !ReferenceEquals(_file, file)) return;
            string sourceName = sources[pick.Source].Label;
            var picked = pick.Items.Select(r => r.Palette).ToList();

            if (file is null)
            {
                var after = _standalonePaletteOverride >= 0 && _standalonePaletteOverride < _standalonePalettes.Count
                    ? _standalonePalettes[_standalonePaletteOverride] : null;
                var copies = picked.Select(source => new Palette { Colors = (Rgba[])source.Colors.Clone() }).ToList();
                // Added last to first, so they keep source order and the first one ends up shown, as with a sprite file
                for (int k = copies.Count - 1; k >= 0; k--) AddTempPalette(copies[k], "import palette", after: after);
                SelectPaletteRows(copies, copies[0]);
            }
            else
            {
                // The palette the list shows as selected, as Duplicate uses it
                var anchor = ActivePalette() is { } active && file.Palettes.Contains(active) ? active : null;
                var taken = file.Palettes.Where(p => p.Group == 1).Select(p => p.Index).ToHashSet();
                var copies = new List<Palette>();
                foreach (var source in picked)
                {
                    var copy = new Palette
                    {
                        Colors = (Rgba[])source.Colors.Clone(),
                        Source = PaletteSource.External,
                        SourcePath = null,
                        Group = 1,
                        Dirty = true, // never saved
                    };
                    copy.Index = Enumerable.Range(1, int.MaxValue - 1).First(i => !taken.Contains(i));
                    taken.Add(copy.Index);
                    copies.Add(copy);
                }
                Edit(copies.Count == 1 ? "import palette" : "import palettes",
                    () =>
                    {
                        int at = anchor is not null && file.Palettes.IndexOf(anchor) is var i and >= 0 ? i + 1 : file.Palettes.Count;
                        file.Palettes.InsertRange(at, copies);
                        _paletteOverride = file.Palettes.IndexOf(copies[0]);
                    },
                    () =>
                    {
                        foreach (var copy in copies) file.Palettes.Remove(copy);
                        _paletteOverride = -1;
                    }, kind: ExternalPaletteKind);
                SelectPaletteRows(copies, copies[0]);
                UpdatePaletteActionButtons();
            }

            StatusText.Text = picked.Count == 1
                ? $"Imported 1 palette from {sourceName} as a temp palette."
                : $"Imported {picked.Count} palettes from {sourceName} as temp palettes.";
            CrashLog.Trace($"[palette] imported {picked.Count} from {sourceName} as temp palettes");
        }
        catch (Exception ex)
        {
            await Failed("OnImportPalettesFromProject", ex);
        }
    }
}
