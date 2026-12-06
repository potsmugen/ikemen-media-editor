using System.Text;
using Sff;
using Snd;
using Xunit;

namespace IkemenMediaEditor.Tests;

/// <summary>The editor's tag in header space no engine reads, and text other tools left there</summary>
public class HeaderTextTests
{
    private const string Tag = "Ikemen Media Editor build test";

    private static byte[] SavedSff(SffVersion version, string? tag)
    {
        var pal = new Palette { Group = 1, Index = 1, Colors = Enumerable.Range(0, 256).Select(i => new Rgba((byte)i, 0, 0, 255)).ToArray() };
        var f = new SffFile { Version = version, CompatVersion = version, Palettes = [pal] };
        f.Sprites.Add(new Sprite { Group = 0, Index = 0, Width = 2, Height = 2, Palette = pal, Indexed = [0, 1, 2, 3], PixelsDirty = true });
        string tmp = Path.Combine(Path.GetTempPath(), $"header-text-{Guid.NewGuid():N}.sff");
        try
        {
            f.Save(tmp, version, tag: tag);
            return File.ReadAllBytes(tmp);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    [Theory]
    [InlineData(1, 36)]
    [InlineData(2, 76)]
    public void SffTagIsWrittenAndReadBack(int hi, int at)
    {
        var version = hi == 1 ? SffVersions.V1 : SffVersions.V2;
        var b = SavedSff(version, Tag);
        Assert.Equal(Tag, Encoding.ASCII.GetString(b, at, Tag.Length));
        Assert.Equal(0, b[at + Tag.Length]);
        Assert.Equal(Tag, SffReader.Decode(b).HeaderTextOnLoad);

        var plain = SavedSff(version, null);
        Assert.True(plain[at..512].All(x => x == 0));
        Assert.Null(SffReader.Decode(plain).HeaderTextOnLoad);
    }

    [Fact]
    public void OtherToolsTextIsReadUpToTheFirstZero()
    {
        var b = SavedSff(SffVersions.V2, null);
        Encoding.ASCII.GetBytes("Powered by\nSome Tool").CopyTo(b, 76);
        Assert.Equal("Powered by\nSome Tool", SffReader.Decode(b).HeaderTextOnLoad);
    }

    [Fact]
    public void LongTagIsCutToLeaveAClosingZero()
    {
        var b = SavedSff(SffVersions.V2, new string('x', 1000));
        Assert.Equal(new string('x', 435), SffReader.Decode(b).HeaderTextOnLoad);
        Assert.Equal(0, b[511]);
    }

    [Fact]
    public void SndTagIsWrittenAndReadBack()
    {
        var f = new SndFile();
        f.Sounds.Add(new SoundEntry { Group = 0, Index = 0, Data = [1, 2, 3, 4] });
        string tmp = Path.Combine(Path.GetTempPath(), $"header-text-{Guid.NewGuid():N}.snd");
        try
        {
            f.Save(tmp, Tag);
            var b = File.ReadAllBytes(tmp);
            Assert.Equal(Tag, Encoding.ASCII.GetString(b, 24, Tag.Length));
            Assert.Equal(Tag, SndFile.Open(tmp).HeaderTextOnLoad);

            f.Save(tmp);
            Assert.True(File.ReadAllBytes(tmp)[24..512].All(x => x == 0));
            Assert.Null(SndFile.Open(tmp).HeaderTextOnLoad);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
