using System.Buffers.Binary;

namespace Sff;

/// <summary>
/// Writes SFF v2. A sprite nobody has repainted is written back with its original
/// compressed bytes, so re-saving an untouched file reproduces its pixels exactly
/// (a file read from tdata is normalized to ldata on an ordinary save). A node's
/// depth always follows the palette it uses, since the engines link them by depth.
/// Repainted sprites are re-encoded in their destination format (Destination), and so are
/// untouched ones stored in another format when saved with a plan from PlanEncoding. Sprite links and palettes are preserved.
/// Palettes always live in ldata; Save Like SprMaker 2.01 with
/// sprite.decompressonload puts sprite data in tdata with node flag 1.
/// </summary>
public static partial class SffWriter
{
    private record struct Placement(uint Offset, uint Length, SpriteFormat Format, byte Depth, bool InTdata);

    /// <summary>Writes the file in the requested version. clamp: group/number and
    /// axis values that don't fit are clamped to the field's range instead of wrapped.
    /// plan (v2 only, from PlanEncoding for this version) supplies the encodings, including smaller
    /// ones for untouched sprites; without it untouched sprites keep their bytes.
    /// tag: text for the header space no engine reads; null leaves it zero, as SprMaker does</summary>
    public static void Save(SffFile f, string path, SffVersion version, bool clamp = false, EncodingPlan? plan = null, string? tag = null)
    {
        if (version.Hi == 1) { SffV1Writer.Save(f, path, clamp, keepSourceBytes: true, linkPalettes: true, tag: tag); return; }
        Save(f, path, SffVersions.SupportsPng(version), clamp, plan: plan,
            paletteAlpha: SffVersions.SupportsPaletteAlpha(version), tag: tag);
    }

    /// <summary>Linked sprites a v1 save gives their target's palette instead of their own; see SffV1Writer.</summary>
    public static List<string> V1LinksLosingPalette(SffFile f, int max = int.MaxValue) => SffV1Writer.LinksLosingPalette(f.Sprites, max);

    /// <summary>As V1LinksLosingPalette, for the sprites in a given order (e.g. a sort not yet applied).</summary>
    public static List<Sprite> V1LinksLosingPalette(IReadOnlyList<Sprite> order) =>
        SffV1Writer.LinksLosingPaletteSprites(order, int.MaxValue);

    /// <summary>Whether SFF v1 can hold every sprite (all 8-bit and decoded).</summary>
    public static bool FitsV1(SffFile f) => SffV1Writer.Unsupported(f, 1).Count == 0;

    /// <summary>Sprites whose node depth a v2 save writes from their palette instead of the depth read
    /// from the file. MUGEN only links a sprite to its palette when the palette has exactly 1 &lt;&lt; depth
    /// colors, so a stale depth (a palette converted after the sprite was stored) leaves the sprite
    /// unlinked and crashes MUGEN when it draws. Repainted and imported sprites are left out: their
    /// depth comes from the new pixels, so it is part of the edit.</summary>
    public static List<(Sprite Sprite, byte From, byte To)> DepthFixesOnSave(SffFile f) =>
        [.. f.Sprites
            .Where(s => !s.PixelsDirty)
            .Select(s => (Sprite: s, From: s.SrcDepth, To: WrittenDepth(s, s.SrcDepth)))
            .Where(x => x.From != x.To)];

    /// <summary>After a v2 save, takes on the depths written so the session matches the file on disk.</summary>
    public static void ApplyDepthFixes(SffFile f)
    {
        foreach (var (s, _, to) in DepthFixesOnSave(f)) s.SrcDepth = to;
    }

    /// <summary>Links read pointing at a later sprite that a save in the current order still turns
    /// around: each stores the pixels instead, and the rest of its set links back to it.</summary>
    public static List<Sprite> ForwardLinksTurnedOnSave(SffFile f)
    {
        if (f.ForwardLinksOnLoad.Count == 0) return [];
        var linkTo = LinkTargets(f.Sprites);
        var loaded = f.ForwardLinksOnLoad.ToHashSet();
        return [.. f.Sprites.Where((s, i) => loaded.Contains(s) && s.SharesWith is not null && linkTo[i] < 0)];
    }

