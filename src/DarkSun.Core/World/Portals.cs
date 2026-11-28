using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;

namespace DarkSun.Core.World;

/// <summary>
/// Portal state: a portal is an actor whose item record carries state bits, paired with the actor of the next or previous icon
/// (a door and its other half). Changing the state writes both item records, marks the map under the portal and selects the open
/// or closed animation on both actors.
/// </summary>
// orig: portal_set_state sub_6C893 exe 0x62D43 (typed assembly) and its footprint sub_6CB78 exe 0x63028 matched
//
public sealed class Portals(ObjectStore objects, ActorTable actors, ActorAnimations animations, IRequestHost host)
{
    private const int FirstPairedHandle = 5;
    private const int FootprintSizeOffset = 14;
    private const int StateOffset = 15;
    private const byte StateMask = 0x03;
    private const byte LockedMask = 0x0C;
    private const byte OpenBit = 0x01;
    private const byte OpenWithPairBit = 0x02;
    private const byte FootprintFlags = 0xC0;
    private const short NoAnimation = short.MinValue;
    private const int SizeAcrossLimit = 10;
    private const int ClosedAnimation = 2;
    private const int OpenAnimation = 3;
    private const int FirstDoorIcon = 1130;
    private const int LastDoorIcon = 1180;
    private const int FirstGateIcon = 2051;
    private const int LastGateIcon = 2200;

    /// <summary>The scene gate: portal states change only while it is 1.</summary>
    // orig: word DS:0BC9
    // DIVERGENCE: on by default
    public bool SceneActive { get; set; } = true;

    /// <summary>
    /// Sets a portal's state: bit 1 of the state opens it together with its pair (the low state bits become 3), 0 closes it (the low bits
    /// become 0), any other value opens it (bit 0 set). A locked portal (item bits 2 or 3) refuses unless forced; the item bytes are
    /// copied whole to the pair, and the animation and map change only when the open bit really changes.
    /// </summary>
    // orig: portal_set_state sub_6C893 exe 0x62D43
    // C: resolving the template and materializing the animations happen before the lock can refuse; the pair is the first actor of
    // handles 5..319 with the partner icon, whatever its catalog kind
    public void SetState(RegionGrid? map, int actor, byte state, short force)
    {
        if (!SceneActive)
        {
            return;
        }
        // orig: the template word is read before sub_7CA20 resolves the item, which can load its record even for an actor that is then refused
        var icon = (int)actors.Template(actor);
        if ((ushort)host.ResolveItemTemplate(actor) >= ObjectStore.NoObject || actors.Animation(actor) == NoAnimation
            || !IsPortalIcon(icon))
        {
            return;
        }
        animations.Materialize(actor);
        var pair = FindPair(icon % 2 == 0 ? icon - 1 : icon + 1);
        if (pair < ObjectStore.SearchedHandles)
        {
            animations.Materialize(pair);
        }
        var item = ItemRecord(actor);
        var before = item[StateOffset];
        if ((before & LockedMask) != 0 && force == 0)
        {
            return;
        }
        var after = (byte)((state & OpenWithPairBit) != 0 ? before | StateMask : state == 0 ? before & ~StateMask : before | OpenBit);
        item[StateOffset] = after;
        if (pair < ObjectStore.SearchedHandles)
        {
            // orig: the whole byte is copied, so the pair also takes the first item's high bits
            ItemRecord(pair)[StateOffset] = item[StateOffset];
        }
        // orig: the open bit already agrees with the request: nothing more
        if (((state ^ before) & OpenBit) == 0)
        {
            return;
        }
        var entry = (state & (OpenBit | OpenWithPairBit)) != 0 ? OpenAnimation : ClosedAnimation;
        Footprint(map, actor, state);
        animations.SetCommand(actor, (byte)host.AnimationSelector(actors.Animation(actor), entry));
        if (pair < ObjectStore.SearchedHandles)
        {
            animations.SetCommand(pair, (byte)host.AnimationSelector(actors.Animation(pair), entry));
            Footprint(map, pair, state);
        }
    }

    /// <summary>
    /// Marks (state bit 0 set) or unmarks (clear) the map cells under an item actor: a row going right for a size below 10, a column
    /// going down for a size of 10 or more (the size less 10). Unmarking then marks the origin again unless its neighbour
    /// (left of a row, above a column) is impassable and the footprint extends no further.
    /// </summary>
    // orig: sub_6CB78 exe 0x63028 matched
    // C: the size is a signed byte, compared as unsigned against 10 and 16-bit unsigned for the loops, as in the original
    public void Footprint(RegionGrid? map, int actor, byte state)
    {
        if (objects.Entry(actor).Kind != ObjectKind.Item)
        {
            return;
        }
        var (pixelX, pixelY) = actors.CachedPosition(actor);
        int x = pixelX >> 4, y = pixelY >> 4;
        int size = (sbyte)ItemRecord(actor)[FootprintSizeOffset];
        int acrossX = 0, acrossY = 0;
        var column = (ushort)size >= SizeAcrossLimit;
        if (column)
        {
            acrossY = size - SizeAcrossLimit;
        }
        else
        {
            acrossX = size;
        }
        for (var dx = 0; (ushort)dx <= (ushort)acrossX; dx++)
        {
            for (var dy = 0; (ushort)dy <= (ushort)acrossY; dy++)
            {
                if ((state & 1) != 0)
                {
                    RegionGrid.SetFlag(map, x + dx, y + dy, FootprintFlags);
                }
                else
                {
                    RegionGrid.ClearFlag(map, x + dx, y + dy, FootprintFlags);
                }
            }
        }
        if ((state & 1) == 0
            && (RegionGrid.GetFlag40(map, column ? x : x - 1, column ? y - 1 : y) == 0 || (column ? acrossY : acrossX) != 0))
        {
            RegionGrid.SetFlag(map, x, y, FootprintFlags);
        }
    }

    /// <summary>Whether an object template is a door or gate icon.</summary>
    // orig: sub_6C6B3 exe 0x62B63 matched (4211:0089)
    public static bool IsPortalIcon(int icon) => icon is >= FirstDoorIcon and <= LastDoorIcon or >= FirstGateIcon and <= LastGateIcon;

    private int FindPair(int icon)
    {
        var handle = FirstPairedHandle;
        while (handle < ObjectStore.SearchedHandles && actors.Template(handle) != icon)
        {
            handle++;
        }
        return handle;
    }

    // orig: the item pool DS:165D, indexed by the catalog's record word whatever the handle's kind
    private Span<byte> ItemRecord(int actor)
    {
        var pool = objects.Pool(ObjectKind.Item) ?? throw new ScriptFatalException("The item pool is not loaded.");
        var at = objects.Entry(actor).Index * objects.Layout.Stride(ObjectKind.Item);
        return (uint)at + objects.Layout.Stride(ObjectKind.Item) <= pool.Length ? pool.AsSpan(at, objects.Layout.Stride(ObjectKind.Item))
            : throw new ScriptFatalException($"Handle {actor}'s item record lies outside the item pool.");
    }
}
