using System.Buffers.Binary;
using System.Text;
using DarkSun.Core.Characters;
using DarkSun.Core.World.Combat;

namespace DarkSun.Content.Records;

/// <summary>
/// The 58-byte combat record (the project's catalogue of names DsCombat58): a <see cref="Combatant"/> and the bytes whose meaning
/// is not established. The name field keeps its 18 stored bytes (text up to the first zero, then whatever the game
/// left there), so it writes back exactly.
/// </summary>
/// <param name="Unknown0E">bytes +14..+21</param>
/// <param name="Behaviour">byte +30, the combatant's behaviour byte (CombatRecords.Behaviour); its values are not understood yet</param>
/// <param name="NameField">the 18 bytes at +40</param>
// orig: the combat pool DS:1665 (SAVE/5, 42 records), stride 58, HP +0 and flags +33 at exe 0x199E0; tests: CharacterSaveTests
// UNCERTAIN: only the HP and flags fields are confirmed from the original's code; the other fields are named from how saved data and the game's screens use them, not from code that reads them.
public sealed record CombatantRecord(Combatant Combatant, byte[] Unknown0E, byte Behaviour, byte[] NameField)
{
    public const int Size = 58;
    public const int NameLength = 18;

    // The record's offsets; HitPoints, PsionicPoints, CharacterIndex, Movement, Status, Allegiance, Flags, Abilities and the name come from CombatRecords.
    private const int IdAt = CombatRecords.ExternalId;
    private const int ReadyItemAt = 8;
    private const int WeaponAt = 10;
    private const int PackAt = 12;
    private const int Unknown0EAt = 14;
    private const int Unknown0ELength = 8;
    private const int SpecialAttackAt = 22;
    private const int SpecialDefenseAt = 23;
    private const int IconAt = 24;
    private const int ArmorClassAt = 26;
    private const int PriorityAt = 32;

    public static CombatantRecord Read(ReadOnlySpan<byte> b)
    {
        if (b.Length != Size)
        {
            throw new InvalidDataException($"A combat record has {Size} bytes, not {b.Length}.");
        }
        var name = b.Slice(CombatRecords.NameOffset, NameLength);
        var end = name.IndexOf((byte)0);
        var combatant = new Combatant
        {
            HitPoints = BinaryPrimitives.ReadInt16LittleEndian(b[CombatRecords.HitPoints..]),
            PsionicPoints = BinaryPrimitives.ReadInt16LittleEndian(b[CombatRecords.PsionicPoints..]),
            CharacterIndex = BinaryPrimitives.ReadInt16LittleEndian(b[CombatRecords.CharacterIndex..]),
            Id = BinaryPrimitives.ReadInt16LittleEndian(b[IdAt..]),
            ReadyItem = BinaryPrimitives.ReadInt16LittleEndian(b[ReadyItemAt..]),
            Weapon = BinaryPrimitives.ReadInt16LittleEndian(b[WeaponAt..]),
            Pack = BinaryPrimitives.ReadInt16LittleEndian(b[PackAt..]),
            SpecialAttack = b[SpecialAttackAt],
            SpecialDefense = b[SpecialDefenseAt],
            Icon = BinaryPrimitives.ReadInt16LittleEndian(b[IconAt..]),
            ArmorClass = (sbyte)b[ArmorClassAt],
            Movement = b[CombatRecords.Movement],
            Status = b[CombatRecords.Status],
            Allegiance = b[CombatRecords.Allegiance],
            Thac0 = (sbyte)b[CombatRecords.ToHit],
            Priority = b[PriorityAt],
            Flags = b[CombatRecords.Flags],
            Abilities = AbilityBytes.Read(b[CombatRecords.Abilities..]),
            Name = Encoding.Latin1.GetString(end < 0 ? name : name[..end]),
        };
        return new CombatantRecord(combatant, b.Slice(Unknown0EAt, Unknown0ELength).ToArray(), b[CombatRecords.Behaviour], name.ToArray());
    }

    public byte[] ToBytes()
    {
        var c = Combatant;
        var b = new byte[Size];
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(CombatRecords.HitPoints), c.HitPoints);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(CombatRecords.PsionicPoints), c.PsionicPoints);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(CombatRecords.CharacterIndex), c.CharacterIndex);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(IdAt), c.Id);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(ReadyItemAt), c.ReadyItem);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(WeaponAt), c.Weapon);
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(PackAt), c.Pack);
        Unknown0E.CopyTo(b, Unknown0EAt);
        b[SpecialAttackAt] = c.SpecialAttack;
        b[SpecialDefenseAt] = c.SpecialDefense;
        BinaryPrimitives.WriteInt16LittleEndian(b.AsSpan(IconAt), c.Icon);
        b[ArmorClassAt] = (byte)c.ArmorClass;
        b[CombatRecords.Movement] = c.Movement;
        b[CombatRecords.Status] = c.Status;
        b[CombatRecords.Allegiance] = c.Allegiance;
        b[CombatRecords.Behaviour] = Behaviour;
        b[CombatRecords.ToHit] = (byte)c.Thac0;
        b[PriorityAt] = c.Priority;
        b[CombatRecords.Flags] = c.Flags;
        AbilityBytes.Write(c.Abilities, b.AsSpan(CombatRecords.Abilities));
        NameBytes(c.Name, NameField).CopyTo(b, CombatRecords.NameOffset);
        return b;
    }

    /// <summary>
    /// The stored name field for a name: the original bytes when the name is unchanged, else the name zero-padded.
    /// </summary>
    private static byte[] NameBytes(string name, byte[] stored)
    {
        var text = Encoding.Latin1.GetBytes(name);
        var end = Array.IndexOf(stored, (byte)0);
        if (stored.AsSpan(0, end < 0 ? stored.Length : end).SequenceEqual(text))
        {
            return stored;
        }
        if (text.Length >= NameLength)
        {
            throw new InvalidOperationException($"A name has at most {NameLength - 1} characters.");
        }
        var field = new byte[NameLength];
        text.CopyTo(field, 0);
        return field;
    }
}
