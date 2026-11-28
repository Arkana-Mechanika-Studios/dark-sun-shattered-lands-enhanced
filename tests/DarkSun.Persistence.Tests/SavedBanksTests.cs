using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Content.World;
using DarkSun.Core.Objects;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using Xunit.Abstractions;

namespace DarkSun.Persistence.Tests;

/// <summary>
/// The bank encoders against the saves the game wrote (test saves folder of the project; the tests pass without the player's game or the saves,
/// saying so): a bank read and written again gives the saved blocks back, and the cells that differ are listed with their reason.
/// </summary>
public sealed class SavedBanksTests(ITestOutputHelper output)
{
    private sealed record Setup(string Name, SaveGame Save, GffArchive Gpl, string Game, GameResources Resources);

    private static string? Ancestor(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, relative)))
            {
                return Path.Combine(dir.FullName, relative);
            }
        }
        return null;
    }

    private static Setup? Open(string name)
    {
        var game = GameDirectory.Locate();
        var path = TestInputs.Save(name);
        if (game is null || path is null || !File.Exists(Path.Combine(game, "SEGOBJEX.GFF")))
        {
            return null;
        }
        return new Setup(name, SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path))),
            GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF"))), game,
            new GameResources(GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "SEGOBJEX.GFF")))));
    }

    private static IEnumerable<Setup> Saves() =>
        new[] { "SAVE01.SAV", "region02-contract.SAV" }.Select(Open).OfType<Setup>();

    private static GffArchive? Region(Setup s, int region)
    {
        var file = Path.Combine(s.Game, $"RGN{region:X2}.GFF");
        return File.Exists(file) ? GffArchive.Parse(File.ReadAllBytes(file)) : null;
    }

    private static int RegionOf(SaveBank bank) => bank.Number == 0 ? SavedWorld.RegionNumber(bank) : bank.Number;

    private static GameWorld ReadOnly(Setup s, SaveBank bank) =>
        SavedWorld.Read(bank, s.Gpl, Region(s, RegionOf(bank)), new WorldRegisters(), new LoggedScriptWorld(_ => { }));

    private static GameWorld Rebuilt(Setup s, SaveBank bank) =>
        SavedWorld.RestoreBank(bank, s.Gpl, Region(s, RegionOf(bank)), new WorldRegisters(), new LoggedScriptWorld(_ => { }), s.Resources, out _);

    private static string BlockNumbers(SaveBank bank) => string.Join(",", bank.Blocks.Keys.Order());

    private static List<string> Differences(SaveBank saved, SaveBank written)
    {
        var lines = new List<string>();
        foreach (var number in saved.Blocks.Keys.Order())
        {
            var a = saved.Blocks[number];
            var b = written.Blocks[number];
            if (a.Length != b.Length)
            {
                lines.Add($"block {number}: length {a.Length} saved, {b.Length} written");
                continue;
            }
            var cells = Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).ToList();
            if (cells.Count > 0)
            {
                lines.Add($"block {number}: {cells.Count} bytes differ, first at {string.Join(", ", cells.Take(8).Select(i => $"+{i} ({a[i]:X2}->{b[i]:X2})"))}");
            }
        }
        return lines;
    }

    [Fact]
    public void AWorldReadFromABankIsWrittenBackBlockForBlock()
    {
        var any = false;
        foreach (var s in Saves())
        {
            foreach (var (number, saved) in s.Save.Banks)
            {
                any = true;
                var world = ReadOnly(s, saved);
                var orders = world.Orders.Records.ToArray();
                var written = SavedBanks.Serialize(world, s.Gpl, number, saved);
                Assert.Equal(BlockNumbers(saved), BlockNumbers(written));
                // the references are decoded again in the world after the write
                Assert.Equal(orders, world.Orders.Records.ToArray());
                var differing = Differences(saved, written);
                output.WriteLine($"{s.Name} bank {number}: {saved.Blocks.Count} blocks, {differing.Count} differ");
                foreach (var line in differing)
                {
                    output.WriteLine("  " + line);
                }
                // the only cells that cannot come back are trigger words the load's reference decoding changed: a node whose chunk word (+2) is not 0
                // has its entry (+0) read as a GPLI id, also when it is the raw reference of a script no GPLI record names, or not a script at all;
                // the encoder writes back what the decoded node says
                Assert.All(differing, line => Assert.StartsWith("block 37:", line));
                if (number != 0)
                {
                    continue;
                }
                var loaded = world.Triggers.Pool;
                for (var node = 0; node < GameWorld.TriggerCapacity; node++)
                {
                    var at = node * TriggerTable.NodeSize;
                    if (!saved.Blocks[37].AsSpan(at, TriggerTable.NodeSize).SequenceEqual(written.Blocks[37].AsSpan(at, TriggerTable.NodeSize)))
                    {
                        Assert.True(saved.Blocks[37].AsSpan(at + 4, TriggerTable.NodeSize - 4).SequenceEqual(written.Blocks[37].AsSpan(at + 4, TriggerTable.NodeSize - 4)),
                            $"node {node}: bytes beyond the script words differ");
                        Assert.False(saved.Blocks[37].AsSpan(at, 4).SequenceEqual(loaded.Slice(at, 4)), $"node {node}: the load did not change its script words");
                    }
                }
            }
        }
        if (!any)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or test saves folder are not at hand");
        }
    }

    [Fact]
    public void ARestoredBankIsWrittenBackExceptWhatTheRebuildChanges()
    {
        foreach (var s in Saves())
        {
            foreach (var (number, saved) in s.Save.Banks)
            {
                var world = Rebuilt(s, saved);
                var written = SavedBanks.Serialize(world, s.Gpl, number, saved);
                var differing = Differences(saved, written);
                output.WriteLine($"{s.Name} bank {number}: {differing.Count} blocks differ after the rebuild");
                foreach (var line in differing)
                {
                    output.WriteLine("  " + line);
                }
                // block 1: the animation tick (+28, a dword) of the actors the builder made again, and the party's place and sprite (+3..+6, +9..+12)
                // that the builder sets (the original's bank return holds the same: LoaderReplayTests); block 7: the item records' second word
                // (+12, cleared by the load); block 37 as above
                for (var at = 0; at < saved.Blocks[1].Length; at++)
                {
                    if (saved.Blocks[1][at] != written.Blocks[1][at])
                    {
                        var (actor, field) = (at / ActorTable.RecordSize, at % ActorTable.RecordSize);
                        Assert.True(field is >= 28 and <= 31 || (actor < 4 && field is (>= 3 and <= 6) or (>= 9 and <= 12)), $"actor {actor} +{field} differs");
                    }
                }
                for (var at = 0; at < saved.Blocks[7].Length; at++)
                {
                    if (saved.Blocks[7][at] != written.Blocks[7][at])
                    {
                        Assert.True(at % 21 is 12 or 13, $"item {at / 21} +{at % 21} differs");
                    }
                }
                Assert.All(differing, line => Assert.True(line.StartsWith("block 1:") || line.StartsWith("block 7:") || line.StartsWith("block 37:"), line));
            }
        }
    }

    [Fact]
    public void ARegionBankIsWrittenAndRestoredInPlace()
    {
        if (Open("SAVE01.SAV") is not { } s || Open("region02-contract.SAV") is not { } other)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or test saves folder are not at hand");
            return;
        }
        var a = Rebuilt(s, s.Save.Banks[0]);
        var banks = new RegionBanks(s.Save, s.Gpl, region => Region(s, region), s.Resources);
        Assert.False(banks.Has(42));
        Assert.False(banks.Restore(a, 42));
        Assert.True(banks.Serialize(a, 42));
        Assert.True(banks.Has(42));
        var first = banks.Working.Banks[42];
        Assert.Equal(Enumerable.Range(1, 16), first.Blocks.Keys.Order());
        Assert.Equal(s.Save.Banks[0].Blocks.Count, banks.Working.Banks[0].Blocks.Count);
        // the working save is a save: it writes and reads back with the bank
        var again = SaveGame.Read(banks.Working.ToArchive());
        Assert.All(first.Blocks, x => Assert.Equal(x.Value, again.Banks[42].Blocks[x.Key]));

        // another region's world takes the bank over its own tables
        var b = Rebuilt(other, other.Save.Banks[0]);
        Assert.NotEqual(a.Actors.Records.ToArray(), b.Actors.Records.ToArray());
        Assert.True(banks.Restore(b, 42));
        Assert.Equal(a.Actors.Records.ToArray(), b.Actors.Records.ToArray());
        Assert.Equal(a.Orders.Records.ToArray(), b.Orders.Records.ToArray());
        Assert.Equal(a.Orders.Head, b.Orders.Head);
        Assert.Equal(a.Paths.Records.ToArray(), b.Paths.Records.ToArray());
        Assert.Equal(a.Objects.Catalog.ToArray(), b.Objects.Catalog.ToArray());
        Assert.Equal(a.Resolver.Visible.Count, b.Resolver.Visible.Count);
        Assert.Equal(a.Resolver.Visible.Records.ToArray(), b.Resolver.Visible.Records.ToArray());
        Assert.Equal(a.Map!.Bytes.ToArray(), b.Map!.Bytes.ToArray());
        foreach (var kind in new[] { ObjectKind.Item, ObjectKind.Combatant, ObjectKind.Character })
        {
            Assert.Equal(a.Objects.Pool(kind), b.Objects.Pool(kind));
        }
        // writing it again gives the bank again
        var second = SavedBanks.Serialize(b, s.Gpl, 42, first);
        Assert.All(first.Blocks, x => Assert.Equal(x.Value, second.Blocks[x.Key]));
        output.WriteLine("bank 42 of SAVE01 written, restored over region 2's world and written again: identical");
    }

    [Fact]
    public void ACaptionIsFortyFiveBytes()
    {
        if (Open("SAVE01.SAV") is not { } s)
        {
            output.WriteLine("NOT REPLAYABLE: the player's game or test saves folder are not at hand");
            return;
        }
        var banks = new RegionBanks(s.Save, s.Gpl, region => Region(s, region), s.Resources);
        var world = Rebuilt(s, s.Save.Banks[0]);
        Assert.True(banks.Serialize(world, 42, System.Text.Encoding.Latin1.GetBytes("Arena")));
        Assert.Equal(SaveGame.CaptionLength, banks.Working.Caption!.Length);
        Assert.Equal("Arena", banks.Working.CaptionText);
    }
}
