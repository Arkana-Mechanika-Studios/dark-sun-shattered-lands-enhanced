using System.Text;
using DarkSun.Content.Gff;

namespace DarkSun.Persistence;

/// <summary>One bank of saved state: its blocks by number (1-60), each as the bytes the game wrote.</summary>
public sealed record SaveBank(int Number, IReadOnlyDictionary<int, byte[]> Blocks);

/// <summary>A chunk of the save that is neither a block nor the caption (ETME, ETAB), kept as written.</summary>
public sealed record SaveChunk(GffTag Type, int Id, byte[] Bytes);

/// <summary>
/// The saved state inside a working archive (DARKSAVE.GFF, DARKRUN.GFF, SAVEnn.SAV): SAVE chunks 60 * bank + block,
/// the 45-byte caption STXT/1 and the other chunks the archive carries (ETME, ETAB). Blocks keep their bytes exactly;
/// their typed meanings are added block by block. Written back over the archive it was read from, a save keeps that
/// file's layout: every chunk of unchanged size is rewritten in place, so a save the game wrote comes back byte for
/// byte, holes and free list included.
/// </summary>
// orig: save_serialize_bank sub_721D4 exe 0x68C64 matched; save_restore_bank sub_7234E exe 0x68DDE matched; tests: SaveGameTests
// DIVERGENCE: reading rejects SAVE ids that are not 60 * bank + block of an existing block; the original only ever
// asks for the ids it wrote.
// DIVERGENCE (byte equality with DOS saves only; the files read through the directory either way): when a chunk's size changes (block 8 grows and shrinks with the visible objects) the original's GFF
// writer moves chunks and records the freed space (seen in its saves); that allocator is not ported, so such a save
// is written packed, without gaps, keeping the chunk order, type order and header words as read. The original reads
// either through the directory.
public sealed class SaveGame
{
    public static readonly GffTag SaveType = GffTag.Parse("SAVE");
    public static readonly GffTag CaptionType = GffTag.Parse("STXT");
    public const int CaptionId = 1;
    public const int CaptionLength = 45;

    public SaveGame(IReadOnlyDictionary<int, SaveBank> banks, byte[]? caption, IReadOnlyList<SaveChunk> others,
        IReadOnlyList<GffTag> typeOrder, uint headerFlags, uint headerExtra, GffArchive? source = null)
    {
        _source = source;
        TypeOrder = typeOrder ?? throw new ArgumentNullException(nameof(typeOrder));
        Banks = banks ?? throw new ArgumentNullException(nameof(banks));
        Caption = caption;
        Others = others ?? throw new ArgumentNullException(nameof(others));
        HeaderFlags = headerFlags;
        HeaderExtra = headerExtra;
    }

    private readonly GffArchive? _source;

    /// <summary>The archive's other chunks, in file order.</summary>
    public IReadOnlyList<SaveChunk> Others { get; }

    /// <summary>The directory's type order as read.</summary>
    public IReadOnlyList<GffTag> TypeOrder { get; }

    public uint HeaderFlags { get; }
    public uint HeaderExtra { get; }

    public IReadOnlyDictionary<int, SaveBank> Banks { get; }

    /// <summary>The caption bytes as written (45), or null when the archive has none.</summary>
    public byte[]? Caption { get; }

    public string? CaptionText => Caption is null ? null : Encoding.Latin1.GetString(Caption).TrimEnd('\0');

    public static SaveGame Read(GffArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        var banks = new SortedDictionary<int, SortedDictionary<int, byte[]>>();
        foreach (var chunk in archive.Chunks(SaveType))
        {
            if (chunk.Id < 1)
            {
                throw new InvalidDataException($"SAVE chunk id {chunk.Id} is not 60 * bank + block.");
            }
            var bank = (chunk.Id - 1) / SaveBlocks.Count;
            var block = (chunk.Id - 1) % SaveBlocks.Count + 1;
            if (block > SaveBlocks.BlocksIn(bank))
            {
                throw new InvalidDataException($"Bank {bank} has no block {block} (SAVE/{chunk.Id}).");
            }
            if (!banks.TryGetValue(bank, out var blocks))
            {
                banks[bank] = blocks = [];
            }
            blocks[block] = archive.Read(chunk).ToArray();
        }
        var caption = archive.ReadChunk(CaptionType, CaptionId);
        var others = archive.Types.Where(t => t.Tag != SaveType && t.Tag != CaptionType).SelectMany(t => archive.Chunks(t.Tag))
            .OrderBy(c => c.Offset).Select(c => new SaveChunk(c.Type, c.Id, archive.Read(c).ToArray())).ToList();
        return new SaveGame(banks.ToDictionary(b => b.Key, b => new SaveBank(b.Key, b.Value)), caption, others,
            archive.Types.Select(t => t.Tag).ToList(), archive.Header.Flags, archive.Header.Extra, archive);
    }

