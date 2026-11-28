using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Presentation;

namespace DarkSun.Host.Headless;

/// <summary>Writes a whole region (tiles, walls, objects; RegionScene) as one PNG.</summary>
internal static class RegionCommand
{
    public static int Run(string archiveName, string output)
    {
        var folder = GameDirectory.Locate() ?? "";
        GffArchive Open(string name) => GameFiles.Open(folder, name);
        var scene = RegionScene.Compose(Open(archiveName), Open("GPLDATA.GFF"), Open("SEGOBJEX.GFF"));
        PngWriter.WriteArgb(output, scene.Canvas.Width, scene.Canvas.Height, scene.Canvas.ToArgb(scene.Palette));
        Console.WriteLine($"{output}: region {scene.Region.Id}, {scene.Canvas.Width}x{scene.Canvas.Height}, "
            + $"{scene.Region.Placements.Count} placements");
        return 0;
    }
}
