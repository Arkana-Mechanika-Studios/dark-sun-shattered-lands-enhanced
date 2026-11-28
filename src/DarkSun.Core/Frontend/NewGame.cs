using DarkSun.Core.Objects;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.Frontend;

/// <summary>
/// The new game: where it starts, and the preset party the title's Start makes (the four characters of the executable's own object definitions
/// 32000..32003, each with the sphere mask the game gives it).
/// </summary>
// orig: `_main` exe 0x1A521, seg 1512 (the DS:116A restart branch: region DS:117C = 42, the party's place DS:117E / DS:1180 = (0x1E8, 0x98)) and sub_6C1CC exe 0x6267C
public sealed class NewGame(GameWorld world, CreationTables tables)
{
    /// <summary>The region the new game starts in.</summary>
    public const int StartRegion = 42;

    /// <summary>The selected member's place in pixels.</summary>
    public const int StartX = 0x1E8;

    /// <summary>See <see cref="StartX"/>.</summary>
    public const int StartY = 0x98;

    /// <summary>Where the members that do not lead are parked, off the map.</summary>
    public const int ParkedX = 0x840;

    /// <summary>See <see cref="ParkedX"/>.</summary>
    public const int ParkedY = 0x660;

    private const int FirstPresetTemplate = 0x7D00;
    private const int ClassMask = 7;
    private const int CreateFlags = 7;
    private const int SphereTableSegment = 0x4356;
    private const int SphereTableOffset = 0x0DAA;

    /// <summary>The creation rules the party's setup steps run on (the same code the creation screen finishes with).</summary>
    public CharacterCreation Creation { get; } = new(world, tables);

    /// <summary>The world's start state of `_main`'s new-game branch: the region and the place.</summary>
    // orig: `_main`: DS:117C = 0x2A, DS:117E = 0x1E8, DS:1180 = 0x98 (the data segment's initial values are the same)
    public void SetStart() => world.Region = StartRegion;

    /// <summary>
    /// Makes the four preset members: each is created from the object definition 32000 + slot at the start place (the selected one) or parked, gets its rest
    /// counters, the sphere mask the table gives it and its disciplines, spell-list flags and starting equipment.
    /// </summary>
    // orig: sub_6C1CC exe 0x6267C (no arguments): the four sphere masks are the bytes at DS:0DAA (copied to the stack); the member that leads (or every member
    // with DS:1168 set) takes the free spot nearest (DS:117E, DS:1180) (sub_6C4F2), the others the parked place; sub_2E48A(0x7D00 + i, i, x, y, 0, 7, 7);
    // sub_6C605(i); DS:4980 = mask; sub_70541(i); sub_70647(i); sub_70C51(i)
    public void CreateParty()
    {
        var masks = tables.Bytes(SphereTableSegment, SphereTableOffset, PartyRoster.Size).ToArray();
        for (var slot = 0; slot < PartyRoster.Size; slot++)
        {
            int x = ParkedX, y = ParkedY;
            if (world.PlaceFollowers || slot == world.Registers.SelectedActor)
            {
                x = StartX;
                y = StartY;
                new CombatStart(world).FreeSpotNear(ref x, ref y);
            }
            if (world.Creation is not { } creation)
            {
                throw new InvalidOperationException("The world has no actor creation attached.");
            }
            creation.Create(FirstPresetTemplate + slot, slot, x, y, 0, ClassMask, CreateFlags);
            world.Rest.Cache.Rebuild(slot);
            Creation.SphereMask = masks[slot];
            Creation.Disciplines(slot);
            Creation.SpellListGear(slot);
            Creation.Services.GiveStartingEquipment(slot);
        }
    }
}
