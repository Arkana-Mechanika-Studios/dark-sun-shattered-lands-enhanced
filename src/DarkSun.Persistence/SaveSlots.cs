using System.Text;
using System.Text.RegularExpressions;
using DarkSun.Content.Gff;
using DarkSun.Core.Frontend;
using DarkSun.Core.World;

namespace DarkSun.Persistence;

/// <summary>
/// The save folder of the rewrite: the numbered saved games (SAVE01.SAV..SAVE10.SAV) the load and save selector lists, reads captions from and writes. The
/// folder is the rewrite's own, never the installed game's; the selector knows the files by the DOS paths it builds, and a path is mapped to its file name
/// inside this folder only.
/// </summary>
// orig: the slot files "SAVE%.2d.SAV" of sub_7CF7B exe 0x7468B and the scan "SAVE??.SAV" of sub_7CCD2 exe 0x743E2, over the DOS current directory;
// tests: FrontSaveTests
// DIVERGENCE: the folder is the host's save folder (the original's is the game directory, where it also keeps DARKRUN.GFF); the scan returns the names in
// name order (the original's is the directory's): the slots are placed by number, so the order can only change which caption spills
public sealed partial class SaveSlots(string folder)
{
    private static readonly GffTag CaptionType = GffTag.Parse("STXT");

