using System.Buffers.Binary;

namespace DarkSun.Content.Graphics;

/// <summary>
/// Taking a frame out of an image resource in memory: the frames after it move down, the table loses its slot and every offset and the
/// resource's size are corrected. The leading dword of the resource (<see cref="Bitmap.Leading"/>) is that size.
/// </summary>
// orig: sub_5E2AD exe 0x5379D (named symbolic assembly, overlay 152, stub 41AA:002F; the caller is sub_7BAB7, which keeps removing the last
// frames while the frame count, sub_1FF06, is above 1); the copies are the huge-pointer memmove 0980:738F. Checked against the disassembly
// DIVERGENCE: the original moves whatever its far pointers address; here an offset or size that does not fit the array is a fatal error
public static class BitmapFrameRemoval
{
    private const int CountAt = 4;
    private const int TableAt = 6;
    private const int SlotSize = 4;

    /// <summary>
    /// Removes frame <paramref name="frame"/> from the resource in place. A resource with no frames, or a frame past its last, is left as it
    /// is. The bytes after the new size are stale and stay.
    /// </summary>
    // orig: sub_5E2AD: the count word at +4 less one is tested as a signed word (a count of 0 or above 32,768 ends the call) and the frame as an
    // unsigned word against it; for a frame before the last, the data of the frames after it moves down over its own (the length is the size
    // less the next frame's offset), and the removed length is the next offset less its own; for the last frame the removed length is the size
    // less its own offset. Then the size is reduced by it, the count by one, every offset by 4 and those of later frames by the removed length;
    // the table's later slots and the data move down 4 bytes, and the size is reduced by 4
    // BUG: the last step subtracts 4 from the size's low word and then subtracts the borrow from that same low word (sbb [si], 0 instead of
    // [si+2]), so a size whose low word is below 4 (a resource of 64 KiB or more) loses one more and keeps its high word
    public static void Remove(byte[] resource, int frame)
    {
        ArgumentNullException.ThrowIfNull(resource);
        var count = Word(resource, CountAt);
        var last = (short)(count - 1);
        if (last < 0 || (ushort)frame > (ushort)last)
        {
            return;
        }
        var index = (ushort)frame;
        var size = Dword(resource, 0);
        var removed = size;
        if (index != (ushort)last)
        {
            var next = Dword(resource, SlotAt(index + 1));
            removed = next;
            Move(resource, Dword(resource, SlotAt(index)), next, size - next);
        }
        removed -= Dword(resource, SlotAt(index));
        size -= removed;
        SetDword(resource, 0, size);
        SetWord(resource, CountAt, (ushort)(count - 1));
        for (var slot = 0; slot < count; slot++)
        {
            var offset = Dword(resource, SlotAt(slot)) - SlotSize;
            SetDword(resource, SlotAt(slot), slot > index ? offset - removed : offset);
        }
        var table = (uint)SlotAt(index);
        Move(resource, table, table + SlotSize, size - (table + SlotSize));
        var low = Word(resource, 0);
        var newLow = (ushort)(low - SlotSize);
        SetWord(resource, 0, low < SlotSize ? (ushort)(newLow - 1) : newLow);
    }

    private static int SlotAt(int slot) => TableAt + SlotSize * slot;

    // memmove(table + to, table + from, length), the offsets and the length in 32 bits
    // orig: the huge memmove sub_20B8F exe 0x15F8F (0980:738F) first subtracts 2 from the 32-bit length and returns on a borrow
    // BUG: so a move of a single byte does nothing: removing the last frame when exactly one byte follows its slot leaves that byte where it was
    // (found by the content-v1-3 differential campaign)
    private static void Move(byte[] resource, uint to, uint from, uint length)
    {
        if (length < 2)
        {
            return;
        }
        if ((ulong)to + length > (ulong)resource.Length || (ulong)from + length > (ulong)resource.Length)
        {
            throw new InvalidDataException("The image resource's size or frame offsets lie outside its bytes.");
        }
        Array.Copy(resource, from, resource, to, length);
    }

    private static ushort Word(byte[] resource, int at) => BinaryPrimitives.ReadUInt16LittleEndian(Bytes(resource, at, 2));

    private static uint Dword(byte[] resource, int at) => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(resource, at, 4));

    private static void SetWord(byte[] resource, int at, ushort value) => BinaryPrimitives.WriteUInt16LittleEndian(Bytes(resource, at, 2), value);

    private static void SetDword(byte[] resource, int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(Bytes(resource, at, 4), value);

    private static Span<byte> Bytes(byte[] resource, int at, int length) =>
        at >= 0 && at + length <= resource.Length ? resource.AsSpan(at, length)
            : throw new InvalidDataException("The image resource's frame table lies outside its bytes.");
}
