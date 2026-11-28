using System.Buffers.Binary;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World.PartyScreens;

/// <summary>
/// The action table of the party's spell and psionic screens: for each party slot eleven records of twelve bytes whose first word says what the
/// record holds (0 nothing; the screens' name readers take 1 a priest spell, 2 a psionic power, 3 another entry).
/// </summary>
// orig: the table at 40BC:0004 (mechanic_item_83f98b, overlay 191): the reader sub_89236 exe 0x81716 switches on word 0 of record a4 of slot a6 at
// 83F98B + 0x84 * slot + 0xC * record; sub_88F90 exe 0x81470 clears it; tests: PartyScreenRulesTests
// UNCERTAIN: only the first word of a record is modelled (the other fields live in neighbouring tables of the same stride that nothing ported reads),
// and the table holds four slots (the party's) although the original does not check the slot
public sealed class PartyActionTable
{
    /// <summary>The party slots the table holds.</summary>
    public const int Slots = PartyRoster.Size;

    /// <summary>The records of a slot.</summary>
    public const int Records = 11;

    /// <summary>The bytes of a record.</summary>
    public const int RecordSize = 12;

    private const int SlotSize = Records * RecordSize;

    private readonly byte[] _bytes = new byte[Slots * SlotSize];

    /// <summary>The first word of a record: what the record holds.</summary>
    // orig: the word at 83F98B + 0x84 * slot + 0xC * record
    public short Kind(int slot, int record) => BinaryPrimitives.ReadInt16LittleEndian(_bytes.AsSpan(Offset(slot, record)));

    /// <summary>Sets the first word of a record.</summary>
    public void SetKind(int slot, int record, short kind) => BinaryPrimitives.WriteInt16LittleEndian(_bytes.AsSpan(Offset(slot, record)), kind);

    /// <summary>Clears a member's action table: the first word of each of the eleven records becomes 0.</summary>
    // orig: sub_88F90 exe 0x81470 (matched; far 42EB:0020): the loop writes 0 to the word at 83F98B + slot * 0x84 + record * 0xC for record 0 to 10
    // DIVERGENCE: a slot outside the party's four is ignored (the original writes whatever lies at that address in its data segment)
    public void Clear(int slot)
    {
        if ((uint)slot >= Slots)
        {
            return;
        }
        for (var record = 0; record < Records; record++)
        {
            SetKind(slot, record, 0);
        }
    }

    private static int Offset(int slot, int record) =>
        (uint)slot < Slots && (uint)record < Records ? slot * SlotSize + record * RecordSize : throw new ArgumentOutOfRangeException(nameof(slot), $"No action record {record} of slot {slot}.");
}
