using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Sff;

namespace Editor;

/// <summary>
/// Paint Mode on the Sprites tab: pencil/eraser/fill/eyedropper on the sprite's
/// own pixel data. Deliberately basic — anything beyond single-pixel tools is
/// out of scope (PNG import already covers more involved editing).
/// Every tool but Replace also reaches true-color sprites: Pencil and Fill write
/// SpriteView.PaintColor as is, and the Eraser clears all four bytes of a pixel
/// (a zeroed pixel stands in for index 0).
///
/// Strokes apply live (so painting itself is instant) but stay pending — no main
/// undo entry, only a step in the paint history (MainWindow.PaintHistory.cs) — until Commit, or until switching away asks what to do with
/// them. Commit itself never happens on its own; the dialog's own Commit
/// choice just calls the same thing pressing the button would.
///
/// An optional top layer sits over the sprite's own pixels while a session is
/// pending. The sprite always shows the flattened result, so the tools and the
/// canvas need no layer awareness; Commit keeps the flattened pixels as one edit.
/// Layers are indexed-only.
/// </summary>
public partial class MainWindow
{
    private PaintPixels? _paintBaseline;
    private bool _paintBaselineDirty;
    /// <summary>Where a Shift+click line would have started before the session</summary>
    private BrushPoint? _paintBaselineBrushPoint;
    private Sprite? _paintBaselineSprite;
    private (PaintPixels Pixels, int Width, int Height, int X, int Y, bool[]? Mask)? _pixelClipboard;
    /// <summary>
    /// A pasted block that is still floating. StampedBefore is set only when layers forced an
    /// immediate stamp, since the block then has to land in the active layer; otherwise the
    /// sprite's pixels are untouched until Commit.
    /// </summary>
    private sealed record FloatingPasteState(Sprite Sprite, FloatingPaste Block, PaintPixels? StampedBefore);
    private FloatingPasteState? _floatingPaste;

    /// <summary>The base layer while a top layer exists; null otherwise. Holds the sprite's own pixels, without the top.</summary>
    private byte[]? _paintBaseLayer;
    /// <summary>The top layer, or null when the session has only the base. Index 0 is transparent.</summary>
    private byte[]? _paintTopLayer;
    private bool _paintTopVisible = true;
    private bool _paintBottomVisible = true;
    /// <summary>True when the paint tools draw on the top layer instead of the base.</summary>
    private bool _paintOnTop;