    /// <summary>Palette links read pointing at a later palette that a save in the current order still
    /// turns around: each stores the colors instead, and the rest of its set links back to it.</summary>
    public static List<Palette> ForwardPaletteLinksTurnedOnSave(SffFile f)
    {
        if (f.ForwardPaletteLinksOnLoad.Count == 0) return [];
        var palettes = WrittenPalettes(f, f.Version.Hi == 1 ? V1ConvertedKeys(f) : null);
        var linkTo = PaletteLinkTargets(palettes);
        var loaded = f.ForwardPaletteLinksOnLoad.ToHashSet();
        return [.. palettes.Where((p, i) => loaded.Contains(p) && p.LinksTo is not null && linkTo[i] < 0)];
    }

    /// <summary>The palettes a v2 save writes, in order. External palette files stay outside the SFF
    /// until a sprite uses them; a converted v1 table is written in key order.</summary>
    private static List<Palette> WrittenPalettes(SffFile f, Dictionary<Palette, (int Group, int Index)>? converted)
    {
        var palettes = f.Palettes.Where(p => p.Source == PaletteSource.Embedded
            || f.Sprites.Any(s => ReferenceEquals(s.Palette, p))).ToList();
        if (converted is null) return palettes;
        (int Group, int Index) Key(Palette p) => converted.TryGetValue(p, out var key) ? key : (p.Group, p.Index);
        return [.. palettes.OrderBy(p => Key(p).Group).ThenBy(p => Key(p).Index)];
    }

    /// <summary>Whether a palette's colors have alpha a save would have to drop: index 0 clear, the rest opaque.</summary>
    private static bool StoresPaletteAlpha(Palette p) =>
        p.Colors.Length > 0 && (p.Colors[0].A != 0 || p.Colors.Skip(1).Any(c => c.A != 255));

    /// <summary>Palettes a save in this version writes without their alpha, for the save prompt.
    /// Empty when the version stores palette alpha.</summary>
    public static List<Palette> PalettesLosingAlphaOnSave(SffFile f, SffVersion version)
    {
        if (SffVersions.SupportsPaletteAlpha(version)) return [];
        var palettes = WrittenPalettes(f, f.Version.Hi == 1 ? V1ConvertedKeys(f) : null);
        return [.. palettes.Where(p => p.LinksTo is null && StoresPaletteAlpha(p))];
    }

    /// <summary>After a save to a version without palette alpha, the session takes on the alpha written
    /// (index 0 clear, the rest opaque), so what is shown matches the file on disk.</summary>
    public static void ApplyPaletteAlphaClean(SffFile f)
    {
        var palettes = WrittenPalettes(f, f.Version.Hi == 1 ? V1ConvertedKeys(f) : null);
        foreach (var p in palettes)
        {
            if (p.LinksTo is not null) continue; // it shows its target's colors, cleaned there
            bool changed = false;
            for (int i = 0; i < p.Colors.Length; i++)
            {
                byte a = i == 0 ? (byte)0 : (byte)255;
                if (p.Colors[i].A == a) continue;
                p.Colors[i] = p.Colors[i] with { A = a };
                changed = true;
            }
            if (changed && p.Source == PaletteSource.External) p.Dirty = true;
        }
    }

    /// <summary>The sprite at the end of a link chain, which holds the pixels.</summary>
    public static Sprite PixelOwner(Sprite s)
    {
        while (s.SharesWith is { } t) s = t;
        return s;
    }