    /// <summary>This save with one bank replaced (or added).</summary>
    public SaveGame WithBank(SaveBank bank)
    {
        ArgumentNullException.ThrowIfNull(bank);
        var banks = new Dictionary<int, SaveBank>(Banks) { [bank.Number] = bank };
        return new SaveGame(banks, Caption, Others, TypeOrder, HeaderFlags, HeaderExtra, _source);
    }

    /// <summary>This save with chunks of other types added or replaced (the transfer chunks of a region change).</summary>
    public SaveGame WithOthers(IEnumerable<SaveChunk> chunks)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        var others = Others.ToList();
        var order = TypeOrder.ToList();
        foreach (var chunk in chunks)
        {
            var at = others.FindIndex(o => o.Type == chunk.Type && o.Id == chunk.Id);
            if (at >= 0)
            {
                others[at] = chunk;
            }
            else
            {
                others.Add(chunk);
            }
            if (!order.Contains(chunk.Type))
            {
                order.Add(chunk.Type);
            }
        }
        return new SaveGame(Banks, Caption, others, order, HeaderFlags, HeaderExtra, _source);
    }

    /// <summary>This save with its caption (STXT/1, 45 bytes) replaced.</summary>
    // orig: save_serialize_bank sub_721D4 exe 0x68C64: the caption, when given, replaces STXT/1 with exactly 45 bytes
    public SaveGame WithCaption(byte[] caption)
    {
        ArgumentNullException.ThrowIfNull(caption);
        var fitted = new byte[CaptionLength];
        caption.AsSpan(0, Math.Min(caption.Length, CaptionLength)).CopyTo(fitted);
        return new SaveGame(Banks, fitted, Others, TypeOrder, HeaderFlags, HeaderExtra, _source);
    }

    /// <summary>The archive as the game writes it.</summary>
    // orig: save_serialize_bank sub_721D4 exe 0x68C64 matched (one SAVE chunk per block); tests: SaveGameTests
    public GffArchive ToArchive() => InPlace() ?? Packed();

    /// <summary>The source file with every chunk rewritten in place, or null when a chunk was added, removed or resized.</summary>
    private GffArchive? InPlace()
    {
        if (_source is null)
        {
            return null;
        }
        var chunks = Chunks().ToList();
        var placed = new List<(GffChunk At, byte[] Bytes)>(chunks.Count);
        foreach (var (type, id, bytes) in chunks)
        {
            if (!_source.TryFind(type, id, out var at) || at.Length != bytes.Length)
            {
                return null;
            }
            placed.Add((at, bytes));
        }
        if (placed.Count != _source.Types.Sum(t => _source.Chunks(t.Tag).Count()))
        {
            return null;
        }
        var file = _source.ToBytes();
        foreach (var (at, bytes) in placed)
        {
            bytes.CopyTo(file, (int)at.Offset);
        }
        return GffArchive.Parse(file);
    }

    private IEnumerable<(GffTag Type, int Id, byte[] Bytes)> Chunks()
    {
        foreach (var other in Others)
        {
            yield return (other.Type, other.Id, other.Bytes);
        }
        foreach (var bank in Banks.Values.OrderBy(b => b.Number))
        {
            foreach (var (block, bytes) in bank.Blocks.OrderBy(b => b.Key))
            {
                yield return (SaveType, SaveBlocks.ChunkId(bank.Number, block), bytes);
            }
        }
        if (Caption is not null)
        {
            yield return (CaptionType, CaptionId, Caption);
        }
    }

    private GffArchive Packed()
    {
        var builder = new GffBuilder();
        foreach (var (type, id, bytes) in Chunks())
        {
            builder.Add(type, id, bytes);
        }
        return builder.Build(HeaderFlags, HeaderExtra, TypeOrder);
    }
}
