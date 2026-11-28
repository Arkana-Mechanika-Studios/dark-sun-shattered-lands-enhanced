using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Content.Scripting;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Combat;
using DarkSun.Core.World.Powers;
using DarkSun.Persistence;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The summon of a power whose descriptor has flag bit 0 and no effect visual (sub_83617 exe 0x7B227, overlay 183) over the lockstep party save
/// (needs the player's game and the maintainers' saved game SAVE01.SAV (not published); otherwise NOT REPLAYABLE): the creature appears as handle 4 on the party's side and
/// follows the selected actor; a second summon while handle 4 is taken only shows the notice.
/// </summary>
public sealed class SummonPowerTests(ITestOutputHelper output)
{
    private const int Summoned = 4;
    private const int FixedImageDescriptor = 42;

    private sealed class Messages : ICombatHost
    {
        public List<string> Shown { get; } = [];

        public void Message(string text) => Shown.Add(text);

        public void Pump()
        {
        }

        public void Redraw()
        {
        }

        public void CenterOn(int actor)
        {
        }

        public int Menu(string title, IReadOnlyList<string> options) => 0;

        public void Sound(int id)
        {
        }

        public void Music(int id)
        {
        }
    }

    private static GameWorld? Load()
    {
        var game = GameDirectory.Locate();
        var save = CombatWorld.SavePath();
        if (game is null || save is null || !File.Exists(Path.Combine(game, "RGN02.GFF")))
        {
            return null;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(save))).Banks[0];
        var gpl = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF")));
        var region = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RGN02.GFF")));
        var segobj = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")));
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "RESOURCE.GFF")));
        var world = SavedWorld.Restore(bank, gpl, region, new WorldRegisters(), new LoggedScriptWorld(_ => { }), new GameResources(segobj, resource));
        world.BitmapSizes = new BitmapSizes(resource, segobj, gpl, region);
        world.LoadExecutableTables(File.ReadAllBytes(Path.Combine(game, "DSUN.EXE")));
        return world;
    }

    [Fact]
    public void ASummonCreatesAnAllyThatFollowsTheSelectedActor()
    {
        if (Load() is not { } world)
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var descriptor = new PowerDescriptor(world.PowerTable!.Record(FixedImageDescriptor));
        Assert.Equal(-1, descriptor.EffectVisual);
        Assert.NotEqual(0, descriptor.Flags & 1);
        Assert.Equal(ObjectKind.None, world.Objects.Entry(Summoned).Kind);
        var messages = new Messages();
        world.CombatHost = messages;
        var caster = world.Registers.SelectedActor;
        var (x, y) = world.Actors.CachedPosition(caster);

        world.Powers.DirectCast(caster, caster, FixedImageDescriptor, 1, x, y, x, y, null, 1);

        Assert.NotEqual(ObjectKind.None, world.Objects.Entry(Summoned).Kind);
        Assert.Equal(0x11E, world.Actors.Template(Summoned));
        Assert.Equal(CombatRecords.PartyAllegiance, world.CombatRecords.Combatant(Summoned)[CombatRecords.Allegiance]);
        Assert.Equal(CombatRecords.PartyAllegiance, world.CombatRecords.Character(Summoned)[CombatRecords.CharacterAllegiance]);
        Assert.Equal(0x0E, world.CombatRecords.Character(Summoned)[CombatRecords.Race]);
        Assert.Equal(OrderKind.Follow, world.Orders.Kind(Summoned));
        Assert.Empty(messages.Shown);

        world.Powers.DirectCast(caster, caster, FixedImageDescriptor, 1, x, y, x, y, null, 1);
        Assert.Single(messages.Shown);
    }
}
