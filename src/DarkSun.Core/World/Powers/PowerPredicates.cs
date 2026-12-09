using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World.Powers;

// The small predicates the gates call (part "pgates"): descriptor tests and the creature class tests of overlay 183.
public sealed partial class PowerEngine
{
    /// <summary>The gate tables read from the game's executable; null until a host or test supplies them.</summary>
    public PowerGateTables? GateTables { get; set; }

    private PowerGateTables Gate => GateTables ?? throw new ScriptUnsupportedException("The power gate tables are not loaded.");

    /// <summary>The psionic attack score byte the psionic wrapper leaves for the target's defence (DS 37F0:0076, a signed byte).</summary>
    // orig: written by sub_66C00 (exe 0x5CB30, part pcast), read by sub_677E8; the image holds 0
    public sbyte PsionicRoll { get; set; }

    /// <summary>The reach of a descriptor at level 1: sub_8C76F (Targeting.ReachOf) over the engine's own descriptor table.</summary>
    // orig: sub_8C76F exe 0x84F3F called with (descriptor, 1) by sub_82475 and sub_82929 and sub_825AF
    private int ReachAtLevelOne(short descriptor)
    {
        var targeting = World.Targeting;
        targeting.Powers ??= World.PowerTable;
        return targeting.ReachOf(descriptor, 1);
    }

    /// <summary>Whether the descriptor's flags word has bit 2 set (the original names no meaning for it; the resistance gate asks).</summary>
    // orig: sub_83490 exe 0x7B0A0: descriptor flags word (+17) bit 2
    internal bool FlagsBit2(short descriptor) => (Descriptor(descriptor).Flags & 4) != 0;

    /// <summary>Whether the descriptor's flags word has bit 3 set (the resistance gate asks).</summary>
    // orig: sub_834D0 exe 0x7B0E0: descriptor flags word bit 3
    internal bool FlagsBit3(short descriptor) => (Descriptor(descriptor).Flags & 8) != 0;

    /// <summary>Whether the descriptor's flags word has any of bits 1, 2 and 5 (mask 0x26) set; the resistance gate asks.</summary>
    // orig: sub_83510 exe 0x7B120: descriptor flags word & 0x26
    internal bool FlagsMask26(short descriptor) => (Descriptor(descriptor).Flags & 0x26) != 0;

    /// <summary>Whether the descriptor's flags word has bit 7 set; the gate asks it before a target with reflection sends the power back.</summary>
    // orig: sub_83577 exe 0x7B187: descriptor flags word bit 7
    internal bool FlagsBit7(short descriptor) => (Descriptor(descriptor).Flags & 0x80) != 0;

    /// <summary>The group byte of a descriptor (3FB9:019C + 7 * descriptor), 3 from 172 on.</summary>
    // orig: sub_84C1E exe 0x7C82E
    private int Group(short descriptor) => descriptor >= 0xAC ? 3 : World.CombatAi.Tables.PowerGroup(descriptor);

    /// <summary>Whether the descriptor's group is 1..3 (as a signed byte), for a descriptor below 138.</summary>
    // orig: sub_8418C exe 0x7BD9C (reads the byte of sub_6856E, exe 0x5E57E, twice)
    internal bool GroupOneToThree(short descriptor)
    {
        if (descriptor < 0 || descriptor >= 0x8A)
        {
            return false;
        }
        var group = (sbyte)World.CombatAi.Tables.PowerGroup(descriptor);
        return group > 0 && group <= 3;
    }

    /// <summary>Whether the descriptor's save category is 4; descriptor -1 has none.</summary>
    // orig: sub_841DC exe 0x7BDEC: the save category (bits 5..7 of descriptor byte +31) is 4; -1 has none
    internal bool SaveCategoryFour(short descriptor) => descriptor != -1 && (Descriptor(descriptor).SaveFlags >> 5) == 4;

    // orig: sub_83355 exe 0x7AF65 / sub_84210 exe 0x7BE20 (CombatRules.IsRace): the race byte of the character a handle's combat record names
    private bool IsRace(short handle, int race) => World.Rules.IsRace(handle, race);

