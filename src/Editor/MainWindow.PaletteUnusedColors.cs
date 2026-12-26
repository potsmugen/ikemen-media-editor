using Avalonia.Interactivity;
using Sff;

namespace Editor;

public partial class MainWindow
{
    /// <summary>Counts the colors no sprite draws with, per palette. A row opens the palette with those colors selected.</summary>
    private async void OnFindUnusedColors(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_file is not { } file)
            {
                StatusText.Text = "Open a sprite file first.";
                CrashLog.Error("OnFindUnusedColors", "no sprite file is open");
                return;
            }

            var entries = PaletteUsage.Find(file);
            var found = entries.Where(x => x.Unused.Count > 0).ToList();
            var lines = new List<(string Text, Action? Jump)>
            {
                (found.Count == 0 ? "No unused colors found." : $"Palettes with unused colors: {found.Count}", null),
                ("Ignored index 0 (the mask).", null),
            };
            if (entries.Any(x => x.Padding.Count > 0))
                lines.Add(("Padding, the unused color that a palette repeats most, is not counted as unused.", null));
            if (entries.Any(x => x.CountsMainSprites))
                lines.Add((SffVersions.IsV1(file.Version)
                    ? "Palette files count the sprites that use 0,0's palette, since a character can select them in its place."
                    : "Group 1 palettes and palette files count the sprites of 1,1, since a character can select them in its place.", null));

            if (found.Count > 0)
            {
                lines.Add(("", null));
                foreach (var entry in found)
                    lines.Add((UnusedColorsLine(file, entry), () => JumpToUnusedColors(entry.Palette)));
            }

            var noSprites = entries.Where(x => !x.Checked && x.Undecoded.Count == 0).ToList();
            var undecoded = entries.Where(x => !x.Checked && x.Undecoded.Count > 0).ToList();
            if (noSprites.Count + undecoded.Count > 0) lines.Add(("", null));
            if (noSprites.Count > 0)
                lines.Add(($"Not checked, no sprites use them: {string.Join("; ", noSprites.Select(x => PaletteKey(file, x.Palette)))}", null));
            if (undecoded.Count > 0)
                lines.Add(($"Not checked, their sprites could not be decoded: {string.Join("; ", undecoded.Select(x => PaletteKey(file, x.Palette)))}", null));

            Dialogs.ShowReport(this, "Unused Colors", lines);
            CrashLog.Trace($"[palettes] found unused colors in {found.Count} of {entries.Count} palette(s); {noSprites.Count + undecoded.Count} not checked");
        }
        catch (Exception ex)
        {
            await Failed("OnFindUnusedColors", ex);
        }
    }

    private static string UnusedColorsLine(SffFile file, PaletteUsage.Entry entry)
    {
        string line = $"Palette {PaletteKey(file, entry.Palette)}: {entry.Unused.Count} unused";
        if (entry.Padding.Count > 0) line += $", {entry.Padding.Count} padding";
        if (entry.CountsMainSprites) line += SffVersions.IsV1(file.Version) ? "; counted with the sprites on 0,0's palette" : "; counted with 1,1's sprites";
        if (entry.Linked.Count > 0)
            line += $"; shares its colors with {string.Join("; ", entry.Linked.Select(p => PaletteKey(file, p)))}";
        if (entry.Undecoded.Count > 0)
            line += $"; may be incomplete, could not decode {string.Join("; ", entry.Undecoded.Select(s => $"{s.Group},{s.Index}"))}";
        return line;
    }

    /// <summary>Opens the palette with its unused colors selected, counted again since the report can be out of date.</summary>
    private async void JumpToUnusedColors(Palette palette)
    {
        try
        {
            await JumpToPaletteAsync(palette);
            // The tab switch can be refused (a pending paint session) or the palette gone; then leave the editor alone
            if (_file is not { } file || Tabs.SelectedIndex != 1 || !ReferenceEquals(ActivePalette(), palette)) return;
            if (PaletteUsage.Of(file, palette) is not { Unused: { Count: > 0 } unused })
            {
                StatusText.Text = "This palette has no unused colors now.";
                return;
            }

            // Following a report row must not count as an eyedropper pick
            DisarmEyedropper();
            BigSwatches.Select(unused);
            OnSwatchClicked(palette, BigSwatches, unused[0]);
            StatusText.Text = $"Selected {unused.Count} unused color(s).";
        }
        catch (Exception ex)
        {
            await Failed("JumpToUnusedColors", ex);
        }
    }
}
