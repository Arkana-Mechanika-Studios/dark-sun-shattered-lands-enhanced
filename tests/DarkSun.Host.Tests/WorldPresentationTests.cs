using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DarkSun.Content;
using DarkSun.Host.Headless.Playthrough;
using DarkSun.Host.Sdl;
using DarkSun.Presentation;
using Xunit;
using Xunit.Abstractions;
using static DarkSun.Host.Sdl.SdlNative;

namespace DarkSun.Host.Tests;

/// <summary>
/// The SDL game's presentation of powers (WorldPresentation: effect objects, the burst, flights and traps drawn on the session page) against the headless playthrough host's:
/// The recording track's arena recording (oracle/contracts/party_arena, casts in events fight-001, -002 and -032) is replayed twice on the C# host, once with the playthrough's presentation and
/// once with the SDL presentation (in a hidden GUI session) taking over after the first event. The effect objects made, the ticks the waits deliver and the world state after every
/// event must be equal, and the burst must really have drawn frames on the page.
/// </summary>
[Collection(SdlCollection.Name)]
public sealed class WorldPresentationTests(ITestOutputHelper output)
{
    private static readonly Regex CreateLine = new(@"^create object (-?\d+) at \((-?\d+),(-?\d+),(-?\d+)\)$");

    [Fact]
    public void TheSdlPresentationMakesTheEffectObjectsOfThePlaythroughHostAndDrawsTheBurst()
    {
        var (c, reason) = PlaythroughCase.Load("party-first-bout.json", "party_arena");
        if (c is null)
        {
            // as the other save-dependent tests: the main checkout has no test saves folder (WIRING_PLAN.md, open after wave E)
            output.WriteLine("NOT REPLAYABLE: " + reason);
            return;
        }
        Assert.True(SDL_Init(InitVideo), "SDL video could not start");
        try
        {
            var folder = GameDirectory.Locate()!;
            PlayCommand.SetFolder(folder);

            // the baseline: the playthrough host's own presentation
            var baseline = PlaythroughLockstep.Execute(c.Request(), "", c.Open());
            var expected = Created(baseline);
            Assert.NotEmpty(expected.SelectMany(e => e.Value));

            // the SDL presentation takes over after the first event
            using var gui = new GuiSession(folder, visible: false);
            WorldPresentation? presentation = null;
            var pages = new List<string>();
            var burstPages = new List<string>();
            var bursts = 0;
            var createdAt = new Dictionary<string, int>();
            string? shot = "cast";
            var shots = new Dictionary<string, int>();
            var session = c.Open();
            var swapped = PlaythroughLockstep.Execute(c.Request(), "", session, (id, s) =>
            {
                if (presentation is null)
                {
                    var game = s.Game;
                    var world = game.World;
                    var view = PlayCommand.MakeView(game.RegionArchive(world.Region)!, game.Shared, game.Objects);
                    var host = new WorldPresentationHost(
                        page =>
                        {
                            Array.Clear(page.Pixels);
                            Array.Clear(page.Covered);
                            view.Draw(page, world, world.Engine.View.X, world.Engine.View.Y);
                        },
                        () =>
                        {
                            gui.UsePalette(view.Palette);
                            gui.Present();
                            var hash = Convert.ToHexString(SHA256.HashData(gui.Stack.Screen.Pixels));
                            pages.Add(hash);
                            if (Environment.GetEnvironmentVariable("DSUN_CASTFX_DUMP") is { Length: > 0 } shotDir && shot is not null && shots.GetValueOrDefault(shot) < 2 && (presentation!.Frames == bursts || shot == "flight"))
                            {
                                // a cast's wait frames (the effect object played), the thrown object's flight frames
                                Directory.CreateDirectory(shotDir);
                                PngWriter.WriteArgb(Path.Combine(shotDir, $"{shot}{shots.GetValueOrDefault(shot)}.png"), 320, 200, gui.Capture());
                                shots[shot] = shots.GetValueOrDefault(shot) + 1;
                            }
                            if (presentation!.Frames > bursts)
                            {
                                // DSUN_CASTFX_DUMP=<folder under build/runtime>: keeps the first frames of the burst as PNG for a look (a diagnostic, never committed)
                                if (Environment.GetEnvironmentVariable("DSUN_CASTFX_DUMP") is { Length: > 0 } dump && bursts < 3)
                                {
                                    Directory.CreateDirectory(dump);
                                    PngWriter.WriteArgb(Path.Combine(dump, $"burst{bursts}.png"), 320, 200, gui.Capture());
                                }
                                bursts = presentation.Frames;
                                burstPages.Add(hash);
                            }
                        },
                        ticks =>
                        {
                            for (var tick = 0; tick < ticks; tick++)
                            {
                                game.Update.Tick();
                            }
                        },
                        (actor, frame) => view.Sprite(world.Actors, actor, frame));
                    presentation = new WorldPresentation(world, game.Update, gui.Stack, host);
                    presentation.Connect();
                }
                createdAt[id] = presentation.Created.Count;
            });

            shot = null;
            Assert.NotNull(presentation);
            var made = presentation!.Created.Select(o => $"{o.Image} at ({o.X},{o.Y},{o.Z})").ToList();
            // the events after the first: the objects the playthrough host made equal the SDL presentation's, in order
            var later = expected.Skip(1).SelectMany(e => e.Value).ToList();
            Assert.Equal(later.Select(o => $"{o.Image} at ({o.X},{o.Y},{o.Z})"), made);
            Assert.All(presentation.Created, o => Assert.NotEqual(-1, o.Handle));

            // the world after every event: the state and the ticks
            var events = baseline["events"]!.AsArray();
            var other = swapped["events"]!.AsArray();
            Assert.Equal(events.Count, other.Count);
            for (var i = 0; i < events.Count; i++)
            {
                Assert.Equal((string?)events[i]!["status"], (string?)other[i]!["status"]);
                Assert.Equal(events[i]!["state"]?.ToJsonString(), other[i]!["state"]?.ToJsonString());
                Assert.Equal(events[i]!["timing"]?.ToJsonString(), other[i]!["timing"]?.ToJsonString());
            }

            // the pixels: frames were shown, the burst's differ from each other (the particles thin out frame by frame)
            Assert.NotEmpty(pages);
            output.WriteLine($"{presentation.Created.Count} effect objects, {pages.Count} pages shown, {presentation.Frames} burst frames, {burstPages.Distinct().Count()} distinct");
            Assert.True(presentation.Frames >= 7, "a burst shows its frames");
            Assert.True(burstPages.Distinct().Count() >= 3, "the burst frames differ");

            // an object thrown across the screen: the flight draws its frames through the two pages, then the object is played out and removed
            var after = session.Game.World;
            var (vx, vy) = (after.Engine.View.X, after.Engine.View.Y);
            var shown = pages.Count;
            var handle = presentation.CreateObject(8201, vx + 60, vy + 60, 0);
            Assert.NotEqual(-1, handle);
            shot = "flight";
            presentation.StartImpact(handle, vx + 220, vy + 120);
            shot = null;
            var flight = pages.Skip(shown).ToList();
            output.WriteLine($"flight: {flight.Count} pages, {flight.Distinct().Count()} distinct");
            Assert.True(flight.Distinct().Count() >= 3, "the flight draws the object at its places");
            presentation.PlayObject(handle);

            // a trap's animation wait ticks the clock and shows the scene
            var trap = presentation.CreateObject(8201, vx + 100, vy + 100, 0);
            var clock = after.Engine.Animations.Clock;
            shown = pages.Count;
            after.Traps.Host.WaitAnimation(trap, 1);
            Assert.True(pages.Count > shown, "the trap wait shows the scene");
            Assert.True(after.Engine.Animations.Clock > clock, "the trap wait lets ticks pass");
        }
        finally
        {
            SDL_Quit();
        }
    }

    // the objects each event made, by event id, from the host's service lines
    private static Dictionary<string, List<(int Image, int X, int Y, int Z)>> Created(JsonObject response)
    {
        var result = new Dictionary<string, List<(int, int, int, int)>>();
        foreach (var e in response["events"]!.AsArray())
        {
            var list = new List<(int, int, int, int)>();
            foreach (var line in e!["services"]!.AsArray().Select(s => (string)s!))
            {
                if (CreateLine.Match(line) is { Success: true } m)
                {
                    list.Add((int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), int.Parse(m.Groups[3].Value), int.Parse(m.Groups[4].Value)));
                }
            }
            result[(string)e["id"]!] = list;
        }
        return result;
    }
}
