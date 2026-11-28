using DarkSun.Core.World;
using DarkSun.Core.World.Powers;

namespace DarkSun.Core.Characters;

/// <summary>The chunk services of the character file the creation screens work on: the active archive's delete and write, and the resource read.</summary>
// orig: gff_delete_chunk sub_33BA0 exe 0x28FA0 (matched), gff_write_chunk sub_336C4 (asm; GffArchiveSet.WriteChunk in DarkSun.Content) on the active archive; vm_resource_read on the open archives
public interface ICharacterChunks
{
    /// <summary>The bytes of a chunk, or null when no open archive has it.</summary>
    /// <param name="tag">the chunk type as the little-endian dword of its four letters</param>
    /// <param name="id">the chunk id</param>
    byte[]? Read(uint tag, int id);

    /// <summary>Removes a chunk from the active archive; the answer of the original is not used by the callers, so a missing chunk is no error.</summary>
    void Delete(uint tag, int id);

    /// <summary>Writes a chunk to the active archive.</summary>
    /// <returns>false when the write fails (the original's -1)</returns>
    bool Write(uint tag, int id, ReadOnlySpan<byte> bytes);
}

/// <summary>
/// A party slot's spell and psionic tables as chunks of a character file: the spell bytes (SPST), the psionic bytes (PSST) and the sphere words (PSIN),
/// written for a saved character and read back for a loaded one.
/// </summary>
/// <param name="world">the world, whose spell memory holds the four members' tables</param>
/// <param name="chunks">the character file</param>
// orig: sub_71036 exe 0x67A46 (named C, the write) and sub_7110E exe 0x67B1E (the read), overlay 170; the tables are the party's spell memory (save blocks 19..21):
// 3800:0168 + 0x8A * slot, 37F0:0077 + 0x22 * slot and 37F0:0000 + 7 * slot; tests: SlotSpellChunksTests
public sealed class SlotSpellChunks(GameWorld world, ICharacterChunks chunks)
{
    /// <summary>The spell bytes' chunk type, "SPST".</summary>
    // orig: 0x54535053
    public const uint SpellTag = 0x54535053;

    /// <summary>The psionic bytes' chunk type, "PSST".</summary>
    // orig: 0x54535350
    public const uint PsionicTag = 0x54535350;

    /// <summary>The sphere words' chunk type, "PSIN".</summary>
    // orig: 0x4E495350
    public const uint SphereTag = 0x4E495350;

    private const int SphereRow = 7;

    /// <summary>Writes a slot's three tables to the character file as chunks with an id, replacing the chunks of that id that are there.</summary>
    /// <param name="slot">the party slot, 0..3</param>
    /// <param name="id">the chunk id</param>
    /// <returns>true when all three writes succeed; the first failed write ends it (the chunks before it are written)</returns>
    // orig: sub_71036 exe 0x67A46 matched (slot, id): for SPST (0x8A bytes of 3800:0168 + 0x8A * slot), PSST (0x22 bytes of 37F0:0077 + 0x22 * slot) and PSIN (7 bytes of 37F0:0000 + 7 * slot)
    // the chunk of the id is deleted (sub_33BA0, the answer is not used) and written (sub_336C4); a write that answers -1 ends the routine with 0
    // DIVERGENCE: the original does not check the slot (a slot above 3 runs into the memory after the tables); here it throws
    // UNVERIFIED: no original case; ported from the matched C
    public bool Save(int slot, int id)
    {
        var (spells, psionics, spheres) = Tables(slot);
        return Replace(SpellTag, id, spells) && Replace(PsionicTag, id, psionics) && Replace(SphereTag, id, spheres);
    }

    /// <summary>Reads a slot's three tables from the chunks of an id.</summary>
    /// <param name="slot">the party slot, 0..3</param>
    /// <param name="id">the chunk id</param>
    /// <returns>true when all three chunks are there; the first missing one ends it (the tables before it are read)</returns>
    // orig: sub_7110E exe 0x67B1E matched (slot, id): vm_resource_read of SPST, PSST and PSIN into the same three places; a read that answers -1 ends the routine with 0
    // DIVERGENCE: the original reads the whole chunk whatever its size (a longer chunk runs over the next table); here at most the table's width is taken
    // DIVERGENCE: the slot is checked as in Save
    // UNVERIFIED: no original case; ported from the matched C
    public bool Load(int slot, int id)
    {
        var (spells, psionics, spheres) = Tables(slot);
        return Fill(SpellTag, id, spells) && Fill(PsionicTag, id, psionics) && Fill(SphereTag, id, spheres);
    }

    private bool Replace(uint tag, int id, Memory<byte> table)
    {
        chunks.Delete(tag, id);
        return chunks.Write(tag, id, table.Span);
    }

    private bool Fill(uint tag, int id, Memory<byte> table)
    {
        if (chunks.Read(tag, id) is not { } bytes)
        {
            return false;
        }
        bytes.AsSpan(0, Math.Min(bytes.Length, table.Length)).CopyTo(table.Span);
        return true;
    }

    private (Memory<byte> Spells, Memory<byte> Psionics, Memory<byte> Spheres) Tables(int slot)
    {
        if ((uint)slot >= SpellMemory.Members)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), $"No party slot {slot}.");
        }
        return (world.CombatAi.Book.PartyBytes.AsMemory(slot * SpellMemory.Spells, SpellMemory.Spells),
            world.CombatState.PowerFlags.AsMemory(slot * SpellMemory.Psionics, SpellMemory.Psionics),
            world.Spells.Spheres.AsMemory(slot * SphereRow, SphereRow));
    }
}
