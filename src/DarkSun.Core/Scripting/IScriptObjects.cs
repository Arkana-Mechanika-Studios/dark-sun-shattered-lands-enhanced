using DarkSun.Core.Objects;

namespace DarkSun.Core.Scripting;

/// <summary>
/// The game objects scripts reach: complex operands name an object and a path of field numbers, and one string
/// encoding is an object's name. The original crosses into its object system here.
/// </summary>
public interface IScriptObjects
{
    /// <summary>The object handle for an object id (ids are negative: NAME(-N)).</summary>
    // orig: far 1A0A:0623
    int Find(int id);

    /// <summary>Whether any field access has succeeded: the far address of the last one is set (a failure keeps it).</summary>
    // orig: the far pointer DS:42C8, null until the first successful access; vm_read_complex exe 0xC656 calls vm_fatal while it is null
    bool FieldAddressSet => true;

    /// <summary>The value at a field path of an object.</summary>
    // orig: far 0826:0298
    int Read(int obj, ReadOnlySpan<byte> fields);

    /// <summary>Writes a value at a field path of an object.</summary>
    // orig: far 0826:012A (one field), far 0826:02EA (a path)
    void Write(int obj, ReadOnlySpan<byte> fields, int value);

    /// <summary>The type code of an object field (GPLX/1's table): Search reads a test value only for some types.</summary>
    // orig: the type table DS:537A
    byte FieldType(int field);

    /// <summary>The Search opcode: the result of a field test over an object, a range of its references, or the party.</summary>
    // orig: vm_search_fields exe 0xA0C8 (its object system half: object_collect_values exe 0xD9A4)
    int Search(ObjectSearchQuery query);

    /// <summary>String operand 1: the text of the shared buffer 377E:0000 followed by the object's name.</summary>
    // orig: exe 0xD07D (strcpy of 377E:0000, then strcat of far 1A0A:0697's name)
    byte[] NameString(int obj);

    /// <summary>
    /// The first object at or after a handle whose external id (field 72) is the given one; 9999 for none. A start of 9999 or
    /// more begins at handle 0.
    /// </summary>
    // orig: sub_2A3ED far 1A0A:03ED (exe 0x1F7ED, matched C)
    int NextWithExternalId(int start, int id);

    /// <summary>The text at the address a read of an inline field returned, up to its zero terminator (not included).</summary>
    // orig: the far address object_read_field exe 0xD669 returns for a type of 0x80 or more
    byte[] InlineText(int address);

    /// <summary>The bytes of an inline field from the address a read of it returned to the end of its pool: what a copy into or out of the field reaches.</summary>
    // orig: the far address object_read_field exe 0xD669 returns for a type of 0x80 or more (strcpy/memcpy through it)
    Memory<byte> InlineMemory(int address) => throw new ScriptUnsupportedException("This object system has no inline field memory.");
}
