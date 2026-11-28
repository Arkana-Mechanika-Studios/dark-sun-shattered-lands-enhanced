using System.Buffers.Binary;
using DarkSun.Core.Scripting;

namespace DarkSun.Persistence;

/// <summary>
/// The script engine's variables in a save's bank 0: global flags, words, longs and strings (blocks 29..32) and the
/// locals (blocks 33..36), each block the variable array's bytes (little-endian words and longs).
/// </summary>
// orig: blocks 29..36 of the save block table (owners exe 0x3CF5B..0x3CF3F); save_restore_bank exe 0x68DDE and
// save_serialize_bank exe 0x68C64 copy them whole; tests: SavedScriptVariablesTests
public static class SavedScriptVariables
{
    public const int GlobalFlags = 29;
    public const int GlobalWords = 30;
    public const int GlobalLongs = 31;
    public const int GlobalStrings = 32;
    public const int LocalFlags = 33;
    public const int LocalWords = 34;
    public const int LocalLongs = 35;
    public const int LocalStrings = 36;

    public static ScriptVariables Read(SaveBank bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        var v = new ScriptVariables();
        Block(bank, GlobalFlags, v.GlobalFlags.Length).CopyTo(v.GlobalFlags);
        Words(Block(bank, GlobalWords, v.GlobalWords.Length * 2), v.GlobalWords);
        Longs(Block(bank, GlobalLongs, v.GlobalLongs.Length * 4), v.GlobalLongs);
        Block(bank, GlobalStrings, v.GlobalStrings.Length).CopyTo(v.GlobalStrings);
        Block(bank, LocalFlags, v.LocalFlags.Length).CopyTo(v.LocalFlags);
        Words(Block(bank, LocalWords, v.LocalWords.Length * 2), v.LocalWords);
        Longs(Block(bank, LocalLongs, v.LocalLongs.Length * 4), v.LocalLongs);
        Block(bank, LocalStrings, v.LocalStrings.Length).CopyTo(v.LocalStrings);
        return v;
    }

    /// <summary>The eight blocks, by block number, as the game saves them.</summary>
    public static IReadOnlyDictionary<int, byte[]> Write(ScriptVariables v)
    {
        ArgumentNullException.ThrowIfNull(v);
        return new Dictionary<int, byte[]>
        {
            [GlobalFlags] = (byte[])v.GlobalFlags.Clone(),
            [GlobalWords] = Words(v.GlobalWords),
            [GlobalLongs] = Longs(v.GlobalLongs),
            [GlobalStrings] = (byte[])v.GlobalStrings.Clone(),
            [LocalFlags] = (byte[])v.LocalFlags.Clone(),
            [LocalWords] = Words(v.LocalWords),
            [LocalLongs] = Longs(v.LocalLongs),
            [LocalStrings] = (byte[])v.LocalStrings.Clone(),
        };
    }

    private static ReadOnlySpan<byte> Block(SaveBank bank, int number, int size) =>
        bank.Blocks.TryGetValue(number, out var block) && block.Length >= size ? block.AsSpan(0, size)
            : throw new InvalidDataException($"The save's script variable block {number} is missing or shorter than {size} bytes.");

    private static void Words(ReadOnlySpan<byte> bytes, short[] words)
    {
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = BinaryPrimitives.ReadInt16LittleEndian(bytes[(i * 2)..]);
        }
    }

    private static void Longs(ReadOnlySpan<byte> bytes, int[] longs)
    {
        for (var i = 0; i < longs.Length; i++)
        {
            longs[i] = BinaryPrimitives.ReadInt32LittleEndian(bytes[(i * 4)..]);
        }
    }

    private static byte[] Words(short[] words)
    {
        var bytes = new byte[words.Length * 2];
        for (var i = 0; i < words.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), words[i]);
        }
        return bytes;
    }

    private static byte[] Longs(int[] longs)
    {
        var bytes = new byte[longs.Length * 4];
        for (var i = 0; i < longs.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), longs[i]);
        }
        return bytes;
    }
}
