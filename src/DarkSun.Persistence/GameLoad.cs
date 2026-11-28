using DarkSun.Content.Gff;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;

namespace DarkSun.Persistence;

/// <summary>A saved game made the running one: its world, the script variables, and the working save with its region banks.</summary>
/// <param name="World">the world, restored and rebuilt as the original's load leaves it</param>
/// <param name="Variables">the script engine's variables (blocks 29..36 of bank 0)</param>
/// <param name="Banks">the region banks over the loaded save: the working save a later save and region transition use</param>
public sealed record LoadedGame(GameWorld World, ScriptVariables Variables, RegionBanks Banks);

/// <summary>Makes a saved game the running game.</summary>
// orig: save_copy_from_disk exe 0x69218 (the file becomes the working archive) with save_restore_bank exe 0x68DDE (bank 0): SavedWorld.Restore; tests: FrontSaveTests
public static class GameLoad
{
    /// <summary>The game of a saved file: the world restored from bank 0, the variables read, the file the working save.</summary>
    /// <param name="save">the file read as a save</param>
    /// <param name="gplData">GPLDATA.GFF</param>
    /// <param name="regions">the region archive of a region number, or null when the game has none</param>
    /// <param name="resources">the game's resources, for the actor rebuild</param>
    /// <param name="registers">the registers the script machine will use as its name slots, or a new set</param>
    /// <param name="services">the host's world services, or a log</param>
    public static LoadedGame Restore(SaveGame save, GffArchive gplData, Func<int, GffArchive?> regions, IResourceSource resources,
        WorldRegisters? registers = null, IScriptWorld? services = null)
    {
        ArgumentNullException.ThrowIfNull(save);
        ArgumentNullException.ThrowIfNull(gplData);
        ArgumentNullException.ThrowIfNull(regions);
        ArgumentNullException.ThrowIfNull(resources);
        var bank = save.Banks.TryGetValue(0, out var zero) ? zero : throw new InvalidDataException("The saved game has no bank 0.");
        var region = SavedWorld.RegionNumber(bank);
        var world = SavedWorld.Restore(bank, gplData, regions(region), registers ?? new WorldRegisters(), services ?? new LoggedScriptWorld(_ => { }), resources);
        var variables = SavedScriptVariables.Read(bank);
        return new LoadedGame(world, variables, new RegionBanks(save, gplData, regions, resources, variables));
    }
}
