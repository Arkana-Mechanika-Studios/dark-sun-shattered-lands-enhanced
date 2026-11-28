using DarkSun.Content.Gff;
using DarkSun.Persistence;

namespace DarkSun.Host.Headless;

/// <summary>
/// "save check SAVE...": for each save, whether it writes back to the same bytes, as a set of blocks and through the
/// C# game state (read, then written over itself).
/// </summary>
internal static class SaveCommand
{
    public static int Run(string[] paths)
    {
        var failures = 0;
        foreach (var path in paths)
        {
            try
            {
                failures += Check(path) ? 0 : 1;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException)
            {
                Console.WriteLine($"{path}: {e.Message}");
                failures++;
            }
        }
        return failures == 0 ? 0 : 1;
    }

    private static bool Check(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var save = SaveGame.Read(GffArchive.Parse(bytes));
        var blocks = save.ToArchive().ToBytes().AsSpan().SequenceEqual(bytes);
        var state = !save.Banks.ContainsKey(0) ? "no bank 0"
            : SavedGameState.Write(SavedGameState.Read(save), save).ToArchive().ToBytes().AsSpan().SequenceEqual(bytes)
                ? "exact" : "DIFFERS";
        Console.WriteLine($"{path}: blocks {(blocks ? "exact" : "DIFFER")}, through the game state {state}");
        return blocks && state != "DIFFERS";
    }
}
