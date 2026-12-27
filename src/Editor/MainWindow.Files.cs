using System.Globalization;
using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Sff;

namespace Editor;

public partial class MainWindow
{
    // ---- file -------------------------------------------------------------

    /// <param name="recordRecent">False when opening as part of a character:
    /// OpenCharacterFile records the .def itself, and recording the .sff too
    /// was a leftover from when the app opened sprites only — recents filled
    /// with an entry that bypasses the .def and reopens the SFF alone.</param>
    public void OpenFile(string path, bool recordRecent = true, SffFile? loaded = null)
    {
        try
        {
            _file = loaded ?? SffFile.Open(path);
            DiscardRecoveryForDiscardedWork();
        }
        catch (Exception e)
        {
            CrashLog.Write("OpenFile", e);
            StatusText.Text = $"Could not open {Path.GetFileName(path)}.";
            ShowPopup("Open File", $"Could not open {Path.GetFileName(path)}: {e.Message}");
            return;
        }

        if (_file is null)
        {
            RestorePendingStandalonePalettes();
            return;
        }
        _path = path;
        ApplyLoadedSff();

        if (recordRecent)
        {
            _settings.AddRecent(path);
            _settings.Save();
            RebuildRecentMenu();
        }

        int failed = _file.Sprites.Count(s => s.DecodeError is not null);
        var summary = $"SFF {_file.Version}: {_file.Sprites.Count} sprites, {_file.Palettes.Count} palettes";
        if (failed > 0) summary += $", {failed} failed to decode";
        StatusText.Text = summary;
        if (ForwardLinkNote(_file.Version, done: false) is { } forward)
        {
            CrashLog.Trace($"[sff] {_file.ForwardLinksOnLoad.Count} link(s) point at a later sprite");
            MarkDirty(); // saving turns the links around, so Save is available before any edit
            ShowPopup("Links to Later Sprites", forward);
        }
        if (ForwardPaletteLinkNote(_file.Version, done: false) is { } forwardPalettes)
        {
            CrashLog.Trace($"[sff] {_file.ForwardPaletteLinksOnLoad.Count} palette link(s) point at a later palette");
            MarkDirty(); // saving turns the links around, so Save is available before any edit
            ShowPopup("Links to Later Palettes", forwardPalettes);
        }
        if (StrayAlphaNote(done: false) is { } strayAlpha)
        {
            CrashLog.Trace($"[sff] {_file.StrayAlphaOnLoad.Count} palette(s) with invalid alpha in an SFF 2.0.0.0 file");
            foreach (var p in _file.StrayAlphaOnLoad) CrashLog.Trace($"[sff]   palette {PaletteKey(_file, p)}");
            MarkDirty(); // the correction isn't on disk yet, so Save is available before any edit
            ShowPopup("Invalid Palette Alpha", strayAlpha);
        }
        if (WrongSizeNote(done: false) is { } wrongSize)
        {
            CrashLog.Trace($"[sff] {_file.WrongSizeOnLoad.Count} sprite(s) with a wrong decompressed size");
            MarkDirty(); // the correction isn't on disk yet, so Save is available before any edit
            ShowPopup("Wrong Decompressed Sizes", wrongSize);
        }
    }

    /// <summary>Health Report line for header text a save replaces, or null when the save keeps it</summary>
    private string? HeaderTextLine(string? read)
    {
        if (read is null || read == SaveTag) return null;
        return $"  Header text: \"{read.ReplaceLineEndings(" ")}\" " + (SaveTag is { } tag ? $"becomes \"{tag}\"" : "is cleared");
    }

    /// <summary>What plain saves write into SFF and SND header space no engine reads, or null when the setting is off</summary>
    private string? SaveTag => _settings.Files.TagSavedFiles ? $"Ikemen Media Editor build {BuildVersion}" : null;

    /// <summary>SFF v2 sprites read with a wrong decompressed size; past tense once saved. Null if none.</summary>
    private string? WrongSizeNote(bool done)
    {
        if (_file is not { } file) return null;
        var live = new HashSet<Sprite>(file.Sprites);
        var wrong = file.WrongSizeOnLoad.Where(live.Contains).ToList();
        if (wrong.Count == 0) return null;
        string n = wrong.Count == 1 ? "1 sprite" : $"{wrong.Count} sprites";
        string keys = string.Join(", ", wrong.Take(5).Select(s => $"{s.Group},{s.Index}")) + (wrong.Count > 5 ? ", …" : "");
        return done
            ? $"Fixed the decompressed size of {n} ({keys})."
            : $"{n} {(wrong.Count == 1 ? "stores" : "store")} the wrong decompressed size ({keys}), "
              + "which can make the game reserve the wrong amount of memory. Saving the file will correct it.";
    }

    /// <summary>SFF 2.0.0.0 palettes read with invalid alpha values; past tense once saved. Null if none.</summary>
    private string? StrayAlphaNote(bool done)
    {
        if (_file is not { } file) return null;
        var stray = file.StrayAlphaOnLoad.Where(file.Palettes.Contains).ToList();
        if (stray.Count == 0) return null;
        string n = stray.Count == 1 ? "1 palette" : $"{stray.Count} palettes";
        string keys = string.Join(", ", stray.Take(5).Select(p => PaletteKey(file, p))) + (stray.Count > 5 ? ", …" : "");
        string what = done
            ? $"Wrote clean alpha values for {n}."
            : $"SFF {file.Version} has no palette alpha, so the values stored in {n} are invalid and were corrected on load.";
        return $"{what}\nPalettes: {keys}";
    }

    /// <summary>What saving does to palette links read pointing at a later palette; past tense once saved.
    /// Null if none, or when saving as SFF v1, which has no palette links.</summary>
    private string? ForwardPaletteLinkNote(SffVersion version, bool done)
    {
        if (_file is not { } file || SffVersions.IsV1(version)) return null;
        var turned = SffWriter.ForwardPaletteLinksTurnedOnSave(file);
        if (turned.Count == 0) return null;
        string keys = string.Join(", ", turned.Take(5).Select(p => PaletteKey(file, p))) + (turned.Count > 5 ? ", …" : "");
        string n = turned.Count == 1 ? "1 linked palette" : $"{turned.Count} linked palettes";
        return done
            ? $"{n} pointing at a later palette now {(turned.Count == 1 ? "stores" : "store")} the colors, and the rest of each linked set links back ({keys})."
            : $"{n} {(turned.Count == 1 ? "points" : "point")} at a later palette ({keys}), which Ikemen GO loads with the wrong colors. "
              + "Saving moves the colors to the earlier palette and links the rest back to it.";
    }

    /// <summary>Loaded links to a later sprite that saving as <paramref name="version"/> turns around, and the
    /// SFF v1 sprites in those linked sets that would then show their target's palette instead of their own.</summary>
    private (List<Sprite> Turned, List<Sprite> LosePalette) ForwardLinkChanges(SffVersion version)
    {
        if (_file is null) return ([], []);
        var turned = SffWriter.ForwardLinksTurnedOnSave(_file);
        if (turned.Count == 0 || !SffVersions.IsV1(version)) return (turned, []);
        var owners = turned.Select(SffWriter.PixelOwner).ToHashSet();
        var lose = SffWriter.V1LinksLosingPalette(_file.Sprites)
            .Where(x => owners.Contains(SffWriter.PixelOwner(x))).ToList();
        return (turned, lose);
    }

    /// <summary>What saving does to links read pointing at a later sprite; past tense once saved. Null if none.</summary>
    private string? ForwardLinkNote(SffVersion version, bool done)
    {
        var (turned, lose) = ForwardLinkChanges(version);
        if (turned.Count == 0) return null;
        static string Keys(List<Sprite> list) =>
            string.Join(", ", list.Take(5).Select(x => $"{x.Group},{x.Index}")) + (list.Count > 5 ? ", …" : "");
        string n = turned.Count == 1 ? "1 linked sprite" : $"{turned.Count} linked sprites";
        var text = done
            ? $"{n} pointing at a later sprite now {(turned.Count == 1 ? "stores" : "store")} the pixels, and the rest of each linked set links back ({Keys(turned)})."
            : $"{n} {(turned.Count == 1 ? "points" : "point")} at a later sprite ({Keys(turned)}), which Ikemen GO loads as blank. "
              + "Saving moves the pixels to the earlier sprite and links the rest back to it.";
        if (lose.Count > 0)
            text += Environment.NewLine + Environment.NewLine
                + $"{(lose.Count == 1 ? "1 sprite" : $"{lose.Count} sprites")} {(done ? (lose.Count == 1 ? "now shows" : "now show") : "will show")} "
                + $"the linked sprite's palette instead of {(lose.Count == 1 ? "its" : "their")} own: an SFF v1 link can only use "
                + $"that one or the previous sprite's ({Keys(lose)}).";
        return text;
    }

    /// <summary>Asks before a save turns loaded forward links around; false = canceled.</summary>
    private async Task<bool> ConfirmForwardLinks(SffVersion version)
    {
        var notes = new[] { ForwardLinkNote(version, done: false), ForwardPaletteLinkNote(version, done: false) }
            .OfType<string>().ToList();
        return notes.Count == 0
            || await Dialogs.Confirm(this, "Saving Will Change the File",
                string.Join(Environment.NewLine + Environment.NewLine, notes), "Save");
    }

    /// <summary>After a save: traces what happened to loaded forward links and clears them, and drops the
    /// SFF v1 palette type byte the save rewrote. A status suffix, or "".</summary>
    private string ForwardLinksSaved(string? note, string? paletteNote)
    {
        if (_file is null) return "";
        string suffix = "";
        if (note is not null)
        {
            CrashLog.Trace($"[sff] {note}");
            int n = SffWriter.ForwardLinksTurnedOnSave(_file).Count;
            if (n > 0) suffix += $" {n} link{(n == 1 ? "" : "s")} to later sprites turned around.";
            _file.ForwardLinksOnLoad = [];
        }
        if (paletteNote is not null)
        {
            CrashLog.Trace($"[sff] {paletteNote}");
            int n = SffWriter.ForwardPaletteLinksTurnedOnSave(_file).Count;
            if (n > 0) suffix += $" {n} link{(n == 1 ? "" : "s")} to later palettes turned around.";
        }
        _file.ForwardPaletteLinksOnLoad = []; // a v1 save drops palette links, so nothing is left to warn about
        if (StrayAlphaNote(done: true) is { } strayAlpha)
        {
            CrashLog.Trace($"[sff] {strayAlpha}");
            int n = _file.StrayAlphaOnLoad.Count(_file.Palettes.Contains);
            suffix += $" Invalid alpha written clean in {n} palette{(n == 1 ? "" : "s")}.";
        }
        _file.StrayAlphaOnLoad = []; // every save writes the colors as loaded
        if (WrongSizeNote(done: true) is { } wrongSize)
        {
            CrashLog.Trace($"[sff] {wrongSize}");
            int n = _file.WrongSizeOnLoad.Count(new HashSet<Sprite>(_file.Sprites).Contains);
            suffix += $" Decompressed size fixed in {n} sprite{(n == 1 ? "" : "s")}.";
        }
        _file.WrongSizeOnLoad = []; // the save wrote the corrected sizes
        _file.HeaderTextOnLoad = SaveTag; // what the header holds now
        _file.V1PaletteType = 0; // written as Individual
        return suffix;
    }

