using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.Graphics;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// A new game over the player's game: the world the program leaves before the title (no party, no scene, region 42), the title's Start (the scene opens, the
/// four preset members are made from the object definitions 32000..32003, the first stands at the start tile) and a region change afterwards.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class FrontTitleHostTests(ITestOutputHelper output)
{
    private sealed class NoText : IScriptText
    {
        public void Print(ReadOnlySpan<byte> text, int mode) { }
        public void PrintValue(int value, int mode) { }
        public void NewLine() { }
        public void Continue() { }
        public int YesNo() => 0;
        public void ShowPicture(int picture) { }
        public void ClearPicture() { }
        public void MenuLine(int line, ReadOnlySpan<byte> text) { }
        public int MenuChoice() => 1;
    }

    private GameSession? Session(out string? why)
    {
        why = null;
        var folder = GameDirectory.Locate();
        if (folder is null || !File.Exists(Path.Combine(folder, "RESOURCE.GFF")) || !File.Exists(Path.Combine(folder, "SEGOBJEX.GFF")))
        {
            why = "the player's game is not at hand";
            return null;
        }
        var resource = GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, "RESOURCE.GFF")));
        return GameSession.NewGame(folder, new NoText(),
            (region, shared, objects) => new RendererWorldView(new WorldRenderer(region, shared, objects, resource)), output.WriteLine);
    }

    [Fact]
    public void TheNewGameHasNoPartyUntilStartAndThenTheFourPresetMembersPlayInRegion42()
    {
        var session = Session(out var why);
        if (session is null)
        {
            output.WriteLine($"NOT REPLAYABLE: {why}");
            return;
        }
        var world = session.World;
        Assert.Equal(42, world.Region);
        Assert.Equal(0, world.SceneMode);
        Assert.True(world.Screens.Dialog);
        Assert.Equal(0, world.Resolver.Visible.Count);
        for (var member = 0; member < 4; member++)
        {
            Assert.Equal(ObjectKind.None, world.Objects.Entry(member).Kind);
        }
        session.StartGame();
        Assert.Equal(1, world.SceneMode);
        var classes = new List<string>();
        for (var member = 0; member < 4; member++)
        {
            Assert.Equal(ObjectKind.Combatant, world.Objects.Entry(member).Kind);
            var (kind, index) = world.Objects.Entry(member);
            var combat = world.Objects.Pool(ObjectKind.Combatant)!;
            var character = world.Objects.Pool(ObjectKind.Character)!;
            var (px, py) = world.Actors.CachedPosition(member);
            classes.Add($"member {member}: classes {character[index * 71 + 33]}/{character[index * 71 + 34]}/{character[index * 71 + 35]} levels "
                + $"{(sbyte)character[index * 71 + 36]}, owned {world.Contents.Gather(member).Count}, hp {BitConverter.ToInt16(combat, index * 58)}, tile ({px >> 4}, {py >> 4})");
            Assert.True(BitConverter.ToInt16(combat, index * 58) > 0, "the preset member has hit points");
        }
        foreach (var line in classes)
        {
            output.WriteLine(line);
        }
        // the selected member stands on the start tile (the free spot nearest (30, 9))
        var (x, y) = world.Actors.CachedPosition(0);
        Assert.InRange(x >> 4, 28, 32);
        Assert.InRange(y >> 4, 7, 12);
        // the party can travel: Whitesands' region, then back
        Assert.True(session.Enter(10, 120, 66));
        Assert.Equal(10, world.Region);
    }
}
