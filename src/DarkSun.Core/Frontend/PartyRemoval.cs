using System.Buffers.Binary;
using DarkSun.Core.Characters;
using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Frontend;

/// <summary>
/// Removes a character from the party: the character is exported to the saved-character file, the leader passes to another member when it was the leader, the
/// character's actor leaves the world and its slot is emptied (status, sphere flags, powers).
/// </summary>
/// <param name="world">the world</param>
/// <param name="roster">the roster, whose selected entry names the slot when the removal comes from the roster window</param>
/// <param name="screen">the roster window, whose name field shows the entry</param>
/// <param name="export">the export to the saved-character file</param>
// orig: sub_5F38C exe 0x5487C (matched); tests: PartyRemovalTests
public sealed class PartyRemoval(GameWorld world, CharacterRoster roster, IRosterScreen screen, CharacterExport export)
{
    private const byte GoneStatus = 8;
    private const int Powers = SpellMemory.Psionics;
    private const int SphereWords = 3;
    private const int RemoveMode = 1;

    /// <summary>Removes a character from the party.</summary>
    /// <param name="fromRoster">true: the slot is the chunk number of the roster's selected entry (the entry's name goes to the name field first); false: the slot is the selected actor of the party screens</param>
    // orig: sub_5F38C exe 0x5487C (flag): the flag set: sub_3D896 (the roster window, 0xFA4, the name of the entry at the selected row of the entries, DS:4932 + 0x33 * row + 4) and
    // the slot is the entry's word +2; else the slot is 3931:025B; sub_70113 (slot); when 3781:0369 (the selected actor) is the slot: the first member 0..3 whose catalog cell
    // 3972:0C36 + 3 * member is not 0 and who is not the selected actor goes to sub_28850 (member, 0) and the search ends; sub_2E839 (the visible index of the slot,
    // DS:6695 + 32 * slot, 1, 0); the status 3972:0333 + slot = 8; the three words of the sphere flags 37F0:0000 + 7 * slot + 2 * n = 0; sub_671DD (slot, n) for n 0 to 0x21
    // C: the entry is the one at the selected row without the roster's scroll position (as the delete); the selected actor is read again for each member, so the
    // search ends at the first member that is not it whether or not the selection succeeds (a member who is not in condition is not selected)
    // DIVERGENCE: a selection outside the entries (-1) reads as an empty entry, where the original reads the memory before the allocation
    public void Remove(bool fromRoster)
    {
        int slot;
        if (fromRoster)
        {
            var entry = (uint)roster.Selected < CharacterRoster.Capacity ? roster.Entries[roster.Selected] : RosterEntry.Empty;
            screen.SetNameField(entry.Name);
            slot = entry.Resource;
        }
        else
        {
            slot = world.Inventory.State.SelectedActor;
        }
        export.Export(slot);
        if (world.Registers.SelectedActor == slot)
        {
            for (var member = 0; member < PartyRoster.Size; member++)
            {
                if (world.Objects.Entry(member).Kind != ObjectKind.None && world.Registers.SelectedActor != member)
                {
                    world.Flow.End.SelectMember(member, false);
                    break;
                }
            }
        }
        world.Removal.Remove(world.Actors.VisibleIndex(slot), RemoveMode, 0);
        world.Statuses.SetAt(slot, GoneStatus);
        for (var word = 0; word < SphereWords; word++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(world.Spells.Spheres.AsSpan(slot * SpellMemory.SphereRow + word * 2), 0);
        }
        for (var power = 0; power < Powers; power++)
        {
            world.Spells.ForgetPower(slot, power);
        }
    }
}
