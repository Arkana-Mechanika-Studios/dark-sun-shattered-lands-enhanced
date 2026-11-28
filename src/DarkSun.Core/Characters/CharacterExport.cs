using System.Buffers.Binary;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Regions;

namespace DarkSun.Core.Characters;

/// <summary>
/// The export of a party member to the saved-character file (CHARSAVE.GFF): the member takes the chunk number that already holds the id, or a free one, and
/// the id, the character with its objects and the spell tables are written there.
/// </summary>
/// <param name="world">the world, whose combat record holds the member's id and whose object graph is written</param>
/// <param name="file">the saved-character file: the id chunks (CACT) and the archive selection</param>
/// <param name="chunks">the file's other chunks (the character, CHAR)</param>
/// <param name="spells">the writer of the member's spell tables</param>
// orig: sub_70113 exe 0x668C3 (matched); tests: CharacterExportTests
public sealed class CharacterExport(GameWorld world, ISavedCharacterFile file, ICharacterChunks chunks, SlotSpellChunks spells)
{
    /// <summary>The character chunk's type, "CHAR".</summary>
    // orig: 0x52414843
    public const uint CharacterTag = 0x52414843;

    private const int FirstResource = 1;
    private const int ResourceLimit = 0x14;
    private const int NoResource = -1;

    /// <summary>
    /// Exports a party member: the file's id chunks 1..19 are read in turn until one holds the member's id (that chunk is the member's) or the end; a chunk that
    /// cannot be read or holds 0 is free, and the last free one before the end of the search is taken when none holds the id; with a chunk, its id is replaced
    /// by the member's, the member's character (the graph of its objects) is written as the CHAR chunk of that number and the spell tables follow.
    /// </summary>
    /// <param name="slot">the party slot, 0..3</param>
    // orig: sub_70113 exe 0x668C3 (a0 the slot): sub_71419 (open); for chunk 1 to 19 while no chunk holds the id: vm_resource_read of CACT n into a word, when it fails or is 0
    // the chunk is free (v2 = n), else when the word equals the combat record's word +6 of the slot it is the member's (si = n); si = -1 takes the free one; none: no
    // write; sub_33554 selects the file and, when it succeeds, sub_33BA0 deletes CACT n and sub_336C4 writes the id (2 bytes); sub_71A96 (slot, the archive, 0, n, "CHAR")
    // collects the graph of the slot, copies its entries and records and (sub_71C55) selects the file, deletes CHAR n and writes the blob, answering 1 when it wrote;
    // then sub_71036 (slot, n) writes SPST, PSST and PSIN; sub_71455 (close)
    // C: the free chunk is the last one met before the search ends, not the first (the assignment is made on every free chunk)
    // DIVERGENCE: the original closes the file only when it opened it (the answer of sub_71419); here the file is opened and closed around the export. A chunk that
    // holds less than a word reads as unreadable (the host's ReadId answers null), where the original reads the chunk's bytes whatever its size
    public void Export(int slot)
    {
        var id = BinaryPrimitives.ReadInt16LittleEndian(world.CombatRecords.Combatant(slot)[CombatRecords.ExternalId..]);
        var holding = NoResource;
        var free = NoResource;
        file.Open();
        for (var resource = FirstResource; resource < ResourceLimit && holding == NoResource; resource++)
        {
            if (file.ReadId(resource) is not { } held || held == 0)
            {
                free = resource;
            }
            else if (held == id)
            {
                holding = resource;
            }
        }
        var chunk = holding == NoResource ? free : holding;
        if (chunk != NoResource)
        {
            if (file.Select())
            {
                file.DeleteChunk(chunk);
                file.WriteId(chunk, id);
            }
            if (WriteCharacter(slot, chunk))
            {
                spells.Save(slot, chunk);
            }
        }
        file.Close();
    }

    // orig: sub_71A96 exe 0x68526 (the graph, GraphBlob) and sub_71C55 exe 0x686E5 (the archive selected, the chunk deleted and written; 1 when written)
    private bool WriteCharacter(int slot, int chunk)
    {
        var blob = GraphBlob.Build(world, world.Contents.Graphs, slot);
        if (!file.Select())
        {
            return false;
        }
        chunks.Delete(CharacterTag, chunk);
        return chunks.Write(CharacterTag, chunk, blob);
    }
}