    /// <summary>Opens the file passed on the command line (Windows "Open with"), routed by
    /// extension the same way the matching menu command opens it.</summary>
    internal async Task OpenLaunchFile(string path)
    {
        try
        {
            CrashLog.Trace($"[launch] opening {path}");
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".imesession": await LoadSessionFile(path); break;
                case ".snd": await OpenSndFromPath(path); break;
                case ".air": await OpenAirPath(path); break;
                case ".def": await OpenDefWithTabPrompt(path); break;
                case ".act" or ".pal" or ".rgba": await ImportPaletteFiles([(Path.GetFileName(path), path)]); break;
                default: OpenFile(path); break;
            }
        }
        catch (Exception ex)
        {
            await Failed("OpenLaunchFile", ex);
        }
    }

    /// <summary>Reads an SFF on a background thread under the busy lock. Null when it can't be read; OpenFile then reports the error.</summary>
    private async Task<SffFile?> ReadSffInBackgroundAsync(string path)
    {
        try
        {
            return await RunFileWorkAsync($"Opening {Path.GetFileName(path)}…", () => SffFile.Open(path));
        }
        catch (Exception e)
        {
            CrashLog.Write("OpenFile", e);
            return null;
        }
    }

    /// <summary>Loads an SFF on a background thread under the busy lock, then opens it.</summary>
    private async Task OpenFileInBackground(string path)
    {
        SffFile loaded;
        try
        {
            loaded = await RunFileWorkAsync($"Opening {Path.GetFileName(path)}…", () => SffFile.Open(path));
        }
        catch (Exception e)
        {
            CrashLog.Write("OpenFile", e);
            StatusText.Text = $"Could not open {Path.GetFileName(path)}.";
            ShowPopup("Open File", $"Could not open {Path.GetFileName(path)}: {e.Message}");
            return;
        }
        OpenFile(path, loaded: loaded);
    }

    /// <summary>Starts a blank .sff (no sprites or palettes) in place of whatever's
    /// open — the "start from scratch" counterpart to Open. Asks which version first,
    /// since a brand new file has nothing on disk to infer one from.</summary>
    private async void OnNewSff(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!await ConfirmDiscard()) return;
            if (await Dialogs.PromptSffVersion(this) is not { } version) return;

            DiscardRecoveryForDiscardedWork();
            _file = new SffFile { Version = version };
            _path = null;
            ApplyLoadedSff();
            StatusText.Text = $"New sprite file (SFF {version}). Add sprites, then Save.";
            SwitchToTab(0);
        }
        catch (Exception ex)
        {
            await Failed("OnNewSff", ex);
        }
    }

    /// <summary>
    /// Resets editor state for whatever now sits in _file — a freshly opened .sff or
    /// a brand new blank one: clears selection/undo/filter, rebuilds the palette and
    /// sprite lists, and refreshes the title and per-tab status. Shared by OpenFile
    /// and New.
    /// </summary>
    private void ApplyLoadedSff()
    {
        TransferStandalonePalettesToSff();
        CrashLog.Trace($"[file] sff now: {_path ?? "(new, unsaved)"} — {_file?.Sprites.Count ?? 0} sprites, {_file?.Palettes.Count ?? 0} palettes");
        if (_file?.HeaderTextOnLoad is { } headerText) CrashLog.Trace($"[sff] header text: {headerText.ReplaceLineEndings(" ")}");
        // A "share pixels with..." pick left running from a previous file
        // would otherwise complete against this new file's sprites once the
        // list below selects row 0 — the sprite it was started for no longer
        // belongs to anything. That was the likely cause of the editor going
        // unresponsive after opening a second character. Palette link picks
        // need the same guard against a row in the new file.
        CancelPick(restoreSelection: false);
        CancelPaletteLinkPick(restoreSelection: false);

        _dirty = false;
        _savedPalettes = _file is null ? null : SffPaletteSnapshot.Take(_file);
        _paletteOverride = -1;
        _paletteFollowedSprite = null;
        _undo.Clear(() =>
        {
            if (_file is not null) _dirty = false;
            MarkCleanKindsSaved();
        });
        // Suppressed: an unguarded FilterBox.Text reset used to trigger a
        // full ApplyFilter/RebuildSpriteTable pass on its own, then the
        // explicit ApplyFilter() below repeated the identical 1591-row
        // rebuild a second time — doubling an already expensive rebuild.
        _suppressEvents = true;
        FilterBox.Text = "";
        _suppressEvents = false;

        RebuildPaletteList();
        SyncPreviewPaletteBox();

        ApplyFilter();
        SpriteCanvas.ResetView();
        UpdateTitle();
        FocusTabList();
    }

    /// <summary>The open Media Health Report (it isn't modal); reopening replaces it with a fresh one.</summary>
    private Window? _healthReport;

    /// <summary>Quick, non-mutating checks for the most common cross-file media problems. One info block per
    /// loaded file, then one section per problem found; its lines jump to the sprite, palette, action/frame or sound.</summary>
    private async void OnShowHealthReport(object? sender, RoutedEventArgs e)
    {
        try
        {
            var lines = new List<(string Text, Action? Jump)>();
            var details = new List<(string Text, Action? Jump)>();
            // Types a jump as Action? so tuples match Section; a cast alone still infers Action.
            static Action? Jump(Action jump) => jump;
            void Section(string heading, IEnumerable<(string Text, Action? Jump)> items)
            {
                var list = items.ToList();
                if (list.Count == 0) return;
                details.Add(("", null));
                details.Add(($"{heading} ({list.Count}):", null));
                details.AddRange(list);
            }

            if (_file is { } file)
            {
                var bad = file.Sprites.Where(s => s.DecodeError is not null).ToList();
                var duplicateSprites = file.Sprites.GroupBy(s => (s.Group, s.Index)).SelectMany(g => g.Skip(1)).ToList();
                // Only the SFF's own palettes: a character's .act files (external) share keys with them by design.
                var duplicatePaletteKeys = file.Palettes.Where(p => p.Source == PaletteSource.Embedded)
                    .GroupBy(p => (p.Group, p.Index)).SelectMany(g => g.Skip(1)).ToList();
                var embeddedPalettes = file.Palettes.Where(p => p.Source == PaletteSource.Embedded).ToList();
                var (duplicatePaletteSets, storedAgainPalettes) = DuplicatePaletteReport(file, embeddedPalettes);
                var duplicatePaletteColors = duplicatePaletteSets
                    .SelectMany(set => set.Skip(1).Select(p => (Palette: p, Original: set[0]))).ToList();
                // Group 1 is where a character keeps its selectable palettes.
                // The game allocates the one the player picked at 1,1, so an
                // SFF sprite need never reference these — an unreferenced one
                // is still used in-game and isn't dead weight.
                // SFF v1 stores palettes in its sprites, so none can be unused
                var unused = embeddedPalettes
                    .Where(p => !SffVersions.IsV1(file.Version) && !p.IsCharacterPalette && !file.Sprites.Any(s => ReferenceEquals(s.Palette, p))).ToList();
                var forward = SffWriter.ForwardLinksTurnedOnSave(file);
                var forwardPalettes = SffWriter.ForwardPaletteLinksTurnedOnSave(file);
                // Read with invalid alpha and already corrected at load, plus any alpha a save would still drop
                var losingAlpha = file.StrayAlphaOnLoad.Where(file.Palettes.Contains)
                    .Concat(SffWriter.PalettesLosingAlphaOnSave(file, file.Version)).Distinct().ToList();
                lines.Add(("SFF", null));
                lines.Add(($"  Version: {file.Version}", null));
                string? sffFileSize = FileSizeLine(_path, _dirty);
                if (sffFileSize is not null) lines.Add((sffFileSize, null));
                lines.Add(($"  Sprites: {file.Sprites.Count}", null));
                lines.Add(($"  Palettes: {embeddedPalettes.Count}", null));
                Section("Decode failures", bad.Select(s => ($"  Sprite {s.Group},{s.Index}: {s.DecodeError}", Jump(() => JumpToSprite(s)))));
                Section("Duplicate sprite keys (the later ones)", duplicateSprites.Select(s => ($"  Sprite {s.Group},{s.Index}", Jump(() => JumpToSprite(s)))));
                Section("Duplicate SFF palette keys (the later ones)", duplicatePaletteKeys.Select(p => ($"  Palette {PaletteKey(file, p)}", Jump(() => JumpToPalette(p)))));
                Section("Duplicate embedded palettes (the later ones)", duplicatePaletteColors.Select(x =>
                    ($"  Palette {PaletteKey(file, x.Palette)} matches {PaletteKey(file, x.Original)}", Jump(() => JumpToPalette(x.Palette)))));
                Section("Equal palettes SFF v1 stores again (not next to the first)", storedAgainPalettes.Select(x =>
                    ($"  Palette {PaletteKey(file, x.Palette)} matches {PaletteKey(file, x.Original)}", Jump(() => JumpToPalette(x.Palette)))));
                Section("Unused embedded palettes (group 1 not counted)", unused.Select(p => ($"  Palette {PaletteKey(file, p)}", Jump(() => JumpToPalette(p)))));
                Section("Links to a later sprite (Ikemen GO loads them as blank)", forward.Select(s =>
                    ($"  Sprite {s.Group},{s.Index} links to {s.SharesWith!.Group},{s.SharesWith.Index}", Jump(() => JumpToSprite(s)))));
                Section("Links to a later palette (Ikemen GO loads them with the wrong colors)", forwardPalettes.Select(p =>
                    ($"  Palette {PaletteKey(file, p)} links to {PaletteKey(file, p.LinksTo!)}", Jump(() => JumpToPalette(p)))));
                Section("Invalid alpha in SFF 2.0.0.0 palettes (written clean on save)", losingAlpha.Select(p =>
                    ($"  Palette {PaletteKey(file, p)}", Jump(() => JumpToPalette(p)))));
                var liveSprites = new HashSet<Sprite>(file.Sprites);
                Section("Wrong decompressed size (corrected on save)", file.WrongSizeOnLoad.Where(liveSprites.Contains).Select(s =>
                    ($"  Sprite {s.Group},{s.Index}", Jump(() => JumpToSprite(s)))));
                // No engine reads these; a plain v1 save writes SprMaker's Individual mode.
                var unreadWritten = new List<(string Text, Action? Jump)>();
                if (SffVersions.IsV1(file.Version))
                {
                    if (file.V1PaletteType != 0)
                        unreadWritten.Add(($"  Palette type byte: {(file.V1PaletteType == 1 ? "Shared (1)" : file.V1PaletteType.ToString())} becomes Individual (0)", null));
                }
                if (HeaderTextLine(file.HeaderTextOnLoad) is { } sffHeaderText) unreadWritten.Add((sffHeaderText, null));
                Section("Written differently on save (no engine reads these)", unreadWritten);
                // An indexed sprite whose palette changed depth is written at the palette's depth, so the node matches its colors
                // Causes: Convert Depth this session, or a file saved by an older build of this editor
                if (!SffVersions.IsV1(file.Version))
                    Section("Written differently on save", SffWriter.DepthFixesOnSave(file).Select(x =>
                        ($"  Sprite {x.Sprite.Group},{x.Sprite.Index}: {x.From}-bit depth becomes {x.To}-bit to match its palette", Jump(() => JumpToSprite(x.Sprite)))));
            }
            if (_air is { } air)
            {
                if (lines.Count > 0) lines.Add(("", null));
                List<(Air.AnimationAction Action, int Frame, Air.AnimationElement Element)> missing = _file is null ? []
                    : air.Actions.SelectMany(a => a.Elements.Select((e, i) => (Action: a, Frame: i, Element: e)))
                        .Where(x => !x.Element.NoSprite && _file.Find(x.Element.Group, x.Element.Index) is null).ToList();
                var encodingName = air.TextEncoding switch
                {
                    Air.AirEncoding.Utf8Bom => "UTF-8 with BOM",
                    Air.AirEncoding.Legacy => air.LegacyEncodingName is { } legacy ? $"{legacy} (guessed)" : "not UTF-8",
                    _ => "UTF-8",
                };
                lines.Add(("AIR", null));
                if (!_airEmbeddedInDef)
                {
                    var airSize = FileSizeLine(_airPath, _airDirty);
                    if (airSize is not null) lines.Add((airSize, null));
                }
                lines.Add(($"  Actions: {air.Actions.Count}", null));
                lines.Add(($"  Frames: {air.Actions.Sum(a => a.Elements.Count)}", null));
                lines.Add(("  Encoding: " + encodingName, null));
                if (!_airEmbeddedInDef)
                    lines.Add(("  Line endings: " + (air.CrLineEndings ? "CRLF" : "LF"), null));
                var lint = air.Actions.Where(a => a.ChangesOnSave).ToList();
                var both = air.Actions.SelectMany(a => a.FramesWithDefaultAndOwnClsn().Select(i => (Action: a, Frame: i))).ToList();

                Section("Missing sprite references (action, frame: sprite)", missing.Select(x =>
                    ($"  Action {x.Action.Number}, frame {x.Frame + 1}: {x.Element.Group},{x.Element.Index}", Jump(() => JumpToFrame(x.Action, x.Element)))));
                Section("Frames with both a Clsn default and their own Clsn (invalid; action, frame)", both.Select(x =>
                    ($"  Action {x.Action.Number}, frame {x.Frame + 1}", Jump(() => JumpToFrame(x.Action, x.Action.Elements[x.Frame])))));
                // Embedded actions keep the .def's encoding and line endings, so only a standalone .air converts.
                var written = new List<(string Text, Action? Jump)>();
                if (!_airEmbeddedInDef)
                {
                    if (air.TextEncoding == Air.AirEncoding.Legacy)
                        written.Add(($"  Encoding: {encodingName} becomes UTF-8 on save", null));
                    if (air.CrLineEndings) written.Add(("  Line endings: CRLF become LF on save", null));
                }
                written.AddRange(lint.Select(a => ($"  Action {a.Number}: " + string.Join(", ", new[]
                {
                    a.MisnumberedClsnLines > 0 ? $"{a.MisnumberedClsnLines} Clsn lines misnumbered" : null,
                    a.MismatchedClsnCounts > 0 ? $"{a.MismatchedClsnCounts} Clsn counts off" : null,
                    a.MovedComments > 0 ? $"{a.MovedComments} end-of-line comments moved" : null,
                    a.ReorderedComments > 0 ? $"{a.ReorderedComments} comment lines moved" : null,
                    a.DroppedLines > 0 ? $"{a.DroppedLines} unused lines dropped" : null,
                    a.SwappedBoxCorners > 0 ? $"{a.SwappedBoxCorners} Clsn boxes reordered" : null,
                    a.WrongTypeClsnLines > 0 ? $"{a.WrongTypeClsnLines} Clsn lines retyped" : null,
                    a.NumberCapped ? "number too large, written as the nearest that fits" : null,
                }.Where(p => p is not null)), Jump(() => JumpToAction(a)))));
                Section("Written differently on save", written);
            }
            if (_snd is { } snd)
            {
                if (lines.Count > 0) lines.Add(("", null));
                var unreadable = snd.Sounds.Where(s => s.Problem is not null).ToList();
                var duplicates = snd.Duplicates().ToList();
                lines.Add(("SND", null));
                var sndSize = FileSizeLine(_sndPath, _sndDirty);
                if (sndSize is not null) lines.Add((sndSize, null));
                lines.Add(($"  Sounds: {snd.Sounds.Count}", null));
                lines.Add(("  Total length: " + FormatSoundLength(TimeSpan.FromTicks(snd.Sounds.Sum(s => s.Duration.Ticks))), null));
                var readable = snd.Sounds.Where(s => s.Problem is null).ToList();
                var soundFormatGroups = readable
                    .GroupBy(s => (s.SampleRate, s.BitsPerSample, s.Channels, s.FormatTag))
                    .OrderByDescending(g => g.Count())
                    .ToList();
                var soundFormatLines = soundFormatGroups.Select(g =>
                {
                    string channelsStr = g.Key.Channels switch
                    {
                        1 => "mono",
                        2 => "stereo",
                        _ => $"{g.Key.Channels} channels"
                    };
                    string fmtNote = g.Key.FormatTag != 1 ? $" format 0x{g.Key.FormatTag:X2}" : "";
                    return $"{g.Count()} × {g.Key.SampleRate} Hz {g.Key.BitsPerSample}-bit {channelsStr}{fmtNote}";
                });
                if (soundFormatGroups.Count > 0 || unreadable.Count > 0) lines.Add(("  Sound formats:", null));
                foreach (var line in soundFormatLines)
                    lines.Add(("    " + line, null));
                if (unreadable.Count > 0)
                    lines.Add(($"    {unreadable.Count} unreadable", null));
                Section("Unreadable headers", unreadable.Select(s => ($"  Sound {s.Group},{s.Index}: {s.Problem}", Jump(() => JumpToSound(s)))));
                Section("Duplicate sound keys (the later ones)", duplicates.Select(s => ($"  Sound {s.Group},{s.Index}", Jump(() => JumpToSound(s)))));
                var sndUnreadWritten = new List<(string Text, Action? Jump)>();
                if (HeaderTextLine(snd.HeaderTextOnLoad) is { } sndHeaderText) sndUnreadWritten.Add((sndHeaderText, null));
                Section("Written differently on save (no engine reads these)", sndUnreadWritten);
            }
            if (lines.Count == 0)
                lines.Add(("No media is loaded.", null));
            else if (details.Count == 0)
            {
                lines.Add(("", null));
                lines.Add(("No problems found.", null));
            }

            _healthReport?.Close();
            _healthReport = Dialogs.ShowReport(this, "Media Health Report", [.. lines, .. details]);
            _healthReport.Closed += (s, _) => { if (ReferenceEquals(s, _healthReport)) _healthReport = null; };
        }
        catch (Exception ex)
        {
            await Failed("OnShowHealthReport", ex);
        }
    }

    /// <summary>File size line for the info block; null when path is null or unreadable.</summary>
    private static string? FileSizeLine(string? path, bool dirty)
    {
        if (path is null) return null;
        try
        {
            var size = FormatSize(new FileInfo(path).Length);
            if (dirty) size += " (last saved)";
            return "  File size: " + size;
        }
        catch (Exception ex)
        {
            CrashLog.Write("OnShowHealthReport file size", ex);
            return null;
        }
    }

    /// <summary>Formats a file size in B/KB/MB with one decimal place.</summary>
    private static string FormatSize(long bytes)
    {
        if (bytes < 1024)
            return $"{bytes} B";
        else if (bytes < 1024 * 1024)
            return $"{bytes / 1024.0:F1} KB";
        else
            return $"{bytes / (1024.0 * 1024):F1} MB";
    }

    /// <summary>Total SND length as m:ss.hh, or h:mm:ss.hh once it reaches an hour.</summary>
    private static string FormatSoundLength(TimeSpan total) => total.TotalHours >= 1
        ? $"{(int)total.TotalHours}:{total.Minutes:00}:{total.Seconds:00}.{total.Milliseconds / 10:00}"
        : $"{(int)total.TotalMinutes}:{total.Seconds:00}.{total.Milliseconds / 10:00}";

    // ---- Health report jumps: each checks the item is still there (the report is a snapshot) ----

    private void JumpToSprite(Sprite sprite)
    {
        if (HasPendingColorAdjust()) { AfterSettlingColors(nameof(JumpToSprite), () => JumpToSprite(sprite)); return; }
        if (_file is null || _file.PositionOf(sprite) is not (var pos and >= 0)) { ShowPopup("Go to Sprite", "That sprite is no longer in the file."); return; }
        Tabs.SelectedIndex = 0;
        SelectSprite(pos);
    }

    private void JumpToPalette(Palette palette) => _ = JumpToPaletteAsync(palette);

    /// <summary>JumpToPalette for callers that act on the palette once the preview has moved.</summary>
    private async Task JumpToPaletteAsync(Palette palette)
    {
        try
        {
            if (_file is null || !_file.Palettes.Contains(palette)) { ShowPopup("Go to Palette", "That palette is no longer in the file."); return; }
            if (!await SettleColorsBeforeLeaving(palette)) return;
            Tabs.SelectedIndex = 1;
            SelectPalette(palette);
            // SelectPalette selects the row quietly, so the preview has to be moved from here
            if (FollowsPalette && Tabs.SelectedIndex == 1) await FollowPalette(palette);
        }
        catch (Exception ex)
        {
            await Failed("JumpToPaletteAsync", ex);
        }
    }

    private void JumpToAction(Air.AnimationAction action)
    {
        if (HasPendingColorAdjust()) { AfterSettlingColors(nameof(JumpToAction), () => JumpToAction(action)); return; }
        if (_air is null || !_air.Actions.Contains(action)) { ShowPopup("Go to Action", "That action is no longer in the file."); return; }
        Tabs.SelectedIndex = 2;
        SelectAction(action);
    }

    /// <summary>By element, not index, so it still lands on the right frame after frames were added or moved.</summary>
    private void JumpToFrame(Air.AnimationAction action, Air.AnimationElement element)
    {
        if (HasPendingColorAdjust()) { AfterSettlingColors(nameof(JumpToFrame), () => JumpToFrame(action, element)); return; }
        JumpToAction(action);
        if (_action != action) return;
        int frame = action.Elements.IndexOf(element);
        if (frame < 0) { ShowPopup("Go to Frame", "That frame is no longer in the action."); return; }
        FrameList.SelectedIndex = frame;
    }

    private void JumpToSound(Snd.SoundEntry sound)
    {
        if (HasPendingColorAdjust()) { AfterSettlingColors(nameof(JumpToSound), () => JumpToSound(sound)); return; }
        if (_snd is null || _snd.Sounds.IndexOf(sound) is not (var index and >= 0)) { ShowPopup("Go to Sound", "That sound is no longer in the file."); return; }
        Tabs.SelectedIndex = 3;
        int row = _visibleSounds.IndexOf(index);
        if (row < 0 && SoundFilterBox.Text is { Length: > 0 })
        {
            SoundFilterBox.Text = ""; // it's hidden by the filter, same as the sprite list's jumps
            ApplySoundFilter();
            row = _visibleSounds.IndexOf(index);
        }
        if (row < 0) return;
        SoundList.SelectedIndex = row;
        ScrollListRowIntoView(SoundList, () => SoundRowOf(sound));
    }

    private async void OnOpen(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!await ConfirmDiscard(resolveStandalone: false)) return;

            var files = await PickOpen(new FilePickerOpenOptions
            {
                Title = "Open SFF",
                AllowMultiple = false,
                FileTypeFilter = [SffType],
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } p) return;
            if (!await ConfirmStandalonePalettesForSff()) return;
            await OpenFileInBackground(p);
            if (_file is not null) SwitchToTab(0);
        }
        catch (Exception ex)
        {
            await Failed("OnOpen", ex);
        }
    }

    /// <summary>
    /// Opens a character, stage, common FX, screenpack, lifebar or storyboard .def with
    /// every file it points at; the kind is detected (see DetectDefKind). Embedded animation
    /// edits use the Animations tab's definition-source workflow.
    /// </summary>
    private async void OnOpenDef(object? sender, RoutedEventArgs e)
    {
        try
        {
            var files = await PickOpen(new FilePickerOpenOptions
            {
                Title = "Open .def",
                AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Definitions") { Patterns = ["*.def"] }],
            });
            if (files.Count == 0 || files[0].TryGetLocalPath() is not { } path) return;
            await OpenDefWithTabPrompt(path);
        }
        catch (Exception ex)
        {
            await Failed("OnOpenDef", ex);
        }
    }

    /// <summary>
    /// Loads every file a character's .def points at. Reached through OpenDefAs,
    /// never the sprite-only OpenFile (which can't parse a .def).
    /// </summary>
    private async Task OpenCharacterFile(string path)
    {
        Def.DefFile def;
        try
        {
            def = Def.DefFile.Open(path);
        }
        catch (Exception ex)
        {
            CrashLog.Write("OpenCharacterFile", ex);
            await Dialogs.ShowError(this, "Open .def", ex.Message);
            return;
        }

        if (def.SpritePath is { } candidateSff && File.Exists(candidateSff))
        {
            if (!await ConfirmStandalonePalettesForSff()) return;
        }
        else if (_file is null && !await ResolveStandalonePalettesBeforeOpen()) return;
        ResetAllState();
        var loaded = new List<string>();
        var failed = new List<string>();

        if (def.SpritePath is { } sff && File.Exists(sff))
        {
            OpenFile(sff, recordRecent: false, loaded: await ReadSffInBackgroundAsync(sff));
            if (_file is not null) loaded.Add(Path.GetFileName(sff));
        }
        if (def.AnimationPath is { } air && File.Exists(air) && LoadAir(air)) loaded.Add(Path.GetFileName(air));
        if (def.SoundPath is { } snd && File.Exists(snd) && LoadSnd(snd, await ReadSndInBackgroundAsync(snd))) loaded.Add(Path.GetFileName(snd));

        // Character .act palettes are external resources, separate from the
        // palettes stored in the SFF. Keep both in the list; the sprite only
        // receives an embedded copy when the user assigns an external palette.
        int palettes = 0;
        foreach (var (number, palPath) in def.Palettes)
        {
            if (!File.Exists(palPath)) continue;
            try
            {
                var pal = ActFile.Open(palPath);
                pal.Index = number;
                RememberPaletteDisk(pal, engineAct: true);
                _file?.Palettes.Add(pal);
                palettes++;
            }
            catch (Exception ex)
            {
                CrashLog.Write("OpenCharacterFile", ex);
                failed.Add(Path.GetFileName(palPath));
            }
        }
        if (palettes > 0)
        {
            RebuildPaletteList();
            RefreshSprite();
        }
        failed.AddRange(def.MissingFiles().Select(Path.GetFileName)!);

        var who = def.DisplayName ?? def.Name ?? Path.GetFileNameWithoutExtension(path);
        _characterName = who;
        _doc.DefPath = path;
        _doc.DefName = string.IsNullOrWhiteSpace(def.Name) ? null : def.Name.Trim();
        UpdateTitle();
        StatusText.Text = $"{who}: loaded {string.Join(", ", loaded)}"
            + (palettes > 0 ? $", {palettes} .act palettes" : "")
            + (failed.Count > 0 ? $". Missing: {string.Join(", ", failed.Distinct())}" : "")
            + CaseMatchNote(def);
        _settings.AddRecent(path);
        _settings.Save();
        RebuildRecentMenu();
        RestorePendingStandalonePalettes();
        // A .def opens several formats at once, so there's no single relevant tab: stay put.
    }

    private enum DefKind { Character, Stage, CommonFx, Other }

    /// <summary>
    /// Tells a .def's kind by its sprite line: [Files] sprite= (character), [BGdef] spr= (stage),
    /// [Files] sff=/air= (common FX package), else [Files] spr=/sff= or [SceneDef] spr=
    /// (screenpack/lifebar/storyboard, see OpenOtherDefFile). Null, after a popup, when it
    /// can't be read or matches none.
    /// </summary>
    private async Task<DefKind?> DetectDefKind(string path)
    {
        Def.DefFile def;
        try
        {
            def = Def.DefFile.Open(path);
        }
        catch (Exception ex)
        {
            CrashLog.Write("DetectDefKind", ex);
            await Dialogs.ShowError(this, "Open .def", ex.Message);
            return null;
        }
        if (def.SpritePath is not null) return DefKind.Character;
        if (def.StageSpritePath is not null) return DefKind.Stage;
        if (def.CommonFxSpritePath is not null) return DefKind.CommonFx;
        if (def.ScreenpackSpritePath is not null || def.LifebarSpritePath is not null || def.StoryboardSpritePath is not null)
            return DefKind.Other;

        CrashLog.Error("DetectDefKind", $"no character, stage, common FX, screenpack, lifebar or storyboard sprite line: {path}");
        await Dialogs.ShowError(this, "Open .def",
            $"{Path.GetFileName(path)} is not a character, stage, common FX, screenpack, lifebar or storyboard .def: "
            + "it has none of their file lines ([Files] sprite=/air=/spr=/sff=, [BGdef] spr=, [SceneDef] spr=).");
        return null;
    }

    private Task OpenDefAs(string path, DefKind kind) => kind switch
    {
        DefKind.Stage => OpenStageFile(path),
        DefKind.Other or DefKind.CommonFx => OpenOtherDefFile(path),
        _ => OpenCharacterFile(path),
    };

    /// <summary>Detects and opens a .def into the current tab with no tab prompt (Load Session).</summary>
    private async Task OpenDefFile(string path)
    {
        if (await DetectDefKind(path) is { } kind) await OpenDefAs(path, kind);
    }

    /// <summary>Open .def, Open Recent and "Open with": detects the kind first, so an unreadable or
    /// unknown .def leaves the tab untouched, then asks New Tab / Current Tab as usual.</summary>
    private async Task OpenDefWithTabPrompt(string path)
    {
        if (await DetectDefKind(path) is not { } kind) return;
        if (!await PrepareTabForProject(path)) return;
        await RunProjectOpen(() => OpenDefAs(path, kind));
    }

    /// <summary>Logs a .def's references found only by ignoring letter case; returns the status-bar note (empty if none).</summary>
    private static string CaseMatchNote(Def.DefFile def)
    {
        foreach (var (written, found) in def.CaseMatches)
            CrashLog.Trace($"[def] {written} not found; using {found} (letter case differs)");
        foreach (var p in def.CaseAmbiguous)
            CrashLog.Error("Def", $"{p} not found, and several files match it ignoring letter case; treated as missing");
        int n = def.CaseMatches.Count;
        return n == 0 ? "" : $". {n} path{(n == 1 ? "" : "s")} matched by ignoring letter case";
    }

    /// <summary>
    /// Loads a stage: its SFF (from [BGdef]'s spr key — a different section
    /// than a character's [Files], see DefFile.StageSpritePath) with whatever
    /// palettes it carries itself, since stages don't use external .act files
    /// the way characters do. If the .def embeds one or more [Begin Action]
    /// blocks for animated background elements — MUGEN/Ikemen stages define
    /// those directly in the .def, not a separate .air — those load too;
    /// AirParser only reacts to lines it recognizes, so handing it the whole
    /// .def text finds them and safely ignores every [BGdef]/[BG ...] config
    /// line around them. No sound: stages don't have one, and starting from
    /// ResetAllState() means a previous character's sounds don't linger
    /// either.
    /// </summary>
    private async Task OpenStageFile(string path)
    {
        byte[] bytes;
        string text;
        Air.AirEncoding encoding;
        string? legacyName;
        Def.DefFile def;
        try
        {
            bytes = await File.ReadAllBytesAsync(path);
            (text, encoding, legacyName) = Air.AirFile.Decode(bytes);
            def = Def.DefFile.Parse(text, Path.GetDirectoryName(Path.GetFullPath(path)) ?? "");
        }
        catch (Exception ex)
        {
            CrashLog.Write("OpenStageFile", ex);
            await Dialogs.ShowError(this, "Open .def", ex.Message);
            return;
        }

        if (def.StageSpritePath is null)
        {
            await Dialogs.ShowError(this, "Open .def",
                "No [BGdef] spr= line found — this does not look like a stage .def.");
            return;
        }

        if (File.Exists(def.StageSpritePath))
        {
            if (!await ConfirmStandalonePalettesForSff()) return;
        }
        else if (_file is null && !await ResolveStandalonePalettesBeforeOpen()) return;
        ResetAllState();

        var loaded = new List<string>();
        var failed = new List<string>();

        if (File.Exists(def.StageSpritePath))
        {
            OpenFile(def.StageSpritePath, recordRecent: false, loaded: await ReadSffInBackgroundAsync(def.StageSpritePath));
            if (_file is not null) loaded.Add(Path.GetFileName(def.StageSpritePath));
        }
        else failed.Add(Path.GetFileName(def.StageSpritePath));

        var air = Air.AirParser.Parse(text);
        if (air.Actions.Count > 0)
        {
            air.TextEncoding = encoding;
            air.LegacyEncodingName = legacyName;
            LoadAirFromEmbeddedText(air, path, bytes, showSuggestedNames: false);
            loaded.Add($"{air.Actions.Count} background action{(air.Actions.Count == 1 ? "" : "s")}");
        }

        var who = def.DisplayName ?? def.Name ?? Path.GetFileNameWithoutExtension(path);
        _characterName = who;
        _doc.DefPath = path;
        _doc.DefName = string.IsNullOrWhiteSpace(def.Name) ? null : def.Name.Trim();
        UpdateTitle();
        StatusText.Text = $"{who}: loaded {string.Join(", ", loaded)}"
            + (failed.Count > 0 ? $". Missing: {string.Join(", ", failed.Distinct())}" : "")
            + CaseMatchNote(def);
        _settings.AddRecent(path);
        _settings.Save();
        RebuildRecentMenu();
        RestorePendingStandalonePalettes();
        // A .def opens several formats at once, so there's no single relevant tab: stay put.
    }

    /// <summary>
    /// Loads whichever of common FX/screenpack/lifebar/storyboard the .def
    /// turns out to be (DetectDefKind has ruled out character and stage):
    /// CommonFxSpritePath, then ScreenpackSpritePath, then LifebarSpritePath,
    /// then StoryboardSpritePath. One shared method rather than four
    /// near-identical ones (they only differed in which DefFile fields to
    /// read and whether an animation/sound file exists).
    ///
    /// Loads the sprite (+ animation and sound for a common FX package, sound
    /// for screenpack/lifebar) plus any [Begin Action] blocks the .def embeds,
    /// same shape as OpenStageFile. An external .air is authoritative when
    /// both exist, as for characters.
    /// Doesn't follow nested references (a screenpack's select.def/
    /// fight.def/storyboards, a lifebar's common-effects files) — that's
    /// still the open, undecided part.
    /// </summary>
    private async Task OpenOtherDefFile(string path)
    {
        byte[] bytes;
        string text;
        Air.AirEncoding encoding;
        string? legacyName;
        Def.DefFile def;
        try
        {
            bytes = await File.ReadAllBytesAsync(path);
            (text, encoding, legacyName) = Air.AirFile.Decode(bytes);
            def = Def.DefFile.Parse(text, Path.GetDirectoryName(Path.GetFullPath(path)) ?? "");
        }
        catch (Exception ex)
        {
            CrashLog.Write("OpenOtherDefFile", ex);
            await Dialogs.ShowError(this, "Open .def", ex.Message);
            return;
        }

        string kind;
        string spritePath;
        string? soundPath = null;
        string? animationPath = null;
        if (def.CommonFxSpritePath is { } fx)
        {
            kind = "common FX";
            spritePath = fx;
            soundPath = def.CommonFxSoundPath;
            animationPath = def.CommonFxAnimationPath;
        }
        else if (def.ScreenpackSpritePath is { } spr)
        {
            kind = "screenpack";
            spritePath = spr;
            soundPath = def.ScreenpackSoundPath;
        }
        else if (def.LifebarSpritePath is { } sff)
        {
            kind = "lifebar";
            spritePath = sff;
            soundPath = def.LifebarSoundPath;
        }
        else if (def.StoryboardSpritePath is { } scene)
        {
            kind = "storyboard";
            spritePath = scene;
        }
        else
        {
            await Dialogs.ShowError(this, "Open .def",
                "Does not look like a common FX, screenpack, lifebar, or storyboard .def — "
                + "no [Files] air=/spr=/sff= or [SceneDef] spr= line found.");
            return;
        }

        if (File.Exists(spritePath))
        {
            if (!await ConfirmStandalonePalettesForSff()) return;
        }
        else if (_file is null && !await ResolveStandalonePalettesBeforeOpen()) return;
        ResetAllState();

        var loaded = new List<string>();
        var failed = new List<string>();

        if (File.Exists(spritePath))
        {
            OpenFile(spritePath, recordRecent: false, loaded: await ReadSffInBackgroundAsync(spritePath));
            if (_file is not null) loaded.Add(Path.GetFileName(spritePath));
        }
        else failed.Add(Path.GetFileName(spritePath));

        if (soundPath is not null)
        {
            if (File.Exists(soundPath) && LoadSnd(soundPath, await ReadSndInBackgroundAsync(soundPath))) loaded.Add(Path.GetFileName(soundPath));
            else if (!File.Exists(soundPath)) failed.Add(Path.GetFileName(soundPath));
        }

        bool airLoaded = false;
        if (animationPath is not null)
        {
            if (File.Exists(animationPath) && LoadAir(animationPath))
            {
                loaded.Add(Path.GetFileName(animationPath));
                airLoaded = true;
            }
            else if (!File.Exists(animationPath)) failed.Add(Path.GetFileName(animationPath));
        }

        if (!airLoaded)
        {
            var air = Air.AirParser.Parse(text);
            if (air.Actions.Count > 0)
            {
                air.TextEncoding = encoding;
                air.LegacyEncodingName = legacyName;
                LoadAirFromEmbeddedText(air, path, bytes, showSuggestedNames: false);
                loaded.Add($"{air.Actions.Count} {kind} action{(air.Actions.Count == 1 ? "" : "s")}");
            }
        }

        var who = def.DisplayName ?? def.Name ?? Path.GetFileNameWithoutExtension(path);
        _characterName = who;
        _doc.DefPath = path;
        _doc.DefName = string.IsNullOrWhiteSpace(def.Name) ? null : def.Name.Trim();
        UpdateTitle();
        StatusText.Text = $"{who} ({kind}): loaded {string.Join(", ", loaded)}"
            + (failed.Count > 0 ? $". Missing: {string.Join(", ", failed.Distinct())}" : "")
            + CaseMatchNote(def);
        _settings.AddRecent(path);
        _settings.Save();
        RebuildRecentMenu();
        RestorePendingStandalonePalettes();
        // A .def opens several formats at once, so there's no single relevant tab: stay put.
    }

    /// <summary>
    /// Clears every loaded file back to nothing, after confirming nothing
    /// unsaved would be lost. This is the whole answer to "can I work on a
    /// different character": the editor holds one character's files at a time
    /// rather than several in parallel tabs. Named "Close All" rather than
    /// "Close Character" since it applies just as much to loose files opened
    /// without a .def.
    /// </summary>
    private async void OnCloseAll(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!await ConfirmDiscardEverything()) return;
            ResetAllState();
            StatusText.Text = "Closed. Open a character or a single file to continue.";
        }
        catch (Exception ex)
        {
            await Failed("OnCloseAll", ex);
        }
    }

    /// <summary>
    /// The actual clearing behind "Close All" — pulled out so OpenStageFile
    /// can start from the same clean slate before loading a stage (which, on
    /// its own, would leave a previous character's sounds sitting around: a
    /// stage's .def never mentions sound at all, so nothing would otherwise
    /// overwrite or clear them). No confirmation dialog here; callers that
    /// need one do it themselves first, same as OnCloseAll does below.
    /// </summary>
    private void ResetAllState()
    {
        DiscardRecoveryForDiscardedWork();
        CrashLog.Trace("[file] all files closed");
        CancelPick(restoreSelection: false);
        CancelPaletteLinkPick(restoreSelection: false);
        _paintBaseline = null;
        _paintBaselineSprite = null;
        _floatingPaste = null;
        ClearPaintHistory();
        PaintCommitButton.IsEnabled = PaintResetButton.IsEnabled = false;
        _soundEditBaseline = null;
        _soundEditSound = null;
        if (SoundCommitButton is not null) SoundCommitButton.IsEnabled = false;
        if (SoundResetButton is not null) SoundResetButton.IsEnabled = false;
        _characterName = null;
        _doc.DefPath = null;
        _doc.DefName = null;
        _file = null;
        _path = null;
        _savedPalettes = null;
        _standalonePalettes.Clear();
        _standalonePaletteOverride = -1;
        _editingPalette = null;
        _editingView = null;
        _dirty = false;
        _paletteOverride = -1;
        _paletteFollowedSprite = null;
        _current = null;
        _undo.Clear();
        foreach (var palette in _standalonePalettesPendingSff)
            _undo.MarkSaved(StandalonePaletteKindFor(palette));
        SpriteList.ItemsSource = null;
        PaletteBox.ItemsSource = null;
        PaletteList.ItemsSource = null;
        SpriteCanvas.Show(null, null, false);
        SpriteCanvas.ShowOnion(null, null);
        PalettePreview.Show(null, null, false);
        PalettePreview.ShowOnion(null, null);
        ShowSpriteSwatches(null);
        BigSwatches.Show(null);
        UpdateSpriteActionButtons();
        UpdatePaletteActionButtons();

        _air = null;
        _airPath = null;
        _airEmbeddedInDef = false;
        _airDiskHash = null;
        _airDiskActionsHash = null;
        _airSeenDiskHash = null;
        _airDefSourceActions = [];
        _airDirty = false;
        _action = null;
        Pause();
        ActionList.ItemsSource = null;
        FrameList.ItemsSource = null;
        AnimCanvas.Show(null, null, false);
        AnimCanvas.ShowOnion(null, null);
        // ShowFrame() no-ops once _action is null, so the last frame's boxes
        // and selection would otherwise keep floating over the now-empty
        // canvas — that stray Clsn overlay was the actual "leftover" bug.
        AnimCanvas.Boxes = [];
        AnimCanvas.SelectBox(-1);
        AnimCanvas.InvalidateVisual();
        TimelineView.Show([], -1);
        UpdateFrameButtons();

        StopPlayback(); // a looping preview would otherwise play on with no sound selected
        _snd = null;
        _sndPath = null;
        _sndDirty = false;
        MarkCleanKindsSaved();
        SoundList.ItemsSource = null;
        ShowSound();

        UpdateTitle();
        SyncSaveMenu();
    }

    private async void OnSaveAll(object? sender, RoutedEventArgs e)
    {
        try
        {
            await SaveAllInTab();
        }
        catch (Exception ex)
        {
            await Failed("OnSaveAll", ex);
        }
    }

    /// <summary>
    /// Every save and export starts here: asks to commit or discard uncommitted paint strokes, colors and sound edits.
    /// They are already in the data, so they would be written without a Commit. False on Cancel.
    /// </summary>
    private async Task<bool> SettleUncommittedEdits() =>
        await ResolvePendingPaintBeforeSwitch()
        && await SettlePendingColorAdjust()
        && await ResolvePendingSoundEditsBeforeSwitch();

    /// <summary>Saves every unsaved file of the current tab (Save All, and Save when closing a tab or quitting).</summary>
    private async Task SaveAllInTab()
    {
        if (!await SettleUncommittedEdits()) return;
        var saved = new List<string>();
        if (_dirty && _file is not null && NeedsSaveAs(_path)) await AskVersionAndSaveAs();
        else if (_dirty && _file is not null && await SaveSprites()) saved.Add("sprites");
        var linted = LintedActions();
        var encoding = EncodingChangeNote(done: true);
        bool airSaved = false;
        if (_airDirty)
        {
            await SaveAir(askPath: NeedsSaveAs(_airPath));
            airSaved = !_airDirty;
        }
        if (airSaved) saved.Add("animations");
        if (_sndDirty)
        {
            await SaveSnd(askPath: NeedsSaveAs(_sndPath));
            if (!_sndDirty) saved.Add("sounds");
        }
        // Temp palettes are saved or exported deliberately, never by Save All.
        int temps = (_file?.Palettes ?? _standalonePalettes).Count(p => p.Dirty && IsTempPalette(p));
        foreach (var palette in _file?.Palettes.Where(p => p.Source == PaletteSource.External && p.Dirty && !IsTempPalette(p)).ToList() ?? [])
        {
            if (NeedsSaveAs(palette.SourcePath))
            {
                await Dialogs.ShowError(this, "Save All", $"Palette {PaletteLabel(palette)} has no available source file. Use Save As from the Palettes tab.");
                continue;
            }
            if (!await SavePaletteDocument(palette)) continue;
            saved.Add($"palette {PaletteLabel(palette)}");
        }
        foreach (var palette in _standalonePalettes.Where(p => p.Dirty && !IsTempPalette(p)).ToList())
        {
            await SaveStandalonePalette(palette, askPath: NeedsSaveAs(palette.SourcePath));
            if (!palette.Dirty) saved.Add(Path.GetFileName(palette.SourcePath) ?? "palette");
        }

        string tempNote = temps == 0 ? ""
            : $" {temps} temp palette{(temps == 1 ? "" : "s")} not saved; save or export {(temps == 1 ? "it" : "them")} to keep {(temps == 1 ? "it" : "them")}.";
        StatusText.Text = (saved.Count == 0 ? "Nothing to save." : $"Saved {string.Join(", ", saved)}.") + tempNote;
        SyncSaveMenu();
        if (airSaved) ReportClsnRewrite(linted, encoding);
    }

    /// <summary>Grays out the saves that would do nothing.</summary>
    private void SyncSaveMenu()
    {
        if (SaveSpritesItem is { } a) a.IsEnabled = _dirty && _file is not null;
        if (SaveAnimationsItem is { } b) b.IsEnabled = _airDirty;
        if (SaveSoundsItem is { } c) c.IsEnabled = _sndDirty;
        SyncDataCommandMenus();
    }

    private void SyncDataCommandMenus()
    {
        bool hasSff = _file is not null;
        bool hasSprites = _file is { Sprites.Count: > 0 };
        bool hasSffContents = hasSprites || _file is { Palettes.Count: > 0 };
        bool hasPaletteTemplateSource = _file is { Sprites.Count: > 0, Palettes.Count: > 0 };
        bool hasAir = _air is { Actions.Count: > 0 };
        bool hasFrames = _air?.Actions.Any(a => a.Elements.Count > 0) == true;
        bool hasSnd = _snd is not null;
        bool hasSounds = _snd is { Sounds.Count: > 0 };

        if (SaveAsSpritesItem is not null) SaveAsSpritesItem.IsEnabled = hasSff;
        if (SaveLikeSprMakerItem is not null) SaveLikeSprMakerItem.IsEnabled = hasSff;
        if (SortSpritesItem is not null) SortSpritesItem.IsEnabled = hasSprites;
        if (ExportAllSpritesItem is not null) ExportAllSpritesItem.IsEnabled = hasSffContents;
        if (ImportAllSpritesItem is not null) ImportAllSpritesItem.IsEnabled = hasSff;
        if (LinkAllDuplicateSpritesItem is not null) LinkAllDuplicateSpritesItem.IsEnabled = hasSprites;
        if (UnlinkAllSpritesItem is not null) UnlinkAllSpritesItem.IsEnabled = _file?.Sprites.Any(s => s.SharesWith is not null) == true;
        if (ImportSpriteSheetItem is not null) ImportSpriteSheetItem.IsEnabled = hasSff;
        if (ImportSpritesFromProjectItem is not null)
        {
            bool hasSource = SpriteImportSources().Count > 0;
            ImportSpritesFromProjectItem.IsEnabled = hasSff && hasSource;
            ToolTip.SetTip(ImportSpritesFromProjectItem, hasSff && !hasSource
                ? "Available when another tab has sprites"
                : "Imports sprites from another open tab");
        }
        if (CreatePaletteTemplateItem is not null) CreatePaletteTemplateItem.IsEnabled = hasPaletteTemplateSource;

        if (FindDuplicatePalettesItem is not null) FindDuplicatePalettesItem.IsEnabled = _file is { Palettes.Count: > 1 };
        if (FindUnusedPalettesItem is not null)
        {
            bool v1 = _file is { } sff && SffVersions.IsV1(sff.Version);
            FindUnusedPalettesItem.IsEnabled = !v1 && _file is { Palettes.Count: > 0 };
            ToolTip.SetTip(FindUnusedPalettesItem, v1
                ? "SFF v1 stores palettes in its sprites, so none can be unused"
                : "Lists unused embedded palettes, excluding group 1 and external palettes");
        }
        if (FindUnusedColorsItem is not null) FindUnusedColorsItem.IsEnabled = _file is { Palettes.Count: > 0 };
        if (ImportPalettesFromProjectItem is not null)
        {
            bool hasSource = PaletteImportSources().Count > 0;
            ImportPalettesFromProjectItem.IsEnabled = hasSource;
            ToolTip.SetTip(ImportPalettesFromProjectItem, hasSource
                ? "Copies palettes from another open tab as temp palettes"
                : "Available when another tab has palettes");
        }

        if (SaveAsAnimationsItem is not null) SaveAsAnimationsItem.IsEnabled = _air is not null;
        if (SortActionsItem is not null) SortActionsItem.IsEnabled = _air is { Actions.Count: > 1 };
        if (ApplySuggestedNamesItem is not null) ApplySuggestedNamesItem.IsEnabled = hasAir;
        if (AutoClsnAllItem is not null)
        {
            AutoClsnAllItem.IsEnabled = hasFrames && hasSff;
            ToolTip.SetTip(AutoClsnAllItem, hasFrames && !hasSff
                ? "Available when an .sff is open"
                : "Replaces Clsn2 on every frame that has its own, in every action");
        }
        if (SortBoxesAllItem is not null) SortBoxesAllItem.IsEnabled = hasFrames;
        if (ImportActionsFromProjectItem is not null)
        {
            bool hasSource = ActionImportSources().Count > 0;
            ImportActionsFromProjectItem.IsEnabled = _air is not null && hasSource;
            ToolTip.SetTip(ImportActionsFromProjectItem, _air is not null && !hasSource
                ? "Available when another tab has actions"
                : "Imports actions from another open tab");
        }

        if (SaveAsSoundsItem is not null) SaveAsSoundsItem.IsEnabled = hasSnd;
        if (SortSoundsItem is not null) SortSoundsItem.IsEnabled = hasSounds;
        if (ExportAllSoundsItem is not null) ExportAllSoundsItem.IsEnabled = hasSounds;
        if (ImportAllSoundsItem is not null) ImportAllSoundsItem.IsEnabled = hasSnd;
        if (ImportSoundsFromProjectItem is not null)
        {
            bool hasSource = SoundImportSources().Count > 0;
            ImportSoundsFromProjectItem.IsEnabled = hasSnd && hasSource;
            // Without a sound file here the reason is plain; without another tab with sounds it is not
            ToolTip.SetTip(ImportSoundsFromProjectItem, hasSnd && !hasSource
                ? "Available when another tab has sounds"
                : "Imports sounds from another open tab");
        }
        if (DownsampleAllItem is not null) DownsampleAllItem.IsEnabled = hasSounds;
    }

    private async Task<bool> ConfirmDiscardEverything(bool resolveStandalone = true)
    {
        if (!await ResolvePendingPaintBeforeSwitch()) return false;
        if (!await ResolvePendingSoundEditsBeforeSwitch()) return false;
        if (!await SettleColorsBeforeLeaving()) return false;
        if (resolveStandalone && _file is null && _standalonePalettes.Count > 0)
        {
            if (!await ResolveStandalonePalettesBeforeOpen()) return false;
        }
        else if (resolveStandalone && HasDirtyStandalonePalettes())
        {
            var choice = await Dialogs.PromptUnsavedStandalonePalettes(this, _standalonePalettes.Count(p => p.Dirty));
            if (choice == StandalonePaletteOpenChoice.Cancel) return false;
            if (choice == StandalonePaletteOpenChoice.Save)
                foreach (var palette in _standalonePalettes.Where(p => p.Dirty).ToList())
                    await SaveStandalonePalette(palette, askPath: NeedsSaveAs(palette.SourcePath));
            if (HasDirtyStandalonePalettes()) return false;
        }
        if (!_dirty && !_airDirty && !_sndDirty && !HasDirtyExternalPalettes() && !HasDirtyStandalonePalettes()) return true;
        var what = new List<string>();
        if (_dirty) what.Add("sprites");
        if (_airDirty) what.Add("animations");
        if (_sndDirty) what.Add("sounds");
        if (HasDirtyExternalPalettes()) what.Add("external palettes");
        if (HasDirtyStandalonePalettes()) what.Add("standalone palettes");
        return await Dialogs.Confirm(this, "Unsaved Changes",
            $"There are unsaved changes to the {string.Join(", ", what)}.", "Discard Them");
    }

    /// <summary>The _Sprites menu's own "Save" entry — always the .sff,
    /// regardless of which tab is showing. Ctrl+S itself is handled
    /// separately in OnKeyDown so it can be tab-aware; see SaveCurrentTab().
    /// </summary>
    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        try
        {
            await SaveSprites();
        }
        catch (Exception ex)
        {
            await Failed("OnSave", ex);
        }
    }

    /// <summary>Ctrl+S: saves whichever tab is active (sprites, animations,
    /// the selected palette's .act, or sounds), not just sprites. Each save
    /// routine already no-ops safely when there's nothing loaded for it.
    /// </summary>
    private void SaveCurrentTab()
    {
        var args = new RoutedEventArgs();
        switch (Tabs?.SelectedIndex)
        {
            case 1: OnSaveAct(null, args); break;
            case 2: OnSaveAir(null, args); break;
            case 3: OnSaveSnd(null, args); break;
            default: if (_dirty) _ = SaveSprites(); break; // as the menu's Save: nothing to save on an unedited file
        }
    }

    /// <summary>Ctrl+Shift+S: Save As for whichever tab is active (the palette tab's is Export).</summary>
    private async Task SaveAsCurrentTab()
    {
        switch (Tabs?.SelectedIndex)
        {
            case 1:
                if (_file is null && ActivePalette() is { } standalone)
                {
                    if (await SettleUncommittedEdits()) await SaveStandalonePalette(standalone, askPath: true);
                }
                else OnExportPalette(null, new RoutedEventArgs());
                break;
            case 2: await SaveAir(askPath: true); break;
            case 3: await SaveSnd(askPath: true); break;
            default: OnSaveAs(null, new RoutedEventArgs()); break;
        }
    }

    private async Task<bool> SaveSprites()
    {
        if (_file is null) return false;
        if (NeedsSaveAs(_path)) { await AskVersionAndSaveAs(); return false; }

        try
        {
            bool changed = _dirty;
            if (!await SettleUncommittedEdits() || _file is null) return false;
            if (changed && !_dirty) return false; // Discard left nothing to save
            if (!await ConfirmSffVersionIssues(_file.Version)) return false;
            if (!await ConfirmForwardLinks(_file.Version)) return false;
            if (!await ConfirmRecoveredSourceWrite(_path)) return false;
            var forwardNote = ForwardLinkNote(_file.Version, done: true);
            var forwardPaletteNote = ForwardPaletteLinkNote(_file.Version, done: true);
            var file = _file!;
            string path = _path!;
            var version = file.Version;
            if (await PlanSffEncoding(file, version) is not { } plan) return false;
            bool clamp = !_settings.General.DebugMode;
            int backupCount = _settings.Files.BackupCount;
            var backup = await RunFileWorkAsync($"Saving {Path.GetFileName(path)}…", () =>
            {
                string? made = Backups.Make(path, backupCount);
                file.Save(path, version, clamp: clamp, plan: plan, tag: SaveTag);
                return made;
            });
            SffWriter.ApplyEncoding(plan);
            if (!SffVersions.IsV1(version)) SffWriter.ApplyDepthFixes(file);
            if (version.Hi == 2 && !SffVersions.SupportsPaletteAlpha(version)) SffWriter.ApplyPaletteAlphaClean(file);
            ResolveRecoveredItem("sff", _path);
            MarkClean();
            StatusText.Text = $"Saved {Path.GetFileName(_path)}"
                + (backup is null ? "" : $" (previous version kept as {Path.GetFileName(backup)})")
                + EncodingSaved(plan) + ForwardLinksSaved(forwardNote, forwardPaletteNote) + TruncationWarning();
            return true;
        }
        catch (Exception ex)
        {
            CrashLog.Write("SaveSprites", ex);
            StatusText.Text = $"Could not save {Path.GetFileName(_path)}.";
            await Dialogs.ShowError(this, "Save", ex.Message);
            return false;
        }
    }

    // Save keeps the file's version; Save As always asks (preselecting the current one).
    private async void OnSaveAs(object? sender, RoutedEventArgs e)
    {
        try
        {
            await AskVersionAndSaveAs();
        }
        catch (Exception ex)
        {
            await Failed("OnSaveAs", ex);
        }
    }

    private async Task AskVersionAndSaveAs()
    {
        if (_file is null || !await SettleUncommittedEdits() || _file is null) return;
        if (await Dialogs.PromptSffVersion(this, _file.Version, "Save Sprites as", "Save as SFF version:", "Next") is { } v)
            await SaveAs(v);
    }

    private async Task SaveAs(SffVersion version)
    {
        if (_file is null) return;

        var embed = await AskConversion(version);
        if (embed is null) return;

        var file = await PickSave(new FilePickerSaveOptions
        {
            Title = $"Save as SFF {version}",
            SuggestedFileName = Path.GetFileNameWithoutExtension(OriginalSource("sff", _path) ?? "character") + ".sff",
            DefaultExtension = "sff",
            FileTypeChoices = [SffType],
        });
        if (file?.TryGetLocalPath() is not { } path) return;

        // Session changes made for the save; undone in reverse if it fails.
        var rollback = new List<Action>();
        try
        {
            if (!await ConfirmSffVersionIssues(version) || !await ConfirmForwardLinks(version))
            {
                for (int i = rollback.Count - 1; i >= 0; i--) rollback[i]();
                return;
            }
            var forwardNote = ForwardLinkNote(version, done: true);
            var forwardPaletteNote = ForwardPaletteLinkNote(version, done: true);
            bool rekeyed = !SffVersions.IsV1(version) && SffVersions.IsV1(_file.Version);

            // The session becomes the saved file: the .acts embed here with
            // their resolved keys, sprites on the old main palette (sprite
            // 0,0's) move to 1,1, and the old main is dropped when an .act
            // duplicates it.
            var moved = embed.Where(e => e.Index != e.Palette.Index)
                .Select(e => $"{Path.GetFileName(e.Palette.SourcePath)} → 1,{e.Index}").ToList();
            foreach (var (pal, index) in embed)
            {
                var (g, i, src) = (pal.Group, pal.Index, pal.Source);
                rollback.Add(() => (pal.Group, pal.Index, pal.Source) = (g, i, src));
                (pal.Group, pal.Index, pal.Source) = (1, index, PaletteSource.Embedded);
            }
            var main = _file.Sprites.FirstOrDefault(s => s.Group == 0 && s.Index == 0)?.Palette;
            var mainTarget = main is null ? null : embed.FirstOrDefault(e => e.Index == 1).Palette;
            if (mainTarget is not null)
                foreach (var s in _file.Sprites)
                    if (ReferenceEquals(s.Palette, main))
                    {
                        rollback.Add(() => s.Palette = main);
                        s.Palette = mainTarget;
                    }
            // Internal palettes duplicating the main become links to 1,1 — but
            // only when 1,1 really carries the main's colors, so a link never
            // changes what its sprites show.
            bool mainDuplicated = main is not null && mainTarget is not null
                && mainTarget.Colors.SequenceEqual(main.Colors);
            int linked = 0;
            if (mainDuplicated)
                foreach (var p in _file.Palettes)
                    if (!ReferenceEquals(p, main) && p.Source == PaletteSource.Embedded
                        && p.SourcePath is null && p.LinksTo is null
                        && p.Colors.SequenceEqual(main!.Colors))
                    {
                        rollback.Add(() => p.LinksTo = null);
                        p.LinksTo = mainTarget;
                        linked++;
                    }
            // The old main goes when an .act duplicates it; palettes linked to
            // it follow that .act, which has the same colors.
            var mainCopy = main is null || mainTarget is null ? null
                : embed.Select(e => e.Palette).FirstOrDefault(a => a.Colors.SequenceEqual(main.Colors));
            bool mainDropped = mainCopy is not null && !_file.Sprites.Any(s => ReferenceEquals(s.Palette, main));
            if (mainDropped)
            {
                foreach (var p in _file.Palettes)
                    if (ReferenceEquals(p.LinksTo, main))
                    {
                        rollback.Add(() => p.LinksTo = main);
                        p.LinksTo = mainCopy;
                    }
                int at = _file.Palettes.IndexOf(main!);
                rollback.Add(() => _file.Palettes.Insert(at, main!));
                _file.Palettes.RemoveAt(at);
            }
            // Counted after the drop: the palettes the writer actually rekeys.
            int sffPalettes = rekeyed
                ? _file.Palettes.Count(p => p.Source == PaletteSource.Embedded && p.SourcePath is null) : 0;

            bool toV1 = SffVersions.IsV1(version) && !SffVersions.IsV1(_file.Version);
            string? recoveredSource = _path;
            if (!await ConfirmRecoveredSourceWrite(recoveredSource))
            {
                for (int i = rollback.Count - 1; i >= 0; i--) rollback[i]();
                return;
            }
            var fileToSave = _file!;
            if (await PlanSffEncoding(fileToSave, version) is not { } plan)
            {
                for (int i = rollback.Count - 1; i >= 0; i--) rollback[i]();
                return;
            }
            bool clampToSave = !_settings.General.DebugMode;
            Backups.Make(path, _settings.Files.BackupCount);
            await RunFileWriteAsync($"Saving {Path.GetFileName(path)}…", () => fileToSave.Save(path, version, clamp: clampToSave, plan: plan, tag: SaveTag));
            rollback.Clear(); // on disk now; the session keeps the changes
            _file.Version = version; // what's on disk now; plain Save keeps it from here
            SffWriter.ApplyEncoding(plan);
            if (!SffVersions.IsV1(version)) SffWriter.ApplyDepthFixes(_file);
            if (version.Hi == 2 && !SffVersions.SupportsPaletteAlpha(version)) SffWriter.ApplyPaletteAlphaClean(_file);
            int droppedV1 = toV1 ? MatchSessionToV1() : 0;
            bool mainTo11 = false;
            if (rekeyed)
            {
                // Same keys and order on the session side, so a later plain
                // Save matches; the .acts stay embedded (they have a source file).
                foreach (var (p, key) in SffWriter.V1ConvertedKeys(_file))
                {
                    (p.Group, p.Index) = key;
                    mainTo11 |= key == (1, 1);
                }
                _file.Palettes = _file.Palettes.OrderBy(p => p.Group).ThenBy(p => p.Index).ToList();
            }
            if (rekeyed || toV1) // palette labels switch between keys and S numbers
            {
                RebuildPaletteList();
                RebuildSpriteTable(); // the sprite table shows palette keys
            }
            _path = path;
            if (recoveredSource is not null) ResolveRecoveredItem("sff", recoveredSource);
            MarkClean();
            _settings.AddRecent(path);
            _settings.Save();
            RebuildRecentMenu();
            var size = new FileInfo(path).Length;
            var parts = new List<string>();
            if (sffPalettes > 0) parts.Add($"{sffPalettes} SFF palette{(sffPalettes == 1 ? "" : "s")} rekeyed to their sprites' groups"
                + (mainTo11 ? "; sprite 0,0's palette is 1,1" : ""));
            if (embed.Count > 0)
                parts.Add($"Embedded {embed.Count} external .act palette{(embed.Count == 1 ? "" : "s")}"
                    + (moved.Count > 0 ? $" (renumbered to avoid conflicts: {string.Join(", ", moved)})" : ""));
            if (mainTarget is not null)
                parts.Add("Sprites that used the main palette now use 1,1"
                    + (linked > 0 ? $"; {linked} duplicate palette{(linked == 1 ? "" : "s")} linked to it" : ""));
            if (mainDropped) parts.Add("The old main palette was dropped as a duplicate");
            if (droppedV1 > 0) parts.Add($"{droppedV1} palette{(droppedV1 == 1 ? "" : "s")} no sprite used {(droppedV1 == 1 ? "was" : "were")} dropped");
            StatusText.Text = $"Saved {Path.GetFileName(path)} as SFF {version}, {size / 1024:N0} KB."
                + string.Concat(parts.Select(x => $" {x}.")) + EncodingSaved(plan) + ForwardLinksSaved(forwardNote, forwardPaletteNote) + TruncationWarning();
        }
        catch (Exception ex)
        {
            for (int i = rollback.Count - 1; i >= 0; i--) rollback[i]();
            CrashLog.Write("SaveAs", ex);
            await Dialogs.ShowError(this, $"Save as SFF {version}", ex.Message);
        }
    }

    /// <summary>
    /// Save As across SFF versions: a popup says what the conversion changes
    /// and, v1 → v2, offers to embed the external .act palettes the save would
    /// otherwise drop. Null = cancel the save; empty = save without them;
    /// otherwise the palettes with their resolved group-1 indexes.
    /// </summary>
    private async Task<List<(Palette Palette, int Index)>?> AskConversion(SffVersion version)
    {
        if (_file is null) return [];
        bool fromV1 = SffVersions.IsV1(_file.Version), toV1 = SffVersions.IsV1(version);
        if (fromV1 == toV1) return [];

        if (toV1)
        {
            if (!await CanWriteV1()) return null;
            var notes = new List<string> { $"Saving converts this file to SFF {version}; the session becomes the saved file." };
            notes.AddRange(V1ConversionLosses());
            return await Dialogs.PromptSffConversion(this, "Convert to SFF v1", notes, 0, false) is null ? null : [];
        }

        var embeddable = SffWriter.EmbeddableExternals(_file);
        // Embedding repoints the main palette's sprites when an .act lands on 1,1.
        bool repoints = embeddable.Any(e => e.Index == 1)
            && _file.Sprites.Any(s => s.Group == 0 && s.Index == 0 && s.Palette is not null);
        var embed = await Dialogs.PromptSffConversion(this, "Convert to SFF v2",
            [$"Saving converts this file to SFF {version}: the session becomes the saved file, and the SFF's own palettes take their sprites' groups, and sprite 0,0's takes 1,1 unless an .act does."],
            embeddable.Count, repoints);
        if (embed is null) return null;
        return embed == true ? embeddable : [];
    }

    /// <summary>
    /// SffV1Writer refuses true-color and undecoded sprites; says so before any
    /// file picker. False = can't write v1.
    /// </summary>
    private async Task<bool> CanWriteV1()
    {
        if (_file is null) return false;
        var bad = _file.Sprites.Where(s => s.SharesWith is null && s.Indexed is null)
            .Select(s => $"{s.Group},{s.Index}").ToList();
        if (bad.Count == 0) return true;
        CrashLog.Error("CanWriteV1", $"SFF v1 save refused: {bad.Count} true-color or undecoded sprite(s)");
        await Dialogs.ShowError(this, "Save as SFF v1",
            $"SFF v1 holds 8-bit sprites only; {bad.Count} sprite{(bad.Count == 1 ? " is" : "s are")} true color or undecoded: "
            + string.Join(", ", bad.Take(5)) + (bad.Count > 5 ? ", …" : "") + ".");
        return false;
    }

    /// <summary>What writing this v2 file as v1 loses, for the warning popups.</summary>
    private List<string> V1ConversionLosses()
    {
        var notes = new List<string>();
        if (_file is null) return notes;
        var used = _file.Sprites.Select(s => s.Palette).ToHashSet();
        int dropped = _file.Palettes.Count(p => p.Source == PaletteSource.Embedded && !used.Contains(p));
        if (dropped > 0)
            notes.Add($"{dropped} palette{(dropped == 1 ? "" : "s")} no sprite uses will be dropped: SFF v1 stores palettes only inside sprites.");
        var lost = SffWriter.V1LinksLosingPalette(_file);
        if (lost.Count > 0)
            notes.Add($"{lost.Count} linked sprite{(lost.Count == 1 ? "" : "s")} will show the linked sprite's palette instead of "
                + $"{(lost.Count == 1 ? "its" : "their")} own: an SFF v1 link can only use that one or the previous sprite's ("
                + string.Join(", ", lost.Take(5)) + (lost.Count > 5 ? ", …" : "") + ").");
        notes.Add("Palette group/index keys, links and alpha are not stored in SFF v1.");
        return notes;
    }

    /// <summary>
    /// Sprites > Save Like SprMaker: pick SprMaker 0.97 (v1) or SprMaker 2.01 (v2), then
    /// that tool's options, and write a copy built the way the tool would. The
    /// open file is not changed; saving over it offers to reload it.
    /// </summary>
    private async void OnSaveLikeSprMaker(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_file is null || !await SettleUncommittedEdits() || _file is null) return;
            var file = _file;
            if (await Dialogs.PromptSprMakerTool(this, _settings.Files.SprMakerUseV2) is not { } v2) return;
            _settings.Files.SprMakerUseV2 = v2;
            _settings.Save();

            bool fromV1 = SffVersions.IsV1(file.Version);
            var notes = new List<string> { "Options apply to the saved file only; the open file is not changed." };
            if (v2 && fromV1)
                notes.Add("This SFF v1 file is converted: its own palettes take their sprites' groups (sprite 0,0's takes 1,1), and external .act palettes no sprite uses are not saved.");
            if (!v2 && !fromV1)
            {
                if (!await CanWriteV1()) return;
                notes.Add("This SFF v2 file is converted to SFF v1.");
                notes.AddRange(V1ConversionLosses());
            }

            SprMakerOptions? o1 = null;
            SprMaker2Options? o2 = null;
            if (v2)
            {
                if (await Dialogs.PromptSprMaker2Options(this, (_settings.Files.SprMaker2 ?? new()).Copy(), notes) is not { } o) return;
                _settings.Files.SprMaker2 = o2 = o;
            }
            else
            {
                if (await Dialogs.PromptSprMakerOptions(this, (_settings.Files.SprMaker ?? new()).Copy(), notes) is not { } o) return;
                _settings.Files.SprMaker = o1 = o;
            }
            _settings.Save();
            if (!ReferenceEquals(_file, file)) return; // file changed while the dialogs were open

            var picked = await PickSave(new FilePickerSaveOptions
            {
                Title = v2 ? "Save like SprMaker 2.01" : "Save like SprMaker 0.97",
                SuggestedFileName = Path.GetFileNameWithoutExtension(OriginalSource("sff", _path) ?? "character") + ".sff",
                DefaultExtension = "sff",
                FileTypeChoices = [SffType],
            });
            if (picked?.TryGetLocalPath() is not { } path) return;
            if (!ReferenceEquals(_file, file)) return;

            SprMakerReport report;
            try
            {
                bool quiet = o2 is { QuietMode: true } || o1 is { QuietMode: true };
                bool verboseReport = o2 is { VerboseMode: true } || o1 is { SummaryMode: false };
                bool veryVerboseReport = o2 is { VeryVerboseMode: true };
                bool clampSave = !_settings.General.DebugMode;
                int backupCount = _settings.Files.BackupCount;
                report = await RunFileWorkAsync($"Saving {Path.GetFileName(path)} like {(v2 ? "SprMaker 2.01" : "SprMaker 0.97")}…", () =>
                {
                    Backups.Make(path, backupCount);
                    var written = o2 is not null
                        ? SprMakerSave.Save(file, path, o2, clamp: clampSave)
                        : SprMakerSave.Save(file, path, o1!, clamp: clampSave);
                    if (!quiet)
                        File.WriteAllText(Path.ChangeExtension(path, ".txt"),
                            written.ToText(o2 is not null, verboseReport, veryVerboseReport) + Environment.NewLine);
                    return written;
                });
            }
            catch (Exception ex)
            {
                CrashLog.Write("SaveLikeSprMaker", ex);
                StatusText.Text = $"Could not save {Path.GetFileName(path)}.";
                await Dialogs.ShowError(this, $"Save like {(v2 ? "SprMaker 2.01" : "SprMaker 0.97")}", ex.Message);
                return;
            }

            var size = new FileInfo(path).Length;
            var parts = new List<string>();
            if (report.Linked > 0) parts.Add($"{report.Linked} duplicate sprite{(report.Linked == 1 ? "" : "s")} linked");
            if (report.Palettes > 0)
                parts.Add($"{report.Palettes} duplicate palette{(report.Palettes == 1 ? "" : "s")} {(report.PalettesDiscarded > 0 ? "discarded" : "linked")}");
            if (report.Cropped > 0)
                parts.Add($"{report.Cropped} sprite{(report.Cropped == 1 ? "" : "s")} cropped"
                    + (report.AxesFollowed > 0 ? $" ({report.AxesFollowed} linked sprite{(report.AxesFollowed == 1 ? "" : "s")} followed)" : ""));
            StatusText.Text = $"Saved {Path.GetFileName(path)} like {(v2 ? "SprMaker 2.01" : "SprMaker 0.97")}, {size / 1024:N0} KB."
                + string.Concat(parts.Select(x => $" {x}.")) + TruncationWarning();

            var pathCase = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (_path is not null && Path.GetFullPath(path).Equals(Path.GetFullPath(_path), pathCase)
                && await Dialogs.Confirm(this, "Reload Sprites",
                    "The open sprites no longer match the file you saved over. Reload them from the file? Unsaved changes and undo history go.",
                    "Reload"))
                ReloadSavedSff(path);
        }
        catch (Exception ex)
        {
            await Failed("OnSaveLikeSprMaker", ex);
        }
    }

    /// <summary>
    /// Reopens the sprite file after a Save Like SprMaker over it. External
    /// palettes no sprite used were not saved, so they are carried over.
    /// </summary>
    private void ReloadSavedSff(string path)
    {
        if (_file is null) return;
        var used = _file.Sprites.Select(s => s.Palette).ToHashSet();
        var externals = _file.Palettes.Where(p => p.Source == PaletteSource.External && !used.Contains(p)).ToList();
        SffFile reloaded;
        try { reloaded = SffFile.Open(path); }
        catch (Exception ex)
        {
            CrashLog.Write("ReloadSavedSff", ex);
            ShowPopup("Reload File", $"Could not reload {Path.GetFileName(path)}: {ex.Message}");
            return;
        }
        reloaded.Palettes.AddRange(externals);
        _file = reloaded;
        _path = path;
        ApplyLoadedSff();
    }

    /// <summary>
    /// After a v2 → v1 save the session matches the file: palettes no sprite
    /// uses are dropped and links are resolved into plain copies.
    /// </summary>
    private int MatchSessionToV1()
    {
        if (_file is null) return 0;
        foreach (var p in _file.Palettes)
            if (p.LinksTo is not null)
            {
                var colors = p.Colors.ToArray();
                p.LinksTo = null;
                p.Colors = colors;
            }
        var used = _file.Sprites.Select(s => s.Palette).ToHashSet();
        return _file.Palettes.RemoveAll(p => p.Source == PaletteSource.Embedded && !used.Contains(p));
    }

    /// <summary>
    /// SFF v2 only: below 2.0.1.0, sprites still stored as PNG are re-encoded
    /// (lossless) in the saved file, and palettes with alpha are written without
    /// it, each after asking. False = canceled.
    /// </summary>
    private async Task<bool> ConfirmSffVersionIssues(SffVersion version)
    {
        if (_file is null || SffVersions.IsV1(version)) return true;

        int png = SffVersions.SupportsPng(version) ? 0 : SffWriter.StoredAsPng(_file);
        if (png > 0 && !await Dialogs.Confirm(this, "PNG Sprites",
            $"{png} sprite(s) are stored as PNG, which SFF {version} cannot hold. "
            + "Re-encode them in a format it can hold in the saved file? No pixels change.", "Re-encode"))
            return false;

        int alpha = SffWriter.PalettesLosingAlphaOnSave(_file, version).Count;
        if (alpha == 0) return true;
        return await Dialogs.Confirm(this, "Palette Alpha",
            $"{(alpha == 1 ? "1 palette has" : $"{alpha} palettes have")} alpha, which SFF {version} cannot store. "
            + $"Saving writes {(alpha == 1 ? "it" : "them")} without alpha.", "Save");
    }

    /// <summary>
    /// Works out the sprite encodings for a save (empty for v1). When unedited sprites are stored in
    /// another format than their destination, asks first, naming how many and the formats (known
    /// without encoding; the bytes saved go in the save message), then encodes under a cancelable
    /// progress window. Otherwise only edited sprites are encoded, with no window. Null = canceled.
    /// </summary>
    private async Task<EncodingPlan?> PlanSffEncoding(SffFile file, SffVersion version)
    {
        EncodingPlan plan;
        var changing = SffWriter.ReencodedOnSave(file, version);
        var sw = Stopwatch.StartNew();
        if (changing.Count == 0)
            plan = await RunFileWorkAsync("Encoding sprites", () => SffWriter.PlanEncoding(file, version));
        else
        {
            var formats = changing.Select(c => c.To).Distinct().OrderBy(f => f).Select(f => f.ToString().ToUpperInvariant()).ToList();
            string formatList = formats.Count == 1 ? formats[0] : $"{string.Join(", ", formats.SkipLast(1))} and {formats[^1]}";
            if (!await Dialogs.Confirm(this, "Optimize Sprites",
                    $"Saving will re-encode {Plural(changing.Count, "unedited sprite", "unedited sprites")} as {formatList}.", "Save"))
            {
                StatusText.Text = "Save canceled; nothing was written.";
                return null;
            }
            sw.Restart(); // time the encoding, not the popup
            var window = new Dialogs.ProgressWindow(this, "Optimize Sprites", "Encoding sprite", SffWriter.EncodingCount(file, version));
            var progress = new Progress<int>(window.Report);
            var token = window.Token;
            try
            {
                plan = await Task.Run(() => SffWriter.PlanEncoding(file, version, progress, token), token);
            }
            catch (OperationCanceledException)
            {
                CrashLog.Trace("PlanSffEncoding: canceled");
                StatusText.Text = "Save canceled; nothing was written.";
                return null;
            }
            finally
            {
                window.Close();
            }
        }
        foreach (var failure in plan.CheckFailures) CrashLog.Error("PlanSffEncoding", failure);
        CrashLog.Trace($"[save] encoded {SffWriter.EncodingCount(file, version)} sprites in {sw.ElapsedMilliseconds} ms; "
            + $"{plan.Reencoded.Count} unedited re-encoded, {plan.BytesSaved} bytes saved");
        return plan;
    }

    /// <summary>The save message's note on unedited sprites re-encoded, with the size change.</summary>
    private static string EncodingSaved(EncodingPlan plan) => plan.Reencoded.Count == 0 ? ""
        : $" Re-encoded {Plural(plan.Reencoded.Count, "sprite", "sprites")}, {Math.Abs(plan.BytesSaved):N0} bytes "
            + (plan.BytesSaved >= 0 ? "smaller." : "larger.");

    /// <summary>
    /// Values past the SFF's on-disk fields (u16 group/number, s16 axis) can
    /// only come from Debug mode. Saving with Debug on wraps them (the writers'
    /// casts); with Debug off it clamps them to the field's range. Either way
    /// the save message says so rather than letting the file lie.
    /// </summary>
    private string TruncationWarning()
    {
        if (_file is null) return "";
        int over = _file.Sprites.Count(s => s.Group is < 0 or > 65535 || s.Index is < 0 or > 65535)
                 + _file.Palettes.Count(p => p.Group is < 0 or > 65535 || p.Index is < 0 or > 65535);
        int axisOver = _file.Sprites.Count(s =>
            s.AxisX is < short.MinValue or > short.MaxValue || s.AxisY is < short.MinValue or > short.MaxValue);
        var parts = new List<string>();
        if (over > 0) parts.Add($"{over} group/number value(s) outside 0..65535");
        if (axisOver > 0) parts.Add($"{axisOver} axis value(s) outside -32768..32767");
        return parts.Count == 0 ? "" : $"   |   WARNING: {string.Join(" and ", parts)} did not fit the file and were "
            + (_settings.General.DebugMode ? "wrapped (Debug mode)" : "clamped to fit");
    }

    private async void OnFileDropped(object? sender, DragEventArgs e)
    {
        try
        {
            if (e.Data.GetFiles()?.FirstOrDefault()?.TryGetLocalPath() is not { } p) return;
            if (IsSessionPath(p)) { if (!_projectOpening) await LoadSessionFile(p); return; }
            if (IsSndPath(p)) { await OpenSndFromPath(p); return; }
            // Routed by extension like OpenLaunchFile. Anything but a session or a .snd used
            // to go to the SFF reader, so a dropped .air, .def or palette file failed to open.
            string ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext == ".def") { await OpenDefWithTabPrompt(p); return; }
            if (ext == ".air")
            {
                if (_airDirty && !await AskToSaveAir()) return;
                await OpenAirPath(p);
                return;
            }
            if (ext is ".act" or ".pal" or ".rgba") { await ImportPaletteFiles([(Path.GetFileName(p), p)]); return; }
            bool opensSff = ext == ".sff";
            if (!await ConfirmDiscard(resolveStandalone: !opensSff)) return;
            if (opensSff && !await ConfirmStandalonePalettesForSff()) return;
            await OpenFileInBackground(p);
        }
        catch (Exception ex)
        {
            await Failed("OnFileDropped", ex);
        }
    }

    private void OnExit(object? sender, RoutedEventArgs e) => Close();

    // Open and save pickers each remember their own last folder (persisted in Settings).
    internal async Task<IStorageFolder?> StartFolder(bool save = false)
    {
        string? d = save ? _settings.Files.LastSaveDirectory ?? _settings.Files.LastDirectory : _settings.Files.LastDirectory;
        return d is not null && Directory.Exists(d) ? await StorageProvider.TryGetFolderFromPathAsync(d) : null;
    }

    private void RememberFolder(string? dir, bool save)
    {
        if (string.IsNullOrEmpty(dir)) return;
        if (save) _settings.Files.LastSaveDirectory = dir; else _settings.Files.LastDirectory = dir;
        _settings.Save();
    }

    /// <summary>Open picker; owner parents it to another window (e.g. a dialog) instead of this one.</summary>
    internal async Task<IReadOnlyList<IStorageFile>> PickOpen(FilePickerOpenOptions o, TopLevel? owner = null)
    {
        o.SuggestedStartLocation ??= await StartFolder();
        CrashLog.Trace($"[picker] open: {o.Title}");
        var files = await (owner ?? this).StorageProvider.OpenFilePickerAsync(o);
        CrashLog.Trace($"[picker] closed: {(files.Count > 0 ? files[0].TryGetLocalPath() : "canceled")}");
        if (files.Count > 0) RememberFolder(Path.GetDirectoryName(files[0].TryGetLocalPath()), save: false);
        return files;
    }

    internal async Task<IStorageFile?> PickSave(FilePickerSaveOptions o)
    {
        o.SuggestedStartLocation = await StartFolder(save: true);
        CrashLog.Trace($"[picker] save: {o.Title}");
        var file = await StorageProvider.SaveFilePickerAsync(o);
        CrashLog.Trace($"[picker] closed: {file?.TryGetLocalPath() ?? "canceled"}");
        if (file is not null) RememberFolder(Path.GetDirectoryName(file.TryGetLocalPath()), save: true);
        return file;
    }

    /// <summary>Folder picker; returns the local path, or null if canceled.</summary>
    internal async Task<string?> PickFolder(string title)
    {
        CrashLog.Trace($"[picker] folder: {title}");
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            SuggestedStartLocation = await StartFolder(save: true),
        });
        string? path = folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        CrashLog.Trace($"[picker] closed: {path ?? "canceled"}");
        RememberFolder(path, save: true);
        return path;
    }

    // ---- recent files -----------------------------------------------------

    /// <summary>
    /// Delete while Open Recent is showing removes the pointer-hovered entry, or
    /// the arrow-highlighted one when nothing is hovered. Only the list entry goes.
    /// </summary>
    private bool TryRemoveRecent()
    {
        if (!RecentMenu.IsSubMenuOpen || RecentMenu.ItemsSource is not List<MenuItem> rows) return false;
        int index = rows.FindIndex(r => r.IsPointerOver);
        if (index < 0) index = rows.FindIndex(r => r.IsFocused || r.IsKeyboardFocusWithin);
        if (index < 0 || rows[index].Tag is not string path) return false;

        _settings.RemoveRecent(path);
        _settings.Save();
        CrashLog.Trace($"[recent] removed from list: {path}");
        RebuildRecentMenu();
        StatusText.Text = $"Removed {Path.GetFileName(path)} from recent files";

        // Keep the menu open and move the highlight to the entry that took its place.
        if (RecentMenu.ItemsSource is List<MenuItem> left && left.Count > 0)
        {
            var next = left[Math.Min(index, left.Count - 1)];
            Dispatcher.UIThread.Post(() => next.Focus());
        }
        return true;
    }

    private void RebuildRecentMenu()
    {
        var items = new List<MenuItem>();
        foreach (var path in _settings.Files.RecentFiles)
        {
            // "__" shows a literal underscore; a single one would be taken as the access key.
            var item = new MenuItem { Header = path.Replace("_", "__"), Tag = path };
            ToolTip.SetTip(item, "Press Delete to remove it from this list"); // see TryRemoveRecent
            item.Click += async (_, _) =>
            {
                if (!File.Exists(path))
                {
                    _settings.Files.RecentFiles.Remove(path);
                    _settings.Save();
                    RebuildRecentMenu();
                    MainMenu.Close();
                    CrashLog.Error("OpenRecent", $"file not found: {path}");
                    StatusText.Text = $"{path} is no longer there";
                    ShowPopup("Open Recent", $"{path} is no longer there, so it was removed from Open Recent.");
                    return;
                }

                if (IsSessionPath(path))
                {
                    MainMenu.Close();
                    if (!_projectOpening) await LoadSessionFile(path);
                    return;
                }
                MainMenu.Close(); // before any prompt, so the menu doesn't sit over it
                // Each format opens the way its own menu does; before, only .def was routed
                // and everything else went to the SFF reader.
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".def") { await OpenDefWithTabPrompt(path); return; }
                if (IsSndPath(path)) { await OpenSndFromPath(path); return; }
                if (ext == ".air")
                {
                    if (_airDirty && !await AskToSaveAir()) return;
                    await OpenAirPath(path);
                    return;
                }
                bool opensSff = ext == ".sff";
                if (!await ConfirmDiscard(resolveStandalone: !opensSff)) return;
                if (opensSff && !await ConfirmStandalonePalettesForSff()) return;
                await OpenFileInBackground(path);
                MainMenu.Close();
            };
            items.Add(item);
        }
        RecentMenu.ItemsSource = items;
        RecentMenu.IsEnabled = items.Count > 0;
    }

    // ---- unsaved changes --------------------------------------------------

    private void MarkDirty()
    {
        if (!_undo.Tag(SffKind)) _undo.Untracked(SffKind);
        if (_dirty) return;
        _dirty = true;
        UpdateTitle();
        SyncSaveMenu();
    }

    private void MarkClean()
    {
        _dirty = false;
        _savedPalettes = _file is null ? null : SffPaletteSnapshot.Take(_file);
        _undo.MarkSaved(SffKind);
        UpdateTitle();
        UpdateStatus();
        SyncSaveMenu();
    }

    private const string SffKind = "sff", AirKind = "air", SndKind = "snd";
    /// <summary>Adding or importing an external palette with an SFF open: undoable, but the SFF is unchanged.</summary>
    private const string ExternalPaletteKind = "external-palette";

    /// <summary>After Undo.Clear: the kinds with no unsaved changes are at their save point.</summary>
    private void MarkCleanKindsSaved()
    {
        if (!_dirty) _undo.MarkSaved(SffKind);
        if (!_airDirty) _undo.MarkSaved(AirKind);
        if (!_sndDirty) _undo.MarkSaved(SndKind);
        // Open ACT palettes are cleaned the same way; Clear left their save points unreachable, so they read as dirty
        foreach (var palette in _standalonePalettes)
            if (!palette.Dirty) _undo.MarkSaved(StandalonePaletteKindFor(palette));
    }

    /// <summary>After undo/redo: a file back at its save point is unchanged again; pending edits keep it changed.</summary>
    private void SyncDirtyFromUndo()
    {
        _dirty = _file is not null && (_undo.Differs(SffKind) || (_paintBaseline is not null && PaintSessionHasChanges()));
        _airDirty = _air is not null && _undo.Differs(AirKind);
        _sndDirty = _snd is not null && (_undo.Differs(SndKind) || _soundEditBaseline is not null);
        foreach (var palette in _standalonePalettes)
            palette.Dirty = _undo.Differs(StandalonePaletteKindFor(palette));
        UpdateTitle();
        SyncSaveMenu();
    }


    private void UpdateTitle()
    {
        SyncTabDimming();
        SyncTabHeaders();

        bool anyDirty = _dirty || _airDirty || _sndDirty || HasDirtyExternalPalettes() || HasDirtyStandalonePalettes();
        string? name = _characterName
            ?? (_path is not null ? Path.GetFileName(_path)
                : _airPath is not null ? Path.GetFileName(_airPath)
                : _sndPath is not null ? Path.GetFileName(_sndPath)
                : null);
        Title = (anyDirty ? "* " : "") + (name is null ? "Ikemen Media Editor" : $"{name} - Ikemen Media Editor");
        RebuildProjectTabStrip();
    }

    /// <summary>
    /// The limits live in settings.json rather than a dialog on purpose —
    /// they're tuning knobs, not choices to make per session. Seeding the
    /// file first means the schema is visible even on a fresh install.
    /// </summary>
    private void OnOpenSettingsFile(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(Settings.FilePath)) _settings.Save();
            Process.Start(new ProcessStartInfo(Settings.FilePath) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            CrashLog.Write("OnOpenSettingsFile", ex);
            StatusText.Text = $"Could not open the settings file: {ex.Message}";
        }
    }

    private void OnOpenLogsFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(CrashLog.LogDir);
            Process.Start(new ProcessStartInfo(CrashLog.LogDir) { UseShellExecute = true });
            StatusText.Text = $"Logs: {CrashLog.LogDir}";
        }
        catch (Exception ex)
        {
            CrashLog.Write("OnOpenLogsFolder", ex);
            StatusText.Text = $"Could not open the logs folder: {ex.Message}";
        }
    }

    /// <summary>
    /// A tab's dim state just mirrors whether the file that feeds it is
    /// loaded — dimmed tabs stay selectable, so you can sit on Sounds and
    /// open a .snd from the menu without a detour. Runs from UpdateTitle,
    /// which every open/close flow already calls.
    /// </summary>
    private void SyncTabDimming()
    {
        SetTabDimmed(SpritesTab, _file is null);
        SetTabDimmed(PalettesTab, _file is null && _standalonePalettes.Count == 0);
        SetTabDimmed(AnimationsTab, _air is null);
        SetTabDimmed(SoundsTab, _snd is null);
    }

    private static void SetTabDimmed(TabItem? tab, bool empty)
    {
        if (tab is null) return;
        if (empty) tab.Classes.Add("empty");
        else tab.Classes.Remove("empty");
    }

    /// <summary>
    /// A tab's header carries a '*' while the file that feeds it has unsaved
    /// changes — Sprites follows the .sff, Palettes only its palette tables,
    /// Animations the .air, Sounds the .snd. Runs from UpdateTitle, so every
    /// dirty/clean transition already reaches it.
    /// </summary>
    private void SyncTabHeaders()
    {
        SetTabHeader(SpritesTab, "Sprites", _dirty);
        SetTabHeader(AnimationsTab, "Animations", _airDirty);
        SetTabHeader(PalettesTab, "Palettes", HasDirtySffPalettes() || HasDirtyExternalPalettes() || HasDirtyStandalonePalettes());
        SetTabHeader(SoundsTab, "Sounds", _sndDirty);
    }

    private static void SetTabHeader(TabItem? tab, string name, bool dirty)
    {
        if (tab is null) return;
        tab.Header = dirty ? name + "*" : name;
    }

    /// <summary>Returns false when the user decided not to lose their changes.</summary>
    private async Task<bool> ConfirmDiscard(bool resolveStandalone = true)
    {
        if (!await ResolvePendingPaintBeforeSwitch()) return false;
        if (!await SettleColorsBeforeLeaving()) return false;
        if (resolveStandalone && _file is null && _standalonePalettes.Count > 0
            && !await ResolveStandalonePalettesBeforeOpen()) return false;
        if (!_dirty || _file is null) return true;
        var choice = await Dialogs.AskToSave(this, Path.GetFileName(_path ?? "This file"));
        switch (choice)
        {
            case SaveChoice.Save:
                await SaveSprites(); // finishes the save (or Save As) before checking
                return !_dirty;
            case SaveChoice.Discard: return true;
            default: return false;
        }
    }

    protected override async void OnClosing(WindowClosingEventArgs e)
    {
        try
        {
            // A load, save or multi-selection action is running; closing now could cut a write short.
            if (_busy)
            {
                e.Cancel = true;
                base.OnClosing(e);
                ShowPopup("Exit", "Wait for the current action to finish, then close the window.");
                return;
            }

            _settings.Layout.Maximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                _settings.Layout.WindowWidth = Width;
                _settings.Layout.WindowHeight = Height;
            }
            SavePanelSizes();
            _settings.Save();

            if (_forceClose || !_docs.Any(DocumentHasUnsavedWork))
            {
                _recoveryTimer?.Stop();
                if (!_preserveRecoveryPackage && !RecoveryTestMode && !HasDirtyExternalPalettes())
                    RecoveryStore.DiscardActive();
                RecoveryStore.MarkCleanShutdown();
                base.OnClosing(e);
                // Owned windows close with this one, but a hidden one has no owner; don't re-dock into a closing window.
                CloseFloatingPanels();
                return;
            }

            // The dialog is async, so cancel this attempt and close again once answered.
            e.Cancel = true;
            base.OnClosing(e);
            if (await ConfirmDiscardAllTabs())
            {
                _recoveryTimer?.Stop();
                foreach (var doc in _docs) DiscardRecoveryForTab(doc); // every tab's work was just discarded
                RecoveryStore.MarkCleanShutdown();
                _forceClose = true;
                Close();
            }
        }
        catch (Exception ex)
        {
            await Failed("OnClosing", ex);
        }
    }
}
