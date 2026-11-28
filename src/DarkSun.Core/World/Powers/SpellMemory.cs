using System.Buffers.Binary;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

/// <summary>What the psionic bookkeeping of a member counts (sub_672AD): the disciplines in use and how many powers of each group the member has.</summary>
/// <param name="Used">The number of discipline groups in use (the flagged spheres, then each group a power of the member falls in).</param>
/// <param name="InUse">Whether each of the three groups is in use.</param>
/// <param name="Second">Powers of the second kind (record bit 6) per group.</param>
/// <param name="First">Powers of the first kind (neither bit 6 nor bit 7) per group.</param>
/// <param name="LevelsSpecial">The levels of the powers of the third kind (record bit 7) summed.</param>
/// <param name="LevelsSecond">The levels of the second kind summed.</param>
/// <param name="LevelsFirst">The levels of the first kind summed.</param>
public readonly record struct PsionicSummary(int Used, bool[] InUse, byte[] Second, byte[] First, int LevelsSpecial, int LevelsSecond, int LevelsFirst);

/// <summary>
/// What the party knows of spells and psionic powers: the spell bytes (the low nibble says the spell is held, the high nibble counts its uses), the
/// psionic bytes (bits 3 to 7 are the level of the power, bit 1 says it is prepared), the sphere words of each member and the per-level slot counters.
/// One implementation serves item use (<see cref="Inventory.IItemUseServices"/>) and character creation (<c>ICreationServices</c>).
/// </summary>
// orig: overlay 160 (spells): sub_68065 exe 0x5E075 (held), sub_6800C exe 0x5E01C (may be learnt), sub_683C7 exe 0x5E3D7 (learn), sub_683F1 exe 0x5E401
// (learn every spell of the classes), sub_70647 exe 0x66DF7 (overlay 168, the spell lists of a new level); overlay 159 (psionics): sub_66A82 exe 0x5C9B2
// (known), sub_66AB7 exe 0x5C9E7 (level), sub_67005 exe 0x5CF35 (one level more), sub_67079 exe 0x5CFA9 (one less), sub_67145 exe 0x5D075 (learn),
// sub_671DD exe 0x5D10D (forget), sub_672AD exe 0x5D1DD (the groups), sub_677CC exe 0x5D6FC (a power's name); the storage is the save's blocks 19
// (3800:0168, 4 x 0x8A), 20 (37F0:0077, 4 x 0x22), 21 (37F0:0000, 4 x 7) and 22 (DS:4AFD, 4 x 30)
// tests: FrontPanelTests
public sealed class SpellMemory
{
    /// <summary>The party members the tables hold.</summary>
    public const int Members = PartyRoster.Size;

    /// <summary>Spells a member's table holds.</summary>
    public const int Spells = 0x8A;

    /// <summary>Psionic powers a member's table holds.</summary>
    public const int Psionics = 0x22;

    private const int FirstPriestSpell = 0x45;

    /// <summary>The bytes of a member's sphere flags: three words and the chosen group.</summary>
    public const int SphereRow = 7;
    private const int ClassBytes = 0x21;
    private const int LevelBytes = 0x24;
    private const int PsionicRecord = 8;
    private const int PowerRecordsAt = 0x19C;
    private const int SpellRecord = 7;
    private const int MaxLevel = 30;
    private const int NoGroup = 0xFF;
    private const int DataSegment = 297312;

    private readonly GameWorld _world;
    private byte[] _power = new byte[1378];
    private byte[]? _names;

    /// <summary>The memory over a world; the tables of the executable come with <see cref="LoadTables"/> (without them every table reads as zeros).</summary>
    public SpellMemory(GameWorld world) => _world = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>Reads the power block (3FB9:0000, 1378 bytes) and the names' data segment out of the player's executable.</summary>
    // orig: 3FB9:0000 is exe 282512
    public void LoadTables(byte[] exe)
    {
        ArgumentNullException.ThrowIfNull(exe);
        _power = exe.AsSpan(282512, 1378).ToArray();
        _names = exe;
    }

    /// <summary>The sphere words of the four members, 7 bytes each (three words and the chosen group byte).</summary>
    // orig: 37F0:0000 (save block 21); word i of a member is 1 for each sphere flagged by the class mask
    public byte[] Spheres { get; set; } = new byte[Members * SphereRow];

    private byte[] SpellBytes => _world.CombatAi.Book.PartyBytes;

    private byte[] PsionicBytes => _world.CombatState.PowerFlags;

    // ---- spells

    /// <summary>The spell's byte for a party member.</summary>
    // orig: sub_711B2 exe 0x67BC2 (4239:0034): 3800:0168 + 0x8A * member + spell
    public byte SpellByte(int member, int spell) => SpellBytes[Index(member, spell)];