    /// <summary>The combat record index and the character index of a combatant handle.</summary>
    // orig: sub_2D38F exe 0x2278F (ActorFootprint.Character)
    private bool TryCombatant(short handle, out int combat, out int character)
    {
        combat = 0;
        if (ActorFootprint.Character(World.Objects, handle) is not { } found)
        {
            character = 0;
            return false;
        }
        character = found;
        combat = World.Objects.Entry(handle).Index;
        return true;
    }

    /// <summary>The race byte of a character record.</summary>
    private byte CharacterRace(int character) => World.CombatRecords.Character(character)[CombatRecords.Race];

    /// <summary>Whether the handle is a combatant whose race is 1 to 7.</summary>
    // orig: sub_833D7 exe 0x7AFE7: a combatant whose race byte (signed) is 1..7
    internal bool RaceOneToSeven(short handle)
    {
        if (!TryCombatant(handle, out _, out var character))
        {
            return false;
        }
        var race = (sbyte)CharacterRace(character) - 1;
        return (uint)race <= 6;
    }

    /// <summary>Whether the handle is a combatant of race 1 to 7 or race 12.</summary>
    // orig: sub_8338E exe 0x7AF9E: race 1..7 or race 12
    internal bool RaceOneToSevenOrTwelve(short handle) =>
        RaceOneToSeven(handle) || (TryCombatant(handle, out _, out var character) && (sbyte)CharacterRace(character) == 12);

    /// <summary>The number of creatures in sight within 28 pixels of the actor's x position, of the allegiances other than its own.</summary>
    // orig: sub_8342D exe 0x7B03D: sub_640AC (AreaCollectors.Ring) with BOTH point words read from DS:669D + 32 * handle (the x position)
    // BUG: the original passes the x word twice (it reads DS:669D for the y argument too)
    private int NearbyOthers(short handle)
    {
        if (!TryCombatant(handle, out var combat, out _))
        {
            return 0;
        }
        var allegiance = (sbyte)World.CombatRecords.Combatant(combat)[CombatRecords.Allegiance];
        var (x, y) = RingCentre(World.Actors.CachedPosition(handle), World.Fixed);
        return World.Areas.Ring(x, y, 0x1C, 3 - allegiance, true).Count;
    }

    // C: the original step of NearbyOthers (see its BUG): the point (x, x) in the Classic mode
    internal static (short X, short Y) RingCentre((ushort X, ushort Y) cached, bool fixedMode) =>
        // FIX(sub_8342D-ring-x-twice): the ring is centred on the actor's own position (x, y)
        ((short)cached.X, fixedMode ? (short)cached.Y : (short)cached.X);

    // orig: sub_832AD exe 0x7AEBD: the footprint distance (sub_2CC45) is at most 1
    private bool Adjacent(short first, short second) => World.PathService.FootprintDistance(first, second) <= 1;

    /// <summary>Whether the handle is a race 8 combatant of level 7 or more that also passes a 1d20 roll above 8 (it rolls dice).</summary>
    // orig: sub_82DED exe 0x7A9FD: a race 8 combatant of level 7 or more, and 1d20 above 8
    internal bool OgreHigh(short handle)
    {
        if (!TryCombatant(handle, out _, out var character) || (sbyte)CharacterRace(character) != 8)
        {
            return false;
        }
        if (CombatStats.HighestLevel(World.Objects, handle) < 7)
        {
            return false;
        }
        return Dice.Roll(World.Random.Next, 1, 20) > 8;
    }

    /// <summary>
    /// Whether the actor holds the item type equipped (an item slot up to 13) among its first weapon entry: the attack list's first
    /// weapon entry of range 1, its item record's type word equal to <paramref name="itemType"/> and its slot byte (signed) at most 13.
    /// </summary>
    // orig: sub_84B26 exe 0x7C736 (sub_6362A = AttackList.NextWeapon with previous -2 and distance 1)
    private bool HoldsWeapon(int itemType, AttackList list)
    {
        var found = list.NextWeapon(Records, -2, 1, out _);
        if (found == -1 || list.Kind(found) != (int)ObjectKind.Item)
        {
            return false;
        }
        var item = Records.Item(list.Index(found));
        var slot = (sbyte)item[CombatRecords.ItemSlot];
        return slot <= 0xD && CombatRecords.Word(item, CombatRecords.ItemId) == (short)itemType;
    }
}
