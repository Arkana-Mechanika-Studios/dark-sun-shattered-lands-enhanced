namespace DarkSun.Core.Scripting;

/// <summary>The kinds of simple script variable (the operand tag's low bits).</summary>
public enum VariableKind : byte
{
    LocalString = 1,
    LocalWord = 2,
    LocalLong = 5,
    GlobalString = 6,
    GlobalWord = 7,
    Name = 9,
    GlobalLong = 10,
    GlobalFlag = 13,
    LocalFlag = 14,
}

/// <summary>
/// The script engine's variables: the global ones (saved with the game: blocks 29..32) and the locals of the running
/// chunk (blocks 33..36). Flags are bits (n: byte n / 8, bit n % 8), strings 42-byte records.
/// </summary>
// orig: VM variable cells VM:032F..VM:034E; sizes from the save block table
public sealed class ScriptVariables
{
    /// <summary>The size of one string variable, in bytes.</summary>
    public const int StringSize = 42;

    /// <summary>How many string variables each of the global and local sets holds.</summary>
    public const int StringCount = 10;

    /// <summary>The size of the global flag array in bytes.</summary>
    public const int GlobalFlagBytes = 101;
    /// <summary>The number of global word variables.</summary>
    public const int GlobalWordCount = 200;
    /// <summary>The number of global long variables.</summary>
    public const int GlobalLongCount = 20;
    /// <summary>The size of the local flag array in bytes.</summary>
    public const int LocalFlagBytes = 9;
    /// <summary>The number of local word variables.</summary>
    public const int LocalWordCount = 32;
    /// <summary>The number of local long variables.</summary>
    public const int LocalLongCount = 10;

    /// <summary>The global flag bits.</summary>
    public byte[] GlobalFlags { get; } = new byte[GlobalFlagBytes];
    /// <summary>The global word variables.</summary>
    public short[] GlobalWords { get; } = new short[GlobalWordCount];
    /// <summary>The global long variables.</summary>
    public int[] GlobalLongs { get; } = new int[GlobalLongCount];
    /// <summary>The global string variables, each <see cref="StringSize"/> bytes.</summary>
    public byte[] GlobalStrings { get; } = new byte[StringCount * StringSize];
    /// <summary>The local flag bits.</summary>
    public byte[] LocalFlags { get; } = new byte[LocalFlagBytes];
    /// <summary>The local word variables.</summary>
    public short[] LocalWords { get; } = new short[LocalWordCount];
    /// <summary>The local long variables.</summary>
    public int[] LocalLongs { get; } = new int[LocalLongCount];
    /// <summary>The local string variables, each <see cref="StringSize"/> bytes.</summary>
    public byte[] LocalStrings { get; } = new byte[StringCount * StringSize];

    /// <summary>Puts another set of variables over these, in place (a load restores the saved ones into the running machine's).</summary>
    public void CopyFrom(ScriptVariables other)
    {
        ArgumentNullException.ThrowIfNull(other);
        other.GlobalFlags.CopyTo(GlobalFlags, 0);
        other.GlobalWords.CopyTo(GlobalWords, 0);
        other.GlobalLongs.CopyTo(GlobalLongs, 0);
        other.GlobalStrings.CopyTo(GlobalStrings, 0);
        other.LocalFlags.CopyTo(LocalFlags, 0);
        other.LocalWords.CopyTo(LocalWords, 0);
        other.LocalLongs.CopyTo(LocalLongs, 0);
        other.LocalStrings.CopyTo(LocalStrings, 0);
    }

    /// <summary>An independent copy.</summary>
    public ScriptVariables Copy()
    {
        var copy = new ScriptVariables();
        copy.CopyFrom(this);
        return copy;
    }
}