    /// <summary>Sets the spell's byte.</summary>
    public void SetSpellByte(int member, int spell, byte value) => SpellBytes[Index(member, spell)] = value;

    private static int Index(int member, int spell) =>
        (uint)member < Members && (uint)spell < Spells ? member * Spells + spell : throw new ArgumentOutOfRangeException(nameof(member), $"No spell {spell} of member {member}.");

    /// <summary>Whether the member holds the spell.</summary>
    // orig: sub_68065 exe 0x5E075 (AiPowerBook.Holds) for a party member
    public bool Holds(int member, int spell) => member is >= 0 and < Members && (uint)spell < Spells && _world.CombatAi.Book.Holds(member, spell);

    /// <summary>Whether the member may learn the spell: it does not hold it yet.</summary>
    // orig: sub_6800C exe 0x5E01C (41E8:0039): !sub_68065(member, spell)
    public bool CanLearn(int member, int spell) => !Holds(member, spell);

    /// <summary>The member holds the spell, its uses cleared.</summary>
    // orig: sub_683C7 exe 0x5E3D7 (41E8:0043): the byte becomes (byte &amp; 0xF0) | 1
    public void Learn(int member, int spell)
    {
        if (member is >= 0 and < Members && (uint)spell < Spells)
        {
            SetSpellByte(member, spell, (byte)((SpellByte(member, spell) & 0xF0) | 1));
        }
    }

    /// <summary>Gives the member every spell their classes know that they do not hold.</summary>
    // orig: sub_683F1 exe 0x5E401: the mask is the classes' (each of the three class bytes of the character record, 0 skipped, whose 3800:0118 mask has
    // bit 2) with the two low bits cleared, ORed; every spell whose class mask (3FB9:019D + 7 * spell, a dword) meets it and may be learnt is learnt
    public void LearnClassSpells(int member)
    {
        var mask = 0u;
        var record = _world.CombatRecords.CharacterOf(member);
        for (var i = 0; i < 3; i++)
        {
            var cls = (sbyte)record[ClassBytes + i];
            if (cls != 0 && (ClassMask(cls) & 2) != 0)
            {
                mask |= ClassMask(cls) & 0xFFFFFFFCu;
            }
        }
        for (var spell = 0; spell < Spells; spell++)
        {
            if ((SpellClassMask(spell) & mask) != 0 && CanLearn(member, spell))
            {
                Learn(member, spell);
            }
        }
    }

    /// <summary>The class mask the startup routine stores for a class (3800:0118 + 4 * class).</summary>
    private static uint ClassMask(int cls) => AiTables.ClassMask(cls);

    /// <summary>The classes a spell belongs to (the dword at 3FB9:019D + 7 * spell).</summary>
    private uint SpellClassMask(int spell)
    {
        var at = PowerRecordsAt + 1 + SpellRecord * spell;
        return at + 4 <= _power.Length ? BinaryPrimitives.ReadUInt32LittleEndian(_power.AsSpan(at)) : 0;
    }

    /// <summary>
    /// The spell lists of a member after their preserver or priest level changed: an arcane list is emptied and given the spells of its level
    /// (level 1: 7 and 8; 2 adds 9 and 11; 3 adds 15 and 22), a divine list is rebuilt from the class's spell masks.
    /// </summary>
    /// <param name="slot">The party slot.</param>
    /// <param name="preserverLevel">The preserver level (the level of the first class 11).</param>
    /// <param name="priestClass">The first priest, druid or ranger class.</param>
    /// <param name="arcane">Whether the preserver's level changed.</param>
    /// <param name="divine">Whether the priest's level changed.</param>
    // orig: sub_70647 exe 0x66DF7 (overlay 168; its switch on the last priest class has ten cases that all end the function): arcane: spells 0..0x44 are
    // cleared (both nibbles), then the level's spells are held by sub_683C7; divine: spells 0x45..0x89 are cleared, held (low nibble 1) when the class mask
    // bit (priest class + 1) of 3FB9:019D + 7 * spell is set, else left at 0
    public void SetUpSpellLists(int slot, int preserverLevel, int priestClass, bool arcane, bool divine)
    {
        if (slot is < 0 or >= Members)
        {
            return;
        }
        if (arcane)
        {
            for (var spell = 0; spell < FirstPriestSpell; spell++)
            {
                SetSpellByte(slot, spell, 0);
            }
            switch (preserverLevel)
            {
                case 3:
                    Learn(slot, 15);
                    Learn(slot, 22);
                    goto case 2;
                case 2:
                    Learn(slot, 9);
                    Learn(slot, 11);
                    goto case 1;
                case 1:
                    Learn(slot, 7);
                    Learn(slot, 8);
                    break;
            }
        }
        if (divine)
        {
            for (var spell = FirstPriestSpell; spell < Spells; spell++)
            {
                var flag = 1u << ((priestClass + 1) & 31);
                SetSpellByte(slot, spell, (byte)((SpellClassMask(spell) & flag) != 0 ? 1 : 0));
            }
        }
    }