    /// <summary>
    /// Per position: -1 when that sprite stores pixels, else the position it links to. The earliest
    /// sprite of each linked set stores them and the rest link back to it, whatever the model's
    /// direction: Ikemen GO loads a link to a later sprite as blank. A link node carries its target's
    /// format and depth with a zero length, as real files do, rather than the "linked" format id.
    /// </summary>
    internal static int[] LinkTargets(IReadOnlyList<Sprite> sprites)
    {
        var position = new Dictionary<Sprite, int>();
        for (int i = 0; i < sprites.Count; i++) position[sprites[i]] = i;
        var first = new Dictionary<Sprite, int>(); // pixel owner -> earliest position in its set
        var result = new int[sprites.Count];
        for (int i = 0; i < sprites.Count; i++)
        {
            var owner = PixelOwner(sprites[i]);
            if (!position.ContainsKey(owner))
                throw new InvalidDataException($"sprite {i} shares with a sprite that is not in this file");
            if (first.TryGetValue(owner, out int earliest)) result[i] = earliest;
            else { first[owner] = i; result[i] = -1; }
        }
        return result;
    }

    /// <summary>
    /// Per position: -1 when that palette stores colors, else the position it links to. The earliest
    /// palette of each linked set (same chain end, in the file) stores them and the rest link back to
    /// it: Ikemen GO resolves palette links as it reads, so a link to a later palette gets wrong colors.
    /// A palette whose chain ends outside the file is written in full.
    /// </summary>
    internal static int[] PaletteLinkTargets(IReadOnlyList<Palette> palettes)
    {
        var inFile = palettes.ToHashSet();
        var first = new Dictionary<Palette, int>(); // chain end -> earliest position in its set
        var result = new int[palettes.Count];
        for (int i = 0; i < palettes.Count; i++)
        {
            var root = palettes[i];
            while (root.LinksTo is { } next) root = next;
            if (!inFile.Contains(root)) result[i] = -1;
            else if (first.TryGetValue(root, out int earliest)) result[i] = earliest;
            else { first[root] = i; result[i] = -1; }
        }
        return result;
    }

    public static void Save(SffFile f, string path) => Save(f, path, allowPng: true, clamp: false);

    /// <summary>
    /// Save Like SprMaker 2.01: 2.0.1.0, sprites encoded afresh according to
    /// the selected compression options.
    /// </summary>
    internal static void SaveLikeSprMaker2(SffFile f, string path, SprMaker2Options tool, bool clamp) =>
        Save(f, path, allowPng: true, clamp, tool);

    /// <summary>A u16 field: wrapped as before, or clamped to 0..65535.</summary>
    internal static ushort U16(int v, bool clamp) => clamp ? (ushort)Math.Clamp(v, 0, ushort.MaxValue) : unchecked((ushort)v);

    /// <summary>An s16 field: wrapped as before, or clamped to -32768..32767.</summary>
    internal static short S16(int v, bool clamp) => clamp ? (short)Math.Clamp(v, short.MinValue, short.MaxValue) : unchecked((short)v);

    /// <summary>Group a v1 palette gets on conversion to v2 when no sprite uses it,
    /// so there is no sprite group to take.</summary>
    public const int V1ConvertedPaletteGroup = 2;

    /// <summary>v1 → v2 keys for the SFF's own palettes. Sprite 0,0's palette takes 1,1
    /// unless another written palette (an .act) holds it; every other palette takes the
    /// group of the first sprite using it, numbered from 0 upward past taken keys.</summary>
    public static Dictionary<Palette, (int Group, int Index)> V1ConvertedKeys(SffFile f)
    {
        static bool Own(Palette p) => p.Source == PaletteSource.Embedded && p.SourcePath is null;
        var used = f.Sprites.Select(x => x.Palette).ToHashSet();
        var taken = f.Palettes.Where(p => !Own(p) && (p.Source == PaletteSource.Embedded || used.Contains(p)))
            .Select(p => (p.Group, p.Index)).ToHashSet();
        var keys = new Dictionary<Palette, (int, int)>();
        void Assign(Palette p, int group)
        {
            int index = 0;
            while (!taken.Add((group, index))) index++;
            keys[p] = (group, index);
        }

        if (f.Sprites.FirstOrDefault(x => x.Group == 0 && x.Index == 0)?.Palette is { } main
            && Own(main) && taken.Add((1, 1)))
            keys[main] = (1, 1);
        // Sprites that store pixels first; links only carry a palette when nothing else uses it.
        foreach (var s in f.Sprites.Where(x => x.SharesWith is null).Concat(f.Sprites.Where(x => x.SharesWith is not null)))
            if (s.Palette is { } p && Own(p) && !keys.ContainsKey(p)) Assign(p, s.Group);
        foreach (var p in f.Palettes)
            if (Own(p) && !keys.ContainsKey(p)) Assign(p, V1ConvertedPaletteGroup);
        return keys;
    }

