using System.Globalization;
using Avalonia.Interactivity;
using Sff;

namespace Editor;

public partial class MainWindow
{
    /// <summary>One sprite another tab offers, with its Palette column as that tab's list shows it.</summary>
    private sealed record SpriteImportItem(Sprite Sprite, string PaletteText);

    /// <summary>Other tabs with sprites, in tab order: what Sprites > Import from Project can read from.</summary>
    private List<Document> SpriteImportSources() =>
        _docs.Where(d => !ReferenceEquals(d, _doc) && d.File is { Sprites.Count: > 0 }).ToList();

    /// <summary>
    /// Sprites > Import from Project: copies the checked sprites of another tab after the selected sprite,
    /// in that tab's order. Include palettes copies the palettes they use (v2: under their keys, v1 sources
    /// keyed as a v1 to v2 save would); off, they use this file's palette with the same key, else 1,1
    /// (v1: the previous sprite's). Taken sprite numbers and palette keys ask once (Skip, Keep both,
    /// Overwrite), as does reusing a palette with the same colors. A link to a sprite that is not imported
    /// comes in with its own pixels. One undo step; the imported sprites end up selected.
    /// </summary>
    private async void OnImportSpritesFromProject(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (_file is not { } file) return;
            if (!await ResolvePendingPaintBeforeSwitch() || !await SettlePendingColorAdjust() || !ReferenceEquals(_file, file)) return;
            var docs = SpriteImportSources();
            if (docs.Count == 0) return;

            static string N(int v) => v.ToString(CultureInfo.InvariantCulture);
            var sources = docs.Select(d =>
            {
                var texts = SpritePaletteTexts(d.File!);
                return new ImportSource<SpriteImportItem>(DocumentLabel(d),
                    d.File!.Sprites.Select(s => new SpriteImportItem(s, texts[s])).ToList());
            }).ToList();
            var pick = await Dialogs.PromptImportFromProject(this, "Import Sprites from Project", "sprites", sources,
                ["Group", "Number", "X", "Y", "Palette"],
                i => [N(i.Sprite.Group), N(i.Sprite.Index), N(i.Sprite.AxisX), N(i.Sprite.AxisY), i.PaletteText],
                (i, text) => Matches(i.Sprite, text), "Filter, e.g. 5000 or 5000,10",
                option: "Include palettes", optionTip: "Copies the palettes the sprites use. When off, they use this file's palettes");
            if (pick is null || !ReferenceEquals(_file, file)) return;
            var sourceFile = docs[pick.Source].File!;
            string sourceName = sources[pick.Source].Label;
            bool include = pick.Option;
            bool v1 = SffVersions.IsV1(file.Version);
            string versionName = v1 ? "SFF v1" : $"SFF {file.Version}";

            var skipped = new List<string>();
            void Skip(Sprite s, string why)
            {
                skipped.Add($"Sprite {s.Group},{s.Index} ({why})");
                CrashLog.Error("OnImportSpritesFromProject", $"sprite {s.Group},{s.Index} from {sourceName} skipped: {why}");
            }

            // ---- what can come in at all ------------------------------------------------
            var candidates = new List<Sprite>();
            foreach (var item in pick.Items)
            {
                var s = item.Sprite;
                if (!s.HasPixels) Skip(s, "it has no pixels");
                // 24 and 32-bit sprites need SFF 2.0.1.0 or later
                else if (s.Direct is not null && !SffVersions.SupportsPng(file.Version)) Skip(s, $"true color, which {versionName} cannot store");
                else candidates.Add(s);
            }
            if (candidates.Count == 0)
            {
                StatusText.Text = $"No sprites imported, skipped {skipped.Count} (see errors.log).";
                ShowSkipped("Import Sprites from Project", skipped);
                return;
            }

            // ---- palettes and clashes ---------------------------------------------------
            // A v1 source has no palette keys: use the ones a v1 to v2 save would give
            var convertedKeys = SffVersions.IsV1(sourceFile.Version) ? SffWriter.V1ConvertedKeys(sourceFile) : null;
            (int Group, int Index) KeyOf(Palette p) =>
                convertedKeys is not null && convertedKeys.TryGetValue(p, out var k) ? k : (p.Group, p.Index);
            var embedded = file.Palettes.Where(p => p.Source == PaletteSource.Embedded).ToList();
            List<Palette> sourcePalettes = include
                ? candidates.Where(s => s.Direct is null).Select(s => s.Palette).OfType<Palette>().Distinct().ToList()
                : [];

            // Same colors as a palette in this file (v2 only; v1 palettes have no keys to keep), same key first
            var identical = new Dictionary<Palette, Palette>();
            if (!v1)
                foreach (var p in sourcePalettes)
                {
                    var key = KeyOf(p);
                    if (embedded.Where(t => t.Colors.SequenceEqual(p.Colors))
                            .OrderBy(t => (t.Group, t.Index) == key ? 0 : 1).FirstOrDefault() is { } same)
                        identical[p] = same;
                }

            var spriteKeys = candidates.Select(s => (s.Group, s.Index)).ToList();
            var targetSpriteKeys = file.Sprites.Select(s => (s.Group, s.Index)).ToList();
            var targetPaletteKeys = embedded.Select(p => (p.Group, p.Index)).ToList();
            var spriteClashes = ProjectImport.Clashes(spriteKeys, targetSpriteKeys);
            List<(int Group, int Index)> paletteClashes = v1 ? [] : ProjectImport.Clashes(sourcePalettes.Select(KeyOf).ToList(), targetPaletteKeys);
            var choice = ImportConflictChoice.Skip;
            bool reuse = false;
            if (spriteClashes.Count + paletteClashes.Count + identical.Count > 0)
            {
                if (await Dialogs.PromptSpriteImportConflicts(this,
                        spriteClashes.Select(k => $"{k.Group},{k.Index}").ToList(),
                        paletteClashes.Select(k => $"{k.Group},{k.Index}").ToList(), identical.Count) is not { } answer)
                    return;
                if (!ReferenceEquals(_file, file)) return;
                (choice, reuse) = (answer.Choice, answer.ReuseIdentical);
            }

            // Source palette -> the palette its imported sprites use: a fresh copy, a reused or skipped-to
            // palette of this file, or one whose colors are overwritten
            var paletteFor = new Dictionary<Palette, Palette>();
            var newPalettes = new List<Palette>();
            var paletteOverwrites = new Dictionary<Palette, Rgba[]>(); // this file's palette -> its new colors
            if (v1)
            {
                foreach (var p in sourcePalettes)
                {
                    var copy = new Palette { Colors = (Rgba[])p.Colors.Clone() };
                    paletteFor[p] = copy;
                    newPalettes.Add(copy);
                }
            }
            else
            {
                foreach (var p in sourcePalettes)
                    if (reuse && identical.TryGetValue(p, out var same)) paletteFor[p] = same;
                var toPlan = sourcePalettes.Where(p => !paletteFor.ContainsKey(p)).ToList();
                var paletteSteps = ProjectImport.Plan(toPlan.Select(KeyOf).ToList(), targetPaletteKeys, choice);
                var skippedPalettes = new List<(Palette Source, int Group, int Index)>();
                for (int k = 0; k < toPlan.Count; k++)
                {
                    var p = toPlan[k];
                    var step = paletteSteps[k];
                    switch (step.Kind)
                    {
                        case ProjectImport.StepKind.Add:
                            var copy = new Palette { Group = step.Group, Index = step.Index, Colors = (Rgba[])p.Colors.Clone() };
                            paletteFor[p] = copy;
                            newPalettes.Add(copy);
                            break;
                        case ProjectImport.StepKind.Overwrite:
                            var target = embedded.First(t => t.Group == step.Group && t.Index == step.Index);
                            paletteOverwrites[target] = (Rgba[])p.Colors.Clone();
                            paletteFor[p] = target;
                            break;
                        default:
                            skippedPalettes.Add((p, step.Group, step.Index));
                            break;
                    }
                }
                // Skipped: its sprites use the palette with that key, which a later step may have added
                foreach (var (p, g, i) in skippedPalettes)
                    if ((newPalettes.FirstOrDefault(n => n.Group == g && n.Index == i)
                            ?? embedded.FirstOrDefault(t => t.Group == g && t.Index == i)) is { } kept)
                        paletteFor[p] = kept;
            }

            // A palette's colors once the overwrites are in, read through palette links
            Rgba[] ColorsAfter(Palette p)
            {
                for (var t = p; ; t = t.LinksTo)
                {
                    if (paletteOverwrites.TryGetValue(t, out var colors)) return colors;
                    if (t.LinksTo is null) return t.Colors;
                }
            }

            // ---- sprites -------------------------------------------------------------
            var steps = ProjectImport.Plan(spriteKeys, targetSpriteKeys, choice);
            var order = file.Sprites.ToList();
            int insertAt = _current is { } cur && order.IndexOf(cur) is var ci and >= 0 ? ci + 1 : order.Count;
            var added = new List<(Sprite Sprite, int At)>();
            var overwrites = new List<(Sprite Target, SpriteSnapshot Before, Sprite Fresh)>();
            var made = new List<(Sprite Source, Sprite InFile, Sprite Fresh)>();

            // SFF v1: the palette of the last sprite before this position that stores one (links store none)
            Palette? PreviousPalette(int position)
            {
                for (int i = position - 1; i >= 0; i--)
                    if (order[i].SharesWith is null && order[i].Direct is null) return order[i].Palette;
                return null;
            }

            for (int k = 0; k < candidates.Count; k++)
            {
                var src = candidates[k];
                var step = steps[k];
                if (step.Kind == ProjectImport.StepKind.Skip)
                {
                    Skip(src, step.GroupFull ? "no free number left in its group" : step.Repeated ? "its number repeats in the import" : "number already used");
                    continue;
                }
                var target = step.Kind == ProjectImport.StepKind.Overwrite
                    ? order.First(s => s.Group == step.Group && s.Index == step.Index) : null;

                Palette? palette = null;
                if (src.Direct is null)
                {
                    int position = target is not null ? order.IndexOf(target) : insertAt;
                    if (include)
                    {
                        if (src.Palette is { } sp && paletteFor.TryGetValue(sp, out var mapped)) palette = mapped;
                    }
                    else if (v1)
                    {
                        palette = PreviousPalette(position);
                    }
                    else if (src.Palette is { } own)
                    {
                        var key = KeyOf(own);
                        palette = embedded.FirstOrDefault(t => (t.Group, t.Index) == key)
                            ?? embedded.FirstOrDefault(t => t.Group == 1 && t.Index == 1);
                    }
                    if (palette is null)
                    {
                        Skip(src, include ? "its palette was not imported"
                            : v1 ? "no sprite before it has a palette to use"
                            : "this file has no palette with its key or 1,1");
                        continue;
                    }
                    int needed = src.Indexed is { Length: > 0 } indexes ? indexes.Max(x => (int)x) + 1 : 0;
                    if (needed > ColorsAfter(palette).Length)
                    {
                        Skip(src, $"it uses colors past the end of palette {PaletteDisplayName(file, palette)}");
                        continue;
                    }
                }

                // Indexed and Direct read through a link, so a linked sprite's copy owns its pixels
                var fresh = new Sprite
                {
                    Group = step.Group, Index = step.Index,
                    Width = src.Width, Height = src.Height,
                    AxisX = src.AxisX, AxisY = src.AxisY,
                    Palette = palette,
                    Indexed = src.Indexed?.ToArray(),
                    Direct = src.Direct?.ToArray(),
                    SrcFormat = src.SrcFormat,
                    SrcDepth = src.SrcDepth,
                };
                if (target is not null)
                {
                    overwrites.Add((target, SpriteSnapshot.Of(target), fresh));
                    made.Add((src, target, fresh));
                }
                else
                {
                    order.Insert(insertAt, fresh);
                    added.Add((fresh, insertAt++));
                    made.Add((src, fresh, fresh));
                }
            }

            // Links between imported sprites stay links; a link to a sprite left behind keeps its own pixels
            var inFileOf = made.ToDictionary(m => m.Source, m => m.InFile);
            foreach (var (src, inFile, fresh) in made)
                if (src.SharesWith is { } t && inFileOf.TryGetValue(t, out var linked) && !ReferenceEquals(linked, inFile))
                    fresh.SharesWith = linked;

            // SFF v1 without palettes: the previous sprite may itself be overwritten, so read it in the final order
            if (v1 && !include)
            {
                var freshOf = made.ToDictionary(m => m.InFile, m => m.Fresh);
                Palette? previous = null;
                foreach (var s in order)
                {
                    if (freshOf.TryGetValue(s, out var fresh)) fresh.Palette = previous ?? fresh.Palette;
                    var state = fresh ?? s;
                    if (state.SharesWith is null && state.Direct is null) previous = state.Palette ?? previous;
                }
            }

            if (made.Count == 0)
            {
                StatusText.Text = $"No sprites imported, skipped {skipped.Count} (see errors.log).";
                ShowSkipped("Import Sprites from Project", skipped);
                return;
            }

            // Only palettes an imported sprite ends up using change the file
            var used = made.Select(m => m.Fresh.Palette).OfType<Palette>().ToHashSet();
            newPalettes = newPalettes.Where(used.Contains).ToList();
            paletteOverwrites = paletteOverwrites.Where(o => used.Contains(o.Key)).ToDictionary(o => o.Key, o => o.Value);
            if (!SffVersions.SupportsPaletteAlpha(file.Version)
                && (newPalettes.Any(p => HasPaletteAlpha(p.Colors)) || paletteOverwrites.Values.Any(HasPaletteAlpha)))
            {
                if (!await Dialogs.PromptPaletteAlphaLoss(this, file.Version) || !ReferenceEquals(_file, file)) return;
                foreach (var p in newPalettes) p.Colors = WithoutPaletteAlpha(p.Colors);
                paletteOverwrites = paletteOverwrites.ToDictionary(o => o.Key, o => WithoutPaletteAlpha(o.Value));
            }

            var after = overwrites.Select(o => (o.Target, After: SpriteSnapshot.Of(o.Fresh) with { Dirty = true })).ToList();
            var addedStates = added.Select(a => (a.Sprite, State: SpriteSnapshot.Of(a.Sprite))).ToList();
            var paletteStates = paletteOverwrites.Keys.Select(p => (Palette: p, State: PaletteLinkState.Capture(p))).ToList();
            void ApplyOverwrites()
            {
                foreach (var (target, colors) in paletteOverwrites)
                {
                    target.LinksTo = null; // first, or Colors would write through to the link target
                    target.Colors = colors.ToArray();
                }
                foreach (var (target, state) in after) RestoreSpriteSnapshot(target, state);
            }
            void RevertOverwrites()
            {
                foreach (var (target, state, _) in overwrites) RestoreSpriteSnapshot(target, state);
                foreach (var (target, state) in paletteStates) state.Restore(target);
            }

            // Overwrites are tried out first, so both checks see the file as it would end up
            var lostBefore = v1 ? SffWriter.V1LinksLosingPalette(file.Sprites).ToHashSet() : null;
            var shortened = paletteStates.Where(p => paletteOverwrites[p.Palette].Length < p.State.Colors.Length)
                .Select(p => p.Palette).ToHashSet();
            bool UsesShortened(Palette? p)
            {
                for (; p is not null; p = p.LinksTo) if (shortened.Contains(p)) return true;
                return false;
            }
            List<Sprite> tooHigh;
            ApplyOverwrites();
            try
            {
                if (RefuseV1PaletteLoss(order, "Import", lostBefore)) return;
                tooHigh = order.Where(s => UsesShortened(s.Palette)
                    && (s.Indexed is { } pixels ? pixels.Any(x => x >= s.Palette!.Colors.Length) : s.DecodeError is not null)).ToList();
            }
            finally { RevertOverwrites(); }
            if (tooHigh.Count > 0)
            {
                string names = string.Join(", ", tooHigh.Take(8).Select(s => $"{s.Group},{s.Index}"))
                    + (tooHigh.Count > 8 ? $", and {tooHigh.Count - 8} more" : "");
                CrashLog.Error("OnImportSpritesFromProject", $"refused: overwritten palettes would be too short for sprites, or they are undecoded: {names}");
                await Dialogs.ShowError(this, "Import Sprites from Project",
                    $"Overwriting would shorten palettes that sprites in this file use. These sprites need more colors or could not be checked: {names}.\n\nNothing was imported.");
                return;
            }

            var imported = made.Select(m => m.InFile).ToList();
            var before = _current;
            Edit(imported.Count == 1 ? "import sprite" : $"import {imported.Count} sprites",
                () =>
                {
                    foreach (var p in newPalettes) file.EnsurePalette(p);
                    foreach (var (sprite, at) in added) file.Insert(at, sprite);
                    // Undo unlinks sprites as it removes them, so redo needs their links put back
                    foreach (var (sprite, state) in addedStates) RestoreSpriteSnapshot(sprite, state);
                    ApplyOverwrites();
                    foreach (var target in paletteOverwrites.Keys) RetargetPaletteEditor(target, target);
                    _current = imported[^1];
                },
                () =>
                {
                    RevertOverwrites();
                    foreach (var (sprite, _) in added) file.Remove(sprite);
                    foreach (var target in paletteOverwrites.Keys) RetargetPaletteEditor(target, target);
                    foreach (var p in newPalettes) file.Palettes.Remove(p);
                    _current = before;
                });
            MarkDirty();

            var rows = imported.Select(s => _visible.IndexOf(file.PositionOf(s))).Where(r => r >= 0).ToList();
            ApplySpriteRowSelection(rows, suppressEvents: true);

            string summary = imported.Count == 1 ? "Imported 1 sprite" : $"Imported {imported.Count} sprites";
            summary += $" from {sourceName}";
            if (overwrites.Count > 0) summary += $", replacing {Plural(overwrites.Count, "existing sprite", "existing sprites")}";
            if (newPalettes.Count > 0) summary += $", adding {Plural(newPalettes.Count, "palette", "palettes")}";
            if (paletteOverwrites.Count > 0) summary += $", overwriting {Plural(paletteOverwrites.Count, "palette", "palettes")}";
            if (skipped.Count > 0) summary += $", skipped {skipped.Count} (see errors.log)";
            StatusText.Text = summary + ".";
            CrashLog.Trace($"[sprites] imported {imported.Count} from {sourceName} ({choice}, palettes {(include ? "included" : "not included")}, reuse {reuse})");
            ShowSkipped("Import Sprites from Project", skipped);
        }
        catch (Exception ex)
        {
            await Failed("OnImportSpritesFromProject", ex);
        }
    }
}
