using System.Text.Json;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Replay.Tests;

/// <summary>
/// Replays the 38 original cases of <c>oracle/contracts/world_dependencies/boundaries.json</c> (13 functions, the maintainers' notes (not published)) against the ports. Every case is
/// accounted for: replayed (the party marker write 0x19A13 and reset 0x19A38, the scene mode 0x1D584, the catalog identity copy 0x2156C, the money add 0x21D96, the two scroll
/// strip adjustments 0x272B9 and 0x27303, the scroll step 0x2734D) or reported NOT REPLAYABLE with the reason (the function is host-replaced in replaced.csv, or is a constant the C#
/// folds away). Where the C# has no function of its own the case is replayed through the member that carries the same code (named in each test). The packet is bound to the
/// player's executable by hash when it is at hand.
/// </summary>
public sealed class WorldDependenciesReplayTests(ITestOutputHelper output)
{
    private static GameWorld World() => new(new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(),
        new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]), new byte[(ObjectStore.ReferenceHandle + 4) * 3], [null, null, null, null, null]),
        new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), new WorldRegisters(), new TriggerTable(0), new LoggedScriptWorld(_ => { }));

    private static OriginalCasePacket Packet(ITestOutputHelper output) => OriginalCasePacket.Load(output, "world_dependencies", "boundaries.json");

    private static JsonElement Inputs(JsonElement c) => c.GetProperty("inputs");

    private static long Value(JsonElement e, string name) => e.GetProperty(name).GetInt64();

    private static long[] Markers(JsonElement c, string state) => OriginalCasePacket.Numbers(c.GetProperty(state).GetProperty("markers"));

    private static ActorPlacer PlacerWith(long[] markers)
    {
        var placer = World().Placer;
        for (var slot = 0; slot < 4; slot++)
        {
            placer.PartyTiles[slot] = ((short)markers[2 * slot], (short)markers[2 * slot + 1]);
        }
        return placer;
    }

    private static long[] Words(ActorPlacer placer) => [.. placer.PartyTiles.SelectMany(t => new long[] { t.X, t.Y })];

    [Fact]
    public void ThePartyMarkersReplay()
    {
        var packet = Packet(output);
        foreach (var c in packet.CasesAt(0x19A13))
        {
            var placer = PlacerWith(Markers(c, "before"));
            // the actor is an unsigned word (65535 is refused), the coordinates are signed words stored unclamped
            placer.RecordPartyTile((int)Value(Inputs(c), "actor"), (short)Value(Inputs(c), "x"), (short)Value(Inputs(c), "y"));
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("markers", Markers(c, "after"), Words(placer)));
        }
        foreach (var c in packet.CasesAt(0x19A38))
        {
            var placer = PlacerWith(Markers(c, "before"));
            placer.ResetPartyTile((int)Value(Inputs(c), "actor"));
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("markers", Markers(c, "after"), Words(placer)));
        }
        packet.Finish();
    }

    [Fact]
    public void TheSceneModeAndMoneyAndIdentityCopyReplay()
    {
        var packet = Packet(output);
        foreach (var c in packet.CasesAt(0x1D584))
        {
            // the function returns the word DS:0BC9; GameWorld.SceneMode is that cell, and the raw AX of -1 is 65535
            var world = World();
            world.SceneMode = (short)Value(c.GetProperty("before"), "scene_mode");
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("return", Value(c, "return_value"), (ushort)world.SceneMode),
                OriginalCasePacket.Check("scene_mode", Value(c.GetProperty("after"), "scene_mode"), world.SceneMode));
        }
        foreach (var c in packet.CasesAt(0x21D96))
        {
            var registers = new WorldRegisters { Money = (int)Value(c.GetProperty("before"), "value") };
            registers.AddMoney((int)Value(Inputs(c), "delta"));
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("value", Value(c.GetProperty("after"), "value"), registers.Money));
        }
        foreach (var c in packet.CasesAt(0x2156C))
        {
            // the catalog cell (kind byte, unaligned index word) of one handle among cells holding the guard byte; the source graph node supplies its kind (+2) and index (+4)
            const int handle = 5;
            var catalog = new byte[(ObjectStore.ReferenceHandle + 4) * 3];
            Array.Fill(catalog, (byte)OriginalCasePacket.Numbers(c.GetProperty("before").GetProperty("guard"))[0]);
            var store = new ObjectStore(new ObjectLayout(Enumerable.Repeat((short)-1, ObjectLayout.Kinds * ObjectLayout.FieldCount).ToArray(), new byte[ObjectLayout.FieldCount], [1, 58, 1, 71, 1]),
                catalog, [null, null, null, null, null]);
            var before = c.GetProperty("before");
            catalog[handle * 3] = (byte)Value(before, "destination_byte");
            catalog[handle * 3 + 1] = (byte)(Value(before, "destination_word") & 0xFF);
            catalog[handle * 3 + 2] = (byte)(Value(before, "destination_word") >> 8 & 0xFF);
            store.SetEntry(handle, (ObjectKind)(byte)Value(Inputs(c), "source_byte"), (short)Value(Inputs(c), "source_word"));
            var after = c.GetProperty("after");
            var guard = OriginalCasePacket.Numbers(after.GetProperty("guard"));
            packet.Compared(OriginalCasePacket.Id(c),
                OriginalCasePacket.Check("destination_byte", Value(after, "destination_byte"), catalog[handle * 3]),
                OriginalCasePacket.Check("destination_word", Value(after, "destination_word"), (short)(catalog[handle * 3 + 1] | catalog[handle * 3 + 2] << 8)),
                OriginalCasePacket.Check("guard", guard, [catalog[handle * 3 - 1], catalog[handle * 3 + 3]]));
        }
        packet.Finish();
    }

    [Fact]
    public void TheScrollStripsAndStepReplay()
    {
        var packet = Packet(output);
        // 0x27303 is ScrollStrip.Adjust; 0x272B9 (sub_31EB9, host-replaced in replaced.csv) has the same body with the other bias word and is replayed through Adjust. Axis labels (axis-erratum.json): 0x272B9 / DS:9B5C is x, 0x27303 / DS:9B5A is y; the packet ids clip-y-* (0x272B9) and clip-x-* (0x27303) keep the labels they were recorded with
        foreach (var offset in new[] { 0x27303, 0x272B9 })
        {
            foreach (var c in packet.CasesAt(offset))
            {
                var input = Inputs(c);
                var (coordinate, spill) = ((short)Value(input, "coordinate"), (short)Value(input, "spill"));
                ScrollStrip.Adjust(Value(input, "enabled") != 0, (short)Value(input, "bias"), (sbyte)Value(input, "direction"), ref coordinate, ref spill);
                var after = c.GetProperty("after");
                packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("coordinate", Value(after, "coordinate"), coordinate), OriginalCasePacket.Check("spill", Value(after, "spill"), spill));
            }
        }
        foreach (var c in packet.CasesAt(0x2734D))
        {
            // sub_31F4D sets DS:2F46 to 8; the C# inlines it in Viewport.SetCamera (and CenterOn), which with no redraw does nothing else to that cell
            var view = new Viewport(new ActorTable(new byte[ActorTable.Capacity * ActorTable.RecordSize]), null!) { ScrollStep = (short)Value(Inputs(c), "initial") };
            view.SetCamera(0, 0, 0);
            packet.Compared(OriginalCasePacket.Id(c), OriginalCasePacket.Check("value", Value(c.GetProperty("after"), "value"), view.ScrollStep));
        }
        packet.Finish();
    }

    [Fact]
    public void TheHostReplacedFunctionsAreReportedNotReplayable()
    {
        var packet = Packet(output);
        var reasons = new Dictionary<int, string>
        {
            [0x1D92A] = "sub_2852A paired_flags_set is host-replaced (replaced.csv: SDL host Present, page-flip plumbing); there is no C# cell for DS:38D2 / DS:3CD4",
            [0x1D93B] = "sub_2853B paired_flags_clear_increment is host-replaced (replaced.csv: SDL host Present, display hold bookkeeping); there is no C# cell for DS:38D2 / DS:3CD4 / DS:0BB8",
            [0x240C9] = "sub_2ECC9 rectangle_bounds_reset is host-replaced (replaced.csv: WorldRenderer redraws the whole view); there is no C# dirty rectangle",
            [0x24741] = "sub_2F341 render_cache_keys_invalidate is host-replaced (replaced.csv: GameArt.Wall's per-region cache starts empty); there are no C# cache-key words",
            [0x26BC7] = "sub_317C7 constant_true returns 1; the C# folds the gate away (WorldUpdate.Frame has no such call), so there is no function to call",
        };
        foreach (var (offset, reason) in reasons)
        {
            foreach (var c in packet.CasesAt(offset))
            {
                packet.NotReplayable(OriginalCasePacket.Id(c), reason);
            }
        }
        Assert.Equal(8, reasons.Sum(r => packet.CasesAt(r.Key).Count()));
        packet.Finish();
    }

    [Fact]
    public void EveryCaseOfThePacketIsAccountedFor()
    {
        // 38 cases: 4 + 4 marker, 3 scene mode, 3 identity copy, 3 money, 6 + 6 strips, 1 step replayed (30); 8 host-replaced or folded away are reported; the sum is the packet
        var packet = Packet(output);
        var replayedOffsets = new[] { 0x19A13, 0x19A38, 0x1D584, 0x2156C, 0x21D96, 0x27303, 0x272B9, 0x2734D };
        var reportedOffsets = new[] { 0x1D92A, 0x1D93B, 0x240C9, 0x24741, 0x26BC7 };
        Assert.Equal(38, packet.Cases.Count());
        Assert.Equal(30, replayedOffsets.Sum(o => packet.CasesAt(o).Count()));
        Assert.Equal(8, reportedOffsets.Sum(o => packet.CasesAt(o).Count()));
        Assert.Equal(13, replayedOffsets.Length + reportedOffsets.Length);
    }
}
