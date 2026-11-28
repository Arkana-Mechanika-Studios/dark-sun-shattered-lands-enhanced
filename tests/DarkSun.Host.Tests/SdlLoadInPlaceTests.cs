using DarkSun.Content.Gff;
using DarkSun.Content;
using DarkSun.Core.Objects;
using DarkSun.Presentation;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Host.Sdl;
using Xunit.Abstractions;

namespace DarkSun.Host.Tests;

/// <summary>
/// The SDL game's load: the numbered save becomes the running game in place (<see cref="GameSession.LoadInPlace"/>), the scene of a loaded game is opened as the native
/// load opens it, and a line of sight past the map's grid has a deterministic policy.
/// </summary>
// orig: save_copy_from_disk exe 0x69218 into the running game; region_open_scene sub_277F3 exe 0x1CBF3; the far read of sub_2A153 (docs/LOCKSTEP_HOST.md)
[Collection(SdlCollection.Name)]
public sealed class SdlLoadInPlaceTests(ITestOutputHelper output)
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

    private static string? Save(string name)
    {
        return TestInputs.Save(name);
    }

    private static GameSession Open(string folder, string path)
    {
        GffArchive Archive(string name) => GffArchive.Parse(File.ReadAllBytes(Path.Combine(folder, name)));
        var resource = Archive("RESOURCE.GFF");
        return GameSession.Open(folder, path, new NoText(),
            (region, shared, objects) => new RendererWorldView(new WorldRenderer(region, shared, objects, resource)), _ => { });
    }

    [Fact]
    public void TheNeighbourhoodPastTheGridIsTheFontAfterTheMap()
    {
        var font = new byte[300];
        font[241] = 233;
        var layout = MapNeighbourhood.FontAfterMap(font);
        Assert.Equal(233, layout.Read(129, 99));                        // 99 * 128 + 129 = 12,801 = 12,560 + 241 (arena's third read)
        Assert.Equal(0, layout.Read(0, 98));                            // 12,544: the map block's padding, recorded natively (map_gap)
        Assert.Equal(0x77, layout.Read(11, 98));                        // its last padding byte
        Assert.Equal(0x7D, layout.Read(15, 98));                        // the font block's heap header ends with the map's segment
        Assert.Throws<ScriptUnsupportedException>(() => layout.Read(0, 101));   // past the 300-byte record
        // without a layout an unknown byte still stops the script
        Assert.Throws<ScriptUnsupportedException>(() => new MapNeighbourhood(4, new Dictionary<ushort, byte>()).Read(131, 101));
    }

    [Fact]
    public void ALoadInPlaceEqualsAFreshOpenOfTheSameSaveAndKeepsTheClock()
    {
        var folder = GameDirectory.Locate();
        var (first, second) = (Save("SAVE01.SAV"), Save("desert-d22a474c.SAV"));
        if (folder is null || first is null || second is null || !File.Exists(Path.Combine(folder, "DSUN.EXE")))
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or the test saves are not at hand");
            return;
        }
        var session = Open(folder, first);
        Assert.Equal(1, session.World.SceneMode);
        Assert.NotNull(session.World.MapNeighbourhood);
        var region = session.World.Region;
        var clock = session.World.Engine.Animations.Clock;

        Assert.True(session.LoadInPlace(second));
        var fresh = Open(folder, second);
        output.WriteLine($"region {region} -> {session.World.Region}, fresh {fresh.World.Region}");
        Assert.Equal(fresh.World.Region, session.World.Region);
        Assert.Equal(1, session.World.SceneMode);
        Assert.Equal(clock, session.World.Engine.Animations.Clock);
        Assert.Equal(fresh.World.Registers.SelectedActor, session.World.Registers.SelectedActor);
        Assert.Equal(fresh.World.Objects.Pool(ObjectKind.Combatant)!.Length, session.World.Objects.Pool(ObjectKind.Combatant)!.Length);
        Assert.Equal(fresh.Machine.Variables.GlobalWords.ToArray(), session.Machine.Variables.GlobalWords.ToArray());
        // the bitmap cache index (byte 15) is the picture cache's slot, assigned by the first draw: it is not compared
        byte[] Masked(GameSession g)
        {
            var records = g.World.Actors.Records.ToArray();
            for (var at = 15; at + 1 < records.Length; at += ActorTable.RecordSize)
            {
                records[at] = records[at + 1] = 0;
            }
            return records;
        }
        Assert.Equal(Masked(fresh), Masked(session));
        Assert.Equal(fresh.World.Map!.Bytes.Length, session.World.Map!.Bytes.Length);

        // a path that is not a saved game leaves the running game as it is
        Assert.False(session.LoadInPlace(Path.Combine(Path.GetTempPath(), "dsun-no-such-save.sav")));
        Assert.Equal(fresh.World.Region, session.World.Region);
    }
}
