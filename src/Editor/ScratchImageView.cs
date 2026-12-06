using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Sff;

namespace Editor;

/// <summary>
/// Displays an arbitrary reference image — not a game sprite, just a picture
/// to sample colors from — scaled to fit the available width until the mouse
/// wheel zooms it. Clicking it reports the color under the pointer, read from
/// the decoded pixels this already has rather than reading back out of the
/// displayed bitmap. Zoom and pan follow the sprite canvas's mouse buttons:
/// wheel to zoom, middle-drag to pan, middle-click to center the image,
/// right-click for "Center Image in Canvas". The image stays on the panel
/// like the canvas's sprite: panned no further than its own edges.
/// </summary>
public class ScratchImageView : Control
{
    private const int FitIndex = -1; // _zoomIdx value meaning "still fitted to the panel width"
    /// <summary>Middle-button travel, in pixels, below which it's a click and not a drag (settings.json ReferenceClickSlopPixels).</summary>
    public static double ClickSlop { get; set; } = Settings.DefaultReferenceClickSlopPixels;

    private byte[]? _bgra; // one byte per B,G,R,A, row-major — decoded once, kept for picking
    private int _width, _height;
    private WriteableBitmap? _bitmap;

    /// <summary>Index into <see cref="SpriteView.ZoomLevels"/>, or <see cref="FitIndex"/> while fitted.</summary>
    private int _zoomIdx = FitIndex;
    private readonly ZoomSteps _zoomSteps = new();
    private Point _pan;
    private bool _panning, _panMoved;
    private Point _panFrom;

    /// <summary>Raised with the color under the pointer whenever the image is clicked.</summary>
    public event Action<Rgba>? ColorPicked;

    /// <summary>Raised on a right-click, so the window can offer the same context menu the sprite canvas gets.</summary>
    public event Action? ImageContextRequested;

    /// <summary>Current scale. Fits the panel width until the zoom is stepped away from that.</summary>
    public double Zoom => _zoomIdx == FitIndex ? FitScale : SpriteView.ZoomLevels[_zoomIdx];

    /// <summary>The scale that spreads the image across the panel — the default view, kept as a zoom state of its own.</summary>
    private double FitScale => _width > 0 && Bounds.Width > 0 ? Bounds.Width / _width : 1;

    /// <summary>The pan snapped to whole device pixels, as SpriteView snaps its origin; draw and hit-test with this.</summary>
    private Point ImageOrigin
    {
        get
        {
            double s = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
            return new Point(Math.Round(_pan.X * s) / s, Math.Round(_pan.Y * s) / s);
        }
    }

    /// <summary>Backdrop color; kept in step with the app theme (see MainWindow.ApplyTheme).</summary>
    public IBrush Background { get; set; } = new SolidColorBrush(Color.FromRgb(0x2a, 0x2a, 0x2e));

    public ScratchImageView()
    {
        ClipToBounds = true;
        MinHeight = 80;
        // Nearest-neighbor, like SpriteView. The picked color is read from _bgra by
        // integer index rather than from the rendered pixels, so what matters is that
        // the pixel under the pointer is the pixel that gets picked.
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        AddHandler(Gestures.PointerTouchPadGestureMagnifyEvent, OnPinch);
    }

    public void Load(byte[] bgra, int width, int height)
    {
        _width = width;
        _height = height;
        _bgra = bgra;
        _bitmap?.Dispose();
        _bitmap = _width > 0 && _height > 0 ? MakeBitmap(_bgra, _width, _height) : null;
        // A new image always starts fitted, whatever the last one was left at.
        _zoomIdx = FitIndex;
        _pan = default;
        InvalidateMeasure();
        InvalidateVisual();
    }

    public void Clear()
    {
        _bgra = null;
        _width = _height = 0;
        _bitmap?.Dispose();
        _bitmap = null;
        InvalidateMeasure();
        InvalidateVisual();
    }

