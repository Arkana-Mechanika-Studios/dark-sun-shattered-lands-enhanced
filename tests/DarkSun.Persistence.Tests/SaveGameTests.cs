using System.Text;
using DarkSun.Content.Gff;

namespace DarkSun.Persistence.Tests;

public sealed class SaveGameTests
{
    [Fact]
    public void TheBlockTableHasSixtyNumberedBlocks()
    {
        Assert.Equal(SaveBlocks.Count, SaveBlocks.All.Count);
        Assert.Equal(Enumerable.Range(1, 60), SaveBlocks.All.Select(b => b.Number));
        Assert.Equal(60, SaveBlocks.All.Select(b => b.Name).Distinct().Count());
        Assert.Equal(("actor_state", 10240), (SaveBlocks.Get(1).Name, SaveBlocks.Get(1).Capacity));
        Assert.Equal(("visible_object_pool", 10000), (SaveBlocks.Get(SaveBlocks.VisibleObjects).Name, SaveBlocks.Get(8).Capacity));
        Assert.Equal(60, SaveBlocks.BlocksIn(0));
        Assert.Equal(16, SaveBlocks.BlocksIn(3));
        Assert.Throws<ArgumentOutOfRangeException>(() => SaveBlocks.Get(61));
    }

    [Fact]
    public void ChunkIdsAreSixtyTimesTheBankPlusTheBlock()
    {
        Assert.Equal(1, SaveBlocks.ChunkId(0, 1));
        Assert.Equal(60, SaveBlocks.ChunkId(0, 60));
        Assert.Equal(136, SaveBlocks.ChunkId(2, 16));
    }

    [Fact]
    public void BanksAndTheCaptionAreReadFromTheWorkingArchive()
    {
        var caption = new byte[SaveGame.CaptionLength];
        Encoding.Latin1.GetBytes("Tyr arena").CopyTo(caption, 0);
        var archive = new GffBuilder()
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, 1), [1, 2])
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, 60), [3])
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(2, 16), [4])
            .Add(SaveGame.CaptionType, SaveGame.CaptionId, caption)
            .Build();

        var save = SaveGame.Read(archive);

        Assert.Equal([0, 2], save.Banks.Keys.Order());
        Assert.Equal([1, 2], save.Banks[0].Blocks[1]);
        Assert.Equal([3], save.Banks[0].Blocks[60]);
        Assert.Equal([4], save.Banks[2].Blocks[16]);
        Assert.Equal("Tyr arena", save.CaptionText);
    }

    [Fact]
    public void OtherBanksHoldOnlySixteenBlocks()
    {
        var archive = new GffBuilder().Add(SaveGame.SaveType, SaveBlocks.ChunkId(1, 17), [0]).Build();
        Assert.Throws<InvalidDataException>(() => SaveGame.Read(archive));
    }

    [Fact]
    public void AnArchiveWithoutStateHasNoBanks()
    {
        var save = SaveGame.Read(new GffBuilder().Add(GffTag.Parse("ETME"), 0, [0]).Build());
        Assert.Empty(save.Banks);
        Assert.Null(save.Caption);
    }

    [Fact]
    public void ASaveWritesBackToTheBytesTheGameWrote()
    {
        var caption = new byte[SaveGame.CaptionLength];
        var original = new GffBuilder()                                   // laid out as the game writes saves
            .Add(GffTag.Parse("ETME"), 0, [9, 9, 9])
            .Add(GffTag.Parse("ETAB"), 1000, [8, 8])
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, 1), [1, 2])
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(0, 2), [3])
            .Add(SaveGame.SaveType, SaveBlocks.ChunkId(1, 1), [4])
            .Add(SaveGame.CaptionType, SaveGame.CaptionId, caption)
            .Build(extra: 19, typeOrder: [SaveGame.CaptionType, SaveGame.SaveType, GffTag.Parse("ETAB"), GffTag.Parse("ETME")]).ToBytes();

        var save = SaveGame.Read(GffArchive.Parse(original));
        Assert.Equal(["ETME", "ETAB"], save.Others.Select(o => o.Type.ToString()));
        Assert.Equal(original, save.ToArchive().ToBytes());

        var same = save.WithBank(new SaveBank(0, new Dictionary<int, byte[]> { [1] = [5, 6], [2] = [3] }));
        var inPlace = same.ToArchive().ToBytes();
        Assert.Equal(original.Length, inPlace.Length);                    // same sizes: rewritten in place
        Assert.Equal(2, Enumerable.Range(0, original.Length).Count(i => original[i] != inPlace[i]));   // 1, 2 -> 5, 6

        var grown = save.WithBank(new SaveBank(0, new Dictionary<int, byte[]> { [1] = [7, 7, 7], [2] = [3] }));
        var reread = SaveGame.Read(grown.ToArchive());                   // a size changed: packed again
        Assert.Equal([7, 7, 7], reread.Banks[0].Blocks[1]);
        Assert.Equal([4], reread.Banks[1].Blocks[1]);                     // the other banks stay
        Assert.Equal(save.TypeOrder, reread.TypeOrder);
    }
}
