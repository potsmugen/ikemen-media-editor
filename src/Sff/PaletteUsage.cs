namespace Sff;

/// <summary>Which color indexes the sprites of each palette draw with.</summary>
public static class PaletteUsage
{
    /// <summary>
    /// One color table's result. Linked holds the palettes that reuse its colors; their sprites count too.
    /// Unused holds the real colors and Padding the blank slots; neither holds index 0, the mask.
    /// With no decoded sprite (Checked false) nothing is known and both are empty.
    /// CountsMainSprites: the character's main sprites were counted too, those of palette 1,1 (SFF v1: of sprite 0,0's palette).
    /// </summary>
    public sealed record Entry(Palette Palette, IReadOnlyList<Palette> Linked, IReadOnlyList<int> Unused,
        IReadOnlyList<int> Padding, IReadOnlyList<Sprite> Undecoded, bool Checked, bool CountsMainSprites);

    /// <summary>The palette that holds the colors: the link target, or the palette itself.</summary>
    public static Palette Root(Palette palette)
    {
        while (palette.LinksTo is { } target) palette = target;
        return palette;
    }

    /// <summary>One entry per color table, in list order.</summary>
    public static List<Entry> Find(SffFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return Find(file, null);
    }

    /// <summary>The entry of the color table this palette uses, or null when it isn't in the file's list.</summary>
    public static Entry? Of(SffFile file, Palette palette)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(palette);
        return Find(file, Root(palette)).FirstOrDefault();
    }

    private static List<Entry> Find(SffFile file, Palette? only)
    {
        var spritesOf = file.Sprites.Where(s => s.Palette is not null).ToLookup(s => Root(s.Palette!));

        // A character's alternate palettes (group 1, or palette files) take the place of its main one in game
        // SFF v1 palettes have no keys, so there sprite 0,0 tells which one is the main palette
        bool v1 = SffVersions.IsV1(file.Version);
        var main = v1
            ? file.Sprites.FirstOrDefault(s => s.Group == 0 && s.Index == 0)?.Palette
            : file.Palettes.FirstOrDefault(p => p.Source == PaletteSource.Embedded && p.Group == 1 && p.Index == 1);
        // Temp palettes (external with no file yet) aren't part of a character, so they count nothing
        bool IsAlternate(Palette p) => p.Source == PaletteSource.External ? p.SourcePath is not null : !v1 && p.IsCharacterPalette;
        var mainRoot = main is null ? null : Root(main);

        var masks = new Dictionary<byte[], bool[]>(ReferenceEqualityComparer.Instance);
        var entries = new List<Entry>();
        foreach (var palette in file.Palettes)
        {
            if (palette.LinksTo is not null || (only is not null && !ReferenceEquals(palette, only))) continue;
            var linked = file.Palettes.Where(p => !ReferenceEquals(p, palette) && ReferenceEquals(Root(p), palette)).ToList();
            bool addMain = mainRoot is not null && !ReferenceEquals(mainRoot, palette) && spritesOf[mainRoot].Any()
                && (IsAlternate(palette) || linked.Any(IsAlternate));

            var used = new bool[256];
            var undecoded = new List<Sprite>();
            bool any = false;
            foreach (var sprite in addMain ? spritesOf[palette].Concat(spritesOf[mainRoot!]) : spritesOf[palette])
            {
                if (sprite.Indexed is not { } pixels)
                {
                    if (sprite.Direct is null) undecoded.Add(sprite);
                    continue;
                }
                any = true;
                // Linked sprites share one pixel array, so each is read once
                if (!masks.TryGetValue(pixels, out var mask))
                {
                    masks[pixels] = mask = new bool[256];
                    foreach (byte index in pixels) mask[index] = true;
                }
                for (int i = 0; i < used.Length; i++) used[i] |= mask[i];
            }

            var unused = any
                ? Enumerable.Range(0, Math.Min(palette.Colors.Length, 256)).Where(i => i != Sprite.TransparentIndex && !used[i]).ToList()
                : [];
            var pad = PaddingColor(palette.Colors, unused);
            var padding = unused.Where(i => palette.Colors[i] == pad).ToList();
            entries.Add(new Entry(palette, linked, unused.Except(padding).ToList(), padding, undecoded, any, addMain));
        }
        return entries;
    }

    /// <summary>
    /// The unused color that repeats most, at least twice, or null.
    /// A tie means no color stands out, as in a gradient whose steps each repeat.
    /// </summary>
    private static Rgba? PaddingColor(Rgba[] colors, List<int> unused)
    {
        var top = unused.GroupBy(i => colors[i]).OrderByDescending(g => g.Count()).Take(2).ToList();
        if (top.Count == 0 || top[0].Count() < 2) return null;
        return top.Count > 1 && top[1].Count() == top[0].Count() ? null : top[0].Key;
    }
}
