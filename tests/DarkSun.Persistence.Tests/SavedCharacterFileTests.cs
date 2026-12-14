using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Characters;
using Xunit.Abstractions;

namespace DarkSun.Persistence.Tests;

/// <summary>
/// The saved-character file the roster reads and the character export writes (<see cref="SavedCharacterFile"/>), over the player's CHARSAVE.GFF: the id chunks, the copy in the save folder the
/// changes go to, and the game's own file left alone. Without the game they report nothing to check.
/// </summary>
public sealed class SavedCharacterFileTests(ITestOutputHelper output)
{
    private static string Folder() => Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "charsave-tests", Guid.NewGuid().ToString("N"))).FullName;

    private static string? Game()
    {
        var folder = GameDirectory.Locate();
        return folder is not null && File.Exists(Path.Combine(folder, "CHARSAVE.GFF")) ? Path.Combine(folder, "CHARSAVE.GFF") : null;
    }

    [Fact]
    public void TheIdChunksAreReadFromTheGamesFileWhenTheSaveFolderHasNone()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var file = new SavedCharacterFile(null!, Path.Combine(Folder(), "CHARSAVE.GFF"), game);
        var archive = GffArchive.Parse(File.ReadAllBytes(game));

        file.Open();
        var ids = Enumerable.Range(1, 19).Select(n => file.ReadId(n)).ToList();
        file.Close();

        output.WriteLine($"ids {string.Join(", ", ids.Select(id => id?.ToString() ?? "-"))}");
        var held = archive.Chunks(GffTag.Parse("CACT")).Select(c => c.Id).ToList();
        Assert.NotEmpty(held);
        foreach (var chunk in held.Where(c => c is >= 1 and <= 19))
        {
            Assert.Equal(archive.ReadChunk(GffTag.Parse("CACT"), chunk)![0] | archive.ReadChunk(GffTag.Parse("CACT"), chunk)![1] << 8, (ushort)ids[chunk - 1]!.Value);
        }
        Assert.False(File.Exists(file.FilePath));
    }

    [Fact]
    public void AChangeIsWrittenToTheSaveFoldersCopyAtTheCloseAndTheGamesFileIsLeftAlone()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var before = File.ReadAllBytes(game);
        var path = Path.Combine(Folder(), "CHARSAVE.GFF");
        var file = new SavedCharacterFile(null!, path, game);

        file.Open();
        Assert.True(file.Select());
        file.DeleteChunk(1);
        file.WriteId(1, 77);
        Assert.Equal((short?)77, file.ReadId(1));
        Assert.False(File.Exists(path));
        file.Close();

        Assert.True(File.Exists(path));
        Assert.Equal(before, File.ReadAllBytes(game));
        var reopened = new SavedCharacterFile(null!, path, game);
        reopened.Open();
        Assert.Equal((short?)77, reopened.ReadId(1));
        reopened.Close();
        var archive = GffArchive.Parse(File.ReadAllBytes(path));
        Assert.Equal(77, BitConverter.ToInt16(archive.ReadChunk(GffTag.Parse("CACT"), 1)!));
    }

    [Fact]
    public void ACharacterChunkIsWrittenAndReadBackWithTheSpellChunkTags()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var path = Path.Combine(Folder(), "CHARSAVE.GFF");
        var file = new SavedCharacterFile(null!, path, game);

        file.Open();
        Assert.True(file.Write(SlotSpellChunks.SpellTag, 9, [1, 2, 3]));
        Assert.Equal([1, 2, 3], file.Read(SlotSpellChunks.SpellTag, 9));
        file.Delete(SlotSpellChunks.SpellTag, 9);
        Assert.Null(file.Read(SlotSpellChunks.SpellTag, 9));
        file.Close();
    }

    // GitHub issue #11: a CHARSAVE.GFF without the header's write-through flag 8 kept its old header and directory after a character was written, so the second
    // character's read of the file failed. The game's file with the flag cleared stands for such a file
    [Fact]
    public void AFileWithoutTheWriteThroughFlagIsReadableAfterEachSavedCharacter()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var seed = File.ReadAllBytes(game);
        seed[20] &= unchecked((byte)~OpenGffArchive.WriteThrough);
        var folder = Folder();
        var seedPath = Path.Combine(folder, "seed", "CHARSAVE.GFF");
        Directory.CreateDirectory(Path.GetDirectoryName(seedPath)!);
        File.WriteAllBytes(seedPath, seed);
        var path = Path.Combine(folder, "CHARSAVE.GFF");
        var file = new SavedCharacterFile(null!, path, seedPath);

        for (var character = 0; character < 3; character++)
        {
            var id = 20 + character;
            file.Open();
            Assert.True(file.Write(GffTag.Parse("CHAR").Value, id, new byte[700 + character]));
            file.WriteId(id, (short)(-32767 + character));
            Assert.Equal((short?)(-32767 + character), file.ReadId(id));
            file.Close();

            Assert.Equal((short?)(-32767 + character), file.ReadId(id));
            var archive = GffArchive.Parse(File.ReadAllBytes(path));
            Assert.Equal(700 + character, archive.ReadChunk(GffTag.Parse("CHAR"), id)!.Length);
        }
    }

    [Fact]
    public void AFileNobodyHasHoldsNoCharactersAndCannotBeSelected()
    {
        var file = new SavedCharacterFile(null!, Path.Combine(Folder(), "none.gff"));

        file.Open();

        Assert.Null(file.ReadId(1));
        Assert.False(file.Select());
        Assert.False(file.Write(SlotSpellChunks.SpellTag, 1, [1]));
        file.Close();
        Assert.False(File.Exists(file.FilePath));
    }

    // orig: sub_7CF7B writes the 11-byte PREF/100 into CHARSAVE.GFF after a save; sub_7D09B reads it back after a load
    [Fact]
    public void TheSavesPreferencesRecordIsWhatTheNextLoadReads()
    {
        if (Game() is not { } game)
        {
            return;
        }
        var folder = Folder();
        byte[] frame = [0, 0, 0x64, 0x3F, 0x64, 1, 0, 1, 0, 0, 0];
        new SaveMenuDisk(new SaveSlots(folder), null, null, (_, _) => false, "", game).WritePreferences(frame);
        Assert.Equal(frame, new SaveMenuDisk(new SaveSlots(folder), null, null, (_, _) => false).ReadPreferences());
        byte[] again = [2, 0, 0x64, 0x3F, 0x64, 0, 0, 0, 0, 1, 0];
        new SaveMenuDisk(new SaveSlots(folder), null, null, (_, _) => false, "", game).WritePreferences(again);
        Assert.Equal(again, new SaveMenuDisk(new SaveSlots(folder), null, null, (_, _) => false).ReadPreferences());
    }
}
