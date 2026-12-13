using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Editor;

/// <summary>Line icons from Lucide (https://lucide.dev), drawn on its 24-unit grid. License: third-party/Lucide-LICENSE.txt.</summary>
/// <remarks>Set one as a button's Content; the Geometry data template in App.axaml shows it as an <see cref="IconView"/>.</remarks>
public static class Icons
{
    // picture-in-picture-2
    public static readonly Geometry FloatPanel = Parse("M21,9 L21,6 A2,2 0 0 0 19,4 L4,4 A2,2 0 0 0 2,6 L2,16 C2,17.1 2.9,18 4,18 L8,18 M14,13 L20,13 A2,2 0 0 1 22,15 L22,18 A2,2 0 0 1 20,20 L14,20 A2,2 0 0 1 12,18 L12,15 A2,2 0 0 1 14,13 Z");
    public static readonly Geometry X = Parse("M18,6 L6,18 M6,6 L18,18");
    public static readonly Geometry ChevronLeft = Parse("M15,18 L9,12 L15,6");
    public static readonly Geometry ChevronRight = Parse("M9,18 L15,12 L9,6");
    public static readonly Geometry ChevronUp = Parse("M18,15 L12,9 L6,15");
    public static readonly Geometry ChevronDown = Parse("M6,9 L12,15 L18,9");
    public static readonly Geometry ChevronFirst = Parse("M17,18 L11,12 L17,6 M7,6 L7,18");
    public static readonly Geometry ArrowUp = Parse("M5,12 L12,5 L19,12 M12,19 L12,5");
    public static readonly Geometry ArrowLeft = Parse("M12,19 L5,12 L12,5 M19,12 L5,12");
    public static readonly Geometry ArrowRight = Parse("M5,12 L19,12 M12,5 L19,12 L12,19");
    public static readonly Geometry ArrowDown = Parse("M12,5 L12,19 M19,12 L12,19 L5,12");

    private static Geometry Parse(string data) => StreamGeometry.Parse(data);
}

/// <summary>Draws an <see cref="Icons"/> geometry as a line icon in the text color, one em square, so it follows the theme and the UI scale.</summary>
public sealed class IconView : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<IconView, Geometry?>(nameof(Data));
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<IconView>();
    public static readonly StyledProperty<double> FontSizeProperty =
        TextElement.FontSizeProperty.AddOwner<IconView>();

    // Lucide's grid and line width
    private const double GridSize = 24;
    private const double StrokeWidth = 2;

    static IconView()
    {
        AffectsRender<IconView>(DataProperty, ForegroundProperty);
        AffectsMeasure<IconView>(FontSizeProperty);
    }

    public Geometry? Data { get => GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(FontSize, FontSize);

    public override void Render(DrawingContext context)
    {
        if (Data is not { } data || Foreground is not { } brush) return;
        double side = Math.Min(Bounds.Width, Bounds.Height);
        if (side <= 0) return;
        double scale = side / GridSize;
        var offset = new Point((Bounds.Width - side) / 2, (Bounds.Height - side) / 2);
        var pen = new Pen(brush, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset.X, offset.Y)))
            context.DrawGeometry(null, pen, data);
    }
}
