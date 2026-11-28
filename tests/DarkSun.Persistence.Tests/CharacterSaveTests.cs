using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Characters;
using DarkSun.Content.Records;

namespace DarkSun.Persistence.Tests;

public sealed class CharacterSaveTests
{
    [Fact]
    public void ACharacterChainComesBackFromItsTypedRecords()
    {
        var combat = new byte[CombatantRecord.Size];
        combat[0] = 27;                                   // HP
        combat[26] = 10;                                  // AC
        "Garn \0junk"u8.ToArray().CopyTo(combat, 40);     // a name with bytes left after its end
        var sheet = new byte[CharacterRecord.Size];
        sheet[0] = 0xA0; sheet[1] = 0x0F;                 // 4000 XP
        sheet[24] = 1;                                    // human
        sheet[33] = 9;                                    // fighter
        sheet[36] = 3;                                    // level 3
        sheet[16] = 0x5A;                                 // an unknown byte
        var item = new byte[ItemRecord.Size];
        item[10] = 7;
        item[20] = 0x33;
        var chunk = RdffChain.Encode([
            new RdffRecord(1, 7, RdffRecord.CombatantType, 0, 0, combat),
            new RdffRecord(3, 0, RdffRecord.CharacterType, 0, 71, sheet),
            new RdffRecord(2, 0, RdffRecord.ItemType, 4, 77, item),
            new RdffRecord(RdffRecord.EndAction, 7, 2, 0, 0, []),
        ]);

        var saved = RdffObject.Read(15, chunk);

        Assert.Equal("Garn ", saved.Combatant!.Combatant.Name);
        Assert.Equal(27, saved.Combatant!.Combatant.HitPoints);
        Assert.Equal(4000u, saved.Character!.Character.Experience);
        Assert.Equal(Race.Human, saved.Character!.Character.Race);
        Assert.Equal(new ClassLevel(CharacterClass.Fighter, 3, 0), saved.Character!.Character.Classes[0]);
        Assert.Equal(7, Assert.Single(saved.Items).Item.ItemIndex);
        Assert.Equal(chunk, saved.ToChunk());
    }

    [Fact]
    public void ARenamedCombatantGetsAZeroPaddedName()
    {
        var record = CombatantRecord.Read(new byte[CombatantRecord.Size]);
        var renamed = record with { Combatant = record.Combatant with { Name = "Sadira" } };
        var bytes = renamed.ToBytes();
        Assert.Equal("Sadira\0"u8.ToArray(), bytes.AsSpan(40, 7).ToArray());
        Assert.Equal("Sadira", CombatantRecord.Read(bytes).Combatant.Name);
    }

    [Fact]
    public void ChainsMustEndWithAnEndRecord()
    {
        var open = RdffChain.Encode([new RdffRecord(1, 0, RdffRecord.ItemType, 0, 0, new byte[ItemRecord.Size])]);
        Assert.Throws<InvalidDataException>(() => RdffChain.Parse(open));
    }

    /// <summary>
    /// The player's CHARSAVE.GFF (only read): every exported character decodes and its CHAR chunk comes back byte
    /// for byte from the typed records; the premade fighter reads as the XP table describes him.
    /// </summary>
    [Fact]
    public void TheInstalledCharacterExportReadsAndComesBack()
    {
        if (GameDirectory.Locate() is not { } folder || !File.Exists(Path.Combine(folder, "CHARSAVE.GFF")))
        {
            return;
        }
        var archive = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "CHARSAVE.GFF")));
        var characters = CharacterSave.Read(archive);

        Assert.NotEmpty(characters);
        foreach (var c in characters)
        {
            Assert.Equal(archive.ReadChunk(CharacterSave.CharacterType, c.Id), c.ToChunk());
        }
        var garn = characters.FirstOrDefault(c => c.Combatant!.Combatant.Name.TrimEnd() == "Garn");
        if (garn is not null)
        {
            var sheet = garn.Character!.Character;
            Assert.Equal(Race.Human, sheet.Race);
            Assert.Equal(CharacterClass.Fighter, sheet.Classes[0].Class);
            Assert.Equal(3, sheet.Classes[0].Level);
            Assert.Equal(4000u, sheet.Experience);    // the fighter's level-3 threshold (40 x 100)
        }
    }
}
