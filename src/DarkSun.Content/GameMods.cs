using System.Security.Cryptography;
using DarkSun.Content.Gff;

namespace DarkSun.Content;

/// <summary>One mod: a folder whose files are read instead of (or, for a GFF archive, chunk by chunk over) the game folder's files of the same name.</summary>
/// <param name="Name">the folder's name, as the settings list it</param>
/// <param name="Folder">the folder</param>
/// <param name="Files">the files the mod provides (name in any case, path); the folders inside it and archives that are not GFF archives are left out</param>
public sealed record GameMod(string Name, string Folder, IReadOnlyDictionary<string, string> Files);

/// <summary>
/// The mods the running program plays with: folders beside the program (<c>mods/NAME</c>) whose files are used instead of the player's installed ones. A GFF archive in a mod is merged over the
/// installed archive chunk by chunk (the mod's chunk wins; chunks it lacks come from the installed file, so a mod may hold only the chunks it changes); any other file replaces the installed
/// one whole. Mods later in the list win over earlier ones. Neither the game folder nor the mods are written: a merged archive lives only in memory.
/// With no mod active (the default, and every tool and test that does not activate one) every read is the installed file's, exactly as before mods existed.
/// </summary>
public static class GameMods
{
    /// <summary>The folder of the mods beside the program.</summary>
    public const string FolderName = "mods";

    private static readonly object Lock = new();
    private static readonly Dictionary<string, byte[]> Merged = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The game folder the active mods apply to (reads of any other folder are never modded), or null.</summary>
    public static string? GameFolder { get; private set; }

    /// <summary>The active mods, first to last (the last wins).</summary>
    public static IReadOnlyList<GameMod> Active { get; private set; } = [];

    /// <summary>The default mods folder: <c>mods</c> beside the program.</summary>
    public static string DefaultFolder => Path.Combine(AppContext.BaseDirectory, FolderName);

    /// <summary>The mods a folder holds (its subfolders), by name.</summary>
    public static IReadOnlyList<string> Available(string? modsFolder) =>
        !string.IsNullOrWhiteSpace(modsFolder) && Directory.Exists(modsFolder)
            ? [.. Directory.EnumerateDirectories(modsFolder).Select(Path.GetFileName).OfType<string>().Order(StringComparer.OrdinalIgnoreCase)]
            : [];

    /// <summary>
    /// Plays the game folder with the named mods of <paramref name="modsFolder"/>, in that order. A name whose folder does not exist, and a mod's .GFF file that is not a GFF archive,
    /// is left out and said in <paramref name="problems"/>. An empty list turns mods off.
    /// </summary>
    public static IReadOnlyList<GameMod> Activate(string gameFolder, string? modsFolder, IEnumerable<string> names, out IReadOnlyList<string> problems)
    {
        var mods = new List<GameMod>();
        var said = new List<string>();
        foreach (var name in names.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var folder = string.IsNullOrWhiteSpace(modsFolder) || !IsPlainName(name) ? null : Path.Combine(modsFolder, name);
            if (folder is null || !Directory.Exists(folder))
            {
                said.Add($"mod {name}: no such folder in {modsFolder}; left out");
                continue;
            }
            var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in Directory.EnumerateFiles(folder).Order(StringComparer.OrdinalIgnoreCase))
            {
                var file = Path.GetFileName(path).ToUpperInvariant();
                if (IsArchive(file))
                {
                    try
                    {
                        _ = GffArchive.Parse(GameFiles.ReadFile(path));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
                    {
                        said.Add($"mod {name}: {file} is not a GFF archive the program can read ({e.Message}); left out");
                        continue;
                    }
                }
                files[file] = Path.GetFullPath(path);
            }
            mods.Add(new GameMod(name, Path.GetFullPath(folder), files));
        }
        problems = said;
        lock (Lock)
        {
            Merged.Clear();
            GameFolder = mods.Count == 0 ? null : Path.GetFullPath(gameFolder);
            Active = mods;
        }
        return mods;
    }

    /// <summary>No mod: every read is the installed file's.</summary>
    public static void Deactivate()
    {
        lock (Lock)
        {
            Merged.Clear();
            GameFolder = null;
            Active = [];
        }
    }

    // a mod is a folder straight in the mods folder: no path in its name
    private static bool IsPlainName(string name) =>
        name.Length > 0 && name.IndexOfAny(['/', '\\', ':']) < 0 && name != "." && name != "..";

    private static bool Applies(string folder) =>
        GameFolder is { } game && Active.Count > 0 && string.Equals(Path.GetFullPath(folder), game, StringComparison.OrdinalIgnoreCase);

    private static bool IsArchive(string name) => name.EndsWith(".GFF", StringComparison.OrdinalIgnoreCase);

    /// <summary>The mods' files of that name, first to last (empty when no mod applies to the folder).</summary>
    public static IReadOnlyList<string> Sources(string folder, string name)
    {
        if (!Applies(folder))
        {
            return [];
        }
        return [.. Active.Select(m => m.Files.TryGetValue(name, out var path) ? path : null).OfType<string>()];
    }

    /// <summary>
    /// The file a read of <paramref name="name"/> in the game folder uses when it is a single file (not a merge): the last mod's file of that name for a file that is not a GFF
    /// archive, else the installed file.
    /// </summary>
    public static string PathOf(string folder, string name)
    {
        var sources = IsArchive(name) ? [] : Sources(folder, name);
        return sources.Count > 0 ? sources[^1] : Path.Combine(folder, name);
    }

