using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Metadata;

namespace Editor;

/// <summary>
/// A control row that scrolls sideways when it is wider than its space, with a scroll bar under it like the
/// timeline's. The bar exists only while the row overflows, so at full width the row looks as before. It
/// auto-hides to a thin line and widens on hover, like other scroll bars (ui.md, Content that doesn't fit).
/// </summary>
public sealed class ScrollStrip : Grid
{
    public static readonly StyledProperty<Control?> ChildProperty =
        AvaloniaProperty.Register<ScrollStrip, Control?>(nameof(Child));

    [Content]
    public Control? Child { get => GetValue(ChildProperty); set => SetValue(ChildProperty, value); }

    private readonly ScrollViewer _viewer = new()
    {
        // The bar below replaces the overlay bar, which would cover the bottom of the controls
        HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
    };

    // The bar sets its own IsVisible from its range (Avalonia ScrollBar.UpdateIsVisible), so it is never set here:
    // with Visibility Auto it shows only while Maximum is above 0, and Maximum is the overflow
    private readonly ScrollBar _bar = new()
    {
        Orientation = Orientation.Horizontal,
        Visibility = ScrollBarVisibility.Auto,
        // AllowAutoHide stays unset, so settings.json ScrollBarsAutoHide reaches it through App's style
        Margin = new Thickness(0, 4, 0, 0), // as under the timeline
        Maximum = 0, // hidden until the first measure says the row overflows
        ViewportSize = 0,
    };

    private bool _syncing;

    static ScrollStrip()
    {
        ChildProperty.Changed.AddClassHandler<ScrollStrip>((strip, e) => strip._viewer.Content = e.NewValue);
    }

    public ScrollStrip()
    {
        RowDefinitions = new RowDefinitions("Auto,Auto");
        SetRow(_bar, 1);
        Children.Add(_viewer);
        Children.Add(_bar);
        _viewer.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.ExtentProperty || e.Property == ScrollViewer.ViewportProperty
                || e.Property == ScrollViewer.OffsetProperty)
                Sync();
        };
        _bar.ValueChanged += (_, e) =>
        {
            if (!_syncing) _viewer.Offset = new Vector(e.NewValue, _viewer.Offset.Y);
        };
    }

    private void Sync()
    {
        _syncing = true;
        try
        {
            double overflow = _viewer.Extent.Width - _viewer.Viewport.Width;
            _bar.Minimum = 0;
            _bar.Maximum = overflow > 0.5 ? overflow : 0; // half a pixel of rounding is not an overflow
            _bar.ViewportSize = _viewer.Viewport.Width;
            _bar.Value = _viewer.Offset.X;
        }
        finally
        {
            _syncing = false;
        }
    }
}
