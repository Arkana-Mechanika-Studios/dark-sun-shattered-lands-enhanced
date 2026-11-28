using DarkSun.Core.Characters;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The roster's ADD: the saved character the selected row names is loaded into the party slot the roster was opened for, takes its place in the world beside the
/// party (or parked off the map when it does not lead) and starts with the rest counters and orders of a new arrival.
/// </summary>
// orig: overlay 153: sub_5F142 exe 0x54632 (named symbolic assembly, read against it); the saved character comes from sub_71419 / sub_71455 (ISavedCharacterFile), the
// name field from sub_3D896 (IRosterScreen), the spell tables from 4239:0025 (sub_7110E, SlotSpellChunks.Load), the placement from sub_6C4F2 (4211:00AC, CombatStart.
// FreeSpotNear), the object from sub_2E48A (ActorCreation.Create), the rest counters from sub_6C605 (4211:0093, RestCache.Rebuild) and the order list from sub_2A793;
// tests: RosterWindowTests
public sealed class RosterMemberAdd(GameWorld world, CharacterRoster roster, IRosterScreen screen, ISavedCharacterFile file, SlotSpellChunks spells)
{
    /// <summary>The place a party that is not on the map yet starts at: the data segment's words DS:117E and DS:1180.</summary>
    // orig: DS:117E / DS:1180 (0x1E8, 0x98 in the data segment's image; the region entry code writes them); UNCERTAIN: no writer is modelled, the host sets them
    public Func<(int X, int Y)> PartyPlace { get => Placement.PartyPlace; set => Placement.PartyPlace = value; }

    /// <summary>Makes the actor of the added member (default: the world's actor creation).</summary>
    // orig: sub_2E48A exe 0x2388A (ActorCreation.Create)
    // DIVERGENCE: the world needs an actor creation attached, as NewGame does; a test or a host replaces it
    public CreateObject Create { get => Placement.Create; set => Placement.Create = value; }

    /// <summary>The placement of a member in the world, which the roster's add and the creation of a new member share.</summary>
    public MemberPlacement Placement { get; } = new(world);

    /// <summary>
    /// Adds the selected character: the file is opened, the name shown, the CHAR chunk loaded into the slot with its spell tables, the row refreshed; the actor
    /// is made at the party's place (the free spot nearest the selected member, or the party place, when this slot leads or the followers are placed with it) or
    /// parked off the map; its rest counters, status, order and path are set, it joins the order list, and it is hidden unless it is placed; the file is closed.
    /// </summary>
    // orig: sub_5F142 exe 0x54632 (no arguments; the slot is 3931:025B, the entry the selected row plus the scroll position of the roster): sub_71419; sub_3D896 (window,
    // 0xFA4, the entry's name at +4); gpldisk_ictrl_check (slot, 'CHAR', the entry's chunk number +2, 7) and, unless it answers -1, 4239:0025 (slot, chunk); sub_5EFD4 (the
    // selected row); the place: DS:1168 (followers placed) or the slot is the selected actor 3781:0369: x, y = the selected actor's cached place when its visible index
    // (DS:6695 + 32 * actor) is above -1, with 4211:00AC (the free spot nearest), else (DS:117E, DS:1180); any other slot (0x840, 0x660); sub_2E48A (the combat record's
    // word +0x18 plus 0x12C, the slot, x, y, the byte DS:0388, 7, 0); 4211:0093 (slot); 3972:0333 + slot = the combat status (+0x1C); 3972:08AA + 0x13 * slot = 0 (no
    // order); 3972:0377 + 0x1C * slot = 0xFF (no path direction); sub_2A793 (slot); the actor record's flag bit 7 (DS:6694 + 32 * slot) cleared when the slot leads, else set;
    // sub_71455
    // C: the result of sub_2E48A is not looked at (a failed creation goes on to the tables of the slot); the entry is the one at the selected row plus the scroll
    // position; the status table is indexed by the slot, which is why a slot 0 writes the entry the ids start from
    // UNCERTAIN: the byte DS:0388 (0 in the data segment's image) is the actor's height; nothing else was seen to write it
    public void Add()
    {
        var slot = world.Inventory.State.SelectedActor;
        var entry = roster.Entry(roster.Selected);
        file.Open();
        screen.SetNameField(entry.Name);
        if (file.Load(slot, entry.Resource))
        {
            spells.Load(slot, entry.Resource);
        }
        roster.ShowRow(roster.Selected);
        Placement.Place(slot);
        file.Close();
    }
}