    /// <summary>Whether the game folder or a mod has the file.</summary>
    public static bool Exists(string folder, string name) => File.Exists(Path.Combine(folder, name)) || Sources(folder, name).Count > 0;

    /// <summary>The bytes a read of the game folder's file gets: the installed file's, a mod's, or the merge of a GFF archive with the mods' archives of that name.</summary>
    public static byte[] Read(string folder, string name)
    {
        var sources = Sources(folder, name);
        if (sources.Count == 0)
        {
            return GameFiles.ReadFile(Path.Combine(folder, name));
        }
        if (!IsArchive(name))
        {
            return GameFiles.ReadFile(sources[^1]);
        }
        var key = Path.GetFullPath(Path.Combine(folder, name));
        lock (Lock)
        {
            if (!Merged.TryGetValue(key, out var merged))
            {
                var installed = GameFiles.TryReadFile(Path.Combine(folder, name));
                merged = Merge(installed, sources.Select(GameFiles.ReadFile));
                Merged[key] = merged;
            }
            return (byte[])merged.Clone();
        }
    }

    /// <summary>
    /// A GFF archive with the chunks of <paramref name="mods"/> over those of <paramref name="installed"/> (null: the first mod is the base): every (type, id) the installed archive has, in its
    /// order, with the last mod's bytes where a mod has that chunk, then the chunks only mods have. The header's flag words and the type order are the base's. Segmented types are written as
    /// ordinary ones (their index chunks are not needed then).
    /// </summary>
    public static byte[] Merge(byte[]? installed, IEnumerable<byte[]> mods)
    {
        var layers = mods.Select(GffArchive.Parse).ToList();
        var baseArchive = installed is not null ? GffArchive.Parse(installed) : layers.Count > 0 ? layers[0] : throw new ArgumentException("Nothing to merge.", nameof(mods));
        var chunks = new List<(GffTag Type, int Id)>();
        var bytes = new Dictionary<(GffTag, int), byte[]>();
        void Take(GffArchive archive)
        {
            foreach (var type in archive.Types.Select(t => t.Tag).Distinct())
            {
                if (type == GffTag.Index)
                {
                    continue;
                }
                foreach (var chunk in archive.Chunks(type))
                {
                    if (!bytes.ContainsKey((type, chunk.Id)))
                    {
                        chunks.Add((type, chunk.Id));
                    }
                    bytes[(type, chunk.Id)] = archive.Read(chunk).ToArray();
                }
            }
        }
        Take(baseArchive);
        foreach (var layer in layers)
        {
            Take(layer);
        }
        var builder = new GffBuilder();
        foreach (var (type, id) in chunks)
        {
            builder.Add(type, id, bytes[(type, id)]);
        }
        var order = baseArchive.Types.Select(t => t.Tag).Where(t => t != GffTag.Index).Distinct().ToList();
        return builder.Build(baseArchive.Header.Flags, baseArchive.Header.Extra, order).ToBytes();
    }

    /// <summary>
    /// The log's and the problem report's lines about the mods: "Mods: none", or one line per mod with each file, its size and SHA-256, and for an archive how many of its chunks are
    /// new or replace the installed file's.
    /// </summary>
    public static IReadOnlyList<string> Describe()
    {
        if (Active.Count == 0 || GameFolder is not { } game)
        {
            return ["Mods: none"];
        }
        var lines = new List<string> { "Mods: " + string.Join(", ", Active.Select(m => m.Name)) + " (in this order; a later one wins)" };
        foreach (var mod in Active)
        {
            if (mod.Files.Count == 0)
            {
                lines.Add($"  {mod.Name}: no files");
            }
            foreach (var (name, path) in mod.Files.OrderBy(f => f.Key, StringComparer.Ordinal))
            {
                lines.Add($"  {mod.Name}/{name}: {DescribeFile(game, name, path)}");
            }
        }
        return lines;
    }

    private static string DescribeFile(string game, string name, string path)
    {
        try
        {
            var bytes = GameFiles.ReadFile(path);
            var line = $"{bytes.Length} bytes, SHA-256 {Convert.ToHexStringLower(SHA256.HashData(bytes))}";
            if (!IsArchive(name))
            {
                return line + (File.Exists(Path.Combine(game, name)) ? ", replaces the installed file" : ", a file the game folder lacks");
            }
            var archive = GffArchive.Parse(bytes);
            var installed = GameFiles.TryReadFile(Path.Combine(game, name)) is { } raw ? GffArchive.Parse(raw) : null;
            int replaced = 0, added = 0;
            foreach (var type in archive.Types.Select(t => t.Tag).Distinct().Where(t => t != GffTag.Index))
            {
                foreach (var chunk in archive.Chunks(type))
                {
                    if (installed is not null && installed.TryFind(type, chunk.Id, out var old))
                    {
                        replaced += installed.Read(old).SequenceEqual(archive.Read(chunk)) ? 0 : 1;
                    }
                    else
                    {
                        added++;
                    }
                }
            }
            return line + $", {replaced} chunks changed, {added} added" + (installed is null ? " (the game folder has no such file)" : "");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return "cannot be read: " + e.Message;
        }
    }
}