    private void WireSpritePaint()
    {
        SpriteCanvas.PaintStrokeStarted += OnPaintStrokeStarted;
        SpriteCanvas.InverseReplaceStarted += OnInverseReplaceStarted;
        SpriteCanvas.PaintStrokeAllowed = () =>
        {
            string tool = SpriteCanvas.ActiveTool.ToString(); // Pencil, Eraser, Fill and Replace read as their buttons do
            return _current is null || (!RefuseBorrowerEdit(_current, tool, "paint on") && ActiveLayerCanPaint(tool));
        };
        SpriteCanvas.PaintStrokeFinished += OnPaintStrokeFinished;
        SpriteCanvas.PixelsPainted += RecomposePaintLayers;
        SpriteCanvas.SelectionChanged += OnSelectionChanged;
        SpriteCanvas.SelectionStarted += SettleFloatingPaste;
        SpriteCanvas.SelectionMoved += OnSelectionMoved;
        SpriteCanvas.SelectionMoveFinished += OnSelectionMoveFinished;
        SpriteCanvas.ColorPicked += OnPaintColorPicked;
        SpriteCanvas.ColorPickedValue += c => StatusText.Text = $"Eyedropper picked RGBA {c.R}, {c.G}, {c.B}, {c.A}.";
        SpriteCanvas.PaintColorChanged += RefreshPaintColorSquare;

        // A mouse pick in the paint panel gives focus back to the canvas, so Space pans after it.
        // Handled events too: Button marks the release handled on its way to its own Click.
        foreach (var choice in new Control[]
                 {
                     PaintModeToggle, PencilToolButton, EraserToolButton, FillToolButton, EyedropperToolButton,
                     ReplaceToolButton, SelectionToolButton, RectangleSelectButton, LassoSelectButton,
                     PolygonSelectButton, MagicWandSelectButton, LayersToggle, BottomLayerButton, TopLayerButton,
                     BottomLayerVisibleBox, TopLayerVisibleBox,
                 })
            choice.AddHandler(PointerReleasedEvent, OnCanvasChoiceReleased, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private async void OnTogglePaintMode(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (PaintModeToggle.IsChecked != true && _paintBaseline is not null)
            {
                if (!PaintHasContentToKeep())
                {
                    DropPendingPaint(); // nothing to keep
                }
                else
                {
                    PaintModeToggle.IsChecked = true; // stays on until the user decides
                    var choice = await Dialogs.AskAboutPendingPaint(this);
                    if (choice == PendingPaintChoice.Cancel) return;
                    if (choice == PendingPaintChoice.Commit) CommitPendingPaint();
                    else DropPendingPaint();
                    PaintModeToggle.IsChecked = false;
                }
            }
            ApplyPaintMode(PaintModeToggle.IsChecked == true);
        }
        catch (Exception ex)
        {
            await Failed("OnTogglePaintMode", ex);
        }
    }

    private void ApplyPaintMode(bool on)
    {
        SpriteCanvas.PaintMode = on;
        SyncPaintToolButtons();
        if (on)
        {
            SelectFirstPaintTool(); // every session starts on the first working tool, Pencil first
        }
        else
        {
            foreach (var b in new[] { PencilToolButton, EraserToolButton, FillToolButton, EyedropperToolButton, ReplaceToolButton, SelectionToolButton, LayersToggle })
                b.IsChecked = false;
        }
        if (!on)
        {
            SettleFloatingPaste();
            SpriteCanvas.SetFloatingPaste(null);
            SpriteCanvas.SetSelection(null);
        }
        UpdateSelectionControls();
        UpdateToolPanels();
        RefreshLayerPanel();
    }

    /// <summary>
    /// Enables the paint tool buttons for the current sprite, and the brush boxes with them:
    /// Replace and the layers work on indexed sprites only, the rest on true color too. Undecoded sprites have no pixels, so nothing
    /// enables. A kind change can mute the active tool, and the first working tool takes over.
    /// </summary>
    private void SyncPaintToolButtons()
    {
        bool on = SpriteCanvas.PaintMode;
        bool indexed = _current?.Indexed is not null;
        bool hasPixels = _current is not null && PaintPixels.From(_current) is not null;
        PencilToolButton.IsEnabled = on && hasPixels;
        EraserToolButton.IsEnabled = on && hasPixels;
        FillToolButton.IsEnabled = on && hasPixels;
        EyedropperToolButton.IsEnabled = on && hasPixels;
        ReplaceToolButton.IsEnabled = on && indexed;
        SelectionToolButton.IsEnabled = on && hasPixels;
        BrushSizeBox.IsEnabled = on && hasPixels;
        ReplaceBrushSizeBox.IsEnabled = on && indexed;
        if (on && !ToolIsEnabled(SpriteCanvas.ActiveTool)) SelectFirstPaintTool();
        // The materials around the tools refresh with them: layer state and the paint color follow the sprite.
        SyncPaintLayerControls();
        RefreshPaintColorSquare();
    }

    /// <summary>Whether the given tool's button is enabled, i.e. works for the current sprite.</summary>
    private bool ToolIsEnabled(PaintTool tool) => tool switch
    {
        PaintTool.Pencil => PencilToolButton.IsEnabled,
        PaintTool.Eraser => EraserToolButton.IsEnabled,
        PaintTool.Fill => FillToolButton.IsEnabled,
        PaintTool.Eyedropper => EyedropperToolButton.IsEnabled,
        PaintTool.Replace => ReplaceToolButton.IsEnabled,
        PaintTool.Selection => SelectionToolButton.IsEnabled,
        _ => false,
    };

    /// <summary>Selects the first tool that still works for this sprite, Pencil first, Selection last.</summary>
    private void SelectFirstPaintTool()
    {
        foreach (var button in new[] { PencilToolButton, EraserToolButton, FillToolButton, EyedropperToolButton, ReplaceToolButton, SelectionToolButton })
        {
            if (button.IsEnabled) { OnSelectPaintTool(button, new RoutedEventArgs()); return; }
        }
    }

    /// <summary>Shows only the active tool's option panels, like Replace's colors.</summary>
    private void UpdateToolPanels()
    {
        bool on = SpriteCanvas.PaintMode;
        var tool = SpriteCanvas.ActiveTool;
        PaintColorPanel.IsVisible = on && tool is PaintTool.Pencil or PaintTool.Fill;
        BrushPanel.IsVisible = on && tool is PaintTool.Pencil or PaintTool.Eraser;
        SelectionPanel.IsVisible = on && tool == PaintTool.Selection;
        UpdateColorReplacerVisibility();
        ToolOptionsSection.IsVisible = PaintColorPanel.IsVisible || BrushPanel.IsVisible || SelectionPanel.IsVisible || ColorReplacerPanel.IsVisible;
        RefreshPaintColorSquare();
    }

    /// <summary>Paints the square with the Pencil/Fill color. Indexed sprites show its index, true color its alpha as a strip</summary>
    private void RefreshPaintColorSquare()
    {
        if (PaintColorSquare is not { } btn || PaintColorIndexText is not { } text) return;
        bool trueColor = _current?.Direct is not null;
        PaintColorAlpha.IsVisible = trueColor;
        btn.Cursor = trueColor ? new Cursor(StandardCursorType.Hand) : null;
        if (trueColor)
        {
            var c = SpriteCanvas.PaintColor;
            FillCompareSquare(btn, PaintColorAlpha, c);
            text.Text = "";
            ToolTip.SetTip(btn, $"RGBA {c.R}, {c.G}, {c.B}, {c.A}. Click to change it.");
            btn.BorderThickness = new Thickness(0);
            return;
        }
        int ix = SpriteCanvas.PaintColorIndex;
        if (ActivePalette() is { } pal && ix >= 0 && ix < pal.Colors.Length)
        {
            var c = pal.Colors[ix];
            btn.Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(c.R, c.G, c.B));
            double luma = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            text.Foreground = luma > 140 ? Avalonia.Media.Brushes.Black : Avalonia.Media.Brushes.White;
            text.Text = ix.ToString(System.Globalization.CultureInfo.InvariantCulture);
            ToolTip.SetTip(btn, $"Index {ix}: RGB {c.R}, {c.G}, {c.B}");
        }
        else
        {
            btn.Background = ThemeResource("ThemeFieldBg");
            text.Text = "";
            ToolTip.SetTip(btn, null);
        }
        // Empty gets the Separator outline, so it reads on dark and light panels alike
        bool empty = text.Text is "";
        btn.BorderBrush = empty ? ThemeResource("ThemeSeparator") : Avalonia.Media.Brushes.Transparent;
        btn.BorderThickness = new Thickness(empty ? 1 : 0);
    }

    /// <summary>Replace's panel has its own Brush box; both edit the one shared size.</summary>
    private void OnBrushSizeChanged(object? sender, NumericUpDownValueChangedEventArgs e)
    {
        if (sender is not NumericUpDown box || BrushSizeBox is null || ReplaceBrushSizeBox is null) return;
        var other = ReferenceEquals(box, BrushSizeBox) ? ReplaceBrushSizeBox : BrushSizeBox;
        if (other.Value != box.Value) other.Value = box.Value;
        SpriteCanvas.BrushSize = (int)(box.Value ?? 1);
    }

