using DarkSun.Content;
using DarkSun.Core.Characters;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Inventory;
using DarkSun.Core.World.PartyScreens;

namespace DarkSun.Core.Tests;

/// <summary>
/// The enums named after a word table of the original are checked against that table in the installed DSUN.EXE: <see cref="CombatStatus"/> against the status
/// words (DS:11DC) and <see cref="Race"/> against the race names (DS:0EB2), compared by their letters only. Without the game they report nothing to check.
/// </summary>
// The race enum once called race 6 the mul and invented two thri-kreen (7, 8); the rules and this table show 6 halfling, 7 mul, 8 thri-kreen (2026-11-21)
public sealed class GameNameTableTests
{
    private const int StatusWords = 0x11DC;
    private const int RaceNames = 0x0EB2;

    private static PartsData? Data()
    {
        var folder = GameDirectory.Locate();
        var exe = folder is null ? null : Path.Combine(folder, "DSUN.EXE");
        return exe is not null && File.Exists(exe) ? PartsData.FromExecutable(File.ReadAllBytes(exe)) : null;
    }

    // the letters of a word, upper case ("Out Cold" and OutCold, "HALF-GIANT" and HalfGiant compare equal)
    private static string Letters(string text) => new string([.. text.Where(char.IsLetter)]).ToUpperInvariant();

    private static byte[]? Executable()
    {
        var folder = GameDirectory.Locate();
        var exe = folder is null ? null : Path.Combine(folder, "DSUN.EXE");
        return exe is not null && File.Exists(exe) ? File.ReadAllBytes(exe) : null;
    }

    [Fact]
    public void TheEffectKindTableLoadsTheGamesNamesAndIcons()
    {
        if (Executable() is not { } exe)
        {
            return;
        }
        var kinds = EffectKindTable.FromExecutable(exe);

        Assert.Equal(EffectListOperations.MaxKinds, kinds.Length);
        var named = kinds.Where(kind => !string.IsNullOrEmpty(kind.Name)).ToArray();
        Assert.InRange(named.Length, 60, kinds.Length);
        Assert.All(named, kind => Assert.True(kind.Name!.Length <= 20 && kind.Name.All(c => c >= ' ' && c < 0x7F), kind.Name));
        // most kinds list an icon (a chunk id); a few, like the empty-named ones, have none
        Assert.InRange(kinds.Count(kind => kind.Icon != 0), 60, kinds.Length);
        // the last record is empty
        Assert.Equal(new EffectKindEntry(null, 0), kinds[^1]);
    }

    [Fact]
    public void TheWorldLoadsTheEffectKindTableWithTheOtherExecutableTables()
    {
        if (Executable() is not { } exe)
        {
            return;
        }
        var layout = new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(), new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]);
        var store = new ObjectStore(layout, new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]);
        var world = new GameWorld(store, new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(8), new LoggedScriptWorld(_ => { }));

        world.LoadExecutableTables(exe);

        Assert.Equal(EffectKindTable.FromExecutable(exe), world.EffectScreen.Kinds);
    }

    [Fact]
    public void EveryEffectKindIsNamedAfterTheGamesNameForThatKind()
    {
        if (Executable() is not { } exe)
        {
            return;
        }
        var kinds = EffectKindTable.FromExecutable(exe);
        foreach (var kind in Enum.GetValues<EffectKind>())
        {
            var name = kinds[(int)kind - 1].Name;
            Assert.False(string.IsNullOrEmpty(name), $"the game does not name kind {(int)kind}");
            Assert.Equal(Letters(name), Letters(kind.ToString()));
        }
    }

    [Fact]
    public void TheKindsTheGameLeavesUnnamedAreTheOnesTheEffectKindEnumDoesNotUse()
    {
        if (Executable() is not { } exe)
        {
            return;
        }
        var kinds = EffectKindTable.FromExecutable(exe);
        // the empty names are kinds 6, 27 and 54 (listed in the comment of EffectKind) and the table's last record
        var unnamed = Enumerable.Range(1, kinds.Length).Where(kind => string.IsNullOrEmpty(kinds[kind - 1].Name)).ToArray();
        Assert.Equal([6, 27, 54, EffectListOperations.MaxKinds], unnamed);
        Assert.DoesNotContain(Enum.GetValues<EffectKind>(), kind => unnamed.Contains((int)kind));
    }

    [Fact]
    public void EveryCombatStatusIsNamedAfterTheGamesStatusWord()
    {
        if (Data() is not { } data)
        {
            return;
        }
        foreach (var status in Enum.GetValues<CombatStatus>())
        {
            Assert.Equal(Letters(data.Text(data.Word(StatusWords + (int)status * 4))), Letters(status.ToString()));
        }
    }

    [Fact]
    public void EveryPlayableRaceIsNamedAfterTheGamesRaceName()
    {
        if (Data() is not { } data)
        {
            return;
        }
        foreach (var race in Enum.GetValues<Race>().Where(race => race != Race.None))
        {
            Assert.Equal(Letters(data.Text(data.Word(RaceNames + ((int)race - 1) * 4))), Letters(race.ToString()));
        }
    }
}
