using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.Styling;

namespace Editor;

/// <summary>A project Import from Project can read from: its tab label and the items it holds, in list order.</summary>
public sealed record ImportSource<T>(string Label, IReadOnlyList<T> Items);

/// <summary>What Import from Project picked: the source's position in the list it was given, the checked items in list
/// order, and the option checkbox's state (false when the dialog had none).</summary>
public sealed record ImportPick<T>(int Source, List<T> Items, bool Option = false);

public static partial class Dialogs
{
    /// <summary>One row of the Import from Project list. Checked is kept while the filter hides the row.</summary>
    private sealed class ImportPickRow<T>(T item, string[] cells) : INotifyPropertyChanged
    {
        public T Item { get; } = item;
        public string[] Cells { get; } = cells;
        private bool _checked;
        public bool Checked
        {
            get => _checked;
            set
            {
                if (_checked == value) return;
                _checked = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Checked)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>
    /// Import from Project: picks another tab and checks the items to import from its list, which
    /// shows the same columns and takes the same filter as the tab's own list. The header box checks
    /// or clears the rows the filter shows. Returns null if canceled or nothing is checked.
    /// leftAligned marks text columns (such as comments) that read better from the left, as in the tab's list.
    /// option adds one checkbox under the list, checked at first (Include palettes for sprites).
    /// </summary>
    public static Task<ImportPick<T>?> PromptImportFromProject<T>(Window owner, string title, string pluralNoun,
        IReadOnlyList<ImportSource<T>> sources, string[] headers, Func<T, string[]> cells,
        Func<T, string, bool> matches, string filterHint, bool[]? leftAligned = null,
        string? option = null, string? optionTip = null)
    {
        var result = new TaskCompletionSource<ImportPick<T>?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var dialog = new Window
        {
            Background = ThemeBrush("ThemePanelBg"),
            Foreground = ThemeBrush("ThemeText"),
            Title = title,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = true,
            ShowInTaskbar = false,
            Height = 520,
        };

        // Same cell font as the tab lists
        double Resource(string key) => Application.Current?.TryFindResource(key, out var v) == true && v is double d ? d : 0;
        double cellFont = Resource("UiFont13") is > 0 and var f ? f : 13;
        double Measure(string s, FontWeight weight) =>
            s.Length == 0 ? 0 : new TextLayout(s, new Typeface(dialog.FontFamily, weight: weight), cellFont, null).Width;
        const double checkWidth = 30;
        double[] widths = new double[headers.Length];

        void MeasureColumns(IReadOnlyList<ImportPickRow<T>> rows)
        {
            for (int c = 0; c < headers.Length; c++)
            {
                double w = Measure(headers[c], FontWeight.Bold);
                // The widest few by length: thousands of rows would be slow one by one
                foreach (var s in rows.Select(r => c < r.Cells.Length ? r.Cells[c] : "").Distinct().OrderByDescending(s => s.Length).Take(20))
                    w = Math.Max(w, Measure(s, FontWeight.Normal));
                widths[c] = Math.Ceiling(w) + 8 + 1; // padding 4+4, right border 1
            }
        }

        Border Cell(Control child, double width, bool header, bool last)
        {
            var b = new Border
            {
                Width = width,
                Padding = header ? new Thickness(4, 2) : new Thickness(4, 1),
                BorderThickness = new Thickness(0, 0, last ? 0 : 1, header ? 2 : 1),
                Background = Brushes.Transparent,
                Child = child,
            };
            b.Bind(Border.BorderBrushProperty, b.GetResourceObservable(header ? "ThemeHeaderLine" : "ThemeLine"));
            return b;
        }
        static CheckBox Box() => new()
        {
            MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };

        // ---- source and filter ------------------------------------------------
        var source = new ComboBox
        {
            ItemsSource = sources.Select(s => s.Label).ToList(),
            SelectedIndex = 0,
            MinWidth = 220,
        };
        var sourceRow = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { new TextBlock { Text = "Source:", VerticalAlignment = VerticalAlignment.Center }, source },
        };
        var filter = new TextBox { MinWidth = 0, Watermark = filterHint };
        var clear = new Button { Content = "Clear", Margin = new Thickness(4, 0, 0, 0) };
        ToolTip.SetTip(clear, "Removes the filter and shows the whole list");
        var filterRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        filterRow.Children.Add(filter);
        Grid.SetColumn(clear, 1);
        filterRow.Children.Add(clear);

        // ---- table ---------------------------------------------------------------
        var header = new StackPanel { Orientation = Orientation.Horizontal };
        var headerClip = new Border { ClipToBounds = true, Child = header };
        var checkAll = Box();
        ToolTip.SetTip(checkAll, $"Checks or clears the {pluralNoun} the filter shows");

        var list = new ListBox { SelectionMode = SelectionMode.Single, Background = ThemeBrush("ThemeListBg") };
        // Lists don't scroll sideways by default; the header follows along
        ScrollViewer.SetHorizontalScrollBarVisibility(list, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        list.AddHandler(ScrollViewer.ScrollChangedEvent, (_, e) =>
        {
            if (e.Source is ScrollViewer viewer) header.RenderTransform = new TranslateTransform(-viewer.Offset.X, 0);
        });
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(ListBoxItem.PaddingProperty, new Thickness(0)),
                new Setter(ListBoxItem.MinHeightProperty, 0d),
            },
        });
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected"))
        {
            Setters = { new Setter(ListBoxItem.BackgroundProperty, ThemeBrush("ThemeSelection")) },
        });

        List<ImportPickRow<T>> allRows = [];
        List<ImportPickRow<T>> visible = [];
        var count = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = ThemeBrush("ThemeMutedText") };
        var ok = new Button { Content = "Import", MinWidth = 90, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 90 };
        bool syncing = false;

        void SyncChecks()
        {
            int checkedCount = allRows.Count(r => r.Checked);
            int shownChecked = visible.Count(r => r.Checked);
            syncing = true;
            checkAll.IsChecked = visible.Count == 0 || shownChecked == 0 ? false
                : shownChecked == visible.Count ? true : null;
            syncing = false;
            checkAll.IsEnabled = visible.Count > 0;
            count.Text = $"{checkedCount} of {allRows.Count} checked";
            ok.IsEnabled = checkedCount > 0;
            ToolTip.SetTip(ok, checkedCount > 0 ? $"Imports the checked {pluralNoun}" : $"Check the {pluralNoun} to import");
        }

        list.ItemTemplate = new FuncDataTemplate<ImportPickRow<T>>((_, _) =>
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent };
            var box = Box();
            row.Children.Add(Cell(box, checkWidth, header: false, last: false));
            var texts = new TextBlock[headers.Length];
            for (int c = 0; c < headers.Length; c++)
            {
                bool left = leftAligned is not null && c < leftAligned.Length && leftAligned[c];
                texts[c] = new TextBlock
                {
                    FontSize = cellFont, VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,
                };
                row.Children.Add(Cell(texts[c], widths[c], header: false, last: c == headers.Length - 1));
            }

            // The list recycles row controls, so fill them from whichever row is attached now
            ImportPickRow<T>? current = null;
            bool filling = false;
            void Changed(object? sender, PropertyChangedEventArgs e)
            {
                if (current is null) return;
                filling = true;
                box.IsChecked = current.Checked;
                filling = false;
            }
            row.DataContextChanged += (_, _) =>
            {
                try
                {
                    if (current is not null) current.PropertyChanged -= Changed;
                    current = row.DataContext as ImportPickRow<T>;
                    filling = true;
                    box.IsChecked = current?.Checked == true;
                    filling = false;
                    for (int c = 0; c < texts.Length; c++)
                    {
                        texts[c].Text = current is not null && c < current.Cells.Length ? current.Cells[c] : "";
                        if (row.Children[c + 1] is Border b) b.Width = widths[c];
                    }
                    if (current is not null) current.PropertyChanged += Changed;
                }
                catch (Exception ex) { CrashLog.Write("ImportFromProject.RowData", ex); }
            };
            box.IsCheckedChanged += (_, _) =>
            {
                if (filling || current is null) return;
                current.Checked = box.IsChecked == true;
                SyncChecks();
            };
            return row;
        });

        void ApplyFilter()
        {
            string text = (filter.Text ?? "").Trim();
            visible = text.Length == 0 ? allRows : allRows.Where(r => matches(r.Item, text)).ToList();
            list.ItemsSource = visible;
            SyncChecks();
        }

        void LoadSource()
        {
            int at = Math.Clamp(source.SelectedIndex, 0, sources.Count - 1);
            allRows = sources[at].Items.Select(item => new ImportPickRow<T>(item, cells(item))).ToList();
            MeasureColumns(allRows);
            header.Children.Clear();
            // The check-all box outlives the header cells, so it must leave its old cell first
            if (checkAll.Parent is Border oldCell) oldCell.Child = null;
            header.Children.Add(Cell(checkAll, checkWidth, header: true, last: false));
            for (int c = 0; c < headers.Length; c++)
            {
                // A centered title over a long comment column would start out of view
                bool left = leftAligned is not null && c < leftAligned.Length && leftAligned[c];
                var t = new TextBlock
                {
                    Text = headers[c], FontWeight = FontWeight.Bold, FontSize = cellFont,
                    HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Center,
                };
                t.Bind(TextBlock.ForegroundProperty, t.GetResourceObservable("ThemeMutedText"));
                header.Children.Add(Cell(t, widths[c], header: true, last: c == headers.Length - 1));
            }
            list.ItemsSource = null; // the rows' cells take the new widths when they are realized again
            ApplyFilter();
        }

        checkAll.Click += (_, _) =>
        {
            try
            {
                if (syncing) return;
                bool check = !visible.All(r => r.Checked);
                foreach (var r in visible) r.Checked = check;
                SyncChecks();
            }
            catch (Exception ex) { CrashLog.Write("ImportFromProject.CheckAll", ex); }
        };
        source.SelectionChanged += (_, _) =>
        {
            try { LoadSource(); }
            catch (Exception ex) { CrashLog.Write("ImportFromProject.Source", ex); }
        };
        filter.TextChanged += (_, _) =>
        {
            try { ApplyFilter(); }
            catch (Exception ex) { CrashLog.Write("ImportFromProject.Filter", ex); }
        };
        clear.Click += (_, _) => filter.Text = "";
        // Space checks or clears the selected row, so the list works without a mouse
        list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Space || e.KeyModifiers != KeyModifiers.None || list.SelectedItem is not ImportPickRow<T> r) return;
            e.Handled = true;
            r.Checked = !r.Checked;
            SyncChecks();
        };

        var optionBox = option is null ? null : new CheckBox { Content = option, IsChecked = true };
        if (optionBox is not null && optionTip is not null) ToolTip.SetTip(optionBox, optionTip);
        ok.Click += (_, _) =>
        {
            var picked = allRows.Where(r => r.Checked).Select(r => r.Item).ToList();
            result.TrySetResult(picked.Count == 0 ? null
                : new ImportPick<T>(Math.Max(0, source.SelectedIndex), picked, optionBox?.IsChecked == true));
            dialog.Close();
        };
        cancel.Click += (_, _) => { result.TrySetResult(null); dialog.Close(); };

        var table = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        table.Children.Add(headerClip);
        Grid.SetRow(list, 1);
        table.Children.Add(list);

        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 8, 0, 0) };
        footer.Children.Add(count);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { ok, cancel } };
        Grid.SetColumn(buttons, 1);
        footer.Children.Add(buttons);

        var body = new Grid { Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto,Auto"), RowSpacing = 8 };
        body.Children.Add(sourceRow);
        Grid.SetRow(filterRow, 1);
        body.Children.Add(filterRow);
        Grid.SetRow(table, 2);
        body.Children.Add(table);
        if (optionBox is not null)
        {
            Grid.SetRow(optionBox, 3);
            body.Children.Add(optionBox);
        }
        Grid.SetRow(footer, 4);
        body.Children.Add(footer);
        dialog.Content = body;
        dialog.Closed += (_, _) => result.TrySetResult(null);

        LoadSource();
        // Wide enough for the columns and a scroll bar, and for the source picker
        // Long comments scroll sideways instead of making the window wider than most screens
        dialog.Width = Math.Clamp(checkWidth + widths.Sum() + 40 + 24, 420, 900);
        dialog.ShowModal(owner, allowMaximize: true);
        return result.Task;
    }

    /// <summary>
    /// Import from Project: some picked numbers are already used. One choice applies to all of them.
    /// keys are shown as written ("0,3"). grouped is false for numbers without a group (actions). Returns null if canceled.
    /// </summary>
    public static Task<ImportConflictChoice?> PromptImportConflicts(Window owner, string noun, string pluralNoun, IReadOnlyList<string> keys,
        bool grouped = true)
    {
        string list = string.Join(", ", keys.Take(12));
        if (keys.Count > 12) list += $", and {keys.Count - 12} more";
        bool one = keys.Count == 1;
        string them = one ? $"This {noun} number already exists" : $"These {keys.Count} {noun} numbers already exist";
        string where = grouped ? (one ? " in its group" : " in their group") : (one ? " after its own" : " after their own");
        string question = one
            ? $"Skip it, keep both, or overwrite the existing one? Keep both gives the imported one the next free number{where}."
            : $"Skip them, keep both, or overwrite the existing ones? Keep both gives the imported {pluralNoun} the next free number{where}.";
        string place = $"Overwritten {pluralNoun} keep their place in the list.";
        string title = char.ToUpperInvariant(noun[0]) + noun[1..] + " Numbers Already Used";
        return Show<ImportConflictChoice?>(owner, title,
            $"{them} in this file: {list}.\n\n{question} {place}",
            [("Skip", ImportConflictChoice.Skip),
             ("Keep Both", ImportConflictChoice.KeepBoth),
             ("Overwrite", ImportConflictChoice.Overwrite),
             ("Cancel", null)]);
    }
}
