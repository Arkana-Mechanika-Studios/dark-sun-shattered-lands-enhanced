using DarkSun.Content;
using DarkSun.Content.Gff;

namespace DarkSun.Presentation.Tests;

/// <summary>
/// The window templates and control resources of the game's own GUI as <see cref="GuiArt"/> reads them (the character screens' windows 0x34BC, 0x2CEC, 0x34BD,
/// 0x3C8E),. They need the player's RESOURCE.GFF; without it the tests report nothing to check.
/// </summary>
public sealed class CharacterScreenArtTests
{
    private static GuiArt? Art()
    {
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) || !File.Exists(Path.Combine(folder, "GPLDATA.GFF")) || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            return null;
        }
        GffArchive Open(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        return GuiArt.Load(Open("RESOURCE.GFF"), Open("GPLDATA.GFF"), Open("SEGOBJEX.GFF"), Open("RESOURCE.GFF"));
    }

    [Fact]
    public void TheCharacterInventoryWindowListsItsControls()
    {
        if (Art() is not { } art)
        {
            return;
        }
        var window = art.Window(0x34BC)!;
        Assert.Equal((320, 200), (window.Width, window.Height));
        Assert.Equal(89, window.Controls.Count);
        Assert.Contains(window.Controls, c => c is { Tag: "BUTN", Id: 0x2C24, X: 12, Y: 5 });
        // the cell controls 0x2BD0.. are APFM resources whose ids are the control ids
        Assert.Contains(window.Controls, c => c is { Tag: "APFM", Id: 0x2BD0, X: 0x39, Y: 0x3E });
        Assert.Equal((18, 18), (art.Control("APFM", 0x2BD0)!.Width, art.Control("APFM", 0x2BD0)!.Height));
        Assert.Equal("DROP", art.Control("BUTN", 0x33F4)!.Label);
    }

    [Fact]
    public void TheStatisticsWindowHasTheNavigationButtons()
    {
        if (Art() is not { } art)
        {
            return;
        }
        var window = art.Window(0x2CEC)!;
        Assert.Equal((320, 189), (window.Width, window.Height));
        Assert.Contains(window.Controls, c => c is { Tag: "BUTN", Id: 0x283C });
        Assert.Contains(window.Controls, c => c is { Tag: "BUTN", Id: 0x2C28 });
        Assert.Contains(window.Controls, c => c is { Tag: "BUTN", Id: 0x2844 });
    }
}
