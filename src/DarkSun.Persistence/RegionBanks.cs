using DarkSun.Content.Gff;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Regions;

namespace DarkSun.Persistence;

/// <summary>
/// The region banks over a working save (the C# stand-in for the original's private working archive DARKRUN.GFF): bank N holds region N's
/// first 16 blocks, written when the party leaves the region and read when it comes back. Bank 0 is the whole game's (blocks 1..60) and is written with the same <see cref="Serialize(GameWorld, int)"/>.
/// </summary>
/// <remarks>
/// Construct it with the save the session runs on and the game's data:
/// <c>new RegionBanks(SaveGame.Read(GffArchive.Parse(bytes)), gplData, region =&gt; GffArchive.Parse(File.ReadAllBytes(RGNxx.GFF)), resources)</c>
/// and give it to <c>world.Regions.Banks</c>. <see cref="Working"/> is the save with the banks written so far; a host that saves the game
/// takes it from there. The world's own tables are read and written in place; it must have its actor creation attached
/// (<see cref="ActorCreationServices"/>), whose builder rebuilds the actors of a restored bank.
/// </remarks>
// orig: save_serialize_bank sub_721D4 exe 0x68C64 (bank, caption) and save_restore_bank sub_7234E exe 0x68DDE (bank), the maintainers' notes (not published);
// tests: RegionBanksTests
// DIVERGENCE: the archive is a SaveGame in memory; nothing is written to DARKRUN.GFF until the host asks for the file (SaveGame.ToArchive)
public sealed class RegionBanks : IRegionBanks
{
    private readonly GffArchive _gplData;
    private readonly Func<int, GffArchive?> _regions;
    private readonly IResourceSource _resources;
    private readonly ScriptVariables? _variables;

    /// <param name="working">the save the session starts on: its banks are what a restore finds, its other chunks are kept</param>
    /// <param name="gplData">GPLDATA.GFF: the reference ids (GPLI/1), the object layout and the name and item tables</param>
    /// <param name="regions">the region archive (RGNxx.GFF) of a region number, or null when the game has none: the bank's map flags are then put over the live map</param>
    /// <param name="resources">the game's resources, for the actor rebuild of a restore</param>
    /// <param name="variables">the script variables a bank 0 write takes blocks 29..36 from, or null to keep the working save's</param>
    public RegionBanks(SaveGame working, GffArchive gplData, Func<int, GffArchive?> regions, IResourceSource resources, ScriptVariables? variables = null)
    {
        Working = working ?? throw new ArgumentNullException(nameof(working));
        _gplData = gplData ?? throw new ArgumentNullException(nameof(gplData));
        _regions = regions ?? throw new ArgumentNullException(nameof(regions));
        _resources = resources ?? throw new ArgumentNullException(nameof(resources));
        _variables = variables;
    }

    /// <summary>
    /// The engine blocks 19..22 of bank 0 (the party's spell memory and the like), by block number, from a host that models them; null, or a null result,
    /// keeps the bytes the working save holds (a save that is loaded and saved again gives them back).
    /// </summary>
    public Func<int, byte[]?>? EngineBlocks { get; set; }

    /// <summary>The working save with every bank written so far.</summary>
    public SaveGame Working { get; private set; }

    /// <summary>Whether the working save holds a complete region bank (blocks 1..16).</summary>
    public bool Has(int bank) => Working.Banks.TryGetValue(bank, out var saved) && Enumerable.Range(1, SavedBanks.RegionBankBlocks).All(saved.Blocks.ContainsKey);

    /// <summary>Writes the world's region state into a bank.</summary>
    // orig: save_serialize_bank sub_721D4 exe 0x68C64 (bank, caption null)
    public bool Serialize(GameWorld world, int bank) => Serialize(world, bank, null);

    /// <summary>Writes a bank and, with a caption, replaces the save's caption (STXT/1, 45 bytes).</summary>
    // orig: save_serialize_bank sub_721D4 exe 0x68C64
    public bool Serialize(GameWorld world, int bank, byte[]? caption)
    {
        ArgumentNullException.ThrowIfNull(world);
        Working.Banks.TryGetValue(bank, out var previous);
        var written = SavedBanks.Serialize(world, _gplData, bank, previous, _variables, EngineBlocks);
        // a region bank keeps the blocks it already held beyond the sixteen (none are written)
        var saved = Working.WithBank(written);
        Working = caption is null ? saved : saved.WithCaption(caption);
        return true;
    }

