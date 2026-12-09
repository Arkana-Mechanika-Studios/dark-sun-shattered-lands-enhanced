namespace DarkSun.Core.Scripting;

/// <summary>The kind byte that starts a string operand.</summary>
public enum StringOperandKind : byte
{
    /// <summary>The name of the object the object-name slot holds (no text follows).</summary>
    ObjectName = 1,

    /// <summary>Text bytes up to a terminator.</summary>
    Bytes = 2,

    /// <summary>Packed text.</summary>
    Packed = 5,
}

/// <summary>
/// The inline text encodings of script strings. Text ends at a character 3 or after 299 characters; the buffer gets a
/// 0 terminator.
/// </summary>
public static class ScriptText
{
    public const int MaxLength = 299;
    public const byte End = 3;

    /// <summary>
    /// Packed text: 7-bit characters, most significant bit first, eight characters in seven bytes. Characters outside
    /// 0x20..0x7E become spaces.
    /// </summary>
    /// <returns>whether the text ended at its end character (false: it ran to 299 characters)</returns>
    // orig: exe 0xC3F6; tests: ScriptMachineTests, ScriptLibraryTests
    public static bool Unpack(IInstructionStream code, Span<byte> buffer)
    {
        ArgumentNullException.ThrowIfNull(code);
        var bits = 0;
        var shift = 1;
        for (var i = 0; i < MaxLength; i++)
        {
            if (shift > 0)
            {
                bits = ((bits << 8) & 0xFF00) | code.ReadByte();
            }
            var c = (byte)((bits >> shift) & 0x7F);
            if (c == End)
            {
                buffer[i] = 0;
                return true;
            }
            buffer[i] = c is >= 0x20 and <= 0x7E ? c : (byte)' ';
            if (++shift > 7)
            {
                shift = 0;
            }
        }
        buffer[MaxLength] = 0;
        return false;
    }

    /// <summary>The per-byte decoder of byte text: a shift left by two (the rotate it means to be masks its carried bits away).</summary>
    // orig: sub_17D3B exe 0xD13B: a0 << 2 | (unsigned char)(a0 & 3) >> 6, the second term always 0
    // FIX(exe-D13B-decoder-shift): the byte is rotated left by two, as the decoder means
    internal static byte Transform(byte value, bool fixedMode = false) => fixedMode ? (byte)(value << 2 | value >> 6) : (byte)(value << 2 | (value & 3) >> 6);

    /// <summary>Byte text: each byte through the decoder until a decoded 3.</summary>
    // orig: exe 0xC50B, decoder exe 0xD13B
    // BUG: the decoder means to rotate each byte left by two but masks the carried bits away, so it shifts instead; no
    // byte decodes to 3 and every such text runs to 299 characters. The installed scripts do not use this encoding.
    /// <param name="code">the script's bytes</param>
    /// <param name="buffer">the text, 300 bytes</param>
    /// <param name="fixedMode">the Fixed mode (<see cref="GameplayMode.Fixed"/>): the decoder rotates</param>
    public static void ReadBytes(IInstructionStream code, Span<byte> buffer, bool fixedMode = false)
    {
        ArgumentNullException.ThrowIfNull(code);
        var i = 0;
        while (i < MaxLength)
        {
            var c = Transform(code.ReadByte(), fixedMode);
            buffer[i] = c;
            if (c == End)
            {
                break;
            }
            i++;
        }
        buffer[i] = 0;
    }
}