    /// <summary>The external palettes a v1 → v2 save would drop (no sprite uses
    /// them), each with its group-1 key: the palette's own index, or the next
    /// free slot on conflict. Only externals a sprite uses occupy group 1 in
    /// that save; the SFF's own palettes take free keys after them (V1ConvertedKeys).</summary>
    public static List<(Palette Palette, int Index)> EmbeddableExternals(SffFile f)
    {
        var referenced = f.Sprites.Select(s => s.Palette).ToHashSet();
        var dropped = f.Palettes
            .Where(p => p.Source == PaletteSource.External && !referenced.Contains(p)).ToList();
        if (dropped.Count == 0) return [];

        var used = f.Palettes
            .Where(p => p.Source == PaletteSource.External && referenced.Contains(p))
            .Select(p => (p.Group, p.Index)).ToHashSet();
        var result = new List<(Palette, int)>(dropped.Count);
        foreach (var p in dropped)
        {
            int index = p.Index;
            while (!used.Add((1, index))) index++;
            result.Add((p, index));
        }
        return result;
    }

    private static void Save(SffFile f, string path, bool allowPng, bool clamp, SprMaker2Options? tool = null,
        EncodingPlan? plan = null, bool paletteAlpha = true, string? tag = null)
    {
        if (plan is not null && (tool is not null || plan.AllowPng != allowPng))
            throw new ArgumentException("the encoding plan was made for another version", nameof(plan));

        // Converting v1 to v2 rekeys the SFF's own palettes (V1ConvertedKeys).
        // v1-internal palettes have no source file; embedded .acts do.
        bool rekey = f.Version.Hi == 1;
        var converted = rekey ? V1ConvertedKeys(f) : null;

        var palettes = WrittenPalettes(f, converted);
        (int Group, int Index) WrittenKey(Palette p) =>
            converted is not null && converted.TryGetValue(p, out var key) ? key : (p.Group, p.Index);
        var palIdx = new Dictionary<Palette, int>();
        for (int i = 0; i < palettes.Count; i++) palIdx[palettes[i]] = i;

        // Links are held as references, so their on-disk positions are worked
        // out here, at the one moment the list order is fixed.
        var linkTo = LinkTargets(f.Sprites);

        var ldata = new MemoryStream();
        var tdata = new MemoryStream();
        var quad = new byte[4]; // reused so the loops below never allocate

        var palLink = PaletteLinkTargets(palettes);

        var palOff = new uint[palettes.Count];
        var palLen = new uint[palettes.Count];
        for (int i = 0; i < palettes.Count; i++)
        {
            if (palLink[i] >= 0) continue;
            palOff[i] = (uint)ldata.Length;
            var colors = palettes[i].Colors;
            for (int c = 0; c < colors.Length; c++)
            {
                // 2.0.0.0 has no palette alpha: engines force index 0 clear and the rest opaque,
                // so that is what gets written (as SprMaker 2.01 does)
                byte a = paletteAlpha ? colors[c].A : c == 0 ? (byte)0 : (byte)255;
                (quad[0], quad[1], quad[2], quad[3]) = (colors[c].R, colors[c].G, colors[c].B, a);
                ldata.Write(quad);
            }
            palLen[i] = (uint)ldata.Length - palOff[i];
        }

        var placed = new Placement?[f.Sprites.Count];

        // Save Like SprMaker 2.01 with sprite.decompressonload stores sprite data
        // in tdata with node flag 1; palettes always stay in ldata. Ordinary
        // saves never use tdata.
        bool toTdata = tool is not null && tool.DecompressOnLoad;

        for (int i = 0; i < f.Sprites.Count; i++)
        {
            if (linkTo[i] >= 0) continue; // resolved once its target has a home
            // The earliest sprite of a linked set stores the pixels, so encode from the one that owns them.
            var s = PixelOwner(f.Sprites[i]);

            // Links borrow their target's bytes with a zero length and carry no
            // flag of their own, so they never touch either block.
            var data = toTdata ? tdata : ldata;
            uint start = (uint)data.Length;
            SpriteFormat fmt;
            byte depth;

            // Save Like SprMaker 2.01 applies the selected compression to every pixel sprite.
            if (plan is not null && plan.Chosen.TryGetValue(s, out var planned))
            {
                data.Write(planned.Bytes);
                (fmt, depth) = (planned.Format, planned.Depth);
            }
            else if (Reuses(s, allowPng) && !(tool is not null && (s.Indexed is not null || s.Direct is not null)))
            {
                data.Write(s.SourceData);
                (fmt, depth) = (s.SrcFormat, s.SrcDepth);
            }
            else if (s.Indexed is not null)
            {
                if (s.Indexed.Length != s.Width * s.Height)
                    throw new InvalidDataException(
                        $"sprite {i} has {s.Indexed.Length} pixels, expected {s.Width * s.Height}");

                int indexedDepth = IndexedDepth(s);
                if (s.Indexed.Any(index => index >= (1 << indexedDepth)))
                    throw new InvalidDataException(
                        $"sprite {i} uses indexes outside its {indexedDepth}-bit palette");
                if (tool is not null)
                    (fmt, depth) = EncodeLikeSprMaker2(data, quad, s, tool, indexedDepth);
                else
                {
                    var enc = EncodeForSave(s, IndexedCandidates(s, indexedDepth, allowPng));
                    data.Write(enc.Bytes);
                    (fmt, depth) = (enc.Format, enc.Depth);
                }
            }
            else if (s.Direct is not null)
            {
                if (!allowPng)
                    throw new NotSupportedException(
                        $"sprite {s.Group},{s.Index} is true color, which SFF 2.0.0.0 cannot store. "
                        + "Save as 2.0.1.0 instead.");
                if (s.Direct.Length != checked(s.Width * s.Height * 4))
                    throw new InvalidDataException(
                        $"sprite {s.Group},{s.Index} has {s.Direct.Length} true-color bytes, expected {s.Width * s.Height * 4}");

                if (tool is null)
                {
                    var enc = EncodeForSave(s, DirectCandidates(s));
                    data.Write(enc.Bytes);
                    (fmt, depth) = (enc.Format, enc.Depth);
                }
                else if (tool.Compress24 == SprMaker2Compress24.None)
                {
                    WriteRawRgb24(data, s.Direct);
                    (fmt, depth) = (SpriteFormat.Raw, 24);
                }
                else if (tool.Compress24 == SprMaker2Compress24.Png24)
                {
                    WriteLengthPrefixed(data, quad, (uint)(s.Width * s.Height * 3), Png.EncodeRgb24(s.Direct, s.Width, s.Height));
                    (fmt, depth) = (SpriteFormat.Png24, 24);
                }
                else if (tool.Compress24 == SprMaker2Compress24.Png32)
                {
                    WriteLengthPrefixed(data, quad, (uint)(s.Width * s.Height * 4), Png.Encode(s.Direct, s.Width, s.Height));
                    (fmt, depth) = (SpriteFormat.Png32, 32);
                }
                else throw new NotSupportedException($"sprite.compress.24 = {tool.Compress24}");
            }
            else throw new InvalidDataException($"sprite {i} has no pixel data to write");

            placed[i] = new Placement(start, (uint)data.Length - start, fmt, depth, toTdata);
        }

        for (int i = 0; i < f.Sprites.Count; i++)
            if (linkTo[i] >= 0) placed[i] = placed[linkTo[i]]!.Value with { Length = 0 };

        uint sprTable = SffReader.HeaderSize;
        uint palTable = sprTable + (uint)(f.Sprites.Count * SffReader.SpriteNodeSize);
        uint ldataStart = palTable + (uint)(palettes.Count * SffReader.PaletteNodeSize);
        uint tdataStart = ldataStart + (uint)ldata.Length;

        var head = new byte[ldataStart];
        SffReader.Signature.CopyTo(head);
        head[15] = 2;                          // version 2.0.0.0
        // Version is the caller's choice, never bumped: below 2.0.1.0, PNG-stored
        // sprites were re-encoded above (the editor asks first), true color throws.
        if (allowPng) head[13] = 1;
        head[27] = 2;              // compat, set as SprMaker 2.01 does: 2.0.1.0 only when a
        // sprite is written as PNG or deeper than 8 bits, else 2.0.0.0
        if (placed.Any(p => p is { } q && (IsPng(q.Format) || q.Depth > 8))) head[25] = 1;
        Put32(head, 36, sprTable);
        Put32(head, 40, (uint)f.Sprites.Count);
        Put32(head, 44, palTable);
        Put32(head, 48, (uint)palettes.Count);
        Put32(head, 52, ldataStart);
        Put32(head, 56, (uint)ldata.Length);
        Put32(head, 60, tdataStart);
        Put32(head, 64, (uint)tdata.Length);
        HeaderText.Write(head.AsSpan(76, SffReader.HeaderSize - 76), tag); // bytes 68-75 are reserved and stay zero

        for (int i = 0; i < f.Sprites.Count; i++)
        {
            var s = f.Sprites[i];
            var pl = placed[i] ?? throw new InvalidDataException($"sprite {i} was never placed");
            int n = (int)sprTable + i * SffReader.SpriteNodeSize;

            Put16(head, n + 0, U16(s.Group, clamp));
            Put16(head, n + 2, U16(s.Index, clamp));
            Put16(head, n + 4, (ushort)s.Width);
            Put16(head, n + 6, (ushort)s.Height);
            Put16(head, n + 8, unchecked((ushort)S16(s.AxisX, clamp)));
            Put16(head, n + 10, unchecked((ushort)S16(s.AxisY, clamp)));
            if (linkTo[i] >= 0) Put16(head, n + 12, (ushort)linkTo[i]);
            byte depth = WrittenDepth(s, pl.Depth);
            // Shortening a palette below what the pixels use would index past it in the engine.
            if (depth < pl.Depth && s.Indexed is { } pixels && pixels.Any(index => index >= (1 << depth)))
                throw new InvalidDataException(
                    $"sprite {s.Group},{s.Index} uses indexes outside its {depth}-bit palette");
            head[n + 14] = (byte)pl.Format;
            head[n + 15] = depth;
            Put32(head, n + 16, pl.Offset);
            Put32(head, n + 20, pl.Length); // zero marks a linked sprite
            if (s.Palette is not null && palIdx.TryGetValue(s.Palette, out int pi))
                Put16(head, n + 24, (ushort)pi);
            else if (depth > 8)
                Put16(head, n + 24, s.TrueColorPaletteField); // as read; engines ignore it
            if (pl.InTdata && pl.Length > 0) Put16(head, n + 26, 1);
        }

        for (int i = 0; i < palettes.Count; i++)
        {
            var p = palettes[i];
            int n = (int)palTable + i * SffReader.PaletteNodeSize;
            Put16(head, n + 0, U16(WrittenKey(p).Group, clamp));
            Put16(head, n + 2, U16(WrittenKey(p).Index, clamp));
            Put16(head, n + 4, (ushort)p.Colors.Length);
            if (palLink[i] is var link and >= 0)
            {
                Put16(head, n + 6, (ushort)link);
                Put32(head, n + 8, palOff[link]); // zero length marks the link
            }
            else
            {
                Put32(head, n + 8, palOff[i]);
                Put32(head, n + 12, palLen[i]);
            }
        }

        AtomicFile.Write(path, file =>
        {
            file.Write(head);
            ldata.Position = 0;
            ldata.CopyTo(file);
            tdata.Position = 0;
            tdata.CopyTo(file);
        });
    }

