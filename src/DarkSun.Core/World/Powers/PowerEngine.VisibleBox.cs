using System.Buffers.Binary;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Powers;

// The visible effect objects inside an axis-aligned box (part "chars"), the box variant of the collectors in PowerTargets.
public sealed partial class PowerEngine
{
    /// <summary>
    /// The visible effect objects inside a box, as a list of their handles in the order the records are met: only objects whose effect kind
    /// matches the descriptor's damage bit, each handle once, at most 64. Returns how many.
    /// </summary>
    /// <param name="descriptor">the power descriptor</param>
    /// <param name="x1">a corner's x</param>
    /// <param name="y1">a corner's y</param>
    /// <param name="x2">the opposite corner's x</param>
    /// <param name="y2">the opposite corner's y</param>
    /// <param name="list">receives the handles (the distance of each entry stays 0)</param>
    // orig: sub_7FDCB exe 0x7767B (descriptor, x1, y1, x2, y2, list; mechanical asm, ovl_179; stub 428F:00DE): the first 320 records of the visible
    // objects (DS:6690, 8 bytes each) are scanned; a record whose owner is below 0 or whose actor record byte +14 (the effect kind) is 0 is skipped;
    // with the descriptor's damage bit (word +0x1A, bit 1) the effect-visual row's byte 2 bit 6 must be set; an owner already listed is skipped; the
    // object's x, y (words +0, +2) must lie in the box, compared as signed words; the list stops at 64
    // BUG: the swap that orders the corners is wrong, as in AreaCollectors.Rectangle (sub_63F89): when x1 is above x2 the first test leaves x1 in both
    // x slots and puts x2 into the register that holds the top edge, so the box becomes the column x1 with the top edge x2; the second test then
    // orders the top and bottom edges through that register. Reproduced as the original runs it
    // DIVERGENCE: the original leaves the distance word of each list entry as it was; here it is 0 (no C# caller reads it, and the stub 428F:00DE has no caller in the matched code)
    public int VisibleBox(short descriptor, short x1, short y1, short x2, short y2, List<(int Handle, int Distance)> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        list.Clear();
        int left = x1, top = y1, right = x2, bottom = y2;
        if (left > right)
        {
            (top, right) = (right, left);
        }
        if (top > bottom)
        {
            (top, bottom) = (bottom, top);
        }
        var damageBit = (BinaryPrimitives.ReadInt16LittleEndian(World.PowerTable!.Record(descriptor)[0x1A..]) & 2) != 0;
        var visible = World.Resolver.Visible;
        for (var index = 0; index < ObjectStore.ActorHandles; index++)
        {
            var record = visible.Records.Slice(index * VisibleObjects.RecordSize, VisibleObjects.RecordSize);
            var owner = BinaryPrimitives.ReadInt16LittleEndian(record[6..]);
            if (VisibleObjectFits(list, owner, damageBit, out var objectX, out var objectY, record)
                && objectX >= left && objectX <= right && objectY >= top && objectY <= bottom)
            {
                list.Add((owner, 0));
                if (list.Count >= ListLimit)
                {
                    break;
                }
            }
        }
        return list.Count;
    }
}
