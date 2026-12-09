using System.Runtime.InteropServices;

namespace DarkSun.Host.Sdl;

/// <summary>Whether a folder holds the player's Dark Sun: Shattered Lands files (read only; nothing is copied or written there).</summary>
internal static class GameFolder
{
    /// <summary>The files the game needs from the folder at start: the executable (the sound tables and the script data are read from it), the shared data, the resources and the object tables.</summary>
    public static readonly string[] RequiredFiles = ["DSUN.EXE", "GPLDATA.GFF", "RESOURCE.GFF", "SEGOBJEX.GFF"];

    /// <summary>The required files the folder lacks (all of them for a folder that does not exist).</summary>
    public static IReadOnlyList<string> Missing(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
        {
            return RequiredFiles;
        }
        return [.. RequiredFiles.Where(name => !File.Exists(Path.Combine(folder, name)))];
    }

    /// <summary>Whether the folder holds every required file.</summary>
    public static bool IsValid(string? folder) => Missing(folder).Count == 0;

    /// <summary>One line for the launcher and the console: why the folder is refused, or an empty string when it is fine.</summary>
    public static string Describe(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return "No game folder chosen.";
        }
        if (!Directory.Exists(folder))
        {
            return "That folder does not exist.";
        }
        var missing = Missing(folder);
        return missing.Count == 0 ? "" : "Not a Dark Sun folder, missing " + string.Join(", ", missing) + ".";
    }

    private static (string Path, DateTime Written, long Length, string Sha256)? s_hashed;

    /// <summary>The SHA-256 of the folder's DSUN.EXE (lower-case hex), or null when it cannot be read; kept while the file is unchanged.</summary>
    public static string? ExecutableSha256(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }
        // a mod's DSUN.EXE is the one the session reads (Content.GameMods), so it is the one checked
        var path = Path.GetFullPath(Content.GameMods.PathOf(folder, Content.GameFiles.ExecutableName));
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return null;
            }
            if (s_hashed is { } known && known.Path == path && known.Written == info.LastWriteTimeUtc && known.Length == info.Length)
            {
                return known.Sha256;
            }
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            var sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(stream));
            s_hashed = (path, info.LastWriteTimeUtc, info.Length, sha);
            return sha;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether the folder's DSUN.EXE is a build this program reads (<see cref="Core.Text.OriginalText.IsKnownBuild"/>: version 1.10, or a translation of it made in place): the program
    /// reads the script data, the creation tables, the sound tables and the messages out of it at that build's places, so another build (another version, a patched executable) plays wrongly.
    /// </summary>
    public static bool ExecutableSupported(string? folder) => Core.Text.OriginalText.IsKnownBuild(ExecutableSha256(folder));

    /// <summary>The box a start shows when the folder's DSUN.EXE is another build (<see cref="ExecutableSupported"/>).</summary>
    // broken into lines by hand: SDL's message box on Windows does not wrap a long line
    public const string UnsupportedWarning =
        "The DSUN.EXE in your game folder is not the version this program\n" +
        "was made for (version 1.10 of the DOS release, as sold by GOG).\n\n" +
        "The program reads the game's rules and tables out of that file, so\n" +
        "with another version character creation, the world and other parts\n" +
        "will not work properly.\n\n" +
        "The game starts anyway. If you report a problem, please say where\n" +
        "your copy of the game comes from.";

    /// <summary>One line for the log and the problem report: the folder's DSUN.EXE, its size and hash, and whether it is the build this program reads.</summary>
    public static string ExecutableLine(string? folder)
    {
        var path = string.IsNullOrWhiteSpace(folder) ? null : Content.GameMods.PathOf(folder, Content.GameFiles.ExecutableName);
        if (path is null || !File.Exists(path) || ExecutableSha256(folder) is not { } sha)
        {
            return "Game: no readable DSUN.EXE";
        }
        var verdict = Core.Text.OriginalText.DescribeBuild(sha) is { } build ? "a supported build, " + build : "NOT a build this program reads";
        var from = Content.GameMods.Sources(folder!, Content.GameFiles.ExecutableName) is { Count: > 0 } ? " from a mod" : "";
        return $"Game: DSUN.EXE{from} {new FileInfo(path).Length} bytes, SHA-256 {sha} ({verdict})";
    }
}

/// <summary>The Windows folder-picker dialog through a few shell calls (no WinForms or WPF: nothing to add to a self-contained publish).</summary>
internal static class FolderDialog
{
    private const uint ReturnOnlyFileSystemDirectories = 0x0001;
    private const uint EditBox = 0x0010;
    private const uint NewDialogStyle = 0x0040;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BrowseInfo
    {
        public IntPtr Owner;
        public IntPtr Root;
        public IntPtr DisplayName;
        public string Title;
        public uint Flags;
        public IntPtr Callback;
        public IntPtr Parameter;
        public int Image;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHBrowseForFolderW(ref BrowseInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SHGetPathFromIDListW(IntPtr list, [Out] char[] path);

    [DllImport("ole32.dll")]
    private static extern void CoTaskMemFree(IntPtr memory);

    /// <summary>
    /// Opens the picker on its own single-threaded-apartment thread (the shell's new-style dialog needs one; the SDL thread has none) and waits for it, calling <paramref name="idle"/> now
    /// and then so the caller's window keeps answering. Null when the user cancelled or this is not Windows.
    /// </summary>
    public static string? Pick(string title, Action idle)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }
        string? chosen = null;
        var thread = new Thread(() => chosen = PickOnThisThread(title)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        while (!thread.Join(30))
        {
            idle();
        }
        return chosen;
    }

    private static string? PickOnThisThread(string title)
    {
        var name = Marshal.AllocHGlobal(520 * sizeof(char));
        try
        {
            var info = new BrowseInfo { DisplayName = name, Title = title, Flags = ReturnOnlyFileSystemDirectories | EditBox | NewDialogStyle };
            var list = SHBrowseForFolderW(ref info);
            if (list == IntPtr.Zero)
            {
                return null;
            }
            try
            {
                var path = new char[520];
                return SHGetPathFromIDListW(list, path) ? new string(path).TrimEnd('\0') : null;
            }
            finally
            {
                CoTaskMemFree(list);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(name);
        }
    }
}
