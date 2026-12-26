using System.Globalization;
using Air;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Sff;

namespace Editor;

/// <summary>
/// A rectangle drawn over the sprite, in coordinates relative to its axis. The
/// engine measures collision boxes from the axis rather than the sprite's corner,
/// and does not shift them by an animation element's offset.
/// </summary>
public sealed class BoxOverlay
{
    public int X1, Y1, X2, Y2;
    public Color Color;

    /// <summary>Position within its own kind (Clsn1[i] / Clsn2[i]), for the on-screen label.</summary>
    public int Index;

    /// <summary>Whatever the owner needs to map this back to its own model.</summary>
    public object? Tag;

    public int Left => Math.Min(X1, X2);
    public int Top => Math.Min(Y1, Y2);
    public int Right => Math.Max(X1, X2);
    public int Bottom => Math.Max(Y1, Y2);

    public void Normalize() => (X1, Y1, X2, Y2) = (Left, Top, Right, Bottom);
}

/// <summary>Which part of a box a drag has hold of.</summary>
internal enum BoxGrip
{
    None, Body,
    Left, Right, Top, Bottom,
    TopLeft, TopRight, BottomLeft, BottomRight,
}

/// <summary>The basic pixel tools available in Paint Mode.</summary>
public enum PaintTool { Pencil, Eraser, Fill, Eyedropper, Replace, Selection }

/// <summary>Where a Pencil or Eraser stroke last painted. A Shift+click line starts there, for the same sprite, size and tool</summary>
public readonly record struct BrushPoint(Sprite Sprite, int Width, int Height, int X, int Y, PaintTool Tool);

/// <summary>A pixel region in sprite-local coordinates; Mask (Width×Height, row-major) limits it to a lasso shape.</summary>
public readonly record struct PixelSelection(int X, int Y, int Width, int Height, bool[]? Mask = null)
{
    /// <summary>True when the pixel at (x, y), relative to X and Y, is selected.</summary>
    public bool Contains(int x, int y) =>
        x >= 0 && y >= 0 && x < Width && y < Height && (Mask is null || Mask[y * Width + x]);

    /// <summary>Keeps the top-left width×height part, cropping the mask to match.</summary>
    public PixelSelection Cropped(int width, int height)
    {
        if (width == Width && height == Height) return this;
        bool[]? mask = null;
        if (Mask is not null)
        {
            mask = new bool[width * height];
            for (int y = 0; y < Math.Min(height, Height); y++)
                for (int x = 0; x < Math.Min(width, Width); x++)
                    mask[y * width + x] = Mask[y * Width + x];
        }
        return this with { Width = width, Height = height, Mask = mask };
    }
}

/// <summary>
/// A pasted block floating over the sprite until it is stamped or dropped. X and Y are
/// sprite coordinates and change as the block is dragged; the pixels themselves don't.
/// </summary>
public sealed class FloatingPaste(byte[] data, bool trueColor, int width, int height, bool[]? mask, int x, int y)
{
    public byte[] Data { get; } = data;
    public bool TrueColor { get; } = trueColor;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public bool[]? Mask { get; } = mask;
    public int X { get; set; } = x;
    public int Y { get; set; } = y;
}

/// <summary>
/// The pixel data Paint Mode edits: a sprite's indexed bytes (one per pixel,
/// index 0 transparent) or its true-color bytes (BGRA, four per pixel, a zeroed
/// pixel transparent — what the eraser writes and what 24-bit sources arrive
/// with). Layers are indexed-only, so a true-color paint session never has one.
/// </summary>
public sealed class PaintPixels(byte[] data, bool trueColor)
{
    public byte[] Data { get; } = data;
    public bool TrueColor { get; } = trueColor;

    /// <summary>Wraps the sprite's pixel array without copying it, so edits write straight to the sprite. Null when undecoded.</summary>
    public static PaintPixels? From(Sprite sprite) =>
        sprite.Direct is { } direct ? new PaintPixels(direct, true) :
        sprite.Indexed is { } indexed ? new PaintPixels(indexed, false) : null;

    public PaintPixels Snapshot() => new((byte[])Data.Clone(), TrueColor);

    /// <summary>Byte-for-byte equality, kind included so an indexed array can't equal a true-color one.</summary>
    public bool Same(PaintPixels other) => TrueColor == other.TrueColor && other.Data.AsSpan().SequenceEqual(Data);

    /// <summary>Whether the pixel's stored bytes are already the transparent form. It ignores alpha alone: the eraser clears to 0,0,0,0 even when a true-color pixel has RGB left under alpha 0.</summary>
    public bool IsCleared(int i) =>
        TrueColor ? i * 4 + 3 < Data.Length && Data[i * 4] == 0 && Data[i * 4 + 1] == 0 && Data[i * 4 + 2] == 0 && Data[i * 4 + 3] == 0
                  : Data[i] == Sprite.TransparentIndex;

    /// <summary>4-connected flood fill of the region matching the start pixel's bytes. With a mask it marks the region instead of writing <paramref name="replacement"/>; false when nothing would change.</summary>
    public static bool FloodFill(byte[] data, int w, int h, int bpp, int startX, int startY, byte[]? replacement, bool[]? mask = null)
    {
        int start = (startY * w + startX) * bpp;
        byte[] target = new byte[bpp];
        Array.Copy(data, start, target, 0, bpp);
        if (mask is null && SamePixel(data, bpp, start, replacement!)) return false;

        var stack = new Stack<(int X, int Y)>();
        stack.Push((startX, startY));
        while (stack.Count > 0)
        {
            var (x, y) = stack.Pop();
            if (x < 0 || x >= w || y < 0 || y >= h) continue;
            int i = y * w + x;
            if (!SamePixel(data, bpp, i * bpp, target)) continue;
            if (mask is not null)
            {
                if (mask[i]) continue;
                mask[i] = true;
            }
            else Array.Copy(replacement!, 0, data, i * bpp, bpp);
            stack.Push((x + 1, y)); stack.Push((x - 1, y));
            stack.Push((x, y + 1)); stack.Push((x, y - 1));
        }
        return true;
    }

    private static bool SamePixel(byte[] data, int bpp, int offset, byte[] pixel)
    {
        for (int k = 0; k < bpp; k++)
            if (data[offset + k] != pixel[k]) return false;
        return true;
    }

    /// <summary>Makes the pixel at sprite-linear index i transparent, in the kind's own transparent form.</summary>
    public void Erase(int i)
    {
        if (TrueColor)
        {
            int o = i * 4;
            if (o + 3 < Data.Length) { Data[o] = Data[o + 1] = Data[o + 2] = Data[o + 3] = 0; }
        }
        else Data[i] = Sprite.TransparentIndex;
    }
}

/// <summary>
/// Draws one sprite with its axis at a crosshair, an optional translucent
/// "onion skin" sprite behind it, and any collision boxes over it.
///
/// Pointer interaction is context-sensitive rather than mode-gated: a box (or
/// its handle) under the pointer takes the click and drags or resizes; failing
/// that, the sprite itself takes the click and drags either its axis or, in
/// animation-offset mode, the element's offset; failing that, the drag pans the
/// view. There is no separate "now editing boxes" toggle to turn on first.
/// </summary>
public class SpriteView : Control
{
    /// <summary>Selectable scales, ascending (settings.json ZoomLevels; set once at startup, before any view exists). Below 1 the sprite is shrunk so large ones fit.</summary>
    public static double[] ZoomLevels { get; set; } = Settings.DefaultZoomLevels;

    /// <summary>Index of the step nearest actual size (1), for Actual Size and new views.</summary>
    private static int ZoomOne
    {
        get
        {
            int best = 0;
            for (int i = 1; i < ZoomLevels.Length; i++)
                if (Math.Abs(Math.Log(ZoomLevels[i])) < Math.Abs(Math.Log(ZoomLevels[best]))) best = i;
            return best;
        }
    }

    private const int HandleSize = 8; // screen pixels, fixed regardless of zoom

    /// <summary>Onion-skin overlay opacity (settings.json OnionOpacity; set at startup).</summary>
    public static double OnionOpacity { get; set; } = Settings.DefaultOnionOpacity;

