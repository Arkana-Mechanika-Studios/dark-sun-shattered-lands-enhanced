namespace DarkSun.Core.World;

/// <summary>
/// The difficulty modifiers of the script rolls, read out of the player's own DSUN.EXE (nothing is embedded here): eight signed bytes at
/// 3971:0000, the first four the bonuses of the skill roll (20, 0, -10, -20) and the next four the modifiers of the ability roll (5, 0,
/// -5, -10), one for each of the four difficulties.
/// </summary>
// orig: 3971:0000 = exe file offset 256784 (the unpublished C reconstruction's symbol tables _mechanic_item_f8bbce, _typed_address_3971_0000), 8 bytes; the skill roll
// reads it at the difficulty (sub_73D7C exe 0x6A9EC), the ability roll at the difficulty + 4 (sub_73DBD exe 0x6AA2D)
public sealed class RollModifiers
{
    private const int At = 256784;
    private const int Length = 0x20;

    private readonly byte[] _bytes;

    /// <summary>Modifiers from bytes already read: the image from 3971:0000.</summary>
    public RollModifiers(byte[] bytes) => _bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));

    /// <summary>Reads the table out of an executable image (the whole DSUN.EXE).</summary>
    public static RollModifiers FromExecutable(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        return At + Length <= exe.Length ? new RollModifiers(exe.AsSpan(At, Length).ToArray())
            : throw new InvalidDataException("The executable is too short for the roll modifiers.");
    }

    /// <summary>A signed byte of the table at an offset from 3971:0000 (0 past the slice read).</summary>
    // C: the offsets are 16-bit registers: the callers add the difficulty (a signed word) to the table's offset and wrap in a word
    public int Signed(int offset) => (uint)offset < _bytes.Length ? (sbyte)_bytes[offset] : 0;
}