/// <summary>
/// The placement of a party member whose records are made: its actor takes its place in the world beside the party (or parked off the map when it does not lead) and starts with the rest counters, the
/// status and the orders of a new arrival. The roster's add (sub_5F142) and the end of the creation of a new member (sub_6FCEC) do the same.
/// </summary>
/// <param name="world">the world</param>
// orig: the tail of sub_5F142 and the same block of sub_6FCEC (the creation's PlaceMember service, read from sub_6FCEC.asm: the same tests of DS:1168 and 3781:489D64, the
// cached place or DS:117E / DS:1180 or the parked 0x840, 0x660, sub_2E48A (the combat record's word +0x18 + 0x12C, the slot, x, y, 0, 7, 0), 4211:0093, the status 3972:0333, the order 3972:08AA and
// the path 3972:0377, sub_2A793, the actor record's hidden bit 0x80); tests: RosterWindowTests, MemberPlacementTests
public sealed class MemberPlacement(GameWorld world)
{
    /// <summary>The place a party that is not on the map yet starts at: the data segment's words DS:117E and DS:1180.</summary>
    // orig: DS:117E / DS:1180 (0x1E8, 0x98 in the data segment's image; the region entry code writes them); UNCERTAIN: no writer is modelled, the host sets them
    public Func<(int X, int Y)> PartyPlace { get; set; } = () => (NewGame.StartX, NewGame.StartY);

    /// <summary>Makes the actor of the member (default: the world's actor creation).</summary>
    // orig: sub_2E48A exe 0x2388A (ActorCreation.Create)
    // DIVERGENCE: the world needs an actor creation attached, as NewGame does; a test or a host replaces it
    public CreateObject Create
    {
        get => _create ??= (template, handle, x, y, z, placementClass, flags) =>
            (world.Creation ?? throw new InvalidOperationException("The world has no actor creation attached."))
                .Create(template, handle, x, y, z, placementClass, flags);
        set => _create = value;
    }

    private CreateObject? _create;

    private const int TemplateBase = 0x12C;
    private const int CombatTemplate = 0x18;
    private const int PlacementClass = 7;
    private const int Height = 0;
    private const int NoFlags = 0;
    private const int HiddenFlag = 0x80;

    /// <summary>Places a member: the actor is made at the party place (the free spot nearest the selected member, or the party place, when this slot leads or the followers are placed with it) or parked off
    /// the map; its rest counters, status, order and path are set, it joins the order list, and it is hidden unless it is placed.</summary>
    /// <param name="slot">the party slot</param>
    // orig: see the class; C: the result of sub_2E48A is not looked at
    public void Place(int slot)
    {
        var leads = world.PlaceFollowers || slot == world.Registers.SelectedActor;
        int x = NewGame.ParkedX, y = NewGame.ParkedY;
        if (leads)
        {
            var selected = world.Registers.SelectedActor;
            if (world.Actors.VisibleIndex(selected) > -1)
            {
                var at = world.Actors.CachedPosition(selected);
                x = (short)at.X;
                y = (short)at.Y;
                new CombatStart(world).FreeSpotNear(ref x, ref y);
            }
            else
            {
                (x, y) = PartyPlace();
            }
        }
        var combat = world.CombatRecords.Combatant(slot);
        Create(CombatRecords.Word(combat, CombatTemplate) + TemplateBase, slot, x, y, Height, PlacementClass, NoFlags);
        world.Rest.Cache.Rebuild(slot);
        world.Statuses.SetAt(slot, combat[CombatRecords.Status]);
        world.Orders.SetKind(slot, 0);
        world.Paths.SetDirection(slot, PathTable.NoDirection);
        world.Orders.Prepend(slot);
        var flags = world.Actors.RecordBytes(slot);
        flags[0] = leads ? (byte)(flags[0] & ~HiddenFlag) : (byte)(flags[0] | HiddenFlag);
    }
}
