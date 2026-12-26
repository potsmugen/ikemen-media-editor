using Sff;
using Xunit;

namespace IkemenMediaEditor.Tests;

public class PaletteUsageTests
{
    private static Palette Pal(int group, int index, int colors = 4, Palette? linksTo = null) => new()
    {
        Group = group, Index = index, LinksTo = linksTo,
        Colors = Enumerable.Range(0, colors).Select(i => new Rgba((byte)i, 0, 0, 255)).ToArray(),
    };

    private static Sprite Spr(Palette? palette, params byte[] pixels) =>
        new() { Width = pixels.Length, Height = 1, Indexed = pixels, Palette = palette };

    private static SffFile File(SffVersion version, List<Palette> palettes, params Sprite[] sprites) =>
        new() { Version = version, Palettes = palettes, Sprites = [.. sprites] };

    [Fact]
    public void ListsIndexesNoSpriteUsesButNeverTheMask()
    {
        var p = Pal(0, 0);
        var entry = Assert.Single(PaletteUsage.Find(File(SffVersions.V2, [p], Spr(p, 1), Spr(p, 3))));

        Assert.True(entry.Checked);
        Assert.Equal([2], entry.Unused);
    }

    /// <summary>Each value is one slot's color; the sprite uses only index 1</summary>
    [Theory]
    [InlineData(new byte[] { 0, 9, 5, 7, 7, 6, 7 }, new[] { 2, 5 }, new[] { 3, 4, 6 })] // anywhere in the palette
    [InlineData(new byte[] { 0, 9, 7, 7 }, new int[0], new[] { 2, 3 })] // only padding is unused
    [InlineData(new byte[] { 0, 9, 5, 5, 6, 6 }, new[] { 2, 3, 4, 5 }, new int[0])] // a tie is no padding
    [InlineData(new byte[] { 0, 7, 5, 6, 7 }, new[] { 2, 3, 4 }, new int[0])] // the used slot doesn't count as a repeat
    public void PaddingIsTheUnusedColorThatRepeatsMost(byte[] slots, int[] unused, int[] padding)
    {
        var p = new Palette { Colors = slots.Select(v => new Rgba(v, v, v, 255)).ToArray() };
        var entry = Assert.Single(PaletteUsage.Find(File(SffVersions.V2, [p], Spr(p, 1))));

        Assert.Equal(unused, entry.Unused);
        Assert.Equal(padding, entry.Padding);
    }

    [Fact]
    public void PalettesLinkedTogetherAreOneEntry()
    {
        var p = Pal(0, 0);
        var link = Pal(0, 1, linksTo: p);
        var file = File(SffVersions.V2, [p, link], Spr(p, 1), Spr(link, 2));

        var entry = Assert.Single(PaletteUsage.Find(file));
        Assert.Equal([link], entry.Linked);
        Assert.Equal([3], entry.Unused);
        Assert.Same(p, PaletteUsage.Of(file, link)!.Palette);
    }

    [Fact]
    public void ALinkedSpriteCountsTowardItsOwnPalette()
    {
        var a = Pal(0, 0);
        var b = Pal(0, 1);
        var owner = Spr(a, 1);
        var borrower = new Sprite { Palette = b, SharesWith = owner };

        var entries = PaletteUsage.Find(File(SffVersions.V2, [a, b], owner, borrower));
        Assert.Equal([2, 3], entries[0].Unused);
        Assert.Equal([2, 3], entries[1].Unused);
    }

    [Fact]
    public void GroupOnePalettesAlsoCountTheSpritesOfOneOne()
    {
        var main = Pal(1, 1);
        var alt = Pal(1, 2);
        var other = Pal(2, 0);
        var entries = PaletteUsage.Find(File(SffVersions.V2, [main, alt, other], Spr(main, 1), Spr(alt, 2)));

        Assert.Equal([2, 3], entries[0].Unused);
        Assert.False(entries[0].CountsMainSprites);
        Assert.Equal([3], entries[1].Unused);
        Assert.True(entries[1].CountsMainSprites);
        Assert.False(entries[2].Checked);
        Assert.Empty(entries[2].Unused);
    }

    [Fact]
    public void GroupOneIsNotCheckedWhenOneOneHasNoSprites()
    {
        var entries = PaletteUsage.Find(File(SffVersions.V2, [Pal(1, 1), Pal(1, 2)]));

        Assert.All(entries, e => Assert.False(e.Checked || e.CountsMainSprites));
    }

    [Fact]
    public void SffV1IgnoresPaletteKeys()
    {
        var main = Pal(1, 1);
        var entries = PaletteUsage.Find(File(SffVersions.V1, [main, Pal(1, 2)], Spr(main, 1)));

        Assert.False(entries[1].Checked);
    }

    [Fact]
    public void UndecodedSpritesAreReported()
    {
        var a = Pal(0, 0);
        var b = Pal(0, 1);
        var badA = new Sprite { Palette = a, DecodeError = "bad" };
        var badB = new Sprite { Palette = b, DecodeError = "bad" };
        var entries = PaletteUsage.Find(File(SffVersions.V2, [a, b], Spr(a, 1), badA, badB));

        Assert.Equal([2, 3], entries[0].Unused);
        Assert.Equal([badA], entries[0].Undecoded);
        Assert.False(entries[1].Checked);
        Assert.Equal([badB], entries[1].Undecoded);
    }

    [Fact]
    public void ExternalPalettesCountTheSpritesOfOneOneInV2()
    {
        var other = Pal(0, 0);
        var main = Pal(1, 1);
        var act = Pal(0, 0);
        act.Source = PaletteSource.External;
        act.SourcePath = "a.act";
        var file = File(SffVersions.V2, [other, main, act], Spr(other, 1), Spr(main, 2));

        var entry = PaletteUsage.Of(file, act)!;
        Assert.Equal([1, 3], entry.Unused);
        Assert.True(entry.CountsMainSprites);
    }

    [Fact]
    public void ExternalPalettesCountTheSpritesOnZeroZerosPaletteInV1()
    {
        var portrait = Pal(0, 0);
        var body = Pal(0, 0);
        var act = Pal(0, 0);
        act.Source = PaletteSource.External;
        act.SourcePath = "a.act";
        var big = Spr(portrait, 1);
        big.Group = 9000;
        var stance = Spr(body, 2);
        var next = Spr(body, 3);
        next.Index = 1;

        var entry = PaletteUsage.Of(File(SffVersions.V1, [portrait, body, act], big, stance, next), act)!;
        Assert.Equal([1], entry.Unused);
        Assert.True(entry.CountsMainSprites);
    }

    [Fact]
    public void TempPalettesAreNotChecked()
    {
        var main = Pal(1, 1);
        var temp = Pal(0, 0);
        temp.Source = PaletteSource.External;

        Assert.False(PaletteUsage.Of(File(SffVersions.V2, [main, temp], Spr(main, 1)), temp)!.Checked);
        Assert.False(PaletteUsage.Of(File(SffVersions.V1, [main, temp], Spr(main, 1)), temp)!.Checked);
    }

    [Fact]
    public void ExternalPalettesAreNotCheckedWithoutMainSprites()
    {
        var act = Pal(0, 0);
        act.Source = PaletteSource.External;
        act.SourcePath = "a.act";

        Assert.False(PaletteUsage.Of(File(SffVersions.V1, [act]), act)!.Checked);
        Assert.False(PaletteUsage.Of(File(SffVersions.V2, [act]), act)!.Checked);
    }
}
