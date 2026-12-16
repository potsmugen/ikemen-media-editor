using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Editor;

/// <summary>What the sprite conflict question returned: the choice for taken sprite numbers and palette keys, and
/// whether imported palettes with the same colors as one in the file use that one instead of a copy.</summary>
public sealed record SpriteImportConflictChoice(ImportConflictChoice Choice, bool ReuseIdentical);

public static partial class Dialogs
{
    /// <summary>
    /// Sprites > Import from Project: taken sprite numbers and palette keys get one choice, as in the other
    /// imports. When imported palettes match one already in the file, a checkbox (on at first) uses that
    /// palette instead of a copy; with nothing taken, the dialog asks only that. Returns null if canceled.
    /// </summary>
    public static Task<SpriteImportConflictChoice?> PromptSpriteImportConflicts(Window owner,
        IReadOnlyList<string> spriteKeys, IReadOnlyList<string> paletteKeys, int identicalPalettes)
    {
        var result = new TaskCompletionSource<SpriteImportConflictChoice?>(TaskCreationOptions.RunContinuationsAsynchronously);
        static string Keys(IReadOnlyList<string> keys) =>
            string.Join(", ", keys.Take(12)) + (keys.Count > 12 ? $", and {keys.Count - 12} more" : "");
        bool clashes = spriteKeys.Count + paletteKeys.Count > 0;

        var text = new List<string>();
        if (spriteKeys.Count > 0)
            text.Add(spriteKeys.Count == 1
                ? $"This sprite number already exists in this file: {Keys(spriteKeys)}."
                : $"These {spriteKeys.Count} sprite numbers already exist in this file: {Keys(spriteKeys)}.");
        if (paletteKeys.Count > 0)
            text.Add(paletteKeys.Count == 1
                ? $"This palette key already exists in this file: {Keys(paletteKeys)}."
                : $"These {paletteKeys.Count} palette keys already exist in this file: {Keys(paletteKeys)}.");
        if (clashes)
            text.Add("Skip them, keep both, or overwrite the existing ones? Keep both gives the imported ones the next free "
                + "number in their group."
                + (spriteKeys.Count > 0 ? " Overwritten sprites keep their place in the list." : "")
                + (paletteKeys.Count > 0 ? " A skipped palette leaves its sprites on this file's palette with that key." : ""));
        else
            text.Add(identicalPalettes == 1
                ? "An imported palette has the same colors as a palette already in this file."
                : $"{identicalPalettes} imported palettes have the same colors as palettes already in this file.");

        var dialog = new Window
        {
            Background = ThemeBrush("ThemePanelBg"),
            Foreground = ThemeBrush("ThemeText"),
            Title = spriteKeys.Count > 0 && paletteKeys.Count > 0 ? "Sprite Numbers and Palette Keys Already Used"
                : spriteKeys.Count > 0 ? "Sprite Numbers Already Used"
                : paletteKeys.Count > 0 ? "Palette Keys Already Used"
                : "Palettes Already in This File",
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
            ShowInTaskbar = false,
        };
        var reuse = identicalPalettes == 0 ? null : new CheckBox
        {
            Content = identicalPalettes == 1
                ? "Use the palette in this file with the same colors"
                : "Use the palettes in this file with the same colors",
            IsChecked = true,
        };
        if (reuse is not null) ToolTip.SetTip(reuse, "Imported sprites use the existing palette instead of a copy");

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Margin = new Thickness(0, 6, 0, 0),
        };
        void Add(string label, ImportConflictChoice? choice)
        {
            var b = new Button { Content = label, MinWidth = 90, IsDefault = buttons.Children.Count == 0 };
            b.Click += (_, _) =>
            {
                result.TrySetResult(choice is { } c ? new SpriteImportConflictChoice(c, reuse?.IsChecked == true) : null);
                dialog.Close();
            };
            buttons.Children.Add(b);
        }
        if (clashes)
        {
            Add("Skip", ImportConflictChoice.Skip);
            Add("Keep Both", ImportConflictChoice.KeepBoth);
            Add("Overwrite", ImportConflictChoice.Overwrite);
        }
        else Add("Import", ImportConflictChoice.Skip); // nothing is taken, so the choice changes nothing
        Add("Cancel", null);

        var body = new StackPanel { Margin = new Thickness(20), Spacing = 12 };
        foreach (var line in text) body.Children.Add(new TextBlock { Text = line, MaxWidth = 440, TextWrapping = TextWrapping.Wrap });
        if (reuse is not null) body.Children.Add(reuse);
        body.Children.Add(buttons);
        dialog.Content = body;
        dialog.Closed += (_, _) => result.TrySetResult(null);
        dialog.ShowModal(owner);
        return result.Task;
    }
}
