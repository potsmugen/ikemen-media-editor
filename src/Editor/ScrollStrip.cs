using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Metadata;

namespace Editor;

/// <summary>
/// Content that scrolls when it doesn't fit, with its scroll bar beside it (under a row, right of a panel) so the
/// bar never covers controls. The bar exists only while the content overflows, so at full size it looks as before.
/// It auto-hides to a thin line and widens on hover, like other scroll bars (ui.md, Content that doesn't fit).
/// </summary>
public sealed class ScrollStrip : Grid
{
    public static readonly StyledProperty<Control?> ChildProperty =
        AvaloniaProperty.Register<ScrollStrip, Control?>(nameof(Child));

    public static readonly StyledProperty<Orientation> OrientationProperty =
        AvaloniaProperty.Register<ScrollStrip, Orientation>(nameof(Orientation), Orientation.Horizontal);

    [Content]
    public Control? Child { get => GetValue(ChildProperty); set => SetValue(ChildProperty, value); }

    /// <summary>Horizontal: a row that scrolls sideways. Vertical: a panel that scrolls up and down.</summary>
    public Orientation Orientation { get => GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }

    // The bar beside it replaces the overlay bar, which would cover the edge of the controls
    private readonly ScrollViewer _viewer = new();

    private readonly FitHolder _holder = new();

    // The bar sets its own IsVisible from its range (Avalonia ScrollBar.UpdateIsVisible), so it is never set here:
    // with Visibility Auto it shows only while Maximum is above 0, and Maximum is the overflow
    private readonly ScrollBar _bar = new()
    {
        Visibility = ScrollBarVisibility.Auto,
        // AllowAutoHide stays unset, so settings.json ScrollBarsAutoHide reaches it through App's style
        Maximum = 0, // hidden until the first measure says the content overflows
        ViewportSize = 0,
    };

    private bool _syncing;

    static ScrollStrip()
    {
        ChildProperty.Changed.AddClassHandler<ScrollStrip>((strip, e) => strip._holder.Child = (Control?)e.NewValue);
        OrientationProperty.Changed.AddClassHandler<ScrollStrip>((strip, _) => strip.ApplyOrientation());
    }

    public ScrollStrip()
    {
        _viewer.Content = _holder;
        Children.Add(_viewer);
        Children.Add(_bar);
        ApplyOrientation();
        _viewer.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.ExtentProperty || e.Property == ScrollViewer.ViewportProperty
                || e.Property == ScrollViewer.OffsetProperty)
                Sync();
        };
        _bar.ValueChanged += (_, e) =>
        {
            if (_syncing) return;
            _viewer.Offset = Orientation == Orientation.Vertical
                ? new Vector(_viewer.Offset.X, e.NewValue)
                : new Vector(e.NewValue, _viewer.Offset.Y);
        };
    }

    private void ApplyOrientation()
    {
        bool vertical = Orientation == Orientation.Vertical;
        RowDefinitions.Clear();
        ColumnDefinitions.Clear();
        if (vertical) ColumnDefinitions = new ColumnDefinitions("*,Auto");
        else RowDefinitions = new RowDefinitions("Auto,Auto");
        SetRow(_bar, vertical ? 0 : 1);
        SetColumn(_bar, vertical ? 1 : 0);
        _bar.Orientation = Orientation;
        _bar.Margin = vertical ? new Thickness(4, 0, 0, 0) : new Thickness(0, 4, 0, 0); // as beside the timeline
        _viewer.HorizontalScrollBarVisibility = vertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
        _viewer.VerticalScrollBarVisibility = vertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        _holder.ViewportHeight = double.NaN;
        Sync();
    }

    private void Sync()
    {
        _syncing = true;
        try
        {
            bool vertical = Orientation == Orientation.Vertical;
            double viewport = vertical ? _viewer.Viewport.Height : _viewer.Viewport.Width;
            if (vertical && viewport != _holder.ViewportHeight)
            {
                _holder.ViewportHeight = viewport;
                _holder.InvalidateMeasure();
            }
            double overflow = (vertical ? _viewer.Extent.Height : _viewer.Extent.Width) - viewport;
            _bar.Minimum = 0;
            _bar.Maximum = overflow > 0.5 ? overflow : 0; // half a pixel of rounding is not an overflow
            _bar.ViewportSize = viewport;
            _bar.Value = vertical ? _viewer.Offset.Y : _viewer.Offset.X;
        }
        finally
        {
            _syncing = false;
        }
    }

    /// <summary>
    /// Vertical strips: measures the content at its smallest (unbounded height). When that fits the visible height,
    /// lays it out to that height instead, so star rows and shrinking controls fill it as without a scroll bar;
    /// otherwise the content keeps its smallest height and scrolls. Shrinks first, then scrolls.
    /// </summary>
    private sealed class FitHolder : Decorator
    {
        /// <summary>The visible height; NaN in a horizontal strip, which measures the content as it is</summary>
        public double ViewportHeight = double.NaN;

        protected override Size MeasureOverride(Size availableSize)
        {
            if (Child is not { } child) return default;
            child.Measure(availableSize);
            var smallest = child.DesiredSize;
            if (!(ViewportHeight > 0) || smallest.Height > ViewportHeight) return smallest;
            child.Measure(availableSize.WithHeight(ViewportHeight));
            return new Size(child.DesiredSize.Width, ViewportHeight);
        }
    }
}
