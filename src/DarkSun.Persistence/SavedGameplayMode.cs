using DarkSun.Core;

namespace DarkSun.Persistence;

/// <summary>
/// The mode a saved game plays in, kept in a small text file beside it (SAVE01.SAV: SAVE01.MODE holding "fixed"), so the save itself stays in the original's format and
/// the original can still load it. No file, or anything but "fixed": <see cref="GameplayMode.Classic"/>, as for every save the original made.
/// </summary>
// DIVERGENCE: not in the original, which has no Fixed mode
public static class SavedGameplayMode
{
    /// <summary>The extension of the mode file.</summary>
    public const string Extension = ".MODE";

    private const string FixedWord = "fixed";

    /// <summary>The mode file of a saved game's file.</summary>
    public static string PathOf(string savePath) => Path.ChangeExtension(savePath, Extension);

    /// <summary>The mode the saved game plays in (Classic when there is no readable mode file).</summary>
    public static GameplayMode Read(string savePath)
    {
        try
        {
            var path = PathOf(savePath);
            return File.Exists(path) && File.ReadAllText(path).Trim().Equals(FixedWord, StringComparison.OrdinalIgnoreCase) ? GameplayMode.Fixed : GameplayMode.Classic;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return GameplayMode.Classic;
        }
    }

    /// <summary>Records the mode beside a saved game: a Fixed game gets its mode file, a Classic one has none (an old one is removed). False when the file could not be written.</summary>
    public static bool Write(string savePath, GameplayMode mode)
    {
        try
        {
            var path = PathOf(savePath);
            if (mode == GameplayMode.Fixed)
            {
                File.WriteAllText(path, FixedWord + "\n");
            }
            else if (File.Exists(path))
            {
                File.Delete(path);
            }
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
