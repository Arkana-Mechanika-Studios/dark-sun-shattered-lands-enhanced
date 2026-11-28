using DarkSun.Core.Frontend;
using DarkSun.Core.Objects;
using DarkSun.Core.World.Combat;

namespace DarkSun.Core.World;

/// <summary>
/// The cursor the pointer shows over the world view: by the input mode, the look cursor (can the object under the pointer be looked at), the attack
/// cursors (in reach, in range, out of reach, on the active actor) and the walk cursors (blocked ground).
/// </summary>
// orig: sub_2826A exe 0x1D66A (named symbolic assembly, read against it with its labels 1587:2AED, 2AF3, 2BB1, 2BE1 and 2C26 inside the function); tests: HoverCursorTests
/// <param name="world">the world whose actors, map and input mode decide</param>
/// <param name="objectAt">the object under a screen point, given the view's origin and the point (<see cref="ObjectAtPoint.Find"/>); -1 for none</param>
public sealed class HoverCursor(GameWorld world, Func<int, int, int, int, int> objectAt)
{
    /// <summary>The default cursor.</summary>
    public const int Default = GuiCursorResource.Default;

    /// <summary>Walk mode: the ground under the pointer is blocked.</summary>
    public const int Blocked = 0x1772;

    /// <summary>Attack mode: the creature is within reach (a footprint distance of 1).</summary>
    public const int InReach = 0x1773;

    /// <summary>Attack mode: the pointer is on the active actor, or on a tile within reach.</summary>
    public const int Self = 0x1774;

    /// <summary>Attack mode: the creature is out of reach but the active actor has a ranged weapon that reaches it.</summary>
    public const int InRange = 0x1775;

    /// <summary>Attack mode: the creature is out of reach and range, or the tile is.</summary>
    public const int OutOfReach = 0x1776;

    /// <summary>Look mode: the object under the pointer can be looked at or used.</summary>
    public const int LookAt = 0x1777;

    /// <summary>Look mode: nothing can be done with what is under the pointer.</summary>
    public const int LookNothing = 0x1778;

    private const int Walk = 1;
    private const int Look = 2;
    private const int Attack = 4;
    private const int NoObject = -1;
    private const int ScriptedCapabilities = 0x1D;
    private const int ItemSpecialSet = 8;

    private readonly AttackReach _reach = new(world);

    /// <summary>The cursor resource for a pointer position on the 320 x 200 view.</summary>
    /// <param name="x">the pointer's x on the screen</param>
    /// <param name="y">the pointer's y on the screen</param>
    // orig: sub_2826A exe 0x1D66A: by the input mode DS:11B8 (2 look, 4 attack, 1 walk, any other keeps the default); the object under the pointer is
    // sub_30752 (ObjectAtPoint.Find) with the view's origin DS:1178 and DS:117A; the sight is sub_18A24 (GameWorld.Obstructed) between the tiles (position
    // / 16) of the selected actor (name slot 0x25) and the object; the distances are sub_2CC45 (OrderPath.FootprintDistance) and 1A0A:2B24 (sub_2CBC4,
    // OrderPath.FootprintToTile) from the active actor DS:4979, the reach test sub_281AE (AttackReach.Reaches) with DS:4979 as the combat record
    // C: the sums with the view's origin are 16-bit and shifted arithmetically; the object handle is compared with the active actor as words; the
    // footprint distance to a tile is compared as a signed word
    public int Choose(int x, int y)
    {
        var view = world.Engine.View;
        var mode = world.Engine.Input.UpdateMode;
        if (mode == Look)
        {
            return ChooseLook(objectAt(view.X, view.Y, x, y));
        }
        if (mode == Attack)
        {
            return ChooseAttack(objectAt(view.X, view.Y, x, y), (short)(view.X + x) >> RegionGrid.TileShift, (short)(view.Y + y) >> RegionGrid.TileShift);
        }
        if (mode == Walk && objectAt(view.X, view.Y, x, y) == NoObject
            && RegionGrid.GetFlag40(world.Map, (short)(view.X + x) >> RegionGrid.TileShift, (short)(view.Y + y) >> RegionGrid.TileShift) != 0)
        {
            return Blocked;
        }
        return Default;
    }

    // mode 2: nothing under the pointer or out of sight is nothing; an object the party could look at or use is the look cursor, except a portal whose
    // item record carries the special bit 8 (a locked or barred one)
    private int ChooseLook(int handle)
    {
        if (handle == NoObject || SightBlocked(handle))
        {
            return LookNothing;
        }
        // orig: the menu flags are the overlay stub 41F9:002F (sub_6983D, ObjectMenuFlags.For); the capability flags sub_1427A (ItemScripts.ObjectFlags),
        // whose bits 0x1D are the use, talk, look and door scripts
        if (world.ObjectMenu.For(handle) == 0 && (world.ItemUse.Services.ObjectFlags(handle) & ScriptedCapabilities) == 0)
        {
            return LookNothing;
        }
        var (kind, index) = world.Objects.Entry(handle);
        if (kind == ObjectKind.Item && (ushort)index < ObjectStore.NoObject && Portals.IsPortalIcon(world.Actors.Template(handle))
            && (world.CombatRecords.Item(index)[CombatRecords.ItemSpecial] & ItemSpecialSet) != 0)
        {
            return LookNothing;
        }
        return LookAt;
    }

    // mode 4: the pointer on the active actor, or on a tile near it, is the self cursor; a creature in sight is in reach, in range or out of reach
    private int ChooseAttack(int handle, int tileX, int tileY)
    {
        var active = world.Engine.Input.CursorSource;
        if ((short)handle == active)
        {
            return Self;
        }
        if (handle == NoObject || SightBlocked(handle))
        {
            return world.PathService.FootprintToTile(active, tileX, tileY) <= 1 ? Self : OutOfReach;
        }
        var distance = world.PathService.FootprintDistance(active, handle);
        if (distance <= 1)
        {
            return InReach;
        }
        return _reach.Reaches(active, distance) != 0 ? InRange : OutOfReach;
    }

    // orig: sub_18A24 between the tiles of the selected actor (name slot 0x25) and of the object: the cached positions shifted right by 4, unsigned
    private bool SightBlocked(int handle)
    {
        var (fromX, fromY) = world.Actors.CachedPosition(world.Registers.SelectedActor);
        var (toX, toY) = world.Actors.CachedPosition(handle);
        return world.Obstructed(fromX >> RegionGrid.TileShift, fromY >> RegionGrid.TileShift, toX >> RegionGrid.TileShift, toY >> RegionGrid.TileShift);
    }
}
