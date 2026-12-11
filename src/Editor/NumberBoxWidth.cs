using System;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace Editor;

/// <summary>
/// Sizes every NumericUpDown to the widest value it accepts: its text area is as wide as the
/// longest number in its range at its own font (5 digits for 0-65535, 3 for 0-255, a sign
/// when it goes negative, the format's decimals), and the box takes that width plus its
/// spinner. Fixed pixel widths cut digits off at a large font and wasted room on short ranges.
/// The width follows the range, format and font whenever they change.
/// </summary>
internal static class NumberBoxWidth
{
    // Each box's text presenter, found once its inner TextBox has a template.
    private static readonly ConditionalWeakTable<NumericUpDown, TextPresenter> Presenters = new();

    // A range at or past this is unbounded (NumericUpDown's default Maximum is decimal.MaxValue):
    // its widest value is not a width anyone wants, so the box keeps its natural size.
    private const decimal Unbounded = 1e15m;

    public static void Register() =>
        TemplatedControl.TemplateAppliedEvent.AddClassHandler<NumericUpDown>((box, e) =>
        {
            if (e.NameScope.Find<TextBox>("PART_TextBox") is not { } text) return;
            text.MinWidth = 0; // the theme's text box minimum would widen short ranges
            text.TemplateApplied += (_, te) =>
            {
                if (te.NameScope.Find<TextPresenter>("PART_TextPresenter") is not { } presenter) return;
                Presenters.AddOrUpdate(box, presenter);
                Fit(box);
            };
            // An inner template applied before this handler ran raises no event of its own.
            if (text.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault() is { } ready)
            {
                Presenters.AddOrUpdate(box, ready);
                Fit(box);
            }
            box.PropertyChanged -= OnBoxPropertyChanged;
            box.PropertyChanged += OnBoxPropertyChanged;
        });

    private static void OnBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is NumericUpDown box && e.Property.Name is nameof(NumericUpDown.Maximum)
                or nameof(NumericUpDown.Minimum) or nameof(NumericUpDown.FormatString)
                or nameof(NumericUpDown.FontSize) or nameof(NumericUpDown.FontFamily)
                or nameof(NumericUpDown.FontWeight) or nameof(NumericUpDown.FontStyle))
            Fit(box);
    }

    private static void Fit(NumericUpDown box)
    {
        if (!Presenters.TryGetValue(box, out var presenter)) return;
        decimal limit = Math.Max(Math.Abs(box.Minimum), Math.Abs(box.Maximum));
        if (limit >= Unbounded)
        {
            presenter.ClearValue(Layoutable.MinWidthProperty);
            return;
        }
        presenter.MinWidth = Math.Ceiling(TextWidth(Widest(box, limit), box));
    }

    /// <summary>The longest text the range can show, with every digit as the font's widest one.</summary>
    private static string Widest(NumericUpDown box, decimal limit)
    {
        var format = box.FormatString;
        var text = string.IsNullOrEmpty(format)
            ? limit.ToString(CultureInfo.CurrentCulture)
            : limit.ToString(format, CultureInfo.CurrentCulture);
        // A format with optional decimals ("0.#") shows them on values between the whole numbers.
        int dot = format?.IndexOf('.') ?? -1;
        if (dot >= 0)
        {
            int decimals = format!.Skip(dot + 1).TakeWhile(c => c is '0' or '#').Count();
            string separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;
            if (decimals > 0 && !text.Contains(separator)) text += separator + new string('0', decimals);
        }
        if (box.Minimum < 0) text = CultureInfo.CurrentCulture.NumberFormat.NegativeSign + text;
        return text;
    }

    private static double TextWidth(string text, NumericUpDown box)
    {
        var typeface = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight);
        double Measure(string s) => new FormattedText(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            typeface, box.FontSize, null).WidthIncludingTrailingWhitespace;
        char widest = "0123456789".MaxBy(d => Measure(d.ToString()));
        string sized = new(text.Select(c => char.IsDigit(c) ? widest : c).ToArray());
        // Room for the caret after the last digit, so a full-length value doesn't scroll.
        return Measure(sized) + Math.Max(2, box.FontSize / 8);
    }
}
