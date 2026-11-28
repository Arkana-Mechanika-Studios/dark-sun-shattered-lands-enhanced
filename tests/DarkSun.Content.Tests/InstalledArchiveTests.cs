using DarkSun.Content.Gff;

namespace DarkSun.Content.Tests;

/// <summary>
/// The player's installed archives (DSUN_GAME, or the "game" key of dsun.local.json; only read): every
/// chunk resolves inside its file and every archive writes back byte for byte. Without a game folder
/// the theory has one empty case that passes.
/// </summary>
public sealed class InstalledArchiveTests
{
    public static TheoryData<string> Archives()
    {
        var data = new TheoryData<string>();
        if (GameDirectory.Locate() is { } folder)
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*.GFF").Order(StringComparer.OrdinalIgnoreCase))
            {
                data.Add(path);
            }
        }
        if (data.Count == 0)
        {
            data.Add("");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Archives))]
    public void EveryInstalledArchiveReadsAndComesBackByteForByte(string path)
    {
        if (path.Length == 0)
        {
            return;
        }
        var bytes = File.ReadAllBytes(path);
        var archive = GffArchive.Parse(bytes);
        foreach (var type in archive.Types)
        {
            foreach (var chunk in archive.Chunks(type.Tag))
            {
                Assert.True(archive.Read(chunk).Length == chunk.Length);
            }
        }
        Assert.Equal(bytes, archive.ToBytes());
    }
}
