using DarkSun.Content.Gff;

namespace DarkSun.Content;

/// <summary>
/// The one reader of the player's game folder (and of the active mods over it, <see cref="GameMods"/>): file names, the region files' name, and the bytes of the files (read only, opened so that another process that holds a
/// file, such as an emulator running the game from the same folder, cannot fail the read). Everything that needs a file of the game goes through here.
/// </summary>
public static class GameFiles
{
    /// <summary>The game's executable (its tables and the interface text are read from it).</summary>
    public const string ExecutableName = "DSUN.EXE";

    /// <summary>The file of a region, e.g. RGN02.GFF.</summary>
    public static string RegionFileName(int region) => $"RGN{region:X2}.GFF";

    /// <summary>The bytes of a file, opened with every kind of sharing; throws when the file is missing.</summary>
    public static byte[] ReadFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>The bytes of a file, or null when it does not exist.</summary>
    public static byte[]? TryReadFile(string path) => File.Exists(path) ? ReadFile(path) : null;

    /// <summary>The bytes of a file of the game folder, as the active mods (<see cref="GameMods"/>) change it.</summary>
    public static byte[] Read(string folder, string name) => GameMods.Read(folder, name);

    /// <summary>The bytes of a file of the game folder (with the active mods), or null when neither the folder nor a mod has it.</summary>
    public static byte[]? TryRead(string folder, string name) => Exists(folder, name) ? Read(folder, name) : null;

    /// <summary>Whether the game folder or an active mod has the file.</summary>
    public static bool Exists(string folder, string name) => GameMods.Exists(folder, name);

    /// <summary>A GFF archive of the game folder (the file must exist).</summary>
    public static GffArchive Open(string folder, string name) => GffArchive.Parse(Read(folder, name));

    /// <summary>A GFF archive of the game folder, or null when the folder does not have the file.</summary>
    public static GffArchive? TryOpen(string folder, string name) => Exists(folder, name) ? Open(folder, name) : null;

    /// <summary>A region's archive, or null when the game folder has no file for it.</summary>
    public static GffArchive? TryOpenRegion(string folder, int region) => TryOpen(folder, RegionFileName(region));

    private static readonly object ExecutableLock = new();
    private static (string Path, DateTime Written, long Length, byte[] Bytes)? lastExecutable;

    /// <summary>
    /// The bytes of the folder's DSUN.EXE, read once and kept while the file is unchanged (a session reads it for the sound tables, the creation tables and the world's tables).
    /// The bytes must not be modified by the caller.
    /// </summary>
    public static byte[] ReadExecutable(string folder) => TryReadExecutable(folder) ?? throw new FileNotFoundException("The game folder has no " + ExecutableName, Path.Combine(folder, ExecutableName));

    /// <summary>The same as <see cref="ReadExecutable"/>, or null when the folder has no DSUN.EXE.</summary>
    public static byte[]? TryReadExecutable(string folder)
    {
        var path = Path.GetFullPath(GameMods.PathOf(folder, ExecutableName));
        var info = new FileInfo(path);
        if (!info.Exists)
        {
            return null;
        }
        lock (ExecutableLock)
        {
            if (lastExecutable is { } known && known.Path == path && known.Written == info.LastWriteTimeUtc && known.Length == info.Length)
            {
                return known.Bytes;
            }
            var bytes = ReadFile(path);
            lastExecutable = (path, info.LastWriteTimeUtc, info.Length, bytes);
            return bytes;
        }
    }
}
