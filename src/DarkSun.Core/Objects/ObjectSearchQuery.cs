namespace DarkSun.Core.Objects;

/// <summary>
/// What the Search opcode asks of the object system, as its operand reader leaves it: the object, the byte range of
/// its references, the field path with its test, and the value to compare with.
/// </summary>
/// <param name="Object">the object operand's low word: a handle, 0x7FFE for the party, or negative for none</param>
/// <param name="Start">the first field of the references' range as a script byte; 0 for the object itself</param>
/// <param name="End">the field the range stops before; 0 for one step</param>
/// <param name="Path">
/// the words the reader collected: the first segment's field, then for each later segment its field and, after a
/// comparison test, the comparison's low word
/// </param>
/// <param name="PathMode">1 less than the number of segments: 0 reads the one field directly, below 0 is the keyed form</param>
/// <param name="Test">the last segment's test: 0 minimum, 1 maximum, 2 sum, 3 count, 4 equal, 5 greater, 6 less</param>
/// <param name="Comparison">the first segment's comparison value (the key of a keyed path)</param>
// orig: the locals of vm_search_fields exe 0xA0C8 (path at bp-0x3C, mode bp-0x18, test bp-0x19, comparison bp-0x12)
public sealed record ObjectSearchQuery(int Object, byte Start, byte End, IReadOnlyList<ushort> Path, int PathMode, byte Test, int Comparison);