    // ---- psionic powers

    /// <summary>The psionic byte of a member's power.</summary>
    // orig: 37F0:0077 + 0x22 * member + power
    public byte PsionicByte(int member, int power) => PsionicBytes[member * Psionics + power];

    private void SetPsionicByte(int member, int power, byte value) => PsionicBytes[member * Psionics + power] = value;

    /// <summary>Whether the actor has the power: a party member needs a level, anyone else has all.</summary>
    // orig: sub_66A82 exe 0x5C9B2 (41DD:0039; PsionicPermission.Knows)
    public bool Knows(int actor, int power) => _world.Psionics.Knows(actor, power);

    /// <summary>The level of a power: 1 for anyone but a party member.</summary>
    // orig: sub_66AB7 exe 0x5C9E7 (41DD:0093)
    public int Level(int actor, int power) => actor >= Members ? 1 : PsionicByte(actor, power) >> 3;

    /// <summary>One level more for a known power below level 30; whether it was raised.</summary>
    // orig: sub_67005 exe 0x5CF35 (41DD:005C): the five-bit level at bits 3..7 of 37F0:0077 + 0x22 * member + power
    public bool Enhance(int actor, int power)
    {
        if (!Knows(actor, power) || actor >= Members || Level(actor, power) >= MaxLevel)
        {
            return false;
        }
        SetLevel(actor, power, Level(actor, power) + 1);
        return true;
    }

    /// <summary>One level less for a known power above level 1; whether it was lowered.</summary>
    // orig: sub_67079 exe 0x5CFA9
    public bool Diminish(int actor, int power)
    {
        if (!Knows(actor, power) || actor >= Members || Level(actor, power) <= 1)
        {
            return false;
        }
        SetLevel(actor, power, Level(actor, power) - 1);
        return true;
    }

    private void SetLevel(int actor, int power, int level) =>
        SetPsionicByte(actor, power, (byte)((PsionicByte(actor, power) & 7) | (level & 0x1F) << 3));

    /// <summary>The record byte of a power in the psionic table (3FB9:0003 + 8 * power): bit 7 and bit 6 pick the kind, bits 0..5 the group.</summary>
    private int GroupByte(int power) => _power[3 + PsionicRecord * power];

    /// <summary>The psionic bookkeeping of a member.</summary>
    // orig: sub_672AD exe 0x5D1DD: the three group flags start from the nonzero sphere words (37F0:0000 + 7 * member + 2 * group); then every power the member
    // has: a record with bit 7 adds its level to the third sum and nothing else; one with bit 6 counts in the second kind of its group, adds its level to the
    // second sum and flags the group; any other counts in the first kind, adds to the first sum and flags the group; each newly flagged group is counted
    // C: the sums are bytes in the original (wrapping at 256)
    public PsionicSummary Summary(int member)
    {
        var inUse = new bool[3];
        var second = new byte[3];
        var first = new byte[3];
        byte special = 0, secondLevels = 0, firstLevels = 0;
        var used = 0;
        for (var group = 0; group < 3; group++)
        {
            if (BinaryPrimitives.ReadInt16LittleEndian(Spheres.AsSpan(member * SphereRow + group * 2)) != 0)
            {
                inUse[group] = true;
                used++;
            }
        }
        for (var power = 0; power < Psionics; power++)
        {
            if (!Knows(member, power))
            {
                continue;
            }
            var record = GroupByte(power);
            var level = (byte)Level(member, power);
            var group = record & 0x3F;
            if ((record & 0x80) != 0)
            {
                special += level;
                continue;
            }
            // UNCERTAIN: a group byte of 3 or more would write past the original's three-byte arrays; the table holds 0..2, and such a record is only summed here
            if ((record & 0x40) != 0)
            {
                if (group < 3)
                {
                    second[group]++;
                }
                secondLevels += level;
            }
            else
            {
                if (group < 3)
                {
                    first[group]++;
                }
                firstLevels += level;
            }
            if (group < 3 && !inUse[group])
            {
                inUse[group] = true;
                used++;
            }
        }
        return new PsionicSummary(used, inUse, second, first, special, secondLevels, firstLevels);
    }

