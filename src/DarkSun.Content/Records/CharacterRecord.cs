using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.World.Combat;

namespace DarkSun.Content.Records;

/// <summary>
/// The 71-byte character record (the project's catalogue of names DsCharacter71): a <see cref="Character"/> and the bytes whose
/// meaning is not established, kept so the record writes back exactly.
/// </summary>
/// <param name="ExternalIdBytes">the two bytes at +16, the character's external id word (<c>CombatRecords.CharacterExternalId</c>); kept as bytes so the record writes back exactly</param>
/// <param name="Unknown14">bytes +20..+23</param>
// orig: the character pool DS:1661 (SAVE/6, 17 records, size cell exe 0x3EA34), stride 71 and base HP +8 at exe 0x1EB39;
// tests: CharacterSaveTests
// UNCERTAIN: only the base HP field (+8) is confirmed from the original's code; the other fields are named from how saved data and the game's screens use them, not from code that reads them.
public sealed record CharacterRecord(Character Character, byte[] ExternalIdBytes, byte[] Unknown14)
{
    public const int Size = 71;

    private const int ExperienceAt = 0;
    private const int HighestExperienceAt = 4;
    private const int BaseHitPointsAt = 8;
    private const int HighestHitPointsAt = 10;
    private const int BasePsionicPointsAt = 12;
    private const int IdAt = 14;
    private const int LegalClassesAt = 18;
    private const int RaceAt = 24;
    private const int GenderAt = 25;
    private const int AlignmentAt = 26;
    private const int AbilitiesAt = 27;
    private const int ClassIdsAt = 33;
    private const int ClassLevelsAt = 36;
    private const int ArmorClassAt = 39;
    private const int MovementAt = 40;
    private const int MagicResistanceAt = 41;
    private const int BlowsAt = 42;
    private const int AttackCountsAt = 43;
    private const int AttackDiceAt = 46;
    private const int AttackSidesAt = 49;
    private const int AttackBonusesAt = 52;
    private const int SavingThrowsAt = 55;
    private const int SavingThrowCount = 5;
    private const int AllegianceAt = 60;
    private const int SizeAt = 61;
    private const int SpellGroupAt = 62;
    private const int HighestLevelsAt = 63;
    private const int SoundEffectAt = 66;
    private const int AttackSoundAt = 68;
    private const int PsionicGroupAt = 70;
    private const int ClassSlots = 3;

    private const int ExternalIdLength = 2;

    // The bytes whose meaning is not established sit at +20 (4 bytes).
    private const int Unknown14At = 20;
    private const int Unknown14Length = 4;

    public static CharacterRecord Read(ReadOnlySpan<byte> b)
    {
        if (b.Length != Size)
        {
            throw new InvalidDataException($"A character record has {Size} bytes, not {b.Length}.");
        }
        var character = new Character
        {
            Experience = BinaryPrimitives.ReadUInt32LittleEndian(b[ExperienceAt..]),
            HighestExperience = BinaryPrimitives.ReadUInt32LittleEndian(b[HighestExperienceAt..]),
            BaseHitPoints = BinaryPrimitives.ReadUInt16LittleEndian(b[BaseHitPointsAt..]),
            HighestHitPoints = BinaryPrimitives.ReadUInt16LittleEndian(b[HighestHitPointsAt..]),
            BasePsionicPoints = BinaryPrimitives.ReadUInt16LittleEndian(b[BasePsionicPointsAt..]),
            Id = BinaryPrimitives.ReadUInt16LittleEndian(b[IdAt..]),
            LegalClasses = BinaryPrimitives.ReadUInt16LittleEndian(b[LegalClassesAt..]),
            Race = (Race)b[RaceAt],
            Gender = (Gender)b[GenderAt],
            Alignment = b[AlignmentAt],
            Abilities = AbilityBytes.Read(b[AbilitiesAt..]),
            Classes = ReadClasses(b),
            BaseArmorClass = (sbyte)b[ArmorClassAt],
            BaseMovement = b[MovementAt],
            MagicResistance = b[MagicResistanceAt],
            Blows = b[BlowsAt],
            Attacks = ReadAttacks(b),
            SavingThrows = b.Slice(SavingThrowsAt, SavingThrowCount).ToArray(),
            Allegiance = b[AllegianceAt],
            Size = b[SizeAt],
            SpellGroup = b[SpellGroupAt],
            SoundEffect = BinaryPrimitives.ReadUInt16LittleEndian(b[SoundEffectAt..]),
            AttackSound = BinaryPrimitives.ReadUInt16LittleEndian(b[AttackSoundAt..]),
            PsionicGroup = b[PsionicGroupAt],
        };
        return new CharacterRecord(character, b.Slice(CombatRecords.CharacterExternalId, ExternalIdLength).ToArray(), b.Slice(Unknown14At, Unknown14Length).ToArray());
    }

