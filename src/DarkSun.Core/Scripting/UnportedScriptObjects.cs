using DarkSun.Core.Objects;

namespace DarkSun.Core.Scripting;

/// <summary>The object system's place until it is ported: every access stops the script.</summary>
public sealed class UnportedScriptObjects : IScriptObjects
{
    /// <inheritdoc/>
    public int Find(int id) => throw Unported();

    /// <inheritdoc/>
    public int Read(int obj, ReadOnlySpan<byte> fields) => throw Unported();

    /// <inheritdoc/>
    public void Write(int obj, ReadOnlySpan<byte> fields, int value) => throw Unported();

    /// <inheritdoc/>
    public byte[] NameString(int obj) => throw Unported();

    /// <inheritdoc/>
    public byte FieldType(int field) => throw Unported();

    /// <inheritdoc/>
    public int NextWithExternalId(int start, int id) => throw Unported();

    /// <inheritdoc/>
    public byte[] InlineText(int address) => throw Unported();

    /// <inheritdoc/>
    public int Search(ObjectSearchQuery query) => throw Unported();

    private static ScriptUnsupportedException Unported() => new("The object system is not ported yet.");
}

