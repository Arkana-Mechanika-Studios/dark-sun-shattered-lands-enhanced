using DarkSun.Core.Objects;

namespace DarkSun.Core.World;

/// <summary>
/// Makes room in the full visible list: it walks the records and gives up the objects of low class, far from the view first.
/// </summary>
/// <param name="world">the world whose list is walked</param>
/// <param name="others">what the other reclaim step, <see cref="IReclaimer.DropObjects"/>, does (nothing by default)</param>
public sealed class VisibleDropper(GameWorld world, IReclaimer? others = null) : IReclaimer
{
    private const int FirstRemovable = 0x30;
    private const int TopClass = 6;
    private const int EnoughRoom = 0x64;
    private const int RemoveWithEffects = 1;

    private readonly IReclaimer _others = others ?? NoReclaimer.Instance;

    /// <inheritdoc />
    public void DropObjects(int level, int kind) => _others.DropObjects(level, kind);

    /// <summary>
    /// Goes through the visible records in order and drops those of a class no higher than the one given, which belong to an actor of handle
    /// 48 or more: those outside the window the last visible-range query set (any of them with <paramref name="anyDistance"/>). A record of
    /// class 5 or lower is removed with its actor at once when <paramref name="removeAtOnce"/> is odd; every other becomes a static object again
    /// (its actor is released and the record keeps the negated template). The walk stops when more than 100 records are free after a removal.
    /// Nothing happens while animation commands are off.
    /// </summary>
    /// <param name="placementClass">the highest class to drop (a byte, 6 at most)</param>
    // orig: sub_2EEAC exe 0x242AC (named mechanical assembly, seg 1df3), with the removal sub_2E839 (exe 0x23C39, ActorRemoval.Remove(index, 1, 0)) and
    // the release sub_2ED17 (exe 0x24117, ActorRemoval.Reclaim(actor, 0, 0)); the window is DS:574A, 5748, 5746, 5744
    // C: the records are read as they are at each step, so a removal that closes the list leaves the next record at the same index while the index
    // moves on (the record after the removed one is not looked at); the record's x is compared with the window as a signed word, its y less its
    // height likewise; a handle below 4 or below 48 is never dropped; the class of the record must not be above the argument (an unsigned byte)
    public void DropVisible(int placementClass, int anyDistance, int removeAtOnce)
    {
        if (!world.Engine.Animations.CommandsEnabled)
        {
            return;
        }
        var visible = world.Resolver.Visible;
        var actors = world.Actors;
        var highest = (byte)placementClass > TopClass ? (byte)TopClass : (byte)placementClass;
        var window = visible.Window;
        for (var index = 0; (ushort)index < visible.Count; index++)
        {
            var record = visible.Get(index);
            var recordClass = record.Flags & 7;
            if (record.Owner < PartyRoster.FirstNonPartyHandle)
            {
                continue;
            }
            var y = (short)(record.Y - record.Z);
            var inside = (short)record.X >= window.MinX && (short)record.X <= window.MaxX && y >= window.MinY && y <= window.MaxY;
            if (inside && (short)anyDistance == 0)
            {
                continue;
            }
            if (record.Owner < FirstRemovable || recordClass > highest)
            {
                continue;
            }
            var template = actors.Template(record.Owner);
            if (recordClass < TopClass && ((short)removeAtOnce & 1) != 0)
            {
                world.Removal.Remove(index, RemoveWithEffects, 0);
                if ((ushort)(VisibleObjects.Capacity - visible.Count) > EnoughRoom)
                {
                    return;
                }
            }
            else if (world.Removal.Reclaim(record.Owner, 0, 0))
            {
                visible.SetOwner(index, (short)-template);
            }
        }
    }
}