    /// <summary>Class ids, levels and highest levels, three of each.</summary>
    private static ClassLevel[] ReadClasses(ReadOnlySpan<byte> b)
    {
        var classes = new ClassLevel[ClassSlots];
        for (var k = 0; k < ClassSlots; k++)
        {
            classes[k] = new ClassLevel((CharacterClass)(sbyte)b[ClassIdsAt + k], b[ClassLevelsAt + k], b[HighestLevelsAt + k]);
        }
        return classes;
    }

    /// <summary>Attack counts, dice, sides and bonuses, three of each.</summary>
    private static Attack[] ReadAttacks(ReadOnlySpan<byte> b)
    {
        var attacks = new Attack[ClassSlots];
        for (var k = 0; k < ClassSlots; k++)
        {
            attacks[k] = new Attack(b[AttackCountsAt + k], b[AttackDiceAt + k], b[AttackSidesAt + k], (sbyte)b[AttackBonusesAt + k]);
        }
        return attacks;
    }

    public byte[] ToBytes()
    {
        var c = Character;
        if (c.Classes.Count != ClassSlots || c.Attacks.Count != ClassSlots || c.SavingThrows.Count != SavingThrowCount)
        {
            throw new InvalidOperationException("A character record has three classes, three attacks and five saves.");
        }
        var b = new byte[Size];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(ExperienceAt), c.Experience);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(HighestExperienceAt), c.HighestExperience);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(BaseHitPointsAt), c.BaseHitPoints);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(HighestHitPointsAt), c.HighestHitPoints);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(BasePsionicPointsAt), c.BasePsionicPoints);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(IdAt), c.Id);
        ExternalIdBytes.CopyTo(b, CombatRecords.CharacterExternalId);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(LegalClassesAt), c.LegalClasses);
        Unknown14.CopyTo(b, Unknown14At);
        b[RaceAt] = (byte)c.Race;
        b[GenderAt] = (byte)c.Gender;
        b[AlignmentAt] = c.Alignment;
        AbilityBytes.Write(c.Abilities, b.AsSpan(AbilitiesAt));
        for (var k = 0; k < ClassSlots; k++)
        {
            b[ClassIdsAt + k] = (byte)c.Classes[k].Class;
            b[ClassLevelsAt + k] = c.Classes[k].Level;
            b[HighestLevelsAt + k] = c.Classes[k].HighestLevel;
            b[AttackCountsAt + k] = c.Attacks[k].Count;
            b[AttackDiceAt + k] = c.Attacks[k].Dice;
            b[AttackSidesAt + k] = c.Attacks[k].Sides;
            b[AttackBonusesAt + k] = (byte)c.Attacks[k].Bonus;
        }
        b[ArmorClassAt] = (byte)c.BaseArmorClass;
        b[MovementAt] = c.BaseMovement;
        b[MagicResistanceAt] = c.MagicResistance;
        b[BlowsAt] = c.Blows;
        c.SavingThrows.ToArray().CopyTo(b, SavingThrowsAt);
        b[AllegianceAt] = c.Allegiance;
        b[SizeAt] = c.Size;
        b[SpellGroupAt] = c.SpellGroup;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(SoundEffectAt), c.SoundEffect);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(AttackSoundAt), c.AttackSound);
        b[PsionicGroupAt] = c.PsionicGroup;
        return b;
    }
}

/// <summary>The six ability bytes in record order (STR DEX CON INT WIS CHA), shared by the character and combat records.</summary>
internal static class AbilityBytes
{
    public static Abilities Read(ReadOnlySpan<byte> b) => new(b[0], b[1], b[2], b[3], b[4], b[5]);

    public static void Write(Abilities a, Span<byte> b)
    {
        b[0] = a.Strength;
        b[1] = a.Dexterity;
        b[2] = a.Constitution;
        b[3] = a.Intelligence;
        b[4] = a.Wisdom;
        b[5] = a.Charisma;
    }
}
