using DarkSun.Content.Gff;
using DarkSun.Content.Records;

namespace DarkSun.Persistence;

/// <summary>
/// CHARSAVE.GFF: the exported characters (CHAR chunks). The companion chunks (PSIN, PSST, SPST, CACT, PREF, TEXT)
/// stay in the archive until their formats are established.
/// </summary>
// orig: CHARSAVE layout; tests: CharacterSaveTests
public static class CharacterSave
{
    public static readonly GffTag CharacterType = GffTag.Parse("CHAR");

    /// <summary>Every exported character; each has its combat and its character record.</summary>
    public static IReadOnlyList<RdffObject> Read(GffArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        return [.. archive.Chunks(CharacterType).Select(c =>
        {
            var o = RdffObject.Read(c.Id, archive.Read(c));
            return o.Combatant is not null && o.Character is not null
                ? o : throw new InvalidDataException($"CHAR/{c.Id} lacks its combat or character record.");
        })];
    }
}
