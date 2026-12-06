using System.Buffers.Binary;

namespace Sff;

/// <summary>
/// Writes SFF v1: a 512-byte header followed by a linked list of 32-byte
/// subheaders, each carrying a PCX image. Palettes travel inside the PCX, and
/// subheader flags let sprites reuse the preceding palette.
/// </summary>
internal static class SffV1Writer
{
    private const int HeaderSize = 512;
    private const int SubHeaderSize = 32;

    /// <param name="keepSourceBytes">Plain saves: a PCX read from a v1 file is written back as read while
    /// it still decodes to the same sprite. Off for Save Like SprMaker 0.97, which re-encodes like the tool.</param>
    /// <param name="linkPalettes">Plain saves: a link whose palette is the previous sprite's (not its
    /// target's, or flagged as read) gets the same-palette flag. Off for Save Like SprMaker 0.97.</param>
    /// <param name="tag">Plain saves: text for header bytes 36-511, which no engine reads; null for Save Like SprMaker 0.97</param>
    public static void Save(SffFile f, string path, bool clamp = false, bool linkDuplicatePalettes = false, bool usePreviousPalette = false, List<SprMakerEvent>? events = null, bool keepSourceBytes = false, bool linkPalettes = false, string? tag = null)
    {
        var unsupported = Unsupported(f, 5);
        if (unsupported.Count > 0)
            throw new NotSupportedException(
                "SFF v1 holds 8-bit sprites only, but these are true color or undecoded: "
                + string.Join(", ", unsupported) + ". Save as SFF 2.0.1.0 instead.");

        var body = new MemoryStream();
        var offsets = new int[f.Sprites.Count];
        var linkTo = SffWriter.LinkTargets(f.Sprites);

        // Two passes: lay the subfiles out, then fill in the next pointers once
        // every offset is known.
        var payloads = new byte[f.Sprites.Count][];
        var samePalettes = new bool[f.Sprites.Count];
        Palette? previousPalette = null;
        Sprite? previousSprite = null;

        for (int i = 0; i < f.Sprites.Count; i++)
        {
            var s = f.Sprites[i];
            if (linkTo[i] >= 0)
            {
                samePalettes[i] = previousPalette is not null
                    && (usePreviousPalette || (linkPalettes && LinkUsesPrevious(s, f.Sprites[linkTo[i]], previousPalette)));
                payloads[i] = [];
                continue;
            }

            var pal = s.Palette ?? new Palette { Colors = [] };
            bool samePalette = previousPalette is not null
                && (usePreviousPalette || ReferenceEquals(pal, previousPalette));
            if (linkDuplicatePalettes && previousPalette is not null)
                samePalette |= PcxWriter.SameRgbPalette(pal.Colors, previousPalette.Colors);
            samePalettes[i] = samePalette;
            if (samePalette && events is not null && previousSprite is not null)
                events.Add(new SprMakerEvent(SprMakerEventKind.PaletteReused,
                    s.Group, s.Index, previousSprite.Group, previousSprite.Index));
            payloads[i] = keepSourceBytes && KeepsSource(s, pal, samePalette)
                ? s.SourceData!
                : PcxWriter.Encode(s.Indexed!, s.Width, s.Height, pal.Colors, !samePalette);
            previousPalette = pal;
            previousSprite = s;
        }

        int offset = HeaderSize;
        for (int i = 0; i < f.Sprites.Count; i++)
        {
            offsets[i] = offset;
            offset += SubHeaderSize + payloads[i].Length;
        }

        for (int i = 0; i < f.Sprites.Count; i++)
        {
            var s = f.Sprites[i];
            var n = new byte[SubHeaderSize];
            bool last = i == f.Sprites.Count - 1;

            // The last one points at the end of the file, as SprMaker 0.97 writes it.
            BinaryPrimitives.WriteUInt32LittleEndian(n, last ? (uint)offset : (uint)offsets[i + 1]);
            BinaryPrimitives.WriteUInt32LittleEndian(n.AsSpan(4), (uint)payloads[i].Length);
            BinaryPrimitives.WriteInt16LittleEndian(n.AsSpan(8), SffWriter.S16(s.AxisX, clamp));
            BinaryPrimitives.WriteInt16LittleEndian(n.AsSpan(10), SffWriter.S16(s.AxisY, clamp));
            BinaryPrimitives.WriteUInt16LittleEndian(n.AsSpan(12), SffWriter.U16(s.Group, clamp));
            BinaryPrimitives.WriteUInt16LittleEndian(n.AsSpan(14), SffWriter.U16(s.Index, clamp));
            if (linkTo[i] >= 0)
                BinaryPrimitives.WriteUInt16LittleEndian(n.AsSpan(16), (ushort)linkTo[i]);

            n[18] = (byte)(samePalettes[i] ? 1 : 0);

            body.Write(n);
            body.Write(payloads[i]);
        }

        var header = new byte[HeaderSize];
        SffReader.Signature.CopyTo(header);
        header[12] = 0; header[13] = 1; header[14] = 0; header[15] = 1; // version 1.0.1.0
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(16), (uint)CountGroups(f, clamp));
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(20), (uint)f.Sprites.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(24), HeaderSize);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), SubHeaderSize);
        // SprMaker 0.97's palette type, which no engine reads: 1 Shared for its shared mode, else 0
        // Individual, which is what a plain save writes (own palettes, flagged only on an exact repeat).
        header[32] = (byte)(usePreviousPalette ? 1 : 0);
        // Bytes 36-511: the tag on a plain save, else zero, as SprMaker 0.97 leaves them
        HeaderText.Write(header.AsSpan(36), tag);

        AtomicFile.Write(path, file =>
        {
            file.Write(header);
            body.Position = 0;
            body.CopyTo(file);
        });
    }

    /// <summary>
    /// Whether the PCX read from disk, written with this same-palette flag, reloads as this sprite:
    /// same size and pixels, and its own palette when unflagged. Keeps header fields and leftover
    /// palette bytes that re-encoding would drop.
    /// </summary>
    private static bool KeepsSource(Sprite s, Palette pal, bool samePalette)
    {
        if (s.SharesWith is not null || s.PixelsDirty || s.SrcFormat != SpriteFormat.Pcx
            || s.SourceData is not { Length: > 0 } source || s.Indexed is not { } pixels) return false;
        Pcx.Image img;
        try { img = Pcx.Decode(source, samePalette); }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException)
        {
            return false; // a changed flag moves where pixel data ends; re-encoding is the answer, not an error
        }
        return img.Width == s.Width && img.Height == s.Height && img.Indices.AsSpan().SequenceEqual(pixels)
            && (samePalette || img.Palette is { } own && PcxWriter.SameRgbPalette(own, pal.Colors));
    }

    /// <summary>A link reads its target's palette unless flagged; flag it when its palette is the previous one
    /// and not the target's, or was flagged as read, so links keep their bytes when colors match both.</summary>
    private static bool LinkUsesPrevious(Sprite link, Sprite target, Palette previous) =>
        link.Palette is { } own && SameColors(own, previous) && (link.V1LinkFlag || !SameColors(own, target.Palette));

    private static bool SameColors(Palette a, Palette? b) =>
        b is not null && (ReferenceEquals(a, b) || PcxWriter.SameRgbPalette(a.Colors, b.Colors));

    /// <summary>Up to <paramref name="max"/> linked sprites whose palette a plain v1 save can't keep (neither
    /// the target's nor the previous sprite's); they reload with the target's. As "group,index".</summary>
    public static List<string> LinksLosingPalette(IReadOnlyList<Sprite> sprites, int max) =>
        LinksLosingPaletteSprites(sprites, max).Select(s => $"{s.Group},{s.Index}").ToList();

    /// <summary>As LinksLosingPalette, as the sprites themselves, for a save in this order.</summary>
    public static List<Sprite> LinksLosingPaletteSprites(IReadOnlyList<Sprite> sprites, int max)
    {
        var lost = new List<Sprite>();
        var linkTo = SffWriter.LinkTargets(sprites);
        Palette? previous = null;
        for (int i = 0; i < sprites.Count; i++)
        {
            var s = sprites[i];
            if (linkTo[i] < 0) { previous = s.Palette ?? new Palette { Colors = [] }; continue; }
            if (s.Palette is not { } own || SameColors(own, sprites[linkTo[i]].Palette)) continue;
            if (previous is not null && SameColors(own, previous)) continue;
            lost.Add(s);
            if (lost.Count >= max) break;
        }
        return lost;
    }

    /// <summary>Up to <paramref name="max"/> sprites SFF v1 cannot hold (true color or undecoded), as "group,index".</summary>
    internal static List<string> Unsupported(SffFile f, int max) => f.Sprites
        .Where(s => s.SharesWith is null && s.Indexed is null)
        .Select(s => $"{s.Group},{s.Index}")
        .Take(max)
        .ToList();

    private static int CountGroups(SffFile f, bool clamp) => f.Sprites.Select(s => SffWriter.U16(s.Group, clamp)).Distinct().Count();
}