    private static WriteableBitmap MakeBitmap(byte[] bgra, int width, int height)
    {
        var bmp = new WriteableBitmap(new PixelSize(width, height),
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var fb = bmp.Lock();
        System.Runtime.InteropServices.Marshal.Copy(bgra, 0, fb.Address, bgra.Length);
        return bmp;
    }

    /// <summary>Steps the zoom the same way the sprite canvas does, leaving the fitted view for the nearest step below it.</summary>
    /// <param name="anchor">Point in view coordinates that stays put (wheel and pinch); null keeps the top-left in place.</param>
    public void StepZoom(int delta, Point? anchor = null)
    {
        var levels = SpriteView.ZoomLevels;
        if (_width == 0) return;
        double before = Zoom;

        int next;
        if (_zoomIdx == FitIndex)
        {
            // Start from the nearest step below the fitted scale, so the first wheel click lands on a
            // real step instead of jumping straight to the next one up.
            double fit = FitScale;
            int below = -1;
            for (int i = 0; i < levels.Length; i++)
                if (levels[i] <= fit) below = i;
            // Fitted below every step: nothing to zoom out to, so keep the fitted view.
            if (below < 0 && delta < 0) return;
            next = below < 0 ? 0 : Math.Clamp(below + delta, 0, levels.Length - 1);
        }
        else
        {
            next = Math.Clamp(_zoomIdx + delta, 0, levels.Length - 1);
            if (next == _zoomIdx) return;
        }
        if (anchor is { } a)
        {
            // Keep the image point under the anchor; the ratio is from the shown scale, which may be the fitted one.
            var o = ImageOrigin;
            double ratio = levels[next] / before;
            _pan = new Point(a.X - (a.X - o.X) * ratio, a.Y - (a.Y - o.Y) * ratio);
        }
        _zoomIdx = next;
        ClampPan();
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>
    /// Keeps the image from being panned out of the panel, the canvases' rule: an image
    /// smaller than the panel stays fully inside, a larger one always covers it.
    /// </summary>
    private void ClampPan()
    {
        if (_bitmap is null || _width <= 0 || _height <= 0) return;
        double viewWidth = Bounds.Width, viewHeight = Bounds.Height;
        if (viewWidth <= 0 || viewHeight <= 0) return;
        double z = Zoom;
        var o = ImageOrigin;
        _pan = new Point(
            _pan.X + SpriteView.ClampAxis(o.X, _width * z, viewWidth),
            _pan.Y + SpriteView.ClampAxis(o.Y, _height * z, viewHeight));
    }

    /// <summary>Back to the fitted view: the whole image across the panel, with no pan.</summary>
    public void ResetView()
    {
        _zoomIdx = FitIndex;
        _pan = default;
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Moves the image into the middle of the panel without changing zoom.</summary>
    public void CenterImage()
    {
        if (_width == 0 || _height == 0) return;
        double z = Zoom;
        _pan = new Point((Bounds.Width - _width * z) / 2, (Bounds.Height - _height * z) / 2);
        ClampPan();
        InvalidateVisual();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // A resize can leave a panned image beyond the new edge
        ClampPan();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_bitmap is null || _width == 0) return new Size(0, MinHeight);
        double w = double.IsInfinity(availableSize.Width) ? _width : availableSize.Width;
        // Fitted, the image tracks the panel width; a stepped zoom keeps its own scale.
        double z = _zoomIdx == FitIndex && w > 0 ? w / _width : Zoom;
        return new Size(w, Math.Max(_height * z, MinHeight));
    }

    public override void Render(DrawingContext ctx)
    {
        ctx.FillRectangle(Background, new Rect(Bounds.Size));
        if (_bitmap is null || _width == 0) return;
        double z = Zoom;
        ctx.DrawImage(_bitmap, new Rect(0, 0, _width, _height),
            new Rect(ImageOrigin, new Size(_width * z, _height * z)));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_bgra is null || _width == 0 || Bounds.Width <= 0) return;

        var p = e.GetCurrentPoint(this);

        // Middle button, as on the sprite canvas: a click centers the image, a drag pans it.
        if (p.Properties.IsMiddleButtonPressed)
        {
            _panning = true;
            _panMoved = false;
            _panFrom = p.Position;
            Cursor = new Cursor(StandardCursorType.Hand);
            e.Pointer.Capture(this);
            return;
        }

        if (p.Properties.IsRightButtonPressed)
        {
            ImageContextRequested?.Invoke();
            return;
        }

        if (!p.Properties.IsLeftButtonPressed) return;

        double z = Zoom;
        var o = ImageOrigin;
        int x = (int)((p.Position.X - o.X) / z), y = (int)((p.Position.Y - o.Y) / z);
        if (x < 0 || x >= _width || y < 0 || y >= _height) return;

        int off = (y * _width + x) * 4;
        ColorPicked?.Invoke(new Rgba(_bgra[off + 2], _bgra[off + 1], _bgra[off], _bgra[off + 3]));
    }

    /// <summary>
    /// The tip sits over the very image being sampled from, and Avalonia keeps it up
    /// until the pointer leaves the control, so close it on any movement.
    /// </summary>
    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);

        if (_panning)
        {
            var p = e.GetPosition(this);
            if (Point.Distance(p, _panFrom) > ClickSlop) _panMoved = true;
            _pan += p - _panFrom;
            ClampPan();
            _panFrom = p;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_panning) return;
        _panning = false;
        Cursor = Cursor.Default;
        e.Pointer.Capture(null);
        // A middle click that never traveled centers the image, as the canvases' does.
        if (!_panMoved) CenterImage();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        int steps = _zoomSteps.Add(e.Delta.Y); // fractional touchpad deltas add up to a step, as on the canvas
        if (steps != 0) StepZoom(steps, SpriteView.ZoomAroundCursor ? e.GetPosition(this) : null);
        e.Handled = true;
    }

    /// <summary>macOS touchpad pinch, stepped like the wheel.</summary>
    private void OnPinch(object? sender, PointerDeltaEventArgs e)
    {
        int steps = _zoomSteps.Add(e.Delta.X / SpriteView.PinchZoomStep);
        if (steps != 0) StepZoom(steps, SpriteView.ZoomAroundCursor ? e.GetPosition(this) : null);
        e.Handled = true;
    }
}
