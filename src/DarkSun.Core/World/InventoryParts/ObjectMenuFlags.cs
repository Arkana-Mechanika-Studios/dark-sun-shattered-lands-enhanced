using DarkSun.Core.Items;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Inventory;

/// <summary>
/// The flag byte of the menu a party member's object offers for an object handle (the interaction menu of overlay 162), and the part of it that an
/// item record alone decides.
/// </summary>
// orig: overlay 162 sub_6983D exe 0x5F8FD (named symbolic assembly, read against it) and sub_69761 exe 0x5F821 (matched); tests: ObjectMenuFlagsTests
// UNCERTAIN: the names of the flags are guesses from what sets them; the byte is the original's menu enable mask
public sealed class ObjectMenuFlags(GameWorld world, ItemTrade trade)
{
    /// <summary>The flag of an item whose template is not too big to be taken (template class bit 0x20 clear).</summary>
    public const byte Takeable = 0x01;

    /// <summary>The handle is a creature (a combatant), not an item.</summary>
    public const byte Creature = 0x08;

    /// <summary>A door, gate or other icon the party can use (template flag +15 &amp; 1).</summary>
    public const byte Usable = 0x10;

    /// <summary>A container (template flag +15 &amp; 8).</summary>
    public const byte Container = 0x40;

    private const int ItemFlags = 8;
    private const int NamedItemFlags = 0x80;
    private const int CountField = 6;
    private const int IconField = CombatRecords.ItemIcon;
    private const int SpecialField = CombatRecords.ItemSpecial;
    private const int QuantityField = CombatRecords.ItemCount;
    private const int NameField = CombatRecords.ItemName;
    private const int EquipmentMask = 0x13;

    /// <summary>The world whose records are read.</summary>
    public GameWorld World { get; } = world ?? throw new ArgumentNullException(nameof(world));

    private CombatRecords Records => World.CombatRecords;

    /// <summary>
    /// The part of the flags that an item record decides: 8 when it is a stack of more than one, carries a special byte, is a counted item whose
    /// template has the quantity flag, has an equipment class in its template (flags 0x13) or the template's flag 0x80; 0x80 when it has a name
    /// (the last test wins over the others).
    /// </summary>
    /// <param name="item">the item pool index; -1 for none</param>
    // orig: sub_69761 exe 0x5F821 (matched): r_cx from the item record (+6 > 1, +15, +2 with template +15 &amp; 2) and the template record (+0 &amp; 0x13, +15 &amp; 0x80),
    // 0x80 for a name word (+18) below 0x270F
    // C: the stack test is a signed compare, the template index and the name word are unsigned
    public int ForItem(int item)
    {
        if (item == -1)
        {
            return 0;
        }
        var flags = 0;
        var record = Records.Item(item);
        var template = (ushort)CombatRecords.Word(record, CombatRecords.ItemType);
        var known = template < ObjectStore.NoObject;
        if (CombatRecords.Word(record, CountField) > 1 || record[SpecialField] != 0)
        {
            flags = ItemFlags;
        }
        if (known && CombatRecords.Word(record, QuantityField) != 0 && (Records.Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Quantity) != 0)
        {
            flags = ItemFlags;
        }
        if (known && (CombatRecords.Word(Records.Template(template), CombatRecords.TypeFlags) & EquipmentMask) != 0)
        {
            flags = ItemFlags;
        }
        if (known && (Records.Template(template)[CombatRecords.TypeFlags2] & ItemTemplateFlags.Armor) != 0)
        {
            flags = ItemFlags;
        }
        if ((ushort)CombatRecords.Word(record, NameField) < ObjectStore.NoObject)
        {
            flags = NamedItemFlags;
        }
        return flags;
    }

    /// <summary>The menu flag byte for an object handle: what its item (if any) allows, and that it is a creature.</summary>
    /// <param name="handle">the object handle</param>
    // orig: sub_6983D exe 0x5F8FD: sub_7CA20 through 4281:0052, the catalog cell 3972:0C36 / 0C37 of the handle, sub_69761, the template flags +15 &amp; 8 (0x40)
    // and &amp; 1 (0x10, but 0x10 alone for a door or gate icon: sub_6C6B3 through 4211:0089 of the actor record's template word DS:66AE), the template class
    // +8 &amp; 0x20 (1, and the item's icon word +12 filled from the actor record's bitmap word DS:66AC when it is 0), creatures (kind 2) 8
    // C: a door or gate icon assigns the byte 0x10, dropping the flags gathered before it; the other 0x10 case ORs it in
    public byte For(int handle)
    {
        byte flags = 0;
        var template = trade.ResolveItemTemplate(handle);
        var (kind, index) = World.Objects.Entry(handle);
        if (kind == ObjectKind.Item && (ushort)index < ObjectStore.NoObject)
        {
            flags |= (byte)ForItem(index);
            if ((ushort)template < ObjectStore.NoObject)
            {
                var row = Records.Template(template);
                if ((row[CombatRecords.TypeFlags2] & ItemTemplateFlags.Container) != 0)
                {
                    flags |= Container;
                }
                if ((row[CombatRecords.TypeClass] & 0x20) == 0)
                {
                    flags |= Takeable;
                    var record = Records.Item(index);
                    if (CombatRecords.Word(record, IconField) == 0)
                    {
                        CombatRecords.SetWord(record, IconField, World.Actors.BitmapId(handle));
                    }
                }
                if ((row[CombatRecords.TypeFlags2] & 1) != 0)
                {
                    flags = Portals.IsPortalIcon(World.Actors.Template(handle)) ? Usable : (byte)(flags | Usable);
                }
            }
        }
        if (kind == ObjectKind.Combatant && (ushort)index < ObjectStore.NoObject)
        {
            flags |= Creature;
        }
        return flags;
    }
}