    /// <summary>
    /// SprMaker 2.01 derives indexed depth from palette length; each depth's
    /// sprite.compress option picks the format. Raw data has no length prefix.
    /// </summary>
    private static (SpriteFormat, byte) EncodeLikeSprMaker2(Stream ldata, byte[] quad, Sprite s,
        SprMaker2Options tool, int indexedDepth)
    {
        var px = s.Indexed!;
        int maxColors = 1 << indexedDepth;
        if (px.Any(index => index >= maxColors))
            throw new InvalidDataException(
                $"sprite {s.Group},{s.Index} uses indexes outside its {indexedDepth}-bit palette");

        if (indexedDepth == 5)
        {
            switch (tool.Compress5)
            {
                case SprMaker2Compress5.None: ldata.Write(px); return (SpriteFormat.Raw, 5);
                case SprMaker2Compress5.Lz5:
                    WriteLengthPrefixed(ldata, quad, (uint)px.Length, Lz5.Encode(px));
                    return (SpriteFormat.Lz5, 5);
                case SprMaker2Compress5.Rle5:
                    WriteLengthPrefixed(ldata, quad, (uint)px.Length, Rle5.Encode(px));
                    return (SpriteFormat.Rle5, 5);
                default: throw new NotSupportedException($"sprite.compress.5 = {tool.Compress5}");
            }
        }

        switch (tool.Compress8)
        {
            case SprMaker2Compress8.None: ldata.Write(px); return (SpriteFormat.Raw, (byte)indexedDepth);
            case SprMaker2Compress8.Rle8:
                WriteLengthPrefixed(ldata, quad, (uint)px.Length, Rle8.Encode(px));
                return (SpriteFormat.Rle8, (byte)indexedDepth);
            default: throw new NotSupportedException($"sprite.compress.8 = {tool.Compress8}");
        }
    }

