global using DarkSun.TestSupport;
using System.Text.Json;

namespace DarkSun.TestSupport;

/// <summary>
/// Where the tests find the player's private inputs that are not in the repository (linked into every test project). A saved game is looked
/// for by file name, in this order: (1) test saves folder of the checkout the tests run from (found upward from the binaries); (2) test saves folder of the
/// shared project folder (DSUN_INPUTS, else the main folder: the parent of the git common directory, as a tool of the maintainers (not published) does); (3) the "saves" key
/// of the untracked dsun.local.json in the project folder (relative to the project folder, or absolute; a string or a list of strings).
/// The main checkout (the main folder) keeps no test saves folder of its own, so without (2) and (3) its save-dependent tests returned early.
/// The game folder is <c>GameDirectory.Locate()</c>, which already reads DSUN_GAME and the dsun.local.json found upward.
/// </summary>
internal static class TestInputs
{
    /// <summary>
    /// A file of the installed game, read while other processes may have it open: File.ReadAllBytes asks for FileShare.Read, which fails with a sharing
    /// violation whenever another process holds the file with write access (a capture job of another contributor running the game from the same folder
    /// opens its GFF files read/write), and that is what made tests that read the game files fail under load and pass alone. This opens with
    /// FileShare.ReadWrite | Delete, so a concurrent holder cannot fail the read.
    /// </summary>
    public static byte[] ReadGameFile(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>The full path of the saved game <paramref name="name"/>, or null when none of the places has it.</summary>
    public static string? Save(string name) => Save(name, AppContext.BaseDirectory, Environment.GetEnvironmentVariable("DSUN_INPUTS"));

    /// <summary>The same lookup from an explicit start folder and project folder (the tests of the helper use temporary folders).</summary>
    public static string? Save(string name, string startFolder, string? projectOverride)
    {
        foreach (var folder in SaveFolders(startFolder, projectOverride))
        {
            var candidate = Path.Combine(folder, name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return null;
    }

    /// <summary>
    /// A private input found by content: the first file matching <paramref name="pattern"/> whose SHA-256 is <paramref name="sha256"/>, searched in the save folders (and their
    /// subfolders), then in the recorder's runtime folders of the project (<c>the maintainers' runtime folders</c>, where the recorded sessions' continuation saves live).
    /// </summary>
    public static string? FindByHash(string sha256, string pattern)
    {
        var folders = new List<string>();
        foreach (var folder in SaveFolders().Where(Directory.Exists))
        {
            folders.AddRange(Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).Prepend(folder));
        }
        if (ProjectFolder(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("DSUN_INPUTS")) is { } project)
        {
            var trees = Path.Combine(project, ".worktrees");
            if (Directory.Exists(trees))
            {
                foreach (var tree in Directory.GetDirectories(trees))
                {
                    // The recorded sessions' start pairs: content-addressed files (objects/<sha256>/<name>) of the recorder's private store, in any checkout of the project
                    var objects = Path.Combine(tree, "build", "saves", "oracle", "objects", sha256);
                    if (Directory.Exists(objects))
                    {
                        folders.Add(objects);
                    }
                    var runtime = Path.Combine(tree, "build", "runtime");
                    if (Directory.Exists(runtime))
                    {
                        foreach (var run in Directory.GetDirectories(runtime, "*cr12*"))
                        {
                            folders.AddRange(Directory.GetDirectories(run).Select(d => Path.Combine(d, "overlay")).Where(Directory.Exists));
                        }
                    }
                }
            }
        }
        foreach (var file in folders.Distinct(StringComparer.OrdinalIgnoreCase).SelectMany(f => Directory.GetFiles(f, pattern)))
        {
            if (Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))) == sha256)
            {
                return file;
            }
        }
        return null;
    }

    /// <summary>
    /// A file of the recorded function entries' content-addressed private store (<c>the maintainers' private object store (not published)/&lt;sha256&gt;/&lt;name&gt;</c>, named by the index of
    /// oracle/contracts/entries): looked for in the save folders, then in the same place of every checkout of the project. Null when no
    /// place has it (the entry-state replays then return early with a stated reason).
    /// </summary>
    public static string? Cr17Object(string sha256, string name)
    {
        var relative = Path.Combine("oracle", "cr17", "objects", sha256, name);
        foreach (var folder in SaveFolders())
        {
            if (File.Exists(Path.Combine(folder, relative)))
            {
                return Path.Combine(folder, relative);
            }
        }
        if (ProjectFolder(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("DSUN_INPUTS")) is { } project
            && Directory.Exists(Path.Combine(project, ".worktrees")))
        {
            foreach (var tree in Directory.GetDirectories(Path.Combine(project, ".worktrees")))
            {
                var candidate = Path.Combine(tree, "build", "saves", relative);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }
        return null;
    }

    /// <summary>Every saved game (*.SAV) of every searched folder, the first of a file name winning (for lookups by content hash).</summary>
    public static IEnumerable<string> AllSaves() => AllSaves(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("DSUN_INPUTS"));

    public static IEnumerable<string> AllSaves(string startFolder, string? projectOverride) =>
        SaveFolders(startFolder, projectOverride).Where(Directory.Exists).SelectMany(folder => Directory.GetFiles(folder, "*.SAV"))
            .GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).Select(group => group.First());

    /// <summary>Every folder searched for saves, in order (only existing ones need hold files).</summary>
    public static IEnumerable<string> SaveFolders() => SaveFolders(AppContext.BaseDirectory, Environment.GetEnvironmentVariable("DSUN_INPUTS"));

    public static IEnumerable<string> SaveFolders(string startFolder, string? projectOverride) =>
        SearchOrder(startFolder, projectOverride).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<string> SearchOrder(string startFolder, string? projectOverride)
    {
        // (1) the checkout's own test saves folder, found upward from the start folder
        for (var dir = new DirectoryInfo(startFolder); dir is not null; dir = dir.Parent)
        {
            var own = Path.Combine(dir.FullName, "build", "saves");
            if (Directory.Exists(own))
            {
                yield return own;
            }
        }
        var project = ProjectFolder(startFolder, projectOverride);
        if (project is null)
        {
            yield break;
        }
        // (2) the project folder's test saves folder
        yield return Path.Combine(project, "build", "saves");
        // (3) the folder(s) the untracked dsun.local.json names
        foreach (var named in NamedSaveFolders(project))
        {
            yield return named;
        }
    }

    /// <summary>The shared project folder: DSUN_INPUTS when set, else the main folder (the parent of the git common directory) found from the start folder.</summary>
    public static string? ProjectFolder(string startFolder, string? projectOverride)
    {
        if (!string.IsNullOrEmpty(projectOverride) && Directory.Exists(projectOverride))
        {
            return Path.GetFullPath(projectOverride);
        }
        for (var dir = new DirectoryInfo(startFolder); dir is not null; dir = dir.Parent)
        {
            var git = Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(git))
            {
                return dir.FullName;     // the main folder itself
            }
            if (!File.Exists(git))
            {
                continue;
            }
            // a checkout: ".git" is a file "gitdir: <main>/.git/worktrees/<name>", whose "commondir" is "../.." (the main .git)
            var text = File.ReadAllText(git).Trim();
            if (!text.StartsWith("gitdir:", StringComparison.Ordinal))
            {
                return dir.FullName;
            }
            var gitDir = Path.GetFullPath(Path.Combine(dir.FullName, text["gitdir:".Length..].Trim()));
            var commonFile = Path.Combine(gitDir, "commondir");
            var common = File.Exists(commonFile) ? Path.GetFullPath(Path.Combine(gitDir, File.ReadAllText(commonFile).Trim())) : gitDir;
            return Directory.GetParent(common)?.FullName;
        }
        return null;
    }

    private static IEnumerable<string> NamedSaveFolders(string project)
    {
        var settings = Path.Combine(project, "dsun.local.json");
        if (!File.Exists(settings))
        {
            yield break;
        }
        JsonDocument json;
        try
        {
            json = JsonDocument.Parse(File.ReadAllText(settings));
        }
        catch (JsonException)
        {
            yield break;
        }
        using (json)
        {
            if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("saves", out var saves))
            {
                yield break;
            }
            var values = saves.ValueKind == JsonValueKind.Array ? saves.EnumerateArray().Select(v => v.GetString()) : [saves.GetString()];
            foreach (var value in values)
            {
                if (!string.IsNullOrEmpty(value))
                {
                    yield return Path.GetFullPath(Path.IsPathRooted(value) ? value : Path.Combine(project, value));
                }
            }
        }
    }
}