    /// <summary>
    /// Both set from outside (MainWindow.ApplyTheme) so the canvas — and the
    /// checkerboard drawn over it — follows the app's theme, instead of
    /// Background changing per theme while the checkerboard's second color
    /// stayed a fixed dark shade regardless (harsh in the Light theme, which
    /// is what this was actually about).
    /// </summary>
    public IBrush Background { get; set; } = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x28));
    public IBrush CheckerDark { get; set; } = new SolidColorBrush(Color.FromRgb(0x27, 0x27, 0x30));
    private DrawingBrush? _checkerBrush;
    private IBrush? _checkerBrushColor;
    private int _checkerBrushSize;
    private static readonly IPen EdgePen = new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0xff, 0xff, 0xff)));
    /// <summary>Opacity of the full-length guides relative to the crosshair color.</summary>
    private const double GuideOpacity = 0x60 / 255.0;

    /// <summary>Black base + white dashes on top, so the brush outline reads against any sprite color or theme.</summary>
    private static readonly IPen BrushOutlineBase = new Pen(Brushes.Black, 1);
    private static readonly IPen BrushOutlineDash = new Pen(Brushes.White, 1, new DashStyle([2, 2], 0));
    private const double LineEndRadius = 6.5; // GIMP's 13 px circles

    private Sprite? _sprite;
    private WriteableBitmap? _bitmap;
    /// <summary>Bounds of the drawn pixels in sprite coordinates, or the whole sprite when none are drawn. Set by RefreshBitmap.</summary>
    private Rect _content;
    /// <summary>_bitmap belongs to _bitmapCache, which disposes it.</summary>
    private bool _bitmapCached;
    private readonly record struct CachedBitmap(WriteableBitmap Bitmap, Rect Content);
    private Dictionary<(Sprite, Palette?, bool), CachedBitmap>? _bitmapCache;

    /// <summary>While on, decoded bitmaps are kept per sprite, palette and mask and reused.
    /// Only for when pixels can't change (playback); turning it off frees them.</summary>
    public bool CacheBitmaps
    {
        get => _bitmapCache is not null;
        set
        {
            if (value) { _bitmapCache ??= new(); return; }
            if (_bitmapCache is null) return;
            foreach (var entry in _bitmapCache.Values)
                if (!ReferenceEquals(entry.Bitmap, _bitmap)) entry.Bitmap.Dispose();
            _bitmapCache = null;
            _bitmapCached = false; // the shown bitmap is ours again
        }
    }
    /// <summary>Color-inverted copy of _bitmap, alpha untouched — the Sub blend's darkening pass multiplies by this instead of the real colors.</summary>
    private WriteableBitmap? _invertedBitmap;
    /// <summary>Solid-black copy of _bitmap, alpha untouched — masks the Add/Sub dest pre-scale to the sprite's own opaque pixels.</summary>
    private WriteableBitmap? _silhouetteBitmap;
    /// <summary>Grayscale (RGB average, as the engine's gray uniform) then inverted copy — SubAdd's subtract pass.</summary>
    private WriteableBitmap? _grayInvertedBitmap;
    /// <summary>Built on first use: only Add/Sub/SubAdd frames need them.</summary>
    private WriteableBitmap InvertedBitmap => _invertedBitmap ??= MakeBitmap(_sprite!, Invert(_sprite!.ToBgra(_palette, _showMask)));
    private WriteableBitmap GrayInvertedBitmap => _grayInvertedBitmap ??= MakeBitmap(_sprite!, Invert(Gray(_sprite!.ToBgra(_palette, _showMask))));
    private WriteableBitmap SilhouetteBitmap => _silhouetteBitmap ??= MakeBitmap(_sprite!, Blacken(_sprite!.ToBgra(_palette, _showMask)));
    private Palette? _palette;
    private bool _showMask;

    /// <summary>
    /// When set, a left click/drag over the sprite paints instead of dragging
    /// the axis. Panning (a click outside the sprite) and box editing are
    /// unaffected either way.
    /// </summary>
    private bool _paintMode;
    public bool PaintMode
    {
        get => _paintMode;
        set
        {
            _paintMode = value;
            if (!value) LastBrushPoint = null;
            UpdateSelectionTimer();
        }
    }
    private PaintTool _activeTool = PaintTool.Pencil;
    public PaintTool ActiveTool
    {
        get => _activeTool;
        set
        {
            if (_activeTool != value) LastBrushPoint = null; // each tool starts fresh, as in GIMP
            _activeTool = value;
            UpdateSelectionTimer();
        }
    }

    /// <summary>Palette index the Pencil/Fill tools paint with.</summary>
    public int PaintColorIndex
    {
        get => _paintColorIndex;
        set
        {
            if (_paintColorIndex == value) return;
            _paintColorIndex = value;
            PaintColorChanged?.Invoke();
        }
    }
    private int _paintColorIndex;

    /// <summary>The color Pencil and Fill paint with on a true-color sprite. Its alpha is painted as is, not blended</summary>
    public Rgba PaintColor
    {
        get => _paintColor;
        set
        {
            if (_paintColor == value) return;
            _paintColor = value;
            PaintColorChanged?.Invoke();
        }
    }
    private Rgba _paintColor = new(0, 0, 0, 255);

    /// <summary>Raised when PaintColorIndex or PaintColor changes, so the paint color square can follow it</summary>
    public event Action? PaintColorChanged;

    /// <summary>
    /// When true, the next left click on the sprite is a one-shot Eyedropper
    /// pick (regardless of PaintMode/ActiveTool) and this clears itself
    /// afterward. Used by the color replacer's "click a square, then click
    /// the sprite" slots, so arming a slot doesn't require Paint Mode to
    /// already be on or the tool to already be Eyedropper.
    /// </summary>
    public bool ArmedForExternalPick { get; set; }

    /// <summary>Side length of the Pencil/Eraser's square brush, in sprite pixels. Fill and Eyedropper ignore it.</summary>
    public int BrushSize { get; set; } = 1;

    /// <summary>
    /// The Replace tool's (from index -> to index) pairs. Painting with this
    /// tool stamps the same square brush as Pencil, but only touches pixels
    /// whose CURRENT index is a key here, replacing it with the paired value —
    /// everything else under the brush is left alone. Null/empty means the
    /// brush touches nothing (nowhere to look anything up).
    /// </summary>
    public IReadOnlyDictionary<byte, byte>? ReplaceMap { get; set; }

    /// <summary>New → Old, for Shift-strokes with Replace. Leaves out a New that several pairs share.</summary>
    public IReadOnlyDictionary<byte, byte>? InverseReplaceMap { get; set; }

    /// <summary>Shift is held over the canvas: Replace runs New → Old, and Pencil and Eraser draw a line from the last point.</summary>
    private bool _inverseHeld;
    /// <summary>The current Replace stroke runs New → Old (fixed at the press).</summary>
    private bool _inverseStroke;

    /// <summary>Raised when a Shift-stroke with Replace starts.</summary>
    public event Action? InverseReplaceStarted;

    /// <summary>The current stroke is a Replace double-click, which replaces across the whole layer instead of under the brush</summary>
    public bool ReplaceAllStroke { get; private set; }
    /// <summary>The pixels as they were before the last Replace click, so a double-click can undo that click's square first</summary>
    private byte[]? _replaceClickBefore;
    private byte[]? _replaceClickTarget;

    /// <summary>
    /// Pixels the paint tools write to when a top layer is active; null paints the
    /// sprite's own pixels. The eyedropper always reads the sprite's flattened pixels.
    /// </summary>
    public byte[]? PaintTarget { get; set; }

    private FloatingPaste? _floatingPaste;
    private WriteableBitmap? _floatingBitmap;
    /// <summary>The block data and palette _floatingBitmap was built from.</summary>
    private byte[]? _floatingBitmapData;
    private Palette? _floatingBitmapPalette;
    private bool _floatingBitmapShowMask;

    /// <summary>Draws a pasted block over the sprite, or clears it with null. Its X and Y may change between calls.</summary>
    public void SetFloatingPaste(FloatingPaste? paste)
    {
        _floatingPaste = paste;
        RebuildFloatingBitmap();
        InvalidateVisual();
    }

    private void RebuildFloatingBitmap()
    {
        if (_floatingPaste is not { Width: > 0, Height: > 0 } floating)
        {
            _floatingBitmap?.Dispose();
            _floatingBitmap = null;
            _floatingBitmapData = null;
            _floatingBitmapPalette = null;
            return;
        }
        if (ReferenceEquals(_floatingBitmapData, floating.Data) && ReferenceEquals(_floatingBitmapPalette, _palette)
            && _floatingBitmapShowMask == _showMask) return;

        _floatingBitmap?.Dispose();
        var bgra = new byte[floating.Width * floating.Height * 4];
        if (floating.TrueColor)
        {
            Array.Copy(floating.Data, bgra, Math.Min(floating.Data.Length, bgra.Length));
            if (_showMask)
                for (int i = 3; i < bgra.Length; i += 4)
                    if (bgra[i] != 0) bgra[i] = 255; // raw view; alpha 0 still leaves what is under it
        }
        else
        {
            var colors = _palette?.Colors ?? [];
            int count = Math.Min(floating.Width * floating.Height, floating.Data.Length);
            for (int i = 0; i < count; i++)
            {
                int index = floating.Data[i];
                if (index == Sprite.TransparentIndex) continue; // Commit leaves what is under it
                var c = index < colors.Length ? colors[index] : default;
                bgra[i * 4] = c.B;
                bgra[i * 4 + 1] = c.G;
                bgra[i * 4 + 2] = c.R;
                bgra[i * 4 + 3] = _showMask ? (byte)255 : c.A;
            }
        }
        _floatingBitmap = new WriteableBitmap(new PixelSize(floating.Width, floating.Height),
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using (var fb = _floatingBitmap.Lock())
            System.Runtime.InteropServices.Marshal.Copy(bgra, 0, fb.Address, bgra.Length);
        _floatingBitmapData = floating.Data;
        _floatingBitmapPalette = _palette;
        _floatingBitmapShowMask = _showMask;
    }

    /// <summary>Raised after a paint tool changes pixels and before the canvas redraws, so the owner can flatten layers first.</summary>
    public event Action? PixelsPainted;

    private bool _painting;
    /// <summary>Last point the stroke covered, so the next pointer sample can fill the gap between them</summary>
    private Point? _lastStrokePoint;
    /// <summary>Where the last Pencil or Eraser stroke ended, or null when there is none to continue from.</summary>
    public BrushPoint? LastBrushPoint { get; private set; }

    /// <summary>Undo, Redo and Reset put the point back too. A point on another sprite is left alone; unlessForgotten also leaves a forgotten one forgotten.</summary>
    public void RestoreBrushPoint(Sprite sprite, BrushPoint? point, bool unlessForgotten = false)
    {
        if (LastBrushPoint is { } now ? !ReferenceEquals(now.Sprite, sprite) : unlessForgotten) return;
        LastBrushPoint = point;
        InvalidateVisual();
    }

    /// <summary>While a stroke stamps its path, pixels changed wait for one refresh at the end of the move</summary>
    private bool _deferPaintRefresh;
    private bool _strokeChanged;
    /// <summary>Set when the stroke in progress is an Eyedropper pick: it moves the color but
    /// changes no pixel, so it must not open a pending paint session or mark the file changed.</summary>
    private bool _pickingStroke;
    private bool _selecting;
    private bool _movingSelection;
    /// <summary>In sprite pixels, not screen points, so zooming mid-drag can't move it</summary>
    private (int X, int Y)? _selectionStart;
    private PixelSelection _selectionMoveOriginal;
    private (int X, int Y) _selectionMoveStart;
    private PixelSelection? _selection;
    /// <summary>The lasso path in progress, in sprite pixel units; null when not drawing a lasso.</summary>
    private List<Point>? _lassoPoints;
    /// <summary>The polygonal lasso path in progress, in sprite pixel units; null when not drawing.</summary>
    private List<Point>? _polygonPoints;
    private bool[]? _outlineMask;
    private List<(int X1, int Y1, int X2, int Y2, int Inward)> _outlineRuns = [];
    private DispatcherTimer? _selectionTimer;
    private double _selectionDashOffset;

    /// <summary>Press position for telling a Select click (clears) from a drag.</summary>
    private Point _selectPressPos;
    private bool _selectDragged;
    /// <summary>A press off the sprite that clears the selection on release unless it turns into a pan.</summary>
    private bool _clearSelectionOnClick;
    /// <summary>The selection a Shift-started shape adds to; null when the shape replaces it</summary>
    private PixelSelection? _selectAddBase;

    /// <summary>Touchpad pinch magnification per zoom step (settings.json PinchZoomStep); shared by the reference image and waveform.</summary>
    public static double PinchZoomStep { get; set; } = Settings.DefaultPinchZoomStep;
    /// <summary>settings.json ZoomAroundCursor; shared by the reference image.</summary>
    public static bool ZoomAroundCursor { get; set; } = true;

    /// <summary>Pixels the pointer must move before a Select press counts as a drag (settings.json SelectionDragThresholdPixels).</summary>
    public static double SelectDragThreshold { get; set; } = Settings.DefaultSelectionDragThresholdPixels;
    /// <summary>Snap radius in screen pixels for closing a polygonal lasso by clicking near the first point.</summary>
    public static int PolygonLassoSnapRadiusPixels { get; set; } = Settings.DefaultPolygonLassoSnapRadiusPixels;
    /// <summary>Gap Zoom to Fit leaves around the sprite (settings.json ZoomToFitMarginPixels).</summary>
    public static double ZoomToFitMargin { get; set; } = Settings.DefaultZoomToFitMarginPixels;
    /// <summary>Selection outline dash animation interval in milliseconds (settings.json SelectionAnimationMilliseconds); 0 disables.</summary>
    public static int SelectionAnimationMilliseconds { get; set; } = Settings.DefaultSelectionAnimationMilliseconds;

    /// <summary>When set, a Select drag draws a freehand lasso instead of a rectangle.</summary>
    public bool LassoSelect { get; set; }
    /// <summary>When set, a Select click selects contiguous pixels with the same index.</summary>
    public bool MagicWandSelect { get; set; }
    private bool _polygonSelect;
    /// <summary>When set, a Select click builds a polygonal lasso with discrete corner points; turning it off drops a shape in progress.</summary>
    public bool PolygonSelect
    {
        get => _polygonSelect;
        set { _polygonSelect = value; if (!value && _polygonPoints is not null) { _polygonPoints = null; InvalidateVisual(); } }
    }
    private Point? _hoverPos;
    private Point? _cursorPosition;

    public event Action? PaintStrokeStarted;

    /// <summary>Asked before a stroke that changes pixels starts; false cancels it (the owner explains why).</summary>
    public Func<bool>? PaintStrokeAllowed { get; set; }
    public event Action? PaintStrokeFinished;
    public event Action? SelectionChanged;
    public event Action? SelectionMoved;
    /// <summary>A selection drag ended (SelectionMoved also fires on every move during it).</summary>
    public event Action? SelectionMoveFinished;
    /// <summary>Raised when a drag starts a new selection or a click clears it (not when an existing one is moved).</summary>
    public event Action? SelectionStarted;

    /// <summary>The current rectangular pixel selection, if any.</summary>
    public PixelSelection? Selection => _selection;

    /// <summary>
    /// Sets a pixel selection, clamped to the currently displayed sprite. A floating paste's
    /// marquee passes clampToSprite false, since the block may hang past the sprite's edge.
    /// </summary>
    public void SetSelection(PixelSelection? selection, bool clampToSprite = true)
    {
        _polygonPoints = null; // switching tools, leaving Paint Mode or pasting drops a polygon in progress
        if (selection is null || _sprite is null)
        {
            _selection = null;
        }
        else if (!clampToSprite)
        {
            _selection = selection.Value;
        }
        else
        {
            int width = Math.Clamp(selection.Value.Width, 1, _sprite.Width);
            int height = Math.Clamp(selection.Value.Height, 1, _sprite.Height);
            _selection = selection.Value.Cropped(width, height) with
            {
                X = Math.Clamp(selection.Value.X, 0, _sprite.Width - width),
                Y = Math.Clamp(selection.Value.Y, 0, _sprite.Height - height),
            };
        }
        SelectionChanged?.Invoke();
        InvalidateVisual();
        UpdateSelectionTimer();
    }

    /// <summary>Raised by the Eyedropper tool with the index it picked.</summary>
    public event Action<int>? ColorPicked;

    /// <summary>
    /// Raised instead of <see cref="ColorPicked"/> when the picked pixel has no palette index to
    /// report, i.e. a true-color sprite. Carries the color itself, which is the only thing a
    /// picker can be given there.
    /// </summary>
    public event Action<Rgba>? ColorPickedValue;

    private Sprite? _onionSprite;
    private WriteableBitmap? _onionBitmap;
    private Point _onionOffset;
    private Palette? _onionPalette;
    private bool _onionGrayscale;
    private bool _onionFlipH, _onionFlipV;
    private double _onionScaleX = 1, _onionScaleY = 1, _onionAngle;

    private int _zoomIdx = ZoomOne;
    private readonly ZoomSteps _zoomSteps = new();
    private Point _pan;
    private Point _dragFrom;
    /// <summary>Where a box or sprite drag took hold, in sprite pixels so zooming mid-drag can't move it</summary>
    private Point _grabPoint;

    private bool _panning;
    private bool _spaceHeld;
    private bool _draggingSprite;
    private BoxGrip _grip = BoxGrip.None;
    private int _boxPressIndex = -1;
    private bool _boxDragMoved;

    public event Action? AxisChanged;
    public event Action? AxisDragStarted;
    public event Action? AxisDragFinished;
    public event Action<int, int>? CursorPositionChanged;
    public event Action? CursorPositionCleared;

    /// <summary>
    /// When set, dragging the sprite body raises the offset events below
    /// instead of moving the sprite's own axis. Used by the Animations canvas,
    /// where a drag on the sprite should move the frame's offset, not the
    /// sprite's axis — those are different things edited from different tabs.
    /// </summary>
    public bool DragChangesOffset { get; set; }
    private bool _offsetDraggingEnabled = true;
    public bool OffsetDraggingEnabled
    {
        get => _offsetDraggingEnabled;
        set
        {
            _offsetDraggingEnabled = value;
            if (!value && DragChangesOffset) _draggingSprite = false;
        }
    }
    public event Action? OffsetDragStarted;
    public event Action<int, int>? OffsetDelta; // dx, dy in sprite pixels since the last event
    public event Action? OffsetDragFinished;

    /// <summary>
    /// When true, this view can never write to the Sprite it's showing —
    /// not its axis, not its pixels, nothing. Every left-button gesture
    /// (drag, paint, box edit) collapses to plain panning; a left-drag never
    /// starts axis/offset dragging, painting, box editing, or a selection.
    /// Used by the Palettes tab's preview, which shows a Sprite by reference
    /// (possibly the exact object the Sprites tab has open) purely to check
    /// a palette against it — it has no business editing sprite data, and
    /// used to be able to drag the axis by accident (silently, with no undo
    /// entry). ApplyTool also checks this directly, as a second guard on the
    /// one method that actually writes pixels, independent of how it gets
    /// called.
    /// </summary>
    public bool ReadOnly { get; set; }

    public event Action? BoxSelected;
    public event Action? BoxChanged;
    public event Action? BoxEditStarted;
    public event Action? BoxEditFinished;
    public event Action<int, Point>? BoxContextRequested;

    public bool Checkerboard { get; set; } = true;
    /// <summary>Transparency checkerboard square size, in screen pixels (settings.json CheckerSize); at 100% zoom with CheckerFollowZoom.</summary>
    public int CheckerSize { get; set; } = Settings.DefaultCheckerSize;
    /// <summary>Checker squares scale with the zoom.</summary>
    public bool CheckerFollowZoom { get; set; }
    /// <summary>Checker squares start at the axis and move with the pan.</summary>
    public bool CheckerFollowPan { get; set; }
    public bool ShowBounds { get; set; }
    public bool FullCrosshair { get; set; }
    /// <summary>False hides the axis cross and the guides (palette preview).</summary>
    public bool ShowCrosshair { get; set; } = true;
    public CrosshairStyle Crosshair { get; set; } = CrosshairStyle.Default;
    /// <summary>Null = no background image.</summary>
    public CanvasBackground? BackgroundImage { get; set; }
    public bool ShowOnionSkin { get; set; }
    /// <summary>Draws the onion over the active image, so it shows through where the active one is opaque.</summary>
    public bool OnionOnTop { get; set; }

    /// <summary>This canvas's own onion opacity (Animations tab); null = the shared OnionOpacity.</summary>
    public double? OnionOpacityOverride { get; set; }

    private IList<BoxOverlay> _ghostBoxes = new List<BoxOverlay>();

    /// <summary>Onion-skinned Clsn: another frame's boxes, drawn dashed; never clickable.</summary>
    public IList<BoxOverlay> GhostBoxes
    {
        get => _ghostBoxes;
        set { _ghostBoxes = value ?? new List<BoxOverlay>(); InvalidateVisual(); }
    }

    private IList<BoxOverlay> _boxes = new List<BoxOverlay>();
    private readonly HashSet<int> _selectedBoxes = [];
    private readonly HashSet<int> _editingBoxes = [];

    public IList<BoxOverlay> Boxes
    {
        get => _boxes;
        set
        {
            _boxes = value ?? new List<BoxOverlay>();
            _selectedBoxes.Clear();
            _editingBoxes.Clear();
            SelectedBox = -1;
            BoxSelected?.Invoke();
            InvalidateVisual();
        }
    }

    public int SelectedBox { get; private set; } = -1;
    public IReadOnlyCollection<int> SelectedBoxes => _selectedBoxes;
    public IReadOnlyCollection<int> EditingBoxes => _editingBoxes;

    public Point ElementOffset { get; set; }
    public bool FlipH { get; set; }
    public bool FlipV { get; set; }
    public double ElementScaleX { get; set; } = 1;
    public double ElementScaleY { get; set; } = 1;

    /// <summary>Degrees, counter-clockwise (confirmed against engine convention).</summary>
    public double ElementAngle { get; set; }

    /// <summary>
    /// Rough approximation only, not engine-accurate. See DrawBlended() for
    /// what's exact and what's a stand-in.
    /// </summary>
    public Blend ElementBlend { get; set; } = Blend.None;

    public double Zoom => _zoomable ? ZoomLevels[_zoomIdx] : 1;

    /// <summary>Whether a sprite is shown that the view commands (Actual Size, Zoom to Fit) can act on.</summary>
    public bool HasSprite => _sprite is { Width: > 0, Height: > 0 };

    /// <summary>Something to zoom: a sprite, or a view kept without one (an animation frame whose sprite is missing).</summary>
    private bool _zoomable;

    /// <summary>Raised whenever the zoom level changes, so a status line can follow.</summary>
    public event Action? ZoomChanged;

    public SpriteView()
    {
        Focusable = true;
        ClipToBounds = true;
        // Covers Avalonia's own first open as well as RestartTipTimer's.
        ToolTip.AddToolTipOpeningHandler(this, (_, e) => { if (!TipAllowedHere()) e.Cancel = true; });
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
        AddHandler(Gestures.PointerTouchPadGestureMagnifyEvent, OnPinch);
    }

    /// <summary>Shows a sprite, rebuilding the bitmap from the given palette.</summary>
    /// <param name="preserveZoom">Keep the view zoomable even without a sprite; otherwise a null sprite resets the zoom.</param>
    public void Show(Sprite? sprite, Palette? palette, bool showMask, bool preserveZoom = false)
    {
        bool changedSprite = !ReferenceEquals(_sprite, sprite);
        _sprite = sprite;
        _zoomable = sprite is not null || preserveZoom;
        if (!_zoomable && _zoomIdx != ZoomOne)
        {
            _zoomIdx = ZoomOne;
            _pan = default;
        }
        if (changedSprite)
        {
            LastBrushPoint = null; // coming back later, the old point would be a surprise
            _selection = null;
            _polygonPoints = null;
            _selectAddBase = null;
            SetFloatingPaste(null); // a block belongs to the sprite it was pasted into
            SelectionChanged?.Invoke();
            UpdateSelectionTimer();
        }
        _palette = palette;
        _showMask = showMask;
        RefreshBitmap();
        RebuildFloatingBitmap(); // a new palette repaints a floating block
        InvalidateVisual();
    }

    /// <summary>
    /// Redecodes the bitmap from the current sprite/palette, e.g. after painting.
    /// Drops the inverted and silhouette copies; DrawBlended rebuilds them on demand
    /// with the same alpha channel as _bitmap, so they line up pixel-for-pixel with it.
    /// </summary>
    private void RefreshBitmap()
    {
        if (!_bitmapCached) _bitmap?.Dispose();
        _invertedBitmap?.Dispose();
        _silhouetteBitmap?.Dispose();
        _grayInvertedBitmap?.Dispose();
        _bitmap = _invertedBitmap = _silhouetteBitmap = _grayInvertedBitmap = null;
        _bitmapCached = false;
        _content = default;
        if (_sprite is not { Width: > 0, Height: > 0 } || !_sprite.HasPixels) return;

        if (_bitmapCache is not null)
        {
            var key = (_sprite, _palette, _showMask);
            if (!_bitmapCache.TryGetValue(key, out var entry))
            {
                var cached = _sprite.ToBgra(_palette, _showMask);
                _bitmapCache[key] = entry = new CachedBitmap(
                    MakeBitmap(_sprite, cached), OpaqueBounds(cached, _sprite.Width, _sprite.Height));
            }
            _bitmap = entry.Bitmap;
            _content = entry.Content;
            _bitmapCached = true;
            return;
        }
        var pixels = _sprite.ToBgra(_palette, _showMask);
        _content = OpaqueBounds(pixels, _sprite.Width, _sprite.Height);
        _bitmap = MakeBitmap(_sprite, pixels);
    }

    /// <summary>
    /// Bounds of the pixels that are actually drawn, in sprite coordinates, or the whole
    /// sprite when none are: transparent margins don't count as image for the clamp.
    /// </summary>
    private static Rect OpaqueBounds(byte[] bgra, int width, int height)
    {
        int x0 = width, y0 = -1, x1 = -1, y1 = -1;
        for (int y = 0; y < height; y++)
        {
            int row = y * width * 4, first = -1, last = -1;
            for (int x = 0; x < width; x++)
                if (bgra[row + x * 4 + 3] != 0) { first = x; break; }
            if (first < 0) continue;
            for (int x = width - 1; x > first; x--)
                if (bgra[row + x * 4 + 3] != 0) { last = x; break; }
            if (last < 0) last = first;
            if (first < x0) x0 = first;
            if (last > x1) x1 = last;
            if (y0 < 0) y0 = y;
            y1 = y;
        }
        return x1 < 0 ? new Rect(0, 0, width, height) : new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    /// <summary>Sets RGB to their average in place, keeping alpha as-is.</summary>
    private static byte[] Gray(byte[] bgra)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
            bgra[i] = bgra[i + 1] = bgra[i + 2] = (byte)((bgra[i] + bgra[i + 1] + bgra[i + 2]) / 3);
        return bgra;
    }

    /// <summary>Flips RGB to their complements in place, keeping alpha as-is.</summary>
    private static byte[] Invert(byte[] bgra)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            bgra[i] = (byte)(255 - bgra[i]);
            bgra[i + 1] = (byte)(255 - bgra[i + 1]);
            bgra[i + 2] = (byte)(255 - bgra[i + 2]);
        }
        return bgra;
    }

    /// <summary>Zeroes RGB in place, keeping alpha as-is — a black silhouette of the sprite.</summary>
    private static byte[] Blacken(byte[] bgra)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
            bgra[i] = bgra[i + 1] = bgra[i + 2] = 0;
        return bgra;
    }

    /// <summary>
    /// Shows a translucent reference sprite behind the main one, to help line
    /// up consecutive sprites or animation frames. Pass null to clear it.
    /// Grayscale strips color so the onion skin reads as a shape/outline
    /// reference rather than competing with the current sprite's own colors.
    /// </summary>
    /// <param name="reuse">Keep the current bitmap when sprite, palette and grayscale match; only safe while pixels can't change (playback).</param>
    /// <param name="flipH">Flip, scale and angle (degrees, counter-clockwise) of the ghost frame, drawn like the main sprite's.</param>
    public void ShowOnion(Sprite? sprite, Palette? palette, Point offset = default, bool grayscale = false, bool reuse = false,
        bool flipH = false, bool flipV = false, double scaleX = 1, double scaleY = 1, double angle = 0)
    {
        _onionFlipH = flipH; _onionFlipV = flipV; _onionScaleX = scaleX; _onionScaleY = scaleY; _onionAngle = angle;
        bool same = reuse && _onionBitmap is not null && ReferenceEquals(_onionSprite, sprite)
            && ReferenceEquals(_onionPalette, palette) && _onionGrayscale == grayscale;
        _onionSprite = sprite;
        _onionOffset = offset;
        if (same) { InvalidateVisual(); return; }
        _onionPalette = palette;
        _onionGrayscale = grayscale;
        _onionBitmap?.Dispose();
        _onionBitmap = sprite is { Width: > 0, Height: > 0 } && sprite.HasPixels
            ? MakeBitmap(sprite, grayscale ? Desaturate(sprite.ToBgra(palette, false)) : sprite.ToBgra(palette, false))
            : null;
        InvalidateVisual();
    }

    /// <summary>Converts a BGRA buffer to grayscale in place using standard luma weights, keeping alpha untouched.</summary>
    private static byte[] Desaturate(byte[] bgra)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            byte lum = (byte)Math.Clamp((int)Math.Round(0.114 * b + 0.587 * g + 0.299 * r), 0, 255);
            bgra[i] = lum; bgra[i + 1] = lum; bgra[i + 2] = lum;
        }
        return bgra;
    }

    private static WriteableBitmap MakeBitmap(Sprite sprite, byte[] pixels)
    {
        var bmp = new WriteableBitmap(new PixelSize(sprite.Width, sprite.Height),
            new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
        using var fb = bmp.Lock();
        System.Runtime.InteropServices.Marshal.Copy(pixels, 0, fb.Address, pixels.Length);
        return bmp;
    }

    /// <param name="anchor">Point in view coordinates that stays put (wheel and pinch); null keeps the axis in place.</param>
    public void StepZoom(int delta, Point? anchor = null)
    {
        if (!_zoomable) return; // nothing to zoom
        int next = Math.Clamp(_zoomIdx + delta, 0, ZoomLevels.Length - 1);
        if (next == _zoomIdx) return;
        if (anchor is { } a)
        {
            // Keep the sprite point under the anchor: new origin = anchor - (anchor - origin) * ratio.
            var o = Origin;
            double ratio = ZoomLevels[next] / ZoomLevels[_zoomIdx];
            _pan = new Point(a.X - (a.X - o.X) * ratio - Bounds.Width / 2, a.Y - (a.Y - o.Y) * ratio - Bounds.Height / 2);
        }
        _zoomIdx = next;
        ClampPan();
        RefreshCursorPosition();
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Zoom step and pan, so a project tab can keep its own view.</summary>
    public (int ZoomIndex, Point Pan) View
    {
        get => (_zoomIdx, _pan);
        set
        {
            _zoomIdx = Math.Clamp(value.ZoomIndex, 0, ZoomLevels.Length - 1); // the zoom levels may have changed in settings
            _pan = value.Pan;
            ClampPan();
            RefreshCursorPosition();
            ZoomChanged?.Invoke();
            InvalidateVisual();
        }
    }

    public void ResetView()
    {
        _pan = default;
        _zoomIdx = ZoomOne;
        ClampPan();
        RefreshCursorPosition();
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }

    public void ZoomToFit()
    {
        if (_sprite is not { Width: > 0, Height: > 0 } sprite || Bounds.Width < 16) return;
        double margin = ZoomToFitMargin;
        int best = 0;
        for (int i = 0; i < ZoomLevels.Length; i++)
            if (sprite.Width * ZoomLevels[i] <= Bounds.Width - margin &&
                sprite.Height * ZoomLevels[i] <= Bounds.Height - margin)
                best = i;
        _zoomIdx = best;
        _pan = default;
        ClampPan();
        RefreshCursorPosition();
        ZoomChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Puts the axis back at the canvas center without changing zoom, as a middle click does.</summary>
    public void CenterAxis()
    {
        _pan = default;
        RefreshCursorPosition();
        InvalidateVisual();
    }

    /// <summary>Moves the displayed sprite bounds to the canvas center without changing zoom.</summary>
    public void CenterImage()
    {
        if (_sprite is not { Width: > 0, Height: > 0 } || _bitmap is null) return;

        var image = ImageBounds();

        var imageCenter = new Point(image.X + image.Width / 2, image.Y + image.Height / 2);
        var canvasCenter = new Point(Bounds.Width / 2, Bounds.Height / 2);
        _pan += canvasCenter - imageCenter;
        RefreshCursorPosition();
        InvalidateVisual();
    }

    /// <summary>The displayed sprite's bounds on the canvas, including flip, scale and rotation.</summary>
    private Rect ImageBounds()
    {
        if (_sprite is not { Width: > 0, Height: > 0 } sprite || _bitmap is null) return default;
        return ImageRect(new Rect(0, 0, sprite.Width, sprite.Height));
    }

    /// <summary>The drawn pixels' bounds on the canvas, including flip, scale and rotation.</summary>
    private Rect ContentRect()
    {
        if (_sprite is not { Width: > 0, Height: > 0 } || _bitmap is null) return default;
        return ImageRect(_content);
    }

    /// <summary>A rect in sprite pixels as it shows on the canvas, including flip, scale and rotation.</summary>
    private Rect ImageRect(Rect source)
    {
        double z = Zoom;
        var image = SpriteRect();
        if (!(FlipH || FlipV || ElementScaleX != 1 || ElementScaleY != 1 || ElementAngle != 0))
            return new Rect(image.X + source.X * z, image.Y + source.Y * z, source.Width * z, source.Height * z);

        var local = LocalSpriteRect();
        var transform = ElementTransform();
        var shown = new Rect(local.X + source.X * z, local.Y + source.Y * z, source.Width * z, source.Height * z);
        Point[] corners =
        [
            transform.Transform(shown.TopLeft),
            transform.Transform(shown.TopRight),
            transform.Transform(shown.BottomLeft),
            transform.Transform(shown.BottomRight),
        ];
        double left = corners.Min(p => p.X), right = corners.Max(p => p.X);
        double top = corners.Min(p => p.Y), bottom = corners.Max(p => p.Y);
        return new Rect(left, top, right - left, bottom - top);
    }

    /// <summary>
    /// Keeps the sprite from being panned out of the canvas, as Photoshop's hand tool does:
    /// the drawn pixels stay fully inside when they fit, and cover the canvas when they don't,
    /// so empty canvas never shows past an edge. Transparent margins don't count, so they can
    /// leave the canvas while the art stays in view. The axis stays inside too whenever it
    /// fits alongside the art.
    /// </summary>
    private void ClampPan()
    {
        if (_sprite is not { Width: > 0, Height: > 0 } || _bitmap is null) return;
        double viewWidth = Bounds.Width, viewHeight = Bounds.Height;
        if (viewWidth <= 0 || viewHeight <= 0) return;
        var image = ContentRect();
        var content = image.Union(new Rect(Origin.X, Origin.Y, 0, 0));
        // Per axis: both when they fit, else just the drawn pixels
        _pan = new Point(
            _pan.X + (content.Width <= viewWidth
                ? ClampAxis(content.X, content.Width, viewWidth)
                : ClampAxis(image.X, image.Width, viewWidth)),
            _pan.Y + (content.Height <= viewHeight
                ? ClampAxis(content.Y, content.Height, viewHeight)
                : ClampAxis(image.Y, image.Height, viewHeight)));
    }

    /// <summary>Distance to move a start coordinate into the range where the image covers the view or fits fully inside it. Shared with the reference image.</summary>
    internal static double ClampAxis(double start, double size, double view)
    {
        // Not the scroll bar's range: that one is for -start, this one for start
        double end = view - size;
        return Math.Clamp(start, Math.Min(0, end), Math.Max(0, end)) - start;
    }

    /// <summary>One scroll axis: viewport start relative to the image start, over the range that keeps the image touching the viewport.</summary>
    public readonly record struct ScrollAxis(double Min, double Max, double Value, double Viewport, bool Needed);

    /// <summary>Raised after a render when a scroll axis changed.</summary>
    public event Action? ScrollInfoChanged;
    private (ScrollAxis, ScrollAxis) _scrollInfo;

    /// <summary>Scroll state for a bar; Needed is false when the whole image is visible. Same bounds as the clamp: drawn pixels, not transparent margins.</summary>
    public ScrollAxis GetScrollAxis(bool horizontal)
    {
        var img = ContentRect();
        double view = horizontal ? Bounds.Width : Bounds.Height;
        if (img.Width <= 0 || img.Height <= 0 || view <= 0) return default;
        double start = horizontal ? img.X : img.Y, size = horizontal ? img.Width : img.Height;
        double end = size - view;
        return new ScrollAxis(Math.Min(0, end), Math.Max(0, end), -start, view, start < -0.5 || start + size > view + 0.5);
    }

    /// <summary>Pans so the viewport starts at this value on the axis, as GetScrollAxis reports it.</summary>
    public void ScrollTo(bool horizontal, double value)
    {
        var img = ContentRect();
        if (img.Width <= 0 || img.Height <= 0) return;
        double d = -value - (horizontal ? img.X : img.Y);
        _pan = horizontal ? new Point(_pan.X + d, _pan.Y) : new Point(_pan.X, _pan.Y + d);
        ClampPan();
        RefreshCursorPosition();
        InvalidateVisual();
    }

    private void NotifyScrollInfo()
    {
        var info = (GetScrollAxis(true), GetScrollAxis(false));
        if (info == _scrollInfo) return;
        _scrollInfo = info;
        Dispatcher.UIThread.Post(() => ScrollInfoChanged?.Invoke());
    }

    public void SelectBox(int index) => SelectBoxes(
        index >= 0 ? new[] { index } : Array.Empty<int>(), index);

    public void SelectBoxes(IEnumerable<int> indices, int active)
    {
        _selectedBoxes.Clear();
        foreach (int index in indices)
            if (index >= 0 && index < Boxes.Count) _selectedBoxes.Add(index);
        SelectedBox = _selectedBoxes.Contains(active) ? active
            : _selectedBoxes.Count > 0 ? _selectedBoxes.First() : -1;
        BoxSelected?.Invoke();
        InvalidateVisual();
    }


    /// <summary>Moves every selected box by whole sprite pixels.</summary>
    public void NudgeSelectedBoxes(int dx, int dy)
    {
        if (_selectedBoxes.Count == 0 || (dx == 0 && dy == 0)) return;
        _editingBoxes.Clear();
        _editingBoxes.UnionWith(_selectedBoxes);
        BoxEditStarted?.Invoke();
        foreach (int index in _editingBoxes)
        {
            if (index < 0 || index >= Boxes.Count) continue;
            var box = Boxes[index];
            box.X1 += dx; box.X2 += dx;
            box.Y1 += dy; box.Y2 += dy;
        }
        BoxChanged?.Invoke();
        BoxEditFinished?.Invoke();
        _editingBoxes.Clear();
        InvalidateVisual();
    }

    // Snapped to whole device pixels so screen pixel centers never fall on sprite pixel borders.
    private Point Origin => new(SnapToDevice(Bounds.Width / 2 + _pan.X), SnapToDevice(Bounds.Height / 2 + _pan.Y));

    /// <summary>A screen point in sprite pixels from the canvas origin</summary>
    private Point ToSpriteUnits(Point p) => (p - Origin) / Zoom;

    private double RenderScale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    private double SnapToDevice(double v)
    {
        double s = RenderScale;
        return Math.Round(v * s) / s;
    }

    /// <summary>Half a device pixel when the pen covers an odd number of device pixels, else 0; shifting by it keeps the line sharp.</summary>
    private double HalfPixelFor(double penWidth)
    {
        double s = RenderScale;
        return ((long)Math.Round(penWidth * s) & 1) == 1 ? 0.5 / s : 0;
    }

    /// <summary>Moves a rectangle's outline onto the device pixels just inside its edges.</summary>
    private Rect InsetFor(Rect r, double penWidth)
    {
        double h = HalfPixelFor(penWidth);
        return h == 0 || r.Width < 2 * h || r.Height < 2 * h ? r : new Rect(r.X + h, r.Y + h, r.Width - 2 * h, r.Height - 2 * h);
    }

    /// <summary>A pen width rounded to whole device pixels, never below 1 px.</summary>
    private double DevicePen(double w) => Math.Max(1, Math.Round(Math.Max(1, w) * RenderScale)) / RenderScale;

    /// <summary>Shrinks a rectangle so a stroke of this width lies fully inside it; null when it doesn't fit.</summary>
    private static Rect? InsideStroke(Rect r, double penWidth)
    {
        double d = penWidth / 2;
        return r.Width < penWidth || r.Height < penWidth ? null : new Rect(r.X + d, r.Y + d, r.Width - penWidth, r.Height - penWidth);
    }

    private Rect SpriteRect()
    {
        if (_sprite is null || _bitmap is null) return default;
        double z = Zoom;
        var o = Origin;
        return new Rect(o.X + (ElementOffset.X - _sprite.AxisX) * z, o.Y + (ElementOffset.Y - _sprite.AxisY) * z,
                        _sprite.Width * z, _sprite.Height * z);
    }

    private bool SpriteContains(Point point)
    {
        if (_sprite is not { Width: > 0, Height: > 0 } || _bitmap is null) return false;
        if (!DragChangesOffset) return SpriteRect().Contains(point);
        if (ElementScaleX == 0 || ElementScaleY == 0) return false;
        return LocalSpriteRect().Contains(ElementTransform().Invert().Transform(point));
    }

    /// <summary>Whether a visible sprite pixel is under a screen point: drawn with alpha above 0, as ToBgra decides.</summary>
    private bool SpriteVisibleAt(Point point)
    {
        if (!SpriteContains(point) || _sprite is not { } sp) return false;
        var r = DragChangesOffset ? LocalSpriteRect() : SpriteRect();
        var local = DragChangesOffset ? ElementTransform().Invert().Transform(point) : point;
        int x = (int)((local.X - r.X) / Zoom), y = (int)((local.Y - r.Y) / Zoom);
        if (x < 0 || x >= sp.Width || y < 0 || y >= sp.Height) return false;
        if (_showMask) return true;
        int i = y * sp.Width + x;
        if (sp.Direct is { } bgra) return i * 4 + 3 < bgra.Length && bgra[i * 4 + 3] > 0;
        if (sp.Indexed is not { } indexed || i >= indexed.Length) return false;
        int c = indexed[i];
        var colors = _palette?.Colors ?? [];
        return c < colors.Length && colors[c].A > 0;
    }

    /// <summary>SpriteRect() without the element offset, for the transformed draw path.</summary>
    private Rect LocalSpriteRect()
    {
        if (_sprite is null || _bitmap is null) return default;
        double z = Zoom;
        var o = Origin;
        return new Rect(o.X - _sprite.AxisX * z, o.Y - _sprite.AxisY * z, _sprite.Width * z, _sprite.Height * z);
    }

    private Rect OnionLocalRect()
    {
        if (_onionSprite is null || _onionBitmap is null) return default;
        double z = Zoom;
        var o = Origin;
        return new Rect(o.X - _onionSprite.AxisX * z, o.Y - _onionSprite.AxisY * z, _onionSprite.Width * z, _onionSprite.Height * z);
    }

    private Rect OnionRect()
    {
        if (_onionSprite is null || _onionBitmap is null) return default;
        double z = Zoom;
        var o = Origin;
        return new Rect(o.X + (_onionOffset.X - _onionSprite.AxisX) * z, o.Y + (_onionOffset.Y - _onionSprite.AxisY) * z,
                        _onionSprite.Width * z, _onionSprite.Height * z);
    }

    /// <summary>
    /// A single affine matrix combining flip, scale and rotation, pivoted on
    /// the sprite's own local axis — deliberately not the axis plus the
    /// element's offset. Those are two different things: flip/scale/rotate
    /// happen around the sprite's own anchor point, and the per-frame offset is
    /// a separate translation applied afterward. Folding the offset into the
    /// pivot instead would make rotation and flip drag the offset around too.
    /// The offset is added into this matrix's translation terms directly, after
    /// the pivot math, rather than baked into the pivot itself.
    /// </summary>
    private Matrix ElementTransform() => ElementTransform(ElementOffset, FlipH, FlipV, ElementScaleX, ElementScaleY, ElementAngle);

    private Matrix ElementTransform(Point offset, bool flipH, bool flipV, double scaleX, double scaleY, double angle)
    {
        var pivot = Origin;
        double z = Zoom;
        double sx = scaleX * (flipH ? -1 : 1);
        double sy = scaleY * (flipV ? -1 : 1);
        // Engine angle is counter-clockwise; screen Y grows downward, so
        // negate before feeding the standard (screen-space) rotation matrix.
        double rad = -angle * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);

        double a = cos * sx, b = sin * sx, c = -sin * sy, d = cos * sy;
        double e = pivot.X - (a * pivot.X + c * pivot.Y) + offset.X * z;
        double f = pivot.Y - (b * pivot.X + d * pivot.Y) + offset.Y * z;
        return new Matrix(a, b, c, d, e, f);
    }

    /// <summary>
    /// Reproduces render.go's renderWithBlending as closely as Avalonia's
    /// bitmap blend modes allow — see per-case comments for what's exact and
    /// what's a stand-in. Not engine-accurate: no PalFX, and no true
    /// arithmetic subtract (the engine gets that from GL_FUNC_REVERSE_SUBTRACT,
    /// a blend *equation* Avalonia doesn't expose as a bitmap blend *mode*).
    /// </summary>
    private void DrawBlended(DrawingContext ctx, bool transformed, Rect src, Rect dst)
    {
        void DrawBitmap(WriteableBitmap bmp)
        {
            if (transformed)
                // ElementTransform() supplies the offset itself, so the rect it
                // draws must exclude it here or the offset would apply twice.
                using (ctx.PushTransform(ElementTransform()))
                    ctx.DrawImage(bmp, src, LocalSpriteRect());
            else
                ctx.DrawImage(bmp, src, dst);
        }

        void DrawSprite() => DrawBitmap(_bitmap!);

        var blend = ElementBlend;
        if (blend.Mode == BlendMode.None || _showMask) { DrawSprite(); return; } // mask on: raw opaque sprite, no blend

        double srcW = Math.Clamp(blend.Source / 255.0, 0, 1);
        double dstW = Math.Clamp(blend.Destination / 255.0, 0, 1);

        switch (blend.Mode)
        {
            case BlendMode.Add:
                // Exact: render.go's Add/Add1/AddAlpha (same TT_add, different
                // Source/Destination weights) all reduce to dst*D/255 + src*S/255.
                // The dst*D/255 term is a black overlay at (1-D/255) opacity,
                // shaped to the sprite's own silhouette (not the full bounding
                // rect) so it darkens only where the sprite is actually opaque —
                // its transparent/masked pixels pass the background through
                // untouched, same trick renderWithBlending itself uses (a
                // BlendZero/OneMinusSrcAlpha pass).
                if (dstW < 1)
                    using (ctx.PushOpacity(1 - dstW))
                        DrawBitmap(SilhouetteBitmap);
                using (ctx.PushRenderOptions(default(RenderOptions) with { BitmapBlendingMode = BitmapBlendingMode.Plus }))
                using (ctx.PushOpacity(srcW))
                    DrawSprite();
                break;

            case BlendMode.Subtract:
                // Same silhouette-shaped dst*D/255 pre-scale as Add. The src*S/255
                // subtraction itself is a stand-in: Avalonia exposes no true
                // arithmetic-subtract blend mode, and Render() has no way to
                // read back what's already drawn to do the subtraction by hand.
                // Multiplying by the sprite's color-inverted copy instead of its
                // real colors approximates dst-src rather than just darkening —
                // against a light backdrop a green sprite reads back purple, the
                // same complementary-color result the real subtract gives.
                if (dstW < 1)
                    using (ctx.PushOpacity(1 - dstW))
                        DrawBitmap(SilhouetteBitmap);
                using (ctx.PushRenderOptions(default(RenderOptions) with { BitmapBlendingMode = BitmapBlendingMode.Multiply }))
                using (ctx.PushOpacity(srcW))
                    DrawBitmap(InvertedBitmap);
                break;

            case BlendMode.SubAdd:
                // render.go: a grayscale subtract pass at dst weight, then a full-color
                // additive pass at src weight, with no silhouette pre-scale. The subtract
                // half is the same Multiply stand-in as plain Subtract, on a grayscale copy.
                using (ctx.PushRenderOptions(default(RenderOptions) with { BitmapBlendingMode = BitmapBlendingMode.Multiply }))
                using (ctx.PushOpacity(dstW))
                    DrawBitmap(GrayInvertedBitmap);
                using (ctx.PushRenderOptions(default(RenderOptions) with { BitmapBlendingMode = BitmapBlendingMode.Plus }))
                using (ctx.PushOpacity(srcW))
                    DrawSprite();
                break;
        }
    }

    /// <summary>
    /// Laid out as at 100% zoom with no pan (axis at the canvas center), then
    /// scaled by the zoom and/or moved with the pan when set to follow them.
    /// </summary>
    private void DrawBackgroundImage(DrawingContext ctx)
    {
        if (BackgroundImage is not { } bg) return;
        var img = bg.Image;
        double iw = img.PixelSize.Width, ih = img.PixelSize.Height;
        if (iw <= 0 || ih <= 0 || Bounds.Width <= 0 || Bounds.Height <= 0) return;

        var c = new Point(Bounds.Width / 2, Bounds.Height / 2);
        // Center pixel on the axis; floor keeps pixels on the sprite's grid. Tiling
        // reuses this rect as the tile size and origin.
        var rect = new Rect(c.X - Math.Floor(iw / 2), c.Y - Math.Floor(ih / 2), iw, ih);
        rect = rect.Translate(new Vector(bg.Offset.X, bg.Offset.Y));
        double z = bg.FollowZoom ? Zoom : 1;
        var anchor = bg.FollowPan ? Origin : c; // Origin = center + pan
        rect = new Rect(anchor.X + (rect.X - c.X) * z, anchor.Y + (rect.Y - c.Y) * z, rect.Width * z, rect.Height * z);
        if (rect.Width <= 0 || rect.Height <= 0) return;

        using (ctx.PushOpacity(bg.Opacity))
        {
            if (bg.Tile)
            {
                using (ctx.PushClip(new Rect(Bounds.Size)))
                {
                    double x0 = rect.X + Math.Floor(-rect.X / rect.Width) * rect.Width;
                    double y0 = rect.Y + Math.Floor(-rect.Y / rect.Height) * rect.Height;
                    var src = new Rect(0, 0, iw, ih);
                    for (double y = y0; y < Bounds.Height; y += rect.Height)
                        for (double x = x0; x < Bounds.Width; x += rect.Width)
                            ctx.DrawImage(img, src, new Rect(x, y, rect.Width, rect.Height));
                }
            }
            else
                ctx.DrawImage(img, new Rect(0, 0, iw, ih), rect);
        }
    }

    private IBrush CheckerBrush(int size)
    {
        if (_checkerBrush is not null && _checkerBrushSize == size && ReferenceEquals(_checkerBrushColor, CheckerDark))
            return _checkerBrush;

        var drawing = new DrawingGroup
        {
            Children =
            {
                new GeometryDrawing
                {
                    Brush = CheckerDark,
                    Geometry = new RectangleGeometry(new Rect(0, 0, size, size)),
                },
                new GeometryDrawing
                {
                    Brush = CheckerDark,
                    Geometry = new RectangleGeometry(new Rect(size, size, size, size)),
                },
            },
        };
        _checkerBrush = new DrawingBrush(drawing)
        {
            TileMode = TileMode.Tile,
            Stretch = Stretch.Fill,
            DestinationRect = new RelativeRect(0, 0, size * 2, size * 2, RelativeUnit.Absolute),
        };
        _checkerBrushColor = CheckerDark;
        _checkerBrushSize = size;
        return _checkerBrush;
    }

    /// <summary>Above this many squares on screen, the following checkerboard uses a tiled brush instead of rectangles.</summary>
    private const int MaxCheckerRects = 4096;

    /// <summary>
    /// The checkerboard when it follows zoom and/or pan: squares are CheckerSize at 100% zoom when following
    /// zoom, and start at the axis when following pan (else the canvas center), so with both they line up with
    /// sprite pixels. Square size rounds to whole device pixels, at least one.
    /// </summary>
    private void DrawFollowingChecker(DrawingContext ctx, int size, Rect full)
    {
        double scale = RenderScale;
        double sq = Math.Max(1, Math.Round(size * (CheckerFollowZoom ? Zoom : 1) * scale)) / scale;
        var anchor = CheckerFollowPan ? Origin : new Point(SnapToDevice(Bounds.Width / 2), SnapToDevice(Bounds.Height / 2));
        int cols = (int)Math.Ceiling(full.Width / sq) + 1, rows = (int)Math.Ceiling(full.Height / sq) + 1;
        if ((long)cols * rows > MaxCheckerRects)
        {
            // Small squares: a tiled brush whose tile starts on the anchor.
            var tile = new DrawingGroup
            {
                Children =
                {
                    new GeometryDrawing { Brush = CheckerDark, Geometry = new RectangleGeometry(new Rect(0, 0, 1, 1)) },
                    new GeometryDrawing { Brush = CheckerDark, Geometry = new RectangleGeometry(new Rect(1, 1, 1, 1)) },
                },
            };
            ctx.FillRectangle(new DrawingBrush(tile)
            {
                TileMode = TileMode.Tile,
                Stretch = Stretch.Fill,
                DestinationRect = new RelativeRect(anchor.X, anchor.Y, sq * 2, sq * 2, RelativeUnit.Absolute),
            }, full);
            return;
        }

        // Large squares: the dark ones as rectangles, so no oversized brush tile gets rendered.
        int i0 = (int)Math.Floor(-anchor.X / sq), j0 = (int)Math.Floor(-anchor.Y / sq);
        var dark = new StreamGeometry();
        using (var g = dark.Open())
            for (int j = j0; j < j0 + rows; j++)
                for (int i = i0 + ((i0 + j) % 2 + 2) % 2; i < i0 + cols; i += 2)
                {
                    double x = anchor.X + i * sq, y = anchor.Y + j * sq;
                    g.BeginFigure(new Point(x, y), true);
                    g.LineTo(new Point(x + sq, y));
                    g.LineTo(new Point(x + sq, y + sq));
                    g.LineTo(new Point(x, y + sq));
                    g.EndFigure(true);
                }
        using (ctx.PushClip(full))
            ctx.DrawGeometry(CheckerDark, null, dark);
    }

    private void DrawCrosshair(DrawingContext ctx, Point o)
    {
        var ch = Crosshair;
        double s = ch.ScaleWithZoom ? Zoom : 1;
        double t = ch.Thickness * s;
        // Lines start at the axis border and run right/down, over sprite pixel 0,0.
        double lx = o.X + t / 2, ly = o.Y + t / 2;
        if (FullCrosshair)
        {
            var guide = new Pen(new SolidColorBrush(ch.Color, GuideOpacity), t);
            ctx.DrawLine(guide, new Point(0, ly), new Point(Bounds.Width, ly));
            ctx.DrawLine(guide, new Point(lx, 0), new Point(lx, Bounds.Height));
        }
        if (ch.Image is { } img)
        {
            double w = img.PixelSize.Width, h = img.PixelSize.Height;
            ctx.DrawImage(img, new Rect(0, 0, w, h), new Rect(o.X - ch.Hotspot.X * s, o.Y - ch.Hotspot.Y * s, w * s, h * s));
            return;
        }
        var pen = new Pen(new SolidColorBrush(ch.Color), t);
        // Arms reach the same length past the center line on every side, measured from the shifted lines
        double a = ch.ArmLength * s + t / 2;
        ctx.DrawLine(pen, new Point(lx - a, ly), new Point(lx + a, ly));
        ctx.DrawLine(pen, new Point(lx, ly - a), new Point(lx, ly + a));
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // A resize can leave a panned sprite beyond the new edge
        ClampPan();
    }

    public override void Render(DrawingContext ctx)
    {
        var full = new Rect(Bounds.Size);
        ctx.FillRectangle(Background, full);
        NotifyScrollInfo();

        if (Checkerboard)
        {
            // Screen space from the top-left unless set to follow zoom or pan; clamp hand-edited values.
            int size = Math.Clamp(CheckerSize, 1, 512);
            if (CheckerFollowZoom || CheckerFollowPan) DrawFollowingChecker(ctx, size, full);
            else ctx.FillRectangle(CheckerBrush(size), full);
        }

        DrawBackgroundImage(ctx);

        bool hasOnion = ShowOnionSkin && _onionBitmap is not null && _onionSprite is not null;
        void DrawOnionImage()
        {
            var onionSrc = new Rect(0, 0, _onionSprite!.Width, _onionSprite.Height);
            using (ctx.PushOpacity(OnionOpacityOverride ?? OnionOpacity))
            {
                if (_onionFlipH || _onionFlipV || _onionScaleX != 1 || _onionScaleY != 1 || _onionAngle != 0)
                    using (ctx.PushTransform(ElementTransform(_onionOffset, _onionFlipH, _onionFlipV, _onionScaleX, _onionScaleY, _onionAngle)))
                        ctx.DrawImage(_onionBitmap!, onionSrc, OnionLocalRect()); // the transform carries the offset
                else
                    ctx.DrawImage(_onionBitmap!, onionSrc, OnionRect());
            }
        }
        if (hasOnion && !OnionOnTop) DrawOnionImage();

        if (_bitmap is not null && _sprite is not null)
        {
            var dst = SpriteRect();
            var src = new Rect(0, 0, _sprite.Width, _sprite.Height);

            bool transformed = FlipH || FlipV || ElementScaleX != 1 || ElementScaleY != 1 || ElementAngle != 0;
            DrawBlended(ctx, transformed, src, dst);

            if (ShowBounds) ctx.DrawRectangle(EdgePen, InsetFor(dst, EdgePen.Thickness));
        }

        // The floating block sits over the sprite; a transparent pasted pixel shows what is under it.
        if (_floatingPaste is { } floating && _floatingBitmap is not null)
        {
            var sr = SpriteRect();
            ctx.DrawImage(_floatingBitmap, new Rect(0, 0, floating.Width, floating.Height),
                new Rect(sr.X + floating.X * Zoom, sr.Y + floating.Y * Zoom, floating.Width * Zoom, floating.Height * Zoom));
        }

        if (hasOnion && OnionOnTop) DrawOnionImage();

        var clsn = ClsnStyle.Current;
        double s = clsn.ScaleWithZoom ? Zoom : 1;
        if (ShowOnionSkin)
        {
            double ghostPen = DevicePen(clsn.LineThickness * s);
            foreach (var g in _ghostBoxes)
            {
                var gr = ScreenRect(g);
                var brush = new SolidColorBrush(g.Color, OnionOpacityOverride ?? OnionOpacity);
                if (InsideStroke(gr, ghostPen) is { } inner)
                    ctx.DrawRectangle(new Pen(brush, ghostPen, new DashStyle([4, 3], 0)), inner);
                else
                    ctx.FillRectangle(brush, gr);
            }
        }

        var o = Origin;
        for (int i = 0; i < Boxes.Count; i++)
        {
            var box = Boxes[i];
            var r = ScreenRect(box);
            bool selected = _selectedBoxes.Contains(i);
            bool active = i == SelectedBox;

            ctx.FillRectangle(new SolidColorBrush(box.Color, selected ? clsn.SelectedFillOpacity : clsn.FillOpacity), r);
            // Base scales with zoom; the selected/active extra stays in screen px.
            int extra = Math.Max(0, (active ? clsn.ActiveLineThickness
                : selected ? clsn.SelectedLineThickness : clsn.LineThickness) - clsn.LineThickness);
            double boxPen = DevicePen(clsn.LineThickness * s + extra);
            // Every drawn pixel is a pixel the box covers in game; a box too small for the line is filled.
            if (InsideStroke(r, boxPen) is { } inner)
                ctx.DrawRectangle(new Pen(new SolidColorBrush(box.Color), boxPen), inner);
            else
                ctx.FillRectangle(new SolidColorBrush(box.Color), r);
            DrawIndexLabel(ctx, r, box.Index, box.Color, boxPen);

            if (!active) continue;
            foreach (var h in Handles(r))
                ctx.DrawRectangle(Brushes.White, new Pen(Brushes.Black), InsetFor(h, 1));
        }

        if (ShowCrosshair) DrawCrosshair(ctx, o);

        if (_polygonPoints is not null && _polygonPoints.Count > 0 && PolygonSelect && PaintMode && ActiveTool == PaintTool.Selection && _sprite is not null)
        {
            var sr = SpriteRect();
            // White and black dashes, like the selection outline, so the edges show on any color.
            var white = new Pen(Brushes.White, 1, new DashStyle([3, 3], 0));
            var black = new Pen(Brushes.Black, 1, new DashStyle([3, 3], 3));
            var points = new List<Point>();
            foreach (var pt in _polygonPoints)
                points.Add(new Point(sr.X + pt.X * Zoom, sr.Y + pt.Y * Zoom));
            if (_cursorPosition is { } cp) points.Add(_inverseHeld ? SnapPolygonEdge(cp) : cp);
            for (int i = 0; i < points.Count - 1; i++)
            {
                ctx.DrawLine(white, points[i], points[i + 1]);
                ctx.DrawLine(black, points[i], points[i + 1]);
            }
            // A ring on the first point when the next click would close the shape.
            if (_polygonPoints.Count >= 3 && _cursorPosition is { } near
                && Point.Distance(near, points[0]) < PolygonLassoSnapRadiusPixels)
            {
                ctx.DrawEllipse(null, new Pen(Brushes.Black, 1), points[0], 5, 5);
                ctx.DrawEllipse(null, new Pen(Brushes.White, 1), points[0], 4, 4);
            }
        }

        if (_selection is { } selection && _sprite is not null && PaintMode && ActiveTool == PaintTool.Selection)
        {
            var sr = SpriteRect();
            var offset = _selectionDashOffset;
            var white = new Pen(Brushes.White, 1, new DashStyle([3, 3], offset));
            var black = new Pen(Brushes.Black, 1, new DashStyle([3, 3], (offset + 3) % 6));
            if (selection.Mask is null)
            {
                var rect = new Rect(sr.X + selection.X * Zoom, sr.Y + selection.Y * Zoom,
                    selection.Width * Zoom, selection.Height * Zoom);
                rect = InsetFor(rect, 1);
                ctx.DrawRectangle(white, rect);
                ctx.DrawRectangle(black, rect);
            }
            else
            {
                if (!ReferenceEquals(_outlineMask, selection.Mask))
                {
                    _outlineRuns = OutlineRuns(selection);
                    _outlineMask = selection.Mask;
                }
                // Each run moves half a device pixel toward the selected side, like InsetFor.
                double half = HalfPixelFor(1);
                var outline = new StreamGeometry();
                using (var g = outline.Open())
                    foreach (var (x1, y1, x2, y2, inward) in _outlineRuns)
                    {
                        double dx = x1 == x2 ? inward * half : 0, dy = y1 == y2 ? inward * half : 0;
                        g.BeginFigure(new Point(sr.X + (selection.X + x1) * Zoom + dx, sr.Y + (selection.Y + y1) * Zoom + dy), false);
                        g.LineTo(new Point(sr.X + (selection.X + x2) * Zoom + dx, sr.Y + (selection.Y + y2) * Zoom + dy));
                        g.EndFigure(false);
                    }
                ctx.DrawGeometry(null, white, outline);
                ctx.DrawGeometry(null, black, outline);
            }
        }

        // An armed replace slot means the next click is a color pick, not a stamp, so no brush square.
        if (PaintMode && !ArmedForExternalPick && ActiveTool is PaintTool.Pencil or PaintTool.Eraser or PaintTool.Replace
            && _hoverPos is { } hp && BrushTouchesSprite(hp) && BrushPixelAt(hp, out int hx, out int hy))
        {
            var sr = SpriteRect();
            double z = Zoom;
            int half = BrushSize / 2;
            var rect = InsetFor(new Rect(sr.X + (hx - half) * z, sr.Y + (hy - half) * z, BrushSize * z, BrushSize * z), 1);
            ctx.DrawRectangle(BrushOutlineBase, rect);
            if (_inverseHeld && !_painting && LineStart is { } start)
            {
                // The middle of the brush square, which sits on a pixel corner when the size is even
                double middle = BrushSize / 2.0 - half;
                var from = new Point(sr.X + (start.X + middle) * z, sr.Y + (start.Y + middle) * z);
                var to = new Point(sr.X + (hx + middle) * z, sr.Y + (hy + middle) * z);
                foreach (var pen in new[] { BrushOutlineBase, BrushOutlineDash })
                {
                    ctx.DrawLine(pen, from, to);
                    ctx.DrawEllipse(null, pen, from, LineEndRadius, LineEndRadius);
                    ctx.DrawEllipse(null, pen, to, LineEndRadius, LineEndRadius);
                }
            }
            bool inverse = ActiveTool == PaintTool.Replace && (_painting ? _inverseStroke : _inverseHeld);
            ctx.DrawRectangle(inverse ? InverseOutlineDash() : BrushOutlineDash, rect);
        }
    }

    /// <summary>The brush outline's dashes in the theme accent while Replace runs New → Old.</summary>
    private IPen InverseOutlineDash() =>
        new Pen(this.TryFindResource("ThemeAccent", out var v) && v is IBrush b ? b : Brushes.White, 1, new DashStyle([2, 2], 0));

    private void SetInverseHeld(bool held)
    {
        if (_inverseHeld == held) return;
        _inverseHeld = held;
        if (IsBrushTool) InvalidateVisual();
        if (PolygonSelect && _polygonPoints is { Count: > 0 }) InvalidateVisual(); // the next polygon edge snaps while Shift is held
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            // The canvas owns Space while focused, so it can't reach a list or a button
            if (!_spaceHeld)
            {
                _spaceHeld = true;
                if (!DragInProgress && IsPointerOver) Cursor = PanCursor;
            }
            e.Handled = true;
            return;
        }
        if (e.Key is Key.LeftShift or Key.RightShift) SetInverseHeld(true);
        RefreshHoverCursorForKey(e, true);
        // Every Select shape: Esc cancels a shape in progress, else clears the selection.
        // A selection being moved is left alone, and with nothing to clear the key passes on.
        if (PaintMode && ActiveTool == PaintTool.Selection && e.Key == Key.Escape && !_movingSelection
            && (_polygonPoints is not null || _selecting || _selection is not null))
        {
            if (_polygonPoints is not null)
            {
                _polygonPoints = null;
                _selectAddBase = null;
                InvalidateVisual();
            }
            else if (_selecting && _selectAddBase is not null)
            {
                // Cancelling a Shift-add shape keeps the selection it was adding to
                _selecting = false;
                _lassoPoints = null;
                _selection = _selectAddBase;
                _selectAddBase = null;
                SelectionChanged?.Invoke();
                InvalidateVisual();
                UpdateSelectionTimer();
            }
            else
            {
                _selecting = false; // a Rectangle or Lasso press already dropped the old selection
                _lassoPoints = null;
                ClearSelectionByClick();
            }
            e.Handled = true;
            return;
        }
        if (PaintMode && ActiveTool == PaintTool.Selection && PolygonSelect)
        {
            if (e.Key == Key.Back && _polygonPoints is not null && _polygonPoints.Count > 0)
            {
                _polygonPoints.RemoveAt(_polygonPoints.Count - 1);
                InvalidateVisual();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter && _polygonPoints is not null && _polygonPoints.Count > 0)
            {
                ClosePolygon();
                e.Handled = true;
                return;
            }
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            if (_spaceHeld)
            {
                _spaceHeld = false;
                // A pan already under way keeps the hand until the mouse is released
                if (!DragInProgress && _lastMovePos is { } pos) Cursor = HoverCursor(pos, e.KeyModifiers);
            }
            e.Handled = true;
            return;
        }
        if (e.Key is Key.LeftShift or Key.RightShift) SetInverseHeld(false);
        RefreshHoverCursorForKey(e, false);
        base.OnKeyUp(e);
    }

    /// <summary>The Space key up is lost when the window loses focus (Alt+Tab), so the hand can't stick.</summary>
    protected override void OnLostFocus(RoutedEventArgs e)
    {
        if (_spaceHeld)
        {
            _spaceHeld = false;
            if (!DragInProgress) Cursor = Cursor.Default;
        }
        base.OnLostFocus(e);
    }

    /// <summary>Ctrl/Shift turn a box press into a selection toggle, so the hover cursor follows them.</summary>
    private void RefreshHoverCursorForKey(KeyEventArgs e, bool down)
    {
        if (_lastMovePos is not { } pos) return;
        var key = e.Key switch
        {
            Key.LeftCtrl or Key.RightCtrl => KeyModifiers.Control,
            Key.LeftShift or Key.RightShift => KeyModifiers.Shift,
            _ => KeyModifiers.None,
        };
        if (key == KeyModifiers.None) return;
        UpdateHoverCursor(pos, down ? e.KeyModifiers | key : e.KeyModifiers & ~key);
    }

    private static void DrawIndexLabel(DrawingContext ctx, Rect r, int index, Color color, double pen)
    {
        var text = new FormattedText(index.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight, Typeface.Default, 11, new SolidColorBrush(color));
        // Sits inside the line, which is drawn inward and can be thick at high zoom
        // Hidden when the text plus padding doesn't fit inside the line
        if (r.Width < text.Width + 2 * (pen + 2) || r.Height < text.Height + 2 * (pen + 1)) return;
        ctx.DrawText(text, new Point(r.X + pen + 2, r.Y + pen + 1));
    }

    private Rect ScreenRect(BoxOverlay b)
    {
        var o = Origin;
        double z = Zoom;
        return new Rect(o.X + b.Left * z, o.Y + b.Top * z, b.Right * z - b.Left * z, b.Bottom * z - b.Top * z);
    }

    private static IEnumerable<Rect> Handles(Rect r)
    {
        foreach (var (x, y) in Corners(r))
            yield return new Rect(x - HandleSize / 2.0, y - HandleSize / 2.0, HandleSize, HandleSize);
    }

    private static IEnumerable<(double X, double Y)> Corners(Rect r)
    {
        double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        yield return (r.X, r.Y); yield return (cx, r.Y); yield return (r.Right, r.Y);
        yield return (r.X, cy); yield return (r.Right, cy);
        yield return (r.X, r.Bottom); yield return (cx, r.Bottom); yield return (r.Right, r.Bottom);
    }

    private static readonly BoxGrip[] GripOrder =
    [
        BoxGrip.TopLeft, BoxGrip.Top, BoxGrip.TopRight,
        BoxGrip.Left, BoxGrip.Right,
        BoxGrip.BottomLeft, BoxGrip.Bottom, BoxGrip.BottomRight,
    ];

    /// <summary>
    /// What is under the pointer: a handle of the selected box first, since
    /// handles sit on the edges and would otherwise be unreachable, then the
    /// smallest box body under the point — a big background box would
    /// otherwise shadow a small one forever. Topmost wins size ties.
    /// </summary>
    private (int Index, BoxGrip Grip) HitTest(Point p)
    {
        if (SelectedBox >= 0 && SelectedBox < Boxes.Count)
        {
            var r = ScreenRect(Boxes[SelectedBox]);
            int k = 0;
            foreach (var h in Handles(r))
            {
                if (h.Contains(p)) return (SelectedBox, GripOrder[k]);
                k++;
            }
        }
        int best = -1;
        double bestArea = double.MaxValue;
        for (int i = Boxes.Count - 1; i >= 0; i--)
        {
            var r = ScreenRect(Boxes[i]);
            if (!r.Contains(p)) continue;
            double area = r.Width * r.Height;
            if (area < bestArea) { bestArea = area; best = i; }
        }
        return (best, best >= 0 ? BoxGrip.Body : BoxGrip.None);
    }

    /// <summary>Sprite-local pixel under a screen point, or false if outside the sprite/canvas.</summary>
    private bool TryPixelAt(Point p, out int px, out int py)
    {
        px = py = 0;
        if (_sprite is not { Width: > 0, Height: > 0 }) return false;
        var r = SpriteRect();
        if (!r.Contains(p)) return false;
        px = (int)((p.X - r.X) / Zoom);
        py = (int)((p.Y - r.Y) / Zoom);
        return px >= 0 && px < _sprite.Width && py >= 0 && py < _sprite.Height;
    }

    /// <summary>Brush-center pixel under a screen point, which may lie just outside the sprite so the brush square can reach edge pixels.</summary>
    private bool BrushPixelAt(Point p, out int px, out int py)
    {
        px = py = 0;
        if (_sprite is not { Width: > 0, Height: > 0 }) return false;
        var r = SpriteRect();
        px = (int)Math.Floor((p.X - r.X) / Zoom);
        py = (int)Math.Floor((p.Y - r.Y) / Zoom);
        return true;
    }

    /// <summary>True when the brush square at a screen point overlaps at least one sprite pixel (Pencil, Eraser, Replace).</summary>
    private bool BrushTouchesSprite(Point p)
    {
        if (!BrushPixelAt(p, out int x, out int y)) return false;
        int half = BrushSize / 2;
        return x - half < _sprite!.Width && x - half + BrushSize > 0
            && y - half < _sprite.Height && y - half + BrushSize > 0;
    }

    private bool IsBrushTool => PaintMode && ActiveTool is PaintTool.Pencil or PaintTool.Eraser or PaintTool.Replace;

    /// <summary>Where a Shift+click line would start, or null when there is no stroke to continue from.</summary>
    private (int X, int Y)? LineStart =>
        PaintMode && LastBrushPoint is { } last && last.Tool == ActiveTool && ReferenceEquals(last.Sprite, _sprite)
        && last.Width == last.Sprite.Width && last.Height == last.Sprite.Height
            ? (last.X, last.Y) : null;

    /// <summary>Eyedropper pick at a screen point, regardless of the active tool — used by the right-click context menu.</summary>
    public void PickColorAt(Point p)
    {
        if (_sprite is not { } sp) return;
        if (!TryPixelAt(p, out int x, out int y)) return;
        // A floating block draws over the sprite: pick what it would stamp, not the pixel under it.
        if (_floatingPaste is { } floating
            && x >= floating.X && y >= floating.Y && x < floating.X + floating.Width && y < floating.Y + floating.Height)
        {
            int b = (y - floating.Y) * floating.Width + (x - floating.X);
            int bpp = floating.TrueColor ? 4 : 1;
            int o = b * bpp;
            if (o + bpp <= floating.Data.Length)
            {
                if (floating.TrueColor)
                {
                    if (floating.Data[o + 3] != 0)
                    {
                        PickTrueColor(floating.Data, o);
                        return;
                    }
                }
                else if (floating.Data[o] != Sprite.TransparentIndex)
                {
                    PaintColorIndex = floating.Data[o];
                    ColorPicked?.Invoke(PaintColorIndex);
                    return;
                }
            }
        }
        int i = y * sp.Width + x;

        if (sp.Indexed is { } idx)
        {
            PaintColorIndex = idx[i];
            ColorPicked?.Invoke(PaintColorIndex);
            return;
        }
        // True color has no index to report, so hand back the pixel. Direct is BGRA, the same
        // order ScratchImageView reads; it also follows SharesWith, so a linked sprite is fine.
        if (sp.Direct is { } bgra) PickTrueColor(bgra, i * 4);
    }

    /// <summary>Takes the BGRA pixel at this byte offset as the paint color, alpha included.</summary>
    private void PickTrueColor(byte[] bgra, int offset)
    {
        if (offset + 3 >= bgra.Length) return;
        PaintColor = new Rgba(bgra[offset + 2], bgra[offset + 1], bgra[offset], bgra[offset + 3]);
        ColorPickedValue?.Invoke(PaintColor);
    }

    /// <summary>Runs the active paint tool at a screen point.</summary>
    private void ApplyTool(Point p)
    {
        if (ReadOnly) return; // belt-and-braces: OnPointerPressed already can't reach this when ReadOnly
        if (ReplaceAllStroke) return; // the double-click already replaced everything at the press
        if (_sprite is not { Width: int w, Height: int h } sprite) return;
        int x, y;
        // Brush tools may start off the sprite edge, since the square still covers edge pixels
        if (ActiveTool is PaintTool.Pencil or PaintTool.Eraser or PaintTool.Replace)
        {
            if (!BrushPixelAt(p, out x, out y) || !BrushTouchesSprite(p)) return;
            if (ActiveTool != PaintTool.Replace) LastBrushPoint = new BrushPoint(sprite, w, h, x, y, ActiveTool);
        }
        else if (!TryPixelAt(p, out x, out y)) return;
        int i = y * w + x;

        if (ActiveTool == PaintTool.Eyedropper)
        {
            // True color reports the pixel itself, indexed its index
            if (sprite.Direct is { } bgra) { PickTrueColor(bgra, i * 4); return; }
            if (sprite.Indexed is not { } flat) return;
            PaintColorIndex = flat[i];
            ColorPicked?.Invoke(PaintColorIndex);
            return;
        }

        bool changed;
        if (sprite.Direct is { } direct)
        {
            changed = ActiveTool switch
            {
                PaintTool.Pencil => PaintBrush(direct, x, y, PaintColorBytes()),
                PaintTool.Eraser => EraseBrush(new PaintPixels(direct, true), w, h, x, y),
                PaintTool.Fill => FloodFill(direct, 4, x, y, PaintColorBytes()),
                _ => false, // Replace works on palette indexes
            };
        }
        else if (sprite.Indexed is { } flattened)
        {
            byte[] idx = PaintTarget ?? flattened;
            byte target = (byte)PaintColorIndex;
            changed = ActiveTool switch
            {
                PaintTool.Pencil => PaintBrush(idx, x, y, _ => target),
                PaintTool.Eraser => PaintBrush(idx, x, y, _ => Sprite.TransparentIndex),
                PaintTool.Fill => FloodFill(idx, 1, x, y, [target]),
                PaintTool.Replace => PaintBrush(idx, x, y,
                    v => (_inverseStroke ? InverseReplaceMap : ReplaceMap) is { } m && m.TryGetValue(v, out byte to) ? to : v),
                _ => false,
            };
        }
        else return; // undecoded sprite: nothing to edit
        if (!changed) return;
        if (_deferPaintRefresh)
        {
            _strokeChanged = true; // ApplyStroke refreshes once the whole path is stamped
            return;
        }
        OnPixelsChanged(sprite);
    }

    /// <summary>
    /// Paints the whole path a pointer move crossed, not just its last sample.
    /// A fast stylus sends few samples, and stamping only the endpoints leaves dots
    /// </summary>
    private void ApplyStroke(PointerEventArgs e)
    {
        var points = e.GetIntermediatePoints(this);
        var to = points[points.Count - 1].Position;
        Point? last = _lastStrokePoint;
        _lastStrokePoint = to;

        // Non-brush tools act once per move, as they always have; only brush stamps fill the path
        if (!IsBrushTool)
        {
            ApplyTool(to);
            return;
        }

        _strokeChanged = false;
        _deferPaintRefresh = true;
        try
        {
            foreach (var point in points)
            {
                if (last is not { } from)
                {
                    ApplyTool(point.Position);
                }
                else if (point.Position != from)
                {
                    // One sprite pixel of travel per stamp keeps the trail continuous at any zoom
                    double step = Zoom > 0 ? Zoom : 1;
                    int stamps = Math.Max(1, (int)Math.Ceiling(Point.Distance(from, point.Position) / step));
                    for (int i = 1; i <= stamps; i++)
                        ApplyTool(from + (point.Position - from) * (i / (double)stamps));
                }
                last = point.Position;
            }
        }
        finally
        {
            _deferPaintRefresh = false;
        }
        if (_strokeChanged && _sprite is { } sprite) OnPixelsChanged(sprite);
    }

    /// <summary>Paints a straight line of brush stamps, both ends included.</summary>
    private void ApplyLine((int X, int Y) from, Point to)
    {
        if (!BrushPixelAt(to, out int toX, out int toY)) return;
        var r = SpriteRect();
        int dx = toX - from.X, dy = toY - from.Y;
        int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
        _strokeChanged = false;
        _deferPaintRefresh = true;
        try
        {
            for (int i = 0; i <= steps; i++)
            {
                double t = steps == 0 ? 0 : i / (double)steps;
                double x = Math.Floor(from.X + dx * t + 0.5), y = Math.Floor(from.Y + dy * t + 0.5);
                ApplyTool(new Point(r.X + (x + 0.5) * Zoom, r.Y + (y + 0.5) * Zoom));
            }
        }
        finally
        {
            _deferPaintRefresh = false;
        }
        if (_strokeChanged && _sprite is { } sprite) OnPixelsChanged(sprite);
    }

    private void OnPixelsChanged(Sprite sprite)
    {
        sprite.PixelsDirty = true;
        PixelsPainted?.Invoke();
        if (_bitmapCache?.Remove((_sprite!, _palette, _showMask)) == true) _bitmapCached = false; // stale now
        RefreshBitmap();
        InvalidateVisual();
    }

    /// <summary>Keeps the pixels from before a Replace click, for a double-click that follows it</summary>
    private void RememberReplaceClick()
    {
        _replaceClickTarget = null;
        _replaceClickBefore = null;
        if (ActiveTool != PaintTool.Replace || _sprite?.Indexed is not { } flattened) return;
        _replaceClickTarget = PaintTarget ?? flattened;
        _replaceClickBefore = (byte[])_replaceClickTarget.Clone();
    }

    /// <summary>
    /// Replace double-click: runs the pairs over every pixel of the layer being painted.
    /// The first click's square is undone first, so no pixel is replaced twice (a swapped pair would flip back)
    /// </summary>
    private void ReplaceAll()
    {
        if (ReadOnly || _sprite is not { } sprite || sprite.Indexed is not { } flattened) return;
        byte[] idx = PaintTarget ?? flattened;
        byte[] start = (byte[])idx.Clone();
        if (ReferenceEquals(_replaceClickTarget, idx) && _replaceClickBefore is { } before && before.Length == idx.Length)
            Array.Copy(before, idx, idx.Length);
        _replaceClickTarget = null;
        _replaceClickBefore = null;
        if ((_inverseStroke ? InverseReplaceMap : ReplaceMap) is { Count: > 0 } map)
            for (int i = 0; i < idx.Length; i++)
                if (map.TryGetValue(idx[i], out byte to)) idx[i] = to;
        if (!start.AsSpan().SequenceEqual(idx)) OnPixelsChanged(sprite);
    }

    /// <summary>
    /// Stamps a BrushSize x BrushSize square centered on the clicked pixel,
    /// clipped to the sprite, clearing each covered pixel (all four true-color
    /// bytes to zero). BrushSize 1 is a single pixel.
    /// </summary>
    private bool EraseBrush(PaintPixels pixels, int w, int h, int cx, int cy)
    {
        int half = BrushSize / 2;
        bool changed = false;
        for (int y = cy - half; y < cy - half + BrushSize; y++)
        {
            if (y < 0 || y >= h) continue;
            for (int x = cx - half; x < cx - half + BrushSize; x++)
            {
                if (x < 0 || x >= w) continue;
                int i = y * w + x;
                if (pixels.IsCleared(i)) continue;
                pixels.Erase(i);
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// Stamps a BrushSize x BrushSize square centered on the clicked pixel,
    /// clipped to the sprite. Each covered pixel's new value comes from
    /// <paramref name="map"/> applied to its own current value, so Pencil/Eraser
    /// (which ignore the input and return a fixed value) and Replace (which
    /// only changes values it recognizes) share the same stamping logic.
    /// BrushSize 1 is a single pixel, same as before brush size existed.
    /// </summary>
    private bool PaintBrush(byte[] idx, int cx, int cy, Func<byte, byte> map)
    {
        int w = _sprite!.Width, h = _sprite.Height;
        int half = BrushSize / 2;
        bool changed = false;
        for (int y = cy - half; y < cy - half + BrushSize; y++)
        {
            if (y < 0 || y >= h) continue;
            for (int x = cx - half; x < cx - half + BrushSize; x++)
            {
                if (x < 0 || x >= w) continue;
                int i = y * w + x;
                byte newVal = map(idx[i]);
                if (idx[i] == newVal) continue;
                idx[i] = newVal;
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>The same brush square on true color: every covered pixel becomes these four BGRA bytes.</summary>
    private bool PaintBrush(byte[] bgra, int cx, int cy, byte[] pixel)
    {
        int w = _sprite!.Width, h = _sprite.Height;
        int half = BrushSize / 2;
        bool changed = false;
        for (int y = Math.Max(cy - half, 0); y < Math.Min(cy - half + BrushSize, h); y++)
            for (int x = Math.Max(cx - half, 0); x < Math.Min(cx - half + BrushSize, w); x++)
            {
                int o = (y * w + x) * 4;
                if (o + 3 >= bgra.Length) continue;
                var covered = bgra.AsSpan(o, 4);
                if (covered.SequenceEqual(pixel)) continue;
                pixel.CopyTo(covered);
                changed = true;
            }
        return changed;
    }

    /// <summary>PaintColor as BGRA. Fully see-through is all zeros, as the Eraser writes it</summary>
    private byte[] PaintColorBytes() =>
        PaintColor is { A: > 0 } c ? [c.B, c.G, c.R, c.A] : [0, 0, 0, 0];

    /// <summary>4-connected flood fill of the region matching the start pixel's bytes. BrushSize does not apply here.</summary>
    /// <param name="replacement">The bytes to write per pixel; null when <paramref name="mask"/> only marks the region — the Magic Wand's selection mask.</param>
    private bool FloodFill(byte[] data, int bpp, int startX, int startY, byte[]? replacement, bool[]? mask = null) =>
        PaintPixels.FloodFill(data, _sprite!.Width, _sprite.Height, bpp, startX, startY, replacement, mask);

    private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor CrossCursor = new(StandardCursorType.Cross);
    /// <summary>Arrow with a plus: Shift+click with the Magic Wand adds to the selection.</summary>
    private static readonly Cursor AddCursor = new(StandardCursorType.DragCopy);
    private static readonly Cursor PanCursor = new(StandardCursorType.Hand);
    private static readonly Cursor SizeWestEastCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor SizeNorthSouthCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor TopLeftCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor TopRightCursor = new(StandardCursorType.TopRightCorner);
    private static readonly Cursor BottomLeftCursor = new(StandardCursorType.BottomLeftCorner);
    private static readonly Cursor BottomRightCursor = new(StandardCursorType.BottomRightCorner);

    private static Cursor GripCursor(BoxGrip grip) => grip switch
    {
        BoxGrip.Left or BoxGrip.Right => SizeWestEastCursor,
        BoxGrip.Top or BoxGrip.Bottom => SizeNorthSouthCursor,
        BoxGrip.TopLeft => TopLeftCursor,
        BoxGrip.TopRight => TopRightCursor,
        BoxGrip.BottomLeft => BottomLeftCursor,
        BoxGrip.BottomRight => BottomRightCursor,
        _ => MoveCursor,
    };

    /// <summary>The cursor for what a left press at p would start; mirrors OnPointerPressed's order.</summary>
    private Cursor HoverCursor(Point p, KeyModifiers modifiers)
    {
        // Space turns the next press into a pan, whatever is underneath
        if (_spaceHeld) return PanCursor;
        if (ArmedForExternalPick)
            return _bitmap is not null && SpriteRect().Contains(p) ? CrossCursor : Cursor.Default;
        if (ReadOnly) return Cursor.Default;

        (int Index, BoxGrip Grip) hit = Boxes.Count > 0 ? HitTest(p) : (-1, BoxGrip.None);
        bool shiftPaints = IsBrushTool;
        bool paintSelect = PaintMode && ActiveTool == PaintTool.Selection;
        // Clsn boxes live on another tab, so the Select tool keeps Ctrl/Shift for itself
        bool extendSelection = !paintSelect && (modifiers & (shiftPaints ? KeyModifiers.Control : KeyModifiers.Control | KeyModifiers.Shift)) != 0;
        // Shift with any Select shape adds to the selection
        bool selectAdd = paintSelect && (modifiers & KeyModifiers.Shift) != 0;
        if (hit.Index >= 0) return extendSelection ? Cursor.Default : GripCursor(hit.Grip);
        if (extendSelection) return Cursor.Default;

        bool onSprite = SpriteContains(p);
        // A polygon in progress adds a corner wherever you click.
        if (PaintMode && ActiveTool == PaintTool.Selection && PolygonSelect && _polygonPoints is not null) return CrossCursor;
        if (PaintMode && ActiveTool == PaintTool.Selection && onSprite && selectAdd) return AddCursor;
        if (PaintMode && ActiveTool == PaintTool.Selection && onSprite)
        {
            bool inSelection = _selection is { } sel && PixelRect(sel).Contains(p)
                && TryPixelAt(p, out int x, out int y) && sel.Contains(x - sel.X, y - sel.Y);
            return inSelection ? MoveCursor : CrossCursor;
        }
        if (PaintMode && (onSprite || (IsBrushTool && BrushTouchesSprite(p)))) return CrossCursor;
        if (onSprite && SpriteVisibleAt(p) && (!DragChangesOffset || OffsetDraggingEnabled)) return MoveCursor;
        // Empty canvas pans, but keeps the arrow until pressed, as in other image editors.
        return Cursor.Default;
    }

    private bool DragInProgress =>
        _panning || _draggingSprite || _painting || _selecting || _movingSelection || _grip != BoxGrip.None;

    private void UpdateHoverCursor(Point p, KeyModifiers modifiers)
    {
        if (!DragInProgress) Cursor = HoverCursor(p, modifiers);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetCurrentPoint(this);

        if (p.Properties.IsMiddleButtonPressed) { CenterAxis(); return; }

        if (p.Properties.IsRightButtonPressed)
        {
            var (index, _) = Boxes.Count > 0 ? HitTest(p.Position) : (-1, BoxGrip.None);
            if (index >= 0) SelectBox(index);
            // Raised either way, with -1 meaning "the canvas itself, not a box",
            // so the owner can still offer something (even just a placeholder)
            // on a right-click that didn't land on anything.
            BoxContextRequested?.Invoke(index, p.Position);
            return;
        }
        if (!p.Properties.IsLeftButtonPressed) return;

        // A pan is a pan whatever is underneath: sprite, box handle or empty canvas
        if (_spaceHeld)
        {
            _dragFrom = p.Position;
            _panning = true;
            _clearSelectionOnClick = false;
            Cursor = PanCursor;
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }

        // Ahead of the ReadOnly branch, not after it: an armed external pick is a pick
        // whatever the view would otherwise allow, and PalettePreview is ReadOnly, so
        // its pan-only branch would swallow the click and ColorPicked would never raise.
        // SpriteCanvas is not ReadOnly, so moving this up changes nothing there. Space is
        // the one exception: a temporary pan leaves the arm set for the next plain click.
        if (ArmedForExternalPick)
        {
            ArmedForExternalPick = false;
            if (_bitmap is not null && SpriteRect().Contains(p.Position)) PickColorAt(p.Position);
            return;
        }

        if (ReadOnly)
        {
            // Skips every mutating path below entirely — no box hit-test, no
            // paint/selection start, no axis/offset drag start. A left-drag is
            // always just a pan, full stop.
            _dragFrom = p.Position;
            _panning = true;
            Cursor = PanCursor;
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }

        _dragFrom = p.Position;
        _grabPoint = ToSpriteUnits(p.Position);

        // Handles belong only to the active box. Ctrl/Shift-click changes the set
        // without starting a drag; an ordinary click on a selected box keeps
        // the group intact so its body can move the whole selection.
        (int Index, BoxGrip Grip) hit = Boxes.Count > 0 ? HitTest(p.Position) : (-1, BoxGrip.None);
        _boxPressIndex = hit.Index;
        _boxDragMoved = false;
        // Shift with Replace paints New → Old, and with Pencil and Eraser draws a line
        bool shiftPaints = IsBrushTool;
        bool paintSelect = PaintMode && ActiveTool == PaintTool.Selection;
        // Clsn boxes live on another tab, so the Select tool keeps Ctrl/Shift for itself
        bool extendSelection = !paintSelect && (e.KeyModifiers & (shiftPaints ? KeyModifiers.Control : KeyModifiers.Control | KeyModifiers.Shift)) != 0;
        // Shift with any Select shape adds the new region to the current selection instead of replacing it
        bool selectAdd = paintSelect && (e.KeyModifiers & KeyModifiers.Shift) != 0;
        if (extendSelection)
        {
            if (hit.Index >= 0)
            {
                if (_selectedBoxes.Contains(hit.Index))
                {
                    _selectedBoxes.Remove(hit.Index);
                    if (SelectedBox == hit.Index)
                        SelectedBox = _selectedBoxes.Count > 0 ? _selectedBoxes.Max() : -1;
                }
                else
                {
                    _selectedBoxes.Add(hit.Index);
                    SelectedBox = hit.Index;
                }
                BoxSelected?.Invoke();
                InvalidateVisual();
            }
            return;
        }

        if (hit.Index < 0)
        {
            SelectBox(-1);
        }
        else if (!_selectedBoxes.Contains(hit.Index))
        {
            SelectBox(hit.Index);
        }
        else if (hit.Grip != BoxGrip.Body)
        {
            SelectedBox = hit.Index;
            BoxSelected?.Invoke();
        }
        _grip = hit.Grip;
        if (_grip != BoxGrip.None)
        {
            _editingBoxes.Clear();
            if (_grip == BoxGrip.Body) _editingBoxes.UnionWith(_selectedBoxes);
            else if (SelectedBox >= 0) _editingBoxes.Add(SelectedBox);
            BoxEditStarted?.Invoke();
            Cursor = GripCursor(_grip);
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }

        bool onSprite = SpriteContains(p.Position);
        // A polygon in progress takes every click as a corner, even over the old selection or off the sprite (clamped).
        bool polygonInProgress = PaintMode && ActiveTool == PaintTool.Selection && PolygonSelect && _polygonPoints is not null;
        if (PaintMode && ActiveTool == PaintTool.Selection && (onSprite || polygonInProgress))
        {
            if (!selectAdd && !polygonInProgress && _selection is { } existing && PixelRect(existing).Contains(p.Position)
                && TryPixelAt(p.Position, out int hitX, out int hitY) && existing.Contains(hitX - existing.X, hitY - existing.Y))
            {
                _movingSelection = true;
                _selectionMoveOriginal = existing;
                _selectionMoveStart = (hitX, hitY);
                _selectPressPos = p.Position;
                _selectDragged = false;
                Cursor = MoveCursor;
                e.Pointer.Capture(this);
                return;
            }

            if (MagicWandSelect)
            {
                // The wand is click-born: the press picks the region, and a drag doesn't reshape it.
                // Shift adds the new region to the current selection instead of replacing it.
                StartMagicWand(p.Position, selectAdd);
                Cursor = CrossCursor;
                e.Pointer.Capture(this);
                InvalidateVisual();
                return;
            }

            if (PolygonSelect)
            {
                if (_polygonPoints is null)
                {
                    SelectionStarted?.Invoke(); // settles a floating paste, like Rectangle and Lasso
                    _polygonPoints = [];
                    _selectAddBase = selectAdd ? _selection : null; // only the first corner reads Shift
                    AddPolygonPoint(p.Position);
                    Cursor = CrossCursor;
                    e.Pointer.Capture(this);
                    InvalidateVisual();
                    return;
                }
                if (e.ClickCount >= 2)
                {
                    ClosePolygon();
                    Cursor = CrossCursor;
                    e.Pointer.Capture(this);
                    InvalidateVisual();
                    return;
                }
                if (_polygonPoints.Count >= 3)
                {
                    var sr = SpriteRect();
                    var firstScreen = new Point(sr.X + _polygonPoints[0].X * Zoom, sr.Y + _polygonPoints[0].Y * Zoom);
                    if (Point.Distance(p.Position, firstScreen) < PolygonLassoSnapRadiusPixels)
                    {
                        ClosePolygon();
                        Cursor = CrossCursor;
                        e.Pointer.Capture(this);
                        InvalidateVisual();
                        return;
                    }
                }
                // Shift locks the new edge to 45° steps, like Photoshop's Polygonal Lasso
                AddPolygonPoint((e.KeyModifiers & KeyModifiers.Shift) != 0 ? SnapPolygonEdge(p.Position) : p.Position);
                Cursor = CrossCursor;
                e.Pointer.Capture(this);
                InvalidateVisual();
                return;
            }

            _selecting = true;
            SelectionStarted?.Invoke();
            _selectionStart = TryPixelAt(p.Position, out int startX, out int startY) ? (startX, startY) : null;
            _selectPressPos = p.Position;
            _selectDragged = false;
            _selectAddBase = selectAdd ? _selection : null;
            _selection = _selectAddBase; // nothing new is selected until the press becomes a drag
            UpdateSelectionTimer();
            if (LassoSelect) StartLasso(p.Position);
            Cursor = CrossCursor;
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }

        if (PaintMode && (onSprite || (IsBrushTool && BrushTouchesSprite(p.Position))))
        {
            // A pick moves the color and nothing else, so it runs the same press/move/release
            // path (which keeps drag-picking continuous) but reports no stroke: raising one
            // would open a pending paint session and mark the file changed for no edit.
            _pickingStroke = ActiveTool == PaintTool.Eyedropper;
            if (!_pickingStroke && PaintStrokeAllowed?.Invoke() == false) { _pickingStroke = false; return; }
            _painting = true;
            _inverseStroke = ActiveTool == PaintTool.Replace && (e.KeyModifiers & KeyModifiers.Shift) != 0;
            ReplaceAllStroke = ActiveTool == PaintTool.Replace && e.ClickCount >= 2;
            if (!_pickingStroke) PaintStrokeStarted?.Invoke();
            if (_inverseStroke) InverseReplaceStarted?.Invoke();
            _lastStrokePoint = p.Position;
            if (ReplaceAllStroke) ReplaceAll();
            else
            {
                RememberReplaceClick();
                if ((e.KeyModifiers & KeyModifiers.Shift) != 0 && LineStart is { } lineStart) ApplyLine(lineStart, p.Position);
                else ApplyTool(p.Position);
            }
            Cursor = CrossCursor;
            e.Pointer.Capture(this);
            InvalidateVisual();
            return;
        }

        // Only visible pixels grab the sprite; a transparent one pans like empty canvas.
        bool grab = onSprite && SpriteVisibleAt(p.Position);
        _draggingSprite = grab && (!DragChangesOffset || OffsetDraggingEnabled);
        _panning = !grab || (DragChangesOffset && !OffsetDraggingEnabled);
        _clearSelectionOnClick = _panning && !onSprite && PaintMode && ActiveTool == PaintTool.Selection && _selection is not null && !selectAdd;
        _selectPressPos = p.Position;
        if (_draggingSprite)
        {
            if (DragChangesOffset) OffsetDragStarted?.Invoke();
            else AxisDragStarted?.Invoke();
        }
        Cursor = _draggingSprite ? MoveCursor : PanCursor;
        e.Pointer.Capture(this);
        InvalidateVisual();
    }

    private Point? _lastMovePos;
    private DispatcherTimer? _tipTimer;

    /// <summary>Reopens the tip once the cursor rests; Avalonia only opens it once per hover.</summary>
    private void RestartTipTimer()
    {
        if (_tipTimer is null)
        {
            _tipTimer = new DispatcherTimer();
            _tipTimer.Tick += OnTipTimer;
        }
        _tipTimer.Stop();
        _tipTimer.Interval = TimeSpan.FromMilliseconds(ToolTip.GetShowDelay(this));
        _tipTimer.Start();
    }

    /// <summary>The tip is a pick hint, so only over an indexed sprite's pixels, where a pick selects a color.</summary>
    private bool TipAllowedHere() =>
        _sprite?.Indexed is not null && _lastMovePos is { } p && TryPixelAt(p, out _, out _);

    private void OnTipTimer(object? sender, EventArgs e)
    {
        _tipTimer?.Stop();
        if (IsPointerOver && !_panning && !_draggingSprite && !_painting && !_spaceHeld) ToolTip.SetIsOpen(this, true);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        // Hints are for a resting cursor: a move hides the tip, and it returns after a pause.
        var movedTo = e.GetPosition(this);
        if (ToolTip.GetTip(this) is not null && movedTo != _lastMovePos)
        {
            if (ToolTip.GetIsOpen(this)) ToolTip.SetIsOpen(this, false);
            RestartTipTimer();
        }
        _lastMovePos = movedTo;

        _cursorPosition = e.GetPosition(this);
        RefreshCursorPosition();
        UpdateHoverCursor(movedTo, e.KeyModifiers);

        if (PaintMode && ActiveTool is PaintTool.Pencil or PaintTool.Eraser or PaintTool.Replace)
        {
            _inverseHeld = (e.KeyModifiers & KeyModifiers.Shift) != 0;
            _hoverPos = e.GetPosition(this);
            InvalidateVisual(); // the outline needs to follow the cursor even when not painting
        }
        if (PolygonSelect && _polygonPoints is { Count: > 0 })
        {
            _inverseHeld = (e.KeyModifiers & KeyModifiers.Shift) != 0; // Shift snaps the next edge
            InvalidateVisual(); // the next edge follows the cursor
        }

        if ((_movingSelection || _selecting) && !_selectDragged)
        {
            if (Point.Distance(e.GetPosition(this), _selectPressPos) <= SelectDragThreshold) return;
            _selectDragged = true;
        }
        if (_movingSelection)
        {
            MoveSelection(e.GetPosition(this));
            return;
        }
        if (_selecting)
        {
            if (_lassoPoints is not null) AddLassoPoint(e.GetPosition(this));
            else UpdateSelection(e.GetPosition(this));
            return;
        }
        if (_painting) { ApplyStroke(e); return; }
        if (_grip != BoxGrip.None) { DragBox(e.GetPosition(this)); return; }
        if (!_panning && !_draggingSprite) return;

        var p = e.GetPosition(this);
        var d = p - _dragFrom;

        if (_panning)
        {
            if (_clearSelectionOnClick && Point.Distance(p, _selectPressPos) > SelectDragThreshold) _clearSelectionOnClick = false;
            _pan += d;
            ClampPan();
            _dragFrom = p;
            RefreshCursorPosition();
            InvalidateVisual();
            return;
        }

        // Moving the sprite right means its axis moves left within the bitmap
        // (axis mode); in offset mode it means the offset simply increases,
        // matching drag direction, since offset shifts the draw position directly.
        var moved = ToSpriteUnits(p) - _grabPoint;
        // Rounded first, so a whole pixel stored as 0.9999999 still counts
        int dx = (int)Math.Round(moved.X, 6), dy = (int)Math.Round(moved.Y, 6);
        if (dx == 0 && dy == 0) return;

        if (DragChangesOffset)
        {
            OffsetDelta?.Invoke(dx, dy);
            RefreshCursorPosition();
        }
        else if (_sprite is not null && !ReadOnly) // belt-and-braces: _draggingSprite can't be true here when ReadOnly
        {
            _sprite.AxisX -= dx;
            _sprite.AxisY -= dy;
            AxisChanged?.Invoke();
        }
        // Advance only by applied pixels so a slow axis keeps its sub-pixel remainder.
        _grabPoint += new Point(dx, dy);
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_movingSelection)
        {
            _movingSelection = false;
            if (_selectDragged) { SelectionMoved?.Invoke(); SelectionMoveFinished?.Invoke(); }
            else if (MagicWandSelect) StartMagicWand(_selectPressPos); // a wand click picks, even inside the selection
            else ClearSelectionByClick();
            e.Pointer.Capture(null);
            UpdateHoverCursor(e.GetPosition(this), e.KeyModifiers);
            return;
        }
        if (_selecting)
        {
            _selecting = false;
            if (!_selectDragged)
            {
                _lassoPoints = null;
                if (_selectAddBase is null) ClearSelectionByClick(); // a Shift-click without a drag keeps the selection
            }
            else if (_lassoPoints is not null)
            {
                AddLassoPoint(e.GetPosition(this));
                _lassoPoints = null;
                SelectionChanged?.Invoke(); // also when the lasso enclosed nothing and cleared the selection
            }
            else
            {
                UpdateSelection(e.GetPosition(this));
                if (_selection is { Width: > 0, Height: > 0 }) SelectionChanged?.Invoke();
            }
            _selectAddBase = null;
            e.Pointer.Capture(null);
            UpdateHoverCursor(e.GetPosition(this), e.KeyModifiers);
            return;
        }
        if (_painting)
        {
            ApplyStroke(e); // the pen can lift before its last move arrives
            _lastStrokePoint = null;
            _painting = false;
            if (_pickingStroke) _pickingStroke = false;
            else PaintStrokeFinished?.Invoke();
            e.Pointer.Capture(null);
            UpdateHoverCursor(e.GetPosition(this), e.KeyModifiers);
            return;
        }
        if (_draggingSprite)
        {
            if (DragChangesOffset) OffsetDragFinished?.Invoke();
            else AxisDragFinished?.Invoke();
        }
        if (_grip != BoxGrip.None)
        {
            // Playback can swap out the whole Boxes list mid-drag (advancing
            // to a new frame reassigns it), leaving SelectedBox pointing past
            // whatever's here now — this crashed before the bounds check.
            if (SelectedBox >= 0 && SelectedBox < Boxes.Count) Boxes[SelectedBox].Normalize();
            BoxEditFinished?.Invoke();
            _editingBoxes.Clear();
            if (_grip == BoxGrip.Body && !_boxDragMoved
                && _boxPressIndex >= 0 && _boxPressIndex < Boxes.Count)
                SelectBox(_boxPressIndex);
            _boxPressIndex = -1;
            _grip = BoxGrip.None;
        }
        if (_clearSelectionOnClick)
        {
            _clearSelectionOnClick = false;
            ClearSelectionByClick();
        }
        _panning = _draggingSprite = false;
        e.Pointer.Capture(null);
        UpdateHoverCursor(e.GetPosition(this), e.KeyModifiers);
    }

    /// <summary>
    /// Ends a drag whose pointer capture went away without a release (another window or a
    /// menu took the pointer). Without this the stroke, pan or axis drag stayed live, so the
    /// next hover kept painting or moving the axis. Mirrors OnPointerReleased, with no final
    /// position to apply.
    /// </summary>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!DragInProgress) return; // an ordinary hand-off, e.g. a polygon corner's press

        if (_painting)
        {
            _painting = false;
            _lastStrokePoint = null;
            if (_pickingStroke) _pickingStroke = false;
            else PaintStrokeFinished?.Invoke(); // closes the undo step, as a release would
        }
        if (_draggingSprite)
        {
            _draggingSprite = false;
            if (DragChangesOffset) OffsetDragFinished?.Invoke();
            else AxisDragFinished?.Invoke();
        }
        if (_grip != BoxGrip.None)
        {
            if (SelectedBox >= 0 && SelectedBox < Boxes.Count) Boxes[SelectedBox].Normalize();
            BoxEditFinished?.Invoke();
            _editingBoxes.Clear();
            _grip = BoxGrip.None;
            _boxPressIndex = -1;
        }
        if (_movingSelection)
        {
            _movingSelection = false;
            if (_selectDragged) { SelectionMoved?.Invoke(); SelectionMoveFinished?.Invoke(); }
        }
        if (_selecting)
        {
            _selecting = false;
            _lassoPoints = null; // no last point to close the path at
            _selectAddBase = null;
            SelectionChanged?.Invoke();
        }
        _clearSelectionOnClick = false; // an interrupted press is not a click that clears
        _panning = false;
        InvalidateVisual();
        Cursor = _lastMovePos is { } pos ? HoverCursor(pos, KeyModifiers.None) : Cursor.Default;
    }

    /// <summary>
    /// Applies a drag to the selected box. Movement is quantised to whole
    /// sprite pixels, so a box never lands on a fractional coordinate the
    /// format cannot store.
    /// </summary>
    private void DragBox(Point p)
    {
        if (SelectedBox < 0 || SelectedBox >= Boxes.Count) return;

        var d = ToSpriteUnits(p) - _grabPoint;
        int dx = (int)Math.Round(d.X), dy = (int)Math.Round(d.Y);
        if (dx == 0 && dy == 0) return;
        _boxDragMoved = true;

        if (_grip == BoxGrip.Body)
        {
            foreach (int index in _selectedBoxes)
            {
                if (index < 0 || index >= Boxes.Count) continue;
                var selected = Boxes[index];
                selected.X1 += dx; selected.X2 += dx;
                selected.Y1 += dy; selected.Y2 += dy;
            }
            _grabPoint += new Point(dx, dy);
            BoxChanged?.Invoke();
            InvalidateVisual();
            return;
        }

        var b = Boxes[SelectedBox];
        int left = b.Left, top = b.Top, right = b.Right, bottom = b.Bottom;
        switch (_grip)
        {
            case BoxGrip.Left: left += dx; break;
            case BoxGrip.Right: right += dx; break;
            case BoxGrip.Top: top += dy; break;
            case BoxGrip.Bottom: bottom += dy; break;
            case BoxGrip.TopLeft: left += dx; top += dy; break;
            case BoxGrip.TopRight: right += dx; top += dy; break;
            case BoxGrip.BottomLeft: left += dx; bottom += dy; break;
            case BoxGrip.BottomRight: right += dx; bottom += dy; break;
        }
        (b.X1, b.Y1, b.X2, b.Y2) = (left, top, right, bottom);
        _grabPoint += new Point(dx, dy);

        BoxChanged?.Invoke();
        InvalidateVisual();
    }

    private Rect PixelRect(PixelSelection selection)
    {
        var sr = SpriteRect();
        return new Rect(sr.X + selection.X * Zoom, sr.Y + selection.Y * Zoom,
            selection.Width * Zoom, selection.Height * Zoom);
    }

    /// <summary>
    /// Moves the selection by the pointer's pixel offset. Unlike hit-testing, this
    /// works past the sprite's edge, so a pasted block can be dragged off the canvas.
    /// </summary>
    private void MoveSelection(Point point)
    {
        if (!BrushPixelAt(point, out int x, out int y)) return;
        int dx = x - _selectionMoveStart.X, dy = y - _selectionMoveStart.Y;
        var original = _selectionMoveOriginal;
        int nx = original.X + dx;
        int ny = original.Y + dy;
        _selection = original with { X = nx, Y = ny };
        SelectionMoved?.Invoke();
        InvalidateVisual();
        UpdateSelectionTimer();
    }

    private void UpdateSelection(Point point)
    {
        if (_sprite is not { Width: > 0, Height: > 0 }) return;
        var r = SpriteRect();
        var clamped = new Point(Math.Clamp(point.X, r.Left, Math.Max(r.Left, r.Right - 0.001)),
            Math.Clamp(point.Y, r.Top, Math.Max(r.Top, r.Bottom - 0.001)));
        if (!TryPixelAt(clamped, out int x, out int y)) return;
        if (_selectionStart is not var (sx, sy)) return;
        int left = Math.Min(sx, x), top = Math.Min(sy, y);
        _selection = WithAddBase(new PixelSelection(left, top, Math.Abs(x - sx) + 1, Math.Abs(y - sy) + 1));
        InvalidateVisual();
        UpdateSelectionTimer();
    }

    /// <summary>A click clears the selection and settles a floating paste, like starting a new one.</summary>
    private void ClearSelectionByClick()
    {
        SelectionStarted?.Invoke();
        _selection = null;
        SelectionChanged?.Invoke();
        InvalidateVisual();
        UpdateSelectionTimer();
    }

    private void UpdateSelectionTimer()
    {
        bool shouldRun = _selection is not null && _sprite is not null && PaintMode && ActiveTool == PaintTool.Selection && SelectionAnimationMilliseconds > 0;
        if (shouldRun)
        {
            if (_selectionTimer is null)
            {
                _selectionTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(SelectionAnimationMilliseconds) };
                _selectionTimer.Tick += OnSelectionTimerTick;
            }
            else
            {
                _selectionTimer.Interval = TimeSpan.FromMilliseconds(SelectionAnimationMilliseconds);
            }
            if (!_selectionTimer.IsEnabled)
                _selectionTimer.Start();
        }
        else
        {
            if (_selectionTimer is not null)
                _selectionTimer.Stop();
        }
    }

    private void OnSelectionTimerTick(object? sender, EventArgs e)
    {
        _selectionDashOffset = (_selectionDashOffset + 1) % 6;
        InvalidateVisual();
    }

    private void StartLasso(Point point)
    {
        _lassoPoints = [];
        AddLassoPoint(point);
    }

    /// <summary>Adds a screen point to the lasso, clamped to the sprite, and rebuilds the selection from the closed path.</summary>
    private void AddLassoPoint(Point point)
    {
        if (_lassoPoints is null || _sprite is not { Width: > 0, Height: > 0 } sprite) return;
        var r = SpriteRect();
        var local = new Point(Math.Clamp((point.X - r.X) / Zoom, 0, sprite.Width), Math.Clamp((point.Y - r.Y) / Zoom, 0, sprite.Height));
        if (_lassoPoints.Count > 0 && _lassoPoints[^1] == local) return;
        _lassoPoints.Add(local);
        _selection = WithAddBase(LassoSelection(_lassoPoints, sprite.Width, sprite.Height));
        InvalidateVisual();
        UpdateSelectionTimer();
    }

    private void AddPolygonPoint(Point point)
    {
        if (_polygonPoints is null || _sprite is not { Width: > 0, Height: > 0 } sprite) return;
        var r = SpriteRect();
        var local = new Point(Math.Clamp((point.X - r.X) / Zoom, 0, sprite.Width), Math.Clamp((point.Y - r.Y) / Zoom, 0, sprite.Height));
        if (_polygonPoints.Count > 0 && _polygonPoints[^1] == local) return;
        _polygonPoints.Add(local);
        InvalidateVisual();
    }

    /// <summary>A new shape unioned with the selection a Shift-add started from, if any</summary>
    private PixelSelection? WithAddBase(PixelSelection? added) =>
        _selectAddBase is not { } b ? added : added is { } a ? UnionSelections(b, a) : b;

    /// <summary>Snaps a screen point to the nearest 45° direction from the last polygon corner, keeping its distance along that direction</summary>
    private Point SnapPolygonEdge(Point screen)
    {
        if (_polygonPoints is not { Count: > 0 }) return screen;
        var sr = SpriteRect();
        var last = new Point(sr.X + _polygonPoints[^1].X * Zoom, sr.Y + _polygonPoints[^1].Y * Zoom);
        double dx = screen.X - last.X, dy = screen.Y - last.Y;
        double step = Math.PI / 4;
        double angle = Math.Round(Math.Atan2(dy, dx) / step) * step;
        double ux = Math.Cos(angle), uy = Math.Sin(angle);
        double length = dx * ux + dy * uy;
        return new Point(last.X + ux * length, last.Y + uy * length);
    }

    private void ClosePolygon()
    {
        if (_polygonPoints is null || _sprite is not { Width: > 0, Height: > 0 } sprite) { _polygonPoints = null; return; }
        if (_polygonPoints.Count < 3)
        {
            _polygonPoints = null;
            _selection = _selectAddBase;
            _selectAddBase = null;
            SelectionChanged?.Invoke();
            InvalidateVisual();
            UpdateSelectionTimer();
            return;
        }
        _selection = WithAddBase(LassoSelection(_polygonPoints, sprite.Width, sprite.Height));
        _polygonPoints = null;
        _selectAddBase = null;
        SelectionChanged?.Invoke();
        InvalidateVisual();
        UpdateSelectionTimer();
    }

    /// <summary>
    /// Magic Wand: selects the contiguous same-index pixels under the point, cropped to their bounds.
    /// With addToSelection, unions the new region with the current selection instead of replacing it.
    /// </summary>
    private void StartMagicWand(Point point, bool addToSelection = false)
    {
        // Settle a floating paste first, so the wand picks the visible block it just stamped
        SelectionStarted?.Invoke();
        if (_sprite is not { } sprite || PaintPixels.From(sprite) is not { } pixels) return; // layers are indexed-only, so on true color the wand reads the sprite
        if (!TryPixelAt(point, out int x, out int y)) return;
        byte[] data = pixels.TrueColor ? pixels.Data : PaintTarget ?? pixels.Data;
        var wand = MagicWandSelection(data, pixels.TrueColor ? 4 : 1, x, y);
        _selection = addToSelection && _selection is { } existing
            ? UnionSelections(existing, wand)
            : wand;
        SelectionChanged?.Invoke();
        InvalidateVisual();
        UpdateSelectionTimer();
    }

    /// <summary>
    /// Pixels whose centers lie inside the closed path (nonzero winding, so a looped
    /// outline stays filled), cropped to their bounds; null when none do.
    /// </summary>
    private static PixelSelection? LassoSelection(List<Point> points, int width, int height)
    {
        if (points.Count < 3) return null;
        var full = new bool[width * height];
        int minX = width, minY = height, maxX = -1, maxY = -1;
        var crossings = new List<(double X, int Dir)>();
        for (int py = 0; py < height; py++)
        {
            double cy = py + 0.5;
            crossings.Clear();
            for (int i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                if ((a.Y <= cy) == (b.Y <= cy)) continue;
                crossings.Add((a.X + (cy - a.Y) * (b.X - a.X) / (b.Y - a.Y), b.Y > a.Y ? 1 : -1));
            }
            if (crossings.Count < 2) continue;
            crossings.Sort((l, r) => l.X.CompareTo(r.X));
            int winding = 0;
            for (int i = 0; i < crossings.Count - 1; i++)
            {
                winding += crossings[i].Dir;
                if (winding == 0) continue;
                int from = Math.Max(0, (int)Math.Ceiling(crossings[i].X - 0.5));
                int to = Math.Min(width, (int)Math.Ceiling(crossings[i + 1].X - 0.5));
                if (from >= to) continue;
                Array.Fill(full, true, py * width + from, to - from);
                minX = Math.Min(minX, from);
                maxX = Math.Max(maxX, to - 1);
                minY = Math.Min(minY, py);
                maxY = py;
            }
        }
        if (maxX < 0) return null;
        int w = maxX - minX + 1, h = maxY - minY + 1;
        var mask = new bool[w * h];
        for (int y = 0; y < h; y++)
            Array.Copy(full, (minY + y) * width + minX, mask, y * w, w);
        return new PixelSelection(minX, minY, w, h, mask);
    }

    /// <summary>
    /// Magic Wand: selects the contiguous same-color pixels under the point, cropped to their bounds.
    /// Exact match, no tolerance; contiguous like the Fill tool's flood fill. One or four bytes
    /// per pixel compare, so it works on indexed and true color data alike.
    /// </summary>
    private PixelSelection MagicWandSelection(byte[] data, int bpp, int startX, int startY)
    {
        int w = _sprite!.Width, h = _sprite!.Height;
        var mask = new bool[w * h];
        FloodFill(data, bpp, startX, startY, null, mask);
        int minX = w, minY = h, maxX = -1, maxY = -1;
        for (int i = 0; i < mask.Length; i++)
        {
            if (!mask[i]) continue;
            int x = i % w, y = i / w;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
        }
        int width = maxX - minX + 1, height = maxY - minY + 1;
        var region = new bool[width * height];
        for (int y = 0; y < height; y++)
            Array.Copy(mask, (minY + y) * w + minX, region, y * width, width);
        return new PixelSelection(minX, minY, width, height, region);
    }

    /// <summary>
    /// Unions two selections into the bounding box that covers both, with a mask that is true
    /// wherever either selection reaches; a null mask means the whole box is selected.
    /// </summary>
    private static PixelSelection UnionSelections(PixelSelection a, PixelSelection b)
    {
        int left = Math.Min(a.X, b.X);
        int top = Math.Min(a.Y, b.Y);
        int right = Math.Max(a.X + a.Width, b.X + b.Width);
        int bottom = Math.Max(a.Y + a.Height, b.Y + b.Height);
        int width = right - left;
        int height = bottom - top;
        var mask = new bool[width * height];
        OrInto(mask, a, left, top, width);
        OrInto(mask, b, left, top, width);
        return new PixelSelection(left, top, width, height, mask);
    }

    /// <summary>Marks the part of a selection that falls inside the box at (left, top), width wide.</summary>
    private static void OrInto(bool[] mask, PixelSelection s, int left, int top, int width)
    {
        int x0 = s.X - left, y0 = s.Y - top;
        for (int y = 0; y < s.Height; y++)
        {
            int t = (y0 + y) * width + x0;
            int sIdx = y * s.Width;
            for (int x = 0; x < s.Width; x++)
                if (s.Mask is null || s.Mask[sIdx + x]) mask[t + x] = true;
        }
    }

    /// <summary>
    /// Edges between selected and unselected pixels, merged into straight runs, relative to the selection's X and Y.
    /// Inward is +1 when the selected side is right/below the edge, -1 when left/above.
    /// </summary>
    private static List<(int X1, int Y1, int X2, int Y2, int Inward)> OutlineRuns(PixelSelection s)
    {
        var runs = new List<(int X1, int Y1, int X2, int Y2, int Inward)>();
        for (int j = 0; j <= s.Height; j++)
        {
            int start = -1, side = 0;
            for (int x = 0; x <= s.Width; x++)
            {
                int cur = x < s.Width && s.Contains(x, j - 1) != s.Contains(x, j) ? (s.Contains(x, j) ? 1 : -1) : 0;
                if (cur == side) continue;
                if (side != 0) runs.Add((start, j, x, j, side));
                start = x; side = cur;
            }
        }
        for (int i = 0; i <= s.Width; i++)
        {
            int start = -1, side = 0;
            for (int y = 0; y <= s.Height; y++)
            {
                int cur = y < s.Height && s.Contains(i - 1, y) != s.Contains(i, y) ? (s.Contains(i, y) ? 1 : -1) : 0;
                if (cur == side) continue;
                if (side != 0) runs.Add((i, start, i, y, side));
                start = y; side = cur;
            }
        }
        return runs;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        _cursorPosition = e.GetPosition(this);
        // A notch is 1; touchpads (and a Windows pinch) send fractions that add up to a step.
        int steps = _zoomSteps.Add(e.Delta.Y);
        if (steps != 0) StepZoom(steps, ZoomAroundCursor ? _cursorPosition : null); // StepZoom already raises ZoomChanged
        e.Handled = true;
    }

    /// <summary>macOS touchpad pinch, stepped through the same zoom levels as the wheel.</summary>
    private void OnPinch(object? sender, PointerDeltaEventArgs e)
    {
        _cursorPosition = e.GetPosition(this);
        int steps = _zoomSteps.Add(e.Delta.X / PinchZoomStep);
        if (steps != 0) StepZoom(steps, ZoomAroundCursor ? _cursorPosition : null);
        e.Handled = true;
    }

    private void RefreshCursorPosition()
    {
        if (_cursorPosition is not { } point || !Bounds.Contains(point)
            || (DragChangesOffset && (ElementScaleX == 0 || ElementScaleY == 0)))
        {
            CursorPositionCleared?.Invoke();
            return;
        }

        if (DragChangesOffset)
            point = ElementTransform().Invert().Transform(point);
        CursorPositionChanged?.Invoke(
            (int)Math.Floor((point.X - Origin.X) / Zoom),
            (int)Math.Floor((point.Y - Origin.Y) / Zoom));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _tipTimer?.Stop();
        _lastMovePos = null;
        _cursorPosition = null;
        CursorPositionCleared?.Invoke();
        if (PolygonSelect && _polygonPoints is { Count: > 0 }) InvalidateVisual(); // hide the next edge
        if (_hoverPos is null) return;
        _hoverPos = null;
        InvalidateVisual();
    }
}