    /// <summary>
    /// A numbered save becomes the running game, in place: the working archive is the save, and bank 0 is read over the live world's memory (the catalog and record pools, the
    /// actors, orders, paths, visible records, triggers, effects, statuses, time queues, spell memory, registers, the script variables, the map flags and the region), then the
    /// actors are built again and the numbered-save wrapper's pass runs. What the save does not hold (the combat tables, the input and screen state, the script machine's last run,
    /// the caches) stays as the running game has it.
    /// </summary>
    // orig: save_copy_from_disk exe 0x69218 (the file over the working archive) and save_restore_bank sub_7234E exe 0x68DDE (bank 0, blocks 1..60) restoring into the running
    // game's memory; the scene around it (sub_27B2A, sub_27F55) is the host's
    public bool RestoreGame(GameWorld world, SaveGame save)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(save);
        if (!save.Banks.TryGetValue(0, out var bank))
        {
            return false;
        }
        Working = save;
        var read = SavedWorld.Read(bank, _gplData, _regions(SavedWorld.RegionNumber(bank)), new WorldRegisters(), new LoggedScriptWorld(_ => { }));
        LoadTables(world, read);
        world.Triggers.Load(read.Triggers);
        if (world.Effects is { } effects && read.Effects is { } readEffects)
        {
            effects.Table.Load(readEffects.Table);
        }
        world.Statuses = read.Statuses;
        SavedWorld.ReadTime(bank, world);
        SavedWorld.ReadSpellMemory(bank, world);
        SavedWorld.ReadRegisters(bank, world.Registers);
        _variables?.CopyFrom(SavedScriptVariables.Read(bank));
        world.Region = read.Region;
        world.Map = read.Map;
        world.Regions.Archive.Clear();
        foreach (var chunk in save.Others)
        {
            world.Regions.Archive.Restore(chunk.Type.Value, chunk.Id, chunk.Bytes);
        }
        LoadRebuild.RestoreBank(world, Builder(world));
        LoadRebuild.Invalidate(world);
        return true;
    }

    /// <summary>
    /// Reads a region bank back into the world, in place: the actors, orders, catalog, paths, record pools, visible records, map flags and the
    /// catalog's lists, then the actors are built again as after a load. False (and nothing changed) when the save has no such bank.
    /// </summary>
    // orig: save_restore_bank sub_7234E exe 0x68DDE (bank), for the banks other than 0: blocks 1..16, the visibility unpack over the region's
    // GMAP, the visible count, the actor rebuild and the item second words (SavedWorld.Read and LoadRebuild.RestoreBank, the same code a numbered
    // save runs); bank 0 (a numbered save) is SavedWorld.Restore
    // DIVERGENCE: the region file is read through the constructor's function, not named from DS:117C
    public bool Restore(GameWorld world, int bank)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (bank == 0)
        {
            return false;
        }
        if (!Has(bank))
        {
            // orig: the first block's read fails and the loop stops; the tail runs all the same
            LoadRebuild.RestoreTail(world);
            return false;
        }
        var saved = Working.Banks[bank];
        // the bank's tables as SavedWorld reads them (references decoded; the global blocks of a region bank are absent), then put over the live ones
        var read = SavedWorld.Read(saved, _gplData, _regions(bank), new WorldRegisters(), new LoggedScriptWorld(_ => { }));
        LoadTables(world, read);
        world.Map = read.Map ?? (world.Map is null ? null : SavedWorld.LiveMap(world.Map, saved));
        LoadRebuild.RestoreBank(world, Builder(world));
        return true;
    }

    /// <summary>Puts a read bank's tables over the live ones: the catalog and record pools, the free item record, the actors, orders, paths and
    /// visible records, and the catalog's lists (the blocks both a numbered save and a region bank hold).</summary>
    // orig: the block reads of save_restore_bank sub_7234E exe 0x68DDE common to bank 0 and the region banks, in its order
    private static void LoadTables(GameWorld world, GameWorld read)
    {
        world.Objects.Load(read.Objects.Catalog, new Dictionary<ObjectKind, byte[]>
        {
            [ObjectKind.Item] = read.Objects.Pool(ObjectKind.Item)!,
            [ObjectKind.Combatant] = read.Objects.Pool(ObjectKind.Combatant)!,
            [ObjectKind.Character] = read.Objects.Pool(ObjectKind.Character)!,
        });
        world.Objects.FreeItemRecord = read.Objects.FreeItemRecord;
        world.Actors.Load(read.Actors.Records);
        world.Orders.Load(read.Orders.Records, read.Orders.Head);
        world.Paths.Load(read.Paths.Records);
        world.Resolver.Visible.Load(read.Resolver.Visible.Records);
        var (from, to) = (read.Resolver.FreeLists, world.Resolver.FreeLists);
        to.Restore(from.Head(CatalogList.OrderSlots), from.Head(CatalogList.Reserved), from.Head(CatalogList.Actors),
            from.Count(CatalogList.Reserved), from.Count(CatalogList.Actors));
    }

    /// <summary>The world's actor builder, attached first when the world has none yet (the rebuild after a restore needs it).</summary>
    private ActorBuilder Builder(GameWorld world)
    {
        var builder = world.Creation?.Builder;
        if (builder is null)
        {
            ActorCreationServices.Attach(world, _resources, ObjectReclaimer.For(world), null, out builder);
        }
        return builder;
    }
}