    private static void WriteRawRgb24(Stream ldata, byte[] bgra)
    {
        var rgb = new byte[checked(bgra.Length / 4 * 3)];
        for (int src = 0, dst = 0; src < bgra.Length; src += 4)
        {
            rgb[dst++] = bgra[src + 2];
            rgb[dst++] = bgra[src + 1];
            rgb[dst++] = bgra[src];
        }
        ldata.Write(rgb);
    }

    private static bool IsPng(SpriteFormat f) => f is SpriteFormat.Png8 or SpriteFormat.Png24 or SpriteFormat.Png32;

    /// <summary>
    /// The depth written for a sprite node. An indexed sprite takes its palette's depth,
    /// because MUGEN links it to the palette only when that has exactly 1 &lt;&lt; depth colors
    /// (SpriteSet_LinkPalette in mugen-unleashed src/sprite.c); an unlinked sprite has
    /// palette -1 and crashes the renderers when drawn. True color, no palette, and an
    /// unsupported color count keep the depth the sprite was stored with.
    /// </summary>
    private static byte WrittenDepth(Sprite s, byte stored)
    {
        if (stored > 8 || s.Palette is not { } palette) return stored;
        int bits = PaletteDepth.BitsForColorCount(palette.Colors.Length);
        return bits is >= 1 and <= 8 ? (byte)bits : stored;
    }

    /// <summary>Whether a sprite's original on-disk bytes are written back as they are. A v1 PCX never is.</summary>
    private static bool Reuses(Sprite s, bool allowPng) =>
        s.SharesWith is null && !s.PixelsDirty && s.SourceData is { Length: > 0 } && s.SrcFormat != SpriteFormat.Pcx
        && (allowPng || !IsPng(s.SrcFormat));

    /// <summary>Indexed sprites still stored as PNG from the original file: saving below 2.0.1.0 re-encodes them.</summary>
    public static int StoredAsPng(SffFile f) =>
        f.Sprites.Count(s => s.SharesWith is null && !s.PixelsDirty && s.SourceData is { Length: > 0 }
            && IsPng(s.SrcFormat) && s.Indexed is not null);

    /// <summary>Compressed payloads are prefixed with their decompressed length.</summary>
    private static void WriteLengthPrefixed(Stream s, byte[] scratch, uint decompressedLength, ReadOnlySpan<byte> body)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(scratch, decompressedLength);
        s.Write(scratch);
        s.Write(body);
    }

    private static void Put16(byte[] b, int off, ushort v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(off), v);
    private static void Put32(byte[] b, int off, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(off), v);
}
