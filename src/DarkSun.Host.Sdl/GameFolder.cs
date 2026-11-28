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
