namespace DarkSun.Core.World;

/// <summary>Visual objects: extra visible records an actor's effect draws on top of its own sprite.</summary>
public sealed class VisualRecords(ActorTable actors, VisibleObjects visible)
{
    private const byte EffectActor = 0x02;
    private const byte HasEffectRecords = 0x40;
    private const byte BaseFlags = 0x68;
    private const int ClassMask = 7;

    /// <summary>
    /// Adds a visible record for an actor at a position and height, of a class (its low three bits), marked in use and as an overlay; the actor
    /// takes the mark that says it has such records (flag 2), and so does its own record (flag 0x40). The record is put in its sorted place.
    /// Answers the record's place in the list, or -1 when the list is full.
    /// </summary>
    // orig: sub_2E652 exe 0x23A52 (matched C, seg 1df3): the record is the position (two words), the height (a signed byte), the flags 0x68 | class
    // and the owner; the list's count (DS:1F72) rises first and is passed twice to the sorting insertion sub_256E4 (exe 0x1AAE4, VisibleObjects.Place)
    // as the old index and as the count, so the insertion drops the slot the rise made
    // C: the function ends without a return, so its answer is what sub_256E4 left in AX, the index; the list is full at 0x4E2 (1,250) records;
    // the slot the rise made (the list's old end, which holds what a removal left there) takes part in the search and the insertion, so a record
    // that sorts after every other is put at the new count, one past the end of the list
    // DIVERGENCE: an actor whose visible index lies outside the list is fatal (the original flags whatever record it finds there)
    public int Add(int actor, int x, int y, int z, int placementClass)
    {
        if (visible.Count >= VisibleObjects.Capacity)
        {
            return -1;
        }
        var record = new VisibleRecord((ushort)x, (ushort)y, (sbyte)z, (byte)(BaseFlags | (placementClass & ClassMask)), (short)actor);
        visible.Count++;
        actors.SetFlags(actor, (byte)(actors.Flags(actor) | EffectActor));
        var own = actors.VisibleIndex(actor);
        var ownRecord = visible.Get(own);
        visible.Set(own, ownRecord with { Flags = (byte)(ownRecord.Flags | HasEffectRecords) });
        return visible.Place(visible.Count, record, visible.Count, actors);
    }
}
