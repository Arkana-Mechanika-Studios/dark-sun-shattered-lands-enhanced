using System.Buffers.Binary;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// Typed reads and writes of the record pools the combat code touches by offset: the combat record (58 bytes), the character record
/// (71), the item record (21) and the item template (20). The names are established by the combat code's use of each byte.
/// </summary>
// orig: the pools DS:1665 (combat), DS:1661 (character), DS:165D (item), DS:1669 (item template), DS:166D (name, 25 bytes)
// UNCERTAIN: the field names are inferred from how sub_62639, sub_62E5A, sub_633F3 and their helpers use the bytes
public sealed class CombatRecords(ObjectStore objects)
{
    // combat record
    public const int HitPoints = 0;
    public const int PsionicPoints = 2;
    public const int CharacterIndex = 4;

    /// <summary>The creature's external id: a template number, negative for a character of the party (the original's word +6).</summary>
    public const int ExternalId = 6;

    /// <summary>The same word under its old name; the frozen recorder sources under oracle/contracts still read it. Use <see cref="ExternalId"/>.</summary>
    public const int TemplateId = ExternalId;
    public const int Movement = 27;
    public const int Status = 28;
    public const int Allegiance = 29;

    /// <summary>The allegiance value of the party's side.</summary>
    public const byte PartyAllegiance = 1;

    /// <summary>The allegiance value of the hostile side.</summary>
    public const byte HostileAllegiance = 2;
    public const int Behaviour = 30;
    public const int ToHit = 31;
    public const int Flags = 33;
    public const int Abilities = 34;

    /// <summary>Where the combat record's name starts.</summary>
    public const int NameOffset = 40;

    /// <summary>The characters a combat record's name holds (the record layout's name field).</summary>
    public const int NameLength = 16;

    /// <summary>The bytes the interface reads as the name field: the 16 characters and the two bytes after them, which the facing word at +56 shares.</summary>
    public const int NameFieldLength = 18;

    /// <summary>The combat record's facing word (0..7); the call map names it combat+0x38, and the 18-byte name field of the record layout overlaps it.</summary>
    // orig: combat+0x38, written by sub_62639; ObjectStore's layout has the name at +40 for 16 bytes, so +56 is a word of its own
    public const int Facing = 56;

    // character record
    public const int ExperienceValue = 4;

    /// <summary>The character's base hit points (word +8): what rest and healing restore up to.</summary>
    public const int BaseHitPoints = 8;

    /// <summary>The character's base psionic points (word +12).</summary>
    public const int BasePsionicPoints = 12;

    /// <summary>The character's external id (the same id as the combat record's word +6): nonzero when the slot holds a character, which is how the screens test that a party member is there.</summary>
    public const int CharacterExternalId = 16;

    public const int ClassFlags = 18;
    public const int Race = 24;

    /// <summary>The character's base strength (signed byte +27), which the derived strength in the combat record goes back to.</summary>
    public const int BaseStrength = 27;

    /// <summary>The character's own allegiance (byte +60), which a creature gets back when a charm ends.</summary>
    public const int CharacterAllegiance = 60;
    public const int ClassIds = 33;
    public const int ClassLevels = 36;
    public const int BaseArmorClass = 39;
    public const int Blows = 42;
    public const int AttackCounts = 43;
    public const int AttackDice = 46;
    public const int AttackSides = 49;
    public const int AttackBonuses = 52;
    public const int AttackSound = 68;

    // item record
    public const int ItemId = 0;
    public const int ItemCount = 2;

    /// <summary>The item record's value word.</summary>
    public const int ItemValue = 6;

    /// <summary>The item record's icon word (0 or 9999 until an icon is first looked up).</summary>
    public const int ItemIcon = 12;

    public const int ItemType = 10;
    public const int ItemCooldown = 14;
    public const int ItemSpecial = 15;
    public const int ItemSlot = 17;
    public const int ItemName = 18;
    public const int ItemEnchant = 20;
    public const int ItemPriorityByte = 16;

    // item template
    public const int TypeFlags = 0;
    public const int TypeWord2 = 2;
    public const int TypeWeight = 4;
    public const int TypeHitPoints = 6;
    public const int TypeClass = 8;
    public const int TypeRange = 10;
    public const int TypeRate = 11;
    public const int TypeSides = 12;
    public const int TypeDice = 13;
    public const int TypeDamageBonus = 14;
    public const int TypeFlags2 = 15;
    public const int TypeArmor = 18;

    public ObjectStore Objects { get; } = objects;

    /// <summary>The catalog's kind of a handle.</summary>
    public ObjectKind Kind(int handle) => Objects.Entry(handle).Kind;

    /// <summary>The combat record of a pool index.</summary>
    public Span<byte> Combatant(int index) => Record(ObjectKind.Combatant, index);

    /// <summary>
    /// The status byte of the combat record numbered <paramref name="index"/>, read as the original reads it: at the 16-bit offset index * 58 + 28
    /// of the pool, also for a number the pool does not hold (an item's pool index); a byte beyond the pool reads as 0, not standing.
    /// </summary>
    // DIVERGENCE: beyond the pool the original reads whatever memory follows it; 0 is a status other than Okay, as all but one value of
    // such a byte would be (see GameWorld.StatRoll for the same rule on the ability scores)
    public byte StatusAt(int index)
    {
        var pool = Objects.Pool(ObjectKind.Combatant) ?? throw new Scripting.ScriptUnsupportedException("The Combatant pool is not loaded.");
        var at = (ushort)((ushort)(index * Objects.Layout.Stride(ObjectKind.Combatant)) + Status);
        return at < pool.Length ? pool[at] : (byte)0;
    }

    public Span<byte> Character(int index) => Record(ObjectKind.Character, index);

    public Span<byte> Item(int index) => Record(ObjectKind.Item, index);

    public Span<byte> Template(int index) => Record(ObjectKind.ItemTemplate, index);

    public Span<byte> Name(int index) => Record(ObjectKind.Name, index);

    /// <summary>The combat record of a handle (its catalog index).</summary>
    public Span<byte> CombatantOf(int handle) => Combatant(Objects.Entry(handle).Index);

    /// <summary>The character record index a combatant's record names.</summary>
    public int CharacterOfCombatant(int combatIndex) => BinaryPrimitives.ReadInt16LittleEndian(Combatant(combatIndex)[CharacterIndex..]);

    /// <summary>The character record of a handle through its combat record, as the combat code reads it (no range check).</summary>
    public Span<byte> CharacterOf(int handle) => Character(CharacterOfCombatant(Objects.Entry(handle).Index));

    public static short Word(ReadOnlySpan<byte> record, int offset) => BinaryPrimitives.ReadInt16LittleEndian(record[offset..]);

    public static void SetWord(Span<byte> record, int offset, int value) => BinaryPrimitives.WriteInt16LittleEndian(record[offset..], (short)value);

    private Span<byte> Record(ObjectKind kind, int index)
    {
        var pool = Objects.Pool(kind) ?? throw new Scripting.ScriptUnsupportedException($"The {kind} pool is not loaded.");
        var stride = Objects.Layout.Stride(kind);
        return pool.AsSpan(index * stride, stride);
    }
}
