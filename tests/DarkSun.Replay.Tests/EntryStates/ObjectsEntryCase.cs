using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Scripting;
using DarkSun.Core.Objects;

namespace DarkSun.Replay.Tests.EntryStates;

/// <summary>
/// The Objects subsystem of a recorded-entry bundle: the object store the object-search routines of exe 0xD86B..0xDD04 run over, built from the typed cells of the entry
/// state (the catalog 3972:0C36, the four record pools behind the far pointers DS:165D / 1665 / 1661 / 1669) with the player's object layout (GPLX/1, the table the game loads into
/// DS:53F5.. at start-up), and the latches every object access leaves (DS:42C8 the last field's far address, DS:42D0 the error word, 377C:0005 the last field's type). Only the bytes the
/// bundle observed are read: a pool byte it did not observe is zero here and is never compared.
/// </summary>
internal sealed class ObjectsEntryCase(EntryState state)
{
    // the pool pointer cells and the record sizes per kind (items, combat records, characters, item templates)
    private static readonly (ObjectKind Kind, int Cell, int Stride, int Records)[] Pools =
    [
        (ObjectKind.Item, 0x165D, 21, 400), (ObjectKind.Combatant, 0x1665, 58, 42), (ObjectKind.Character, 0x1661, 71, 20), (ObjectKind.ItemTemplate, 0x1669, 20, 116),
    ];

    private static readonly Lazy<ObjectLayout?> Layout = new(() =>
    {
        if (GameDirectory.Locate() is not { } folder)
        {
            return null;
        }
        return new ScriptLibrary(GffArchive.Parse(TestInputs.ReadGameFile(Path.Combine(folder, "GPLDATA.GFF")))).ReadObjectLayout();
    });

    public EntryState State { get; } = state;

    public WorldEntryCase Cells { get; } = new(state);

    /// <summary>Whether the player's object layout (GPLDATA.GFF) is available.</summary>
    public static bool HasLayout => Layout.Value is not null;

    /// <summary>The linear address of each pool the entry holds (-1 when its pointer cell was not observed: the pool then reads as zeros and any use of it is a difference).</summary>
    public IReadOnlyDictionary<ObjectKind, int> PoolAt { get; private set; } = new Dictionary<ObjectKind, int>();

    /// <summary>The store over the entry's cells.</summary>
    public ObjectStore Store()
    {
        var pools = new byte[]?[ObjectLayout.Kinds];
        var at = new Dictionary<ObjectKind, int>();
        foreach (var (kind, cell, stride, records) in Pools)
        {
            if (State.Entry.Covers(WorldRam.Ds(cell), 4))
            {
                var pointer = Cells.Pointer(WorldRam.Ds(cell), "a pool pointer");
                at[kind] = pointer;
                pools[(int)kind - 1] = Sparse(pointer, stride * records);
            }
            else
            {
                at[kind] = -1;
                pools[(int)kind - 1] = new byte[stride * records];
            }
        }
        PoolAt = at;
        return new ObjectStore(Layout.Value ?? throw new WorldLoaderLimit("no game folder: the object layout comes from GPLDATA.GFF"), Sparse(WorldRam.Catalog, WorldRam.CatalogBytes), pools);
    }

    /// <summary>The bytes of a span with the unobserved ones zero.</summary>
    public byte[] Sparse(int at, int length)
    {
        var bytes = new byte[length];
        for (var i = 0; i < length; i++)
        {
            if (State.Entry.Covers(at + i, 1))
            {
                bytes[i] = State.Entry.Bytes[at + i];
            }
        }
        return bytes;
    }

    /// <summary>The cells of a C# block where the original's exit has them: the runs of the block the exit observed.</summary>
    public void Observed(Projection p, string name, int at, byte[] block)
    {
        for (var i = 0; i < block.Length;)
        {
            if (!State.Exit.Covers(at + i, 1))
            {
                i++;
                continue;
            }
            var start = i;
            while (i < block.Length && State.Exit.Covers(at + i, 1))
            {
                i++;
            }
            p.Cell(name, at + start, block[start..i]);
        }
    }

    /// <summary>
    /// The cells every object access leaves: the catalog (the reference entry), the error word DS:42D0, the last field DS:42C8 (compared by its linear address) and its type 377C:0005,
    /// against the original's exit. Returns a difference, or null.
    /// </summary>
    public string? Latches(Projection p, ObjectStore store)
    {
        Observed(p, "the object catalog", WorldRam.Catalog, store.Catalog.ToArray());
        p.Word("the error word DS:42D0", WorldRam.Ds(0x42D0), store.LastError);
        long field;
        if (store.LastField is { } f)
        {
            var (_, _, stride, _) = Pools.Single(x => x.Kind == f.Kind);
            field = PoolAt[f.Kind] < 0 ? -1 : PoolAt[f.Kind] + f.Index * stride + f.Offset;
        }
        else
        {
            field = Far.Linear(State.Entry.Integer(WorldRam.Ds(0x42C8), 4, false, "DS:42C8"));
        }
        var exitField = Far.Linear(State.Exit.Integer(WorldRam.Ds(0x42C8), 4, false, "exit DS:42C8"));
        if (field != exitField)
        {
            return $"the last field DS:42C8: original {exitField:X5}, C# {field:X5}";
        }
        // the type of the last field looked up: the C# keeps 0 until a lookup sets it, and the original's cell then still holds the entry's value
        var type = store.LastType != 0 ? store.LastType : State.Entry.Integer(Far.Image(0x377C, 5), 1, false, "377C:0005");
        var exitType = State.Exit.Integer(Far.Image(0x377C, 5), 1, false, "exit 377C:0005");
        if (type != exitType)
        {
            return $"the last field type 377C:0005: original {exitType:X2}, C# {type:X2}";
        }
        p.Homeless("the object accessor's field latch DS:42C8 (compared by its linear address)", WorldRam.Ds(0x42C8), 4);
        p.Homeless("the object accessor's type latch 377C:0005 (compared)", Far.Image(0x377C, 5), 1);
        return null;
    }
}
