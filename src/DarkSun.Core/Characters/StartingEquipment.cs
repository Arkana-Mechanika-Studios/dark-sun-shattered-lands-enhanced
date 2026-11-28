using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Characters;

/// <summary>
/// The equipment a new party member starts with: the items of a range of the class equipment table (38CE:0000, three bytes an item: the item
/// template and the slot it goes to), the range chosen by the character's class flags, each made on a free handle and moved into the member's
/// hands or pack.
/// </summary>
// orig: sub_70A18 exe 0x671C8 (member; mechanical asm, overlay 168; called by sub_70C51 exe 0x67401); the table is 38CE:0000
// (exe 0x3E0E0); the item made is gpldisk_ictrl_check (RdffInstantiator.Instantiate, exe 0x68000) with the record tag from sub_71F94 (exe 0x68A24: the
// hex text of 0xFF and the first two characters of the tag text, "RDFF") and priority 7; tests: StartingEquipmentTests
public sealed class StartingEquipment(GameWorld world, CreationTables tables, Func<int, int, int, int> instantiate)
{
    private const int TableSegment = 0x38CE;
    private const int TableStride = 3;
    private const int InstantiatePriority = 7;

    private const int ItemTemplate = 10;

    private const int NoClass = 0x18;
    // a thri-kreen takes one fixed table entry
    private const int ThriKreenRace = (int)Race.ThriKreen;
    private const int ThriKreenItem = 0x1C;

    // the class flag bits that pick a range of the table, in the order the original tests them: flag mask, first item, last item
    private static readonly (int Mask, int First, int Last)[] Ranges =
    [
        (0x20, 8, 0xC),
        (0x40, 0, 2),
        (0x200, 3, 7),
        (0xF, 0xD, 0x10),
        (0x400, 0x11, 0x13),
        (0x100, 0x14, 0x17),
        (0x80, 0x1A, 0x1B),
    ];

    /// <summary>
    /// Makes the member's starting equipment: for each table entry of the member's range an item is made on a free handle and moved into the member's
    /// slot; an entry that cannot be made or placed is dropped (the item made is released).
    /// </summary>
    /// <param name="member">the party member's handle (0..3)</param>
    // orig: sub_70A18 exe 0x671C8: the range (first, last) is (0x18, 0x19) unless race 8 (0x1C, 0x1C) or the first class flag set in the order 0x20 (8..0xC),
    // 0x40 (0..2), 0x200 (3..7), the low nibble (0xD..0x10), 0x400 (0x11..0x13), 0x100 (0x14..0x17), 0x80 (0x1A..0x1B); for each entry the previous
    // handle is released (sub_2A0A5), a handle taken from the actors' free list (sub_2A137; none: next entry), the item made under it (failure: next
    // entry), the item's template record's flags word (a word at the item record +10 names the template; flags & 3 set: the weapon link 78, else the
    // ready link 77), both contents collected (sub_2BACD), the item moved into the member's slot (sub_2C18C) when its template is below 9999, else, or
    // when the move fails, its graph released (sub_2BD76); the last handle is released at the end
    // C: the table's template is a signed word and its slot a signed byte; the template compare is signed
    // DIVERGENCE: a template index beyond the template pool reads 0 for its flags (the original reads past the pool)
    public void Give(int member)
    {
        var (first, last) = Range(member);
        var freeLists = world.Resolver.FreeLists;
        var handle = ObjectStore.NoObject;
        for (var entry = first; entry <= last; entry++)
        {
            if (handle != ObjectStore.NoObject)
            {
                world.Resolver.Release(handle);
            }
            handle = freeLists.Pop(CatalogList.Actors);
            if (handle == ObjectStore.NoObject)
            {
                continue;
            }
            var template = BinaryPrimitives.ReadInt16LittleEndian(tables.Bytes(TableSegment, entry * TableStride, 2));
            if (instantiate(handle, template, InstantiatePriority) != 0)
            {
                continue;
            }
            var itemTemplate = ItemTemplateOf(handle);
            var link = (TemplateFlags(itemTemplate) & 3) != 0 ? ObjectStore.WeaponLink : ObjectStore.ReadyLink;
            var item = world.Contents.Gather(handle);
            var holder = world.Contents.Gather(member);
            var slot = (sbyte)tables.Byte(TableSegment, entry * TableStride + 2);
            if (itemTemplate >= ObjectStore.NoObject || !world.Contents.Move(item, 0, slot, holder, link))
            {
                world.Contents.Graphs.Release(item.Graph, 0);
            }
        }
        if (handle != ObjectStore.NoObject)
        {
            world.Resolver.Release(handle);
        }
    }

    // the table range for the member's class flags and race
    private (int First, int Last) Range(int member)
    {
        var character = CharacterRecord(member);
        if (character[CombatRecords.Race] == ThriKreenRace)
        {
            return (ThriKreenItem, ThriKreenItem);
        }
        var flags = BinaryPrimitives.ReadInt16LittleEndian(character[CombatRecords.ClassFlags..]);
        foreach (var (mask, first, last) in Ranges)
        {
            if ((flags & mask) != 0)
            {
                return (first, last);
            }
        }
        return (NoClass, NoClass + 1);
    }

    // the member's character record: the catalog entry's index is its combat record, whose word +4 is the character
    private Span<byte> CharacterRecord(int member)
    {
        var objects = world.Objects;
        var combat = objects.Pool(ObjectKind.Combatant) ?? throw new ScriptUnsupportedException("The Combatant pool is not loaded.");
        var characters = objects.Pool(ObjectKind.Character) ?? throw new ScriptUnsupportedException("The Character pool is not loaded.");
        var combatSize = objects.Layout.Stride(ObjectKind.Combatant);
        var characterSize = objects.Layout.Stride(ObjectKind.Character);
        var character = BinaryPrimitives.ReadInt16LittleEndian(combat.AsSpan(objects.Entry(member).Index * combatSize + CombatRecords.CharacterIndex));
        return characters.AsSpan(character * characterSize, characterSize);
    }

    // the template index in the made item's record (word +10)
    private short ItemTemplateOf(int handle)
    {
        var items = world.Objects.Pool(ObjectKind.Item) ?? throw new ScriptUnsupportedException("The Item pool is not loaded.");
        return BinaryPrimitives.ReadInt16LittleEndian(items.AsSpan(world.Objects.Entry(handle).Index * world.Objects.Layout.Stride(ObjectKind.Item) + ItemTemplate));
    }

    // the template record's flags word (+0)
    private ushort TemplateFlags(short template)
    {
        var templates = world.Objects.Pool(ObjectKind.ItemTemplate) ?? throw new ScriptUnsupportedException("The ItemTemplate pool is not loaded.");
        var at = template * world.Objects.Layout.Stride(ObjectKind.ItemTemplate);
        return (uint)at + 2 <= templates.Length ? BinaryPrimitives.ReadUInt16LittleEndian(templates.AsSpan(at)) : (ushort)0;
    }
}