    /// <summary>The group byte of a member: the chosen discipline group, 0xFF for none.</summary>
    // orig: 37F0:0006 + 7 * member
    public byte ChosenGroup(int member) => Spheres[member * SphereRow + 6];

    /// <summary>Gives a member a psionic power at level 1; a member who has it already is left alone.</summary>
    // orig: sub_67145 exe 0x5D075: when the member has no power of the first or second kind yet the chosen group becomes 0xFF; then the level rises from 0 to 1
    public void LearnPower(int member, int power)
    {
        if (member is < 0 or >= Members || Knows(member, power))
        {
            return;
        }
        var summary = Summary(member);
        if ((sbyte)summary.LevelsFirst + (sbyte)summary.LevelsSecond == 0)
        {
            Spheres[member * SphereRow + 6] = NoGroup;
        }
        SetLevel(member, power, Level(member, power) + 1);
    }

    /// <summary>Takes a level of a power away from a member who has it (the power is lost at level 0).</summary>
    // orig: sub_671DD exe 0x5D10D: when it is the only power of its group (the sum of the group's counts is 1) and the member's chosen group is that group
    // the chosen group becomes 0xFF; then the level falls by one
    public void ForgetPower(int member, int power)
    {
        if (member is < 0 or >= Members || !Knows(member, power))
        {
            return;
        }
        var summary = Summary(member);
        var group = GroupByte(power) & 0x3F;
        if (group < 3 && summary.Second[group] + summary.First[group] == 1 && Spheres[member * SphereRow + 6] == group)
        {
            Spheres[member * SphereRow + 6] = NoGroup;
        }
        SetLevel(member, power, Level(member, power) - 1);
    }

    /// <summary>The name of a psionic power.</summary>
    // orig: sub_677CC exe 0x5D6FC: the near pointer at 3FB9:0006 + 8 * power into the data segment (exe 297312); null without the executable
    public string? PowerName(int power)
    {
        if (_names is not { } exe || (uint)power >= Psionics)
        {
            return null;
        }
        var at = 6 + PsionicRecord * power;
        if (at + 2 > _power.Length)
        {
            return null;
        }
        var start = DataSegment + BinaryPrimitives.ReadUInt16LittleEndian(_power.AsSpan(at));
        if (start >= exe.Length)
        {
            return null;
        }
        var end = Array.IndexOf(exe, (byte)0, start);
        return System.Text.Encoding.Latin1.GetString(exe, start, (end < 0 ? exe.Length : end) - start);
    }

    // ---- the save

    /// <summary>The save block sizes: spell bytes, psionic bytes, sphere words, slot counters.</summary>
    public const int SpellBlock = Members * Spells, PsionicBlock = Members * Psionics, SphereBlock = Members * SphereRow, CounterBlock = Members * 30;

    /// <summary>The first byte of the counter block in the data segment.</summary>
    // orig: DS:4AFD
    public const int CounterAt = 0x4AFD;

    /// <summary>Loads the four blocks of a save.</summary>
    // orig: save_restore_bank blocks 19 (3800:0168), 20 (37F0:0077), 21 (37F0:0000) and 22 (DS:4AFD): raw copies
    public void Load(ReadOnlySpan<byte> spells, ReadOnlySpan<byte> psionics, ReadOnlySpan<byte> spheres, ReadOnlySpan<byte> counters)
    {
        Check(spells, SpellBlock);
        Check(psionics, PsionicBlock);
        Check(spheres, SphereBlock);
        Check(counters, CounterBlock);
        spells.CopyTo(SpellBytes);
        psionics.CopyTo(PsionicBytes);
        spheres.CopyTo(Spheres);
        for (var i = 0; i < CounterBlock; i++)
        {
            _world.ItemUse.SetMemoryByte(CounterAt + i, counters[i]);
        }
    }

    /// <summary>The four blocks as the save holds them.</summary>
    public (byte[] Spells, byte[] Psionics, byte[] Spheres, byte[] Counters) Save()
    {
        var counters = new byte[CounterBlock];
        for (var i = 0; i < CounterBlock; i++)
        {
            counters[i] = _world.ItemUse.MemoryByte(CounterAt + i);
        }
        return (SpellBytes.AsSpan(0, SpellBlock).ToArray(), PsionicBytes.AsSpan(0, PsionicBlock).ToArray(), Spheres.AsSpan(0, SphereBlock).ToArray(), counters);
    }

    private static void Check(ReadOnlySpan<byte> block, int size)
    {
        if (block.Length != size)
        {
            throw new ArgumentException($"A save block of {size} bytes was expected, not {block.Length}.");
        }
    }
}
