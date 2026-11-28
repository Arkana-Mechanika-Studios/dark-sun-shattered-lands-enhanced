using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;

namespace DarkSun.Content.Tests;

public sealed class PaletteTests
{
    [Fact]
    public void PalettesReadThreeSixBitValuesPerColour()
    {
        var bytes = new byte[Palette.Size];
        bytes[3] = 63;
        bytes[4] = 1;
        bytes[5] = 2;
        var palette = Palette.Read(bytes);
        Assert.Equal(new VgaColor(63, 1, 2), palette[1]);
        Assert.Equal(bytes, palette.ToBytes());
    }

    [Fact]
    public void ValuesAboveTheVgaRangeAreRejected()
    {
        var bytes = new byte[Palette.Size];
        bytes[0] = 64;
        Assert.Throws<InvalidDataException>(() => Palette.Read(bytes));
        Assert.Throws<InvalidDataException>(() => Palette.Read(new byte[10]));
    }

    /// <summary>Every "PAL " and CPAL chunk of the player's installed archives (only read) reads and comes back.</summary>
    [Fact]
    public void EveryInstalledPaletteReadsAndComesBack()
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return;
        }
        var seen = 0;
        foreach (var path in Directory.EnumerateFiles(folder, "*.GFF"))
        {
            var archive = GffArchive.Parse(File.ReadAllBytes(path));
            foreach (var chunk in archive.Chunks(Palette.PaletteType).Concat(archive.Chunks(Palette.StillPaletteType)))
            {
                var bytes = archive.Read(chunk).ToArray();
                Assert.Equal(bytes, Palette.Read(bytes).ToBytes());
                seen++;
            }
        }
        Assert.True(seen > 0, "no palette found in the installed archives");
    }
}
