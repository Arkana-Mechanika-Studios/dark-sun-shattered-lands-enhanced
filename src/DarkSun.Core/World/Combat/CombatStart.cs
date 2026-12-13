using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World.Combat;

/// <summary>
/// The party's placement around a combat: at its start the followers that are on screen are shown and gathered beside the selected
/// member, at its end they are hidden off the map again.
/// </summary>
// orig: sub_28979 exe 0x1DD79 and sub_28B52 exe 0x1DF52 (mechanical asm, seg_1587), with the free-tile search sub_6C4F2 exe 0x629A2 (matched C, ovl_166)
public sealed class CombatStart(GameWorld world)
{
    private const byte OnScreen = 0x08;
    private const byte Redraw = 0x40;
    private const int Alive = 1;
    private const int GoTo = 15;
    private const int HideX = 0x0840;
    private const int HideY = 0x0660;
    private const int SearchRadius = 20;
    private const int MapColumns = 0x80;
    private const int MapRows = 0x62;

    private static readonly byte[] IdleEntry = [0, 8, 8, 8, 16, 24, 24, 24];

    /// <summary>What the host does after the placement: the animation pass and the scene redraw (sub_294E4, sub_292E1, sub_284FD).</summary>
    public Action? AfterPlacement { get; set; }

    /// <summary>
    /// Combat start: every party member other than the selected one that is on screen is shown, stands in the pose of its facing and is
    /// placed on a free spot next to the selected member; each gets a go-to order to its own tile. Does nothing when already done.
    /// </summary>
    // orig: sub_28979 exe 0x1DD79 (guarded by DS:1168, GameWorld.PlaceFollowers); its argument asks for the redraw
    public void Gather(bool redraw)
    {
        if (world.PlaceFollowers)
        {
            return;
        }
        world.PlaceFollowers = true;
        var actors = world.Actors;
        var visible = world.Resolver.Visible;
        var selected = world.Registers.SelectedActor;
        var animations = world.Engine.Animations;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            var changed = false;
            if (member == selected || actors.VisibleIndex(member) == -1 || (visible.Get(actors.VisibleIndex(member)).Flags & OnScreen) == 0)
            {
                continue;
            }
            actors.SetFlags(member, (byte)(actors.Flags(member) & ~ActorFlags.Hidden));
            if (CombatByte(member, CombatRecords.Status) == Alive)
            {
                animations.Materialize(member);
                var facing = CombatWord(member, CombatRecords.Facing);
                if (facing is < 0 or > 7)
                {
                    facing = 0;
                }
                var cache = animations.Cache ?? throw new ScriptUnsupportedException("The animation cache is not attached to the actor animations.");
                // C: the selector is read at slot * 72 in 16-bit offset arithmetic. While the scene is suspended (the command bar's followers button)
                // the resources are off, so the materialize above does nothing and the slot stays deferred (negative): the original then reads the
                // words before the table, and the command it may pass to sub_30290 is refused there because the animation is still deferred. Nothing
                // changes, so the read is skipped (GitHub issue #8: the port failed on the slot outside the table).
                if (actors.Animation(member) >= 0)
                {
                    var selector = cache.Selector(actors.Animation(member), IdleEntry[facing]);
                    if (actors.Command(member) != selector)
                    {
                        animations.SetCommand(member, (byte)selector);
                    }
                }
                actors.SetFlags(member, (byte)(actors.Flags(member) | ActorFlags.Pending));
                changed = true;
            }
            // orig: the spot is searched around the SELECTED member's pixel position
            var (px, py) = actors.CachedPosition(selected);
            var (x, y) = ((int)px, (int)py);
            FreeSpotNear(ref x, ref y);
            world.Placer.Place(member, (ushort)x, (ushort)y);
            if (changed)
            {
                var index = actors.VisibleIndex(member);
                var record = visible.Get(index);
                visible.Set(index, record with { Flags = (byte)(record.Flags & ~Redraw) });
            }
            var (cx, cy) = actors.CachedPosition(member);
            world.Orders.SetOrder(member, (short)(cx >> 4), (short)(cy >> 4), GoTo);
            world.PathService.Run(member, true);
        }
        if (redraw)
        {
            AfterPlacement?.Invoke();
        }
    }

    /// <summary>Combat end: the followers that are on screen and shown are hidden and moved off the map; the placement guard is cleared.</summary>
    // orig: sub_28B52 exe 0x1DF52; does nothing (the guard stays) while name 0x20 is not 0
    public void Disband(bool redraw)
    {
        if (world.Registers.InCombat)
        {
            return;
        }
        var actors = world.Actors;
        var visible = world.Resolver.Visible;
        var selected = world.Registers.SelectedActor;
        for (var member = 0; member < PartyRoster.Size; member++)
        {
            if (member == selected || actors.VisibleIndex(member) == -1 || (visible.Get(actors.VisibleIndex(member)).Flags & OnScreen) == 0
                || (actors.Flags(member) & ActorFlags.Hidden) != 0)
            {
                continue;
            }
            actors.SetFlags(member, (byte)(actors.Flags(member) | ActorFlags.Hidden));
            var (cx, cy) = actors.CachedPosition(member);
            world.Placer.ClearFootprint(member, (cx >> 4, cy >> 4));
            world.Placer.Place(member, HideX, HideY);
        }
        if (redraw)
        {
            // orig: sub_28B52 ends with sub_292E1 and sub_284FD only (the redraw): unlike the start's placement it runs no animation pass (sub_294E4), so the cache slots
            // the pass would take are not taken here
            world.CombatHost.Redraw();
        }
        world.PlaceFollowers = false;
    }

    /// <summary>
    /// Looks for the nearest tile without the occupied mark (flag 40) in growing squares of radius 0 to 19 around a pixel position; on
    /// success the position becomes the tile's centre.
    /// </summary>
    // orig: sub_6C4F2 exe 0x629A2 (matched C, ovl_166): the scan is by column then row and takes the first free tile of the smallest square
    public bool FreeSpotNear(ref int pixelX, ref int pixelY)
    {
        int centerX = (ushort)pixelX / 0x10, centerY = (ushort)pixelY / 0x10;
        int foundX = 0, foundY = 0;
        var found = false;
        var radius = 0;
        do
        {
            for (var tileX = centerX - radius; tileX <= centerX + radius && !found; tileX++)
            {
                for (var tileY = centerY - radius; tileY <= centerY + radius && !found; tileY++)
                {
                    if (!(tileX < 0 || tileX >= MapColumns || tileY < 0 || tileY >= MapRows || RegionGrid.GetFlag40(world.Map, tileX, tileY) != 0))
                    {
                        foundX = (tileX << 4) + 8;
                        foundY = (tileY << 4) + 8;
                        found = true;
                    }
                }
            }
            radius++;
        }
        while (!(found || radius >= SearchRadius));
        if (radius >= SearchRadius)
        {
            return false;
        }
        (pixelX, pixelY) = (foundX, foundY);
        return true;
    }

    private byte CombatByte(int handle, int offset) => CombatBytes(handle)[offset];

    private short CombatWord(int handle, int offset) => System.Buffers.Binary.BinaryPrimitives.ReadInt16LittleEndian(CombatBytes(handle)[offset..]);

    private Span<byte> CombatBytes(int handle)
    {
        var pool = world.Objects.Pool(ObjectKind.Combatant) ?? throw new ScriptUnsupportedException("The Combatant pool is not loaded.");
        return pool.AsSpan(world.Objects.Entry(handle).Index * world.Objects.Layout.Stride(ObjectKind.Combatant));
    }
}
