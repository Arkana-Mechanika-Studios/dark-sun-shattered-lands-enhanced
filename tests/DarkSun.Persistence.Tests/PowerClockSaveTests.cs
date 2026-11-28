using System.Buffers.Binary;
using DarkSun.Content;
using DarkSun.Content.Gff;
using DarkSun.Core.Scripting;
using DarkSun.Core.World;
using DarkSun.Core.World.Time;
using Xunit.Abstractions;

namespace DarkSun.Persistence.Tests;

/// <summary>
/// The clock, the timed event queues (blocks 26, 27 and their counts, block 28) and the queued-effect pool (block 24) of a saved game.
/// The tests on the real saves need the player's game and the maintainers' saved games; without them they write NOT REPLAYABLE.
/// </summary>
public sealed class PowerClockSaveTests(ITestOutputHelper output)
{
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

    private static GameWorld Read(SaveBank bank, string game) =>
        SavedWorld.Read(bank, GffArchive.Parse(File.ReadAllBytes(Path.Combine(game, "GPLDATA.GFF"))), null, new WorldRegisters(),
            new LoggedScriptWorld(_ => { }));

    [Theory]
    [InlineData("SAVE01.SAV", 99)]
    [InlineData("region02-contract.SAV", 172)]
    public void TheRealSavesHoldNoQueuedEventsAndTheirSavedClock(string name, int clock)
    {
        var game = GameDirectory.Locate();
        var path = TestInputs.Save(name);
        if (game is null || path is null || !File.Exists(Path.Combine(game, "GPLDATA.GFF")))
        {
            output.WriteLine($"NOT REPLAYABLE: the game or test saves folder{name} is not at hand");
            return;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path))).Banks[0];
        var world = Read(bank, game);
        // the original's queues in these saves are empty (blocks 26 to 28 hold zero counts) and the clock is block 39
        Assert.Equal(0, world.Time.Queue.Count(0));
        Assert.Equal(0, world.Time.Queue.Count(1));
        Assert.Equal(0, world.Time.Pool.Count);
        Assert.Equal(clock, world.Time.Clock);
        Assert.Equal(1, world.Time.Divisor);
        var written = SavedWorld.TimeBlocks(world);
        foreach (var (number, bytes) in written)
        {
            Assert.Equal(bank.Blocks[number], bytes);
        }
    }

    [Fact]
    public void QueuedEventsAndThePoolReadFromTheBlocksAreWrittenBackUnchanged()
    {
        var game = GameDirectory.Locate();
        var path = TestInputs.Save("SAVE01.SAV");
        if (game is null || path is null || !File.Exists(Path.Combine(game, "GPLDATA.GFF")))
        {
            output.WriteLine("NOT REPLAYABLE: the game or the maintainers' saved game SAVE01.SAV (not published) is not at hand");
            return;
        }
        var bank = SaveGame.Read(GffArchive.Parse(File.ReadAllBytes(path))).Banks[0];
        var blocks = bank.Blocks.ToDictionary(b => b.Key, b => (byte[])b.Value.Clone());
        // queue 0: kind 7 events for owner 5 serial 1 due 130 and owner 6 serial 0 due 140; queue 1: a kind 3 event due 4
        void Row(byte[] block, int row, int due, byte kind, short owner, byte serial)
        {
            BinaryPrimitives.WriteInt32LittleEndian(block.AsSpan(row * 17), due);
            block[row * 17 + 4] = kind;
            BinaryPrimitives.WriteInt16LittleEndian(block.AsSpan(row * 17 + 5), owner);
            block[row * 17 + 7] = serial;
        }
        Row(blocks[26], 0, 130, 7, 5, 1);
        Row(blocks[26], 1, 140, 7, 6, 0);
        Row(blocks[27], 0, 4, 3, 9, 0);
        BinaryPrimitives.WriteInt16LittleEndian(blocks[28], 2);
        BinaryPrimitives.WriteInt16LittleEndian(blocks[28].AsSpan(2), 1);
        BinaryPrimitives.WriteInt16LittleEndian(blocks[24], 7);
        blocks[24][2] = 9;
        var world = Read(new SaveBank(0, blocks), game);
        var queue = world.Time.Queue;
        Assert.Equal(2, queue.Count(0));
        Assert.Equal(1, queue.Count(1));
        Assert.Equal([130, 140], [queue.Due(0, 0), queue.Due(0, 1)]);
        Assert.Equal(TimedEventQueue.KindRemoveSerial, queue.Kind(0, 0));
        Assert.Equal(TimedEventQueue.KindFade, queue.Kind(1, 0));
        // the pool's working count (DS:1E26) is not saved: it is zero after a load, the record stays in the block
        Assert.Equal(0, world.Time.Pool.Count);
        foreach (var (number, bytes) in SavedWorld.TimeBlocks(world))
        {
            Assert.Equal(blocks[number], bytes);
        }
    }
}
