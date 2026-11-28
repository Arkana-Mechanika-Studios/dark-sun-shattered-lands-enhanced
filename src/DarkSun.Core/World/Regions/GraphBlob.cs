using System.Buffers.Binary;
using DarkSun.Core.Objects;

namespace DarkSun.Core.World.Regions;

/// <summary>
/// The bytes an actor's object graph is written to a file as: the collected entries, each header followed by its record, then the end header. The party's
/// transfer between regions and the character export write the same blob into different archives.
/// </summary>
public static class GraphBlob
{
    /// <summary>Collects the graph of an actor and lays it out as the blob.</summary>
    /// <param name="world">the world, whose record pools the entries name</param>
    /// <param name="graphs">the graph walker</param>
    /// <param name="actor">the actor's handle</param>
    // orig: sub_71A96 exe 0x68526 with a6 = 0 (the graph stays) and its entry copier sub_71C0A exe 0x6869A: the collected entries, each header followed by its record, then the end header
    public static byte[] Build(GameWorld world, ObjectGraphs graphs, int actor)
    {
        var entries = new byte[ObjectGraphs.BufferSize];
        var count = graphs.Collect(actor, entries);
        var blob = new List<byte>();
        for (var i = 0; i < count; i++)
        {
            var header = entries.AsSpan(i * RdffHeader.Size, RdffHeader.Size);
            blob.AddRange(header.ToArray());
            var kind = (ObjectKind)header[2];
            var index = BinaryPrimitives.ReadInt16LittleEndian(header[4..]);
            var size = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]);
            if (size > 0 && world.Objects.Pool(kind) is { } pool)
            {
                blob.AddRange(pool.AsSpan(index * world.Objects.Layout.Stride(kind), size).ToArray());
            }
        }
        var end = entries.AsSpan(0, RdffHeader.Size).ToArray();
        end[0] = RdffHeader.EndOperation;
        end[8] = end[9] = 0;
        blob.AddRange(end);
        return [.. blob];
    }
}
