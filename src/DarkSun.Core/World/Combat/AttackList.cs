using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The attack list of a combatant: the graph of its records (sub_2BACD) as the combat code reads it. Entries are ten bytes: the
/// operation (+0), the parent entry (+1, the count in the first entry), the pool kind (+2), the record index (+4) and the property
/// that leads to it (+6). A weapon is an item entry held by the property 0x4E; armour by 0x4D.
/// </summary>
// orig: sub_2BACD exe 0x20ECD (ObjectGraphs.Collect); readers sub_635DF exe 0x58FBF and sub_6362A exe 0x5900A (matched), sub_65148 exe 0x5AE08
// (matched), sub_632AF exe 0x58C8F and sub_63381 exe 0x58D61 (matched); tests: AttackTests
public sealed class AttackList
{
    /// <summary>The property of the hand that holds a weapon.</summary>
    public const int WeaponProperty = 0x4E;

    /// <summary>The property of the body slot that holds armour.</summary>
    public const int ArmorProperty = 0x4D;


    public AttackList()
        : this(new byte[ObjectGraphs.BufferSize])
    {
    }

    /// <summary>A list over a buffer the caller owns (the AI collects its own).</summary>
    public AttackList(byte[] bytes) => Bytes = bytes;

    /// <summary>The entries (up to 80 of ten bytes).</summary>
    public byte[] Bytes { get; }

    /// <summary>The number of entries: the first entry's parent byte.</summary>
    public int Count => (sbyte)Bytes[1];

    public int Kind(int entry) => Bytes[entry * RdffHeader.Size + 2] | Bytes[entry * RdffHeader.Size + 3] << 8;

    public int Index(int entry) => (short)(Bytes[entry * RdffHeader.Size + 4] | Bytes[entry * RdffHeader.Size + 5] << 8);

    public int Property(int entry) => (short)(Bytes[entry * RdffHeader.Size + 6] | Bytes[entry * RdffHeader.Size + 7] << 8);

    public int Parent(int entry) => (sbyte)Bytes[entry * RdffHeader.Size + 1];

    /// <summary>Collects the list of an object into this buffer; returns the count.</summary>
    // orig: sub_2BACD exe 0x20ECD
    public int Collect(GameWorld world, int handle) => world.Contents.Graphs.Collect(handle, Bytes);

    /// <summary>
    /// The property of the slot an entry hangs from: the property of the entry just below the combatant, found by climbing the
    /// parents while the parent is not a combatant (kind 2). An entry at or below 0 answers its own property.
    /// </summary>
    // orig: sub_635DF exe 0x58FBF (matched)
    public int SlotProperty(int entry)
    {
        while (entry > 0 && Kind(Parent(entry)) != (int)ObjectKind.Combatant)
        {
            entry = Parent(entry);
        }
        return Property(entry);
    }

    /// <summary>
    /// The next weapon entry after <paramref name="previous"/> that fits the attack: an item held by the weapon property whose
    /// template range is 1 for a melee attack (distance 1) or above 1 for a ranged one. Counts the fitting entries; -1 when there is
    /// none, and always -1 when <paramref name="previous"/> is -1.
    /// </summary>
    // orig: sub_6362A exe 0x5900A (matched)
    // C: the range byte is read as a signed char
    public int NextWeapon(CombatRecords records, int previous, int distance, out int count)
    {
        var found = -1;
        count = 0;
        if (previous == -1)
        {
            return found;
        }
        for (var entry = 0; entry < Count; entry++)
        {
            if (Kind(entry) != (int)ObjectKind.Item || SlotProperty(entry) != WeaponProperty)
            {
                continue;
            }
            var range = (sbyte)records.Template(CombatRecords.Word(records.Item(Index(entry)), CombatRecords.ItemType))[CombatRecords.TypeRange];
            if (range <= 1 || distance <= 1)
            {
                if (range != 1 || distance > 1)
                {
                    continue;
                }
            }
            count++;
            if (entry <= previous || found != -1)
            {
                continue;
            }
            found = entry;
        }
        return found;
    }

    /// <summary>The index of the first item entry held in the ammunition slot (item slot 2); -1 when none.</summary>
    // orig: sub_65148 exe 0x5AE08 (matched): over the first <paramref name="count"/> entries
    public int FirstInSlot(CombatRecords records, int count, int slot)
    {
        var found = -1;
        for (var entry = 0; entry < count && found == -1; entry++)
        {
            if (Kind(entry) == (int)ObjectKind.Item && records.Item(Index(entry))[CombatRecords.ItemSlot] == slot)
            {
                found = entry;
            }
        }
        return found;
    }

    /// <summary>
    /// The ammunition left for an item: scans the quiver (item slot 1) entries when the template uses ammunition (flag 8); the count of
    /// the first nonempty one, the enchantment byte of the one it stopped at left in the scratch cell; with <paramref name="use"/> one
    /// is consumed. 999 when the weapon needs none.
    /// </summary>
    // orig: sub_632AF exe 0x58C8F (matched)
    public int Ammunition(GameWorld world, int item, int type, bool use)
    {
        var records = world.CombatRecords;
        var state = world.CombatState;
        var left = 999;
        state.AmmunitionEnchant = 0;
        if ((ushort)item < ObjectStore.NoObject && (ushort)type < ObjectStore.NoObject && (CombatRecords.Word(records.Template(type), CombatRecords.TypeFlags) & 8) > 0)
        {
            left = 0;
            for (var entry = 0; !(left != 0 || Count <= entry); entry++)
            {
                if (Kind(entry) != (int)ObjectKind.Item)
                {
                    continue;
                }
                var record = Index(entry);
                var ammo = records.Item(record);
                if (ammo[CombatRecords.ItemSlot] != 1)
                {
                    continue;
                }
                left = CombatRecords.Word(ammo, CombatRecords.ItemCount);
                state.AmmunitionEnchant = ammo[CombatRecords.ItemEnchant];
                if (use && left > 0)
                {
                    left = Consume(world, record, entry, 1);
                }
            }
        }
        return left;
    }

    /// <summary>
    /// Uses up ammunition: a stackable item (template flag 2 in the second flag byte) loses <paramref name="amount"/> and is released
    /// from the list when none is left; any other item is released at once. Returns the count left, 0 when it went.
    /// </summary>
    // orig: sub_63381 exe 0x58D61 (matched), releasing through sub_2BD76 (ObjectGraphs.Release)
    public int Consume(GameWorld world, int item, int entry, int amount)
    {
        var records = world.CombatRecords;
        var record = records.Item(item);
        var template = records.Template(CombatRecords.Word(record, CombatRecords.ItemType));
        if ((template[CombatRecords.TypeFlags2] & 2) != 0)
        {
            var count = CombatRecords.Word(record, CombatRecords.ItemCount);
            if (count == 0 || (count = (short)(count - amount)) > 0)
            {
                if (count != 0)
                {
                    CombatRecords.SetWord(record, CombatRecords.ItemCount, count);
                }
                return CombatRecords.Word(record, CombatRecords.ItemCount);
            }
            CombatRecords.SetWord(record, CombatRecords.ItemCount, count);
        }
        world.Contents.Graphs.Release(Bytes, entry);
        return 0;
    }
}
