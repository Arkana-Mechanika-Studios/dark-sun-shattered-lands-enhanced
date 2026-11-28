namespace DarkSun.Core.Scripting;

/// <summary>Script bytes read at an instruction pointer: a chunk on its own, or the machine's current one.</summary>
public interface IInstructionStream
{
    int Ip { get; set; }

    byte ReadByte();

    byte Peek(int ahead);

    /// <summary>A big-endian word.</summary>
    ushort ReadWordBe() => (ushort)((ReadByte() << 8) + ReadByte());
}

/// <summary>
/// A loaded script chunk (GPL or MAS) and an instruction pointer into it. The loader appends one ExitScript byte (0x31)
/// after the chunk, so running off its end ends the script.
/// </summary>
// orig: vm_cache_chunk exe 0x9D25 matched (appends 0x31); vm_read_byte exe 0xC5F8, vm_read_word_be exe 0xC5D7,
// vm_peek_at exe 0xC58D matched
// DIVERGENCE: the original bounds-checks against the whole chunk arena; reading past this chunk and its sentinel
// is a fatal error here.
public sealed class ScriptCode : IInstructionStream
{
    /// <summary>The opcode appended after a chunk, so a script that runs off its end exits.</summary>
    public const byte ExitScript = 0x31;
    private readonly byte[] _bytes;

    /// <summary>A chunk's code with the exit opcode appended.</summary>
    public ScriptCode(ReadOnlySpan<byte> chunk)
    {
        _bytes = new byte[chunk.Length + 1];
        chunk.CopyTo(_bytes);
        _bytes[^1] = ExitScript;
    }

    /// <summary>The length of the chunk, without the appended exit opcode.</summary>
    public int Length => _bytes.Length - 1;

    /// <summary>The offset of the next byte to read.</summary>
    public int Ip { get; set; }

    /// <inheritdoc/>
    public byte ReadByte()
    {
        var b = Peek(0);
        Ip++;
        return b;
    }

    /// <inheritdoc/>
    public byte Peek(int ahead) => At(Ip + ahead);

    /// <summary>The byte at an offset of the chunk (its sentinel included).</summary>
    public byte At(int offset) => offset >= 0 && offset < _bytes.Length ? _bytes[offset]
        : throw new ScriptFatalException($"Script read past its chunk at {offset}.");
}