    [GeneratedRegex(@"^SAVE..\.SAV$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SlotName();

    /// <summary>The folder the saves live in.</summary>
    public string Folder { get; } = folder ?? throw new ArgumentNullException(nameof(folder));

    /// <summary>The file name of a slot (1 to 10): SAVE01.SAV.</summary>
    public static string SlotFile(int number) => $"SAVE{number:D2}.SAV";

    /// <summary>The path of a file in the folder from the DOS path the selector built (only its file name counts).</summary>
    public string Resolve(string dosPath)
    {
        ArgumentNullException.ThrowIfNull(dosPath);
        var name = dosPath[(dosPath.LastIndexOfAny(['\\', '/', ':']) + 1)..];
        return Path.Combine(Folder, name);
    }

    /// <summary>The names of the files that look like saved games (SAVE??.SAV), in name order.</summary>
    // orig: sub_4070A / sub_40776 (findfirst / findnext) over "SAVE??.SAV" in sub_7CCD2
    public IEnumerable<string> Find()
    {
        if (!Directory.Exists(Folder))
        {
            return [];
        }
        return Directory.EnumerateFiles(Folder).Select(Path.GetFileName).OfType<string>().Where(n => SlotName().IsMatch(n))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The 45 caption bytes (STXT/1) of a saved game, or null when the file is missing, not an archive or has no caption.</summary>
    // orig: sub_7CC1C exe 0x7432C: open the file as an archive, read STXT/1; a failure leaves the slot empty
    public byte[]? ReadCaption(string path)
    {
        try
        {
            var file = Resolve(path);
            return File.Exists(file) ? GffArchive.Parse(File.ReadAllBytes(file)).ReadChunk(CaptionType, SaveGame.CaptionId) : null;
        }
        catch (Exception x) when (x is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The saved game of a file.</summary>
    public SaveGame? Read(string path)
    {
        try
        {
            var file = Resolve(path);
            return File.Exists(file) ? SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(file))) : null;
        }
        catch (Exception x) when (x is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Writes a saved game's archive to a file of the folder (through a temporary file, so a failed write leaves the old save).</summary>
    // orig: the destination of save_copy_to_disk exe 0x6912D
    public bool Write(string path, byte[] archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        try
        {
            Directory.CreateDirectory(Folder);
            var file = Resolve(path);
            var temporary = file + ".tmp";
            File.WriteAllBytes(temporary, archive);
            File.Move(temporary, file, overwrite: true);
            return true;
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The caption text of 45 bytes: up to the first zero.</summary>
    public static string CaptionText(byte[] caption) => Encoding.Latin1.GetString(caption).Split('\0')[0];
}

/// <summary>
/// The disk service of the selector over a running game: the writer serializes bank 0 of the world into the working save and writes the file, the reader
/// hands the file and its path to the host (<paramref name="load"/>), which makes it the running game. Without a world (the title) it can only read.
/// </summary>
// orig: save_copy_to_disk sub_7269D exe 0x6912D (serialize bank 0 with the caption into the working archive, close it, copy it to the destination) and
// save_copy_from_disk exe 0x69218 (copy the file over the working archive, restore bank 0); tests: FrontSaveTests
// DIVERGENCE: the capacity preflight (the free-space query and the two warnings, which do not stop the save) is not ported; the working archive is the
// RegionBanks' save in memory
/// <param name="charactersSeed">the game's own CHARSAVE.GFF, which the save folder's copy starts from (only read), or null</param>
public sealed class SaveMenuDisk(SaveSlots slots, GameWorld? world, RegionBanks? banks, Func<SaveGame, string, bool> load, string pathPrefix = "",
    string? charactersSeed = null) : ISaveMenuFiles
{
    private static readonly GffTag PreferencesTag = GffTag.Parse("PREF");
    private const int PreferencesId = 100;

    private SaveGame? _loaded;

    /// <inheritdoc />
    public string PathPrefix { get; } = pathPrefix;

    /// <inheritdoc />
    public IEnumerable<string> FindSlotFiles() => slots.Find();

    /// <inheritdoc />
    public byte[]? ReadCaption(string path) => slots.ReadCaption(path);

    /// <inheritdoc />
    public bool Write(string path, string caption)
    {
        if (world is null || banks is null || !banks.Serialize(world, 0, Encoding.Latin1.GetBytes(caption)))
        {
            return false;
        }
        // the transfer chunks of the region changes (the party's actor records and graphs) live in the working archive the original copies to the file
        var saved = banks.Working.WithOthers(world.Regions.Archive.Saved().Select(c => new SaveChunk(new GffTag(c.Tag), c.Id, c.Bytes)));
        if (!slots.Write(path, saved.ToArchive().ToBytes()))
        {
            return false;
        }
        // the game's mode goes beside the save (SavedGameplayMode); the save itself stays the original's format
        SavedGameplayMode.Write(slots.Resolve(path), world.Mode);
        return true;
    }

    /// <inheritdoc />
    public bool Read(string path)
    {
        _loaded = slots.Read(path);
        return _loaded is not null && load(_loaded, slots.Resolve(path));
    }

    /// <inheritdoc />
    // orig: vm_resource_read(PREF, 100) in sub_7D09B finds the chunk in the open archives: CHARSAVE.GFF (the saved characters' file, which sub_7CF7B writes it into)
    // holds it in every recording of the recorded sessions; the saved game itself carries none
    public byte[]? ReadPreferences()
    {
        var characters = Path.Combine(slots.Folder, "CHARSAVE.GFF");
        if (File.Exists(characters))
        {
            try
            {
                if (GffArchive.Parse(File.ReadAllBytes(characters)).ReadChunk(GffTag.Parse("PREF"), 100) is { } record)
                {
                    return record;
                }
            }
            catch (Exception x) when (x is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
            {
                // a roster file that cannot be read has no preferences
            }
        }
        return _loaded?.Others.FirstOrDefault(c => c.Type == GffTag.Parse("FRPR") && c.Id == 100)?.Bytes;
    }

    /// <inheritdoc />
    // orig: the tail of sub_7CF7B: sub_71419 opens CHARSAVE.GFF (DS:10F6), sub_33554 selects it, sub_33BA0 (PREF, 100) deletes the old record, sub_336C4 writes the
    // 11 bytes, sub_71455 closes it
    // DIVERGENCE: the file is the save folder's copy (seeded from the game's, which is never written), as the roster's
    public void WritePreferences(ReadOnlySpan<byte> frame)
    {
        // the file only reads and writes chunks here: no character is instantiated, so it needs no world
        var file = new SavedCharacterFile(world!, Path.Combine(slots.Folder, "CHARSAVE.GFF"), charactersSeed);
        file.Open();
        try
        {
            if (file.Select())
            {
                file.Delete(PreferencesTag.Value, PreferencesId);
                file.Write(PreferencesTag.Value, PreferencesId, frame);
            }
        }
        finally
        {
            file.Close();
        }
    }
}