    /// <summary>Tool buttons are hand-managed as a radio group — Avalonia's ToggleButton has no GroupName.</summary>
    private void OnSelectPaintTool(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag } clicked) return;

        foreach (var b in new[] { PencilToolButton, EraserToolButton, FillToolButton, EyedropperToolButton, ReplaceToolButton, SelectionToolButton })
            b.IsChecked = ReferenceEquals(b, clicked);

        SpriteCanvas.ActiveTool = tag switch
        {
            "Eraser" => PaintTool.Eraser,
            "Fill" => PaintTool.Fill,
            "Eyedropper" => PaintTool.Eyedropper,
            "Replace" => PaintTool.Replace,
            "Selection" => PaintTool.Selection,
            _ => PaintTool.Pencil,
        };
        if (tag != "Selection")
        {
            SettleFloatingPaste();
            SpriteCanvas.SetSelection(null);
        }
        UpdateToolPanels();
    }

    private void OnSelectSelectionShape(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag }) return;
        SpriteCanvas.LassoSelect = tag == "Lasso";
        SpriteCanvas.MagicWandSelect = tag == "MagicWand";
        SpriteCanvas.PolygonSelect = tag == "Polygon";
        RectangleSelectButton.IsChecked = tag == "Rectangle";
        LassoSelectButton.IsChecked = tag == "Lasso";
        MagicWandSelectButton.IsChecked = tag == "MagicWand";
        PolygonSelectButton.IsChecked = tag == "Polygon";
    }

    /// <summary>
    /// Choosing a tool, shape, mode or layer with the mouse hands focus back to the canvas, so
    /// Space pans straight away, as in image editors whose tool buttons never take focus.
    /// On release, not press: Button.OnLostFocus clears IsPressed, which would cancel the click.
    /// Keyboard activation raises no pointer release, so the button keeps focus.
    /// A floated paint panel is its own window, so it keeps the focus it was given.
    /// </summary>
    private void OnCanvasChoiceReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        if (sender is not Visual pressed || TopLevel.GetTopLevel(pressed) != TopLevel.GetTopLevel(SpriteCanvas)) return;
        SpriteCanvas.Focus();
    }

    /// <summary>Right-click on the Sprites tab canvas: Eyedropper is a one-shot pick here, whatever tool is currently active.</summary>
    private void OnSpriteCanvasContextRequested(int boxIndex, Point pos)
    {
        if (boxIndex >= 0)
        {
            ShowContextMenu(SpriteCanvas,
                ("Center Axis in Canvas", SpriteCanvas.CenterAxis),
                ("Center Image in Canvas", SpriteCanvas.CenterImage),
                MenuSeparator,
                ("Find Similar Sprites…", () => OnFindSimilarSprites(null, new RoutedEventArgs())),
                ("Pin onion skin to this sprite", PinSpriteAsOnion));
            return;
        }
        ShowContextMenu(SpriteCanvas,
            ("Center Axis in Canvas", SpriteCanvas.CenterAxis),
            ("Center Image in Canvas", SpriteCanvas.CenterImage),
            MenuSeparator,
            ("Eyedropper: Pick Color Here", () => SpriteCanvas.PickColorAt(pos)),
            MenuSeparator,
            ("Find Similar Sprites…", () => OnFindSimilarSprites(null, new RoutedEventArgs())),
            ("Pin onion skin to this sprite", PinSpriteAsOnion));
    }

    /// <summary>Canvas menu: pins the onion skin to the sprite currently shown, and turns it on.</summary>
    private void PinSpriteAsOnion()
    {
        if (_current is null) return;
        _onionGroup = _current.Group;
        _onionIndex = _current.Index;
        if (!_onionSkin) OnToggleOnion(null, new RoutedEventArgs());
        else { SyncOnionControls(); RefreshSprite(); ShowFrame(); }
        StatusText.Text = $"Onion skin pinned to sprite {_onionGroup},{_onionIndex}.";
    }

    /// <summary>
    /// Captures the pixel state a pending session is measured against. Only once
    /// per session: a second stroke on the same sprite must not move the
    /// commit-or-drop baseline forward.
    /// </summary>
    private void CapturePaintBaseline()
    {
        if (_paintBaseline is not null && ReferenceEquals(_paintBaselineSprite, _current)) return;
        if (_current is not { } sprite || PaintPixels.From(sprite) is not { } pixels) return;
        _paintBaseline = pixels.Snapshot();
        _paintBaselineDirty = sprite.PixelsDirty;
        _paintBaselineBrushPoint = SpriteCanvas.LastBrushPoint;
        _paintBaselineSprite = sprite;
    }

    /// <summary>
    /// Starts the paint history (and the session's baseline) before a stroke or paste. A sprite
    /// that borrows its pixels never gets here (PaintStrokeAllowed / paste refuse it).
    /// </summary>
    private void OnPaintStrokeStarted()
    {
        SettleFloatingPaste(); // a stroke makes the pasted pixels part of the session
        if (_current is not { } sprite || PaintPixels.From(sprite) is null) return;
        EnsurePaintHistory();
        CapturePaintBaseline();
    }

    /// <summary>The history state the last Replace click left, so a double-click can fold that click into its own step</summary>
    private PaintState? _replaceClickState;

    private void OnPaintStrokeFinished()
    {
        if (PaintSessionHasChanges()) MarkPaintPendingDirty();
        bool replaceAll = SpriteCanvas.ActiveTool == PaintTool.Replace && SpriteCanvas.ReplaceAllStroke;
        var clickState = _replaceClickState;
        _replaceClickState = null;
        var stateBefore = CurrentPaintState();
        PaintStep(SpriteCanvas.ActiveTool switch
        {
            PaintTool.Eraser => "eraser stroke",
            PaintTool.Fill => "fill",
            PaintTool.Replace => replaceAll ? "replace all" : "replace stroke",
            _ => "pencil stroke",
        });
        if (replaceAll) MergePaintStepIntoPrevious(clickState);
        // Only a click that made a step of its own has one to fold in
        else if (SpriteCanvas.ActiveTool == PaintTool.Replace && CurrentPaintState() is { } after && !ReferenceEquals(after, stateBefore))
            _replaceClickState = after;
        SyncPaintButtons();
    }

    private void MarkPaintPendingDirty()
    {
        if (_file is null) return;
        _dirty = true;
        UpdateTitle();
        SyncSaveMenu();
    }

    private void OnSelectionChanged() => UpdateSelectionControls();

    private void OnSelectionMoveFinished()
    {
        PaintStep("move selection");
        // A move is a pending change of its own, so it counts as unsaved after a save.
        if (_floatingPaste is not null) MarkPaintPendingDirty();
    }

    private void OnSelectionMoved()
    {
        if (_floatingPaste is not { } floating || !ReferenceEquals(floating.Sprite, _current)
            || SpriteCanvas.Selection is not { } selection)
            return;
        var sprite = floating.Sprite;
        floating.Block.X = selection.X;
        floating.Block.Y = selection.Y;
        if (floating.StampedBefore is { } before)
        {
            if (ActivePaintPixels() is not { } target) return;
            // Rebuilt from the pre-paste pixels each time, so a block dragged off the edge comes back intact.
            var pixels = before.Snapshot();
            int bpp = pixels.TrueColor ? 4 : 1;
            StampPixels(floating.Block.Data, floating.Block.Width * bpp,
                Math.Min(floating.Block.Width, sprite.Width), Math.Min(floating.Block.Height, sprite.Height),
                pixels.Data, bpp, sprite.Width, sprite.Height, selection.X, selection.Y);
            Array.Copy(pixels.Data, target.Data, pixels.Data.Length);
            RecomposePaintLayers();
            sprite.PixelsDirty = true;
            SpriteCanvas.Show(sprite, ActivePalette(), _showMask);
            MarkPaintPendingDirty();
        }
        else
        {
            // Only the block's place changes; the pixels stay as they were until Commit.
            SpriteCanvas.SetFloatingPaste(floating.Block);
        }
        UpdateSelectionControls();
    }

    private void UpdateSelectionControls()
    {
        if (CopySelectionButton is null || PasteSelectionButton is null) return;
        bool enabled = PaintModeToggle?.IsChecked == true && _current is not null && PaintPixels.From(_current) is not null;
        // A copy keeps its kind (indexed or true color), so Paste needs a matching sprite.
        bool pasteEnabled = enabled && _pixelClipboard is not null
            && (_current?.Direct is not null) == _pixelClipboard!.Value.Pixels.TrueColor;
        CopySelectionButton.IsEnabled = enabled && SpriteCanvas.Selection is { Width: > 0, Height: > 0 };
        PasteSelectionButton.IsEnabled = pasteEnabled;
    }

    private void EraseSelection()
    {
        if (SpriteCanvas.Selection is not { Width: > 0, Height: > 0 } selection) return;
        if (_current is not { Width: int w, Height: int h } sprite) return;
        if (DeleteFloatingPaste()) return; // a pasted block goes back to what was under it
        if (ActivePaintPixels() is not { } target) return;
        if (!ActiveLayerCanPaint("Erase Selection")) return;
        if (RefuseBorrowerEdit(sprite, "Erase Selection", "erase selection")) return;

        int x0 = Math.Max(selection.X, 0);
        int y0 = Math.Max(selection.Y, 0);
        int x1 = Math.Min(selection.X + selection.Width, w);
        int y1 = Math.Min(selection.Y + selection.Height, h);

        bool any = false;
        for (int y = y0; y < y1 && !any; y++)
        {
            for (int x = x0; x < x1 && !any; x++)
            {
                int rx = x - selection.X;
                int ry = y - selection.Y;
                if (selection.Contains(rx, ry) && !target.IsCleared(y * w + x))
                    any = true;
            }
        }
        if (!any) return;

        OnPaintStrokeStarted();
        for (int y = y0; y < y1; y++)
        {
            for (int x = x0; x < x1; x++)
            {
                int rx = x - selection.X;
                int ry = y - selection.Y;
                if (selection.Contains(rx, ry))
                    target.Erase(y * w + x);
            }
        }
        RecomposePaintLayers();
        sprite.PixelsDirty = true;
        SpriteCanvas.Show(sprite, ActivePalette(), _showMask);
        if (PaintSessionHasChanges()) MarkPaintPendingDirty();
        PaintStep("erase selection");
        SyncPaintButtons();
    }

    /// <summary>
    /// Delete on a floating paste drops the block, like clearing a floating selection in an
    /// image editor. A block that was stamped already (layers on) puts back what it covered.
    /// The selection goes with it, since it only bounded the paste, and the session records
    /// the removal, so Undo brings the block back.
    /// </summary>
    private bool DeleteFloatingPaste()
    {
        if (_floatingPaste is not { } floating || !ReferenceEquals(floating.Sprite, _current)) return false;
        bool stamped = floating.StampedBefore is not null;
        if (floating.StampedBefore is { } before)
        {
            if (ActivePaintPixels() is not { } target || target.Data.Length != before.Data.Length
                || target.TrueColor != before.TrueColor) return false;

            Array.Copy(before.Data, target.Data, target.Data.Length);
            RecomposePaintLayers(); // the block may have gone into a layer
        }

        _floatingPaste = null;
        SpriteCanvas.SetFloatingPaste(null);
        SpriteCanvas.SetSelection(null); // the marquee only bounded the paste
        if (stamped)
        {
            floating.Sprite.PixelsDirty = PaintSessionHasChanges() || _paintBaselineDirty;
            SpriteCanvas.Show(floating.Sprite, ActivePalette(), _showMask);
        }
        PaintStep("delete paste");
        SyncDirtyFromUndo();
        StatusText.Text = floating.StampedBefore is null
            ? "Deleted the floating selection."
            : "Deleted the pasted selection; the pixels under it are back.";
        return true;
    }

    private void OnCopySelection(object? sender, RoutedEventArgs e)
    {
        if (_current is not { Width: int w, Height: int h } sprite || SpriteCanvas.Selection is not { } selection) return;
        // A floating block is not in the pixels yet, so Copy takes the block itself.
        if (_floatingPaste is { } floating && ReferenceEquals(floating.Sprite, sprite))
        {
            var block = floating.Block;
            _pixelClipboard = (new PaintPixels(block.Data, block.TrueColor), block.Width, block.Height, block.X, block.Y, block.Mask);
            UpdateSelectionControls();
            StatusText.Text = $"Copied selection {block.Width}×{block.Height}.";
            return;
        }
        // The active layer, not the flattened sprite: copying the top must not bring the bottom with it.
        if (ActivePaintPixels() is not { } pixels) return;
        int bpp = pixels.TrueColor ? 4 : 1;
        var copy = new byte[selection.Width * selection.Height * bpp]; // off-canvas and off-lasso parts stay transparent
        for (int y = 0; y < selection.Height; y++)
            for (int x = 0; x < selection.Width; x++)
            {
                int sx = selection.X + x, sy = selection.Y + y;
                if (selection.Contains(x, y) && sx >= 0 && sx < w && sy >= 0 && sy < h)
                    Array.Copy(pixels.Data, (sy * w + sx) * bpp, copy, (y * selection.Width + x) * bpp, bpp);
            }
        _pixelClipboard = (new PaintPixels(copy, pixels.TrueColor), selection.Width, selection.Height, selection.X, selection.Y, selection.Mask);
        UpdateSelectionControls();
        StatusText.Text = $"Copied selection {selection.Width}×{selection.Height}.";
    }

    /// <summary>
    /// Pastes the clipboard back at the spot it was copied from, as a floating
    /// selection, switching to the Select tool so it can be dragged right away.
    /// Clamped to the sprite if it has shrunk since the copy. The block is only
    /// drawn until Commit, unless layers are on: then it has to land in the
    /// active layer at once.
    /// </summary>
    private void OnPasteSelection(object? sender, RoutedEventArgs e)
    {
        if (_current is not { Width: int w, Height: int h } sprite || _pixelClipboard is not { } clip) return;
        if (!ActiveLayerCanPaint("Paste")) return;
        if (RefuseBorrowerEdit(sprite, "Paste", "paste into")) return;
        if (ActivePaintPixels() is not { } target) return;
        if (clip.Pixels.TrueColor != target.TrueColor) return; // the Paste button already checks this

        int width = Math.Min(clip.Width, sprite.Width);
        int height = Math.Min(clip.Height, sprite.Height);
        int x = Math.Clamp(clip.X, 0, sprite.Width - width);
        int y = Math.Clamp(clip.Y, 0, sprite.Height - height);

        OnPaintStrokeStarted(); // also settles any earlier floating paste
        bool layersOn = _paintBaseLayer is not null;
        PaintPixels? beforePaste = null;
        if (layersOn)
        {
            beforePaste = target.Snapshot();
            int bpp = target.TrueColor ? 4 : 1;
            StampPixels(clip.Pixels.Data, clip.Width * bpp, width, height, target.Data, bpp, sprite.Width, sprite.Height, x, y);
            RecomposePaintLayers();
            sprite.PixelsDirty = true;
        }

        var block = new FloatingPaste(clip.Pixels.Data, target.TrueColor, clip.Width, clip.Height, clip.Mask, x, y);
        _floatingPaste = new FloatingPasteState(sprite, block, beforePaste);
        SpriteCanvas.SetFloatingPaste(layersOn ? null : block);
        OnSelectPaintTool(SelectionToolButton, new RoutedEventArgs());
        // Kept unclamped so the marquee matches a block that hangs past the sprite's edge
        SpriteCanvas.SetSelection(new PixelSelection(x, y, clip.Width, clip.Height, clip.Mask), clampToSprite: false);
        if (layersOn) SpriteCanvas.Show(sprite, ActivePalette(), _showMask);
        MarkPaintPendingDirty();
        PaintStep("paste");
        SyncPaintButtons();
        StatusText.Text = layersOn
            ? $"Pasted floating selection {width}×{height}. Drag it, then commit."
            : $"Pasted floating selection {width}×{height}. Move it freely; Commit stamps it.";
    }

    private void OnCommitPaint(object? sender, RoutedEventArgs e) => CommitPendingPaint();

    /// <summary>Discards the pending session and its paint history, like Discard and the Sounds tab's Reset. No undo.</summary>
    private void OnResetPaint(object? sender, RoutedEventArgs e)
    {
        if (_paintBaseline is null) return;
        SpriteCanvas.SetSelection(null);
        DropPendingPaint();
        StatusText.Text = "Reset pending paint changes.";
    }

    /// <summary>Turns the pending session into one real, undoable edit.</summary>
    private void CommitPendingPaint()
    {
        if (_paintBaseline is not { } before || _paintBaselineSprite is not { } sprite) return;
        void SetPixels(Sprite s, byte[] data)
        {
            if (before.TrueColor) s.Direct = data; else s.Indexed = data;
        }

        if (!SessionMatchesSprite(before, sprite))
        {
            // The sprite's pixels were replaced under the session, e.g. a palette mapping
            // turned it indexed; the session can't be applied to them, so it dissolves.
            DissolvePaintSession();
            return;
        }

        StampFloatingPaste(); // a block that was only drawn becomes pixels now
        bool changed = PaintPixels.From(sprite) is { } after && !before.Same(after);
        if (changed)
        {
            var afterCopy = PaintPixels.From(sprite)!.Snapshot();
            bool afterDirty = sprite.PixelsDirty;
            bool beforeDirty = _paintBaselineDirty;
            BrushPoint? beforePoint = _paintBaselineBrushPoint, afterPoint = SpriteCanvas.LastBrushPoint;

            // The session already applied itself live, so record the reversal
            // rather than re-applying — same pattern as the axis-drag undo entry.
            _undo.Record("paint sprite",
                () => { SetPixels(sprite, (byte[])before.Data.Clone()); sprite.PixelsDirty = beforeDirty; SpriteCanvas.RestoreBrushPoint(sprite, beforePoint, unlessForgotten: true); AfterEdit(); },
                () => { SetPixels(sprite, (byte[])afterCopy.Data.Clone()); sprite.PixelsDirty = afterDirty; SpriteCanvas.RestoreBrushPoint(sprite, afterPoint, unlessForgotten: true); AfterEdit(); });
            MarkDirty();
        }

        _paintBaseline = null;
        _paintBaselineSprite = null;
        _floatingPaste = null;
        SpriteCanvas.SetFloatingPaste(null);
        ClearPaintLayers(); // the sprite already shows the flattened result
        ClearPaintHistory();
        SyncPaintButtons();
        if (!changed) SyncDirtyFromUndo(); // after the session is cleared, so a leftover empty layer can't count as a change
    }

    /// <summary>Reverts the pending session's pixels and drops it — no undo entry, since nothing was ever committed.</summary>
    private void DropPendingPaint()
    {
        if (_paintBaseline is not { } before || _paintBaselineSprite is not { } sprite) return;
        if (!SessionMatchesSprite(before, sprite))
        {
            // The sprite's pixels changed under the session; don't resurrect the old ones.
            DissolvePaintSession();
            if (ReferenceEquals(sprite, _current)) SpriteCanvas.Show(_current, ActivePalette(), _showMask);
            return;
        }
        if (before.TrueColor) sprite.Direct = before.Data; else sprite.Indexed = before.Data;
        sprite.PixelsDirty = _paintBaselineDirty;
        SpriteCanvas.RestoreBrushPoint(sprite, _paintBaselineBrushPoint, unlessForgotten: true);
        _paintBaseline = null;
        _paintBaselineSprite = null;
        _floatingPaste = null;
        SpriteCanvas.SetFloatingPaste(null);
        ClearPaintLayers();
        ClearPaintHistory();
        SyncPaintButtons();
        if (ReferenceEquals(sprite, _current)) SpriteCanvas.Show(_current, ActivePalette(), _showMask);
        SyncDirtyFromUndo();
    }

    /// <summary>
    /// True when the sprite's pixel data is still the kind and size the session recorded.
    /// A palette mapping or sprite replace can convert a sprite under a pending session;
    /// applying such a session would resurrect old pixels over the new ones, so commit and
    /// drop dissolve it instead.
    /// </summary>
    private static bool SessionMatchesSprite(PaintPixels baseline, Sprite sprite) =>
        PaintPixels.From(sprite) is { } now
        && now.TrueColor == baseline.TrueColor
        && now.Data.Length == baseline.Data.Length;

    /// <summary>True when the pending session's pixels differ from what they were before it started.</summary>
    private bool PendingPaintChanged() =>
        _paintBaseline is { } before && _paintBaselineSprite is not null
        && PaintPixels.From(_paintBaselineSprite) is { } now && !before.Same(now);

    /// <summary>Worth asking about when leaving: pixels changed or a block floats. An empty layer alone is dropped.</summary>
    private bool PaintHasContentToKeep() => PendingPaintChanged() || _floatingPaste is not null;

    /// <summary>Ends a pending session without applying or undoing it: its baseline no longer matches the sprite.</summary>
    private void DissolvePaintSession()
    {
        _paintBaseline = null;
        _paintBaselineSprite = null;
        _floatingPaste = null;
        SpriteCanvas.SetFloatingPaste(null);
        ClearPaintLayers();
        ClearPaintHistory();
        SyncPaintButtons();
        SpriteCanvas.SetSelection(null);
        SyncDirtyFromUndo();
        StatusText.Text = "The sprite's pixels changed while the session was pending; its paint changes were dropped.";
    }

    /// <summary>
    /// Called before switching away from a sprite (or the Sprites tab) with a
    /// pending paint session. True to proceed with the switch, false to stay
    /// put (the caller reverts whatever selection triggered this).
    /// </summary>
    private async Task<bool> ResolvePendingPaintBeforeSwitch()
    {
        if (_paintBaseline is null) return true;
        if (!PaintHasContentToKeep())
        {
            DropPendingPaint(); // nothing to commit, e.g. only an empty layer was added
            return true;
        }
        var choice = await Dialogs.AskAboutPendingPaint(this);
        switch (choice)
        {
            case PendingPaintChoice.Commit: CommitPendingPaint(); return true;
            case PendingPaintChoice.Discard: DropPendingPaint(); return true;
            default: return false;
        }
    }

    /// <summary>On a true-color sprite the paint color square opens the color picker; Cancel puts the old color back.</summary>
    private void OnPaintColorSquareTapped(object? sender, TappedEventArgs e)
    {
        try
        {
            if (_current?.Direct is null) return;
            // Clicks inside the open picker can bubble up to the square it hangs from
            if (e.Source is not Visual clicked || !(ReferenceEquals(clicked, PaintColorSquare) || PaintColorSquare.IsVisualAncestorOf(clicked))) return;
            var before = SpriteCanvas.PaintColor;
            ColorPickerFlyout.Open(PaintColorSquare, Avalonia.Media.Color.FromArgb(before.A, before.R, before.G, before.B), alpha: true,
                c => SpriteCanvas.PaintColor = new Rgba(c.R, c.G, c.B, c.A),
                () => { },
                () => SpriteCanvas.PaintColor = before);
        }
        catch (Exception ex)
        {
            CrashLog.Write("OnPaintColorSquareTapped", ex);
        }
    }

    /// <summary>
    /// Eyedropper picked a color — feed it back through the normal swatch-click
    /// path (which also sets SpriteCanvas.PaintColorIndex) so the RGBA editor
    /// and swatch highlight stay in sync with what Paint Mode is using. Also
    /// shown in the status bar, since the RGBA editor itself lives on the
    /// Palettes tab and isn't visible while painting on the Sprites tab.
    /// </summary>
    private void OnPaintColorPicked(int index)
    {
        if (_armedReplaceSlot is int slot) { SetReplaceSlot(slot, index); return; }

        // Highlight it in the sprite panel's grid, same as clicking that swatch directly
        Swatches.SelectOnly(index);
        OnSwatchClicked(ActivePalette(), Swatches, index);
        StatusText.Text = $"Eyedropper picked index {index}.";
    }

    /// <summary>
    /// Writes a pasted block over the target, clipped to the target's edges. A pixel the
    /// source draws transparent (index 0; alpha 0 for true color) leaves the target as it
    /// was, so the block doesn't erase what is under it.
    /// </summary>
    private static void StampPixels(byte[] source, int sourceStride, int width, int height,
        byte[] target, int bpp, int targetWidth, int targetHeight, int x, int y)
    {
        for (int row = 0; row < height; row++)
        {
            int ty = y + row;
            if (ty < 0 || ty >= targetHeight) continue;
            for (int col = 0; col < width; col++)
            {
                int tx = x + col;
                int o = row * sourceStride + col * bpp;
                bool transparent = bpp == 1 ? source[o] == 0 // index 0 leaves what is under it
                                            : source[o + 3] == 0; // as drawn: alpha 0 leaves what is under it
                if (tx >= 0 && tx < targetWidth && !transparent)
                    Array.Copy(source, o, target, (ty * targetWidth + tx) * bpp, bpp);
            }
        }
    }

    // ---- Layers -------------------------------------------------------------

    /// <summary>The pixels the paint tools write to: the active layer (indexed), or the sprite's own pixels when there is no top layer.</summary>
    private PaintPixels? ActivePaintPixels() =>
        SpriteCanvas.PaintTarget is { } layer ? new PaintPixels(layer, false)
        : _current is { } sprite ? PaintPixels.From(sprite) : null;

    /// <summary>Paint goes only to a visible layer; a hidden one would change pixels nobody can see.</summary>
    private bool ActiveLayerCanPaint(string title)
    {
        if (_paintBaseLayer is null) return true;
        if (_paintOnTop ? _paintTopVisible : _paintBottomVisible) return true;
        ShowPopup(title, $"The {(_paintOnTop ? "top" : "bottom")} layer is hidden. Show it to change it.");
        return false;
    }

    private bool LayersShown => PaintModeToggle.IsChecked == true && LayersToggle.IsChecked == true;

    private void OnToggleLayers(object? sender, RoutedEventArgs e) => RefreshLayerPanel();

    /// <summary>
    /// Closing the panel (or leaving Paint Mode) merges the visible layers into the
    /// bottom, since the panel is the only way to reach the top.
    /// </summary>
    private void RefreshLayerPanel()
    {
        if (!LayersShown && _paintTopLayer is not null) MergePaintLayers();
        SyncPaintLayerControls();
    }

    /// <summary>Adds an empty top layer to the pending session, starting the session if needed.</summary>
    private void OnAddPaintLayer(object? sender, RoutedEventArgs e)
    {
        if (_current is not { Indexed: { } pixels } sprite || _paintTopLayer is not null) return;
        if (RefuseBorrowerEdit(sprite, "Add Layer", "add a layer to")) return;

        EnsurePaintHistory();
        SettleFloatingPaste(); // the layer starts from what is already there
        CapturePaintBaseline();
        _paintBaseLayer = (byte[])pixels.Clone();
        _paintTopLayer = new byte[pixels.Length];
        _paintTopVisible = true;
        _paintBottomVisible = true;
        _paintOnTop = true;
        AfterPaintLayersChanged();
        PaintStep("add layer");
        StatusText.Text = "Added a top layer. Commit merges it into the sprite.";
    }

    /// <summary>Discards the top layer. The sprite goes back to the bottom layer's pixels.</summary>
    private void OnDeletePaintLayer(object? sender, RoutedEventArgs e)
    {
        if (_current is not { Indexed: { } pixels } || _paintBaseLayer is not { } baseLayer || _paintTopLayer is null) return;
        EnsurePaintHistory();
        SettleFloatingPaste();
        baseLayer.CopyTo(pixels, 0);
        _paintBaseLayer = null;
        _paintTopLayer = null;
        _paintOnTop = false;
        _paintTopVisible = true;
        _paintBottomVisible = true;
        AfterPaintLayersChanged();
        PaintStep("delete layer");
        StatusText.Text = "Deleted the top layer.";
    }

    /// <summary>
    /// Bakes the visible layers into the bottom layer and drops the top. The sprite
    /// already shows that result, so only the layers go; the session stays pending.
    /// </summary>
    private void OnMergeLayers(object? sender, RoutedEventArgs e)
    {
        if (_paintTopLayer is null) return;
        MergePaintLayers();
        StatusText.Text = "Merged the layers into the bottom layer.";
    }

    /// <summary>The sprite already shows the merged result, so merging only drops the layers and keeps the session pending.</summary>
    private void MergePaintLayers()
    {
        EnsurePaintHistory();
        SettleFloatingPaste();
        ClearPaintLayers();
        PaintStep("merge layers");
        SyncPaintButtons();
    }

    /// <summary>Bottom/Top toggles: which layer the paint tools draw on.</summary>
    private void OnSelectPaintLayer(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { Tag: string tag }) return;
        SettleFloatingPaste();
        _paintOnTop = tag == "Top" && _paintTopLayer is not null;
        SpriteCanvas.PaintTarget = ActivePaintLayerPixels();
        SyncPaintLayerControls();
    }

    private void OnBottomLayerVisibleChanged(object? sender, RoutedEventArgs e)
    {
        if (_paintBaseLayer is null || _paintTopLayer is null) return;
        EnsurePaintHistory();
        SettleFloatingPaste();
        _paintBottomVisible = BottomLayerVisibleBox.IsChecked == true;
        AfterPaintLayersChanged();
        PaintStep(_paintBottomVisible ? "show bottom layer" : "hide bottom layer");
    }

    private void OnTopLayerVisibleChanged(object? sender, RoutedEventArgs e)
    {
        if (_paintTopLayer is null) return;
        EnsurePaintHistory();
        SettleFloatingPaste();
        _paintTopVisible = TopLayerVisibleBox.IsChecked == true;
        AfterPaintLayersChanged();
        PaintStep(_paintTopVisible ? "show top layer" : "hide top layer");
    }

    /// <summary>Flattens the layers into the sprite's pixels: the visible bottom, then every visible non-transparent top pixel over it.</summary>
    private void RecomposePaintLayers()
    {
        if (_paintBaseLayer is not { } baseLayer || _paintTopLayer is not { } top
            || _paintBaselineSprite?.Indexed is not { } dest || dest.Length != baseLayer.Length || dest.Length != top.Length)
            return;
        if (_paintBottomVisible) baseLayer.CopyTo(dest, 0);
        else Array.Clear(dest, 0, dest.Length);
        if (!_paintTopVisible) return;
        for (int i = 0; i < dest.Length; i++)
            if (top[i] != Sprite.TransparentIndex) dest[i] = top[i];
    }

    /// <summary>The pixels of the layer the tools draw on, or null when there is no top layer (the sprite's own pixels are used).</summary>
    private byte[]? ActivePaintLayerPixels() => _paintOnTop ? _paintTopLayer : _paintBaseLayer;

    /// <summary>
    /// A stroke, paste, selection or layer change can't be half-finished across it, so a
    /// floating paste is settled first: a block that was only drawn is stamped now, and a
    /// block that layers already stamped just stops floating.
    /// </summary>
    private void SettleFloatingPaste()
    {
        if (_floatingPaste is not { } floating) return;
        if (floating.StampedBefore is null) StampFloatingPaste();
        else
        {
            _floatingPaste = null;
            SpriteCanvas.SetFloatingPaste(null);
        }
    }

    /// <summary>Turns a floating block into pixels at its current place, as Commit does.</summary>
    private void StampFloatingPaste()
    {
        if (_floatingPaste is not { StampedBefore: null } floating) return;
        EnsurePaintHistory(); // the stamp becomes a step of its own
        var sprite = floating.Sprite;
        var block = floating.Block;
        if (!ReferenceEquals(sprite, _current) || ActivePaintPixels() is not { } target
            || target.TrueColor != block.TrueColor)
        {
            // The sprite can't take the block anymore; drop it rather than paint it somewhere else.
            _floatingPaste = null;
            SpriteCanvas.SetFloatingPaste(null);
            return;
        }

        int bpp = block.TrueColor ? 4 : 1;
        StampPixels(block.Data, block.Width * bpp, Math.Min(block.Width, sprite.Width),
            Math.Min(block.Height, sprite.Height), target.Data, bpp, sprite.Width, sprite.Height, block.X, block.Y);
        RecomposePaintLayers();
        sprite.PixelsDirty = true;
        _floatingPaste = null;
        SpriteCanvas.SetFloatingPaste(null);
        SpriteCanvas.Show(sprite, ActivePalette(), _showMask);
        MarkPaintPendingDirty();
        PaintStep("stamp paste");
        SyncPaintButtons();
    }

    /// <summary>Re-flattens, points the canvas at the active layer, and redraws after the layers change.</summary>
    private void AfterPaintLayersChanged()
    {
        RecomposePaintLayers();
        SpriteCanvas.PaintTarget = ActivePaintLayerPixels();
        if (_current is { } sprite) SpriteCanvas.Show(sprite, ActivePalette(), _showMask);
        SyncPaintButtons();
        SyncPaintLayerControls();
    }

    /// <summary>Commit and Reset end the session, so the layers go with it.</summary>
    private void ClearPaintLayers()
    {
        _paintBaseLayer = null;
        _paintTopLayer = null;
        _paintTopVisible = true;
        _paintBottomVisible = true;
        _paintOnTop = false;
        SpriteCanvas.PaintTarget = null;
        SyncPaintLayerControls();
    }

    private void SyncPaintLayerControls()
    {
        if (LayersToggle is null) return;
        bool on = PaintModeToggle.IsChecked == true;
        bool indexed = _current?.Indexed is not null;
        bool hasTop = _paintTopLayer is not null;
        LayersToggle.IsEnabled = on && indexed;
        LayerPanel.IsVisible = LayersShown;
        // Layers are indexed-only; Add Layer comes back with true-color layers.
        AddLayerButton.IsEnabled = on && !hasTop && indexed;
        DeleteLayerButton.IsEnabled = MergeLayersButton.IsEnabled = on && hasTop;
        BottomLayerButton.IsEnabled = TopLayerButton.IsEnabled = on && hasTop;
        BottomLayerButton.IsChecked = hasTop && !_paintOnTop; // no top layer: nothing to pick, so nothing shown as picked
        TopLayerButton.IsChecked = hasTop && _paintOnTop;
        BottomLayerVisibleBox.IsEnabled = on && hasTop;
        BottomLayerVisibleBox.IsChecked = _paintBottomVisible;
        TopLayerVisibleBox.IsEnabled = on && hasTop;
        TopLayerVisibleBox.IsChecked = _paintTopVisible;

        // Tooltips say why a control is dimmed, not just what it does.
        ToolTip.SetTip(LayersToggle, !on ? "Turn on Paint Mode first"
            : !indexed ? "Layers are only for indexed sprites"
            : "Shows the layer tools. Turning it off merges the visible layers.");
        ToolTip.SetTip(BottomLayerButton, hasTop ? "The sprite's own pixels" : "Add a top layer first");
        ToolTip.SetTip(TopLayerButton, hasTop
            ? "An overlay above the sprite's own pixels; Commit merges it into the sprite" : "Add a top layer first");
        ToolTip.SetTip(AddLayerButton, !indexed ? "Layers are only for indexed sprites"
            : hasTop ? "There is already a top layer" : "Adds an empty top layer");
        ToolTip.SetTip(DeleteLayerButton, hasTop ? "Discards the top layer's pixels" : "Add a top layer first");
        ToolTip.SetTip(MergeLayersButton, hasTop ? "Flattens the visible layers into the bottom layer" : "Add a top layer first");
        ToolTip.SetTip(BottomLayerVisibleBox, hasTop ? null : "Add a top layer first");
        ToolTip.SetTip(TopLayerVisibleBox, hasTop ? "Hidden layers are left out of the sprite" : "Add a top layer first");
    }
}
